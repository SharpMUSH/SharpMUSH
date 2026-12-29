using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SharpMUSH.Server;

/// <summary>
/// How this server hands out the Blazor WASM portal it is bundled with.
/// <para>
/// The published image copies the client's <c>wwwroot</c> into the server's web root and, beside it
/// in the content root, the client's <see cref="ManifestFileName">static web assets endpoints
/// manifest</see>. When that manifest is present the portal is served by <c>MapStaticAssets</c>, which
/// reads every response header from it: fingerprinted files (<c>_framework/*.{hash}.wasm</c> and the
/// like) are <c>max-age=31536000, immutable</c>, everything else is <c>no-cache</c> with a content
/// ETag, and the <c>.br</c>/<c>.gz</c> files published beside each asset are negotiated for every
/// path rather than only under <c>_framework</c>.
/// </para>
/// <para>
/// It replaces <c>UseBlazorFrameworkFiles</c> + <c>UseStaticFiles</c>, which marked every
/// <c>_framework</c> file <c>no-cache</c> — content-hashed names included, so a repeat visit
/// revalidated ~130 files one round trip each — and sent no <c>Cache-Control</c> at all for
/// <c>index.html</c>, the CSS and <c>_content/**</c>, leaving browsers free to keep a stale
/// <c>index.html</c> pointing at a previous deploy's assets. Those two remain the path when there is
/// no manifest (a development run, a test host), so nothing that serves files without one breaks.
/// </para>
/// </summary>
public static class PortalStaticFiles
{
	/// <summary>Written by <c>dotnet publish</c> of SharpMUSH.Client into its publish root.</summary>
	public const string ManifestFileName = "SharpMUSH.Client.staticwebassets.endpoints.json";

	/// <summary>
	/// The SPA shell names the content-hashed assets of one particular deploy, so it must be
	/// revalidated on every navigation — otherwise a cached copy loads a build that no longer exists.
	/// </summary>
	public const string IndexCacheControl = "no-cache";

	/// <summary>The portal's shell in the web root.</summary>
	public const string IndexFileName = "index.html";

	/// <summary>The portal's endpoints manifest in the content root, or <c>null</c> when there is none.</summary>
	public static string? FindManifest(IHostEnvironment environment)
	{
		var path = Path.Join(environment.ContentRootPath, ManifestFileName);
		return File.Exists(path) ? path : null;
	}

	/// <summary>
	/// What a file the manifest leaves out is sent with: the header the SDK gives an unfingerprinted
	/// asset, so moving a folder out of the manifest does not change how browsers cache it.
	/// </summary>
	public const string UnlistedCacheControl = "max-age=3600, must-revalidate";

	/// <summary>
	/// The middleware half, placed where the static-file middleware belongs in the pipeline. With a
	/// manifest, the assets are endpoints (see <see cref="MapPortal"/>) and this serves only the files the
	/// client leaves out of it (<c>StaticWebAssetEndpointExclusionPattern</c> in SharpMUSH.Client.csproj):
	/// every endpoint is held in the route table, built on the first request, so thousands of pictures
	/// fetched by their plain names cost memory there for nothing.
	/// </summary>
	public static IApplicationBuilder UsePortalStaticFiles(this IApplicationBuilder app, string? manifestPath)
	{
		// The shell carries the game's identity only as the SPA fallback sends it (PortalShell), so /index.html, which
		// the files would send as it is on disk, is sent to / instead.
		app.Use((context, next) =>
		{
			if (context.Request.Path.Equals("/" + IndexFileName, StringComparison.OrdinalIgnoreCase)
				&& (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
			{
				context.Response.Headers.CacheControl = IndexCacheControl;
				context.Response.Redirect("/" + context.Request.QueryString, permanent: true);
				return Task.CompletedTask;
			}

			return next(context);
		});

		if (manifestPath is null)
		{
			app.UseBlazorFrameworkFiles();
			app.UseStaticFiles();
			return app;
		}

		// A request an asset endpoint matched is left to that endpoint by the middleware itself.
		app.UseStaticFiles(new StaticFileOptions
		{
			OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = UnlistedCacheControl,
		});

		return app;
	}

	/// <summary>
	/// The path a stylesheet is linked under, followed by the <see cref="PortalBuild"/> id and the file's own path
	/// (<c>/_build/{id}/css/custom.css</c>). The shell links its stylesheets this way (<see cref="PortalShell"/>), and
	/// the sheets they <c>@import</c> resolve under the same prefix, so each deploy that changes the portal gives every
	/// stylesheet a new URL. A browser that keeps a sheet without revalidating it, as Safari's installed web apps can,
	/// fetches the new one instead of styling a new build with an old sheet.
	/// </summary>
	public const string BuildPathPrefix = "/_build/";

	/// <summary>
	/// Serves <c>/_build/{id}/{path}.css</c> as <c>/{path}.css</c>, for any id: a tab still running an earlier build
	/// gets the current sheet, as it would by the plain name. Placed before routing, so the rewritten path is the one
	/// matched. Only a stylesheet the web root holds is rewritten: everything else under the prefix stays as asked, so
	/// no route (the API, the hubs, the metrics scrape that only its own port may serve) can be reached past the checks
	/// made on the path as received.
	/// </summary>
	public static IApplicationBuilder UsePortalBuildPaths(this IApplicationBuilder app)
	{
		var webRoot = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
		return app.Use((context, next) =>
		{
			if (context.Request.Path.Value is { } path && path.StartsWith(BuildPathPrefix, StringComparison.Ordinal)
				&& path.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
			{
				var rest = path[BuildPathPrefix.Length..];
				var slash = rest.IndexOf('/');
				if (slash > 0 && webRoot.GetFileInfo(rest[(slash + 1)..]) is { Exists: true, IsDirectory: false })
				{
					context.Request.Path = new PathString(rest[slash..]);
				}
			}

			return next(context);
		});
	}

	/// <summary>The route prefixes that are never the portal's: the REST API and the SignalR hubs.</summary>
	private static readonly string[] ApiPrefixes = ["/api", "/hubs"];

	/// <summary>
	/// The endpoint half: the manifest's asset endpoints, when there is one, and the SPA fallback that
	/// sends every other non-file route to <c>index.html</c> so Blazor routes deep links client-side.
	/// </summary>
	/// <remarks>
	/// The asset endpoints are anonymous and exempt from rate limiting. They are the same bytes for
	/// every caller; the limiter and authorization exist for the API.
	/// </remarks>
	public static IEndpointRouteBuilder MapPortal(this IEndpointRouteBuilder endpoints, string? manifestPath)
	{
		if (manifestPath is not null)
		{
			endpoints.MapStaticAssets(manifestPath)
				.AllowAnonymous()
				.DisableRateLimiting();
		}

		// An API or hub route nothing serves, such as a plugin's that is not running (api/scenes, /hubs/scene without
		// the Scene plugin), is a 404, never the portal's shell: a caller reading JSON must see that it is not there.
		foreach (var prefix in ApiPrefixes)
		{
			endpoints.MapFallback(prefix + "/{**path}", context =>
			{
				context.Response.StatusCode = StatusCodes.Status404NotFound;
				return Task.CompletedTask;
			});
		}

		// Read once: the shell is part of the image and does not change while the server runs.
		var environment = endpoints.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
		var build = endpoints.ServiceProvider.GetService<PortalBuild>() ?? PortalBuild.For(environment);
		var shell = new PortalShell(environment.WebRootFileProvider, build.Id);
		// A wiki page's address may hold a dot (help/jobs.request), which the plain fallback takes for a missing file.
		foreach (var shellRoute in (IEndpointConventionBuilder[])
			[endpoints.MapFallback(shell.WriteAsync), endpoints.MapFallback("/wiki/{**path}", shell.WriteAsync)])
		{
			// Held back by PortalStartupPage until the server is first ready.
			shellRoute.WithMetadata(new PortalStartupPage.PortalShellEndpoint());
		}

		return endpoints;
	}
}
