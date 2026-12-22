using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Authorization;

namespace SharpMUSH.Implementation.Functions;

/// <summary>
/// The pieces web pages are made of that layouts lacked: the inline marks <c>when()</c>, <c>tip()</c> and
/// <c>copy()</c>, the blocks <c>chart()</c>, <c>graph()</c>, <c>video()</c> and <c>areas()</c>, and
/// <c>mermaid_json()</c>, which reads a Mermaid flowchart as the JSON graph the graph functions take. Each is its web
/// element in the portal and words or characters everywhere else.
/// </summary>
public partial class Functions
{
	private static readonly IReadOnlyDictionary<string, TimeStyle> TimeStyles = Names<TimeStyle>();

	/// <summary>
	/// <c>when(&lt;time&gt;[, &lt;zone&gt;[, &lt;style&gt;[, &lt;format&gt;[, &lt;ahead&gt;[, &lt;past&gt;]]]]])</c> — a moment, which the
	/// portal shows in the reader's own zone and a telnet reader in the zone they set (<c>TZ</c>), or else in
	/// <c>&lt;zone&gt;</c>. The time is Unix seconds, milliseconds when it has 12 digits or more, or a date and time, read
	/// in <c>&lt;zone&gt;</c> unless it names an offset. <c>&lt;zone&gt;</c> is a zone name, an offset (<c>+02:00</c>,
	/// <c>UTC-6</c>), or what timefmt() reads (<c>local</c>, hours east of UTC, an object whose <c>TZ</c> names one); empty, the game's.
	/// Every argument after the time may be empty, for its default.
	/// </summary>
	[SharpFunction(Name = "when", MinArgs = 1, MaxArgs = 6, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = ["time", "zone", "style", "format", "ahead", "past"])]
	public async ValueTask<CallState> When(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var zoneText = Arg(args, 1).ToPlainText().Trim();
		var zone = zoneText.Length == 0
			? TimeZoneInfo.Local
			: TimeMarkup.TryParseZone(zoneText, out var written)
				? written
				: await GivenTimeZoneAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator), zoneText) switch
				{
					TimeZoneInfo found => found,
					TimeSpan offset => TimeMarkup.TryParseZone(OffsetZoneName(offset), out var fixedZone) ? fixedZone : null,
					_ => null
				};
		if (zone is null) return new CallState(ErrorMessages.Returns.InvalidTimezone);

		var styleText = Arg(args, 2).ToPlainText().Trim();
		var style = TimeStyle.Both;
		if (styleText.Length > 0 && !TimeStyles.TryGetValue(styleText, out style)) return new CallState("#-1 INVALID TIME STYLE");

		var format = Arg(args, 3).ToPlainText().Trim();
		var pattern = format.Length == 0 ? null : TimeMarkup.Forms.TryGetValue(format, out var named) ? named : format;
		if (pattern is not null && !TimeMarkup.IsPattern(pattern)) return new CallState("#-1 INVALID TIME FORMAT");

		var mark = new TimeMarkup(0, zone.Id, style)
		{
			Pattern = pattern,
			Ahead = Words(Arg(args, 4)),
			Past = Words(Arg(args, 5)),
		};
		return Moment(parser, Arg(args, 0).ToPlainText().Trim(), zone, mark);

		static string? Words(MString text) => text.ToPlainText().Trim() is { Length: > 0 } words ? words : null;
	}

	/// <summary>A fixed offset as a zone <see cref="TimeMarkup"/> reads back: <c>+05:30</c>, <c>-03:00</c>.</summary>
	private static string OffsetZoneName(TimeSpan offset)
		=> string.Create(CultureInfo.InvariantCulture, $"{(offset < TimeSpan.Zero ? '-' : '+')}{offset.Duration():hh\\:mm}");

	private static CallState Moment(IMUSHCodeParser parser, string time, TimeZoneInfo zone, TimeMarkup mark)
	{
		if (InstantOf(time, zone) is not long milliseconds || milliseconds < TimeMarkup.MinMilliseconds || milliseconds > TimeMarkup.MaxMilliseconds)
			return new CallState("#-1 INVALID TIME");
		if (mark.Style is TimeStyle.Relative or TimeStyle.Countdown && SideEffectFreeEvaluation.RefuseNonDeterministic())
			return new CallState(ErrorMessages.Returns.FunctionDisabled);

		var now = parser.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
		return new CallState(MarkupText.When(mark with { Milliseconds = milliseconds }, now));
	}

	/// <summary>A whole number this many digits long or longer is milliseconds: seconds reach 12 digits only past the year 33,000.</summary>
	private const int MillisecondDigits = 12;

	/// <summary>The moment <paramref name="time"/> names, in milliseconds since the Unix epoch, or null when it names none a moment can be.</summary>
	private static long? InstantOf(string time, TimeZoneInfo zone)
	{
		// Seconds are checked against the range in seconds before they are multiplied, so the product cannot overflow.
		if (long.TryParse(time, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
			return time.TrimStart('-', '+').Length >= MillisecondDigits ? whole
				: whole >= TimeMarkup.MinMilliseconds / 1000 && whole <= TimeMarkup.MaxMilliseconds / 1000 ? whole * 1000 : null;
		if (decimal.TryParse(time, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fraction))
			return decimal.Round(fraction * 1000) is var rounded && rounded >= TimeMarkup.MinMilliseconds && rounded <= TimeMarkup.MaxMilliseconds ? (long)rounded : null;
		if (!DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind, out var written))
			return null;
		if (written.Kind != DateTimeKind.Unspecified) return new DateTimeOffset(written.ToUniversalTime()).ToUnixTimeMilliseconds();

		// A time written with no zone is in the zone given; near the ends of the calendar its UTC moment can fall outside it.
		var utc = written.Ticks - zone.GetUtcOffset(written).Ticks;
		return utc >= DateTime.MinValue.Ticks && utc <= DateTime.MaxValue.Ticks
			? new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds()
			: null;
	}

	/// <summary>
	/// <c>tip(&lt;text&gt;, &lt;explanation&gt;)</c> — text with an explanation, its formatting kept: a hover card in the
	/// portal, <c>text (explanation)</c> everywhere else.
	/// </summary>
	[SharpFunction(Name = "tip", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["text", "explanation"])]
	public ValueTask<CallState> Tip(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var explanation = Inline(Arg(args, 1));
		return ValueTask.FromResult(new CallState(explanation.Length == 0 ? Arg(args, 0) : MarkupText.Tip(Arg(args, 0), explanation)));
	}

	/// <summary><c>copy(&lt;text&gt;)</c> — text with a copy button after it in the portal, the text alone everywhere else.</summary>
	[SharpFunction(Name = "copy", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["text"])]
	public ValueTask<CallState> Copy(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var text = Arg(parser.CurrentState.ArgumentsOrdered, 0);
		return ValueTask.FromResult(new CallState(text.Length == 0 ? text : MarkupText.Copyable(text)));
	}

	/// <summary>chart()'s settings, from its options.</summary>
	private sealed record ChartSettings(Chart Chart, MString Width, Func<string, Result<ThemePalette>> ReadTheme)
	{
		public LayoutTheme? Theme { get; init; }
		public PageName Name { get; init; } = PageName.None;
	}

	private static OptionSchema<ChartSettings> ChartSchema { get; } = Naming(OptionSchema<ChartSettings>.Empty, settings => settings.Name, (settings, name) => settings with { Name = name })
		.Width((settings, width) => settings with { Width = width })
		.Theme(settings => settings.ReadTheme, (settings, theme) => settings with { Theme = theme })
		.Text("caption", (settings, caption) => settings with { Chart = settings.Chart with { Caption = caption.Length == 0 ? null : caption } })
		.Custom("max", (settings, value) => TryNumber(value, out var max) ? settings with { Chart = settings.Chart with { Max = max } } : new Error<string>(ErrorMessages.Returns.Numbers))
		.Custom("min", (settings, value) => TryNumber(value, out var min) ? settings with { Chart = settings.Chart with { Min = min } } : new Error<string>(ErrorMessages.Returns.Numbers));

	private static readonly IReadOnlyDictionary<string, ChartKind> ChartKinds = Names<ChartKind>();

	/// <summary>
	/// <c>chart(&lt;kind&gt;, &lt;values&gt;[, &lt;labels&gt;[, &lt;delimiter&gt;[, &lt;options&gt;]]])</c> — numbers as a
	/// <c>spark</c> (one line), <c>bar</c>s or a <c>line</c>: SVG in the portal, block characters in a terminal (<c>#</c>
	/// without UTF-8), each label and value read aloud. The values and labels are lists split on the delimiter (a space
	/// when empty), as a list function's are. A bar or line chart under 20 cells wide is drawn as a spark.
	/// </summary>
	[SharpFunction(Name = "chart", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["kind", "values", "labels", "delimiter", "options"])]
	public ValueTask<CallState> Chart(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (!ChartKinds.TryGetValue(Arg(args, 0).ToPlainText().Trim().ToLowerInvariant(), out var kind)) return ValueTask.FromResult(new CallState("#-1 UNKNOWN CHART KIND"));

		var delimiter = Arg(args, 3) is { Length: > 0 } given ? given : MarkupText.Space;
		return ValueTask.FromResult(ChartSchema.Apply(Arg(args, 4), new ChartSettings(new Chart(kind, []), MarkupText.Empty, LayoutThemeService.Read)) switch
		{
			ChartSettings settings => ChartOf(parser, settings, ListItems(Arg(args, 1), delimiter), ListItems(Arg(args, 2), delimiter)),
			Error<string> error => new CallState(error.Value),
		});
	}

	private CallState ChartOf(IMUSHCodeParser parser, ChartSettings settings, MString[] items, MString[] labels)
	{
		var values = new double[items.Length];
		for (var i = 0; i < items.Length; i++)
		{
			if (!TryNumber(items[i], out values[i])) return new CallState(ErrorMessages.Returns.Numbers);
		}

		return values.Length == 0
			? EmptyUnlessBadWidth(parser, settings.Width)
			: Finish(parser, settings.Chart with { Values = [.. values], Labels = [.. labels.Select(Inline)] }, settings.Width, theme: settings.Theme, name: settings.Name);
	}

	/// <summary>graph()'s settings, read before the graph is: they say how it is read and drawn.</summary>
	private sealed record GraphSettings(MString Width, Func<string, Result<ThemePalette>> ReadTheme)
	{
		public bool Mermaid { get; init; }
		public GraphDirection? Direction { get; init; }
		public ImmutableArray<string> Start { get; init; } = [];
		public ImmutableDictionary<string, MString> Labels { get; init; } = ImmutableDictionary<string, MString>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);
		public ImmutableDictionary<string, MString> EdgeLabels { get; init; } = ImmutableDictionary<string, MString>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);
		public ImmutableDictionary<string, GraphShape> Shapes { get; init; } = ImmutableDictionary<string, GraphShape>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);
		public ImmutableHashSet<string> Highlight { get; init; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);
		public LayoutTheme? Theme { get; init; }
		public PageName Name { get; init; } = PageName.None;
	}

	private static readonly IReadOnlyDictionary<string, GraphShape> GraphShapes = Names<GraphShape>();

	private static OptionSchema<GraphSettings> GraphSchema { get; } = Naming(OptionSchema<GraphSettings>.Empty, settings => settings.Name, (settings, name) => settings with { Name = name })
		.Width((settings, width) => settings with { Width = width })
		.Theme(settings => settings.ReadTheme, (settings, theme) => settings with { Theme = theme })
		.Choice("syntax", new Dictionary<string, bool> { ["json"] = false, ["mermaid"] = true }, (settings, mermaid) => settings with { Mermaid = mermaid })
		.Choice("direction", Names<GraphDirection>(), (settings, direction) => settings with { Direction = direction })
		.Text("start", (settings, start) => settings with { Start = [.. start.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries)] })
		.Text("highlight", (settings, nodes) => settings with { Highlight = settings.Highlight.Union(nodes.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries)) })
		.Json("labels", (settings, labels) => OptionObject.Read(labels) switch
		{
			IReadOnlyList<OptionObject.Member> members => settings with { Labels = settings.Labels.SetItems(members.Select(member => KeyValuePair.Create(member.Key, member.Value))) },
			Error<string> => new Error<string>(ErrorMessages.Returns.InvalidArgument),
		})
		.Json("edges", (settings, labels) => OptionObject.Read(labels) switch
		{
			IReadOnlyList<OptionObject.Member> members when members.All(member => member.Key.Split('>') is [{ Length: > 0 }, { Length: > 0 }])
				=> settings with { EdgeLabels = settings.EdgeLabels.SetItems(members.Select(member => KeyValuePair.Create(member.Key, member.Value))) },
			_ => new Error<string>(ErrorMessages.Returns.InvalidArgument),
		})
		.Json("shapes", (settings, shapes) => OptionObject.Read(shapes) switch
		{
			IReadOnlyList<OptionObject.Member> members when members.All(member => GraphShapes.ContainsKey(member.Value.ToPlainText().Trim().ToLowerInvariant()))
				=> settings with { Shapes = settings.Shapes.SetItems(members.Select(member => KeyValuePair.Create(member.Key, GraphShapes[member.Value.ToPlainText().Trim().ToLowerInvariant()]))) },
			_ => new Error<string>(ErrorMessages.Returns.InvalidArgument),
		});

	/// <summary>
	/// <c>graph(&lt;options&gt;, &lt;graph&gt;)</c> — a directed graph drawn in layers, each node below those that link to
	/// it: boxes and curves in the portal, boxes and lines in a terminal when it fits (12 nodes at most), one line a node
	/// otherwise and always for a screen reader. The graph is the JSON <c>graph_json()</c> writes, or Mermaid flowchart
	/// text with <c>"syntax":"mermaid"</c>.
	/// </summary>
	[SharpFunction(Name = "graph", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["options", "graph"])]
	public ValueTask<CallState> Graph(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		return ValueTask.FromResult(GraphSchema.Apply(Arg(args, 0), new GraphSettings(MarkupText.Empty, LayoutThemeService.Read)) switch
		{
			GraphSettings settings => DrawGraph(parser, settings, Arg(args, 1).ToPlainText()),
			Error<string> error => new CallState(error.Value),
		});
	}

	private CallState DrawGraph(IMUSHCodeParser parser, GraphSettings settings, string text)
	{
		if (settings.Mermaid)
		{
			return MermaidFlowchart.Parse(text) switch
			{
				MermaidFlowchart.Chart chart => DrawGraph(parser, settings with
				{
					Mermaid = false,
					Direction = settings.Direction ?? chart.Direction,
					Labels = Defaults(settings.Labels, chart.Nodes.Where(node => node.Label is not null).Select(node => KeyValuePair.Create(node.Id, MarkupText.Plain(node.Label!)))),
					Shapes = Defaults(settings.Shapes, chart.Nodes.Select(node => KeyValuePair.Create(node.Id, node.Shape))),
				}, MermaidGraph(chart)),
				Error<string> error => new CallState(error.Value),
			};
		}

		if (JsonGraph.Parse(text) is not JsonGraph graph) return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "GRAPH"));
		return DrawGraph(parser, settings, graph);
	}

	private static ImmutableDictionary<string, T> Defaults<T>(ImmutableDictionary<string, T> given, IEnumerable<KeyValuePair<string, T>> defaults) =>
		defaults.Aggregate(given, (all, pair) => all.ContainsKey(pair.Key) ? all : all.Add(pair.Key, pair.Value));

	private CallState DrawGraph(IMUSHCodeParser parser, GraphSettings settings, JsonGraph graph)
	{
		var ids = graph.Nodes().ToList();
		if (ids.Count == 0) return EmptyUnlessBadWidth(parser, settings.Width);

		var nodes = ids.Select(id => new GraphNode(id, settings.Labels.TryGetValue(id, out var label) ? Inline(label) : MarkupText.Plain(id))
		{
			Shape = settings.Shapes.GetValueOrDefault(id),
			Highlight = settings.Highlight.Contains(id),
		});
		// A graph's names ignore case, as the graph functions do; each node is drawn under the spelling it was first named by.
		var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var id in ids) spelling.TryAdd(id, id);
		var edges = ids.SelectMany(from => graph.LinksOf(from).Select(link => spelling[link]).Select(to => new GraphEdge(from, to)
		{
			Label = settings.EdgeLabels.TryGetValue($"{from}>{to}", out var given) ? Inline(given)
				: graph.EdgeText(from, to, "label") is { Length: > 0 } written ? MarkupText.Plain(written) : null,
			Line = graph.EdgeText(from, to, "line") is { } line && Names<GraphLine>().TryGetValue(line.ToLowerInvariant(), out var style) ? style : GraphLine.Arrow,
		}));

		var drawn = new Graph([.. nodes], [.. edges])
		{
			Direction = settings.Direction ?? GraphDirection.Down,
			Start = [.. settings.Start.Where(spelling.ContainsKey).Select(start => spelling[start])],
		};
		return Finish(parser, drawn, settings.Width, theme: settings.Theme, name: settings.Name);
	}

	/// <summary>A Mermaid flowchart's links as the JSON graph: each node's links, with an edge's label and line as its fields.</summary>
	private static string MermaidGraph(MermaidFlowchart.Chart chart)
	{
		var graph = new JsonObject();
		foreach (var node in chart.Nodes) graph[node.Id] = new JsonObject();
		foreach (var edge in chart.Edges)
		{
			var fields = new JsonObject();
			if (edge.Label is not null) fields["label"] = edge.Label;
			if (edge.Line != GraphLine.Arrow) fields["line"] = edge.Line.ToString().ToLowerInvariant();
			graph[edge.From]!.AsObject()[edge.To] = fields;
		}

		return graph.ToJsonString();
	}

	/// <summary>
	/// <c>mermaid_json(&lt;text&gt;[, &lt;part&gt;])</c> — a Mermaid flowchart as JSON: the graph the graph functions take
	/// (<c>graph</c>, the default: each node's links, an edge's label and line as its fields), the node <c>labels</c>,
	/// the node <c>shapes</c>, or the <c>direction</c> its header names.
	/// </summary>
	[SharpFunction(Name = "mermaid_json", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["text", "part"])]
	public ValueTask<CallState> MermaidJson(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var part = Arg(args, 1).ToPlainText().Trim().ToLowerInvariant();
		if (part is not ("" or "graph" or "labels" or "shapes" or "direction")) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidArgument));

		return ValueTask.FromResult(MermaidFlowchart.Parse(Arg(args, 0).ToPlainText()) switch
		{
			MermaidFlowchart.Chart chart => new CallState(part switch
			{
				"labels" => new JsonObject(chart.Nodes.Where(node => node.Label is not null).Select(node => KeyValuePair.Create(node.Id, (JsonNode?)node.Label))).ToJsonString(),
				"shapes" => new JsonObject(chart.Nodes.Select(node => KeyValuePair.Create(node.Id, (JsonNode?)node.Shape.ToString().ToLowerInvariant()))).ToJsonString(),
				"direction" => chart.Direction.ToString().ToLowerInvariant(),
				_ => MermaidGraph(chart),
			}),
			Error<string> error => new CallState(error.Value),
		});
	}

	private static OptionSchema<Laid<Video>> VideoSchema { get; } = Named(OptionSchema<Laid<Video>>.Empty)
		.Width((laid, width) => laid with { Width = width })
		.Text("caption", (laid, caption) => laid with { Block = laid.Block with { Caption = caption.Length == 0 ? null : caption } })
		.Text("poster", (laid, poster) => laid with { Block = laid.Block with { Poster = poster.ToPlainText().Trim() is { Length: > 0 } address ? address : null } });

	/// <summary>
	/// <c>video(&lt;address&gt;[, &lt;options&gt;])</c> — a clip with controls in the portal, never playing by itself; its
	/// caption and address everywhere else, and its caption for a screen reader. A host <c>image_hosts</c> refuses is
	/// written as words, as image() writes one.
	/// </summary>
	[SharpFunction(Name = "video", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob, SendImage], ParameterNames = ["address", "options"])]
	public ValueTask<CallState> Video(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var address = Arg(args, 0).ToPlainText().Trim();
		if (address.Length == 0 || address.Any(char.IsControl)) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidArgument));

		return ValueTask.FromResult(VideoSchema.Apply(Arg(args, 1), new Laid<Video>(new Video(address), MarkupText.Empty, DefaultBorder(), LayoutThemeService.Read)) switch
		{
			Laid<Video> laid when !ImageAllowed(address) => new CallState(laid.Block.Caption is { Length: > 0 } caption
				? MarkupText.Concat(caption, MarkupText.Plain($": {address}"))
				: MarkupText.Plain(address)),
			Laid<Video> laid => Finish(parser, laid.Block with { Poster = laid.Block.Poster is { } poster && ImageAllowed(poster) ? poster : null }, laid.Width, name: laid.Name),
			Error<string> error => new CallState(error.Value),
		});
	}

	private static OptionSchema<Laid<Areas>> AreasSchema { get; } = InnerBorder(Named(OptionSchema<Laid<Areas>>.Empty))
		.Width((laid, width) => laid with { Width = width })
		.Int("gap", 0, LayoutOptionGroups.MaxGap, (laid, gap) => laid with { Block = laid.Block with { Gap = gap } })
		.Flag("joined", (laid, joined) => laid with { Block = laid.Block with { Joined = joined } });

	/// <summary>
	/// <c>areas(&lt;options&gt;, &lt;template&gt;, &lt;name1&gt;, &lt;block1&gt;[, ... &lt;nameN&gt;, &lt;blockN&gt;])</c> — blocks
	/// in the named regions of a template, rows split by <c>|</c> and regions by spaces; a name repeated spans those
	/// cells. A CSS grid in the portal, rows and columns in a terminal, the regions one under another in template order
	/// when too narrow and for a screen reader.
	/// </summary>
	[SharpFunction(Name = "areas", MinArgs = 4, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["options", "template", "name", "block..."])]
	public ValueTask<CallState> Areas(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		if (AreaTemplate(Arg(args, 1).ToPlainText()) is not { } template) return ValueTask.FromResult(new CallState("#-1 INVALID AREA TEMPLATE"));

		var rest = Rest(args, 2).ToArray();
		if (rest.Length % 2 != 0) return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidArgument));

		var names = template.SelectMany(row => row).ToHashSet(StringComparer.Ordinal);
		var regions = ImmutableArray.CreateBuilder<AreaItem>();
		for (var i = 0; i < rest.Length; i += 2)
		{
			var name = rest[i].ToPlainText().Trim();
			if (!names.Contains(name)) return ValueTask.FromResult(new CallState("#-1 NO SUCH AREA"));
			if (regions.Any(region => region.Name == name)) return ValueTask.FromResult(new CallState("#-1 DUPLICATE AREA"));
			regions.Add(new AreaItem(name, Body(rest[i + 1])));
		}

		return ValueTask.FromResult(Laidout(parser, AreasSchema, Arg(args, 0), new Areas(template, regions.ToImmutable())));
	}

	/// <summary>A template's rows of region names, or null when its rows differ in length or a region is not a rectangle.</summary>
	private static ImmutableArray<ImmutableArray<string>>? AreaTemplate(string text)
	{
		ImmutableArray<ImmutableArray<string>> rows =
			[.. text.Split('|').Select(row => row.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToImmutableArray())];
		if (rows.Length == 0 || rows[0].Length == 0 || rows.Any(row => row.Length != rows[0].Length)) return null;
		if (rows.SelectMany(row => row).Any(name => !MarkupString.Layout.Styled.IsName(name))) return null;

		foreach (var name in rows.SelectMany(row => row).Distinct())
		{
			var cells = rows.SelectMany((row, r) => row.Select((cell, c) => (cell, r, c))).Where(cell => cell.cell == name).ToList();
			var (top, bottom) = (cells.Min(cell => cell.r), cells.Max(cell => cell.r));
			var (left, right) = (cells.Min(cell => cell.c), cells.Max(cell => cell.c));
			if (cells.Count != (bottom - top + 1) * (right - left + 1)) return null;
		}

		return rows;
	}
}
