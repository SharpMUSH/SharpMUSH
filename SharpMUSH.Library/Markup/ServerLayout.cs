using System.Collections.Immutable;
using MarkupString.Layout;

namespace SharpMUSH.Library.Markup;

/// <summary>
/// How the server's own output (listings, help, the Markdown renderer) lays a <see cref="Block"/> tree out
/// for a MUD client, on top of <see cref="BlockLayout.Build"/>.
/// </summary>
public static class ServerLayout
{
	/// <summary>
	/// PennMUSH's separator: a line of <c>-</c> with a title set into it as it is written, spaces and all. A
	/// rule drawn in it reads as PennMUSH's to every client, and is still a rule to the portal and to a
	/// client of another width.
	/// </summary>
	public static BorderStyle Dashes { get; } = BorderStyle.Ascii with { TitleOpen = MarkupText.Empty, TitleClose = MarkupText.Empty };

	/// <summary>The line under a listing's headings; an ASCII-only client gets <c>-</c>.</summary>
	public static MarkupText HeadingRule { get; } = MarkupText.Plain("─");

	/// <summary>
	/// <paramref name="parts"/> in a frame titled <paramref name="title"/>, drawn in the reader's border or the
	/// game's (<c>layout_border</c>, <see cref="Build"/>). A <see cref="Rule"/> among the parts is drawn as a
	/// divider meeting the frame's sides.
	/// </summary>
	public static Block Panel(MarkupText title, params ReadOnlySpan<Block> parts) =>
		new Frame(parts.Length == 1 ? Filled(parts[0]) : new Stack([.. Filled(parts)])) { Title = title };

	/// <summary>
	/// The lines round a section that is read as text and copied from (mail): double lines to a client that
	/// reads UTF-8, <c>=</c> to one that does not.
	/// </summary>
	public static BorderStyle SectionBorder => BorderStyle.Double;

	/// <summary>
	/// <paramref name="parts"/> between two <see cref="SectionBorder"/> rules, the first carrying
	/// <paramref name="title"/> at its left. Unlike a <see cref="Panel"/> there are no sides, so a line
	/// copied out of it is only its text. A <see cref="Rule"/> among the parts is a single-line divider.
	/// </summary>
	public static Block Section(MarkupText title, params ReadOnlySpan<Block> parts) =>
		new Stack([
			new Rule(title) { Border = SectionBorder, TitleAlignment = Alignment.Left },
			.. Filled(parts),
			new Rule { Border = SectionBorder }]);

	/// <summary>
	/// A table among a panel's or a section's parts reaches its width, so the rule under its headings meets the
	/// frame: its last column takes the room left over, unless one of its columns already grows.
	/// </summary>
	private static Block Filled(Block part) =>
		part is Table { Columns: [.., var last] columns } table && !columns.Any(column => column.Grow > 0)
			? table with { Columns = columns.SetItem(columns.Length - 1, last with { Grow = 1 }) }
			: part;

	private static IEnumerable<Block> Filled(ReadOnlySpan<Block> parts)
	{
		var filled = new List<Block>(parts.Length);
		foreach (var part in parts) filled.Add(Filled(part));
		return filled;
	}

	/// <summary>
	/// The game's look when no <see cref="Services.Interfaces.IHouseLookService"/> is at hand: <c>layout_border</c>'s
	/// default, double lines.
	/// </summary>
	public static LayoutTheme DefaultLook { get; } = new() { Border = BorderStyle.Double };

	/// <summary>A table with the house heading rule and two cells between columns.</summary>
	public static Table Listing(ImmutableArray<TableColumn> columns, IEnumerable<ImmutableArray<Block>> rows) =>
		new(columns, [.. rows]);

	/// <summary>A table of plain-text rows with the house heading rule.</summary>
	public static Table Listing(ImmutableArray<TableColumn> columns, IEnumerable<IEnumerable<string>> rows) =>
		Listing(columns, rows.Select(row => row.Select(cell => (Block)new TextBlock(MarkupText.Plain(cell))).ToImmutableArray()));

	/// <summary>Labelled values, <c>Label: value</c>, the values lined up in one column.</summary>
	public static Fields KeyValues(IEnumerable<(string Label, MarkupText Value)> items) =>
		KeyValues(items.Select(item => (MarkupText.Plain(item.Label), item.Value)));

	/// <summary>Labelled values whose labels carry markup of their own, a command link for one.</summary>
	public static Fields KeyValues(IEnumerable<(MarkupText Label, MarkupText Value)> items) =>
		new([.. items.Select(item => new Field(item.Label, Body(item.Value)))]);

	/// <summary>
	/// <paramref name="text"/> as a link that runs <paramref name="command"/> in a client that can click
	/// (Pueblo, MXP, the portal); any other client sees the text alone.
	/// </summary>
	public static MarkupText CommandLink(string text, string command) =>
		MarkupText.Wrap(AnsiMarkup.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: command), text);

	/// <summary>
	/// <paramref name="text"/> as a menu of <paramref name="choices"/>: a click runs the first, and a client with menus
	/// (MXP's right-click, the portal) offers each by its label. Pueblo gets a link to the first; any other client sees
	/// the text alone.
	/// </summary>
	public static MarkupText CommandMenu(MarkupText text, params IReadOnlyList<CommandChoice> choices) =>
		MarkupText.Wrap(new CommandMenuMarkup(choices), text);

	/// <summary>
	/// <paramref name="text"/> as a link that puts <paramref name="command"/> on the reader's input line instead of
	/// running it, for a command the reader finishes, such as a reply that needs its message; any other client sees
	/// the text alone.
	/// </summary>
	public static MarkupText PromptLink(string text, string command) =>
		MarkupText.Wrap(new CommandMenuMarkup([new CommandChoice(text, command)], Prompt: true), text);

	/// <summary><paramref name="items"/> on one line, between <c>·</c> separators.</summary>
	public static MarkupText Actions(IEnumerable<MarkupText> items) =>
		MarkupText.Join(MarkupText.Plain(" · "), items);

	/// <summary>Text as one block: the layouts in it kept as layouts, the text between them as text.</summary>
	public static Block Body(MarkupText text)
	{
		var blocks = BlockLayout.Blocks(text);
		return blocks.Count switch
		{
			0 => new TextBlock(MarkupText.Empty),
			1 => blocks[0],
			_ => new Stack([.. blocks]),
		};
	}

	/// <summary>A <see cref="Dashes"/> rule across <paramref name="width"/>, with <paramref name="title"/> centred in it.</summary>
	public static MarkupText DashedRule(int width, MarkupText? title = null) =>
		Build(new Rule(title) { Border = Dashes }, width, DefaultLook);

	/// <summary>
	/// <paramref name="block"/> laid out at <paramref name="width"/> under a <see cref="LayoutMarkup"/>, so the
	/// rendering worker lays it out again for each client (its width when <paramref name="fluid"/>, ASCII
	/// borders without UTF-8, reading order for a screen reader) and the portal draws it as page structure.
	/// </summary>
	/// <param name="look">
	/// The game's look (<see cref="Services.Interfaces.IHouseLookService.Look"/>), with <see cref="HeadingRule"/>
	/// under headings when it names no rule of its own. It is a fallback, so a player's <c>@theme</c> with a look
	/// of its own (a genre's border and heading rule) draws server listings in that look instead, as it does
	/// softcode layouts.
	/// </param>
	/// <remarks>
	/// <para>
	/// The engine fills every line to the full width. A listing has no right edge to reach, so each line
	/// here ends at its last character instead: what a softcode caller measures and what a narrow client
	/// wraps is the text, not a run of spaces after it.
	/// </para>
	/// <para>
	/// The result is also marked preformatted: a Pueblo client has no layout of its own and reads the
	/// stream as HTML, where runs of spaces collapse. A format that draws the layout itself (the portal)
	/// takes the whole region and never sees that layer.
	/// </para>
	/// </remarks>
	public static MarkupText Build(Block block, int width, LayoutTheme look, bool fluid = true)
	{
		ArgumentNullException.ThrowIfNull(block);
		block = block.ThemedUnder(look with { HeaderRule = look.HeaderRule ?? HeadingRule });
		var lines = BlockLayout.Lines(block, width).Select(line => line.Trim(TrimType.TrimEnd, " ")).ToList();
		var text = MarkupText.Join(MarkupText.NewLine, lines);
		if (text.Length == 0) return text;

		// The rendering worker lays a fixed layout out again at the width it records, which would put back the
		// spaces trimmed above, so it records the widest line instead.
		var recorded = fluid ? width : lines.Max(line => line.DisplayWidth);
		return MarkupText.Preformatted(MarkupText.Wrap(new LayoutMarkup(block, recorded, fluid, text.Text), text));
	}
}
