using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Portal.Widgets;

namespace SharpMUSH.Library.Models.Portal.Applications;

/// <summary>Whether a registered application is a full-page route or a placeable widget.</summary>
public enum ApplicationKind
{
	/// <summary>A nav-linked full-page application at <c>/apps/{slug}</c>.</summary>
	Page,

	/// <summary>A schema-driven widget that can be placed into a layout zone.</summary>
	Widget
}

/// <summary>
/// Registry record (Area 21) linking a portal entry point — a full page or a zone widget — to the
/// softcode HTTP-handler endpoints that produce its Portal Schema Document, data, and action results.
/// System data, never visible to softcode; persisted by every database provider and travels with
/// backups. Identity is the <see cref="Slug"/> (unique, user-facing); renaming the slug re-keys the
/// record, exactly as the package registry keys on package id.
/// </summary>
/// <param name="Slug">URL-safe unique key. Page apps render at <c>/apps/{slug}</c>.</param>
/// <param name="DisplayName">Human-readable label shown in nav and the widget palette.</param>
/// <param name="Icon">Material icon name, or null for a default.</param>
/// <param name="Kind">Full-page (<see cref="ApplicationKind.Page"/>) or placeable widget.</param>
/// <param name="SchemaUrl">Relative HTTP-handler route returning the Portal Schema Document (e.g. <c>http/chargen/schema</c>).</param>
/// <param name="DataUrl">Optional relative route returning data values (view display / form prefill).</param>
/// <param name="SubmitRoute">Optional base relative route for the schema's POST actions.</param>
/// <param name="MinimumRole">Lowest <see cref="PortalRole"/> that may see the nav entry / open the route. The hierarchy means higher roles always qualify.</param>
/// <param name="NavPlacement">Nav section hint for Page apps, or null to hide from nav.</param>
/// <param name="Zones">Allowed layout zones for Widget apps, or null for none.</param>
/// <param name="Order">Sort order within nav / listings (ascending).</param>
/// <param name="OwningPackage">
/// Package id that installed this application (Area-20 application package), or null for a manually
/// registered application. When set, the package manager owns the record's lifecycle: uninstalling the
/// package removes it.
/// </param>
/// <param name="RenderKind">
/// How the client renders this application: <c>"Schema"</c> (default) drives the generic Area-21
/// schema/data renderer; <c>"Component"</c> loads a plugin-shipped compiled Blazor component by
/// <see cref="ComponentAssemblyUrl"/> + <see cref="ComponentTypeName"/> and renders it via
/// <c>&lt;DynamicComponent&gt;</c>. This is a general portal descriptor field, NOT a plugin contract — the
/// host/client reference zero plugin types and render the component purely by reflection/Type.
/// </param>
/// <param name="ComponentAssemblyUrl">
/// For <c>RenderKind == "Component"</c>: the relative URL the client fetches the UI assembly bytes from
/// (e.g. <c>api/plugins/{pluginId}/ui/{assembly}</c>). Null for Schema apps.
/// </param>
/// <param name="ComponentTypeName">
/// For <c>RenderKind == "Component"</c>: the full Type name to resolve out of the loaded assembly and hand
/// to <c>&lt;DynamicComponent&gt;</c>. Null for Schema apps.
/// </param>
/// <param name="Scope">
/// The layout scope a Widget app belongs to (e.g. <c>"play"</c>), so a page can list the game's own
/// panels for its zones and sidebar; null when the app is not tied to one scope.
/// </param>
/// <param name="OobPackage">
/// An OOB package name (e.g. <c>"weather.now"</c>) whose latest payload is the widget's data, in place
/// of <see cref="DataUrl"/>: the widget reads it from the play connection's OOB store and re-renders on
/// each push. Null for apps whose data comes over HTTP.
/// </param>
/// <param name="Permission">
/// A permission scope (e.g. <c>jobs.staff</c>) the viewer must hold, in addition to
/// <see cref="MinimumRole"/>, to see the nav entry and open the route; null when the role alone gates it.
/// </param>
/// <param name="NavUrl">
/// For Page apps: an optional relative route returning the app's own sidebar entries for the viewer
/// (groups of labelled links with counts), drawn in its nav section in place of the single app link.
/// </param>
/// <param name="ConfigurationTile">Optional private admin discovery metadata; omitted from the public catalog.</param>
public sealed record RegisteredApplication(
	string Slug,
	string DisplayName,
	string? Icon,
	ApplicationKind Kind,
	string SchemaUrl,
	string? DataUrl,
	string? SubmitRoute,
	PortalRole MinimumRole,
	string? NavPlacement,
	IReadOnlyList<WidgetZone>? Zones,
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
	System.Text.Json.JsonElement? Config = null,
	ApplicationConfigurationTile? ConfigurationTile = null)
{
	/// <summary>
	/// The play-connection packages the application receives through its
	/// <see cref="Play.IPlaySession"/>: exact names (<c>myapp.private</c>) or prefixes ending in <c>.*</c>
	/// (<c>myapp.*</c>). Empty receives lifecycle events only. Added in plugin contract 4.1.0.
	/// </summary>
	public IReadOnlyList<string> Subscribes { get; init; } = [];

	/// <summary>
	/// For Page apps: an optional relative route answering how many things in the app the viewer has not read yet,
	/// as <c>{"count": n}</c>. The portal shows it beside the app's nav entry, and the browser tab can count it.
	/// Null when the app keeps no unread count.
	/// </summary>
	public string? UnreadUrl { get; init; }
}

/// <summary>
/// String discriminator values for <see cref="RegisteredApplication.RenderKind"/>. Kept as constants
/// (not an enum) because the value travels as a plain string through the DTO and DB, and the default must
/// be a compile-time constant for the positional record's optional parameter.
/// </summary>
public static class ApplicationRenderKind
{
	/// <summary>Default: render via the generic Area-21 schema/data renderer.</summary>
	public const string Schema = "Schema";

	/// <summary>Render via a plugin-shipped compiled Blazor component loaded at runtime (operator-gated).</summary>
	public const string Component = "Component";

	/// <summary>Render a trusted plain UI package in the reusable Razor host.</summary>
	public const string Hosted = "Hosted";

	/// <summary>
	/// Render through the generic schema renderer from the portal builder's attributes, which the server serves at
	/// <c>api/built/{slug}</c>. The record's <c>Config</c> names the object holding them: <c>{"holder":"#12:345"}</c>.
	/// </summary>
	public const string Built = "Built";
}
