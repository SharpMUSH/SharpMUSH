namespace SharpMUSH.Library.Models.Wiki;

/// <summary>
/// Which pages a listing returns: published pages, plus every draft when <see cref="IncludeDrafts"/>,
/// plus the drafts <see cref="AuthorDbref"/> wrote, less the pages <see cref="Hidden"/> keeps from this
/// reader. A store applies it before <c>skip</c>/<c>take</c>, so a page of a listing is a page of rows the
/// reader may see; filtering afterwards returned short or empty pages whenever hidden drafts sorted first.
/// </summary>
/// <param name="IncludeDrafts">True to return every draft.</param>
/// <param name="AuthorDbref">The reader's dbref, whose own drafts are returned; null for none.</param>
public readonly record struct WikiVisibility(bool IncludeDrafts, string? AuthorDbref = null)
{
	/// <summary>Every page, drafts included.</summary>
	public static WikiVisibility All => new(IncludeDrafts: true);

	/// <summary>Published pages only.</summary>
	public static WikiVisibility PublishedOnly => new(IncludeDrafts: false);

	/// <summary>
	/// The namespaces, categories and pages whose read requirements this reader does not meet; null when
	/// it meets them all. A store that sees one has to read each candidate row to apply it.
	/// </summary>
	public WikiReadRestrictions? Hidden { get; init; }

	/// <summary>Optional collection membership. Null admits every page ID; an empty set admits none.</summary>
	public IReadOnlySet<string>? IncludedPageIds { get; init; }

	/// <summary>IDs owned by other collections, excluded from the game wiki.</summary>
	public IReadOnlySet<string>? ExcludedPageIds { get; init; }

	/// <summary>Optional case-insensitive title/category search, applied before paging and counting.</summary>
	public string? Search { get; init; }

	/// <summary>Whether admission needs page metadata in addition to its index visibility.</summary>
	public bool NeedsPageMetadata => Hidden is not null || !string.IsNullOrWhiteSpace(Search);

	/// <summary>
	/// The same visibility, also admitting the listed private pages <see cref="Hidden"/> keeps from this reader (see
	/// <see cref="WikiReadRestrictions.ListedPageIds"/>) as titles only: <see cref="Locks(WikiPage)"/> says which. For the
	/// surfaces that show a page by its title alone: category listings, the page index and search by title.
	/// </summary>
	public WikiVisibility WithListedTitles()
		=> Hidden is { ListedPageIds.Count: > 0 } hidden
			? this with
			{
				Hidden = hidden with
				{
					PageIds = hidden.PageIds.Except(hidden.ListedPageIds, StringComparer.OrdinalIgnoreCase)
						.ToHashSet(StringComparer.OrdinalIgnoreCase),
					ListedPageIds = WikiReadRestrictions.NoPages,
					LockedPageIds = hidden.ListedPageIds,
				}
			}
			: this;

	/// <summary>
	/// True when <paramref name="page"/> is admitted only by <see cref="WithListedTitles"/>: the reader sees its title and
	/// that it is locked, and nothing else of it.
	/// </summary>
	public bool Locks(WikiPage page) => Locks(page.Id);

	/// <inheritdoc cref="Locks(WikiPage)"/>
	public bool Locks(string pageId) => Hidden?.LockedPageIds.Contains(pageId) == true;

	public bool AdmitsPageId(string id) => (IncludedPageIds is null || IncludedPageIds.Contains(id))
		&& ExcludedPageIds?.Contains(id) != true;

	/// <summary>True when a page with this flag and author passes the draft rule.</summary>
	public bool Admits(bool published, string? authorDbref) =>
		published
		|| IncludeDrafts
		|| (AuthorDbref is { Length: > 0 } me && string.Equals(authorDbref, me, StringComparison.Ordinal));

	/// <summary>True when <paramref name="page"/> is returned: it passes the draft rule and is not hidden.</summary>
	public bool Admits(WikiPage page)
	{
		var search = Search?.Trim();
		return Admits(page.Published, page.AuthorDbref) && AdmitsPageId(page.Id)
			&& Hidden?.Hides(page.Namespace, page.Categories, page.Id) != true
			&& (string.IsNullOrWhiteSpace(search) || page.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
				|| page.Categories.Any(category => Services.WikiHelpers.CategoryLabel(category).Contains(search, StringComparison.OrdinalIgnoreCase)));
	}

}

/// <summary>
/// What a reader may not read (see <see cref="WikiVisibility.Hidden"/>): everything when
/// <see cref="Everything"/>, which is a reader without <c>wiki.read</c>, else the pages in any of these
/// namespaces or categories and these pages.
/// </summary>
public sealed record WikiReadRestrictions(
	bool Everything,
	IReadOnlySet<string> Namespaces,
	IReadOnlySet<string> Categories,
	IReadOnlySet<string> PageIds)
{
	/// <summary>Hides every page.</summary>
	public static WikiReadRestrictions All { get; } = new(true,
		new HashSet<string>(), new HashSet<string>(), new HashSet<string>());

	/// <summary>An empty set of page ids.</summary>
	internal static IReadOnlySet<string> NoPages { get; } = new HashSet<string>();

	/// <summary>
	/// The pages in <see cref="PageIds"/> kept out only by a listed private set of their own
	/// (<see cref="WikiRequirementSet.Listed"/>): the reader may see their titles where
	/// <see cref="WikiVisibility.WithListedTitles"/> is asked for.
	/// </summary>
	public IReadOnlySet<string> ListedPageIds { get; init; } = NoPages;

	/// <summary>
	/// The listed pages <see cref="WikiVisibility.WithListedTitles"/> moved out of <see cref="PageIds"/>: admitted, as
	/// titles only.
	/// </summary>
	public IReadOnlySet<string> LockedPageIds { get; init; } = NoPages;

	/// <summary>True when a page with this namespace, these categories and this id is hidden.</summary>
	public bool Hides(string ns, IEnumerable<string> categories, string pageId)
		=> Everything
			|| Namespaces.Contains(ns)
			|| PageIds.Contains(pageId)
			|| categories.Any(Categories.Contains);
}
