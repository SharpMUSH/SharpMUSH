using SharpMUSH.Server.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Applications;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Portal.Applications;
using SharpMUSH.Library.Models.Portal.Play;
using SharpMUSH.Library.Models.Portal.Widgets;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Logging;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Dynamic Application registry API (Area 21). The registry links a portal entry point — a full page
/// (<c>/apps/{slug}</c>) or a placeable widget — to the softcode HTTP-handler endpoints that produce
/// its Portal Schema Document, data, and action results.
///
/// Routes:
///   GET    /api/applications          — list registered applications (authenticated; client filters by role)
///   GET    /api/applications/{slug}    — fetch one
///   POST   /api/applications           — create or update one (Wizard+); validates the schema endpoint
///   DELETE /api/applications/{slug}    — remove one (Wizard+)
///
/// Reads are available to any authenticated user because the records are nav metadata only; the
/// actual data and actions are authorized by the in-game handler. Registration is Wizard+ (decision
/// 10.3), matching layout/theme editing.
/// </summary>
[ApiController]
[Route("api/applications")]
[Authorize]
public class ApplicationsController(
	IApplicationRegistryService registry,
	IHttpHandlerCommandDispatcher dispatcher,
	IOptionsWrapper<SharpMUSHOptions> options,
	ILogger<ApplicationsController> logger,
	UiPackageStore? uiPackages = null) : ControllerBase
{
	public record ApplicationDto(
		string Slug,
		string DisplayName,
		string? Icon,
		string Kind,
		string? SchemaUrl,
		string? DataUrl,
		string? SubmitRoute,
		string MinimumRole,
		string? NavPlacement,
		string[] Zones,
		int Order,
		string? OwningPackage = null,
		string RenderKind = ApplicationRenderKind.Schema,
		string? ComponentAssemblyUrl = null,
		string? ComponentTypeName = null,
		string? Scope = null,
		string? OobPackage = null,
		string? Permission = null,
		string? NavUrl = null,
		string? DefinitionId = null,
		int ConfigVersion = 1,
		JsonElement? Config = null,
		ApplicationConfigurationTile? ConfigurationTile = null,
		string[]? Subscribes = null,
		string? UnreadUrl = null);

	// Reads are anonymous: these records are nav/widget metadata (the actual data and actions are
	// authorized by the in-game handler), and the portal needs them to render widgets on public pages
	// and to populate the layout palette before a visitor signs in.
	[HttpGet]
	[AllowAnonymous]
	public async Task<ActionResult<IReadOnlyList<ApplicationDto>>> List()
	{
		var apps = await registry.GetApplicationsAsync();
		var allowBrowserCode = options.CurrentValue.Database.AllowBrowserCode;
		// Gate: Component-kind apps (browser-loaded compiled components) are omitted from the catalog when
		// allow_browser_code is off, so the client never even learns of them. Schema apps are unaffected.
		return Ok(apps.Where(a => allowBrowserCode || !IsComponent(a)).Select(ToDto).ToList());
	}

	[HttpGet("{slug}")]
	[AllowAnonymous]
	public async Task<ActionResult<ApplicationDto>> Get(string slug)
	{
		return await registry.GetApplicationAsync(slug) is RegisteredApplication app
			&& (!IsComponent(app) || options.CurrentValue.Database.AllowBrowserCode)
			? Ok(ToDto(app))
			: NotFound();
	}

	private static bool IsComponent(RegisteredApplication a) =>
		string.Equals(a.RenderKind, ApplicationRenderKind.Component, StringComparison.OrdinalIgnoreCase)
		|| string.Equals(a.RenderKind, ApplicationRenderKind.Hosted, StringComparison.OrdinalIgnoreCase);

	[HttpGet("{slug}/configuration")]
	[Authorize(Policy = PortalPermission.ApplicationsAdmin)]
	public async Task<IActionResult> Configuration(string slug) =>
		await registry.GetApplicationAsync(slug) is RegisteredApplication app
			? Ok(ToDto(app) with { Config = app.Config?.Clone(), ConfigurationTile = app.ConfigurationTile }) : NotFound();

	[HttpPost]
	[Authorize(Policy = PortalPermission.ApplicationsAdmin)]
	public async Task<IActionResult> Upsert([FromBody] ApplicationDto dto, [FromServices] BuiltApplicationRegistration? builtRegistration = null)
	{
		if (dto.ConfigurationTile is { } tile && (!tile.HasSafeRoute() || !tile.HasValidOptions() || string.IsNullOrWhiteSpace(tile.Id)
			|| string.IsNullOrWhiteSpace(tile.Title) || string.IsNullOrWhiteSpace(tile.Permission)))
			return BadRequest(new { error = "Configuration tiles require an id, title, permission and canonical local /admin/ or /apps/ route." });

		var hosted = string.Equals(dto.RenderKind, ApplicationRenderKind.Hosted, StringComparison.OrdinalIgnoreCase);
		var built = string.Equals(dto.RenderKind, ApplicationRenderKind.Built, StringComparison.OrdinalIgnoreCase);
		if (string.IsNullOrWhiteSpace(dto.Slug) || string.IsNullOrWhiteSpace(dto.DisplayName)
			|| (!hosted && !built && string.IsNullOrWhiteSpace(dto.SchemaUrl)))
		{
			return BadRequest(new { error = "Slug, display name, and schema URL are required." });
		}

		if (!Enum.TryParse<ApplicationKind>(dto.Kind, ignoreCase: true, out var kind))
		{
			return BadRequest(new { error = $"Unknown application kind: {dto.Kind}" });
		}

		if (!Enum.TryParse<PortalRole>(dto.MinimumRole, ignoreCase: true, out var role))
		{
			return BadRequest(new { error = $"Unknown role: {dto.MinimumRole}" });
		}

		// Validate the schema endpoint returns parseable JSON before persisting — the same defensive
		// stance the client's SchemaAppService takes, but enforced server-side at registration time.
		var (ok, reason) = hosted || built ? (true, string.Empty) : await ValidateSchemaEndpointAsync(dto.SchemaUrl!);
		if (!ok)
		{
			return BadRequest(new { error = $"Schema endpoint validation failed: {reason}" });
		}

		// A built application's routes are the server's own; its record only names the object holding it, which the
		// registering character must control and which must already hold the document.
		JsonElement? builtConfig = null;
		if (built)
		{
			if (builtRegistration is null) return BadRequest(new { error = "This server cannot register built applications." });
			switch (await builtRegistration.CheckAsync(User, dto.Slug.Trim(), dto.Config, HttpContext.RequestAborted))
			{
				case JsonElement config:
					builtConfig = config;
					break;
				case Error<string> error:
					return BadRequest(new { error = error.Value });
			}
			dto = dto with
			{
				SchemaUrl = BuiltApplicationRegistration.SchemaRoute(dto.Slug.Trim()),
				DataUrl = BuiltApplicationRegistration.DataRoute(dto.Slug.Trim(), kind == ApplicationKind.Widget),
				SubmitRoute = BuiltApplicationRegistration.ActRoute(dto.Slug.Trim()),
			};
		}

		if (hosted)
		{
			if (kind != ApplicationKind.Page || !UiDefinition.IsName(dto.Slug) || !UiDefinition.IsName(dto.DefinitionId)
				|| dto.Config is not { ValueKind: JsonValueKind.Object } config)
				return BadRequest(new { error = "Hosted applications require a page, flat slug/definition id and object config." });
			if (uiPackages is null || await uiPackages.GetAsync(dto.DefinitionId!) is not { } definition)
				return BadRequest(new { error = "The UI definition is not installed or verified." });
			if (definition.ValidateConfig(dto.ConfigVersion, config) is { } configError)
				return BadRequest(new { error = configError });
		}

		// Preserve provenance: a manual edit of a package-installed application keeps its OwningPackage,
		// so uninstalling the package still reclaims the record. Manual registrations stay unowned.
		var owningPackage = await registry.GetApplicationAsync(dto.Slug.Trim()) is RegisteredApplication existing
			? existing.OwningPackage
			: null;

		var renderKind = hosted ? ApplicationRenderKind.Hosted
			: built ? ApplicationRenderKind.Built
			: string.Equals(dto.RenderKind, ApplicationRenderKind.Component, StringComparison.OrdinalIgnoreCase) ? ApplicationRenderKind.Component
			: ApplicationRenderKind.Schema;

		var application = new RegisteredApplication(
			dto.Slug.Trim(),
			dto.DisplayName.Trim(),
			string.IsNullOrWhiteSpace(dto.Icon) ? null : dto.Icon.Trim(),
			kind,
			dto.SchemaUrl?.Trim() ?? string.Empty,
			string.IsNullOrWhiteSpace(dto.DataUrl) ? null : dto.DataUrl.Trim(),
			string.IsNullOrWhiteSpace(dto.SubmitRoute) ? null : dto.SubmitRoute.Trim(),
			role,
			string.IsNullOrWhiteSpace(dto.NavPlacement) ? null : dto.NavPlacement.Trim(),
			ParseZones(dto.Zones),
			dto.Order,
			owningPackage,
			renderKind,
			string.IsNullOrWhiteSpace(dto.ComponentAssemblyUrl) ? null : dto.ComponentAssemblyUrl.Trim(),
			string.IsNullOrWhiteSpace(dto.ComponentTypeName) ? null : dto.ComponentTypeName.Trim(),
			string.IsNullOrWhiteSpace(dto.Scope) ? null : dto.Scope.Trim(),
			string.IsNullOrWhiteSpace(dto.OobPackage) ? null : dto.OobPackage.Trim(),
			string.IsNullOrWhiteSpace(dto.Permission) ? null : dto.Permission.Trim(),
			string.IsNullOrWhiteSpace(dto.NavUrl) ? null : dto.NavUrl.Trim(),
			hosted ? dto.DefinitionId : null,
			dto.ConfigVersion,
			hosted ? dto.Config?.Clone() : builtConfig,
			dto.ConfigurationTile)
		{
			Subscribes = SubscribedPackages(dto.Subscribes),
			UnreadUrl = string.IsNullOrWhiteSpace(dto.UnreadUrl) ? null : dto.UnreadUrl.Trim()
		};

		await registry.UpsertApplicationAsync(application);
		logger.LogInformation("Registered application '{Slug}' ({Kind}).", LogSanitizer.Sanitize(application.Slug), application.Kind);
		return Ok(ToDto(application));
	}

	[HttpDelete("{slug}")]
	[Authorize(Policy = PortalPermission.ApplicationsAdmin)]
	public async Task<IActionResult> Delete(string slug)
	{
		await registry.RemoveApplicationAsync(slug);
		logger.LogInformation("Removed application '{Slug}'.", LogSanitizer.Sanitize(slug));
		return Ok(new { deleted = true });
	}

	/// <summary>
	/// Runs a GET against the schema route through the same dispatcher the <c>/http</c> route uses,
	/// and confirms a successful, parseable-JSON response. Returns (ok, reason-when-not-ok).
	/// </summary>
	private async Task<(bool Ok, string Reason)> ValidateSchemaEndpointAsync(string schemaUrl)
	{
		var path = ToHandlerPath(schemaUrl);
		if (path is null)
		{
			return (false, "schema URL must be an /http handler route (e.g. http/chargen/schema).");
		}

		try
		{
			var result = await dispatcher.DispatchAsync("GET", path, string.Empty, [], HttpContext.RequestAborted);
			if (result is not HttpHandlerResult handled)
			{
				return (false, "no http_handler route is configured for that path.");
			}

			if (handled.Status is < 200 or >= 300)
			{
				return (false, $"handler returned HTTP {handled.Status}.");
			}

			try
			{
				using var _ = JsonDocument.Parse(handled.Body);
				return (true, string.Empty);
			}
			catch (JsonException ex)
			{
				return (false, $"response was not valid JSON ({ex.Message}).");
			}
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Schema endpoint validation threw for {SchemaUrl}.", LogSanitizer.Sanitize(schemaUrl));
			return (false, "the handler threw while producing the schema.");
		}
	}

	/// <summary>
	/// Converts a stored schema URL (relative, e.g. <c>http/chargen/schema</c> or <c>/http/chargen/schema</c>)
	/// into the dispatcher's path form (<c>/chargen/schema</c>). Returns null for non-/http inputs.
	/// </summary>
	private static string? ToHandlerPath(string schemaUrl)
	{
		var trimmed = schemaUrl.Trim().TrimStart('/');
		if (!trimmed.StartsWith("http/", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		var remainder = trimmed["http/".Length..];
		return string.IsNullOrWhiteSpace(remainder) ? null : $"/{remainder}";
	}

	private static IReadOnlyList<WidgetZone>? ParseZones(string[]? zones)
		=> zones is null || zones.Length == 0
			? null
			: ApplicationRegistryMapping.ZonesFromString(string.Join(",", zones));

	private static ApplicationDto ToDto(RegisteredApplication a) => new(
		a.Slug,
		a.DisplayName,
		a.Icon,
		a.Kind.ToString(),
		a.SchemaUrl,
		a.DataUrl,
		a.SubmitRoute,
		a.MinimumRole.ToString(),
		a.NavPlacement,
		(a.Zones ?? []).Select(z => z.ToString()).ToArray(),
		a.Order,
		a.OwningPackage,
		a.RenderKind,
		a.ComponentAssemblyUrl,
		a.ComponentTypeName,
		a.Scope,
		a.OobPackage,
		a.Permission,
		a.NavUrl,
		a.DefinitionId,
		a.ConfigVersion,
		Subscribes: [.. a.Subscribes],
		UnreadUrl: a.UnreadUrl);

	/// <summary>
	/// The package patterns an application declares, tidied: trimmed, without duplicates, anything
	/// <see cref="PlayPackageNames.IsPattern"/> refuses, or anything past <see cref="PlayPackageNames.MaxPatterns"/>.
	/// </summary>
	public static IReadOnlyList<string> SubscribedPackages(IEnumerable<string>? patterns) =>
		(patterns ?? [])
			.Select(pattern => pattern.Trim())
			.Where(PlayPackageNames.IsPattern)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Take(PlayPackageNames.MaxPatterns)
			.ToArray();
}
