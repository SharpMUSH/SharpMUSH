namespace SharpMUSH.Client.Models;

public class WikiArticle
{
	public WikiArticle(string title, string content, string? image, string? renderedHtml = null)
	{
		Title = title;
		Content = content;
		Image = image;
		RenderedHtml = renderedHtml;
	}

	/// <summary>Server-side storage ID. Empty for locally-created (unsaved) pages.</summary>
	public string Id { get; set; } = string.Empty;

	/// <summary>URL slug used to address this page via the REST API. Empty for unsaved pages.</summary>
	public string Slug { get; set; } = string.Empty;

	public string Title { get; set; }

	/// <summary>Raw Markdown source (used as edit content and fallback render input).</summary>
	public string Content { get; set; }

	/// <summary>The first image in the page's Markdown, shown as the page banner; null when there is none.</summary>
	public string? Image { get; set; }

	/// <summary>The name of the player who last edited the page; null when the server could not name one.</summary>
	public string? LastEditedBy { get; set; }

	/// <summary>When the page was last edited.</summary>
	public DateTimeOffset? UpdatedAt { get; set; }

	/// <summary>
	/// Pre-rendered HTML produced by <see cref="SharpMUSH.Library.Services.WikiMarkdigPipeline"/>
	/// at write time. <c>WikiDisplay</c> normally uses this directly; table articles use the current
	/// pipeline's layout so existing installations need no content rewrite. When null, the
	/// component also renders <see cref="Content"/> via the injected pipeline.
	/// </summary>
	public string? RenderedHtml { get; set; }

	/// <summary>The categories the page is in, as keys. Set in the editor and saved as page metadata, not text.</summary>
	public List<string> Categories { get; set; } = [];

	/// <summary>The facts the page states that the reader may see. Set in the editor and saved as page metadata, not text.</summary>
	public List<SharpMUSH.Library.API.WikiFactDto> Facts { get; set; } = [];

	/// <summary>For each page property, the pages the reader may see whose facts name this page.</summary>
	public List<SharpMUSH.Library.API.WikiFactNamedByDto> NamedBy { get; set; } = [];

	/// <summary>The pages above this one that the reader may read, outermost first.</summary>
	public IReadOnlyList<SharpMUSH.Library.API.WikiPageLinkDto> Above { get; set; } = [];

	/// <summary>The first subpages directly below this page that the reader may read.</summary>
	public IReadOnlyList<SharpMUSH.Library.API.WikiPageLinkDto> Subpages { get; set; } = [];

	/// <summary>How many subpages directly below this page the reader may read.</summary>
	public int SubpageTotal { get; set; }

	/// <summary>When false, the page is a draft hidden from anonymous visitors.</summary>
	public bool Published { get; set; } = true;

	/// <summary>When true, some requirement applies to the page, its own or one its namespace or a category sets.</summary>
	public bool IsRestricted { get; set; }

	/// <summary>
	/// What the reader may do with the page, as the server decided it: the page's namespace, categories and
	/// own requirements included. Null for a page not saved yet.
	/// </summary>
	public SharpMUSH.Library.API.WikiAccessDto? Access { get; set; }

	/// <summary>The locale whose content this article actually carries.</summary>
	public string Locale { get; set; } = string.Empty;

	/// <summary>The locale the reader asked for, after server-side normalisation.</summary>
	public string RequestedLocale { get; set; } = string.Empty;

	/// <summary>True when a different language was served than requested — drives the fallback notice.</summary>
	public bool IsFallback { get; set; }

	/// <summary>Locales this reader can read the page in, source locale first.</summary>
	public List<string> AvailableLocales { get; set; } = [];

	/// <summary>
	/// Revision number of the row that was actually served — the translation's when a translation was
	/// served, the page's otherwise. <c>WikiEdit</c> passes it back as <c>expectedRevisionNumber</c> so a
	/// concurrent save is detected instead of silently overwritten.
	/// </summary>
	public int RevisionNumber { get; set; }
}
