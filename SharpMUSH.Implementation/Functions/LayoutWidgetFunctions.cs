using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Implementation.Functions;

/// <summary>
/// The smaller layout pieces: <c>gauge()</c>, <c>bullets()</c>, <c>grid()</c>, <c>datatable()</c>,
/// <c>ldatatable()</c>, <c>datacolumns()</c>, <c>badge()</c>, <c>notice()</c> and <c>gradient()</c>. Like <c>box()</c>, each returns the text a
/// terminal shows with the layout riding on it.
/// </summary>
public partial class Functions
{
	/// <summary>gauge()'s options; its colours are read with the game's colour names.</summary>
	private static OptionSchema<Laid<Gauge>> GaugeOptions(Func<string, IColorMarkup?> color) => Named(OptionSchema<Laid<Gauge>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.NonEmptyText("filled", (laid, piece) => laid with { Block = laid.Block with { Filled = piece } })
		.NonEmptyText("empty", (laid, piece) => laid with { Block = laid.Block with { Empty = piece } })
		.Text("open", (laid, piece) => laid with { Block = laid.Block with { Open = piece } })
		.Text("close", (laid, piece) => laid with { Block = laid.Block with { Close = piece } })
		.Choice("show", Names<GaugeShow>(), (laid, show) => laid with { Block = laid.Block with { Show = show } })
		.Int("bar", 1, MaxLayoutWidth, (laid, bar) => laid with { Block = laid.Block with { BarWidth = bar } })
		.Gradient(color, laid => laid.Block.Gradient, (laid, gradient) => laid with { Block = laid.Block with { Gradient = gradient } })
		.Choice("shade", Names<GaugeShade>(), (laid, shade) => laid with { Block = laid.Block with { Shade = shade } })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });

	private static OptionSchema<Laid<Gauge>> GaugeSchema { get; } = GaugeOptions(_ => null);

	private static OptionSchema<Laid<Bullets>> BulletsSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Bullets>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Choice("style", Names<BulletStyle>().Where(name => name.Value != BulletStyle.Custom).ToDictionary(),
			(laid, style) => laid with { Block = laid.Block with { Style = style } })
		.NonEmptyText("marker", (laid, marker) => laid with { Block = laid.Block with { Style = BulletStyle.Custom, Marker = marker } })
		.Int("start", 1, 100000, (laid, start) => laid with { Block = laid.Block with { Start = start } });

	private static OptionSchema<Laid<Grid>> GridSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Grid>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Int("gap", 0, LayoutOptionGroups.MaxGap, (laid, gap) => laid with { Block = laid.Block with { Gap = gap } })
		.Flag("across", (laid, across) => laid with { Block = laid.Block with { Across = across } })
		.Flag("fill", (laid, fill) => laid with { Block = laid.Block with { Fill = fill } })
		.Custom("template", (laid, template) => AreaTemplate(template.ToPlainText()) is { } rows
			? laid with { Template = rows }
			: new Error<string>("#-1 INVALID AREA TEMPLATE"));

	/// <summary>
	/// A table's options. The per-column lists are kept as written: they are read once the delimiter
	/// (applied first) has split the headings into columns.
	/// </summary>
	private sealed record TableSettings(Table Table, MString Width, MString Delimiter, BorderStyle House, Func<string, Result<ThemePalette>> ReadTheme)
	{
		public ImmutableList<(string Key, MString List)> ColumnLists { get; init; } = [];

		/// <summary>The border the options chose for the boxes and rules in the cells.</summary>
		public BorderStyle? Border { get; init; }

		/// <summary>The colours the options chose.</summary>
		public LayoutTheme? Theme { get; init; }

		/// <summary>The ansi() codes of the <c>stripe</c> option's colour, empty for the theme's.</summary>
		public MString? Stripe { get; init; }

		/// <summary>The classes and id the <c>class</c> and <c>id</c> options gave the table.</summary>
		public PageName Name { get; init; } = PageName.None;
	}

	private static OptionSchema<TableSettings> DataTableSchema { get; } = Naming(OptionSchema<TableSettings>.Empty, settings => settings.Name, (settings, name) => settings with { Name = name })
		.Border(settings => settings.Border ?? settings.House, (settings, border) => settings with { Border = border })
		.Width((settings, width) => settings with { Width = width })
		.NonEmptyText("delim", (settings, delimiter) => settings with { Delimiter = delimiter })
		.Int("gap", 0, LayoutOptionGroups.MaxGap, (settings, gap) => settings with { Table = settings.Table with { Gap = gap } })
		.Flag("fill", (settings, fill) => settings with { Table = settings.Table with { Fill = fill } })
		.Text("sep", (settings, separator) => settings with { Table = settings.Table with { Separator = separator.Length == 0 ? null : separator } })
		.Text("rule", (settings, rule) => settings with { Table = settings.Table with { HeaderRule = rule } })
		.Text("priority", (settings, list) => settings with { ColumnLists = settings.ColumnLists.Add(("priority", list)) })
		.Text("min", (settings, list) => settings with { ColumnLists = settings.ColumnLists.Add(("min", list)) })
		.Text("max", (settings, list) => settings with { ColumnLists = settings.ColumnLists.Add(("max", list)) })
		.Text("nowrap", (settings, list) => settings with { ColumnLists = settings.ColumnLists.Add(("nowrap", list)) })
		.Text("grow", (settings, list) => settings with { ColumnLists = settings.ColumnLists.Add(("grow", list)) })
		.Theme(settings => settings.ReadTheme, (settings, theme) => settings with { Theme = theme })
		.Stripe((settings, codes) => settings with { Table = settings.Table with { Striped = codes is not null }, Stripe = codes })
		.FlagOrValue("sort", (settings, order) => order switch
		{
			null => settings with { Table = settings.Table with { Sortable = false, SortedBy = 0 } },
			{ Length: 0 } => settings with { Table = settings.Table with { Sortable = true } },
			_ => SortOrder(order.ToPlainText().Trim()) is (int column, bool descending)
				? settings with { Table = settings.Table with { Sortable = true, SortedBy = column, Descending = descending } }
				: new Error<string>(ErrorMessages.Returns.InvalidArgument),
		})
		.Flag("filter", (settings, filter) => settings with { Table = settings.Table with { Filterable = filter } })
		.Int("sets", 1, MaxTableSets, (settings, sets) => settings with { Table = settings.Table with { Sets = sets } });

	/// <summary>The most sets of rows a table may be drawn in side by side.</summary>
	private const int MaxTableSets = 4;

	/// <summary>The <c>sort</c> option's starting order: a column number, then <c>-</c> for descending or <c>+</c> (or nothing) for ascending.</summary>
	private static (int Column, bool Descending)? SortOrder(string order) =>
		System.Text.RegularExpressions.Regex.Match(order, @"^([1-9][0-9]{0,3})([+-]?)$") is { Success: true } match
			? (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match.Groups[2].Value == "-")
			: null;

	/// <summary>A gradient's colours, the way it runs and what it falls on.</summary>
	private sealed record Shading(ColorGradient Gradient, GradientFlow Flow, GradientTarget Target = GradientTarget.All);

	private static OptionSchema<Shading> GradientSchema { get; } = OptionSchema<Shading>.Empty
		.GradientShape(shading => shading.Gradient, (shading, gradient) => shading with { Gradient = gradient })
		.Choice("flow", LayoutOptionGroups.Flows, (shading, flow) => shading with { Flow = flow })
		.Choice("target", LayoutOptionGroups.Targets, (shading, target) => shading with { Target = target });

	/// <summary>
	/// <c>gauge(&lt;value&gt;, &lt;maximum&gt;[, &lt;label&gt;[, &lt;options&gt;]])</c> — a bar filled to the
	/// value's share of the maximum, with the label before it and the figures after.
	/// </summary>
	[SharpFunction(Name = "gauge", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["value", "maximum", "label", "options"])]
	public ValueTask<CallState> Gauge(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (!TryNumber(Arg(args, 0), out var value) || !TryNumber(Arg(args, 1), out var maximum))
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		if (maximum <= 0) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var label = Inline(Arg(args, 2));
		var gauge = new Gauge(value, maximum) { Label = label.Length == 0 ? null : label };
		return ValueTask.FromResult(Laidout(parser, GaugeOptions(GradientStop), Arg(args, 3), gauge));
	}

	/// <summary>
	/// <c>bullets(&lt;list&gt;[, &lt;delimiter&gt;[, &lt;options&gt;]])</c> — each item of the list marked with a
	/// bullet or a number, a long item wrapping under its own text.
	/// </summary>
	[SharpFunction(Name = "bullets", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "options"])]
	public ValueTask<CallState> Bullets(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 0), Arg(args, 1));
		return ValueTask.FromResult(BulletsSchema.Apply(Arg(args, 2), new Laid<Bullets>(new Bullets([.. items.Select(item => Body(item))]), MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Bullets> laid => items.Length == 0 ? EmptyUnlessBadWidth(parser, laid.Width) : Finish(parser, laid.Block, laid.Width, laid.Border, laid.Theme, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>
	/// <c>grid(&lt;list&gt;[, &lt;delimiter&gt;[, &lt;options&gt;]])</c> — short items in as many columns as fit,
	/// down each column, or across each row with <c>across</c>.
	/// </summary>
	[SharpFunction(Name = "grid", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "options"])]
	public ValueTask<CallState> Grid(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 0), Arg(args, 1));
		return ValueTask.FromResult(GridSchema.Apply(Arg(args, 2), new Laid<Grid>(new Grid([.. items.Select(Inline)]) { Fill = true }, MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Grid> { Template: { } template } laid => items.Length == 0 ? EmptyUnlessBadWidth(parser, laid.Width) : TemplateGrid(parser, laid, template, items),
			Laid<Grid> laid => items.Length == 0 ? EmptyUnlessBadWidth(parser, laid.Width) : Finish(parser, laid.Block, laid.Width, laid.Border, laid.Theme, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>
	/// A grid whose <c>template</c> names its regions: each item fills the next region in the order the names first
	/// appear in the template, as <c>areas()</c> would place it. An item with no region left is <c>#-1 NO SUCH AREA</c>.
	/// </summary>
	private CallState TemplateGrid(IMUSHCodeParser parser, Laid<Grid> laid, ImmutableArray<ImmutableArray<string>> template, MString[] items)
	{
		var names = template.SelectMany(row => row).Distinct().ToArray();
		if (items.Length > names.Length) return new CallState("#-1 NO SUCH AREA");

		var areas = new Areas(template, [.. items.Select((item, i) => new AreaItem(names[i], Body(item)))]) { Gap = laid.Block.Gap };
		return Finish(parser, areas, laid.Width, laid.Border, laid.Theme, name: laid.Name);
	}

	/// <summary>Nothing for an empty list, once its options have been checked as for a full one.</summary>
	private CallState EmptyUnlessBadWidth(IMUSHCodeParser parser, MString width) =>
		LayoutWidth(parser, width) is null ? new CallState(ErrorMessages.Returns.ArgRange) : CallState.Empty;

	/// <summary>
	/// <c>datatable(&lt;options&gt;, &lt;headings&gt;, &lt;row1&gt;[, ... &lt;rowN&gt;])</c> — rows under headings,
	/// cells split by <c>|</c>. Too wide, the columns that wrap give way, then the least important
	/// column is left out; when even one column does not fit, each row becomes labelled values.
	/// </summary>
	[SharpFunction(Name = "datatable", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "headings", "row..."])]
	public ValueTask<CallState> DataTable(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		return ValueTask.FromResult(BuildDataTable(parser, Arg(args, 0), delimiter =>
			(MushText.SplitList(delimiter, Arg(args, 1)), [.. Rest(args, 2).Select(row => MushText.SplitList(delimiter, row))])));
	}

	/// <summary>
	/// <c>ldatatable(&lt;options&gt;, &lt;headings&gt;, &lt;rows&gt;[, &lt;delimiter&gt;])</c> — <c>datatable()</c>
	/// with its rows given as one list, split on the delimiter (a space when none is given), so one
	/// <c>iter()</c> can make a row for each record. Each row's cells are split by <c>|</c> as before.
	/// </summary>
	[SharpFunction(Name = "ldatatable", MinArgs = 3, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["options", "headings", "rows", "delimiter"])]
	public ValueTask<CallState> ListDataTable(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var rows = ListItems(Arg(args, 2), Arg(args, 3));
		return ValueTask.FromResult(BuildDataTable(parser, Arg(args, 0), delimiter =>
			(MushText.SplitList(delimiter, Arg(args, 1)), [.. rows.Select(row => MushText.SplitList(delimiter, row))])));
	}

	/// <summary>
	/// <c>datacolumns(&lt;options&gt;, &lt;column1&gt;[, ... &lt;columnN&gt;])</c> — <c>datatable()</c> given a
	/// column at a time: each column is its heading and then its cells, split by <c>|</c>, so a list
	/// a function returned is a column as it stands. A short column is filled out with empty cells.
	/// </summary>
	[SharpFunction(Name = "datacolumns", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "column..."])]
	public ValueTask<CallState> DataColumns(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		return ValueTask.FromResult(BuildDataTable(parser, Arg(args, 0), delimiter =>
		{
			var columns = Rest(args, 1).Select(column => MushText.SplitList(delimiter, column)).ToArray();
			// A space-delimited column that is empty splits into nothing at all, not an empty heading.
			var height = Math.Max(0, columns.Max(column => column.Length) - 1);
			var rows = Enumerable.Range(1, height)
				.Select(r => columns.Select(column => r < column.Length ? column[r] : MarkupText.Empty).ToArray())
				.ToArray();
			return ([.. columns.Select(column => column.Length > 0 ? column[0] : MarkupText.Empty)], rows);
		}));
	}

	/// <summary>A table from its options and, once the delimiter is known, its headings and rows of cells.</summary>
	private CallState BuildDataTable(IMUSHCodeParser parser, MString options, Func<MString, (MString[] Headings, MString[][] Rows)> read) =>
		DataTableSchema.Apply(options, new TableSettings(new Table([], []) { Fill = true }, MarkupText.Empty, MarkupText.Plain("|"), DefaultBorder(), LayoutThemeService.Read)) switch
		{
			TableSettings settings => BuildDataTable(parser, settings, read),
			Error<string> error => new CallState(error.Value),
		};

	private CallState BuildDataTable(IMUSHCodeParser parser, TableSettings settings, Func<MString, (MString[] Headings, MString[][] Rows)> read)
	{
		var (headings, cells) = read(settings.Delimiter);
		var headingColour = HousePalette()?[ThemeRole.Heading];
		var columns = headings.Select(heading => Heading(ToneMarkup.InHeading(Inline(heading), headingColour))).ToArray();
		foreach (var (key, list) in settings.ColumnLists)
		{
			if (ApplyColumnList(columns, key, MushText.SplitList(settings.Delimiter, list)) is { } failure)
				return new CallState(OptionObject.Named(key, new Error<string>(failure)).Value);
		}

		if (settings.Table.SortedBy > columns.Length) return new CallState(OptionObject.Named("sort", new Error<string>(ErrorMessages.Returns.ArgRange)).Value);

		var rows = cells.Select(row => row.Select(cell => Body(cell)).ToImmutableArray()).ToImmutableArray();
		return Finish(parser, settings.Table with { Columns = [.. columns], Rows = rows }, settings.Width, settings.Border, settings.Theme, StripeOf(settings.Stripe), settings.Name);
	}

	/// <summary>
	/// A per-column list applied to <paramref name="columns"/>: <c>priority</c>, <c>min</c>, <c>max</c>
	/// and <c>grow</c> give a number for each column in turn (empty to leave one as it is), <c>nowrap</c> names columns
	/// by their place. The error, or null.
	/// </summary>
	private static string? ApplyColumnList(TableColumn[] columns, string key, MString[] list)
	{
		if (key == "nowrap")
		{
			foreach (var column in list)
			{
				if (!int.TryParse(column.ToPlainText().Trim(), out var index) || index < 1 || index > columns.Length) return ErrorMessages.Returns.ArgRange;
				columns[index - 1] = columns[index - 1] with { Wrap = false };
			}
			return null;
		}

		if (list.Length > columns.Length) return ErrorMessages.Returns.ArgRange;
		for (var c = 0; c < list.Length; c++)
		{
			var text = list[c].ToPlainText().Trim();
			if (text.Length == 0) continue;
			if (!int.TryParse(text, out var number)) return ErrorMessages.Returns.InvalidArgument;
			TableColumn? changed = key switch
			{
				"priority" when number is >= 1 and <= 99 => columns[c] with { Priority = number },
				"min" when number is >= 1 and <= MaxLayoutWidth => columns[c] with { Min = number },
				"max" when number is >= 0 and <= MaxLayoutWidth => columns[c] with { Max = number },
				"grow" when number is >= 0 and <= 100 => columns[c] with { Grow = number },
				_ => null,
			};
			if (changed is null) return ErrorMessages.Returns.ArgRange;
			columns[c] = changed;
		}
		return null;
	}

	/// <summary>A heading, after <c>align()</c>'s <c>&lt;</c>, <c>-</c> or <c>&gt;</c> to place its column's text.</summary>
	private static TableColumn Heading(MString heading) =>
		heading.Length > 1 && heading.Text[0] is '<' or '-' or '>' && LayoutOptionGroups.Alignments.TryGetValue(heading.Text[..1], out var placed)
			? new TableColumn(heading.Substring(1)) { Alignment = placed }
			: new TableColumn(heading);

	/// <summary>
	/// <c>badge(&lt;text&gt;[, &lt;kind&gt;])</c> — the text in brackets, coloured for its kind: <c>ok</c>,
	/// <c>warn</c>, <c>error</c>, <c>info</c> (the default) or <c>muted</c>.
	/// </summary>
	[SharpFunction(Name = "badge", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["text", "kind"])]
	public ValueTask<CallState> Badge(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (BadgeKindOf(Arg(args, 1)) is not { } kind) return ValueTask.FromResult(new CallState("#-1 UNKNOWN BADGE KIND"));
		return ValueTask.FromResult(new CallState(Emphasised(kind, NoticeMarkup.BuildBadge(Inline(Arg(args, 0)), BadgeColour(kind)))));
	}

	/// <summary>
	/// <c>notice(&lt;source&gt;, &lt;text&gt;[, &lt;kind&gt;])</c> — a message from a system, led by the system's
	/// badge in its kind's colour and, for every kind but <c>info</c> and <c>muted</c>, the kind as a word
	/// (<c>Done:</c>, <c>Warning:</c>, <c>Error:</c>), so a reader without colour still knows it. A screen
	/// reader is sent the lead without its brackets (<see cref="NoticeMarkup"/>).
	/// </summary>
	[SharpFunction(Name = "notice", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["source", "text", "kind"])]
	public ValueTask<CallState> Notice(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (BadgeKindOf(Arg(args, 2)) is not { } kind) return ValueTask.FromResult(new CallState("#-1 UNKNOWN BADGE KIND"));

		var lead = Emphasised(kind, NoticeMarkup.Build(Inline(Arg(args, 0)), kind.Word, BadgeColour(kind)));
		var text = Arg(args, 1);
		return ValueTask.FromResult(new CallState(lead.Length == 0 ? text : MarkupText.Concat([lead, MarkupText.Space, text])));
	}

	/// <summary>
	/// <c>callout(&lt;kind&gt;, &lt;body&gt;[, &lt;title&gt;[, &lt;options&gt;]])</c> — the body under a title led by the kind's icon and
	/// word (<c>⚠ Warning: Title</c>), beside a bar in the kind's colour: <c>note</c> (or <c>info</c>), <c>tip</c>,
	/// <c>important</c>, <c>warning</c> (or <c>caution</c>), <c>danger</c> or <c>secret</c>, the kinds a wiki page's
	/// <c>:::note[Title]</c> boxes take.
	/// </summary>
	[SharpFunction(Name = "callout", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["kind", "body", "title", "options"])]
	public ValueTask<CallState> Callout(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (CalloutMarkup.Kind(Arg(args, 0).ToPlainText()) is not { } kind) return ValueTask.FromResult(new CallState("#-1 UNKNOWN CALLOUT KIND"));

		var role = CalloutMarkup.Role(kind);
		var body = Arg(args, 1);
		var callout = CalloutMarkup.Build(kind, Inline(Arg(args, 2)), body.Length == 0 ? null : Body(body), HousePalette()?[role] ?? ToneMarkup.Standard(role));
		return ValueTask.FromResult(Laidout(parser, PieceOptions<Block>.Schema, Arg(args, 3), callout));
	}

	private static OptionSchema<Laid<Disclosure>> DetailsSchema { get; } = Named(OptionSchema<Laid<Disclosure>>.Empty)
		.Flag("open", (laid, open) => laid with { Block = laid.Block with { Open = open } });

	/// <summary>
	/// <c>details(&lt;summary&gt;, &lt;content&gt;[, &lt;otherwise&gt;[, &lt;options&gt;]])</c> — the summary, which the
	/// web portal opens to show the content. A client that cannot open it in place is sent the otherwise, or the
	/// summary line when there is none.
	/// </summary>
	[SharpFunction(Name = "details", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["summary", "content", "otherwise", "options"])]
	public ValueTask<CallState> Details(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var otherwise = Arg(args, 2);
		var details = new Disclosure(Inline(Arg(args, 0)), Body(Arg(args, 1))) { Otherwise = otherwise.Length == 0 ? null : Body(otherwise) };
		return ValueTask.FromResult(Laidout(parser, DetailsSchema, Arg(args, 3), details));
	}

	/// <summary>
	/// <c>tone(&lt;colour&gt;, &lt;text&gt;)</c> — the text in a theme colour named by what it is for (<c>muted</c>,
	/// <c>info</c>, <c>link</c>, ...) or by its hue (<c>red</c>, <c>purple</c>, ...), in bold (<c>strong</c>), or on a
	/// marked background (<c>highlight</c>) (<see cref="ToneMarkup.Tones"/>), which each reader sees in their own theme: a telnet reader in their
	/// <c>@theme</c>, a portal reader in their portal theme (<see cref="ToneMarkup"/>). A reader with neither is
	/// sent the game's <c>layout_theme</c> colour, or a standard colour.
	/// </summary>
	[SharpFunction(Name = "tone", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["colour", "text"])]
	public ValueTask<CallState> Tone(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (!ToneMarkup.TryParse(Arg(args, 0).ToPlainText(), out var tone)) return ValueTask.FromResult(new CallState("#-1 UNKNOWN TONE"));

		return ValueTask.FromResult(new CallState(ToneMarkup.Build(tone, Arg(args, 1), HousePalette()?[tone.Role] ?? ToneMarkup.Standard(tone.Role))));
	}

	/// <summary>A badge's kind: its theme colour and the word that says it.</summary>
	private readonly record struct BadgeKind(ThemeRole Role, string? Word);

	/// <summary>The kind <paramref name="kind"/> names, <c>info</c> when empty; null for one that is not a kind.</summary>
	private static BadgeKind? BadgeKindOf(MString kind) => kind.ToPlainText().Trim().ToLowerInvariant() switch
	{
		"" or "info" => new BadgeKind(ThemeRole.Info, null),
		"ok" => new BadgeKind(ThemeRole.Success, "Done"),
		"warn" => new BadgeKind(ThemeRole.Warning, "Warning"),
		"error" => new BadgeKind(ThemeRole.Error, "Error"),
		"muted" => new BadgeKind(ThemeRole.Muted, null),
		_ => null,
	};

	/// <summary>
	/// The kind's theme colour, as the engine's own notices take it (<see cref="NoticeMarkup.Heading"/>): each reader's
	/// theme, else <c>layout_theme</c>'s colour, else a standard one.
	/// </summary>
	private IMarkup BadgeColour(BadgeKind kind) =>
		ToneMarkup.Colour(ToneMarkup.Of(kind.Role), HousePalette()?[kind.Role] ?? ToneMarkup.Standard(kind.Role));

	/// <summary>Every kind but <c>muted</c> is bold.</summary>
	private static MString Emphasised(BadgeKind kind, MString text) =>
		kind.Role == ThemeRole.Muted || text.Length == 0 ? text : MarkupText.Wrap(AnsiMarkup.Create(bold: true), text);

	/// <summary>
	/// <c>gradient(&lt;text&gt;, &lt;colors&gt;[, &lt;options&gt;])</c> — the text in colours blended one into the
	/// next, which are ansi() codes split by <c>|</c>, running along the characters, the words, across
	/// each line, down the lines or diagonally. Given a layout (a <c>box()</c>, a <c>datatable()</c>), the
	/// whole block is shaded, borders and all, and stays a block the portal draws.
	/// </summary>
	[SharpFunction(Name = "gradient", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["text", "colors", "options"])]
	public ValueTask<CallState> Gradient(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (LayoutOptionGroups.Stops(Arg(args, 1), GradientStop) is not { } stops) return ValueTask.FromResult(new CallState("#-1 UNKNOWN COLOR"));

		var gradient = new ColorGradient(stops) { Roles = LayoutOptionGroups.Roles(Arg(args, 1)) };
		return ValueTask.FromResult(GradientSchema.Apply(Arg(args, 2), new Shading(gradient, GradientFlow.Characters)) switch
		{
			Shading shading => new CallState(Shade(Arg(args, 0), shading)),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>
	/// A gradient's stop: a tone() name for the colour it stands for in the game's layout_theme, or the
	/// standard colour a reader without a theme is sent for it (white for <c>foreground</c> and
	/// <c>strong</c>, whose standard is the client's own colour, which a gradient cannot blend), and in
	/// their own theme's colour for a reader with one (<see cref="LayoutOptionGroups.Roles"/>);
	/// ansi() codes otherwise.
	/// </summary>
	private IColorMarkup? GradientStop(string codes) =>
		!ToneMarkup.TryParse(codes, out var tone)
			? AnsiCodes(codes)
			: AnsiTheme.Paint(HousePalette()?[tone.Role] ?? ToneMarkup.Standard(tone.Role) ?? ThemeColor.Standard(7));

	/// <summary>
	/// <paramref name="text"/> shaded: a layout as a <see cref="Shaded"/> block laid out again at its own
	/// width, any other text character by character. Text that is not a layout has no borders, so a
	/// gradient on the borders alone leaves it as it is.
	/// </summary>
	private static MString Shade(MString text, Shading shading) =>
		BlockLayout.AsBlock(text) is not TextBlock && LayoutOf(text) is { } layout
			? BlockLayout.Build(layout.Root.Shaded(shading.Gradient, shading.Flow) with { Target = shading.Target }, layout.Width, layout.Fluid)
			: shading.Target == GradientTarget.Borders ? text : shading.Gradient.Shade(text, shading.Flow);

	/// <summary>The layout that covers the whole of <paramref name="text"/>.</summary>
	private static LayoutMarkup? LayoutOf(MString text) =>
		text.Runs.IsDefaultOrEmpty ? null : text.Runs[0].Markups.OfType<LayoutMarkup>().FirstOrDefault();

	/// <summary>
	/// A list's items split on its delimiter (a space when none is given); none for an empty list. A list
	/// of only a point such as <c>sound()</c> is not empty: its carrier is in <c>Text</c>, not in the plain text.
	/// </summary>
	private static MString[] ListItems(MString list, MString delimiter) =>
		string.IsNullOrWhiteSpace(list.Text)
			? []
			: MushText.SplitList(delimiter.Length == 0 ? MarkupText.Space : delimiter, list);

	private static bool TryNumber(MString arg, out double value) =>
		double.TryParse(arg.ToPlainText().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
