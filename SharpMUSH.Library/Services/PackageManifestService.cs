using System.Globalization;
using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Widgets;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Parses package.yaml manifests (format 1.14, decisions 20.11–20.20) and
/// index.yaml repo listings into validated models. Deserializes to a generic
/// node graph and hand-maps so every issue carries a precise document path,
/// and so shorthand forms (attribute value as a bare string, dependency as a
/// bare id) are supported.
/// </summary>
public partial class PackageManifestService : IPackageManifestService
{
	private static readonly IDeserializer Deserializer = new DeserializerBuilder().WithDuplicateKeyChecking().Build();
	private static readonly IDeserializer TypedOptionDeserializer = new DeserializerBuilder().WithDuplicateKeyChecking().WithAttemptingUnquotedStringTypeDeserialization().Build();

	private static readonly IReadOnlySet<string> KnownManifestKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"format", "package", "title", "version", "authors", "description", "license", "homepage", "keywords",
		"category", "subcategory", "bridge", "wiki_collection_name", "wiki_collection", "wiki_landing_page",
		"convention_prefix", "requires_server", "verified_server", "maximum_server", "replaces", "conflicts", "depends", "configure", "objects",
		"kind", "application", "binaries", "categories", "permissions", "roles", "settings", "locale", "wiki", "plugins",
		"attributes", "grants", "wiki_properties", "preferences", "themes", "layout_styles", "sound_packs", "theme_styles", "tile_maps", "commands", "pin_order", "images", "slots", "contributes", "styles", "global_styles", "map_effects"
	};

	private static readonly IReadOnlySet<string> KnownBinaryFileKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"file", "sha256"
	};

	[GeneratedRegex("^[0-9a-fA-F]{64}$")]
	private static partial Regex Sha256Regex();

	private static readonly IReadOnlySet<string> KnownApplicationKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"slug", "display_name", "icon", "type", "schema_url", "data_url", "submit_route",
		"minimum_role", "nav_placement", "zones", "order", "scope", "oob_package", "permission", "nav_url", "configuration_tile", "unread_url"
	};

	private static readonly IReadOnlySet<string> ReservedManifestKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"provides", "recommends", "suggests"
	};

	private static readonly IReadOnlySet<string> KnownObjectKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"ref", "type", "name", "target", "parent", "location", "destination", "previous_refs",
		"flags", "powers", "locks", "attributes", "privilege", FunctionInvocationLimitKey
	};

	private static readonly IReadOnlySet<string> AttachForbiddenKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"type", "name", "parent", "location", "destination", "previous_refs", "flags", "powers", "locks", "privilege"
	};

	private const int MaxPackageIdLength = 64;
	private const int MaxKeywords = 5;
	private const int MaxCategoryLength = 40;
	/// <summary>The longest <c>title:</c> a manifest may give, after its spaces are collapsed.</summary>
	public const int MaxTitleLength = 60;

	[GeneratedRegex("^[a-z][a-z0-9-]*$")]
	private static partial Regex PackageSlugRegex();

	[GeneratedRegex("^[a-z_][a-z0-9_]*$")]
	private static partial Regex RefNameRegex();

	[GeneratedRegex(@"^\S+$")]
	private static partial Regex AttributeNameRegex();

	private readonly IReadOnlySet<string> _wellKnownRefs;

	public PackageManifestService() : this([])
	{
	}

	/// <summary>
	/// Creates a parser whose well-known ref set is the built-in
	/// <see cref="WellKnownRefs.All"/> extended with server-configured names.
	/// </summary>
	public PackageManifestService(IEnumerable<string> additionalWellKnownRefs)
	{
		var set = new HashSet<string>(WellKnownRefs.All, StringComparer.Ordinal);
		set.UnionWith(additionalWellKnownRefs.Select(r => r.ToLowerInvariant()));
		_wellKnownRefs = set;
	}

	public PackageManifestResult<ParsedPackageManifest> ParseManifest(string yaml)
	{
		var issues = new List<PackageManifestIssue>();

		if (!TryDeserialize(yaml, issues, out var root))
		{
			return new PackageManifestFailure(issues);
		}

		if (root is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error("", "Manifest must be a YAML mapping."));
			return new PackageManifestFailure(issues);
		}

		var doc = Normalize(map);
		foreach (var key in doc.Keys.Where(k => !KnownManifestKeys.Contains(k)))
		{
			issues.Add(ReservedManifestKeys.Contains(key)
				? PackageManifestIssue.Warning(key, $"'{key}' is reserved for a future format version and is ignored.")
				: PackageManifestIssue.Warning(key, $"Unknown key '{key}' is ignored."));
		}

		var format = ReadFormat(doc, issues);

		var name = RequireString(doc, "package", issues);
		if (name is not null && (!PackageSlugRegex().IsMatch(name) || name.Length > MaxPackageIdLength))
		{
			issues.Add(PackageManifestIssue.Error("package",
				$"'{name}' is not a valid package id (lowercase letters, digits, hyphens; must start with a letter; max {MaxPackageIdLength} chars)."));
		}
		else if (name == PackageSlotNames.Engine)
		{
			issues.Add(PackageManifestIssue.Error("package",
				$"'{name}' is reserved for the server's own slots ({name}.*); choose another package id."));
		}
		else if (name == BuiltInPreferences.PackageId)
		{
			issues.Add(PackageManifestIssue.Error("package",
				$"'{name}' is reserved for the portal's own preferences; choose another package id."));
		}

		var title = ReadTitle(doc, format, issues);
		var version = ReadVersion(doc, issues);
		var authors = ReadStringList(doc, "authors", issues);
		var description = OptionalString(doc, "description", issues) ?? "";
		var license = OptionalString(doc, "license", issues);
		var homepage = OptionalString(doc, "homepage", issues);
		var keywords = ReadStringList(doc, "keywords", issues);
		if (keywords.Count > MaxKeywords)
		{
			issues.Add(PackageManifestIssue.Warning("keywords",
				$"{keywords.Count} keywords listed; at most {MaxKeywords} are used by the browse UI."));
		}

		var category = ReadCategory(doc, format, issues);
		var subcategory = ReadSubcategory(doc, format, issues);
		var wikiCollectionName = ReadWikiCollectionName(doc, format, issues);
		var conventionPrefix = OptionalString(doc, "convention_prefix", issues);
		var requiresServer = ReadConstraintField(doc, "requires_server", issues);
		var (verifiedServer, maximumServer) = ReadServerRange(doc, requiresServer, issues);

		var replaces = OptionalString(doc, "replaces", issues);
		if (replaces is not null && (!PackageSlugRegex().IsMatch(replaces) || replaces == name))
		{
			issues.Add(PackageManifestIssue.Error("replaces",
				replaces == name ? "A package cannot replace itself." : $"'{replaces}' is not a valid package id."));
		}

		var dependencies = ReadRelations(doc, "depends", name, allowSource: true, issues);
		var wikiCollection = ReadWikiCollection(doc, format, dependencies, issues);
		var conflicts = ReadRelations(doc, "conflicts", name, allowSource: false, issues);
		foreach (var conflict in conflicts.Where(c => dependencies.Any(d => d.PackageId == c.PackageId)))
		{
			issues.Add(PackageManifestIssue.Error("conflicts",
				$"'{conflict.PackageId}' is listed in both 'depends' and 'conflicts'."));
		}

		var bridge = ReadBridge(doc, format, dependencies, issues);
		var plugins = ReadPlugins(doc, issues);

		var configure = ReadConfigure(doc, issues);

		var kind = ReadKind(doc, issues);
		var themes = ReadThemes(doc, kind, format, issues);
		var layouts = ReadLayouts(doc, kind, format, issues);
		var soundPacks = ReadSoundPacks(doc, kind, format, issues);
		var styleChoices = ReadStyleChoices(doc, kind, format, issues);
		var tileMaps = ReadTileMaps(doc, kind, format, issues);
		var mapEffects = ReadMapEffects(doc, kind, format, issues);
		CheckWikiKind(doc, kind, format, issues);

		// A softcode package requires objects and forbids an application/binaries
		// block, unless it ships wiki pages or kinds of map effect: a content pack may be nothing else. An
		// application package is the mirror — it registers a portal app and carries
		// no objects of its own; a plugin package carries a compiled DLL and no
		// softcode at all. Read each block so every issue is reported, but gate the
		// requirement/forbidden checks on the declared kind.
		var contentPack = doc.GetValueOrDefault("wiki") is List<object> { Count: > 0 } && !doc.ContainsKey("objects")
			|| doc.GetValueOrDefault("map_effects") is List<object> { Count: > 0 } && format.Major == MapEffectsFormat.Major && format.Minor >= MapEffectsFormat.Minor && !doc.ContainsKey("objects");
		var objects = kind == PackageKind.Softcode
			? contentPack ? [] : ReadObjects(doc, format, issues)
			: ReadNoObjects(doc, kind, issues);
		// Legacy manifest scalars retain their original parsing contract. Only new option
		// declarations infer unquoted scalar types, so malformed permissions cannot lose their gate.
		if (format.Major == 1 && format.Minor >= ConfigurationOptionsFormat.Minor
			&& doc.GetValueOrDefault("application") is Dictionary<object, object> applicationFields
			&& applicationFields.GetValueOrDefault("configuration_tile") is Dictionary<object, object> tileFields
			&& tileFields.ContainsKey("options"))
		{
			if (!TryDeserialize(yaml, issues, out var typedRoot, typedOptions: true)) return new PackageManifestFailure(issues);
			if (typedRoot is Dictionary<object, object> typedDocument
				&& typedDocument.GetValueOrDefault("application") is Dictionary<object, object> typedApplication
				&& typedApplication.GetValueOrDefault("configuration_tile") is Dictionary<object, object> typedTile)
				tileFields["options"] = typedTile.GetValueOrDefault("options")!;
		}
		var application = ReadApplication(doc, name, kind, format, issues);
		var binary = ReadBinaries(doc, kind, issues);
		var declarations = ReadDeclarations(doc, kind, issues);
		ValidateDeclarations(declarations, issues);
		if (ReadAttributeEntries(doc, kind, format, issues) is { Count: > 0 } attributeEntries)
		{
			declarations = declarations with { Attributes = attributeEntries };
		}

		if (ReadGrants(doc, kind, format, declarations, issues) is { Count: > 0 } grants)
		{
			declarations = declarations with { Grants = grants };
		}

		if (ReadWikiProperties(doc, kind, format, issues) is { Count: > 0 } wikiProperties)
		{
			declarations = declarations with { WikiProperties = wikiProperties };
		}

		var preferences = ReadPreferences(doc, format, issues);
		var commands = ReadCommands(doc, kind, format, objects, issues);
		var slots = ReadSlots(doc, kind, format, version, objects, issues);
		var contributions = ReadContributions(doc, name, kind, format, objects, slots, issues);
		var settings = ReadSettings(doc, kind, issues);
		var locale = ReadLocale(doc, issues);
		var wiki = ReadWiki(doc, kind, format, declarations, dependencies.Count > 0, issues);
		var (pinOrder, rankedWiki) = ReadPinOrder(doc, format, wiki, issues);
		wiki = rankedWiki;
		var wikiLandingPage = ReadWikiLandingPage(doc, format, kind, wiki, issues);
		var images = ReadImages(doc, kind, format, issues);
		var styles = ReadStyles(doc, kind, format, issues);

		ValidateRefs(objects, application, configure, dependencies, settings, wiki, issues);

		if (issues.Any(i => i.Severity == PackageManifestIssueSeverity.Error))
		{
			return new PackageManifestFailure(issues);
		}

		var manifest = new PackageManifest(
			format,
			name!,
			version!,
			authors,
			description,
			license,
			homepage,
			keywords,
			conventionPrefix,
			requiresServer,
			replaces,
			conflicts,
			dependencies,
			configure,
			objects,
			kind,
			application,
			binary,
			declarations.IsEmpty ? null : declarations,
			settings.Count == 0 ? null : settings,
			locale,
			wiki.Count == 0 ? null : wiki,
			verifiedServer,
			maximumServer,
			plugins.Count == 0 ? null : plugins,
			category)
		{
			Title = title,
			WikiCollectionName = wikiCollectionName,
			WikiCollection = wikiCollection,
			WikiLandingPage = wikiLandingPage,
			Bridge = bridge,
			Subcategory = subcategory,
			Preferences = preferences.Count == 0 ? null : preferences,
			Commands = commands.Count == 0 ? null : commands,
			Slots = slots.Count == 0 ? null : slots,
			Contributes = contributions.Count == 0 ? null : contributions,
			Themes = themes.Count == 0 ? null : themes,
			Layouts = layouts.Count == 0 ? null : layouts,
			SoundPacks = soundPacks.Count == 0 ? null : soundPacks,
			StyleChoices = styleChoices.Count == 0 ? null : styleChoices,
			TileMaps = tileMaps.Count == 0 ? null : tileMaps,
			PinOrder = pinOrder.Count == 0 ? null : pinOrder,
			Images = images.Count == 0 ? null : images,
			Styles = styles.Count == 0 ? null : styles,
			MapEffects = mapEffects.Count == 0 ? null : mapEffects
		};

		return new ParsedPackageManifest(manifest, issues);
	}

	/// <summary>
	/// Reads <c>plugins:</c> (format 1.7): the ids of the plugins the package's code calls into, such as <c>scene</c>
	/// for a package that runs <c>+scene</c> or <c>scenewhere()</c>. A plugin id is a package id, so it is held to the
	/// same rule.
	/// </summary>
	private static IReadOnlyList<string> ReadPlugins(Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		var plugins = new List<string>();
		foreach (var id in ReadStringList(doc, "plugins", issues).Select(id => id.Trim().ToLowerInvariant()))
		{
			if (!PackageSlugRegex().IsMatch(id) || id.Length > MaxPackageIdLength)
			{
				issues.Add(PackageManifestIssue.Error("plugins", $"'{id}' is not a valid plugin id."));
				continue;
			}

			if (plugins.Contains(id))
			{
				issues.Add(PackageManifestIssue.Warning("plugins", $"Plugin '{id}' is listed twice."));
				continue;
			}

			plugins.Add(id);
		}

		return plugins;
	}

	/// <summary>The first format that requires <c>title:</c>; below it the key is ignored.</summary>
	public static PackageFormatVersion TitleFormat { get; } = new(1, 16);

	/// <summary>
	/// Reads <c>title:</c> (format 1.16): the name people choose the package by, such as <c>Bulletin boards</c> for
	/// <c>bboards</c>. Required from that format, so every listing can show it; spaces are collapsed.
	/// </summary>
	private static string? ReadTitle(
		Dictionary<string, object?> doc, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (format.Major == TitleFormat.Major && format.Minor < TitleFormat.Minor)
		{
			if (doc.ContainsKey("title"))
			{
				issues.Add(PackageManifestIssue.Warning("title",
					$"'title' needs format {TitleFormat} or later and is ignored; set format: \"{TitleFormat}\"."));
			}

			return null;
		}

		var title = NormalizeTitle(OptionalString(doc, "title", issues) ?? "");
		if (title.Length == 0)
		{
			issues.Add(PackageManifestIssue.Error("title",
				$"'title' is required from format {TitleFormat}: the name the package is listed under, such as \"Bulletin boards\"."));
			return null;
		}

		if (title.Length > MaxTitleLength)
		{
			issues.Add(PackageManifestIssue.Error("title",
				$"'title' is {title.Length} characters long; at most {MaxTitleLength} are allowed."));
			return null;
		}

		return title;
	}

	/// <summary>A title as the manifest stores it: trimmed, with each run of spaces made one.</summary>
	public static string NormalizeTitle(string title) => string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	/// <summary>The first format in which <c>category:</c> means something; below it the key is ignored.</summary>
	public static PackageFormatVersion CategoryFormat { get; } = new(1, 10);

	/// <summary>The first format that supports application configuration discovery tiles.</summary>
	public static PackageFormatVersion ConfigurationTileFormat { get; } = new(1, 11);

	public static PackageFormatVersion ConfigurationOptionsFormat { get; } = new(1, 12);

	/// <summary>The first format that supports an authored public wiki collection label.</summary>
	public static PackageFormatVersion WikiCollectionNameFormat { get; } = new(1, 13);

	/// <summary>The first format in which <c>wiki_collection:</c> means something; below it the key is ignored.</summary>
	public static PackageFormatVersion WikiCollectionFormat { get; } = new(1, 36);

	/// <summary>The format from which a page may be a subpage, with <c>/</c> in its slug.</summary>
	public static PackageFormatVersion WikiSubpagesFormat { get; } = new(1, 36);

	/// <summary>
	/// Reads <c>wiki_collection:</c> (format 1.36): the package in <c>depends:</c> whose wiki collection lists this
	/// package's pages. The name and the entrance of a collection belong to the package it is named after.
	/// </summary>
	private static string? ReadWikiCollection(Dictionary<string, object?> doc, PackageFormatVersion format,
		IReadOnlyList<PackageDependencySpec> dependencies, List<PackageManifestIssue> issues)
	{
		const string key = "wiki_collection";
		if (!doc.TryGetValue(key, out var node)) return null;
		if (IsBefore(format, WikiCollectionFormat))
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'{key}' needs format {WikiCollectionFormat} or later and is ignored; set format: {WikiCollectionFormat}."));
			return null;
		}

		if (node is not string text || !dependencies.Any(dependency => dependency.PackageId == text))
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' must name a package listed in 'depends'."));
			return null;
		}

		foreach (var own in new[] { "wiki_collection_name", "wiki_landing_page" }.Where(doc.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error(own, $"The pages are listed in the collection of '{text}', which has its own '{own}'. Remove '{own}' or '{key}'."));
		}

		return text;
	}

	private static string? ReadWikiCollectionName(
		Dictionary<string, object?> doc, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		const string key = "wiki_collection_name";
		const int maxLength = 100;
		if (!doc.TryGetValue(key, out var node)) return null;
		// Earlier formats ignore this key before inspecting its value, like other gated metadata.
		if (format.Major == WikiCollectionNameFormat.Major && format.Minor < WikiCollectionNameFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'{key}' needs format {WikiCollectionNameFormat} or later and is ignored; set format: {WikiCollectionNameFormat}."));
			return null;
		}

		if (node is not string text)
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' must be a nonempty single-line string."));
			return null;
		}

		if (text.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029'))
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' must not contain control characters or line breaks."));
			return null;
		}

		var label = text.Trim();
		if (label.Length is 0 or > maxLength)
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' must contain between 1 and {maxLength} characters after trimming."));
			return null;
		}

		return label;
	}

	/// <summary>
	/// Reads <c>category:</c> (format 1.10): the one group the package is listed under where packages are offered
	/// together, in the words the listing shows. Spaces are collapsed; an empty value is the same as none.
	/// </summary>
	private static string? ReadCategory(
		Dictionary<string, object?> doc, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (OptionalString(doc, "category", issues) is not { } text)
		{
			return null;
		}

		if (format.Major == CategoryFormat.Major && format.Minor < CategoryFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning("category",
				$"'category' needs format {CategoryFormat} or later and is ignored; set format: {CategoryFormat}."));
			return null;
		}

		var category = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (category.Length > MaxCategoryLength)
		{
			issues.Add(PackageManifestIssue.Error("category",
				$"'category' is {category.Length} characters long; at most {MaxCategoryLength} are allowed."));
			return null;
		}

		return category.Length == 0 ? null : category;
	}

	public PackageManifestResult<PackageIndex> ParseIndex(string yaml)
	{
		var issues = new List<PackageManifestIssue>();

		if (!TryDeserialize(yaml, issues, out var root))
		{
			return new PackageManifestFailure(issues);
		}

		if (root is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error("", "Index must be a YAML mapping."));
			return new PackageManifestFailure(issues);
		}

		var doc = Normalize(map);
		var name = OptionalString(doc, "name", issues);
		var description = OptionalString(doc, "description", issues);

		var entries = new List<PackageIndexEntry>();
		if (doc.TryGetValue("packages", out var packagesNode))
		{
			if (packagesNode is List<object> list)
			{
				for (var i = 0; i < list.Count; i++)
				{
					switch (list[i])
					{
						case string path when path.Trim().Length > 0:
							entries.Add(new PackageIndexEntry(path.Trim(), null));
							break;
						case Dictionary<object, object> entryMap:
							var entry = ReadIndexEntry(Normalize(entryMap), $"packages[{i}]", issues);
							if (entry is not null)
							{
								entries.Add(entry);
							}

							break;
						default:
							issues.Add(PackageManifestIssue.Error($"packages[{i}]",
								"Entry must be a path string or a mapping with 'path'."));
							break;
					}
				}

				var duplicateIds = entries
					.Where(e => e.PackageId is not null)
					.GroupBy(e => e.PackageId!, StringComparer.Ordinal)
					.Where(g => g.Count() > 1);
				foreach (var group in duplicateIds)
				{
					issues.Add(PackageManifestIssue.Error("packages", $"Duplicate package id '{group.Key}' in index."));
				}
			}
			else
			{
				issues.Add(PackageManifestIssue.Error("packages", "'packages' must be a list."));
			}
		}
		else
		{
			issues.Add(PackageManifestIssue.Error("packages", "Index requires a 'packages' list."));
		}

		if (issues.Any(i => i.Severity == PackageManifestIssueSeverity.Error))
		{
			return new PackageManifestFailure(issues);
		}

		return new PackageIndex(name, description, entries);
	}

	public PackageManifestResult<CommunityRepoListing> ParseCommunityListing(string yaml)
	{
		var issues = new List<PackageManifestIssue>();

		if (!TryDeserialize(yaml, issues, out var root))
		{
			return new PackageManifestFailure(issues);
		}

		if (root is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error("", "Community listing must be a YAML mapping."));
			return new PackageManifestFailure(issues);
		}

		// Unknown keys are tolerated silently: older servers must keep reading
		// newer listing files.
		var doc = Normalize(map);
		var name = RequireString(doc, "name", issues);
		var url = RequireString(doc, "url", issues);
		var description = RequireString(doc, "description", issues);
		var branch = OptionalString(doc, "branch", issues);
		var homepage = OptionalString(doc, "homepage", issues);
		var maintainers = ReadStringList(doc, "maintainers", issues);

		if (url is not null && !Uri.TryCreate(url, UriKind.Absolute, out _))
		{
			issues.Add(PackageManifestIssue.Error("url", $"'{url}' is not a valid URL."));
		}

		if (issues.Any(i => i.Severity == PackageManifestIssueSeverity.Error))
		{
			return new PackageManifestFailure(issues);
		}

		return new CommunityRepoListing(name!.Trim(), url!.Trim(), branch?.Trim(), description!.Trim(), maintainers, homepage?.Trim());
	}

	private static PackageIndexEntry? ReadIndexEntry(
		Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var entryPath = (entry.GetValueOrDefault("path") as string)?.Trim();
		if (string.IsNullOrEmpty(entryPath))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.path", "Entry requires a 'path'."));
			return null;
		}

		PackageVersion? version = null;
		if (entry.GetValueOrDefault("version") is string versionText)
		{
			if (PackageVersion.TryParse(versionText, out var parsed))
			{
				version = parsed;
			}
			else
			{
				issues.Add(PackageManifestIssue.Error($"{path}.version", $"'{versionText}' is not a valid version."));
			}
		}

		var packageId = (entry.GetValueOrDefault("package") as string)?.Trim();
		if (packageId is not null && !PackageSlugRegex().IsMatch(packageId))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.package", $"'{packageId}' is not a valid package id."));
			packageId = null;
		}

		return new PackageIndexEntry(
			entryPath,
			entry.GetValueOrDefault("name") as string,
			packageId,
			version,
			entry.GetValueOrDefault("description") as string);
	}

	private static bool TryDeserialize(string yaml, List<PackageManifestIssue> issues, out object? root, bool typedOptions = false)
	{
		root = null;
		if (string.IsNullOrWhiteSpace(yaml))
		{
			issues.Add(PackageManifestIssue.Error("", "Document is empty."));
			return false;
		}

		try
		{
			root = (typedOptions ? TypedOptionDeserializer : Deserializer).Deserialize<object?>(yaml);
			return true;
		}
		catch (YamlException refused)
		{
			var ex = Located(yaml) ?? refused;
			issues.Add(PackageManifestIssue.Error(
				$"line {ex.Start.Line}, column {ex.Start.Column}",
				ex.InnerException?.Message ?? ex.Message));
			return false;
		}
	}

	/// <summary>
	/// The error for a document the deserializer refused, at the line it is on. For a key given twice the deserializer
	/// names the line the whole block starts on; reading the document as nodes names the line of the second key.
	/// Null when that reading gives no line, as for a list that is never closed.
	/// </summary>
	private static YamlException? Located(string yaml)
	{
		using var reader = new StringReader(yaml);
		try
		{
			new YamlStream().Load(reader);
			return null;
		}
		catch (YamlException ex)
		{
			return ex;
		}
		catch (InvalidOperationException)
		{
			return null;
		}
	}

	/// <summary>Converts a raw YAML mapping into a string-keyed dictionary, preserving order.</summary>
	private static Dictionary<string, object?> Normalize(Dictionary<object, object> map)
	{
		var result = new Dictionary<string, object?>(StringComparer.Ordinal);
		foreach (var (key, value) in map)
		{
			result[key.ToString() ?? ""] = value;
		}

		return result;
	}

	private static PackageFormatVersion ReadFormat(Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue("format", out var node) || node is null)
		{
			return new PackageFormatVersion(1, 0);
		}

		var text = node.ToString() ?? "";
		var parts = text.Split('.');
		if (parts.Length is < 1 or > 2
			|| !int.TryParse(parts[0], out var major) || major < 1
			|| (parts.Length == 2 && !int.TryParse(parts[1], out _)))
		{
			issues.Add(PackageManifestIssue.Error("format", $"'{text}' is not a valid format version (e.g. 1 or 1.0)."));
			return new PackageFormatVersion(1, 0);
		}

		var minor = parts.Length == 2 ? int.Parse(parts[1]) : 0;
		var format = new PackageFormatVersion(major, minor);
		var supported = PackageFormatVersion.Supported;

		if (format.Major > supported.Major)
		{
			issues.Add(PackageManifestIssue.Error("format",
				$"Format {format} is newer than this server supports ({supported}). Upgrade the server to install this package."));
		}
		else if (format.Major == supported.Major && format.Minor > supported.Minor)
		{
			issues.Add(PackageManifestIssue.Warning("format",
				$"Format {format} is newer than this server fully supports ({supported}); unrecognized fields will be ignored."));
		}

		return format;
	}

	private PackageVersion? ReadVersion(Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		var versionText = RequireString(doc, "version", issues);
		if (versionText is null)
		{
			return null;
		}

		if (PackageVersion.TryParse(versionText, out var parsed))
		{
			return parsed;
		}

		issues.Add(PackageManifestIssue.Error("version", versionText.Contains('+')
			? $"'{versionText}': build metadata (+) is not supported."
			: $"'{versionText}' is not a valid version."));
		return null;
	}

	private static VersionConstraint? ReadConstraintField(
		Dictionary<string, object?> doc, string key, List<PackageManifestIssue> issues)
	{
		var text = OptionalString(doc, key, issues);
		if (text is null)
		{
			return null;
		}

		if (VersionConstraint.TryParse(text, out var constraint))
		{
			return constraint;
		}

		issues.Add(PackageManifestIssue.Error(key, ConstraintError(text)));
		return null;
	}

	private static string ConstraintError(string text) =>
		text.Contains('^') || text.TrimStart().StartsWith('~')
			? $"'{text}': caret/tilde ranges are not supported; write an explicit range such as \">=1.2 <2.0\"."
			: text.Contains('+')
				? $"'{text}': build metadata (+) is not supported in constraints."
				: $"'{text}' is not a valid version constraint.";

	private static string? RequireString(Dictionary<string, object?> doc, string key, List<PackageManifestIssue> issues)
	{
		var value = OptionalString(doc, key, issues);
		if (value is null && !doc.ContainsKey(key))
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' is required."));
		}

		return value;
	}

	private static string? OptionalString(Dictionary<string, object?> doc, string key, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue(key, out var node) || node is null)
		{
			return null;
		}

		if (node is string text)
		{
			return text;
		}

		issues.Add(PackageManifestIssue.Error(key, $"'{key}' must be a string."));
		return null;
	}

	/// <summary>Reads a list of strings; a bare string is accepted as a single-element list.</summary>
	private static IReadOnlyList<string> ReadStringList(
		Dictionary<string, object?> doc, string key, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue(key, out var node) || node is null)
		{
			return [];
		}

		switch (node)
		{
			case string single:
				return [single];
			case List<object> list:
				var result = new List<string>();
				for (var i = 0; i < list.Count; i++)
				{
					if (list[i] is string item)
					{
						result.Add(item);
					}
					else
					{
						issues.Add(PackageManifestIssue.Error($"{key}[{i}]", "Must be a string."));
					}
				}

				return result;
			default:
				issues.Add(PackageManifestIssue.Error(key, $"'{key}' must be a list of strings."));
				return [];
		}
	}

	/// <summary>Reads a depends/conflicts list (decision 20.20: same forms, conflicts carry no source hints).</summary>
	private static IReadOnlyList<PackageDependencySpec> ReadRelations(
		Dictionary<string, object?> doc, string field, string? packageName, bool allowSource,
		List<PackageManifestIssue> issues)
	{
		var relations = new List<PackageDependencySpec>();
		if (!doc.TryGetValue(field, out var node) || node is null)
		{
			return relations;
		}

		if (node is not List<object> list)
		{
			issues.Add(PackageManifestIssue.Error(field, $"'{field}' must be a list."));
			return relations;
		}

		for (var i = 0; i < list.Count; i++)
		{
			var path = $"{field}[{i}]";
			string? id;
			var constraint = VersionConstraint.Any;
			PackageSourceHint? source = null;

			switch (list[i])
			{
				case string bareId:
					id = bareId.Trim();
					break;
				// Full form: mapping with a 'package' key, plus optional 'version' and 'source'.
				case Dictionary<object, object> fullMap when Normalize(fullMap).ContainsKey("package"):
					var full = Normalize(fullMap);
					foreach (var key in full.Keys.Where(k => k is not ("package" or "version" or "source")))
					{
						issues.Add(PackageManifestIssue.Warning($"{path}.{key}", $"Unknown key '{key}' is ignored."));
					}

					id = (full.GetValueOrDefault("package") as string)?.Trim();
					var versionText = full.GetValueOrDefault("version")?.ToString();
					if (!string.IsNullOrWhiteSpace(versionText) && !VersionConstraint.TryParse(versionText, out constraint))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.version", ConstraintError(versionText)));
					}

					if (full.GetValueOrDefault("source") is { } sourceNode)
					{
						if (allowSource)
						{
							source = ReadSourceHint(sourceNode, path, issues);
						}
						else
						{
							issues.Add(PackageManifestIssue.Warning($"{path}.source",
								$"'source' has no meaning under '{field}' and is ignored."));
						}
					}

					break;
				// Shorthand: single-key mapping of id to version constraint.
				case Dictionary<object, object> entryMap when entryMap.Count == 1:
					var (rawId, rawConstraint) = entryMap.First();
					id = rawId.ToString()?.Trim();
					var constraintText = rawConstraint?.ToString();
					if (!string.IsNullOrWhiteSpace(constraintText) && !VersionConstraint.TryParse(constraintText, out constraint))
					{
						issues.Add(PackageManifestIssue.Error(path, ConstraintError(constraintText)));
					}

					break;
				default:
					issues.Add(PackageManifestIssue.Error(path,
						"Entry must be a package id, a single-key mapping of id to version constraint, "
						+ "or a mapping with 'package', optional 'version', and optional 'source'."));
					continue;
			}

			if (string.IsNullOrEmpty(id) || !PackageSlugRegex().IsMatch(id))
			{
				issues.Add(PackageManifestIssue.Error(path, $"'{id}' is not a valid package id."));
				continue;
			}

			if (id == packageName)
			{
				issues.Add(PackageManifestIssue.Error(path, $"A package cannot appear in its own '{field}'."));
				continue;
			}

			if (relations.Any(d => d.PackageId == id))
			{
				issues.Add(PackageManifestIssue.Error(path, $"Duplicate entry '{id}'."));
				continue;
			}

			relations.Add(new PackageDependencySpec(id, constraint, source));
		}

		return relations;
	}

	/// <summary>
	/// Reads a dependency's source hint: either a bare repo URL string or a
	/// mapping with 'repo' and optional 'path' / 'branch'.
	/// </summary>
	private static PackageSourceHint? ReadSourceHint(object? node, string parentPath, List<PackageManifestIssue> issues)
	{
		switch (node)
		{
			case null:
				return null;
			case string repo when repo.Trim().Length > 0:
				return new PackageSourceHint(repo.Trim(), null, null);
			case Dictionary<object, object> sourceMap:
				var source = Normalize(sourceMap);
				foreach (var key in source.Keys.Where(k => k is not ("repo" or "path" or "branch")))
				{
					issues.Add(PackageManifestIssue.Warning($"{parentPath}.source.{key}", $"Unknown key '{key}' is ignored."));
				}

				var repoUrl = (source.GetValueOrDefault("repo") as string)?.Trim();
				if (string.IsNullOrEmpty(repoUrl))
				{
					issues.Add(PackageManifestIssue.Error($"{parentPath}.source", "Source requires a 'repo' URL."));
					return null;
				}

				return new PackageSourceHint(
					repoUrl,
					(source.GetValueOrDefault("path") as string)?.Trim(),
					(source.GetValueOrDefault("branch") as string)?.Trim());
			default:
				issues.Add(PackageManifestIssue.Error($"{parentPath}.source",
					"Source must be a repo URL string or a mapping with 'repo', optional 'path', and optional 'branch'."));
				return null;
		}
	}

	private static IReadOnlyDictionary<string, PackageConfigureSpec> ReadConfigure(
		Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		var configure = new Dictionary<string, PackageConfigureSpec>(StringComparer.Ordinal);
		if (!doc.TryGetValue("configure", out var node) || node is null)
		{
			return configure;
		}

		if (node is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error("configure", "'configure' must be a mapping of ref name to declaration."));
			return configure;
		}

		foreach (var (rawKey, rawValue) in Normalize(map))
		{
			var key = rawKey.ToLowerInvariant();
			var path = $"configure.{rawKey}";
			if (!RefNameRegex().IsMatch(key))
			{
				issues.Add(PackageManifestIssue.Error(path,
					$"'{rawKey}' is not a valid ref name (lowercase letters, digits, underscores)."));
				continue;
			}

			if (configure.ContainsKey(key))
			{
				issues.Add(PackageManifestIssue.Error(path, $"Duplicate configure ref '{key}'."));
				continue;
			}

			string? label;
			var type = PackageConfigureType.Dbref;
			string? defaultValue = null;

			switch (rawValue)
			{
				case string text:
					label = text;
					break;
				case Dictionary<object, object> rawEntry:
					var entry = Normalize(rawEntry);
					foreach (var entryKey in entry.Keys.Where(k => k is not ("label" or "type" or "default")))
					{
						issues.Add(entryKey == "pattern"
							? PackageManifestIssue.Warning($"{path}.pattern", "'pattern' is reserved for a future format version and is ignored.")
							: PackageManifestIssue.Warning($"{path}.{entryKey}", $"Unknown key '{entryKey}' is ignored."));
					}

					label = entry.GetValueOrDefault("label") as string;
					if (entry.GetValueOrDefault("type") is string typeText)
					{
						if (!Enum.TryParse(typeText, ignoreCase: true, out type))
						{
							issues.Add(PackageManifestIssue.Error($"{path}.type",
								$"'{typeText}' is not a valid configure type (dbref, string, number, boolean)."));
							continue;
						}
					}

					defaultValue = entry.GetValueOrDefault("default")?.ToString();
					break;
				default:
					issues.Add(PackageManifestIssue.Error(path, "Configure ref must be a label string or a mapping."));
					continue;
			}

			if (string.IsNullOrWhiteSpace(label))
			{
				issues.Add(PackageManifestIssue.Error(path, "Configure ref requires a label."));
				continue;
			}

			if (!ValidateConfigureDefault(type, defaultValue, path, issues))
			{
				continue;
			}

			configure[key] = new PackageConfigureSpec(key, label, type, defaultValue);
		}

		return configure;
	}

	private static bool ValidateConfigureDefault(
		PackageConfigureType type, string? defaultValue, string path, List<PackageManifestIssue> issues)
	{
		if (defaultValue is null)
		{
			return true;
		}

		switch (type)
		{
			case PackageConfigureType.Dbref:
				issues.Add(PackageManifestIssue.Error($"{path}.default",
					"dbref configure refs cannot declare a default — dbrefs are game-specific, which is the point of configure."));
				return false;
			case PackageConfigureType.Number when !decimal.TryParse(defaultValue, NumberStyles.Number, CultureInfo.InvariantCulture, out _):
				issues.Add(PackageManifestIssue.Error($"{path}.default", $"'{defaultValue}' is not a valid number."));
				return false;
			case PackageConfigureType.Boolean when defaultValue is not ("true" or "false"):
				issues.Add(PackageManifestIssue.Error($"{path}.default", "Boolean defaults must be 'true' or 'false'."));
				return false;
			default:
				return true;
		}
	}

	private static PackageKind ReadKind(Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue("kind", out var node) || node is null)
		{
			return PackageKind.Softcode;
		}

		if (node is string text && PackageKindNames.TryParse(text, out var kind))
		{
			return kind;
		}

		issues.Add(PackageManifestIssue.Error("kind", $"'{node}' is not a valid package kind ({string.Join(", ", PackageKindNames.All)})."));
		return PackageKind.Softcode;
	}

	/// <summary>
	/// Application and plugin packages own no game objects; an <c>objects:</c>
	/// key is therefore an error for them. Returns an empty object list.
	/// </summary>
	private static IReadOnlyList<PackageObjectSpec> ReadNoObjects(
		Dictionary<string, object?> doc, PackageKind kind, List<PackageManifestIssue> issues)
	{
		if (doc.ContainsKey("objects"))
		{
			issues.Add(PackageManifestIssue.Error("objects", kind switch
			{
				PackageKind.Application => "An application package owns no objects — declare the routes in a softcode package and 'depends' on it. Remove 'objects'.",
				PackageKind.Theme => "A theme package ships portal themes only — it owns no game objects. Remove 'objects'.",
				PackageKind.LayoutStyle => "A layout style package ships portal layout styles only — it owns no game objects. Remove 'objects'.",
				PackageKind.SoundPack => "A sound pack package ships sounds only — it owns no game objects. Remove 'objects'.",
				PackageKind.TileMap => "A tile map package ships tile sets only — it owns no game objects. Remove 'objects'.",
				PackageKind.ThemeStyle => "A style pack ships style choices only — it owns no game objects. Remove 'objects'.",
				PackageKind.Wiki => "A wiki package ships wiki pages only — it owns no game objects. Put the softcode in a separate package and 'depends' on it. Remove 'objects'.",
				_ => "A plugin package carries only a compiled DLL — it owns no game objects. Remove 'objects'."
			}));
		}

		return [];
	}

	/// <summary>
	/// Reads the <c>binaries:</c> block (plugin packages). Required for a
	/// plugin package, forbidden otherwise. The block carries a
	/// <c>min_server_version</c> constraint and a list of <c>{file, sha256}</c>
	/// entries; file names must be flat (no path separators) and hashes must be
	/// 64 hex chars. The bytes themselves live alongside package.yaml in the
	/// package source and are verified against these hashes at apply time.
	/// </summary>
	private static PackageBinarySpec? ReadBinaries(
		Dictionary<string, object?> doc, PackageKind kind, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("binaries", out var node) && node is not null;

		if (kind is not (PackageKind.Plugin or PackageKind.Ui))
		{
			if (present)
			{
				issues.Add(PackageManifestIssue.Error("binaries",
					"'binaries' is only valid for plugin or ui packages."));
			}

			return null;
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("binaries", "A plugin package requires a 'binaries' block."));
			return null;
		}

		if (node is not Dictionary<object, object> rawBin)
		{
			issues.Add(PackageManifestIssue.Error("binaries", "'binaries' must be a mapping with 'min_server_version' and 'files'."));
			return null;
		}

		var bin = Normalize(rawBin);
		foreach (var key in bin.Keys.Where(k => k is not ("min_server_version" or "files")))
		{
			issues.Add(PackageManifestIssue.Warning($"binaries.{key}", $"Unknown key '{key}' is ignored."));
		}

		var minServer = ReadConstraintField(bin, "min_server_version", issues);
		if (minServer is null && !bin.ContainsKey("min_server_version"))
		{
			issues.Add(PackageManifestIssue.Error("binaries.min_server_version",
				"A plugin package requires a 'min_server_version' constraint (e.g. \">=1.0\")."));
		}

		var files = new List<PackageBinaryFile>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (!bin.TryGetValue("files", out var filesNode) || filesNode is null)
		{
			issues.Add(PackageManifestIssue.Error("binaries.files", "'binaries' requires a non-empty 'files' list."));
		}
		else if (filesNode is not List<object> list || list.Count == 0)
		{
			issues.Add(PackageManifestIssue.Error("binaries.files", "'files' must be a non-empty list of {file, sha256} entries."));
		}
		else
		{
			for (var i = 0; i < list.Count; i++)
			{
				var path = $"binaries.files[{i}]";
				if (list[i] is not Dictionary<object, object> rawEntry)
				{
					issues.Add(PackageManifestIssue.Error(path, "Each file entry must be a mapping with 'file' and 'sha256'."));
					continue;
				}

				var entry = Normalize(rawEntry);
				foreach (var key in entry.Keys.Where(k => !KnownBinaryFileKeys.Contains(k)))
				{
					issues.Add(PackageManifestIssue.Warning($"{path}.{key}", $"Unknown key '{key}' is ignored."));
				}

				var fileName = (entry.GetValueOrDefault("file") as string)?.Trim();
				if (string.IsNullOrEmpty(fileName))
				{
					issues.Add(PackageManifestIssue.Error($"{path}.file", "A binary entry requires a 'file' name."));
					continue;
				}

				if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains("..", StringComparison.Ordinal)
					|| Path.IsPathRooted(fileName) || fileName != Path.GetFileName(fileName))
				{
					issues.Add(PackageManifestIssue.Error($"{path}.file",
						$"'{fileName}' must be a bare file name (no path separators or '..') — files are deposited flat into plugins/<id>/."));
					continue;
				}

				var sha = (entry.GetValueOrDefault("sha256") as string)?.Trim();
				if (string.IsNullOrEmpty(sha) || !Sha256Regex().IsMatch(sha))
				{
					issues.Add(PackageManifestIssue.Error($"{path}.sha256", "A binary entry requires a 64-character hex 'sha256'."));
					continue;
				}

				if (!seen.Add(fileName))
				{
					issues.Add(PackageManifestIssue.Error($"{path}.file", $"Duplicate binary file '{fileName}'."));
					continue;
				}

				files.Add(new PackageBinaryFile(fileName, sha.ToLowerInvariant()));
			}
		}

		// A DLL is the point of a plugin package: require at least one.
		if (kind == PackageKind.Plugin && files.Count > 0 && files.All(f => !f.FileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
		{
			issues.Add(PackageManifestIssue.Warning("binaries.files",
				"No '.dll' among the carried files; the plugin loader only loads assemblies."));
		}

		return new PackageBinarySpec(minServer ?? VersionConstraint.Any, files);
	}

	/// <summary>
	/// Reads the <c>application:</c> block (decision 20.22). Required for an
	/// application package, forbidden otherwise. String fields may carry
	/// <c>{{?configure}}</c>/<c>{{$well_known}}</c>/<c>{{dependency/ref}}</c>
	/// refs resolved at apply; literal values are validated against the role and
	/// zone enums here.
	/// </summary>
	private static PackageApplicationSpec? ReadApplication(
		Dictionary<string, object?> doc, string? packageName, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("application", out var node) && node is not null;

		if (kind != PackageKind.Application)
		{
			if (present)
			{
				issues.Add(PackageManifestIssue.Error("application",
					"'application' is only valid when 'kind: application'."));
			}

			return null;
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("application", "An application package requires an 'application' block."));
			return null;
		}

		if (node is not Dictionary<object, object> rawApp)
		{
			issues.Add(PackageManifestIssue.Error("application", "'application' must be a mapping."));
			return null;
		}

		var app = Normalize(rawApp);
		foreach (var key in app.Keys.Where(k => !KnownApplicationKeys.Contains(k)))
		{
			issues.Add(PackageManifestIssue.Warning($"application.{key}", $"Unknown key '{key}' is ignored."));
		}

		string? AppString(string key)
		{
			if (!app.TryGetValue(key, out var value) || value is null)
			{
				return null;
			}

			if (value is string text)
			{
				return text;
			}

			issues.Add(PackageManifestIssue.Error($"application.{key}", $"'{key}' must be a string."));
			return null;
		}

		var slug = AppString("slug")?.Trim().ToLowerInvariant() ?? packageName;
		if (string.IsNullOrEmpty(slug) || !PackageSlugRegex().IsMatch(slug) || slug.Length > MaxPackageIdLength)
		{
			issues.Add(PackageManifestIssue.Error("application.slug",
				$"'{slug}' is not a valid application slug (lowercase letters, digits, hyphens; must start with a letter)."));
		}

		var displayName = AppString("display_name");
		if (string.IsNullOrWhiteSpace(displayName))
		{
			issues.Add(PackageManifestIssue.Error("application.display_name", "An application requires a 'display_name'."));
		}

		var displayKind = PackageApplicationDisplay.Page;
		if (AppString("type") is { } typeText && !Enum.TryParse(typeText, ignoreCase: true, out displayKind))
		{
			issues.Add(PackageManifestIssue.Error("application.type", $"'{typeText}' is not a valid application type (page, widget)."));
		}

		var schemaUrl = AppString("schema_url");
		if (string.IsNullOrWhiteSpace(schemaUrl))
		{
			issues.Add(PackageManifestIssue.Error("application.schema_url", "An application requires a 'schema_url'."));
		}

		var minimumRole = AppString("minimum_role")?.Trim() ?? nameof(PortalRole.Player);
		if (!ContainsRef(minimumRole) && !Enum.TryParse<PortalRole>(minimumRole, ignoreCase: true, out _))
		{
			issues.Add(PackageManifestIssue.Error("application.minimum_role",
				$"'{minimumRole}' is not a valid role (guest, player, builder, royalty, wizard, god) or a configure ref."));
		}

		var zones = ReadStringList(app, "zones", issues);
		foreach (var zone in zones.Where(z => !ContainsRef(z) && !Enum.TryParse<WidgetZone>(z, ignoreCase: true, out _)))
		{
			issues.Add(PackageManifestIssue.Error("application.zones", $"'{zone}' is not a valid widget zone."));
		}

		var order = 0;
		if (app.TryGetValue("order", out var orderNode) && orderNode is not null
			&& !int.TryParse(orderNode.ToString(), out order))
		{
			issues.Add(PackageManifestIssue.Error("application.order", $"'{orderNode}' is not a valid order (integer)."));
		}

		SharpMUSH.Library.Models.Portal.Applications.ApplicationConfigurationTile? configurationTile = null;
		if (app.TryGetValue("configuration_tile", out var tileNode) && tileNode is not null)
		{
			if (format.Major == ConfigurationTileFormat.Major && format.Minor < ConfigurationTileFormat.Minor)
				issues.Add(PackageManifestIssue.Warning("application.configuration_tile",
					$"'configuration_tile' needs format {ConfigurationTileFormat} or later and is ignored; set format: {ConfigurationTileFormat}."));
			else if (tileNode is not Dictionary<object, object> rawTile)
				issues.Add(PackageManifestIssue.Error("application.configuration_tile", "Configuration tile must be a mapping."));
			else
			{
				var fields = Normalize(rawTile);
				string Field(string key) => fields.TryGetValue(key, out var value) && value is string text ? text : "";
				var options = ReadConfigurationOptions(fields, format, issues);
				configurationTile = new(Field("id"), Field("title"), Field("description"), Field("icon"), Field("route"), Field("permission")) { Options = options };
				if (!configurationTile.HasSafeRoute() || !configurationTile.HasValidOptions() || string.IsNullOrWhiteSpace(configurationTile.Id)
					|| string.IsNullOrWhiteSpace(configurationTile.Title) || string.IsNullOrWhiteSpace(configurationTile.Permission))
					issues.Add(PackageManifestIssue.Error("application.configuration_tile",
						"Configuration tile requires an id, title, permission and canonical local /admin/ or /apps/ route."));
			}
		}

		return new PackageApplicationSpec(
			slug ?? "",
			displayName ?? "",
			AppString("icon"),
			displayKind,
			schemaUrl ?? "",
			AppString("data_url"),
			AppString("submit_route"),
			minimumRole,
			AppString("nav_placement"),
			zones,
			order,
			AppString("scope"),
			AppString("oob_package"),
			AppString("permission"),
			AppString("nav_url"),
			configurationTile)
		{
			UnreadUrl = ReadUnreadUrl()
		};

		string? ReadUnreadUrl()
		{
			// An older format ignores the key whatever it holds, so the format is asked before the value is read.
			if (app.GetValueOrDefault("unread_url") is null) return null;
			if (format.Major == UnreadUrlFormat.Major && format.Minor < UnreadUrlFormat.Minor)
			{
				issues.Add(PackageManifestIssue.Warning("application.unread_url", $"'unread_url' needs format {UnreadUrlFormat} or later and is ignored."));
				return null;
			}
			if (AppString("unread_url") is not { } url) return null;
			if (displayKind != PackageApplicationDisplay.Page)
			{
				issues.Add(PackageManifestIssue.Error("application.unread_url", "Only a page application keeps an unread count."));
				return null;
			}
			return url.Trim() is { Length: > 0 } trimmed ? trimmed : null;
		}
	}

	/// <summary>The format that brought an application's <c>unread_url</c>.</summary>
	public static PackageFormatVersion UnreadUrlFormat { get; } = new(1, 31);

	private static IReadOnlyList<SharpMUSH.Library.Models.Portal.Applications.ConfigurationOption>? ReadConfigurationOptions(
		Dictionary<string, object?> fields, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (!fields.TryGetValue("options", out var raw) || raw is null) return null;
		if (format.Major == 1 && format.Minor < ConfigurationOptionsFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning("application.configuration_tile.options", "Option metadata needs format 1.12 or later and is ignored."));
			return null;
		}
		var result = new List<SharpMUSH.Library.Models.Portal.Applications.ConfigurationOption>();
		if (raw is not List<object> list || list.Count > 128)
		{
			issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", "Options must be a list of at most 128 fields."));
			return null;
		}
		foreach (var item in list)
		{
			if (item is not Dictionary<object, object> mapping)
			{
				issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", "Each option must be a mapping."));
				continue;
			}
			var values = Normalize(mapping);
			if (values.TryGetValue("aliases", out var aliasValue) && aliasValue is not null && aliasValue is not List<object>)
				issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", "Aliases must be a list of words."));
			if (values.TryGetValue("requires_restart", out var restartValue) && restartValue is not null && restartValue is not bool)
				issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", "requires_restart must be true or false."));
			foreach (var key in new[] { "key", "label", "description", "permission", "route", "read_only_reason", "label_resource_key", "description_resource_key" })
				if (values.TryGetValue(key, out var value) && value is not string)
					issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", $"{key} must be a string when declared."));
			string Text(string key) => values.TryGetValue(key, out var value) && value is string text ? text : "";
			string? OptionalText(string key) => values.ContainsKey(key) ? Text(key) : null;
			var aliases = values.GetValueOrDefault("aliases") is List<object> words ? words.Select(word => word as string ?? "").ToArray() : [];
			var option = new SharpMUSH.Library.Models.Portal.Applications.ConfigurationOption(Text("key"), Text("label"), Text("description"), aliases,
				Permission: OptionalText("permission"),
				Route: OptionalText("route"),
				RequiresRestart: values.GetValueOrDefault("requires_restart") is true,
				ReadOnlyReason: OptionalText("read_only_reason"),
				LabelResourceKey: OptionalText("label_resource_key"),
				DescriptionResourceKey: OptionalText("description_resource_key"));
			if (!option.IsValid()) issues.Add(PackageManifestIssue.Error("application.configuration_tile.options", "Invalid option metadata."));
			result.Add(option);
		}
		return result;
	}

	/// <summary>True when a field carries at least one <c>{{ref}}</c> token (validated separately by <see cref="ValidateRefs"/>).</summary>
	private static bool ContainsRef(string value) => value.Contains("{{", StringComparison.Ordinal);

	private static IReadOnlyList<PackageObjectSpec> ReadObjects(
		Dictionary<string, object?> doc, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var objects = new List<PackageObjectSpec>();
		if (!doc.TryGetValue("objects", out var node) || node is null)
		{
			issues.Add(PackageManifestIssue.Error("objects", "'objects' is required."));
			return objects;
		}

		if (node is not List<object> list || list.Count == 0)
		{
			issues.Add(PackageManifestIssue.Error("objects", "'objects' must be a non-empty list."));
			return objects;
		}

		var seenRefs = new HashSet<string>(StringComparer.Ordinal);
		for (var i = 0; i < list.Count; i++)
		{
			var path = $"objects[{i}]";
			if (list[i] is not Dictionary<object, object> rawObject)
			{
				issues.Add(PackageManifestIssue.Error(path, "Object entry must be a mapping."));
				continue;
			}

			var obj = Normalize(rawObject);
			foreach (var key in obj.Keys.Where(k => !KnownObjectKeys.Contains(k)))
			{
				issues.Add(PackageManifestIssue.Warning($"{path}.{key}", $"Unknown key '{key}' is ignored."));
			}

			var refName = (obj.GetValueOrDefault("ref") as string)?.Trim().ToLowerInvariant();
			if (string.IsNullOrEmpty(refName) || !RefNameRegex().IsMatch(refName))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.ref",
					$"'{refName}' is not a valid ref name (lowercase letters, digits, underscores)."));
				continue;
			}

			if (!seenRefs.Add(refName))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.ref", $"Duplicate object ref '{refName}'."));
				continue;
			}

			// Attach mode (decision 20.3): manage attributes on an existing
			// object (well-known or configure) instead of creating one.
			if (obj.ContainsKey("target"))
			{
				var attachSpec = ReadAttachObject(obj, refName, path, format, issues);
				if (attachSpec is not null)
				{
					objects.Add(attachSpec);
				}

				continue;
			}

			var typeText = obj.GetValueOrDefault("type") as string;
			if (typeText is null || !Enum.TryParse<PackageObjectType>(typeText, ignoreCase: true, out var type))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.type",
					$"'{typeText}' is not a valid object type (thing, room, exit, player)."));
				continue;
			}

			var objectName = obj.GetValueOrDefault("name") as string;
			if (string.IsNullOrWhiteSpace(objectName))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.name", "Object requires a name."));
				continue;
			}

			var parent = ReadRefField(obj, "parent", path, issues);
			var location = ReadRefField(obj, "location", path, issues);
			var destination = ReadRefField(obj, "destination", path, issues);

			switch (type)
			{
				case PackageObjectType.Exit:
					if (location is null && !obj.ContainsKey("location"))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.location", "Exits require a 'location' (source room)."));
					}

					if (destination is null && !obj.ContainsKey("destination"))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.destination", "Exits require a 'destination'."));
					}

					break;
				case PackageObjectType.Room when obj.ContainsKey("location"):
					issues.Add(PackageManifestIssue.Error($"{path}.location", "Rooms cannot have a 'location'."));
					break;
				default:
					if (obj.ContainsKey("destination"))
					{
						issues.Add(PackageManifestIssue.Error($"{path}.destination", "Only exits may declare a 'destination'."));
					}

					break;
			}

			var previousRefs = ReadStringList(obj, "previous_refs", issues)
				.Select(r => r.ToLowerInvariant())
				.ToList();
			foreach (var previous in previousRefs.Where(p => !RefNameRegex().IsMatch(p)))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.previous_refs", $"'{previous}' is not a valid ref name."));
			}

			var flags = ReadStringList(obj, "flags", issues);
			var powers = ReadStringList(obj, "powers", issues);
			var locks = ReadStringMap(obj, "locks", path, issues);
			var attributes = WithFunctionInvocationLimit(ReadAttributes(obj, path, issues), obj, path, format, issues);

			objects.Add(new PackageObjectSpec(
				refName, type, objectName.Trim(), null, parent, location, destination, previousRefs,
				flags, powers, locks, attributes)
			{
				Privilege = ReadPrivilege(obj, path, format, issues)
			});
		}

		return objects;
	}

	/// <summary>The first format with an object's <c>privilege:</c>; below it the key is ignored.</summary>
	public static PackageFormatVersion PrivilegeFormat { get; } = new(1, 25);

	/// <summary>
	/// An object's <c>privilege:</c>: the staff level it works at, named by its job (<c>admin</c>, <c>staff</c> or
	/// <c>builder</c>), which the installer resolves to the role that level is on the game (<see cref="PackagePrivileges"/>).
	/// </summary>
	private static PackagePrivilege? ReadPrivilege(Dictionary<string, object?> obj, string path, PackageFormatVersion format,
		List<PackageManifestIssue> issues)
	{
		if (!obj.TryGetValue("privilege", out var node) || node is null)
		{
			return null;
		}

		if (format.Major == PrivilegeFormat.Major && format.Minor < PrivilegeFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning($"{path}.privilege",
				$"'privilege' needs format {PrivilegeFormat} or later and is ignored; set format: \"{PrivilegeFormat}\"."));
			return null;
		}

		if (PackagePrivileges.Parse(node as string) is not { } privilege)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.privilege",
				$"'{node}' is not a privilege; use admin, staff or builder."));
			return null;
		}

		foreach (var flag in ReadStringList(obj, "flags", []).Where(flag => RoleFlags.Find(flag) is not null))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.flags",
				$"'{flag}' and 'privilege' both give the object a staff role; keep only 'privilege'."));
		}

		return privilege;
	}

	/// <summary>
	/// Parses an attach-mode object: a <c>target</c> ref plus attributes, and the target's
	/// <c>function_invocation_limit:</c>, which is an attribute too. Creation-only keys
	/// (type/name/parent/location/destination/flags/locks/previous_refs) are rejected — an attach
	/// object manages attributes on an existing object and never restructures or destroys it.
	/// </summary>
	private static PackageObjectSpec? ReadAttachObject(
		Dictionary<string, object?> obj, string refName, string path, PackageFormatVersion format,
		List<PackageManifestIssue> issues)
	{
		// Below the format that brought it, 'privilege' is ignored with ReadPrivilege's warning, as any unknown key was.
		var privilegeKnown = format.Major != PrivilegeFormat.Major || format.Minor >= PrivilegeFormat.Minor;
		if (!privilegeKnown)
		{
			ReadPrivilege(obj, path, format, issues);
		}

		foreach (var key in obj.Keys.Where(AttachForbiddenKeys.Contains).Where(key => privilegeKnown || key != "privilege"))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.{key}",
				$"'{key}' is not allowed on a 'target' (attach) object — attach objects manage only attributes."));
		}

		var target = PackageRefScanner.ParseSingle(obj.GetValueOrDefault("target") as string ?? "");
		if (target is null)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.target",
				"'target' must be a single ref ({{$well_known}}, {{?configure}}, or {{dependency/ref}})."));
			return null;
		}

		// Valid attach targets: a well-known object, a configure-supplied
		// object, or a cross-package object from a declared dependency
		// (decision 20.3). A same-package internal ref is not a valid attach
		// target — declare attributes on the created object directly.
		var validTarget = target.Kind is PackageRefKind.WellKnown or PackageRefKind.Configure
			|| (target.Kind == PackageRefKind.Internal && target.Package is not null);
		if (!validTarget)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.target",
				$"'target' must be a {{{{$well_known}}}}, {{{{?configure}}}}, or {{{{dependency/ref}}}} ref, not '{target}'."));
			return null;
		}

		var attributes = WithFunctionInvocationLimit(ReadAttributes(obj, path, issues), obj, path, format, issues);
		if (attributes.Count == 0)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attributes",
				"An attach object must declare at least one attribute or a function_invocation_limit."));
			return null;
		}

		return new PackageObjectSpec(
			refName, PackageObjectType.Thing, "", target, null, null, null, [], [], [],
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), attributes);
	}

	private static PackageRef? ReadRefField(
		Dictionary<string, object?> obj, string key, string parentPath, List<PackageManifestIssue> issues)
	{
		if (obj.GetValueOrDefault(key) is not string text)
		{
			return null;
		}

		var reference = PackageRefScanner.ParseSingle(text);
		if (reference is null)
		{
			issues.Add(PackageManifestIssue.Error($"{parentPath}.{key}",
				$"'{text}' is not a valid ref ({{{{name}}}}, {{{{$well_known}}}}, {{{{?configure}}}}, or {{{{pkg/ref}}}})."));
		}

		return reference;
	}

	private static IReadOnlyDictionary<string, string> ReadStringMap(
		Dictionary<string, object?> obj, string key, string parentPath, List<PackageManifestIssue> issues)
	{
		var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (!obj.TryGetValue(key, out var node) || node is null)
		{
			return result;
		}

		if (node is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error($"{parentPath}.{key}", $"'{key}' must be a mapping."));
			return result;
		}

		foreach (var (rawKey, rawValue) in Normalize(map))
		{
			if (rawValue is string text)
			{
				result[rawKey] = text;
			}
			else
			{
				issues.Add(PackageManifestIssue.Error($"{parentPath}.{key}.{rawKey}", "Value must be a string."));
			}
		}

		return result;
	}

	private static IReadOnlyDictionary<string, PackageAttributeSpec> ReadAttributes(
		Dictionary<string, object?> obj, string parentPath, List<PackageManifestIssue> issues)
	{
		var attributes = new Dictionary<string, PackageAttributeSpec>(StringComparer.OrdinalIgnoreCase);
		if (!obj.TryGetValue("attributes", out var node) || node is null)
		{
			return attributes;
		}

		if (node is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error($"{parentPath}.attributes", "'attributes' must be a mapping."));
			return attributes;
		}

		foreach (var (attrName, rawValue) in Normalize(map))
		{
			var path = $"{parentPath}.attributes.{attrName}";
			if (!AttributeNameRegex().IsMatch(attrName) || attrName.StartsWith('`') || attrName.EndsWith('`'))
			{
				issues.Add(PackageManifestIssue.Error(path,
					"Attribute name must be non-empty without whitespace; attribute-tree backticks may only appear between segments."));
				continue;
			}

			if (PackageRefIndirection.IsReservedAttribute(attrName))
			{
				issues.Add(PackageManifestIssue.Error(path,
					"The PM` attribute tree is reserved for the package engine (ref indirection, decision 20.21)."));
				continue;
			}

			if (attrName.Equals(LiveWire.AttributeName, StringComparison.OrdinalIgnoreCase))
			{
				issues.Add(PackageManifestIssue.Error(path,
					$"{LiveWire.AttributeName} is the engine's; give the object '{FunctionInvocationLimitKey}:' instead."));
				continue;
			}

			if (attributes.ContainsKey(attrName))
			{
				issues.Add(PackageManifestIssue.Error(path, $"Duplicate attribute '{attrName}'."));
				continue;
			}

			switch (rawValue)
			{
				// Shorthand: ATTR: "value"
				case string text:
					attributes[attrName] = new PackageAttributeSpec(text, []);
					break;
				case Dictionary<object, object> entryMap:
					var entry = Normalize(entryMap);
					if (entry.GetValueOrDefault("value") is not string value)
					{
						issues.Add(PackageManifestIssue.Error(path, "Attribute requires a string 'value'."));
						break;
					}

					attributes[attrName] = new PackageAttributeSpec(value, ReadStringList(entry, "flags", issues));
					break;
				default:
					issues.Add(PackageManifestIssue.Error(path,
						"Attribute must be a string value or a mapping with 'value' and optional 'flags'. "
						+ "If the value looked like a string, YAML may have re-parsed it — write MUSHcode as a block scalar (value: |-)."));
					break;
			}
		}

		return attributes;
	}

	/// <summary>
	/// Cross-object validation (decision 20.11): every {{token}} must be a
	/// valid, resolvable ref — malformed bodies, unresolved internal refs,
	/// unknown well-known names, undeclared configure refs, and cross-package
	/// refs to undeclared dependencies are all hard errors. Also enforces
	/// configure typing rules (20.19), previous_refs collision checks (20.15),
	/// and parent-cycle detection.
	/// </summary>
	private void ValidateRefs(
		IReadOnlyList<PackageObjectSpec> objects,
		PackageApplicationSpec? application,
		IReadOnlyDictionary<string, PackageConfigureSpec> configure,
		IReadOnlyList<PackageDependencySpec> dependencies,
		IReadOnlyList<PackageSettingSpec> settings,
		IReadOnlyList<PackageWikiPageSpec> wiki,
		List<PackageManifestIssue> issues)
	{
		var definedRefs = objects.Select(o => o.Ref).ToHashSet(StringComparer.Ordinal);
		var dependencyIds = dependencies.Select(d => d.PackageId).ToHashSet(StringComparer.Ordinal);
		var usedConfigureKeys = new HashSet<string>(StringComparer.Ordinal);
		var usedWellKnownNames = new HashSet<string>(StringComparer.Ordinal);

		void CheckRef(PackageRef reference, string path, bool requiresDbref)
		{
			switch (reference.Kind)
			{
				case PackageRefKind.Internal when reference.Package is not null:
					if (!dependencyIds.Contains(reference.Package))
					{
						issues.Add(PackageManifestIssue.Error(path,
							$"'{reference}' references package '{reference.Package}', which is not listed under 'depends'."));
					}

					break;
				case PackageRefKind.Internal when !definedRefs.Contains(reference.Name):
					issues.Add(PackageManifestIssue.Error(path,
						$"'{reference}' does not match any object ref in this package."));
					break;
				case PackageRefKind.WellKnown when !_wellKnownRefs.Contains(reference.Name):
					issues.Add(PackageManifestIssue.Error(path,
						$"'{reference}' is not a recognized well-known ref ({string.Join(", ", _wellKnownRefs.Order())})."));
					break;
				case PackageRefKind.WellKnown:
					usedWellKnownNames.Add(reference.Name);
					break;
				case PackageRefKind.Configure:
					usedConfigureKeys.Add(reference.Name);
					if (!configure.TryGetValue(reference.Name, out var spec))
					{
						issues.Add(PackageManifestIssue.Error(path,
							$"'{reference}' is not declared under 'configure'."));
					}
					else if (requiresDbref && spec.Type != PackageConfigureType.Dbref)
					{
						issues.Add(PackageManifestIssue.Error(path,
							$"'{reference}' is declared as type '{spec.Type.ToString().ToLowerInvariant()}' but this field requires a dbref-typed configure ref."));
					}

					break;
			}
		}

		void ScanText(string text, string path)
		{
			foreach (var token in PackageRefScanner.Scan(text))
			{
				if (token.Ref is null)
				{
					issues.Add(PackageManifestIssue.Error(path,
						$"'{token.Raw}' is not a valid ref. Escape a literal '{{{{' as '{{{{{{{{'."));
				}
				else
				{
					CheckRef(token.Ref, path, requiresDbref: false);
				}
			}
		}

		// A lock a page requires names its objects by ref (format 1.36).
		foreach (var page in wiki)
		{
			foreach (var key in page.Requires.All.Where(WikiRequirementEntry.IsLock))
			{
				ScanText(key, $"wiki {page.Label}.requires");
			}
		}

		// A private page's lead and each character member is one ref to a character (format 1.26).
		foreach (var page in wiki.Where(page => page.Private is not null))
		{
			foreach (var (principal, _) in page.Private!.Entries.Select(PackageWikiMembers.Split)
				.Where(entry => !PackageWikiMembers.IsRole(entry.Principal)))
			{
				if (PackageRefScanner.ParseSingle(principal) is { } reference)
				{
					CheckRef(reference, $"wiki {page.Label}.private", requiresDbref: true);
					// An object this package creates is known to be a character or not before anything is created; an attached
					// one is checked once its target is found.
					if (reference is { Kind: PackageRefKind.Internal, Package: null }
						&& objects.FirstOrDefault(o => o.Ref == reference.Name) is { IsAttach: false, Type: not PackageObjectType.Player } named)
					{
						issues.Add(PackageManifestIssue.Error($"wiki {page.Label}.private",
							$"'{reference}' is a {named.Type.ToString().ToLowerInvariant()}, and a private page's lead and members are characters."));
					}
				}
			}
		}

		// A setting's value is one ref, to an object a dbref option points at (ReadSettings checks the rest).
		foreach (var setting in settings)
		{
			if (PackageRefScanner.ParseSingle(setting.Value) is { } reference)
			{
				CheckRef(reference, $"settings.{setting.Option}", requiresDbref: true);
			}
		}

		for (var i = 0; i < objects.Count; i++)
		{
			var obj = objects[i];
			var path = $"objects[{i}]";

			foreach (var (fieldName, reference) in new[]
				{ ("target", obj.Target), ("parent", obj.Parent), ("location", obj.Location), ("destination", obj.Destination) })
			{
				if (reference is not null)
				{
					CheckRef(reference, $"{path}.{fieldName}", requiresDbref: true);
				}
			}

			foreach (var previous in obj.PreviousRefs.Where(definedRefs.Contains))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.previous_refs",
					$"'{previous}' is also a current object ref; previous_refs may only contain retired names."));
			}

			foreach (var (attrName, attr) in obj.Attributes)
			{
				ScanText(attr.Value, $"{path}.attributes.{attrName}");
			}

			foreach (var (lockName, lockValue) in obj.Locks)
			{
				ScanText(lockValue, $"{path}.locks.{lockName}");
			}
		}

		// Application-package fields share the configure machinery: any
		// {{?configure}}/{{$well_known}}/{{dependency/ref}} token in a string
		// field must resolve, exactly as attribute values do.
		if (application is not null)
		{
			(string Field, string? Value)[] appFields =
			[
				("display_name", application.DisplayName), ("icon", application.Icon),
				("schema_url", application.SchemaUrl), ("data_url", application.DataUrl),
				("submit_route", application.SubmitRoute), ("minimum_role", application.MinimumRole),
				("nav_placement", application.NavPlacement), ("scope", application.Scope),
				("oob_package", application.OobPackage), ("permission", application.Permission),
				("nav_url", application.NavUrl), ("unread_url", application.UnreadUrl)
			];
			foreach (var (fieldName, value) in appFields)
			{
				if (value is not null)
				{
					ScanText(value, $"application.{fieldName}");
				}
			}

			foreach (var zone in application.Zones)
			{
				ScanText(zone, "application.zones");
			}
		}

		foreach (var unused in configure.Keys.Where(k => !usedConfigureKeys.Contains(k)))
		{
			issues.Add(PackageManifestIssue.Warning($"configure.{unused}",
				$"Configure ref '{{{{?{unused}}}}}' is declared but never used."));
		}

		// Same-package refs of every kind share the PM`REFS`<NAME> indirection
		// namespace (decision 20.21) — cross-kind name collisions are errors.
		foreach (var name in definedRefs.Intersect(configure.Keys, StringComparer.Ordinal))
		{
			issues.Add(PackageManifestIssue.Error("configure",
				$"'{name}' is both an object ref and a configure key; they would collide in the PM`REFS`{name.ToUpperInvariant()} indirection attribute."));
		}

		foreach (var name in definedRefs.Intersect(usedWellKnownNames, StringComparer.Ordinal))
		{
			issues.Add(PackageManifestIssue.Error("objects",
				$"Object ref '{name}' collides with the well-known ref '{{{{${name}}}}}' in the PM`REFS`{name.ToUpperInvariant()} indirection attribute."));
		}

		foreach (var name in configure.Keys.Intersect(usedWellKnownNames, StringComparer.Ordinal))
		{
			issues.Add(PackageManifestIssue.Error("configure",
				$"Configure key '{name}' collides with the well-known ref '{{{{${name}}}}}' in the PM`REFS`{name.ToUpperInvariant()} indirection attribute."));
		}

		DetectParentCycles(objects, issues);
	}

	/// <summary>Reports any cycle formed by intra-package parent references.</summary>
	private static void DetectParentCycles(IReadOnlyList<PackageObjectSpec> objects, List<PackageManifestIssue> issues)
	{
		var parentByRef = objects
			.Where(o => o.Parent is { Kind: PackageRefKind.Internal, Package: null })
			.ToDictionary(o => o.Ref, o => o.Parent!.Name, StringComparer.Ordinal);

		var reported = new HashSet<string>(StringComparer.Ordinal);
		foreach (var start in parentByRef.Keys)
		{
			var seen = new HashSet<string>(StringComparer.Ordinal) { start };
			var current = start;
			while (parentByRef.TryGetValue(current, out var next))
			{
				if (!seen.Add(next))
				{
					var cycle = string.Join(" -> ", seen.Append(next).Select(r => $"{{{{{r}}}}}"));
					if (reported.Add(next))
					{
						issues.Add(PackageManifestIssue.Error("objects", $"Parent cycle detected: {cycle}."));
					}

					break;
				}

				current = next;
			}
		}
	}
}
