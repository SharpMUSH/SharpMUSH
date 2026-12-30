using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// The permissions, and since format 1.36 the locks, that a package page requires per action (the <c>requires:</c> map
/// of a <c>wiki:</c> entry, format 1.4). Each list is as <see cref="WikiRequirementEntry"/> stores it, without
/// duplicates, in ordinal order, so two sets compare by their lists. A page's requirements only add to what its namespace and categories require.
/// </summary>
/// <param name="View">What reading the page requires (the wiki's <c>Read</c> action).</param>
/// <param name="Edit">What editing it requires.</param>
/// <param name="Delete">What deleting it requires.</param>
public sealed record PackageWikiRequires(IReadOnlyList<string> View, IReadOnlyList<string> Edit, IReadOnlyList<string> Delete)
{
	/// <summary>A page that requires nothing of its own.</summary>
	public static PackageWikiRequires None { get; } = new([], [], []);

	/// <summary>True when no action requires anything.</summary>
	public bool IsEmpty => View.Count == 0 && Edit.Count == 0 && Delete.Count == 0;

	/// <summary>Every permission and lock named, once each.</summary>
	public IEnumerable<string> All => View.Concat(Edit).Concat(Delete).Distinct(StringComparer.Ordinal);

	/// <summary>The same set with each list as it is stored (<see cref="WikiRequirementEntry"/>), de-duplicated and sorted.</summary>
	public static PackageWikiRequires Of(IEnumerable<string>? view, IEnumerable<string>? edit, IEnumerable<string>? delete)
		=> new(WikiRequirementEntry.NormalizeAll(view ?? []), WikiRequirementEntry.NormalizeAll(edit ?? []),
			WikiRequirementEntry.NormalizeAll(delete ?? []));

	/// <summary>True when both sets name the same permissions and locks for every action.</summary>
	public bool SameAs(PackageWikiRequires other)
		=> View.SequenceEqual(other.View, StringComparer.Ordinal)
			&& Edit.SequenceEqual(other.Edit, StringComparer.Ordinal)
			&& Delete.SequenceEqual(other.Delete, StringComparer.Ordinal);
}

/// <summary>
/// A wiki page a package ships (the <c>wiki:</c> block, format 1.4). The page's identity is
/// <c>(Namespace, Page)</c>: the slug is never derived from the title, so a new title moves nothing.
/// </summary>
/// <param name="Page">The page's slug, unchanged by <see cref="WikiHelpers.Slugify"/>.</param>
/// <param name="Namespace">Main, Help or Category; biographies and engine pages are not package content.</param>
/// <param name="Title">The page's title.</param>
/// <param name="Categories">The categories it is filed in, as names; keyed with <see cref="WikiHelpers.CategoryKey"/>.</param>
/// <param name="File">The body's path inside the package directory (<c>file:</c>), or null for an inline body.</param>
/// <param name="Markdown">
/// The body: the inline <c>markdown:</c>, or the file's text once <c>PackageWikiBodies</c> has read it. Null only
/// for a <c>file:</c> page that has not been read yet, which cannot be planned.
/// </param>
/// <param name="Requires">What the page itself requires per action.</param>
/// <param name="Published">False to install it as a draft.</param>
/// <param name="Pin">For a category page, pin the category to the wiki home.</param>
public sealed record PackageWikiPageSpec(
	string Page,
	WikiNamespace Namespace,
	string Title,
	IReadOnlyList<string> Categories,
	string? File,
	string? Markdown,
	PackageWikiRequires Requires,
	bool Published = true,
	bool Pin = false)
{
	/// <summary>The namespace as stored and routed, lowercase.</summary>
	public string NamespaceName => WikiHelpers.NamespaceName(Namespace);

	/// <summary><c>help:orc_license_notice</c>, the way a manifest names the page and messages name it.</summary>
	public string Label => $"{NamespaceName}:{Page}";

	/// <summary>The page's <c>private:</c> block (format 1.26): its lead and members as the manifest writes them; null for a public page.</summary>
	public PackageWikiPrivateSpec? Private { get; init; }

	/// <summary>
	/// The members the apply writes, each <c>&lt;principal&gt;/&lt;level&gt;</c> with its ref resolved to a character's
	/// objid (see <see cref="PackageWikiMembers"/>); null until the installer has resolved <see cref="Private"/>.
	/// </summary>
	public IReadOnlyList<string>? ResolvedMembers { get; init; }

	/// <summary>The members as the plan compares them: <see cref="ResolvedMembers"/>, else the manifest's own text.</summary>
	public IReadOnlyList<string> Members => PackageWikiMembers.Normalize(ResolvedMembers ?? Private?.Entries ?? []);

	/// <summary>True when the page is private and its <c>private:</c> block says <c>listed: true</c> (format 1.27).</summary>
	public bool Listed => Private?.Listed == true;

	/// <summary>For a pinned category page, its place in <c>pin_order:</c> (format 1.26), first is 0; null for none.</summary>
	public int? PinRank { get; init; }
}

/// <summary>
/// A package page's <c>private:</c> block (format 1.26): the page is private, read only by its members and
/// <c>wiki.admin</c> holders.
/// </summary>
/// <param name="Lead">The character who leads the page, a ref such as <c>{{$package_manager}}</c>.</param>
/// <param name="Members">Each other member, <c>&lt;ref or role:slug&gt;/&lt;reader|contributor|lead&gt;</c>.</param>
public sealed record PackageWikiPrivateSpec(string Lead, IReadOnlyList<string> Members)
{
	/// <summary>
	/// <c>listed:</c> (format 1.27): readers who are not members see the page's title, marked as locked, in listings,
	/// title search and links, and still cannot read it. False by default.
	/// </summary>
	public bool Listed { get; init; }

	/// <summary>The lead as a member entry, then the members.</summary>
	public IReadOnlyList<string> Entries => [$"{Lead}/{PackageWikiMembers.LeadLevel}", .. Members];
}

/// <summary>
/// Member entries of a private package page, <c>&lt;principal&gt;/&lt;level&gt;</c>: a principal is a character's objid,
/// <c>role:&lt;slug&gt;</c>, or (before the apply resolves it) a <c>{{ref}}</c>.
/// </summary>
public static class PackageWikiMembers
{
	/// <summary>The levels, lowest first.</summary>
	public static IReadOnlyList<string> Levels { get; } = ["reader", "contributor", "lead"];

	/// <summary>The level a private page's lead has.</summary>
	public const string LeadLevel = "lead";

	/// <summary>The principal and level of an entry; the level is what follows the last <c>/</c>.</summary>
	public static (string Principal, string Level) Split(string entry)
	{
		var slash = entry.LastIndexOf('/');
		return slash < 0 ? (entry.Trim(), "") : (entry[..slash].Trim(), entry[(slash + 1)..].Trim().ToLowerInvariant());
	}

	/// <summary>True when a principal names a role.</summary>
	public static bool IsRole(string principal) => principal.StartsWith("role:", StringComparison.OrdinalIgnoreCase);

	/// <summary>One entry per principal, the highest level kept, lowercased levels and role names, in ordinal order.</summary>
	public static IReadOnlyList<string> Normalize(IEnumerable<string> entries)
		=> entries
			.Select(Split)
			.Where(entry => entry.Principal.Length > 0 && Levels.Contains(entry.Level))
			.Select(entry => (Principal: IsRole(entry.Principal) ? entry.Principal.ToLowerInvariant() : entry.Principal, entry.Level))
			.GroupBy(entry => entry.Principal, StringComparer.OrdinalIgnoreCase)
			.Select(group => $"{group.Key}/{group.MaxBy(entry => Rank(entry.Level)).Level}")
			.Order(StringComparer.Ordinal)
			.ToList();

	/// <summary>The rank of a level, reader lowest.</summary>
	public static int Rank(string level) => Levels.ToList().IndexOf(level);
}

/// <summary>The authored identity of a declared package wiki entrance (format 1.14).</summary>
/// <param name="Namespace">Main, Help or Category, as for a shipped wiki page.</param>
/// <param name="Page">The canonical authored page slug; never derived from a title.</param>
public sealed record PackageWikiLandingPageSpec(WikiNamespace Namespace, string Page)
{
	/// <summary>The exact <c>namespace:slug</c> authored key.</summary>
	public string Label => $"{WikiHelpers.NamespaceName(Namespace)}:{Page}";
}

/// <summary>
/// What a package page holds, field by field: the unit the upgrade merge compares. A baseline, the live page and
/// the new version are each one of these. <see cref="Categories"/> are keys, sorted; <see cref="Markdown"/> has
/// <c>\n</c> line ends.
/// </summary>
public sealed record PackageWikiContent(
	string Title,
	string Markdown,
	IReadOnlyList<string> Categories,
	bool Published,
	PackageWikiRequires Requires,
	bool Pinned)
{
	/// <summary>
	/// The page's members when it is private (format 1.26), as <see cref="PackageWikiMembers.Normalize"/> writes them;
	/// empty for a public page.
	/// </summary>
	public IReadOnlyList<string> Members { get; init; } = [];

	/// <summary>True when the page is private and listed (format 1.27): readers who are not members see its title.</summary>
	public bool Listed { get; init; }

	/// <summary>True when every field equals <paramref name="other"/>'s.</summary>
	public bool SameAs(PackageWikiContent other)
		=> Title == other.Title
			&& Markdown == other.Markdown
			&& Published == other.Published
			&& Pinned == other.Pinned
			&& Categories.SequenceEqual(other.Categories, StringComparer.Ordinal)
			&& Requires.SameAs(other.Requires)
			&& Members.SequenceEqual(other.Members, StringComparer.Ordinal)
			&& Listed == other.Listed;

	/// <summary>Line ends as the merge compares them.</summary>
	public static string NormalizeMarkdown(string markdown) => markdown.Replace("\r\n", "\n").Replace('\r', '\n');
}

/// <summary>
/// A page a package created and still owns (the <c>pkg.wiki</c> table), with every field as the package last
/// wrote it: the baseline an upgrade merges against, and what release compares with to see whether staff
/// changed the page.
/// </summary>
/// <param name="PackageId">The owning package.</param>
/// <param name="PageId">The page's id when the package wrote it; a page of the same slug with another id is not the package's.</param>
/// <param name="Namespace">The namespace, lowercase.</param>
/// <param name="Slug">The slug, the manifest's <c>page</c>.</param>
/// <param name="Title">The title the package last wrote.</param>
/// <param name="Markdown">The body the package last wrote.</param>
/// <param name="Categories">The category keys the package last wrote.</param>
/// <param name="Published">Whether the package last wrote it published.</param>
/// <param name="Requires">What the package last made the page require.</param>
/// <param name="Pinned">Whether the package pinned the page's category (category pages only).</param>
/// <param name="BaselineVersion">The package version that wrote this baseline.</param>
public sealed record PackageWikiPageRecord(
	string PackageId,
	string PageId,
	string Namespace,
	string Slug,
	string Title,
	string Markdown,
	IReadOnlyList<string> Categories,
	bool Published,
	PackageWikiRequires Requires,
	bool Pinned,
	string BaselineVersion)
{
	/// <summary>The members the package last wrote (format 1.26); empty for a public page.</summary>
	public IReadOnlyList<string> Members { get; init; } = [];

	/// <summary>Whether the package last wrote the page listed (format 1.27).</summary>
	public bool Listed { get; init; }

	/// <summary>The fields as the merge compares them.</summary>
	public PackageWikiContent Content => new(Title, Markdown, Categories, Published, Requires, Pinned)
	{ Members = Members, Listed = Listed && Members.Count > 0 };
}

/// <summary>What happens to one package page in a plan.</summary>
public enum PackageWikiAction
{
	/// <summary>The page does not exist; the package creates it and owns it.</summary>
	Create,

	/// <summary>The game already has the page exactly as the package ships it; the package owns it and writes nothing.</summary>
	Adopt,

	/// <summary>The package owns the page and the new version changes it; the merged page is written.</summary>
	Update,

	/// <summary>Nothing to write: the page is as the new version has it, or staff changed what the version did not.</summary>
	NoChange,

	/// <summary>Needs a decision on the review screen; see <see cref="PackageWikiChange.Conflict"/>.</summary>
	Conflict,

	/// <summary>The package lets go of an untouched page, which is deleted.</summary>
	Delete,

	/// <summary>The package lets go of the page and leaves it as it is: staff changed it, or it is already gone.</summary>
	Release,

	/// <summary>The page cannot be applied: another package owns it, or it names a permission the game lacks.</summary>
	Blocked
}

/// <summary>
/// One page in a plan, shown in the review screen's "Wiki pages" section. A conflict's decision travels as a
/// <see cref="PackageConflictDecision"/> with <see cref="TargetRef"/> and <see cref="Page"/>, so the apply
/// endpoint takes it like an attribute's.
/// </summary>
/// <param name="Namespace">The namespace, lowercase.</param>
/// <param name="Page">The slug.</param>
/// <param name="Title">The title after the apply (the new version's, or the live one when the page is kept).</param>
/// <param name="Action">What the apply does.</param>
/// <param name="Conflict">For <see cref="PackageWikiAction.Conflict"/>: add-add, modify-modify or delete-modify.</param>
/// <param name="BaseMarkdown">The body as the package last wrote it, or null for none.</param>
/// <param name="LiveMarkdown">The body now, or null when there is no page.</param>
/// <param name="NewMarkdown">The new version's body, or null when the version drops the page.</param>
/// <param name="MergedMarkdown">
/// The body the apply writes for a merge; for a modify-modify conflict, the merge with each clash marked between
/// <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt;</c> and <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt;</c>, which is where an edited merge starts.
/// </param>
/// <param name="Changes">What changes, one field per line (<c>title: 'Old' -> 'New'</c>).</param>
/// <param name="Detail">Why, for a conflict, a release or a blocked page.</param>
public sealed record PackageWikiChange(
	string Namespace,
	string Page,
	string Title,
	PackageWikiAction Action,
	PackageConflictKind? Conflict = null,
	string? BaseMarkdown = null,
	string? LiveMarkdown = null,
	string? NewMarkdown = null,
	string? MergedMarkdown = null,
	IReadOnlyList<string>? Changes = null,
	string? Detail = null)
{
	/// <summary>The prefix of a wiki page's <see cref="PackageConflictDecision.TargetRef"/>.</summary>
	public const string TargetRefPrefix = "wiki:";

	/// <summary>
	/// Set when the only thing blocking the page is permissions the game does not have: what the apply does with it once
	/// they exist. A batch that installs the packages declaring them first uses this change instead.
	/// </summary>
	public PackageWikiChange? OncePermitted { get; init; }

	/// <summary>The permissions <see cref="OncePermitted"/> waits for.</summary>
	public IReadOnlyList<string>? MissingPermissions { get; init; }

	/// <summary><c>wiki:&lt;namespace&gt;</c>, the decision's target.</summary>
	public string TargetRef => TargetRefPrefix + Namespace;
}
