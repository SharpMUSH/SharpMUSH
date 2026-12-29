using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// A parsed and validated softcode package manifest (package.yaml, format 1.14
/// per decisions 20.11–20.20). Declarative desired state: objects to exist,
/// attributes they carry, and symbolic <c>{{refs}}</c> in place of dbrefs.
/// </summary>
/// <param name="Format">Manifest format version (missing in YAML = 1.0).</param>
/// <param name="Name">Package id slug (lowercase, hyphens, ≤64 chars), e.g. <c>myrddins-bbs</c>.</param>
/// <param name="Version">Package semantic version.</param>
/// <param name="Authors">Author display names.</param>
/// <param name="Description">Short human-readable description.</param>
/// <param name="License">License identifier (SPDX expression recommended), or null.</param>
/// <param name="Homepage">Project homepage / documentation URL, or null.</param>
/// <param name="Keywords">Search keywords for the browse UI (≤5 advisory).</param>
/// <param name="ConventionPrefix">Advisory attribute-name prefix (e.g. <c>BBS_</c>); not enforced.</param>
/// <param name="RequiresServer">The lowest SharpMUSH version the package runs on (lower-bound clauses only), or null. A server below it cannot apply the package.</param>
/// <param name="Replaces">Package id this package supersedes (rename continuity), or null.</param>
/// <param name="Conflicts">Packages that cannot be installed alongside this one.</param>
/// <param name="Dependencies">Packages this package requires, with version constraints.</param>
/// <param name="Configure"><c>{{?configure}}</c> parameters the installing admin supplies, keyed by name.</param>
/// <param name="Objects">Objects the package manages, in manifest order (empty for <see cref="PackageKind.Application"/> packages).</param>
/// <param name="Kind">Package kind: a softcode package (objects/attributes), an application package (a portal registration), or a plugin package (a compiled C# plugin).</param>
/// <param name="Application">The dynamic-application registration this package installs, when <see cref="Kind"/> is <see cref="PackageKind.Application"/>; otherwise null.</param>
/// <param name="Binary">The compiled plugin DLL(s) this package carries, when <see cref="Kind"/> is <see cref="PackageKind.Plugin"/>; otherwise null.</param>
/// <param name="Declarations">
/// The roles, permissions and categories the package declares, and its attribute entries (<c>attributes:</c>,
/// format 1.5), or null for none (see <see cref="Declared"/>).
/// </param>
/// <param name="Settings">The configuration options the package sets (<c>settings:</c>, format 1.3), or null for none.</param>
/// <param name="Locale">The locale the package's wiki pages are written in (<c>locale:</c>, format 1.4), canonical, or null for the game's <c>wiki_default_locale</c>.</param>
/// <param name="Wiki">The wiki pages the package ships (<c>wiki:</c>, format 1.4), or null for none.</param>
/// <param name="VerifiedServer">The newest SharpMUSH version the author tested on (<c>verified_server</c>, format 1.6), or null.</param>
/// <param name="MaximumServer">The newest SharpMUSH version the package runs on (<c>maximum_server</c>, format 1.6), or null for no limit.</param>
/// <param name="Plugins">
/// The plugins the package's code calls into (<c>plugins:</c>, format 1.7), by plugin id, or null for none. The package
/// installs only while each of them runs. An installed package blocks turning a required plugin off until the package is explicitly removed.
/// </param>
/// <param name="Category">
/// The group the package is listed under where packages are offered together, such as <c>Staff</c> (<c>category:</c>,
/// format 1.10), or null for none.
/// </param>
public sealed record PackageManifest(
	PackageFormatVersion Format,
	string Name,
	PackageVersion Version,
	IReadOnlyList<string> Authors,
	string Description,
	string? License,
	string? Homepage,
	IReadOnlyList<string> Keywords,
	string? ConventionPrefix,
	VersionConstraint? RequiresServer,
	string? Replaces,
	IReadOnlyList<PackageDependencySpec> Conflicts,
	IReadOnlyList<PackageDependencySpec> Dependencies,
	IReadOnlyDictionary<string, PackageConfigureSpec> Configure,
	IReadOnlyList<PackageObjectSpec> Objects,
	PackageKind Kind = PackageKind.Softcode,
	PackageApplicationSpec? Application = null,
	PackageBinarySpec? Binary = null,
	PackageDeclarations? Declarations = null,
	IReadOnlyList<PackageSettingSpec>? Settings = null,
	string? Locale = null,
	IReadOnlyList<PackageWikiPageSpec>? Wiki = null,
	PackageVersion? VerifiedServer = null,
	PackageVersionCeiling? MaximumServer = null,
	IReadOnlyList<string>? Plugins = null,
	string? Category = null)
{
	/// <summary>
	/// The name the package is listed under where people choose packages (<c>title:</c>, required from format 1.16),
	/// or null for a manifest of an earlier format.
	/// </summary>
	public string? Title { get; init; }

	/// <summary>
	/// Public display name for this package's wiki collection (<c>wiki_collection_name:</c>, format 1.13),
	/// or null for the package-id-derived fallback. Does not change collection identity or page ownership.
	/// </summary>
	public string? WikiCollectionName { get; init; }

	/// <summary>
	/// The package whose wiki collection lists this package's pages (<c>wiki_collection:</c>, format 1.36), one of
	/// <see cref="Dependencies"/>, or null when the pages are a collection of their own.
	/// </summary>
	public string? WikiCollection { get; init; }

	/// <summary>
	/// The declared wiki page used as the package collection entrance (<c>wiki_landing_page:</c>, format 1.14),
	/// or null for no entrance. This authored identity is separate from an installed page binding.
	/// </summary>
	public PackageWikiLandingPageSpec? WikiLandingPage { get; init; }

	/// <summary>
	/// Whether the package is a bridge (<c>bridge: true</c>, format 1.20): it joins two packages listed in
	/// <see cref="Dependencies"/>, and is listed beside the package it extends rather than on its own.
	/// </summary>
	public bool Bridge { get; init; }

	/// <summary>
	/// The group the package is listed under within its <see cref="Category"/>, such as <c>Fate</c>
	/// (<c>subcategory:</c>, format 1.20), or null for none.
	/// </summary>
	public string? Subcategory { get; init; }

	/// <summary>
	/// The preference groups the package declares (<c>preferences:</c>, format 1.21): settings each player chooses for
	/// themselves, kept on their account or character; null for none (see <see cref="PreferenceGroups"/>).
	/// </summary>
	public IReadOnlyList<PackagePreferenceGroupSpec>? Preferences { get; init; }

	/// <summary>The preference groups the package declares; never null.</summary>
	public IReadOnlyList<PackagePreferenceGroupSpec> PreferenceGroups => Preferences ?? [];

	/// <summary>
	/// The commands the package adds (<c>commands:</c>, format 1.24), each hooked to an attribute on one of its objects;
	/// null for none (see <see cref="AddedCommands"/>).
	/// </summary>
	public IReadOnlyList<PackageCommandSpec>? Commands { get; init; }

	/// <summary>The commands the package adds; never null.</summary>
	public IReadOnlyList<PackageCommandSpec> AddedCommands => Commands ?? [];

	/// <summary>
	/// The slots the package declares for other packages to fill (<c>slots:</c>, format 1.28); null for none (see
	/// <see cref="DeclaredSlots"/>).
	/// </summary>
	public IReadOnlyList<PackageSlotSpec>? Slots { get; init; }

	/// <summary>The slots the package declares; never null.</summary>
	public IReadOnlyList<PackageSlotSpec> DeclaredSlots => Slots ?? [];

	/// <summary>
	/// What the package puts in slots, its own or another package's or the server's (<c>contributes:</c>, format 1.28);
	/// null for none (see <see cref="Contributions"/>).
	/// </summary>
	public IReadOnlyList<PackageContributionSpec>? Contributes { get; init; }

	/// <summary>What the package puts in slots; never null.</summary>
	public IReadOnlyList<PackageContributionSpec> Contributions => Contributes ?? [];

	/// <summary>
	/// The stylesheets the package ships (format 1.28): <c>styles:</c> for its own portal content, then
	/// <c>global_styles:</c> for the whole portal (<see cref="PackageStyleFile.Global"/>); null for none (see
	/// <see cref="StyleFiles"/>).
	/// </summary>
	public IReadOnlyList<PackageStyleFile>? Styles { get; init; }

	/// <summary>Every stylesheet the package ships, scoped and global; never null.</summary>
	public IReadOnlyList<PackageStyleFile> StyleFiles => Styles ?? [];

	/// <summary>The <c>styles:</c> sheets as one sheet, in the order the package lists them, once read; null for none.</summary>
	public string? StyleSheet => Joined(StyleFiles.Where(file => !file.Global).ToList());

	/// <summary>The <c>global_styles:</c> sheets as one sheet, in the order the package lists them, once read; null for none.</summary>
	public string? GlobalStyleSheet => Joined(StyleFiles.Where(file => file.Global).ToList());

	private static string? Joined(IReadOnlyList<PackageStyleFile> files) => files.Count == 0 || files.Any(file => file.Css is null)
		? null
		: string.Join("\n", files.Select(file => file.Css));

	/// <summary>What the package ships: softcode objects, wiki pages, a portal application, a plugin.</summary>
	public PackageContents Contents =>
		(Objects.Count > 0 ? PackageContents.Softcode : PackageContents.None)
		| (WikiPages.Count > 0 ? PackageContents.Wiki : PackageContents.None)
		| (PackagedMapEffects.Count > 0 ? PackageContents.MapEffects : PackageContents.None)
		| Kind switch
		{
			PackageKind.Application => PackageContents.Application,
			PackageKind.Plugin => PackageContents.Plugin,
			PackageKind.Ui => PackageContents.Ui,
			PackageKind.Theme => PackageContents.Theme,
			PackageKind.LayoutStyle => PackageContents.LayoutStyle,
			PackageKind.SoundPack => PackageContents.SoundPack,
			PackageKind.ThemeStyle => PackageContents.ThemeStyle,
			PackageKind.TileMap => PackageContents.TileMap,
			_ => PackageContents.None
		};

	/// <summary>
	/// The portal themes the package ships (<c>themes:</c>, format 1.22), when <see cref="Kind"/> is
	/// <see cref="PackageKind.Theme"/>; otherwise null.
	/// </summary>
	public IReadOnlyList<PackageThemeSpec>? Themes { get; init; }

	/// <summary>The portal themes the package ships; never null.</summary>
	public IReadOnlyList<PackageThemeSpec> PortalThemes => Themes ?? [];

	/// <summary>
	/// The portal layout styles the package ships (<c>layout_styles:</c>, format 1.29), when <see cref="Kind"/> is
	/// <see cref="PackageKind.LayoutStyle"/>; otherwise null.
	/// </summary>
	public IReadOnlyList<PackageLayoutSpec>? Layouts { get; init; }

	/// <summary>The portal layout styles the package ships; never null.</summary>
	public IReadOnlyList<PackageLayoutSpec> PortalLayouts => Layouts ?? [];

	/// <summary>
	/// The sound packs the package ships (<c>sound_packs:</c>, format 1.30), when <see cref="Kind"/> is
	/// <see cref="PackageKind.SoundPack"/>; otherwise null.
	/// </summary>
	public IReadOnlyList<PackageSoundPackSpec>? SoundPacks { get; init; }

	/// <summary>The sound packs the package ships; never null.</summary>
	public IReadOnlyList<PackageSoundPackSpec> PackedSounds => SoundPacks ?? [];

	/// <summary>
	/// The theme style choices the package adds (<c>theme_styles:</c>, format 1.32), when <see cref="Kind"/> is
	/// <see cref="PackageKind.ThemeStyle"/>; otherwise null.
	/// </summary>
	public IReadOnlyList<PackageThemeStyleSpec>? StyleChoices { get; init; }

	/// <summary>The theme style choices the package adds; never null.</summary>
	public IReadOnlyList<PackageThemeStyleSpec> PackagedStyleChoices => StyleChoices ?? [];

	/// <summary>
	/// The tile sets the package ships (<c>tile_maps:</c>, format 1.33), when <see cref="Kind"/> is
	/// <see cref="PackageKind.TileMap"/>; otherwise null.
	/// </summary>
	public IReadOnlyList<PackageTileMapSpec>? TileMaps { get; init; }

	/// <summary>The tile sets the package ships; never null.</summary>
	public IReadOnlyList<PackageTileMapSpec> PackagedTileMaps => TileMaps ?? [];

	/// <summary>
	/// The kinds of effect the package brings for the World map (<c>map_effects:</c>, format 1.34), each known on a map as
	/// <c>package/id</c>; null for none (see <see cref="PackagedMapEffects"/>).
	/// </summary>
	public IReadOnlyList<MapEffectKind>? MapEffects { get; init; }

	/// <summary>The kinds of effect the package brings; never null.</summary>
	public IReadOnlyList<MapEffectKind> PackagedMapEffects => MapEffects ?? [];

	/// <summary>What the package declares beyond its objects; never null.</summary>
	public PackageDeclarations Declared => Declarations ?? PackageDeclarations.None;

	/// <summary>The wiki pages the package ships; never null.</summary>
	public IReadOnlyList<PackageWikiPageSpec> WikiPages => Wiki ?? [];

	/// <summary>
	/// The order of the categories this package pins on the wiki home (<c>pin_order:</c>, format 1.26), as category
	/// keys; null for none. They are placed after the categories the game had pinned before.
	/// </summary>
	public IReadOnlyList<string>? PinOrder { get; init; }

	/// <summary>
	/// The pictures the package's wiki pages and settings show (<c>images:</c>, format 1.26), by their path in the
	/// package; null for none (see <see cref="WikiImages"/>). Installing stores each with the game's media.
	/// </summary>
	public IReadOnlyList<PackageThemeImage>? Images { get; init; }

	/// <summary>The pictures the package's wiki pages and settings show; never null.</summary>
	public IReadOnlyList<PackageThemeImage> WikiImages => Images ?? [];

	/// <summary>The plugins the package needs running; never null.</summary>
	public IReadOnlyList<string> RequiredPlugins => Plugins ?? [];
}

/// <summary>What a package ships, as the package lists show it; a package may ship more than one.</summary>
[Flags]
public enum PackageContents
{
	None = 0,

	/// <summary>Objects and attributes.</summary>
	Softcode = 1,

	/// <summary>Wiki pages.</summary>
	Wiki = 2,

	/// <summary>A portal application registration.</summary>
	Application = 4,

	/// <summary>A compiled C# plugin.</summary>
	Plugin = 8,

	/// <summary>Portal interface code.</summary>
	Ui = 16,

	/// <summary>Portal themes.</summary>
	Theme = 32,

	/// <summary>Portal layout styles.</summary>
	LayoutStyle = 64,

	/// <summary>Sound packs for Play's sounds.</summary>
	SoundPack = 128,

	/// <summary>Choices for the theme editor's style settings.</summary>
	ThemeStyle = 256,

	/// <summary>Tile sets for the World map.</summary>
	TileMap = 512,

	/// <summary>Kinds of effect for the World map: weather, light and the like.</summary>
	MapEffects = 1024
}

/// <summary>
/// The kinds of package the manager installs. A <see cref="Softcode"/>
/// package creates objects and manages attributes (the original Area-20 model).
/// An <see cref="Application"/> package carries no objects of its own — it
/// registers a Dynamic Application (Area 21) in the portal and <c>depends</c>
/// on the softcode package that provides its HTTP-handler routes. A
/// <see cref="Plugin"/> package distributes a compiled C# plugin DLL: installing it verifies the carried binaries against
/// SHA-256 hashes in the manifest and, once the operator opts in (plugin code
/// runs in full server trust), deposits them into <c>plugins/&lt;id&gt;/</c> for
/// the plugin loader to pick up on the next boot.
/// </summary>
public enum PackageKind
{
	/// <summary>
	/// Objects and attributes (the default). Requires <c>objects:</c>, unless it ships wiki pages (a content pack) or kinds of map effect;
	/// forbids <c>application:</c>/<c>binaries:</c>.
	/// </summary>
	Softcode,

	/// <summary>A portal application registration. Requires <c>application:</c>; forbids <c>objects:</c>/<c>binaries:</c>.</summary>
	Application,

	/// <summary>A compiled C# plugin DLL. Requires <c>binaries:</c>; forbids <c>objects:</c>/<c>application:</c>.</summary>
	Plugin,

	/// <summary>Plain HTML/JavaScript definition with ui.json and hashed browser assets; no assembly.</summary>
	Ui,

	/// <summary>
	/// Portal themes (format 1.22): colours, style choices, a stylesheet and the pictures it shows. Requires
	/// <c>themes:</c>; forbids <c>objects:</c>, <c>application:</c>, <c>binaries:</c> and the game-content blocks.
	/// </summary>
	Theme,

	/// <summary>
	/// The game's own wiki (format 1.26): pages that install into the <c>game</c> collection, with their category pins
	/// on the wiki home beside the game's own, instead of a collection of the package's. Requires <c>wiki:</c>; forbids
	/// <c>objects:</c>, <c>application:</c>, <c>binaries:</c>, <c>themes:</c>, <c>commands:</c> and the keys that style
	/// a collection. At most one is installed in a game.
	/// </summary>
	Wiki,

	/// <summary>
	/// Portal layout styles (format 1.29), written <c>kind: layout_style</c>: which shell places the portal and its
	/// settings, and an optional stylesheet that applies while the layout style is on. Requires <c>layout_styles:</c>;
	/// forbids <c>objects:</c>, <c>application:</c>, <c>binaries:</c>, <c>themes:</c> and the game-content blocks.
	/// </summary>
	LayoutStyle,

	/// <summary>
	/// Sound packs (format 1.30), written <c>kind: sound_pack</c>: audio files a player can choose for Play's notification
	/// sounds and alert rules. Requires <c>sound_packs:</c>; forbids <c>objects:</c>, <c>application:</c>,
	/// <c>binaries:</c>, <c>themes:</c>, <c>layout_styles:</c> and the game-content blocks.
	/// </summary>
	SoundPack,

	/// <summary>
	/// Theme style choices (format 1.32), written <c>kind: theme_style</c>: new choices for the theme editor's one-part
	/// style settings (motion, selection, buttons, texture and the rest of <c>ThemeStyles.Extensible</c>), each with the
	/// CSS that applies while a theme has it. Requires <c>theme_styles:</c>; forbids <c>objects:</c>,
	/// <c>application:</c>, <c>binaries:</c>, <c>themes:</c>, <c>layout_styles:</c>, <c>sound_packs:</c> and the
	/// game-content blocks.
	/// </summary>
	ThemeStyle,

	/// <summary>
	/// Tile sets (format 1.33), written <c>kind: tile_map</c>: pictures and rules the World map draws a painted map's
	/// places with. Requires <c>tile_maps:</c>; forbids <c>objects:</c>, <c>application:</c>, <c>binaries:</c>,
	/// <c>themes:</c>, <c>layout_styles:</c>, <c>sound_packs:</c>, <c>theme_styles:</c> and the game-content blocks.
	/// </summary>
	TileMap
}

/// <summary>How a manifest writes each <see cref="PackageKind"/>: one lower-case word, or snake_case for two.</summary>
public static class PackageKindNames
{
	/// <summary>The kind as <c>kind:</c> writes it, such as <c>theme</c> or <c>layout_style</c>.</summary>
	public static string Text(PackageKind kind) => kind switch
	{
		PackageKind.LayoutStyle => "layout_style",
		PackageKind.SoundPack => "sound_pack",
		PackageKind.ThemeStyle => "theme_style",
		PackageKind.TileMap => "tile_map",
		_ => kind.ToString().ToLowerInvariant()
	};

	/// <summary>
	/// Whether a package of this kind ships only what its own block lists (themes, layout styles, sounds, style choices or
	/// tile sets), and nothing that installs into the game's objects, settings or wiki.
	/// </summary>
	public static bool ShipsOneBlock(PackageKind kind) => kind is PackageKind.Theme or PackageKind.LayoutStyle or PackageKind.SoundPack
		or PackageKind.ThemeStyle or PackageKind.TileMap;

	/// <summary>Every kind, as <c>kind:</c> writes it, in declaration order.</summary>
	public static IReadOnlyList<string> All { get; } = Enum.GetValues<PackageKind>().Select(Text).ToList();

	/// <summary>The kind <paramref name="text"/> names, ignoring case; false for anything else.</summary>
	public static bool TryParse(string text, out PackageKind kind)
	{
		foreach (var candidate in Enum.GetValues<PackageKind>())
		{
			if (string.Equals(Text(candidate), text.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				kind = candidate;
				return true;
			}
		}

		kind = PackageKind.Softcode;
		return false;
	}
}

/// <summary>
/// The binary payload a <see cref="PackageKind.Plugin"/> package carries: the
/// hashed plugin DLL(s) (and optional dependency assemblies / <c>plugin.json</c>)
/// shipped alongside <c>package.yaml</c> in the package source, plus the minimum
/// server/plugin-contract version they were built against. Each file is verified
/// against its declared SHA-256 at install time; any mismatch rejects the apply.
/// </summary>
/// <param name="MinServerVersion">Minimum SharpMUSH server / plugin-contract version the binaries require; the install refuses an older server.</param>
/// <param name="Files">The carried files, in manifest order. At least one must be present.</param>
public sealed record PackageBinarySpec(
	VersionConstraint MinServerVersion,
	IReadOnlyList<PackageBinaryFile> Files);

/// <summary>One carried binary file and the SHA-256 the installer must verify it against.</summary>
/// <param name="FileName">File name relative to the package source directory (no path separators — a flat manifest of files to deposit into <c>plugins/&lt;id&gt;/</c>).</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the file's bytes; the install rejects a mismatch.</param>
public sealed record PackageBinaryFile(string FileName, string Sha256);

/// <summary>
/// The portal registration an application package installs: it maps one-to-one
/// onto a <c>RegisteredApplication</c> in the Area-21 application registry, but
/// its string fields may carry <c>{{?configure}}</c>/<c>{{$well_known}}</c>/
/// <c>{{dependency/ref}}</c> refs that are resolved at apply time, so the
/// installing admin can tune role, placement, and endpoints per game.
/// </summary>
/// <param name="Slug">URL-safe unique key; the application renders at <c>/apps/{slug}</c>. Defaults to the package id.</param>
/// <param name="DisplayName">Human-readable label shown in nav and the widget palette.</param>
/// <param name="Icon">Material icon name, or null for a default.</param>
/// <param name="Kind">Full-page (<c>page</c>) or placeable widget (<c>widget</c>).</param>
/// <param name="SchemaUrl">Relative HTTP-handler route returning the Portal Schema Document (e.g. <c>http/chargen/schema</c>).</param>
/// <param name="DataUrl">Optional relative route returning data values (view display / form prefill).</param>
/// <param name="SubmitRoute">Optional base relative route for the schema's POST actions.</param>
/// <param name="MinimumRole">Lowest portal role that may see the nav entry / open the route (may be a configure ref, resolved at apply).</param>
/// <param name="NavPlacement">Nav section hint for page apps, or null to hide from nav.</param>
/// <param name="Zones">Allowed layout zones for widget apps, or null/empty for none.</param>
/// <param name="Order">Sort order within nav / listings.</param>
/// <param name="Scope">Layout scope the widget belongs to (e.g. <c>play</c>), or null.</param>
/// <param name="OobPackage">OOB package whose latest payload is the widget's data (e.g. <c>weather.now</c>), or null.</param>
/// <param name="Permission">Permission scope the viewer must hold, besides <paramref name="MinimumRole"/> (may be a configure ref), or null.</param>
/// <param name="NavUrl">Relative route returning the page app's own sidebar entries for the viewer, or null.</param>
/// <param name="ConfigurationTile">Optional private configuration discovery metadata (format 1.11).</param>
public sealed record PackageApplicationSpec(
	string Slug,
	string DisplayName,
	string? Icon,
	PackageApplicationDisplay Kind,
	string SchemaUrl,
	string? DataUrl,
	string? SubmitRoute,
	string MinimumRole,
	string? NavPlacement,
	IReadOnlyList<string> Zones,
	int Order,
	string? Scope = null,
	string? OobPackage = null,
	string? Permission = null,
	string? NavUrl = null,
	SharpMUSH.Library.Models.Portal.Applications.ApplicationConfigurationTile? ConfigurationTile = null)
{
	/// <summary>
	/// Relative route answering how many things in the page app the viewer has not read, as <c>{"count": n}</c>, or
	/// null (format 1.31).
	/// </summary>
	public string? UnreadUrl { get; init; }
}

/// <summary>How an application surfaces in the portal (mirrors <c>ApplicationKind</c>).</summary>
public enum PackageApplicationDisplay
{
	/// <summary>A nav-linked full-page application at <c>/apps/{slug}</c>.</summary>
	Page,

	/// <summary>A schema-driven widget that can be placed into a layout zone.</summary>
	Widget
}

/// <summary>
/// The manifest format version (decision 20.17). Consumers warn on a newer
/// minor and reject a newer major (the Python Metadata-Version rule).
/// </summary>
/// <param name="Major">Major format version; unknown majors are rejected.</param>
/// <param name="Minor">Minor format version; unknown minors warn and proceed.</param>
public sealed record PackageFormatVersion(int Major, int Minor)
{
	/// <summary>The format version this parser implements.</summary>
	public static PackageFormatVersion Supported { get; } = new(1, 36);

	public override string ToString() => Minor == 0 ? $"{Major}" : $"{Major}.{Minor}";
}

/// <summary>A dependency (or conflict) declaration on another package.</summary>
/// <param name="PackageId">The other package's id slug.</param>
/// <param name="Constraint">Version constraint the other package must satisfy.</param>
/// <param name="Source">Optional hint for where to obtain a dependency when it is not installed (unused for conflicts).</param>
public sealed record PackageDependencySpec(
	string PackageId,
	VersionConstraint Constraint,
	PackageSourceHint? Source = null);

/// <summary>
/// Tells an installer where a package can be obtained: a git repo, optionally
/// narrowed to a directory within it and a branch. Used by dependency
/// resolution to offer "requires who-where — fetch it from here?" instead of
/// a dead-end error when a dependency is not installed.
/// </summary>
/// <param name="Repo">Git repo URL (https or ssh).</param>
/// <param name="Path">Directory of the package within the repo (for monorepos), or null for the repo root.</param>
/// <param name="Branch">Branch to install from, or null for the remote's default branch.</param>
public sealed record PackageSourceHint(string Repo, string? Path, string? Branch)
{
	/// <summary>
	/// The one of <paramref name="remotes"/> this hint names, or null when none does or several could. A remote on the
	/// hinted branch comes first; one that names no branch follows its repository's default one, and serves the hint too,
	/// since the version constraint still decides.
	/// </summary>
	public PackageRemoteRecord? RemoteAmong(IEnumerable<PackageRemoteRecord> remotes)
	{
		var repository = remotes.Where(r => IsRepository(r.Url)).ToArray();
		if (Branch is null) return repository is [var only] ? only : null;
		var onBranch = repository.Where(r => Same(r.Branch ?? "", Branch)).ToArray();
		var matching = onBranch.Length > 0 ? onBranch : repository.Where(r => string.IsNullOrEmpty(r.Branch)).ToArray();
		return matching is [var match] ? match : null;
	}

	private bool IsRepository(string url)
		=> Same(url, Repo) || OfficialPackageRemote.IsLibrary(url) && OfficialPackageRemote.IsLibrary(Repo);

	private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Declares a <c>{{?configure}}</c> parameter: a value the installing admin
/// is prompted for during review (decision 20.19).
/// </summary>
/// <param name="Key">The ref name used in the manifest (lowercase).</param>
/// <param name="Label">Human-readable prompt shown to the installing admin.</param>
/// <param name="Type">Value type; only dbref-typed refs may appear in parent/location/destination.</param>
/// <param name="Default">Optional default value (forbidden for dbref type).</param>
public sealed record PackageConfigureSpec(
	string Key,
	string Label,
	PackageConfigureType Type = PackageConfigureType.Dbref,
	string? Default = null);

/// <summary>Value types a configure parameter may declare.</summary>
public enum PackageConfigureType
{
	Dbref,
	String,
	Number,
	Boolean
}

/// <summary>
/// An object the package manages. Two modes: a <em>created</em> object (the
/// package creates and owns it, with <see cref="Type"/>/<see cref="Name"/>/
/// structure), or an <em>attach</em> object (decision 20.3 cross-object
/// attribute ownership — when <see cref="Target"/> is set the object already
/// exists, e.g. <c>{{$http_handler}}</c>, and the package only manages the
/// declared attributes on it: it is never created, restructured, or
/// destroyed).
/// </summary>
/// <param name="Ref">Abstract intra-package name (lowercase); other objects reference it as <c>{{ref}}</c>.</param>
/// <param name="Type">The game object type to create (placeholder for attach objects).</param>
/// <param name="Name">In-game object name (empty for attach objects).</param>
/// <param name="Target">Attach mode: an existing object (<c>{{$well_known}}</c> or <c>{{?configure}}</c>) to manage attributes on, or null for a created object.</param>
/// <param name="Parent">Optional @parent, as a symbolic ref (created objects only).</param>
/// <param name="Location">Where the object lives: required for exits (source room), optional for things/players, forbidden for rooms.</param>
/// <param name="Destination">Exit destination; exits only.</param>
/// <param name="PreviousRefs">Former ref names of this object (rename continuity across versions, decision 20.15).</param>
/// <param name="Flags">Flag names to set on the object.</param>
/// <param name="Powers">Power names to set on the object.</param>
/// <param name="Locks">Lock values keyed by lock type name.</param>
/// <param name="Attributes">Attributes to set, keyed by attribute name.</param>
public sealed record PackageObjectSpec(
	string Ref,
	PackageObjectType Type,
	string Name,
	PackageRef? Target,
	PackageRef? Parent,
	PackageRef? Location,
	PackageRef? Destination,
	IReadOnlyList<string> PreviousRefs,
	IReadOnlyList<string> Flags,
	IReadOnlyList<string> Powers,
	IReadOnlyDictionary<string, string> Locks,
	IReadOnlyDictionary<string, PackageAttributeSpec> Attributes)
{
	/// <summary>True when this entry manages attributes on an existing object rather than creating one.</summary>
	public bool IsAttach => Target is not null;

	/// <summary>
	/// The staff level the object works at (<c>privilege:</c>, format 1.25), or null for none. The installer gives it the
	/// role that level is on this game (<see cref="PackagePrivileges.RoleFor"/>), and gives it again when the game
	/// changes its staff roles.
	/// </summary>
	public PackagePrivilege? Privilege { get; init; }
}

/// <summary>
/// The staff level a package object needs, named by its job so one manifest works whichever staff roles a game uses
/// (<see cref="Authorization.StaffLevelSets"/>).
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<PackagePrivilege>))]
public enum PackagePrivilege
{
	/// <summary>Runs the game: the level just below God. Wizard, or Immortal under RhostMUSH's levels.</summary>
	Admin,

	/// <summary>Staff below the administrators. Royalty, or Wizard (RhostMUSH's Royalty) under RhostMUSH's levels.</summary>
	Staff,

	/// <summary>Builds the grid. Builder, or Architect under RhostMUSH's levels.</summary>
	Builder
}

/// <summary>Which role each <see cref="PackagePrivilege"/> is on a game, by its set of staff roles.</summary>
public static class PackagePrivileges
{
	/// <summary>The manifest spelling of each level.</summary>
	public static string Name(PackagePrivilege privilege) => privilege switch
	{
		PackagePrivilege.Admin => "admin",
		PackagePrivilege.Staff => "staff",
		_ => "builder"
	};

	/// <summary>The level a manifest names, or null for none of them.</summary>
	public static PackagePrivilege? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
	{
		"admin" => PackagePrivilege.Admin,
		"staff" => PackagePrivilege.Staff,
		"builder" => PackagePrivilege.Builder,
		_ => null
	};

	/// <summary>The role <paramref name="privilege"/> is on a game using the staff roles <paramref name="set"/>.</summary>
	public static string RoleFor(PackagePrivilege privilege, string set) => (privilege, set == Authorization.StaffLevelSets.RhostMUSH) switch
	{
		(PackagePrivilege.Admin, false) => Authorization.BuiltInRoles.WizardSlug,
		(PackagePrivilege.Admin, true) => Authorization.BuiltInRoles.ImmortalSlug,
		(PackagePrivilege.Staff, false) => Authorization.BuiltInRoles.RoyaltySlug,
		(PackagePrivilege.Staff, true) => Authorization.BuiltInRoles.WizardSlug,
		(_, false) => Authorization.BuiltInRoles.BuilderSlug,
		(_, true) => Authorization.BuiltInRoles.ArchitectSlug
	};

	/// <summary>Every role <paramref name="privilege"/> can be, across the sets of staff roles.</summary>
	public static IReadOnlyList<string> RolesOf(PackagePrivilege privilege)
		=> [RoleFor(privilege, Authorization.StaffLevelSets.SharpMUSH), RoleFor(privilege, Authorization.StaffLevelSets.RhostMUSH)];
}

/// <summary>Game object types a package may create.</summary>
public enum PackageObjectType
{
	Thing,
	Room,
	Exit,
	Player
}

/// <summary>An attribute a package sets on an object.</summary>
/// <param name="Value">Attribute value; may contain symbolic refs resolved at apply time.</param>
/// <param name="Flags">Attribute flag names to set.</param>
public sealed record PackageAttributeSpec(string Value, IReadOnlyList<string> Flags);
