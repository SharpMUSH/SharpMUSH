using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Reads what format 1.26 adds for wiki pages: <c>kind: wiki</c>, a page's <c>private:</c> block, and
/// <c>pin_order:</c>.
/// </summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>kind: wiki</c>, <c>private:</c> on a page and <c>pin_order:</c>.</summary>
	public static PackageFormatVersion WikiKindFormat { get; } = new(1, 26);

	/// <summary>The first format with <c>listed:</c> in a page's <c>private:</c> block.</summary>
	public static PackageFormatVersion ListedFormat { get; } = new(1, 27);

	/// <summary>
	/// The keys a wiki package may not carry, and why. <c>application</c>, <c>binaries</c>, <c>themes</c>,
	/// <c>commands</c>, <c>wiki_landing_page</c> and <c>objects</c> are reported by their own readers.
	/// </summary>
	private static readonly IReadOnlyList<(string Key, string Reason)> WikiKindForbiddenKeys =
	[
		("attributes", "A wiki package ships pages, not attribute definitions. Put them in a softcode package and 'depends' on it."),
		("plugins", "A wiki package runs no code. Put the code in a softcode package and 'depends' on it."),
		("configure", "A wiki package asks no questions at install. Put the softcode in a separate package and 'depends' on it."),
		("preferences", "A wiki package declares no player preferences. Put them in a softcode package and 'depends' on it."),
		("wiki_collection_name", "A wiki package's pages are the game's own wiki, not a collection, so they have no collection name."),
		("wiki_collection", "A wiki package's pages are the game's own wiki, so they are in no package's collection."),
	];

	private static bool IsBefore(PackageFormatVersion format, PackageFormatVersion gate)
		=> format.Major == gate.Major && format.Minor < gate.Minor;

	/// <summary>
	/// Checks what <c>kind: wiki</c> asks of a manifest: the format that brings it, a <c>wiki:</c> list, and none of
	/// the keys that belong to code or to a collection.
	/// </summary>
	private static void CheckWikiKind(Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format,
		List<PackageManifestIssue> issues)
	{
		if (kind != PackageKind.Wiki)
		{
			return;
		}

		if (IsBefore(format, WikiKindFormat))
		{
			issues.Add(PackageManifestIssue.Error("kind", $"'kind: wiki' needs format {WikiKindFormat} or later; set format: \"{WikiKindFormat}\"."));
		}

		foreach (var (key, reason) in WikiKindForbiddenKeys.Where(entry => doc.ContainsKey(entry.Key)))
		{
			issues.Add(PackageManifestIssue.Error(key, $"{reason} Remove '{key}'."));
		}

		if (doc.GetValueOrDefault("wiki") is not List<object> { Count: > 0 })
		{
			issues.Add(PackageManifestIssue.Error("wiki", "A wiki package requires a 'wiki' list of at least one page."));
		}
	}

	/// <summary>
	/// Reads a page's <c>private:</c> block: a <c>lead</c> (a character ref, <c>{{$package_manager}}</c> when left
	/// out), <c>members</c>, each <c>&lt;ref or role:slug&gt;/&lt;reader|contributor|lead&gt;</c>, and <c>listed</c>
	/// (format 1.27), true to show the page's title to readers who are not members. Null for a public page.
	/// </summary>
	private static PackageWikiPrivateSpec? ReadWikiPrivate(Dictionary<string, object?> entry, string path,
		PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (!entry.TryGetValue("private", out var node) || node is null)
		{
			return null;
		}

		var key = $"{path}.private";
		if (IsBefore(format, WikiKindFormat))
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'private' needs format {WikiKindFormat} or later and is ignored; set format: \"{WikiKindFormat}\"."));
			return null;
		}

		if (node is not Dictionary<object, object> map)
		{
			issues.Add(PackageManifestIssue.Error(key, "'private' is a mapping with 'lead' and 'members'."));
			return null;
		}

		var fields = Normalize(map);
		foreach (var unknown in fields.Keys.Where(k => k is not ("lead" or "members" or "listed")))
		{
			issues.Add(PackageManifestIssue.Warning($"{key}.{unknown}", $"Unknown key '{unknown}' is ignored."));
		}

		var lead = fields.GetValueOrDefault("lead") switch
		{
			null => $"{{{{${WellKnownRefs.PackageManager}}}}}",
			string text => text.Trim(),
			_ => ""
		};
		if (PackageRefScanner.ParseSingle(lead) is null)
		{
			issues.Add(PackageManifestIssue.Error($"{key}.lead",
				$"'{lead}' is not a character ref: the lead is one character, such as {{{{$package_manager}}}}."));
		}

		var raw = fields.GetValueOrDefault("members") switch
		{
			null => [],
			string single => [single],
			List<object> list => list.Select(item => item as string ?? "").ToList(),
			_ => null
		};
		if (raw is null)
		{
			issues.Add(PackageManifestIssue.Error($"{key}.members", "'members' is a list of <ref or role:slug>/<reader|contributor|lead>."));
			return null;
		}

		var members = new List<string>();
		var principals = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { lead };
		for (var i = 0; i < raw.Count; i++)
		{
			var memberPath = $"{key}.members[{i}]";
			var (principal, level) = PackageWikiMembers.Split(raw[i]);
			if (!PackageWikiMembers.Levels.Contains(level))
			{
				issues.Add(PackageManifestIssue.Error(memberPath,
					$"'{raw[i]}' does not end in a level: write <ref or role:slug>/reader, /contributor or /lead."));
				continue;
			}

			if (PackageWikiMembers.IsRole(principal))
			{
				var slug = principal["role:".Length..].Trim().ToLowerInvariant();
				if (!RoleNames.IsValidShortName(slug))
				{
					issues.Add(PackageManifestIssue.Error(memberPath, $"'{principal}' does not name a role. {RoleNames.ShortNameRule}"));
					continue;
				}

				principal = $"role:{slug}";
			}
			else if (PackageRefScanner.ParseSingle(principal) is null)
			{
				issues.Add(PackageManifestIssue.Error(memberPath,
					$"'{principal}' is neither a role (role:slug) nor a character ref (such as {{{{$package_manager}}}})."));
				continue;
			}

			if (!principals.Add(principal))
			{
				issues.Add(PackageManifestIssue.Error(memberPath, $"{principal} is a member more than once."));
				continue;
			}

			members.Add($"{principal}/{level}");
		}

		return new PackageWikiPrivateSpec(lead, members) { Listed = ReadListed(fields, key, format, issues) };
	}

	/// <summary>
	/// A <c>private:</c> block's <c>listed:</c>, true or false; false when left out. Before format 1.27 it is a warning
	/// and ignored, so the page stays unlisted.
	/// </summary>
	private static bool ReadListed(Dictionary<string, object?> fields, string key, PackageFormatVersion format,
		List<PackageManifestIssue> issues)
	{
		if (!fields.TryGetValue("listed", out var node) || node is null)
		{
			return false;
		}

		if (IsBefore(format, ListedFormat))
		{
			issues.Add(PackageManifestIssue.Warning($"{key}.listed",
				$"'listed' needs format {ListedFormat} or later and is ignored; set format: \"{ListedFormat}\"."));
			return false;
		}

		switch (node)
		{
			case bool listed:
				return listed;
			case string text when bool.TryParse(text.Trim(), out var parsed):
				return parsed;
			default:
				issues.Add(PackageManifestIssue.Error($"{key}.listed", "'listed' is true or false."));
				return false;
		}
	}

	/// <summary>
	/// Reads <c>pin_order:</c>: the category keys this package pins, in the order the wiki home shows them after the
	/// game's own. Sets each pinned category page's <see cref="PackageWikiPageSpec.PinRank"/>. A key no page of the
	/// package pins is a warning.
	/// </summary>
	private static (IReadOnlyList<string> Order, IReadOnlyList<PackageWikiPageSpec> Pages) ReadPinOrder(
		Dictionary<string, object?> doc, PackageFormatVersion format, IReadOnlyList<PackageWikiPageSpec> pages,
		List<PackageManifestIssue> issues)
	{
		const string key = "pin_order";
		if (!doc.TryGetValue(key, out var node) || node is null)
		{
			return ([], pages);
		}

		if (IsBefore(format, WikiKindFormat))
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'{key}' needs format {WikiKindFormat} or later and is ignored; set format: \"{WikiKindFormat}\"."));
			return ([], pages);
		}

		if (node is not List<object> list)
		{
			issues.Add(PackageManifestIssue.Error(key, $"'{key}' is a list of the category keys this package pins."));
			return ([], pages);
		}

		var pinned = pages.Where(page => page is { Namespace: WikiNamespace.Category, Pin: true })
			.ToDictionary(page => WikiHelpers.CategoryKey(page.Page), StringComparer.Ordinal);
		var order = new List<string>();
		for (var i = 0; i < list.Count; i++)
		{
			var text = (list[i] as string)?.Trim() ?? "";
			var categoryKey = WikiHelpers.CategoryKey(text);
			if (categoryKey.Length == 0)
			{
				issues.Add(PackageManifestIssue.Error($"{key}[{i}]", "A category key is a name on one line."));
				continue;
			}

			if (order.Contains(categoryKey))
			{
				issues.Add(PackageManifestIssue.Warning($"{key}[{i}]", $"'{text}' is listed twice."));
				continue;
			}

			if (!pinned.ContainsKey(categoryKey))
			{
				issues.Add(PackageManifestIssue.Warning($"{key}[{i}]",
					$"'{text}' is not a category this package pins (a category page with pin: true); it is ignored."));
				continue;
			}

			order.Add(categoryKey);
		}

		var ranked = pages.Select(page => page is { Namespace: WikiNamespace.Category, Pin: true }
				&& order.IndexOf(WikiHelpers.CategoryKey(page.Page)) is var rank and >= 0
			? page with { PinRank = rank }
			: page).ToList();
		return (order, ranked);
	}
}
