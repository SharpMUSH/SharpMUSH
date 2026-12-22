using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Implementation.Functions;

/// <summary>
/// The web page forms: <c>card()</c>, <c>stat()</c>, <c>steps()</c>, <c>timeline()</c>, <c>ltimeline()</c>,
/// <c>crumbs()</c>, <c>lcrumbs()</c>, <c>pager()</c>, <c>tabs()</c> and <c>ltabs()</c>. Each is its web element in the
/// portal and the box, line or text the other layouts draw everywhere else, so softcode writes it once. Their options
/// say how they look; what a reader acts on or sees instead is always an argument the softcode writes.
/// </summary>
public partial class Functions
{
	/// <summary>card()'s options; a background is sent to a reader without a theme in <paramref name="fallback"/>'s colour.</summary>
	private static OptionSchema<Laid<Card>> CardOptions(Func<ThemeRole, ThemeColor?> fallback) => Named(OptionSchema<Laid<Card>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.Border(laid => laid.Block.Border ?? laid.House, (laid, border) => laid with { Block = laid.Block with { Border = border }, Border = border })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme })
		.Custom("background", (laid, value) => ToneMarkup.TryParse(value.ToPlainText(), out var tone)
			? laid with { Block = laid.Block with { Background = ToneMarkup.Tint(tone, fallback(tone.Role)) } }
			: new Error<string>("#-1 UNKNOWN TONE"))
		.Text("picture", (laid, picture) => laid with { Block = laid.Block with { Backdrop = picture.ToPlainText().Trim() } });

	private static OptionSchema<Laid<Card>> CardSchema { get; } = CardOptions(_ => null);

	private static OptionSchema<Laid<Steps>> StepsSchema { get; } = Named(OptionSchema<Laid<Steps>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme })
		.Flag("vertical", (laid, vertical) => laid with { Block = laid.Block with { Vertical = vertical } });

	/// <summary>The options of a piece that has none of its own: <c>class</c>, <c>id</c>, <c>width</c> and <c>theme</c>.</summary>
	private static class PieceOptions<T> where T : Block
	{
		public static OptionSchema<Laid<T>> Schema { get; } = Named(OptionSchema<Laid<T>>.Empty)
			.Width((laid, width) => laid with { Width = width })
			.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });
	}

	private static OptionSchema<Laid<Gallery>> GallerySchema { get; } = Named(OptionSchema<Laid<Gallery>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme })
		.Int("tile", 4, 200, (laid, tile) => laid with { Block = laid.Block with { Tile = tile } });

	private static OptionSchema<Laid<Timeline>> TimelineSchema { get; } = Named(OptionSchema<Laid<Timeline>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme })
		.Choice("layout", Names<TimelineLayout>(), (laid, layout) => laid with { Block = laid.Block with { Layout = layout } })
		.Choice("dates", Names<TimelineDates>(), (laid, dates) => laid with { Block = laid.Block with { Dates = dates } });

	private static OptionSchema<Laid<Tabs>> TabsSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Tabs>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Custom("selected", (laid, value) => int.TryParse(value.ToPlainText().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var selected)
			&& selected >= 1 && selected <= (laid.Block.Panes.IsDefault ? 0 : laid.Block.Panes.Length)
				? laid with { Block = laid.Block with { Selected = selected - 1 } }
				: new Error<string>(ErrorMessages.Returns.ArgRange));

	/// <summary>The option keys of the forms, for <see cref="LayoutOptionKeys"/>.</summary>
	private static IEnumerable<KeyValuePair<string, IEnumerable<string>>> FormOptionKeys =>
	[
		new("card", CardSchema.Keys),
		new("steps", StepsSchema.Keys),
		new("gallery", GallerySchema.Keys),
		new("timeline", TimelineSchema.Keys),
		new("tabs", TabsSchema.Keys),
		new("form", FormSchema.Keys),
		new("formtrigger", FormSchema.Keys),
		new("field", FieldSchema.Keys),
	];

	/// <summary>
	/// <c>card(&lt;body&gt;[, &lt;title&gt;[, &lt;footer&gt;[, &lt;options&gt;]]])</c> — the body in a panel, its title
	/// in the top edge and its footer under a divider. The portal draws a rounded panel, a picture at the start of the
	/// body across its full width.
	/// </summary>
	[SharpFunction(Name = "card", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["body", "title", "footer", "options"])]
	public async ValueTask<CallState> Card(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var title = Inline(Arg(args, 1));
		var footer = Arg(args, 2);
		var card = new Card(Body(Arg(args, 0))) { Title = title.Length == 0 ? null : title, Footer = footer.Length == 0 ? null : Body(footer) };
		var palette = HousePalette();
		return await LaidoutWithBackdrop(parser, CardOptions(role => palette?[role] ?? ToneMarkup.Standard(role)), Arg(args, 3), card,
			panel => panel.Backdrop, (panel, picture) => panel with { Backdrop = picture });
	}

	/// <summary>
	/// <c>gallery(&lt;options&gt;, &lt;item1&gt;[, ... &lt;itemN&gt;])</c> — pictures side by side, each item an
	/// <c>image()</c> with any text beside it as its caption. The portal draws a grid of equal tiles, each opening its
	/// picture full size; a terminal that draws pictures as many tiles across as fit; every other client each picture, or
	/// its description, with its caption under it.
	/// </summary>
	[SharpFunction(Name = "gallery", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "item..."])]
	public ValueTask<CallState> GalleryFunction(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		return ValueTask.FromResult(GalleryOf(parser, Arg(args, 0), [.. Rest(args, 1)]));
	}

	/// <summary>
	/// <c>lgallery(&lt;options&gt;, &lt;list&gt;[, &lt;delimiter&gt;])</c> — <c>gallery()</c> with its items in one list,
	/// split on the delimiter (a space when none is given), for softcode that only knows its pictures when it runs.
	/// </summary>
	[SharpFunction(Name = "lgallery", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["options", "list", "delimiter"])]
	public ValueTask<CallState> ListGallery(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 1), Arg(args, 2));
		return ValueTask.FromResult(items.Length == 0
			? EmptyUnlessBadWidth(parser, MarkupText.Empty)
			: GalleryOf(parser, Arg(args, 0), items));
	}

	private CallState GalleryOf(IMUSHCodeParser parser, MString options, IReadOnlyList<MString> items)
	{
		var pictures = ImmutableArray.CreateBuilder<GalleryItem>(items.Count);
		foreach (var item in items)
		{
			if (GalleryItemOf(item) is not { } picture) return new CallState("#-1 GALLERY ITEMS MUST HOLD A PICTURE");
			pictures.Add(picture);
		}
		return Laidout(parser, GallerySchema, options, new Gallery(pictures.ToImmutable()));
	}

	/// <summary>
	/// <paramref name="item"/> as a gallery item: the first picture in it, and the rest of its text, trimmed, as the
	/// caption; null when it holds no picture, or only one whose address was left out (a sender who may not show it).
	/// </summary>
	private static GalleryItem? GalleryItemOf(MString item)
	{
		var runs = item.Runs.IsDefault ? [] : item.Runs;
		var at = 0;
		while (at < runs.Length && !runs[at].Markups.Any(markup => markup is ImageMarkup)) at++;
		if (at == runs.Length || runs[at].Markups.First(markup => markup is ImageMarkup) is not ImageMarkup { Source.Length: > 0 } image) return null;

		// The picture's own text is its description, which a client with no pictures shows; it is not the caption.
		var start = runs[at].Start;
		var end = runs[at].End;
		for (var next = at + 1; next < runs.Length && runs[next].Start == end && runs[next].Markups.Contains(image); next++) end = runs[next].End;
		return new GalleryItem(image, item.Remove(start, end - start).Trim(TrimType.TrimBoth));
	}

	/// <summary>
	/// <c>stat(&lt;value&gt;, &lt;label&gt;[, &lt;note&gt;[, &lt;tone&gt;[, &lt;options&gt;]]])</c> — one figure, bold, with what
	/// it counts under it and a note under that in the tone's colour.
	/// </summary>
	[SharpFunction(Name = "stat", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["value", "label", "note", "tone", "options"])]
	public ValueTask<CallState> Stat(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var note = Inline(Arg(args, 2));
		var toneName = Arg(args, 3).ToPlainText().Trim();
		Tone? tone = null;
		if (toneName.Length > 0)
		{
			if (!ToneMarkup.TryParse(toneName, out var named)) return ValueTask.FromResult(new CallState("#-1 UNKNOWN TONE"));
			tone = named;
		}

		var muted = ToneMarkup.Tones["muted"];
		var stat = new Stat(MarkupText.Wrap(AnsiMarkup.Create(bold: true), Inline(Arg(args, 0))), Toned(muted, Inline(Arg(args, 1))))
		{
			Note = note.Length == 0 ? null : tone is { } kind ? Toned(kind, note) : note,
		};
		return ValueTask.FromResult(Laidout(parser, PieceOptions<Stat>.Schema, Arg(args, 4), stat));
	}

	/// <summary><paramref name="text"/> in <paramref name="tone"/>, sent in <c>layout_theme</c>'s colour or a standard one to a reader without a theme.</summary>
	private MString Toned(Tone tone, MString text) =>
		ToneMarkup.Build(tone, text, HousePalette()?[tone.Role] ?? ToneMarkup.Standard(tone.Role));

	/// <summary>
	/// <c>steps(&lt;current&gt;, &lt;list&gt;[, &lt;delimiter&gt;[, &lt;options&gt;]])</c> — the stages in the list, those
	/// before the current one done. The current stage is its number, from 1, or its name; 0 when none has started and
	/// one past the last when all are done.
	/// </summary>
	[SharpFunction(Name = "steps", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["current", "list", "delimiter", "options"])]
	public ValueTask<CallState> Steps(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 1), Arg(args, 2)).Select(Inline).ToImmutableArray();
		if (items.IsEmpty) return ValueTask.FromResult(EmptyUnlessBadWidth(parser, MarkupText.Empty));
		if (StepOf(Arg(args, 0), items) is not { } current) return ValueTask.FromResult(new CallState("#-1 NO SUCH STEP"));

		return ValueTask.FromResult(Laidout(parser, StepsSchema, Arg(args, 3), new Steps(items, current)));
	}

	/// <summary>The stage <paramref name="current"/> names: a number from 0 to one past the last, or a stage's name.</summary>
	private static int? StepOf(MString current, ImmutableArray<MString> items)
	{
		var text = current.ToPlainText().Trim();
		if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
			return number <= items.Length + 1 ? number : null;
		if (text.Length == 0) return null;
		var index = items.ToList().FindIndex(item => item.ToPlainText().Trim().Equals(text, StringComparison.OrdinalIgnoreCase));
		return index >= 0 ? index + 1 : null;
	}

	/// <summary>
	/// <c>timeline(&lt;options&gt;, &lt;when1&gt;, &lt;entry1&gt;[, ... &lt;whenN&gt;, &lt;entryN&gt;])</c> — dated entries
	/// along a line, one line to an entry unless the options space them out.
	/// </summary>
	[SharpFunction(Name = "timeline", MinArgs = 3, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "when...", "entry..."])]
	public ValueTask<CallState> Timeline(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (args.Count % 2 == 0) return ValueTask.FromResult(new CallState(string.Format(ErrorMessages.Returns.GotUnEvenArgs, "TIMELINE")));

		return ValueTask.FromResult(Laidout(parser, TimelineSchema, Arg(args, 0), new Timeline(Moments([.. Rest(args, 1)]))));
	}

	/// <summary>
	/// <c>ltimeline(&lt;options&gt;, &lt;list&gt;[, &lt;delimiter&gt;])</c> — <c>timeline()</c> with its dates and entries in
	/// one list that alternates them, split on the delimiter (a space when none is given).
	/// </summary>
	[SharpFunction(Name = "ltimeline", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["options", "list", "delimiter"])]
	public ValueTask<CallState> ListTimeline(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 1), Arg(args, 2));
		if (items.Length % 2 != 0) return ValueTask.FromResult(new CallState("#-1 LIST MUST HOLD PAIRS"));

		var timeline = new Timeline(Moments(items));
		return ValueTask.FromResult(items.Length == 0
			? TimelineSchema.Apply(Arg(args, 0), new Laid<Timeline>(timeline, MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read),
				laid => EmptyUnlessBadWidth(parser, laid.Width),
				error => new CallState(error.Value))
			: Laidout(parser, TimelineSchema, Arg(args, 0), timeline));
	}

	/// <summary>Alternating dates and entries as timeline entries.</summary>
	private ImmutableArray<TimelineEntry> Moments(IReadOnlyList<MString> pairs) =>
		[.. Enumerable.Range(0, pairs.Count / 2).Select(i => new TimelineEntry(Inline(pairs[2 * i]), Body(pairs[2 * i + 1])))];

	/// <summary>
	/// <c>crumbs(&lt;item1&gt;[, ... &lt;itemN&gt;])</c> — where the reader is, as the path to it, the last item the page
	/// they are on. Any item may be a <c>cmdlink()</c>.
	/// </summary>
	[SharpFunction(Name = "crumbs", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["item..."])]
	public ValueTask<CallState> Crumbs(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ValueTask.FromResult(CrumbsOf(parser, [.. Rest(parser.CurrentState.ArgumentsOrdered, 0)], MarkupText.Empty));

	/// <summary>
	/// <c>lcrumbs(&lt;list&gt;[, &lt;delimiter&gt;[, &lt;options&gt;]])</c> — <c>crumbs()</c> with its items in one list,
	/// and the options crumbs() has no room for.
	/// </summary>
	[SharpFunction(Name = "lcrumbs", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "options"])]
	public ValueTask<CallState> ListCrumbs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		return ValueTask.FromResult(CrumbsOf(parser, ListItems(Arg(args, 0), Arg(args, 1)), Arg(args, 2)));
	}

	private CallState CrumbsOf(IMUSHCodeParser parser, IReadOnlyList<MString> items, MString options)
	{
		var kept = items.Select(Inline).Where(item => item.ToPlainText().Trim().Length > 0).ToImmutableArray();
		return kept.IsEmpty ? EmptyUnlessBadWidth(parser, MarkupText.Empty) : Laidout(parser, PieceOptions<Crumbs>.Schema, options, new Crumbs(kept));
	}

	/// <summary>
	/// <c>pager(&lt;page&gt;, &lt;pages&gt;[, &lt;previous&gt;[, &lt;next&gt;[, &lt;output delimiter&gt;[, &lt;options&gt;]]]])</c> —
	/// <c>Page 3 of 7</c> between what leads to the pages either side, as the softcode wrote them. Given an output
	/// delimiter it returns the three parts as a list split by it instead, for the softcode to place; one left empty
	/// before options draws the pager.
	/// </summary>
	[SharpFunction(Name = "pager", MinArgs = 2, MaxArgs = 6, Flags = FunctionFlags.Regular, ParameterNames = ["page", "pages", "previous", "next", "output delimiter", "options"])]
	public ValueTask<CallState> Pager(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (!int.TryParse(Arg(args, 0).ToPlainText().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var page)
			|| !int.TryParse(Arg(args, 1).ToPlainText().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var pages)
			|| page < 1 || pages < 1 || page > pages)
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var count = MarkupText.Plain(string.Format(CultureInfo.InvariantCulture, "Page {0} of {1}", page, pages));
		var previous = Inline(Arg(args, 2));
		var next = Inline(Arg(args, 3));
		if (args.ContainsKey("4") && (!args.ContainsKey("5") || Arg(args, 4).Length > 0))
			return ValueTask.FromResult(new CallState(MarkupText.Join(Arg(args, 4), [previous, count, next])));

		var pager = new Pager(count) { Previous = previous.Length == 0 ? null : previous, Next = next.Length == 0 ? null : next };
		return ValueTask.FromResult(Laidout(parser, PieceOptions<Pager>.Schema, Arg(args, 5), pager));
	}

	/// <summary>
	/// <c>tabs(&lt;options&gt;, &lt;label1&gt;, &lt;content1&gt;[, ... &lt;labelN&gt;, &lt;contentN&gt;][, &lt;otherwise&gt;])</c>
	/// — panes the portal shows one at a time under their labels. A last argument with no pair is what every other
	/// reader sees, as <c>switch()</c> takes a default; without it they see every pane under its label.
	/// </summary>
	[SharpFunction(Name = "tabs", MinArgs = 3, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "label...", "content...", "otherwise"])]
	public ValueTask<CallState> Tabs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		MString[] rest = [.. Rest(args, 1)];
		var paired = rest.Length - rest.Length % 2;
		var panes = Enumerable.Range(0, paired / 2).Select(i => new TabPane(Inline(rest[2 * i]), Body(rest[2 * i + 1])));
		return ValueTask.FromResult(TabsOf(parser, Arg(args, 0), [.. panes], rest.Length % 2 == 1 ? rest[^1] : null));
	}

	/// <summary>
	/// <c>ltabs(&lt;options&gt;, &lt;labels&gt;, &lt;contents&gt;[, &lt;delimiter&gt;[, &lt;otherwise&gt;]])</c> —
	/// <c>tabs()</c> with the labels and the contents in two lists of the same length.
	/// </summary>
	[SharpFunction(Name = "ltabs", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["options", "labels", "contents", "delimiter", "otherwise"])]
	public ValueTask<CallState> ListTabs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var labels = ListItems(Arg(args, 1), Arg(args, 3));
		var contents = ListItems(Arg(args, 2), Arg(args, 3));
		if (labels.Length != contents.Length) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.NumberOfWordsMustBeEqual));

		var otherwise = args.ContainsKey("4") ? Arg(args, 4) : null;
		return ValueTask.FromResult(TabsOf(parser, Arg(args, 0), [.. labels.Zip(contents, (label, content) => new TabPane(Inline(label), Body(content)))], otherwise));
	}

	private CallState TabsOf(IMUSHCodeParser parser, MString options, ImmutableArray<TabPane> panes, MString? otherwise)
	{
		var tabs = new Tabs(panes) { Otherwise = otherwise is null ? null : Body(otherwise) };
		return panes.IsEmpty && otherwise is null ? EmptyUnlessBadWidth(parser, MarkupText.Empty) : Laidout(parser, TabsSchema, options, tabs);
	}
}
