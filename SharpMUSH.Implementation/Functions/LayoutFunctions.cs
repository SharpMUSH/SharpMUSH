using System.Collections.Immutable;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Implementation.Functions;

/// <summary>
/// SharpMUSH's own layout functions: <c>box()</c>, <c>rule()</c>, <c>flex()</c>, <c>item()</c>,
/// <c>figure()</c>, <c>ifpicture()</c>, <c>iflink()</c>, <c>fields()</c>, <c>tree()</c> and <c>node()</c>, and the list forms <c>lflex()</c>,
/// <c>ltree()</c> and <c>lnode()</c>. Each returns the text a terminal
/// shows — the same box art <c>align()</c> and <c>repeat()</c> would draw — with the block it was
/// drawn from riding on it, so the portal draws a bordered card whose columns wrap on a phone, and a
/// telnet client is sent the box again at its own width. A function given another's result nests that
/// block rather than its text. <c>align()</c>, <c>center()</c> and the rest are unchanged.
/// </summary>
/// <remarks>
/// Every function reads its options through one <see cref="OptionSchema{T}"/>, so they take the same
/// spellings and fail the same way; <see cref="LayoutOptionKeys"/> lists each one's keys.
/// </remarks>
public partial class Functions
{
	/// <summary>A block being built and the <c>width:</c> it was given, with the game's border for pieces set without a preset.</summary>
	private sealed record Laid<T>(T Block, MString Width, BorderStyle House, Func<string, Result<ThemePalette>> ReadTheme) where T : Block
	{
		/// <summary>The border the call's options chose, for the block and every box and rule inside it that names none.</summary>
		public BorderStyle? Border { get; init; }

		/// <summary>The colours the call's <c>theme</c> option chose, for the block and everything inside it.</summary>
		public LayoutTheme? Theme { get; init; }

		/// <summary>The ansi() codes of the <c>stripe</c> option's colour, empty for the theme's.</summary>
		public MString? Stripe { get; init; }

		/// <summary>The classes and id the <c>class</c> and <c>id</c> options gave the block for a page's stylesheet.</summary>
		public PageName Name { get; init; } = PageName.None;

		/// <summary>The regions grid()'s <c>template</c> option named, or null for a plain grid.</summary>
		public ImmutableArray<ImmutableArray<string>>? Template { get; init; }
	}

	/// <summary>
	/// The <c>class</c> and <c>id</c> options: names a page's stylesheet can find the block by, written
	/// <c>ms-c-&lt;class&gt;</c> and <c>ms-id-&lt;id&gt;</c> on the element the page draws it as. Every other reader
	/// ignores them.
	/// </summary>
	private sealed record PageName(ImmutableArray<string> Classes, string? Id)
	{
		public static PageName None { get; } = new([], null);

		/// <summary>The most classes one block may carry.</summary>
		public const int MaxClasses = 8;

		/// <summary><paramref name="block"/> carrying these names, or as it is when there are none.</summary>
		public Block On(Block block) => Classes.IsDefaultOrEmpty && Id is null ? block : new MarkupString.Layout.Styled(block) { Classes = Classes, Id = Id };
	}

	/// <summary>The <c>class</c> and <c>id</c> options on settings <typeparamref name="TS"/>, which keep their names through <paramref name="get"/> and <paramref name="set"/>.</summary>
	private static OptionSchema<TS> Naming<TS>(OptionSchema<TS> schema, Func<TS, PageName> get, Func<TS, PageName, TS> set) where TS : class =>
		schema
			.Custom("class", (settings, value) => value.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 and <= PageName.MaxClasses } classes
				&& classes.All(MarkupString.Layout.Styled.IsName)
					? set(settings, get(settings) with { Classes = [.. classes.Distinct()] })
					: new Error<string>(ErrorMessages.Returns.InvalidArgument))
			.Custom("id", (settings, value) => value.ToPlainText().Trim() is var id && MarkupString.Layout.Styled.IsName(id)
				? set(settings, get(settings) with { Id = id })
				: new Error<string>(ErrorMessages.Returns.InvalidArgument));

	/// <summary><paramref name="schema"/> with the <c>class</c> and <c>id</c> options.</summary>
	private static OptionSchema<Laid<T>> Named<T>(OptionSchema<Laid<T>> schema) where T : Block =>
		Naming(schema, laid => laid.Name, (laid, name) => laid with { Name = name });

	/// <summary>
	/// The border options on a layout that holds others: they set the border of the boxes and rules
	/// inside it. Its <c>theme</c> colours them all.
	/// </summary>
	private static OptionSchema<Laid<T>> InnerBorder<T>(OptionSchema<Laid<T>> schema) where T : Block =>
		schema.Border(laid => laid.Border ?? laid.House, (laid, border) => laid with { Border = border })
			.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });

	/// <summary>box()'s options; a background is sent to a reader without a theme in <paramref name="fallback"/>'s colour.</summary>
	private static OptionSchema<Laid<Frame>> BoxOptions(Func<ThemeRole, ThemeColor?> fallback) => Named(OptionSchema<Laid<Frame>>.Empty)
		.Border(laid => laid.Block.Border ?? laid.House, (laid, border) => laid with { Block = laid.Block with { Border = border }, Border = border })
		.Choice("title", LayoutOptionGroups.Alignments, (laid, alignment) => laid with { Block = laid.Block with { TitleAlignment = alignment } })
		.Int("pad", 0, 10, (laid, pad) => laid with { Block = laid.Block with { Padding = pad } })
		.Titles("titles", (laid, titles) => laid with { Block = laid.Block with { Titles = titles } })
		.Titles("bottomtitles", (laid, titles) => laid with { Block = laid.Block with { BottomTitles = titles } })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme })
		.Custom("background", (laid, value) => ToneMarkup.TryParse(value.ToPlainText(), out var tone)
			? laid with { Block = laid.Block with { Background = ToneMarkup.Tint(tone, fallback(tone.Role)) } }
			: new Error<string>("#-1 UNKNOWN TONE"))
		.Text("picture", (laid, picture) => laid with { Block = laid.Block with { Backdrop = picture.ToPlainText().Trim() } });

	private static OptionSchema<Laid<Frame>> BoxSchema { get; } = BoxOptions(_ => null);

	private static OptionSchema<Laid<Rule>> RuleSchema { get; } = Named(OptionSchema<Laid<Rule>>.Empty)
		.Border(laid => laid.Block.Border ?? laid.House, (laid, border) => laid with { Block = laid.Block with { Border = border } })
		.Choice("title", LayoutOptionGroups.Alignments, (laid, alignment) => laid with { Block = laid.Block with { TitleAlignment = alignment } })
		.Titles("titles", (laid, titles) => laid with { Block = laid.Block with { Titles = titles } })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });

	private static OptionSchema<Laid<Flex>> FlexSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Flex>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Int("gap", 0, LayoutOptionGroups.MaxGap, (laid, gap) => laid with { Block = laid.Block with { Gap = gap } })
		.Text("sep", (laid, separator) => laid with { Block = laid.Block with { Separator = separator } })
		.Choice("justify", Names<FlexJustify>(), (laid, justify) => laid with { Block = laid.Block with { Justify = justify } })
		.Choice("align", new Dictionary<string, FlexAlign>
		{
			["top"] = FlexAlign.Start,
			["center"] = FlexAlign.Center,
			["centre"] = FlexAlign.Center,
			["bottom"] = FlexAlign.End,
		}, (laid, align) => laid with { Block = laid.Block with { Align = align } })
		.Flag("vertical", (laid, vertical) => laid with { Block = laid.Block with { Vertical = vertical } })
		.Flag("join", (laid, join) => laid with { Block = laid.Block with { Join = join } })
		.Flag("wrap", (laid, wrap) => laid with { Block = laid.Block with { Wrap = wrap } });

	private static OptionSchema<Laid<Fields>> FieldsSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Fields>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Choice("align", new Dictionary<string, Alignment> { ["left"] = Alignment.Left, ["right"] = Alignment.Right },
			(laid, alignment) => laid with { Block = laid.Block with { LabelAlignment = alignment } })
		.Text("sep", (laid, separator) => laid with { Block = laid.Block with { Separator = separator } })
		.Text("leader", (laid, leader) => laid with { Block = laid.Block with { Leader = leader.Length == 0 ? null : leader } })
		.Int("cols", 1, 10, (laid, columns) => laid with { Block = laid.Block with { Columns = columns } })
		.Int("gap", 0, LayoutOptionGroups.MaxGap, (laid, gap) => laid with { Block = laid.Block with { Gap = gap } })
		.Stripe((laid, codes) => laid with { Block = laid.Block with { Striped = codes is not null }, Stripe = codes });

	private static OptionSchema<Laid<Tree>> TreeSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Tree>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Custom("guide", (laid, value) => TreeGuide.Preset(value.ToPlainText().Trim()) is { } preset
			? laid with { Block = laid.Block with { Guide = preset } }
			: new Error<string>("#-1 UNKNOWN GUIDE STYLE"), first: true)
		.Text("branch", (laid, piece) => WithGuide(laid, guide => guide with { Branch = piece }))
		.Text("last", (laid, piece) => WithGuide(laid, guide => guide with { Last = piece }))
		.Text("pipe", (laid, piece) => WithGuide(laid, guide => guide with { Pipe = piece }))
		.Text("blank", (laid, piece) => WithGuide(laid, guide => guide with { Blank = piece }))
		.Choice("layout", Names<TreeLayout>(), (laid, layout) => laid with { Block = laid.Block with { Layout = layout } });

	private static Laid<Tree> WithGuide(Laid<Tree> laid, Func<TreeGuide, TreeGuide> change) =>
		laid with { Block = laid.Block with { Guide = change(laid.Block.Guide ?? TreeGuide.Line) } };

	/// <summary>Each layout function's option keys, as its schema declares them: what its help must list.</summary>
	public static IReadOnlyDictionary<string, IEnumerable<string>> LayoutOptionKeys => new Dictionary<string, IEnumerable<string>>
	{
		["box"] = BoxSchema.Keys,
		["rule"] = RuleSchema.Keys,
		["flex"] = FlexSchema.Keys,
		["fields"] = FieldsSchema.Keys,
		["tree"] = TreeSchema.Keys,
		["gauge"] = GaugeSchema.Keys,
		["bullets"] = BulletsSchema.Keys,
		["grid"] = GridSchema.Keys,
		["datatable"] = DataTableSchema.Keys,
		["datacolumns"] = DataTableSchema.Keys,
		["gradient"] = GradientSchema.Keys,
		["details"] = DetailsSchema.Keys,
		["chart"] = ChartSchema.Keys,
		["graph"] = GraphSchema.Keys,
		["areas"] = AreasSchema.Keys,
		["video"] = VideoSchema.Keys,
	}.Concat(FormOptionKeys).ToDictionary();

	/// <summary>The widest layout a function will draw.</summary>
	private const int MaxLayoutWidth = 1000;

	/// <summary>
	/// <c>box(&lt;body&gt;[, &lt;title&gt;[, &lt;width&gt;[, &lt;options&gt;]]])</c> — a frame round the body with
	/// the title set into its top edge. A <c>rule()</c> on a line of its own in the body becomes a
	/// divider meeting the sides; a <c>flex()</c> becomes columns.
	/// </summary>
	[SharpFunction(Name = "box", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["body", "title", "width", "options"])]
	public async ValueTask<CallState> Box(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var title = Inline(Arg(args, 1));
		var frame = new Frame(Body(Arg(args, 0))) { Title = title.Length == 0 ? null : title };
		var palette = HousePalette();
		return await LaidoutWithBackdrop(parser, BoxOptions(role => palette?[role] ?? ToneMarkup.Standard(role)), Arg(args, 3), frame,
			box => box.Backdrop, (box, picture) => box with { Backdrop = picture }, Arg(args, 2));
	}

	/// <summary>
	/// <c>rule([&lt;title&gt;[, &lt;width&gt;[, &lt;options&gt;]]])</c> — a line across the width with the
	/// title set into it. Inside a <c>box()</c> it divides the box, in the box's border unless it names one.
	/// </summary>
	[SharpFunction(Name = "rule", MinArgs = 0, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["title", "width", "options"])]
	public ValueTask<CallState> Rule(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var title = Inline(Arg(args, 0));
		return ValueTask.FromResult(Laidout(parser, RuleSchema, Arg(args, 2), new Rule(title.Length == 0 ? null : title), Arg(args, 1)));
	}

	/// <summary>
	/// <c>flex([&lt;options&gt;], &lt;item1&gt;[, ... &lt;itemN&gt;])</c> — the items side by side, sharing the
	/// width, stacked when they do not fit. An item is text, a block, or an <c>item()</c> that says how
	/// wide it wants to be.
	/// </summary>
	[SharpFunction(Name = "flex", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "item..."])]
	public ValueTask<CallState> Flex(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = Rest(args, 1).Select(FlexItemOf).ToImmutableArray();
		return ValueTask.FromResult(Laidout(parser, FlexSchema, Arg(args, 0), new Flex(items)));
	}

	/// <summary>
	/// <c>lflex(&lt;options&gt;, &lt;items&gt;[, &lt;delimiter&gt;])</c> — <c>flex()</c> with its items given as
	/// one list, split on the delimiter (a space when none is given), so a list another function made is
	/// a row as it stands.
	/// </summary>
	[SharpFunction(Name = "lflex", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["options", "items", "delimiter"])]
	public ValueTask<CallState> ListFlex(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 1), Arg(args, 2));
		return ValueTask.FromResult(FlexSchema.Apply(Arg(args, 0), new Laid<Flex>(new Flex([.. items.Select(FlexItemOf)]), MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Flex> laid => items.Length == 0 ? EmptyUnlessBadWidth(parser, laid.Width) : Finish(parser, laid.Block, laid.Width, laid.Border, laid.Theme, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>
	/// <c>item(&lt;content&gt;[, &lt;width&gt;[, &lt;min&gt;[, &lt;grow&gt;]]])</c> — one item of a <c>flex()</c>:
	/// <c>auto</c>, a number of cells or a percentage, after <c>align()</c>'s <c>&lt;</c>, <c>-</c> or
	/// <c>&gt;</c> to place the text; the fewest cells it can be drawn in before the items stack; and its
	/// share of any spare width.
	/// </summary>
	[SharpFunction(Name = "item", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["content", "width", "min", "grow"])]
	public ValueTask<CallState> Item(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (!LayoutOptionGroups.TryItemWidth(Arg(args, 1).ToPlainText(), out var basis, out var alignment)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidArgument));
		if (!TryCount(Arg(args, 2), 1, out var min) || !TryCount(Arg(args, 3), 0, out var grow)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));
		if (LayoutWidth(parser, MarkupText.Empty) is not (int width, bool fluid)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var item = Body(Arg(args, 0), alignment).Sized(basis, Math.Max(1, min), grow);
		return ValueTask.FromResult(new CallState(Build(new Flex([item]), width, fluid)));
	}

	/// <summary>
	/// <c>figure(&lt;address&gt;[, &lt;description&gt;[, &lt;art&gt;[, &lt;float&gt;[, &lt;beside&gt;[, &lt;width&gt;[, &lt;options&gt;]]]]]])</c>
	/// — a picture with the text art a terminal shows instead of it, and, floated <c>left</c> or
	/// <c>right</c>, text that flows round it. The picture is shown only when the caller may show
	/// pictures (as <c>image()</c>: Send_Image or Send_OOB) and <c>image_hosts</c> allows its host;
	/// otherwise the art is.
	/// </summary>
	[SharpFunction(Name = "figure", MinArgs = 1, MaxArgs = 7, Flags = FunctionFlags.Regular, ParameterNames = ["address", "description", "art", "float", "beside", "width", "options"])]
	public async ValueTask<CallState> Figure(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var address = Arg(args, 0).ToPlainText().Trim();
		if (address.Any(char.IsControl)) return new CallState(ErrorMessages.Returns.InvalidArgument);

		var side = Arg(args, 3).ToPlainText().Trim().ToLowerInvariant() switch
		{
			"" or "none" => (FigureFloat?)FigureFloat.None,
			"left" => FigureFloat.Left,
			"right" => FigureFloat.Right,
			_ => null,
		};
		if (side is not { } floated) return new CallState(ErrorMessages.Returns.InvalidArgument);

		var shown = address.Length > 0
			&& await CanSendImage(await parser.CurrentState.KnownExecutorObject(Mediator))
			&& ImageAllowed(address);
		var description = Inline(Arg(args, 1)).ToPlainText();
		var image = new ImageMarkup(shown ? address : string.Empty, description.Length == 0 ? null : description);
		var beside = Arg(args, 4);

		var figure = new Figure(image, Arg(args, 2)) { Float = floated, Beside = beside.Length == 0 ? null : Body(beside) };
		return Laidout(parser, PieceOptions<Figure>.Schema, Arg(args, 6), figure, Arg(args, 5));
	}

	/// <summary>
	/// <c>ifpicture(&lt;content&gt;[, &lt;otherwise&gt;])</c> — content only a reader whose client draws its pictures
	/// where the layout puts them sees: a terminal that draws pictures in its cells, an MXP client that draws
	/// <c>&lt;IMAGE&gt;</c>, or the web portal, with every <c>figure()</c> in it shown as its picture. Everyone else sees
	/// <paramref name="otherwise"/>, or nothing. On a line of its own in a <c>box()</c> body it is a section of the box:
	/// a <c>rule()</c> in it divides the box, and a section with nothing for the reader leaves no line.
	/// </summary>
	[SharpFunction(Name = "ifpicture", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["content", "otherwise"])]
	public ValueTask<CallState> IfPicture(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (LayoutWidth(parser, MarkupText.Empty) is not (int width, bool fluid)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var otherwise = Arg(args, 1);
		var section = new Pictured(Body(Arg(args, 0))) { Otherwise = otherwise.Length == 0 ? null : Body(otherwise) };
		return ValueTask.FromResult(new CallState(Build(section, width, fluid)));
	}

	/// <summary>
	/// <c>iflink(&lt;content&gt;[, &lt;otherwise&gt;])</c> — content only a reader whose client follows command links sees:
	/// the web portal, a Pueblo client, or an MXP client with <c>&lt;SEND&gt;</c>. Everyone else sees
	/// <paramref name="otherwise"/>, or nothing. On a line of its own in a <c>box()</c> body it is a section of the box,
	/// as <c>ifpicture()</c> is.
	/// </summary>
	[SharpFunction(Name = "iflink", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["content", "otherwise"])]
	public ValueTask<CallState> IfLink(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (LayoutWidth(parser, MarkupText.Empty) is not (int width, bool fluid)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var otherwise = Arg(args, 1);
		var section = new Linked(Body(Arg(args, 0))) { Otherwise = otherwise.Length == 0 ? null : Body(otherwise) };
		return ValueTask.FromResult(new CallState(Build(section, width, fluid)));
	}

	/// <summary>
	/// <c>fields([&lt;options&gt;], &lt;label1&gt;, &lt;value1&gt;[, ... &lt;labelN&gt;, &lt;valueN&gt;])</c> — labelled
	/// values with the values lined up in one column, a long value wrapping under itself.
	/// </summary>
	[SharpFunction(Name = "fields", MinArgs = 3, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "label...", "value..."])]
	public ValueTask<CallState> Fields(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (args.Count % 2 == 0) return ValueTask.FromResult(new CallState(string.Format(ErrorMessages.Returns.GotUnEvenArgs, "FIELDS")));

		var fields = new List<Field>();
		for (var i = 1; i + 1 < args.Count; i += 2)
			fields.Add(new Field(Inline(Arg(args, i)), Body(Arg(args, i + 1))));
		return ValueTask.FromResult(Laidout(parser, FieldsSchema, Arg(args, 0), new Fields([.. fields])));
	}

	/// <summary>
	/// <c>lfields(&lt;options&gt;, &lt;labels&gt;, &lt;values&gt;[, &lt;delimiter&gt;])</c> — <c>fields()</c> with the
	/// labels and the values given as two lists, as <c>lalign()</c> is <c>align()</c> with its columns in one: the
	/// form for softcode that only knows its fields when it runs.
	/// </summary>
	[SharpFunction(Name = "lfields", MinArgs = 3, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["options", "labels", "values", "delimiter"])]
	public ValueTask<CallState> ListFields(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var delimiter = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, MarkupText.Space);
		var labels = Arg(args, 1).Length == 0 ? [] : MushText.SplitList(delimiter, Arg(args, 1));
		var values = Arg(args, 2).Length == 0 && labels.Length == 0 ? [] : MushText.SplitList(delimiter, Arg(args, 2));
		if (labels.Length != values.Length) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.NumberOfWordsMustBeEqual));

		Field[] fields = [.. labels.Zip(values, (label, value) => new Field(Inline(label), Body(value)))];
		return ValueTask.FromResult(Laidout(parser, FieldsSchema, Arg(args, 0), new Fields([.. fields])));
	}

	/// <summary>
	/// <c>tree([&lt;options&gt;], &lt;item1&gt;[, ... &lt;itemN&gt;])</c> — items with the items under them,
	/// joined by guide lines. An item is text, or a <c>node()</c> that has items of its own.
	/// </summary>
	[SharpFunction(Name = "tree", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "item..."])]
	public ValueTask<CallState> Tree(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var tree = new Tree([.. Rest(args, 1).SelectMany(TreeItemsOf)]);
		return ValueTask.FromResult(TreeSchema.Apply(Arg(args, 0), new Laid<Tree>(tree, MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Tree> laid => Finish(parser, laid.Block with { Guide = laid.Block.Guide is { } guide ? Even(guide) : null }, laid.Width, laid.Border, laid.Theme, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>
	/// <c>ltree(&lt;options&gt;, &lt;items&gt;[, &lt;delimiter&gt;])</c> — <c>tree()</c> with its top-level items
	/// given as one list, split on the delimiter (a space when none is given).
	/// </summary>
	[SharpFunction(Name = "ltree", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["options", "items", "delimiter"])]
	public ValueTask<CallState> ListTree(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var items = ListItems(Arg(args, 1), Arg(args, 2));
		return ValueTask.FromResult(TreeSchema.Apply(Arg(args, 0), new Laid<Tree>(new Tree([.. items.SelectMany(TreeItemsOf)]), MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Tree> laid => items.Length == 0
				? EmptyUnlessBadWidth(parser, laid.Width)
				: Finish(parser, laid.Block with { Guide = laid.Block.Guide is { } guide ? Even(guide) : null }, laid.Width, laid.Border, laid.Theme, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	/// <summary>The guide with each piece padded or cut to the width of the branch, so the levels line up.</summary>
	private static TreeGuide Even(TreeGuide guide)
	{
		var step = Math.Max(guide.Branch.DisplayWidth, guide.Last.DisplayWidth);
		return guide with
		{
			Branch = Step(guide.Branch, step),
			Last = Step(guide.Last, step),
			Pipe = Step(guide.Pipe, step),
			Blank = Step(guide.Blank, step),
		};
	}

	private static MString Step(MString piece, int width) =>
		piece.DisplayWidth == width ? piece : piece.Pad(MarkupText.Space, width, PadType.Right, TruncationType.Truncate);

	/// <summary>
	/// <c>node(&lt;content&gt;[, &lt;child1&gt;[, ... &lt;childN&gt;]])</c> — one item of a <c>tree()</c> and the
	/// items under it. On its own it draws as a tree of one.
	/// </summary>
	[SharpFunction(Name = "node", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["content", "child..."])]
	public ValueTask<CallState> Node(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (LayoutWidth(parser, MarkupText.Empty) is not (int width, bool fluid)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var item = new TreeItem(Body(Arg(args, 0)), [.. Rest(args, 1).SelectMany(TreeItemsOf)]);
		return ValueTask.FromResult(new CallState(Build(new Tree([item]), width, fluid)));
	}

	/// <summary>
	/// <c>lnode(&lt;content&gt;, &lt;children&gt;[, &lt;delimiter&gt;])</c> — <c>node()</c> with its children
	/// given as one list, split on the delimiter (a space when none is given).
	/// </summary>
	[SharpFunction(Name = "lnode", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["content", "children", "delimiter"])]
	public ValueTask<CallState> ListNode(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (LayoutWidth(parser, MarkupText.Empty) is not (int width, bool fluid)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));

		var item = new TreeItem(Body(Arg(args, 0)), [.. ListItems(Arg(args, 1), Arg(args, 2)).SelectMany(TreeItemsOf)]);
		return ValueTask.FromResult(new CallState(Build(new Tree([item]), width, fluid)));
	}

	/// <summary>
	/// <paramref name="block"/> with <paramref name="options"/> applied through <paramref name="schema"/>
	/// and laid out at the width an option or <paramref name="width"/> names.
	/// </summary>
	private CallState Laidout<T>(IMUSHCodeParser parser, OptionSchema<Laid<T>> schema, MString options, T block, MString? width = null) where T : Block =>
		schema.Apply(options, new Laid<T>(block, width ?? MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read),
			laid => Finish(parser, laid.Block, laid.Width, laid.Border, laid.Theme, StripeOf(laid.Stripe), laid.Name),
			error => new CallState(error.Value));

	/// <summary>
	/// <see cref="Laidout{T}"/> for a block whose <c>picture</c> option lays a picture behind it: the picture is kept only
	/// when the caller may show pictures (as <c>image()</c>: Send_Image or Send_OOB) and <c>image_hosts</c> allows its
	/// host, and is otherwise dropped, as decoration with no words to stand in for it.
	/// </summary>
	private async ValueTask<CallState> LaidoutWithBackdrop<T>(IMUSHCodeParser parser, OptionSchema<Laid<T>> schema, MString options, T block,
		Func<T, string?> backdrop, Func<T, string?, T> setBackdrop, MString? width = null) where T : Block =>
		schema.Apply(options, new Laid<T>(block, width ?? MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<T> laid => Finish(parser, setBackdrop(laid.Block, await ShownPicture(parser, backdrop(laid.Block))), laid.Width, laid.Border, laid.Theme, StripeOf(laid.Stripe), laid.Name),
			Error<string> error => new CallState(error.Value),
		};

	/// <summary><paramref name="address"/> when the caller may show it as a picture, else null.</summary>
	private async ValueTask<string?> ShownPicture(IMUSHCodeParser parser, string? address) =>
		address is { Length: > 0 } && !address.Any(char.IsControl)
			&& await CanSendImage(await parser.CurrentState.KnownExecutorObject(Mediator))
			&& ImageAllowed(address)
				? address
				: null;

	/// <summary>
	/// <paramref name="block"/> laid out at the width <paramref name="widthArg"/> names, under
	/// <paramref name="border"/>, <paramref name="theme"/> and <paramref name="stripe"/> when its options
	/// chose them: the boxes and rules inside it that name no border of their own take that one instead
	/// of <c>layout_border</c>, and its parts take the theme's colours instead of <c>layout_theme</c>'s.
	/// </summary>
	private CallState Finish(IMUSHCodeParser parser, Block block, MString widthArg, BorderStyle? border = null, LayoutTheme? theme = null, IMarkup? stripe = null, PageName? name = null) =>
		LayoutWidth(parser, widthArg) is (int width, bool fluid)
			? new CallState(Build((name ?? PageName.None).On(border is null && theme is null && stripe is null
				? block
				: block.Themed((theme ?? LayoutTheme.Default) with { Border = border ?? theme?.Border, StripeColor = stripe ?? theme?.StripeColor })), width, fluid, block is Table { Striped: true } or Fields { Striped: true }))
			: new CallState(ErrorMessages.Returns.ArgRange);

	/// <summary>The <c>stripe</c> option's colour, from its ansi() codes, or null for the theme's.</summary>
	private IMarkup? StripeOf(MString? codes) => codes is { Length: > 0 } ? AnsiCodes(codes.ToPlainText()) : null;

	/// <summary>
	/// The stripe when neither the call, the reader nor <c>layout_theme</c> names one: a dark grey, for the dark
	/// background most clients have. Only a striped layout carries it, so no other sets the colour in a browser.
	/// </summary>
	private static readonly IMarkup DefaultStripe = new AnsiMarkup(new AnsiStyle { Background = new AnsiColor.Rgb(48, 48, 48) });

	/// <summary>
	/// <paramref name="block"/> laid out under the game's look (<c>layout_border</c>, <c>layout_theme</c>),
	/// which a block that takes it in as a child sheds again so the outer one's look carries through
	/// (<see cref="Adopt"/>). The game's look sits under any a reader brings (<see cref="Themed.Fallback"/>).
	/// </summary>
	/// <param name="striped">Whether it is striped, so the game's look needs a stripe colour even when <c>layout_theme</c> has none.</param>
	private MString Build(Block block, int width, bool fluid, bool striped = false)
	{
		var house = HouseTheme();
		if (striped && house.StripeColor is null) house = house with { StripeColor = DefaultStripe };
		return BlockLayout.Build(block.ThemedUnder(house), width, fluid);
	}

	/// <summary>The game's look: <c>layout_border</c>'s border and <c>layout_theme</c>'s colours.</summary>
	private LayoutTheme HouseTheme() => HouseLook.Look;

	/// <summary><c>layout_theme</c>'s palette, or null when it is unset or names no theme.</summary>
	private ThemePalette? HousePalette() => HouseLook.Palette;

	/// <summary>A child block without the game's look a function laid it out under, keeping the width it was given.</summary>
	private Block Adopt(Block block) => block switch
	{
		Bounded bounded => bounded with { Content = Adopt(bounded.Content) },
		Themed { Fallback: true } themed when themed.Theme == HouseTheme() => themed.Content,
		_ => block,
	};

	/// <summary>The arguments from <paramref name="first"/> on, in order.</summary>
	private static IEnumerable<MString> Rest(IReadOnlyDictionary<string, CallState> args, int first) =>
		args.Keys.Select(int.Parse).Where(i => i >= first).Order().Select(i => args[i.ToString()].Message);

	/// <summary>
	/// An argument as tree items: the items a <c>node()</c> or <c>tree()</c> made, or the content as a leaf. A nested
	/// tree's items join the outer tree, so its <c>class</c> and <c>id</c> name nothing there: they are for a whole tree.
	/// </summary>
	private IEnumerable<TreeItem> TreeItemsOf(MString content) =>
		Adopt(BlockLayout.AsBlock(content)) switch
		{
			Tree { Items.IsDefaultOrEmpty: false } tree => tree.Items,
			MarkupString.Layout.Styled { Content: Tree { Items.IsDefaultOrEmpty: false } tree } => tree.Items,
			_ => [new TreeItem(Body(content))],
		};

	/// <summary>Whether <c>image_hosts</c> and <c>image_host_list</c> let the game show <paramref name="address"/>.</summary>
	private bool ImageAllowed(string address)
	{
		var cosmetic = Configuration.CurrentValue.Cosmetic;
		return ImageHostPolicy.Allows(address, cosmetic.ImageHosts, cosmetic.ImageHostList);
	}

	private BorderStyle DefaultBorder() => HouseLook.Border;

	/// <summary>An argument as a flex item: the sized item an <c>item()</c> made, or the content at an automatic width.</summary>
	private Block FlexItemOf(MString content) =>
		Adopt(BlockLayout.AsBlock(content)) switch
		{
			Flex { Items: [Sized single] } => single,
			// A named item keeps its names on the sized block, which the row still sizes as it says.
			MarkupString.Layout.Styled { Content: Flex { Items: [Sized single] } } styled => styled with { Content = single },
			_ => Body(content),
		};

	/// <summary>A body as one block: its blocks and the text between them, in order.</summary>
	private Block Body(MString content, Alignment? alignment = null)
	{
		var blocks = BlockLayout.Blocks(content, alignment);
		return blocks.Count switch
		{
			0 => new TextBlock(MarkupText.Empty) { Alignment = alignment },
			1 => Adopt(blocks[0]),
			_ => new Stack([.. blocks.Select(Adopt)]),
		};
	}

	/// <summary>
	/// Text for a place that holds one line (a title, a label, a heading): each layout in it as a screen
	/// reader hears it, its lines joined by spaces. Drawn as it is, a layout would take the whole width
	/// it was laid out at, as many lines as it has, inside that one line.
	/// </summary>
	private MString Inline(MString text)
	{
		var runs = text.Runs;
		if (runs.IsDefaultOrEmpty) return text;

		var edits = new List<(int Start, int Length, MString Replacement)>();
		for (var i = 0; i < runs.Length; i++)
		{
			if (runs[i].Markups.OfType<LayoutMarkup>().LastOrDefault() is not { } layout) continue;
			var last = i;
			while (last + 1 < runs.Length && runs[last + 1].Start == runs[last].End && runs[last + 1].Markups.Contains(layout)) last++;
			var (start, end) = (runs[i].Start, runs[last].End);
			i = last;
			if (!layout.Covers(text.Text.AsSpan(start, end - start))) continue;

			var lines = BlockLayout.Lines(Adopt(layout.Root), layout.Width, new LayoutContext { Linear = true })
				.Select(line => line.Trim(TrimType.TrimBoth))
				.Where(line => line.Length > 0);
			edits.Add((start, end - start, MarkupText.Join(MarkupText.Space, lines)));
		}

		for (var i = edits.Count - 1; i >= 0; i--)
			text = text.Replace(edits[i].Start, edits[i].Length, edits[i].Replacement);
		return text;
	}

	/// <summary>An enum's values by their lower-case names.</summary>
	private static Dictionary<string, TEnum> Names<TEnum>() where TEnum : struct, Enum =>
		Enum.GetValues<TEnum>().ToDictionary(value => value.ToString().ToLowerInvariant());

	/// <summary>
	/// The width a layout is drawn at: the number given, or for an empty argument or <c>auto</c>, the
	/// width the connection that ran the command reported (78 when there is none), marked fluid so
	/// each reader is sent it at their own width. Null when the argument is not a width.
	/// </summary>
	private (int Width, bool Fluid)? LayoutWidth(IMUSHCodeParser parser, MString arg)
	{
		var text = arg.ToPlainText().Trim();
		if (text.Length == 0 || text.Equals("auto", StringComparison.OrdinalIgnoreCase))
		{
			// The connection's width can change, so a memo() that draws at it does not keep its answer.
			AttributeReadLog.Untracked();
			var reported = parser.CurrentState.Handle is { } handle
				&& ConnectionService.Get(handle)?.Metadata.GetValueOrDefault("WIDTH") is { } value
				&& int.TryParse(value, out var cells) && cells > 0
					? cells
					: 78;
			return (Math.Min(reported, MaxLayoutWidth), true);
		}

		return int.TryParse(text, out var width) && width is > 0 and <= MaxLayoutWidth ? (width, false) : null;
	}

	private static bool TryCount(MString arg, int fallback, out int value)
	{
		var text = arg.ToPlainText().Trim();
		value = fallback;
		return text.Length == 0 || (int.TryParse(text, out value) && value is >= 0 and <= MaxLayoutWidth);
	}

	private static MString Arg(IReadOnlyDictionary<string, CallState> args, int index) =>
		args.TryGetValue(index.ToString(), out var arg) ? arg.Message : MarkupText.Empty;
}
