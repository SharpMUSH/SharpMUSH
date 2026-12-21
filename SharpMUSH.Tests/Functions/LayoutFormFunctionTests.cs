using MarkupString.Layout;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// The web page forms: <c>card()</c>, <c>stat()</c>, <c>steps()</c>, <c>timeline()</c>, <c>ltimeline()</c>,
/// <c>crumbs()</c>, <c>lcrumbs()</c>, <c>pager()</c>, <c>tabs()</c> and <c>ltabs()</c>. Each is a web element in the
/// portal, box art or a line on telnet, and words alone for a screen reader.
/// </summary>
public class LayoutFormFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;

	private async Task<MString> Eval(string code) =>
		await FunctionParser.EvaluateAsync(MarkupText.Plain(code));

	private static string Lines(params string[] lines) => string.Join("\n", lines);

	private static string Drawn(MString text, int width = 40) =>
		string.Join("\n", BlockLayout.Relayout(text, width, LayoutContext.Default).ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	private static string Ascii(MString text, int width = 40) =>
		string.Join("\n", BlockLayout.Relayout(text, width, new LayoutContext { AsciiOnly = true, Fold = AsciiFold.Default }).ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	private static string Heard(MString text, int width = 40) =>
		string.Join("\n", BlockLayout.Relayout(text, width, new LayoutContext { Linear = true }).ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	[Test]
	public async Task Card_IsABoxWithTitleAndFooter()
	{
		var card = await Eval("card(A blade of House Venn.,Raya,Seen today,{{\"border\":\"ascii\",\"width\":30}})");

		await Assert.That(Drawn(card)).IsEqualTo(Lines(
			"+----------< Raya >----------+",
			"| A blade of House Venn.     |",
			"+----------------------------+",
			"| Seen today                 |",
			"+----------------------------+"));
		await Assert.That(Heard(card)).IsEqualTo(Lines("Raya", "A blade of House Venn.", "Seen today"));
		await Assert.That(card.Render(MarkupFormat.Html)).Contains("<section class=\"ms-card\"><div class=\"ms-card-inner\"><div class=\"ms-card-title\">Raya</div>");
	}

	[Test]
	public async Task Card_BackgroundIsATintOfATone()
	{
		var card = await Eval("card(Hi,,,{{\"background\":\"success\"}})");
		var html = card.Render(MarkupFormat.Html);

		await Assert.That(html).Contains("tone-success tone-tint");
		await Assert.That(html).Contains("<section class=\"ms-card ms-card-tinted\">");

		var telnet = ToneMarkup.ForTelnet(BlockLayout.Relayout(card, 20, LayoutContext.Default), null).Render(MarkupFormat.Ansi);
		await Assert.That(telnet).Contains("\u001b[48;");
		await Assert.That(telnet).DoesNotContain("span");
	}

	[Test]
	public async Task Card_PictureLiesBehindItInThePortalOnly()
	{
		var card = await Eval("card(The tide is in.,Harbour,,{{\"picture\":\"https://example.test/coast.png\",\"border\":\"ascii\",\"width\":30}})");

		await Assert.That(card.Render(MarkupFormat.Html)).Contains("<img class=\"ms-backdrop\" src=\"https://example.test/coast.png\" alt=\"\" aria-hidden=\"true\">");
		await Assert.That(Drawn(card)).IsEqualTo(Lines(
			"+---------< Harbour >--------+",
			"| The tide is in.            |",
			"+----------------------------+"));
		await Assert.That(Heard(card)).IsEqualTo(Lines("Harbour", "The tide is in."));
	}

	[Test]
	public async Task Card_LeavesOutAPictureItMayNotShow()
		=> await Assert.That((await Eval("card(Hi,,,{{\"picture\":\"javascript:alert(1)\"}})")).Render(MarkupFormat.Html)).DoesNotContain("ms-backdrop");

	[Test]
	public async Task Box_TakesABackgroundAndAPicture()
	{
		var box = await Eval("box(Hi,Harbour,20,{{\"background\":\"success\",\"picture\":\"https://example.test/coast.png\"}})");
		var html = box.Render(MarkupFormat.Html);

		await Assert.That(html).Contains("ms-box-tinted");
		await Assert.That(html).Contains("ms-backdropped");
		await Assert.That((await Eval("box(Hi,,,{{\"background\":\"sparkly\"}})")).ToPlainText()).IsEqualTo("#-1 UNKNOWN TONE");
	}

	[Test]
	public async Task Gallery_IsPicturesWithTheirCaptions()
	{
		var gallery = await Eval("gallery(,image(https://example.test/wren.png,Wren at the lamp)Wren,image(https://example.test/tam.png,Tam on the pier) Tam)");

		await Assert.That(Drawn(gallery)).IsEqualTo(Lines("[Wren at the lamp]", "Wren", "[Tam on the pier]", "Tam"));
		await Assert.That(Heard(gallery)).IsEqualTo(Lines("Wren", "Image: Wren at the lamp", "Tam", "Image: Tam on the pier"));
		await Assert.That(gallery.Render(MarkupFormat.Html)).Contains("<img class=\"ms-gallery-image\" src=\"https://example.test/tam.png\" alt=\"Tam on the pier\" loading=\"lazy\">");
	}

	[Test]
	[Arguments("gallery(,Just words)", "#-1 GALLERY ITEMS MUST HOLD A PICTURE")]
	[Arguments("gallery(,figure(,A cat,=^.^=)Cat)", "#-1 GALLERY ITEMS MUST HOLD A PICTURE")]
	[Arguments("gallery({{\"tile\":2}},image(a.png,A))", "#-1 LAYOUT OPTION TILE: ARGUMENT OUT OF RANGE")]
	public async Task Gallery_RefusesWhatItCannotDraw(string code, string error)
		=> await Assert.That((await Eval(code)).ToPlainText()).StartsWith(error);

	[Test]
	[Arguments("card(Hi,,,{{\"background\":\"sparkly\"}})", "#-1 UNKNOWN TONE")]
	[Arguments("card(Hi,,,{{\"kind\":\"info\"}})", "#-1 UNKNOWN LAYOUT OPTION KIND")]
	[Arguments("stat(42,Online,up 3,sparkly)", "#-1 UNKNOWN TONE")]
	[Arguments("steps(5,Name Concept Stats)", "#-1 NO SUCH STEP")]
	[Arguments("steps(Gear,Name Concept Stats)", "#-1 NO SUCH STEP")]
	[Arguments("steps(Gear,A||B,|)", "#-1 NO SUCH STEP")]
	[Arguments("timeline({{}},Dec 1,Joined,Dec 4)", "#-1 FUNCTION (TIMELINE) EXPECTS AN EVEN NUMBER OF ARGUMENTS")]
	[Arguments("ltimeline({{}},Dec1 Joined Dec4)", "#-1 LIST MUST HOLD PAIRS")]
	[Arguments("ltimeline({{\"layout\":\"diagonal\"}},Dec1 Joined)", "#-1 LAYOUT OPTION LAYOUT: INVALID ARGUMENT")]
	[Arguments("pager(8,7)", "#-1 ARGUMENT OUT OF RANGE")]
	[Arguments("pager(x,7)", "#-1 ARGUMENT OUT OF RANGE")]
	[Arguments("ltabs({{}},Stats Gear,Str)", "#-1 NUMBER OF WORDS MUST BE EQUAL")]
	[Arguments("tabs({{\"selected\":3}},Stats,Str 3,Gear,Sword)", "#-1 LAYOUT OPTION SELECTED: ARGUMENT OUT OF RANGE")]
	public async Task EachFormRefusesWhatItCannotDraw(string code, string error)
		=> await Assert.That((await Eval(code)).ToPlainText()).StartsWith(error);

	[Test]
	public async Task Stat_IsAValueOverItsLabel()
	{
		var stat = await Eval("stat(42,Players online,up 3,success)");

		await Assert.That(Drawn(stat, 14)).IsEqualTo(Lines("      42", "Players online", "     up 3"));
		await Assert.That(Heard(stat)).IsEqualTo("Players online: 42, up 3");
		await Assert.That(stat.Render(MarkupFormat.Html)).Contains("<div class=\"ms-stat\"><div class=\"ms-stat-value\">");
	}

	[Test]
	public async Task Steps_MarkStagesDoneUnderWayAndToCome()
	{
		var steps = await Eval("steps(Concept,Name Concept Stats)");

		await Assert.That(Drawn(steps)).IsEqualTo("✓ Name ─ ● Concept ─ ○ Stats");
		await Assert.That(Ascii(steps)).IsEqualTo("[x] Name - [>] Concept - [ ] Stats");
		await Assert.That(Drawn(steps, 24)).IsEqualTo("Step 2 of 3: Concept");
		await Assert.That(Heard(steps)).IsEqualTo("Step 2 of 3: Concept. Done: Name.");
		await Assert.That(Drawn(await Eval("steps(2,Name|Concept|Stats,|,{{\"vertical\":true}})"))).IsEqualTo(Lines("✓ Name", "● Concept", "○ Stats"));
	}

	[Test]
	public async Task Timeline_IsOneLineAnEntry()
	{
		var timeline = await Eval("timeline({{}},Dec 1,Raya joins House Venn,Dec 12,The duel%rat dawn,Jan 3,Exile)");

		await Assert.That(Drawn(timeline)).IsEqualTo(Lines(
			"Dec 1  ● Raya joins House Venn",
			"Dec 12 ● The duel",
			"       │ at dawn",
			"Jan 3  ● Exile"));
		await Assert.That(Ascii(timeline)).IsEqualTo(Lines(
			"Dec 1  o Raya joins House Venn",
			"Dec 12 o The duel",
			"       | at dawn",
			"Jan 3  o Exile"));
		await Assert.That(Heard(timeline)).IsEqualTo(Lines("Dec 1: Raya joins House Venn", "Dec 12: The duel", "at dawn", "Jan 3: Exile"));
	}

	[Test]
	public async Task LTimeline_TakesOneAlternatingList()
		=> await Assert.That(Drawn(await Eval("ltimeline({{\"dates\":\"above\",\"layout\":\"spaced\"}},Dec 1|Joined|Dec 4|The duel,|)"))).IsEqualTo(Lines(
			"Dec 1",
			"● Joined",
			"│",
			"Dec 4",
			"● The duel"));

	[Test]
	public async Task Crumbs_AreThePathToThePage()
	{
		var crumbs = await Eval("crumbs(Wiki,Rules,Combat)");

		await Assert.That(Drawn(crumbs)).IsEqualTo("Wiki › Rules › Combat");
		await Assert.That(Ascii(crumbs)).IsEqualTo("Wiki > Rules > Combat");
		await Assert.That(Heard(crumbs)).IsEqualTo("Wiki, Rules, Combat, current page");
		await Assert.That(Drawn(await Eval("lcrumbs(Wiki|Rules|Combat|Grappling,|)"), 24)).IsEqualTo("Wiki › … › Grappling");
	}

	[Test]
	public async Task Pager_PutsTheCountBetweenTheLinksTheSoftcodeWrote()
	{
		var pager = await Eval("pager(3,7,< Previous,Next >)");

		await Assert.That(Drawn(pager)).IsEqualTo("< Previous  Page 3 of 7  Next >");
		await Assert.That(Heard(pager)).IsEqualTo(Lines("Page 3 of 7", "< Previous", "Next >"));
		await Assert.That((await Eval("pager(1,7,,Next,|)")).ToPlainText()).IsEqualTo("|Page 1 of 7|Next");
	}

	[Test]
	public async Task Tabs_StackEveryPaneOrSendOtherwise()
	{
		var stacked = await Eval("tabs({{\"border\":\"ascii\"}},Stats,Str 3,Gear,Sword)");
		var other = await Eval("tabs({{\"selected\":2}},Stats,Str 3,Gear,Sword,Type +sheet/gear for your gear.)");

		await Assert.That(Drawn(stacked, 20)).IsEqualTo(Lines("------< Stats >-----", "Str 3", "------< Gear >------", "Sword"));
		await Assert.That(Drawn(other)).IsEqualTo("Type +sheet/gear for your gear.");
		var html = other.Render(MarkupFormat.Html);
		await Assert.That(html).Contains("class=\"ms-tab-input\"");
		await Assert.That(html).DoesNotContain("Type +sheet/gear");
		await Assert.That(Drawn(await Eval("ltabs({{}},Stats|Gear,Str 3|Sword,|,See +sheet.)"))).IsEqualTo("See +sheet.");
	}
}
