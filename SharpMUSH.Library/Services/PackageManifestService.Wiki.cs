using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>wiki:</c> block and the <c>locale:</c> key (format 1.4).</summary>
public partial class PackageManifestService
{
	private static readonly IReadOnlySet<string> KnownWikiKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"page", "title", "categories", "file", "markdown", "requires", "published", "pin", "private"
	};

	/// <summary>The namespaces a package page may be in. Biographies and engine pages are not package content.</summary>
	private static readonly IReadOnlySet<WikiNamespace> PackageWikiNamespaces = new HashSet<WikiNamespace>
	{
		WikiNamespace.Main, WikiNamespace.Help, WikiNamespace.Category
	};

	/// <summary>The first format that supports an authored package wiki entrance.</summary>
	public static PackageFormatVersion WikiLandingPageFormat { get; } = new(1, 14);

	/// <summary>
	/// Validates authored landing metadata, including programmatically supplied manifests. Installers must
	/// check these issues before writing package state. This does not resolve an installed page binding.
	/// </summary>
	public static IReadOnlyList<PackageManifestIssue> ValidateWikiLandingPage(PackageManifest manifest)
	{
		ArgumentNullException.ThrowIfNull(manifest);
		var issues = new List<PackageManifestIssue>();
		ValidateWikiLandingPage(manifest.Format, manifest.Kind, manifest.WikiPages, manifest.WikiLandingPage, issues);
		return issues;
	}

	private static void ValidateWikiLandingPage(
		PackageFormatVersion format, PackageKind kind, IReadOnlyList<PackageWikiPageSpec> pages,
		PackageWikiLandingPageSpec? landing, List<PackageManifestIssue> issues)
	{
		if (landing is null) return;
		const string key = "wiki_landing_page";
		if (format.Major < WikiLandingPageFormat.Major
			|| format.Major == WikiLandingPageFormat.Major && format.Minor < WikiLandingPageFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' needs format {WikiLandingPageFormat} or later."));
		}

		if (kind is not (PackageKind.Softcode or PackageKind.Application))
		{
			issues.Add(PackageManifestIssue.Error(key, "Only softcode and application packages can declare a wiki landing page."));
		}

		if (!PackageWikiNamespaces.Contains(landing.Namespace) || landing.Page is null || !IsPageSlug(landing.Page))
		{
			issues.Add(PackageManifestIssue.Error(key, "The landing page must name a canonical main, help or category page slug."));
			return;
		}

		if (pages.Count(page => page.Namespace == landing.Namespace && page.Page == landing.Page) != 1)
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{landing.Label}' must name exactly one page declared in 'wiki'."));
		}
	}

	private static PackageWikiLandingPageSpec? ReadWikiLandingPage(
		Dictionary<string, object?> doc, PackageFormatVersion format, PackageKind kind,
		IReadOnlyList<PackageWikiPageSpec> pages, List<PackageManifestIssue> issues)
	{
		const string key = "wiki_landing_page";
		if (!doc.TryGetValue(key, out var node)) return null;
		// Match earlier gated metadata: old formats ignore even malformed nodes.
		if (format.Major == WikiLandingPageFormat.Major && format.Minor < WikiLandingPageFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'{key}' needs format {WikiLandingPageFormat} or later and is ignored; set format: {WikiLandingPageFormat}."));
			return null;
		}

		if (node is not string text || text.Any(character => char.IsControl(character) && character != '\t'
			|| character is '\u2028' or '\u2029'))
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' must be a nonempty single-line namespace:slug scalar."));
			return null;
		}

		if (ReadWikiPageName(text.Trim(), key, format, issues) is not { } page) return null;
		var landing = new PackageWikiLandingPageSpec(page.Namespace, page.Slug);
		ValidateWikiLandingPage(format, kind, pages, landing, issues);
		return landing;
	}

	/// <summary>The longest slug, in UTF-8 bytes: it is part of a stored key, which has a limit of its own.</summary>
	private const int MaxPageSlugBytes = 200;

	/// <summary>The locale the pages are written in, canonical; null when the manifest names none.</summary>
	private static string? ReadLocale(Dictionary<string, object?> doc, List<PackageManifestIssue> issues)
	{
		if (OptionalString(doc, "locale", issues) is not { } text)
		{
			return null;
		}

		switch (WikiHelpers.NormalizeLocale(text))
		{
			case string locale:
				return locale;
			case Error<string> error:
				issues.Add(PackageManifestIssue.Error("locale", error.Value));
				return null;
		}

		return null;
	}

	/// <summary>
	/// The wiki pages a package ships. Each is identified by its namespace and slug; the body is a file inside the
	/// package directory or inline Markdown, never both, and is literal text (no <c>{{ref}}</c> substitution).
	/// </summary>
	private static IReadOnlyList<PackageWikiPageSpec> ReadWiki(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, PackageDeclarations declared,
		bool hasDependencies, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue("wiki", out var node) || node is null)
		{
			return [];
		}

		// A theme, layout style, sound pack, style pack or tile map package is told once, by ReadThemes, ReadLayouts, ReadSoundPacks, ReadStyleChoices or ReadTileMaps, what it ships.
		if (PackageKindNames.ShipsOneBlock(kind))
		{
			return [];
		}

		if (kind is PackageKind.Plugin or PackageKind.Ui)
		{
			issues.Add(PackageManifestIssue.Error("wiki",
				"A plugin package cannot declare 'wiki'; ship the pages in a softcode package it depends on."));
			return [];
		}

		var declaredPermissions = declared.Permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
		var result = new List<PackageWikiPageSpec>();
		var seen = new HashSet<(WikiNamespace, string)>();
		foreach (var (entry, path) in Entries(doc, "wiki", "wiki", KnownWikiKeys, issues))
		{
			if (ReadWikiPage(entry, path, format, declaredPermissions, hasDependencies, issues) is not { } page)
			{
				continue;
			}

			if (!seen.Add((page.Namespace, page.Page)))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.page", $"Page {page.Label} is listed more than once."));
				continue;
			}

			result.Add(page);
		}

		// Inline bodies are here to check; a file: body is checked when it is read (PackageWikiBodies).
		foreach (var page in result.Where(page => page.Markdown is not null))
		{
			issues.AddRange(PackageWikiLinks.Check(page, result, $"wiki {page.Label}"));
		}

		return result;
	}

	private static PackageWikiPageSpec? ReadWikiPage(
		Dictionary<string, object?> entry, string path, PackageFormatVersion format, IReadOnlySet<string> declaredPermissions,
		bool hasDependencies, List<PackageManifestIssue> issues)
	{
		var errors = issues.Count(i => i.Severity == PackageManifestIssueSeverity.Error);

		if (entry.ContainsKey("namespace"))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.namespace",
				"'namespace' is part of 'page': write the page as namespace:slug, such as help:orc_license_notice."));
		}

		var name = ReadWikiPageName(entry, path, format, issues);

		var title = (entry.GetValueOrDefault("title") as string)?.Trim() ?? "";
		if (title.Length == 0 || title.Any(char.IsControl))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.title", "A page needs a title on one line."));
		}

		var categories = ReadWikiCategories(entry, path, issues);
		var (file, markdown) = ReadWikiBody(entry, path, issues);
		var published = ReadWikiFlag(entry, "published", path, true, issues);
		var pin = ReadWikiFlag(entry, "pin", path, false, issues);
		if (pin && name is { Namespace: not WikiNamespace.Category })
		{
			issues.Add(PackageManifestIssue.Error($"{path}.pin", "Only a category page can pin its category to the wiki home."));
		}

		var requires = ReadWikiRequires(entry, path, format, declaredPermissions, hasDependencies, issues);
		var isPrivate = ReadWikiPrivate(entry, path, format, issues);

		if (issues.Count(i => i.Severity == PackageManifestIssueSeverity.Error) > errors || name is not { } page)
		{
			return null;
		}

		return new PackageWikiPageSpec(page.Slug, page.Namespace, title, categories, file, markdown, requires, published, pin)
		{
			Private = isPrivate
		};
	}

	/// <summary>
	/// The page's identity, <c>page: &lt;namespace&gt;:&lt;slug&gt;</c>: a namespace a package may ship (main, help or
	/// category, lower case) and a slug the wiki keeps as it is. Null, with the error, otherwise.
	/// </summary>
	private static (WikiNamespace Namespace, string Slug)? ReadWikiPageName(
		Dictionary<string, object?> entry, string path, PackageFormatVersion format, List<PackageManifestIssue> issues)
		=> ReadWikiPageName((entry.GetValueOrDefault("page") as string)?.Trim() ?? "", $"{path}.page", format, issues);

	private static (WikiNamespace Namespace, string Slug)? ReadWikiPageName(
		string text, string path, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var colon = text.IndexOf(':');
		if (colon < 0)
		{
			issues.Add(PackageManifestIssue.Error(path,
				$"'{text}' does not name its namespace: write namespace:slug, such as main:{(text.Length == 0 ? "coast_road" : WikiHelpers.Slugify(text))}."));
			return null;
		}

		var prefix = text[..colon];
		var slug = text[(colon + 1)..];
		if (prefix is not ("main" or "help" or "category"))
		{
			issues.Add(PackageManifestIssue.Error(path,
				WikiHelpers.ParseNamespace(prefix) is { } ns && PackageWikiNamespaces.Contains(ns)
					? $"'{prefix}' is written in lower case: {WikiHelpers.NamespaceName(ns)}:{slug}."
					: WikiHelpers.ParseNamespace(prefix) is { } other
						? $"A package cannot ship {WikiHelpers.NamespaceName(other)} pages: biographies and engine pages are the game's. Use main, help or category."
						: $"'{prefix}' is not a namespace: main, help or category."));
			return null;
		}

		if (!IsPageSlug(slug))
		{
			issues.Add(PackageManifestIssue.Error(path,
				$"'{slug}' is not a page slug: lowercase, no spaces (use _), no ':', and one the wiki keeps as it is, such as {prefix}:coast_road."));
			return null;
		}

		if (slug.Contains('/') && format.Major == WikiSubpagesFormat.Major && format.Minor < WikiSubpagesFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error(path,
				$"'{slug}' is a subpage, which needs format {WikiSubpagesFormat} or later; set format: \"{WikiSubpagesFormat}\"."));
			return null;
		}

		if (WikiSubpages.NameProblem(slug) is { } problem)
		{
			issues.Add(PackageManifestIssue.Error(path, problem));
			return null;
		}

		return WikiHelpers.ParseNamespace(prefix) is { } parsed ? (parsed, slug) : null;
	}

	/// <summary>A slug the wiki keeps as it is, and one a URL and a key can carry.</summary>
	private static bool IsPageSlug(string page)
		=> page.Length > 0
			&& System.Text.Encoding.UTF8.GetByteCount(page) <= MaxPageSlugBytes
			&& WikiHelpers.Slugify(page) == page
			&& !page.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ':' or '\\' or '#' or '?');

	private static IReadOnlyList<string> ReadWikiCategories(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var names = entry.GetValueOrDefault("categories") switch
		{
			null => [],
			string single => [single],
			List<object> list => list.Select(item => item as string).ToList(),
			_ => null
		};

		if (names is null)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.categories", "'categories' must be a list of category names."));
			return [];
		}

		var result = new List<string>();
		for (var i = 0; i < names.Count; i++)
		{
			if (names[i]?.Trim() is not { Length: > 0 } name || name.Any(char.IsControl) || WikiHelpers.CategoryKey(name).Length == 0)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.categories[{i}]", "A category is a name on one line."));
				continue;
			}

			result.Add(name);
		}

		return result;
	}

	/// <summary>The body: exactly one of <c>file:</c> (a path inside the package directory) and <c>markdown:</c>.</summary>
	private static (string? File, string? Markdown) ReadWikiBody(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var fileNode = entry.GetValueOrDefault("file");
		var markdownNode = entry.GetValueOrDefault("markdown");
		if ((fileNode is null) == (markdownNode is null))
		{
			issues.Add(PackageManifestIssue.Error(path, "A page needs exactly one of 'file' and 'markdown'."));
			return (null, null);
		}

		if (markdownNode is not null)
		{
			if (markdownNode is not string markdown)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.markdown", "'markdown' must be text; use a block scalar (|)."));
				return (null, null);
			}

			return (null, PackageWikiContent.NormalizeMarkdown(markdown));
		}

		if (fileNode is not string file || PackageFilePath.Normalize(file) is not { } normalized)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.file",
				$"'{fileNode}' is not a file inside the package directory: a relative path with '/', no '..', such as wiki/coast-road.md."));
			return (null, null);
		}

		return (normalized, null);
	}

	private static bool ReadWikiFlag(Dictionary<string, object?> entry, string key, string path, bool fallback, List<PackageManifestIssue> issues)
	{
		if (entry.GetValueOrDefault(key) is not { } node)
		{
			return fallback;
		}

		if (bool.TryParse(node.ToString(), out var value))
		{
			return value;
		}

		issues.Add(PackageManifestIssue.Error($"{path}.{key}", $"'{key}' must be true or false."));
		return fallback;
	}

	/// <summary>
	/// What the page itself requires per action. A permission must be built in or a custom one: declared in the
	/// manifest's <c>permissions:</c>, or one the game must already have, which the plan checks. A package that
	/// depends on another may name that package's permissions, which the manifest cannot see, so it is not warned.
	/// An entry may also be a lock key (format 1.36), naming objects by ref.
	/// </summary>
	private static PackageWikiRequires ReadWikiRequires(
		Dictionary<string, object?> entry, string path, PackageFormatVersion format, IReadOnlySet<string> declaredPermissions,
		bool hasDependencies, List<PackageManifestIssue> issues)
	{
		if (entry.GetValueOrDefault("requires") is not { } node)
		{
			return PackageWikiRequires.None;
		}

		if (node is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.requires", "'requires' maps view, edit and delete to the permissions and locks each needs."));
			return PackageWikiRequires.None;
		}

		var byAction = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (var (rawAction, rawScopes) in Normalize(map))
		{
			var action = rawAction.Trim().ToLowerInvariant();
			var actionPath = $"{path}.requires.{rawAction}";
			if (action is not ("view" or "edit" or "delete"))
			{
				issues.Add(PackageManifestIssue.Error(actionPath, $"'{rawAction}' is not an action: view, edit or delete."));
				continue;
			}

			var scopes = rawScopes switch
			{
				string single => [single],
				List<object> list => list.Select(item => item as string ?? "").ToList(),
				_ => new List<string>()
			};
			if (rawScopes is not (string or List<object>))
			{
				issues.Add(PackageManifestIssue.Error(actionPath, "Must be a list of permissions and locks."));
				continue;
			}

			var valid = new List<string>();
			foreach (var scope in scopes.SelectMany(WikiRequirementEntry.Normalize))
			{
				if (WikiRequirementEntry.IsLock(scope))
				{
					if (IsBefore(format, WikiCollectionFormat))
					{
						issues.Add(PackageManifestIssue.Error(actionPath,
							$"'{scope}' is not a permission. A lock needs format {WikiCollectionFormat} or later; set format: {WikiCollectionFormat}."));
						continue;
					}

					valid.Add(scope);
				}
				else if (PortalPermission.IsKnown(scope))
				{
					valid.Add(scope);
				}
				else if (CustomPermissions.IsValidName(scope))
				{
					valid.Add(scope);
					if (!declaredPermissions.Contains(scope) && !hasDependencies)
					{
						issues.Add(PackageManifestIssue.Warning(actionPath,
							$"{scope} is not declared under permissions; the game must already define it."));
					}
				}
				else
				{
					issues.Add(PackageManifestIssue.Error(actionPath, $"'{scope}' is not a permission."));
				}
			}

			byAction[action] = valid;
		}

		return PackageWikiRequires.Of(byAction.GetValueOrDefault("view"), byAction.GetValueOrDefault("edit"),
			byAction.GetValueOrDefault("delete"));
	}
}
