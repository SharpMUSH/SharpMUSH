namespace SharpMUSH.Database.Lightning.Records;

/// <summary>
/// A stored wiki page. Timestamps stay <c>string</c> (ISO-8601) rather than <c>WikiPage</c>'s
/// <c>DateTimeOffset</c>.
/// </summary>
public sealed record WikiPageRecord
{
	public string Slug { get; init; } = "";
	public string Title { get; init; } = "";
	public string Namespace { get; init; } = "main";
	public string MarkdownSource { get; init; } = "";
	public string RenderedHtml { get; init; } = "";
	public string PlainText { get; init; } = "";
	public string AuthorDbref { get; init; } = "";
	public string LastEditorDbref { get; init; } = "";
	public string CreatedAt { get; init; } = "";
	public string UpdatedAt { get; init; } = "";
	public int RevisionNumber { get; init; } = 1;
	/// <summary>The page's category keys.</summary>
	public string[]? Categories { get; init; }
	public bool? Published { get; init; }
	public string? SourceLocale { get; init; }
	/// <summary>The facts the page states, sorted by property and then value; absent on a page that states none.</summary>
	public WikiPageFactRecord[]? Facts { get; init; }
}

/// <summary>One fact a page states, as <c>WikiPageFact</c> holds it.</summary>
public sealed record WikiPageFactRecord
{
	public string Property { get; init; } = "";
	public string Value { get; init; } = "";
}

/// <summary>A property the world defines for its pages' facts, as <c>PropertyDefinition</c> holds it.</summary>
public sealed record WikiPropertyRecord
{
	public string Id { get; init; } = "";
	/// <summary>The <c>SemanticType</c> name.</summary>
	public string Type { get; init; } = "";
	public bool Multiple { get; init; }
	public string[]? Keywords { get; init; }
	public string? Label { get; init; }
	public string? Description { get; init; }
}

/// <summary>
/// What a namespace, category or page requires. <c>Required</c> maps an action name
/// (<c>WikiAction</c>, lowercase) to the permissions it needs.
/// </summary>
public sealed record WikiRequirementRecord
{
	public string Scope { get; init; } = "";
	public string Key { get; init; } = "";
	public Dictionary<string, string[]> Required { get; init; } = new();

	/// <summary>A private area's members: principal (an objid, or <c>role:&lt;slug&gt;</c>) → level (<c>WikiMemberLevel</c>, lowercase).</summary>
	public Dictionary<string, string>? Members { get; init; }

	/// <summary>True when a private area's title is shown to readers who are not its members; null for not.</summary>
	public bool? Listed { get; init; }

	public string UpdatedBy { get; init; } = "";
	public long UpdatedAt { get; init; }
}

/// <summary>A stored wiki page revision.</summary>
public sealed record WikiRevisionRecord
{
	public string PageId { get; init; } = "";
	public int RevisionNumber { get; init; }
	public string MarkdownSource { get; init; } = "";
	public string EditorDbref { get; init; } = "";
	public string Timestamp { get; init; } = "";
	public string? EditSummary { get; init; }
	public string? Locale { get; init; }
}

/// <summary>A stored wiki page translation link.</summary>
public sealed record WikiTranslationRecord
{
	public string? PageId { get; init; }
	public string? Locale { get; init; }
	public string? Title { get; init; }
	public string? MarkdownSource { get; init; }
	public string? RenderedHtml { get; init; }
	public string? PlainText { get; init; }
	public string? LastEditorDbref { get; init; }
	public string? CreatedAt { get; init; }
	public string? UpdatedAt { get; init; }
	public bool? Published { get; init; }
	public int? RevisionNumber { get; init; }
}
