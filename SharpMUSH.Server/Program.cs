using MarkupString.Mxp;
using MarkupString.Pueblo;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using SharpMUSH.Library;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services;
using SharpMUSH.Messaging.NATS.Strategy;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Hubs;
using SharpMUSH.Server.Registration;
using SharpMUSH.Server.Logging;

using SharpMUSH.Server.Middleware;
using SharpMUSH.Server.Mudlet;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server;

public class Program
{
	/// <summary>
	/// Installs the markup layers this process can render and serialise. <see cref="MarkupText"/>
	/// resolves emitters and codecs through <see cref="MarkupRegistry.Default"/>, which throws until
	/// something sets it, so this has to run before the first render or deserialise.
	/// </summary>
	private static void ConfigureMarkup()
	{
		if (!MarkupRegistry.IsConfigured)
		{
			MarkupRegistry.Default = MarkupRegistry.Empty.WithAnsi().WithHtml().WithMxp().WithPueblo().WithListSeparators().WithWebSocketData();
		}
	}

	/// <summary>
	/// <c>--restore-backup &lt;backup path&gt; &lt;world path&gt; [point]</c>: rebuilds a restore point (the newest
	/// when none is named) into an empty world directory, offline, and checks it against the image hash the
	/// point recorded. The server is started on that directory afterwards as on any other world.
	/// </summary>
	private static int RestoreBackup(string backupPath, string worldPath, string? point)
		=> WorldBackupChain.Restore(backupPath, point, worldPath) switch
		{
			WorldBackupChain.RestoredWorld restored => Report(Console.Out, 0,
				$"Restored {restored.Point.Name} into {restored.Path} ({restored.Bytes} bytes, {restored.Applied} file(s) "
				+ $"applied, SHA-256 {restored.Point.ImageSha256} verified)."),
			Error<string> failed => Report(Console.Error, 1, $"Nothing was restored: {failed.Value}")
		};

	private static int Report(TextWriter writer, int exitCode, string line)
	{
		writer.WriteLine(line);
		return exitCode;
	}

	public static async Task Main(params string[] args)
	{
		ConfigureMarkup();
		if (args is ["--import-worker", var sessionDirectory])
		{
			Environment.ExitCode = await Services.Imports.ImportWorker.RunAsync(sessionDirectory);
			return;
		}

		if (args is ["--import-rollback", var rollbackId])
		{
			// Offline recovery must remain available when an interrupted swap intentionally blocks host startup.
			var recoveryConfig = WebApplication.CreateBuilder(Array.Empty<string>()).Configuration;
			var path = Environment.GetEnvironmentVariable("SHARPMUSH_LIGHTNING_PATH") ?? recoveryConfig["Lightning:Path"] ?? "lightning-data";
			var recovery = new Services.Imports.ImportPromotionJournal(path, Registration.DataProtectionRegistration.KeyRingPath(path));
			using var lease = recovery.AcquireEngineLease();
			recovery.RequestRollback(rollbackId);
			recovery.ApplyPendingBeforeHostConstruction();
			Console.WriteLine("Import rollback completed. Start the server normally to reopen the restored world.");
			return;
		}

		if (args is ["--restore-backup", var backupPath, var worldPath, .. var rest] && rest.Length <= 1)
		{
			Environment.ExitCode = RestoreBackup(backupPath, worldPath, rest is [var point] ? point : null);
			return;
		}

		var builder = WebApplication.CreateBuilder(args);
		DatabaseProviderSetting.EnsureSupported(builder.Configuration["SHARPMUSH_DATABASE_PROVIDER"]);
		MetricsListener.Listen(builder.WebHost, builder.Configuration);

		// Resolve the NATS URL.  Ownership of the testcontainer (when NATS_URL is not set)
		// belongs to ConnectionServer; Server only needs the URL to connect.
		var natsStrategy = NatsStrategyProvider.GetStrategy();
		var natsUrl = await natsStrategy.GetUrlAsync();

		var colorFile = Path.Combine(AppContext.BaseDirectory, "colors.json");

		if (!File.Exists(colorFile))
		{
			throw new FileNotFoundException($"Configuration file not found: {colorFile}");
		}

		var startup = new Startup(colorFile, natsUrl);
		startup.ConfigureServices(builder.Services, builder.Configuration, builder.Environment);

		var app = builder.Build();

		// Migrate before anything is resolved that reads the database: the options factory reads
		// server data on first use, and the hosted services are constructed before their lifecycle
		// hooks run, so this is the one place that is both async and provably first. The provider's
		// factory only constructs.
		var imports = app.Services.GetRequiredService<Services.Imports.ImportPromotionJournal>();
		using var engineLease = imports.AcquireEngineLease();
		imports.ApplyPendingBeforeHostConstruction();
		await app.Services.GetRequiredService<IDatabaseLifecycle>().Migrate();
		var startupImport = await app.Services.GetRequiredService<PennMUSHDatabaseConversionService>().RunBeforeServingAsync();
		if (startupImport.State == Services.Imports.StartupImportState.RestartRequested
			|| startupImport.State == Services.Imports.StartupImportState.Failed
			&& string.Equals(Environment.GetEnvironmentVariable("PENNMUSH_CONVERSION_STOP_ON_FAILURE"), "true", StringComparison.OrdinalIgnoreCase))
		{
			Environment.ExitCode = startupImport.State == Services.Imports.StartupImportState.Failed ? 1 : 0;
			await app.DisposeAsync();
			return;
		}

		var logger = app.Services.GetRequiredService<ILogger<Program>>();
		logger.LogInformation("[NATS] Connected to NATS at {NatsUrl}", natsUrl);

		try
		{
			await ConfigureApp(app).RunAsync();
		}
		finally
		{
			await Log.CloseAndFlushAsync();
		}
	}

	private static WebApplication ConfigureApp(WebApplication app)
	{
		var env = app.Environment;

		// MUST be first: rewrites HttpContext.Connection.RemoteIpAddress/Request.Scheme from
		// X-Forwarded-For/-Proto before anything downstream (routing, rate limiting, canonical-URL
		// redirects, session origin capture) reads them. Only trusts proxies listed in
		// "ForwardedHeaders:KnownProxies"/"KnownNetworks" (see Startup.ConfigureServices) — empty by
		// default, so no header is trusted until an operator explicitly configures the proxy hop.
		app.UseForwardedHeaders();

		// The metrics port serves the scrape and nothing else, so the portal, the API and /http are never
		// reachable over its plain HTTP; and the scrape is served nowhere else, so a proxy in front of the
		// portal port does not publish it.
		var metricsEnabled = MetricsListener.Enabled(app.Configuration);
		var metricsPort = MetricsListener.ListenedPort(app.Configuration);
		app.Use((context, next) =>
		{
			if (MetricsListener.Refuses(context, metricsPort, metricsEnabled))
			{
				context.Response.StatusCode = StatusCodes.Status404NotFound;
				return Task.CompletedTask;
			}

			return next(context);
		});

		// Before anything that can answer on its own (startup page, redirects, static files), so those carry them too.
		app.UseMiddleware<SecurityHeadersMiddleware>();

		// Early, so it can compress what everything below serves. Responses that already carry a
		// Content-Encoding — the precompressed portal assets — are skipped, never encoded twice.
		app.UseResponseCompression();

		app.UseWebSockets();
		app.UsePortalBuildPaths();
		app.UseRouting();
		app.UseCors();

		// RFC 7807 exception handler covers all environments (dev too);
		// DeveloperExceptionPage is left in as an additional dev aid for HTML views.
		app.UseExceptionHandler();

		if (env.EnvironmentName == "Development")
		{
			app.UseDeveloperExceptionPage();
		}

		// Not on the metrics port: a scraper does not follow a redirect to the HTTPS port's certificate.
		app.UseWhen(context => !MetricsListener.Serves(context, metricsPort), branch => branch.UseHttpsRedirection());

		// ── URL canonicalisation: must run before static files so redirects fire first
		app.UseMiddleware<CanonicalUrlMiddleware>();

		// The bundled Blazor WASM portal. A published image serves it from the client's endpoints
		// manifest via MapStaticAssets (mapped with the SPA fallback below); without the manifest this
		// falls back to the Blazor-framework and static-file middleware. See PortalStaticFiles.
		var portalManifest = PortalStaticFiles.FindManifest(env);
		if (portalManifest is null && File.Exists(Path.Join(env.WebRootPath ?? "wwwroot", "index.html")))
		{
			// A portal is bundled but its manifest is not: served this way it gets no long-lived caching,
			// and the scripts it loads by their plain names (the portal's own are content-hashed on disk)
			// are not found. The Dockerfile copies the manifest; a hand-rolled deployment may not.
			app.Logger.LogWarning("The portal in {WebRoot} is being served without {Manifest} in {ContentRoot}; "
				+ "copy it from the client's publish output.", env.WebRootPath, PortalStaticFiles.ManifestFileName, env.ContentRootPath);
		}
		// Until the game is first ready, a browser asking for the portal gets the startup page instead —
		// the one place the portal's readiness is checked. Before the bot middleware, so a crawler is told
		// 503 + Retry-After too rather than handed a prerender of a server that cannot serve it.
		app.UsePortalStartupPage();
		app.UsePortalStaticFiles(portalManifest);

		app.UseMiddleware<BotDetectionMiddleware>();

		app.UseMiddleware<BotPrerenderMiddleware>();

		app.UseAuthentication();
		app.UseRateLimiter();
		app.UseAuthorization();
		app.MapControllers();
		app.MapRazorPages();
		app.MapHub<GameHub>("/hubs/game");

		// Phase 9 — plugin web-contribution seam: after the host maps its own controllers/hubs, let each
		// plugin implementing IEndpointContributor map its endpoints (hubs/routes) into the pipeline. The
		// Scene plugin maps its SceneHub at /hubs/scene here. Each is isolated so a single failing plugin
		// cannot abort endpoint mapping for the rest.
		var pluginCatalog = app.Services.GetRequiredService<SharpMUSH.Implementation.Services.PluginCatalog>();
		var endpointLogger = app.Services.GetRequiredService<ILogger<Program>>();
		foreach (var contributor in pluginCatalog.EndpointContributors)
		{
			try
			{
				contributor.MapEndpoints(app);
			}
			catch (Exception ex)
			{
				endpointLogger.LogError(ex,
					"[Plugins] Endpoint contributor '{Contributor}' threw while mapping endpoints; skipping it.",
					contributor.GetType().FullName);
			}
		}

		// Liveness: the process answers. Readiness: it can play the game right now — see ServerReadiness for
		// what comes up after Kestrel is already listening (the input consumers and the output bridge).
		// Unauthenticated and unlimited: orchestrators and the portal's startup page poll them.
		app.MapGet("/health", () => "healthy");
		app.MapGet("/ready", (ServerReadiness readiness) => readiness.IsReady
			? Results.Text("ready")
			: Results.Text("not ready", statusCode: StatusCodes.Status503ServiceUnavailable));
		app.MapGet("/api/health", (ServerReadiness readiness) => readiness.IsReady
			? Results.Ok(new { status = "ready" })
			: Results.Json(
				new { status = readiness.HasBeenReady ? "degraded" : "starting", pending = readiness.Pending() },
				statusCode: StatusCodes.Status503ServiceUnavailable));

		// The interface gmcp-mudlet offers Mudlet when the game names none of its own.
		app.MapMudletInterface();

		// Inbound HTTP to the MUSH: /http/<path> runs the http_handler's <METHOD> attribute as
		// commands, PennMUSH-style (see help sharphttp). Prefixed (rather than a catch-all) so it
		// cannot shadow the portal's routes.
		//
		// This is the one route that runs arbitrary softcode for an anonymous caller, so it carries
		// PennMUSH's own admission control: the "softcode-http" policy is the @config http_per_second
		// quota (src/bsd.c http_quota), one global budget rather than a per-IP allowance. The
		// evaluation deadline (queue_entry_cpu_time) and the response-size ceiling are separate
		// budgets inside the dispatcher and are unaffected.
		app.Map("/http/{**path}", HandleMushHttpRequest)
			.RequireRateLimiting(Startup.SoftcodeHttpPolicy);

		if (metricsEnabled)
		{
			app.MapPrometheusScrapingEndpoint();
		}

		// The portal's asset endpoints, and the SPA fallback: all non-API, non-file routes serve
		// index.html (no-cache) so that Blazor WASM handles client-side routing (deep links, refresh).
		app.MapAnalysisTransportFallback(app.Configuration);
		app.MapPortal(portalManifest);

		return app;
	}

	/// <summary>
	/// Bridges an inbound ASP.NET request to the in-game http_handler: the request's method, path
	/// (including query string), body, and headers go down to
	/// <see cref="SharpMUSH.Library.Services.Interfaces.IHttpHandlerCommandDispatcher"/>, and the
	/// handler-produced status line, content type, headers, and emitted output come back up as the
	/// HTTP response. Content-Length is computed here, never by softcode.
	/// </summary>
	private static async Task HandleMushHttpRequest(
		HttpContext context,
		SharpMUSH.Library.Services.Interfaces.IHttpHandlerCommandDispatcher dispatcher,
		SitelockGuard sitelock,
		SharpMUSH.Library.Services.Interfaces.IEventService events,
		HttpRequestTraces traces,
		Mediator.IMediator mediator,
		ILogger<Program> logger)
	{
		var request = context.Request;

		// %0 is the path as the MUSH sees it — strip the /http prefix, keep the query string.
		var path = $"/{context.GetRouteValue("path") as string}{request.QueryString.Value}";

		// The address policy decides on, and the one ``HTTP`COMMAND`` reports: whatever
		// UseForwardedHeaders resolved, which is the proxy hop unless an operator listed that hop in
		// ForwardedHeaders:KnownProxies. Same fallback as the auth surfaces (AuthController.ClientIp),
		// so one sitelock rule covers every entry point that cannot name its caller.
		var clientIp = context.Connection.RemoteIpAddress?.ToString()
			?? SharpMUSH.Library.Services.Interfaces.IHttpHandlerCommandDispatcher.UnknownAddress;

		if (SiteRefusal(sitelock, logger, clientIp, request.Method, path) is { } refusal)
		{
			// PennMUSH spec: http`blocked (descriptor, IP, method, path, reason). An HTTP request has no descriptor.
			await events.TriggerEventAsync(SharpEvents.HttpBlocked, null,
				"", clientIp, request.Method.ToUpperInvariant(), path, refusal);
			context.Response.StatusCode = StatusCodes.Status403Forbidden;
			await context.Response.WriteAsync("Forbidden", context.RequestAborted);
			return;
		}

		string body;
		try
		{
			using var reader = new StreamReader(request.Body);
			body = await reader.ReadToEndAsync(context.RequestAborted);
		}
		catch (BadHttpRequestException ex)
		{
			// PennMUSH spec: http`fail (descriptor, IP, reason), for a request too malformed to answer.
			await events.TriggerEventAsync(SharpEvents.HttpFail, null, "", clientIp, ex.Message);

			context.Response.StatusCode = ex.StatusCode;
			return;
		}

		var headers = request.Headers
			.SelectMany(header => header.Value.Where(value => value is not null)
				.Select(value => (header.Key, Value: value!)));

		// Who is calling, as the server verified it: the account session's acting character. The
		// credential itself (Authorization, Cookie, ?access_token) is withheld from softcode by the
		// dispatcher; this is what a route reads instead, as %<viewer>. The scheme is named rather
		// than taken from context.User so that Development's DebugAuth, which signs every request in
		// as God, does not tell softcode an anonymous caller is God.
		var session = await context.AuthenticateAsync(
			SharpMUSH.Server.Authentication.AccountSessionAuthenticationHandler.SchemeName);
		var viewer = session is { Succeeded: true, Principal: { } principal }
			? SharpMUSH.Server.Authentication.AccountSessionAuthenticationHandler.ActingCharacter(principal)
			: null;

		// A portal application whose traffic is being logged asks for the request's softcode trace. It shows what a
		// `dbg/verbose` would show the viewer, so only objects the viewer controls, and is read back once from
		// api/http-traces/{id}. An anonymous request has nobody to show it to.
		var trace = viewer is { } watcher && request.Headers.ContainsKey(HttpRequestTraces.Header)
			&& await mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(watcher), context.RequestAborted)
				is SharpMUSH.Library.DiscriminatedUnions.AnySharpObject watcherObject
			? new SharpMUSH.Library.Services.DebugTrace(watcherObject, verbose: true, puppet: false) { Log = new() }
			: null;

		SharpMUSH.Library.DiscriminatedUnions.Found<SharpMUSH.Library.Services.Interfaces.HttpHandlerResult> result;
		using (SharpMUSH.Library.Services.DebugTrace.Begin(trace))
		{
			result = await dispatcher.DispatchAsync(request.Method, path, body, headers, clientIp, viewer, context.RequestAborted);
		}

		// What the request queued may still run, but its trace ends with the response.
		trace?.Stop();
		if (trace is { Log: { } log } && viewer is { } traced)
		{
			context.Response.Headers[HttpRequestTraces.Header] = traces.Keep(traced, log);
		}

		if (result is not SharpMUSH.Library.Services.Interfaces.HttpHandlerResult handled)
		{
			// No http_handler configured, or no <METHOD> attribute on it (see help sharphttp).
			context.Response.StatusCode = StatusCodes.Status404NotFound;
			await context.Response.WriteAsync("Not Found", context.RequestAborted);
			return;
		}

		context.Response.StatusCode = handled.Status;
		var feature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>();
		if (feature is not null)
		{
			feature.ReasonPhrase = handled.ReasonPhrase;
		}

		context.Response.ContentType = handled.ContentType;
		// @respond already forbids Content-Length; defend anyway since the server computes it.
		var responseHeaders = handled.Headers.Where(header => !header.Name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase));
		foreach (var (name, value) in responseHeaders)
		{
			context.Response.Headers.Append(name, value);
		}

		await context.Response.WriteAsync(handled.Body, context.RequestAborted);
	}

	/// <summary>
	/// PennMUSH's HTTP site policy (src/bsd.c:3814-3839), applied where Penn applies it — at the
	/// inbound request, before a body is even read, let alone a line of handler code run. The
	/// caller's address is matched against the sitelock rules, and then so is the
	/// "<c>&lt;IP&gt;`&lt;METHOD&gt;`&lt;PATH&gt;</c>" composite Penn checks as though it were a
	/// hostname — which is how a rule gates one route rather than a whole client (help sharphttp,
	/// "HTTP SITELOCK"). Both read the same <c>!connect</c> flag as the other login surfaces, so one
	/// matcher decides for every way into the game.
	/// <para>
	/// This lives on the route rather than in the dispatcher on purpose: the dispatcher is also how
	/// the server runs a handler route on its own behalf (<c>ApplicationsController</c> validating
	/// an application's schema endpoint), and a rule written to keep anonymous traffic out must not
	/// fail an authenticated admin's action.
	/// </para>
	/// <para>
	/// Penn answers a refused request with its <c>mud_url</c> landing page; SharpMUSH's HTTP surface
	/// is an API rather than a port a browser stumbled onto, so it answers a plain 403 — the same
	/// kind of deliberate deviation as the 404 for a missing method attribute (help sharphttp).
	/// </para>
	/// </summary>
	/// <returns>Why the request is refused (<c>IP sitelocked !connect</c> or <c>path sitelocked !connect</c>), or null when it is not.</returns>
	private static string? SiteRefusal(SitelockGuard sitelock, Microsoft.Extensions.Logging.ILogger logger, string clientIp, string method, string path)
	{
		// Upper-cased to match how the handler attribute itself is looked up, so a rule written
		// against POST cannot be slipped past by sending "post".
		var upperMethod = method.ToUpperInvariant();
		var reason = sitelock.IsBlocked(clientIp, host: string.Empty, SitelockGuard.Connect)
			? "IP sitelocked !connect"
			: sitelock.IsBlocked(string.Empty, $"{clientIp}`{upperMethod}`{path}", SitelockGuard.Connect)
				? "path sitelocked !connect"
				: null;

		if (reason is null)
		{
			return null;
		}

		// Method and path are the caller's, and routing hands the path over percent-DECODED — so
		// both are stripped of control characters before they reach a log line they would otherwise
		// be able to forge entries in (CWE-117). The address comes from IPAddress.ToString() and the
		// reason is one of the two literals above; neither can carry one.
		logger.LogInformation("Refused inbound HTTP {Method} {Path} from {ClientIp}: http: {Reason}.",
			SafeLogValue.OneLine(upperMethod), SafeLogValue.OneLine(path), clientIp, reason);
		return reason;
	}
}
