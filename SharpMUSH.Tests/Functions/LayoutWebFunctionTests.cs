using MarkupString.Layout;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// <c>when()</c>, <c>tip()</c>, <c>copy()</c>, <c>chart()</c>, <c>graph()</c>, <c>mermaid_json()</c>, <c>video()</c>,
/// <c>areas()</c>, and the <c>class</c>, <c>id</c>, <c>wrap</c>, <c>layout</c>, <c>sort</c> and <c>filter</c> options.
/// </summary>
public class LayoutWebFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;

	private async Task<MString> Eval(string code) =>
		await FunctionParser.EvaluateAsync(MarkupText.Plain(code));

	private static string Lines(params string[] lines) => string.Join("\n", lines);

	private static string TrimLines(MString text) =>
		string.Join("\n", text.ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	/// <summary>Christmas Eve 2026, 20:00 in Chicago: 2026-12-25T02:00:00Z.</summary>
	private const long ChristmasEve = 1798164000;

	[Test]
	public async Task When_WritesTheMomentInItsZone()
	{
		await Assert.That((await Eval($"when({ChristmasEve},America/Chicago)")).ToPlainText()).IsEqualTo("Thu 24 Dec 2026 20:00 UTC-6");
		await Assert.That((await Eval($"when({ChristmasEve},+00:00,date)")).ToPlainText()).IsEqualTo("Fri 25 Dec 2026");
		await Assert.That((await Eval($"when({ChristmasEve}000,UTC,time)")).ToPlainText()).IsEqualTo("02:00 UTC");
		// Twelve digits or more is milliseconds, as JavaScript and Discord write them; fewer is seconds.
		await Assert.That((await Eval("when(100000000000,UTC,time)")).ToPlainText()).IsEqualTo("09:46 UTC");
		await Assert.That((await Eval("when(99999999999,UTC,date)")).ToPlainText()).IsEqualTo("Wed 16 Nov 5138");
	}

	[Test]
	public async Task When_ReadsAZoneAsTimefmtDoes()
	{
		await Assert.That((await Eval($"when({ChristmasEve},-6,time)")).ToPlainText()).IsEqualTo("20:00 UTC-6");
		await Assert.That((await Eval($"when({ChristmasEve},5.5,time)")).ToPlainText()).IsEqualTo("07:30 UTC+5:30");
		await Assert.That((await Eval($"when({ChristmasEve},local,time)")).ToPlainText()).IsNotEqualTo("#-1 INVALID TIME ZONE");
		var holder = TestIsolationHelpers.GenerateUniqueName("TzHolder");
		await Assert.That((await Eval($"[setq(0,create({holder}))][attrib_set(%q0/TZ,Asia/Tokyo)][when({ChristmasEve},%q0,time)]")).ToPlainText())
			.IsEqualTo("11:00 UTC+9");
	}

	[Test]
	public async Task When_ReadsADateInItsZone()
	{
		await Assert.That((await Eval("when(2026-12-24 20:00,America/Chicago,,iso)")).ToPlainText()).IsEqualTo("2026-12-24T20:00:00-06:00");
		await Assert.That((await Eval("when(2026-12-25T02:00:00Z,America/Chicago,,$H:$M)")).ToPlainText()).IsEqualTo("20:00");
	}

	[Test]
	public async Task When_RefusesWhatItCannotRead()
	{
		await Assert.That((await Eval("when(1,Mars/Olympus)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME ZONE");
		await Assert.That((await Eval("when(soon)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME");
		// Near the ends of the calendar a time in a zone, or a count of seconds, can name no moment at all.
		await Assert.That((await Eval("when(0001-01-01T00:00:00,+05:00)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME");
		await Assert.That((await Eval("when(9223372036854775807)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME");
		await Assert.That((await Eval("when(99999999999999999999.5)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME");
		await Assert.That((await Eval("when(1,UTC,,$Q)")).ToPlainText()).StartsWith("#-1 INVALID TIME FORMAT");
		await Assert.That((await Eval("when(1,UTC,sometime)")).ToPlainText()).IsEqualTo("#-1 INVALID TIME STYLE");
	}

	[Test]
	public async Task When_IsATimeElementOnAPage()
	{
		var html = (await Eval($"when({ChristmasEve},America/Chicago,countdown,,due in)")).Render(MarkupFormat.Html);
		await Assert.That(html).Contains("<time class=\"ms-time\" datetime=\"2026-12-25T02:00:00Z\" data-style=\"countdown\" data-zone=\"America/Chicago\"");
		await Assert.That(html).Contains("data-ahead=\"due in\"");
	}

	[Test]
	public async Task Areas_JoinedIsOneBoxWithSharedEdges()
	{
		var lines = (await Eval("areas({{\"width\":30,\"border\":\"single\",\"joined\":true}},head head|left right,head,Raya,left,Str 15,right,Fighter 3)")).ToPlainText().Split('\n');
		await Assert.That(lines).IsEquivalentTo(new[]
		{
			"┌────────────────────────────┐",
			"│ Raya                       │",
			"├──────────────┬─────────────┤",
			"│ Str 15       │ Fighter 3   │",
			"└──────────────┴─────────────┘",
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task DataTable_SetsPutRowsSideBySide()
	{
		var lines = (await Eval("datatable({{\"width\":40,\"sets\":2}},Skill|Bonus,Arcana|+5,History|+3,Insight|+1,Stealth|+6)")).ToPlainText().Split('\n');
		await Assert.That(lines[0].TrimEnd()).IsEqualTo("Skill      Bonus      Skill      Bonus");
		await Assert.That(lines.Length).IsEqualTo(4);
		await Assert.That((await Eval("datatable({{\"sets\":9}},A,b)")).ToPlainText()).StartsWith("#-1");
	}

	[Test]
	public async Task Tip_AndCopy_AreWordsInATerminal()
	{
		await Assert.That((await Eval("tip(AC,Armour Class)")).ToPlainText()).IsEqualTo("AC (Armour Class)");
		await Assert.That((await Eval("copy(+join 7f3a)")).ToPlainText()).IsEqualTo("+join 7f3a");
		await Assert.That((await Eval("copy(+join 7f3a)")).Render(MarkupFormat.Html)).Contains("class=\"ms-copy-button\"");
		await Assert.That((await Eval("tip(AC,ansi(h,Armour) Class)")).Render(MarkupFormat.Html)).Contains("class=\"ms-tip-note\"");
	}

	[Test]
	public async Task Chart_DrawsBarsWithLabels()
	{
		var text = TrimLines(await Eval("chart(bar,14 10,Str Dex,,{{\"width\":30,\"max\":20}})"));
		await Assert.That(text).IsEqualTo(Lines("Str ████████████████▏ 14", "Dex ███████████▌ 10"));
	}

	[Test]
	public async Task Chart_RefusesWhatIsNotANumber()
	{
		await Assert.That((await Eval("chart(pie,1 2)")).ToPlainText()).IsEqualTo("#-1 UNKNOWN CHART KIND");
		await Assert.That((await Eval("chart(spark,1 two)")).ToPlainText()).IsEqualTo("#-1 ARGUMENTS MUST BE NUMBERS");
	}

	[Test]
	public async Task Graph_ReadsJsonAndMermaidAlike()
	{
		var json = TrimLines(await Eval("graph({{\"width\":60,\"labels\":{\"W\":\"Whirl\"}}},json(object,W,json(array,json(string,D),json(string,R))))"));
		var mermaid = TrimLines(await Eval("graph({{\"width\":60,\"syntax\":\"mermaid\"}},flowchart TD; W\\[Whirl\\]-->D; W-->R)"));
		await Assert.That(mermaid).IsEqualTo(json);
		await Assert.That(json).Contains("Whirl");
	}

	[Test]
	public async Task MermaidJson_IsTheGraphTheGraphFunctionsTake()
	{
		await Assert.That((await Eval("mermaid_json(graph LR;A-->|needs|B;B-.->C)")).ToPlainText())
			.IsEqualTo("{\"A\":{\"B\":{\"label\":\"needs\"}},\"B\":{\"C\":{\"line\":\"dotted\"}},\"C\":{}}");
		await Assert.That((await Eval("mermaid_json(graph LR;A-->B,direction)")).ToPlainText()).IsEqualTo("right");
		await Assert.That((await Eval("json_graph_reach(mermaid_json(graph TD;A-->B;B-->C),A)")).ToPlainText()).IsEqualTo("B C");
		// A ; inside a label is the label's, not the end of the statement.
		await Assert.That((await Eval("mermaid_json(graph LR;A-->|now; later|B)")).ToPlainText())
			.IsEqualTo("{\"A\":{\"B\":{\"label\":\"now; later\"}},\"B\":{}}");
		// Only the bracket a label opened with closes it.
		await Assert.That((await Eval("json_graph_reach(mermaid_json(graph LR;A\\[use \\(x; y\\]-->B;B-->C),A)")).ToPlainText())
			.IsEqualTo("B C");
		// A quote inside a label that does not start its text is text.
		await Assert.That((await Eval("json_graph_reach(mermaid_json(graph LR;A\\[5\" screen; tall\\]-->B;B-->C),A)")).ToPlainText())
			.IsEqualTo("B C");
		await Assert.That((await Eval("json_graph_reach(mermaid_json(graph LR;A\\[use \\(\"x; y\\]-->B;B-->C),A)")).ToPlainText())
			.IsEqualTo("B C");
	}

	[Test]
	public async Task Graph_NamesIgnoreCaseAsTheGraphFunctionsDo()
	{
		// A link spelled differently from its node is still drawn to it; Mermaid ids that differ only by case are refused.
		var drawn = (await Eval("graph({{\"width\":60}},json(object,Alpha,json(array,json(string,beta)),Beta,json(array)))")).ToPlainText();
		await Assert.That(drawn).Contains("▼");
		await Assert.That((await Eval("mermaid_json(graph TD;A-->a)")).ToPlainText()).IsEqualTo("#-1 MERMAID: UNSUPPORTED AT LINE 1");
	}

	[Test]
	public async Task MermaidJson_RefusesWhatItDoesNotRead()
	{
		await Assert.That((await Eval("mermaid_json(graph TD;A-->B;click A call x)")).ToPlainText()).IsEqualTo("#-1 MERMAID: UNSUPPORTED AT LINE 1");
		await Assert.That((await Eval("mermaid_json(graph TD%rA-->B%rsubgraph one)")).ToPlainText()).IsEqualTo("#-1 MERMAID: UNSUPPORTED AT LINE 3");
		await Assert.That((await Eval("mermaid_json(sequenceDiagram)")).ToPlainText()).IsEqualTo("#-1 MERMAID: UNSUPPORTED AT LINE 1");
	}

	[Test]
	public async Task Areas_PlacesBlocksInTheirRegions()
	{
		var text = TrimLines(await Eval("areas({{\"width\":40}},head head|side main,head,Title,side,Left,main,Right)"));
		await Assert.That(text).IsEqualTo("Title\nLeft" + new string(' ', 17) + "Right");
		await Assert.That((await Eval("areas(,a b|c,a,x)")).ToPlainText()).IsEqualTo("#-1 INVALID AREA TEMPLATE");
		await Assert.That((await Eval("areas(,a b,c,x)")).ToPlainText()).IsEqualTo("#-1 NO SUCH AREA");
		await Assert.That((await Eval("areas(,a b|b a,a,x)")).ToPlainText()).IsEqualTo("#-1 INVALID AREA TEMPLATE");
	}

	[Test]
	public async Task GridTemplate_FillsRegionsInOrder()
	{
		await Assert.That(TrimLines(await Eval("grid(Title|Left|Right,|,{{\"template\":\"head head|side main\",\"width\":40}})")))
			.IsEqualTo(TrimLines(await Eval("areas({{\"width\":40}},head head|side main,head,Title,side,Left,main,Right)")));
		await Assert.That((await Eval("grid(a|b|c,|,{{\"template\":\"x y\"}})")).ToPlainText()).IsEqualTo("#-1 NO SUCH AREA");
	}

	[Test]
	public async Task ClassAndId_NameTheElementOnAPage()
	{
		var html = (await Eval("card(Body,Title,,{{\"class\":\"sheet wide\",\"id\":\"abilities\"}})")).Render(MarkupFormat.Html);
		await Assert.That(html).Contains("id=\"ms-id-abilities\"");
		await Assert.That(html).Contains("ms-c-sheet ms-c-wide");
		await Assert.That((await Eval("card(Body,Title,,{{\"class\":\"<b>\"}})")).ToPlainText()).StartsWith("#-1");
		await Assert.That(TrimLines(await Eval("box(Hi,,10,{{\"class\":\"x\"}})"))).IsEqualTo(TrimLines(await Eval("box(Hi,,10)")));
	}

	[Test]
	public async Task ClassAndId_ReachThePiecesThatTakeNoOtherOptions()
	{
		foreach (var call in new[]
		{
			"stat(16,Armour Class,chain mail,,{{\"class\":\"tile\",\"id\":\"ac\"}})",
			"callout(tip,Body,Title,{{\"class\":\"tile\",\"id\":\"ac\"}})",
			"lcrumbs(Home|Guild|Ledger,|,{{\"class\":\"tile\",\"id\":\"ac\"}})",
			"pager(2,5,Back,Next,,{{\"class\":\"tile\",\"id\":\"ac\"}})",
			"figure(,A map,\\[map\\],,,,{{\"class\":\"tile\",\"id\":\"ac\"}})",
		})
		{
			var html = (await Eval(call)).Render(MarkupFormat.Html);
			await Assert.That(html).Contains("ms-c-tile");
			await Assert.That(html).Contains("id=\"ms-id-ac\"");
		}
		await Assert.That(TrimLines(await Eval("stat(16,AC,,,{{\"width\":20}})"))).IsEqualTo(Lines("         16", "         AC"));
		await Assert.That((await Eval("stat(16,AC,,,{{\"nope\":1}})")).ToPlainText()).StartsWith("#-1");
	}

	[Test]
	public async Task Pager_AnEmptyDelimiterBeforeOptionsStillDraws()
	{
		await Assert.That((await Eval("pager(2,5,Back,Next,|)")).ToPlainText()).IsEqualTo("Back|Page 2 of 5|Next");
		await Assert.That(TrimLines(await Eval("pager(2,5,Back,Next,,{{\"width\":40}})"))).IsEqualTo(TrimLines(await Eval("pager(2,5,Back,Next)")));
	}

	[Test]
	public async Task Image_TakesAClassAndId()
	{
		var html = (await Eval("image(https://example.test/grass.png,~,16,16,,{{\"class\":\"tile grass\",\"id\":\"here\"}})")).Render(MarkupFormat.Html);
		await Assert.That(html).Contains("class=\"ms-image ms-c-tile ms-c-grass\"");
		await Assert.That(html).Contains("id=\"ms-id-here\"");
		await Assert.That((await Eval("image(https://example.test/grass.png,~,,,,{{\"class\":\"<b>\"}})")).ToPlainText()).IsEqualTo("#-1 INVALID ARGUMENT");
	}

	[Test]
	public async Task ListGallery_IsGalleryFromOneList()
	{
		await Assert.That((await Eval("lgallery(,[image(https://example.test/wren.png,Wren at the lamp)]Wren|[image(https://example.test/tam.png,Tam on the pier)]Tam,|)")).ToPlainText())
			.IsEqualTo((await Eval("gallery(,image(https://example.test/wren.png,Wren at the lamp)Wren,image(https://example.test/tam.png,Tam on the pier)Tam)")).ToPlainText());
		await Assert.That((await Eval("lgallery(,Just words)")).ToPlainText()).IsEqualTo("#-1 GALLERY ITEMS MUST HOLD A PICTURE");
		await Assert.That((await Eval("lgallery(,)")).ToPlainText()).IsEqualTo("");
	}

	[Test]
	public async Task Pieces_ComposeInsideEachOther()
	{
		var moment = (await Eval($"when({ChristmasEve},UTC,date)")).ToPlainText();
		var timeline = await Eval($"timeline(,when({ChristmasEve},UTC,date),Feast)");
		await Assert.That(timeline.ToPlainText()).Contains(moment);
		await Assert.That(timeline.Render(MarkupFormat.Html)).Contains("<time class=\"ms-time\"");

		var fields = TrimLines(await Eval("fields({{\"width\":40}},HP,gauge(7,10))"));
		// The gauge fills what the label leaves of the line.
		await Assert.That(fields).IsEqualTo("HP: [█████████████████████░░░░░░░░░] 70%");
	}

	[Test]
	public async Task DataTable_SortAndFilter_ArePageControls()
	{
		var html = (await Eval("datatable({{\"sort\":\"2-\",\"filter\":true}},Name|Level,Ash|3,Birch|9)")).Render(MarkupFormat.Html);
		await Assert.That(html).Contains("class=\"ms-filter\"");
		await Assert.That(html).Contains("aria-sort=\"descending\"");
		await Assert.That(html.IndexOf("Birch", StringComparison.Ordinal)).IsLessThan(html.IndexOf("Ash", StringComparison.Ordinal));
		await Assert.That((await Eval("datatable({{\"sort\":\"3\"}},Name|Level,Ash|3)")).ToPlainText()).StartsWith("#-1");
	}

	[Test]
	public async Task Video_IsItsCaptionAndAddressInATerminal()
	{
		await Assert.That((await Eval("video(https://example.com/a.mp4,{{\"caption\":\"Trailer\"}})")).ToPlainText()).Contains("https://example.com/a.mp4");
	}
}
