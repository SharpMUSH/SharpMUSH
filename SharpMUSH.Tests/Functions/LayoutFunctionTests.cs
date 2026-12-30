using MarkupString.Layout;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// <c>box()</c>, <c>rule()</c>, <c>flex()</c>, <c>item()</c> and <c>figure()</c> return the box art a
/// terminal shows, with the layout it was drawn from riding on it for the portal.
/// </summary>
public class LayoutFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;

	private async Task<MString> Eval(string code) =>
		await FunctionParser.EvaluateAsync(MarkupText.Plain(code));

	private static string Lines(params string[] lines) => string.Join("\n", lines);

	private static string TrimLines(MString text) =>
		string.Join("\n", text.ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	[Test]
	public async Task Box_DrawsAMushFingerBox()
	{
		var result = await Eval("box(flex({{\"sep\":\" | \"}},item(Sex: Male%rSpecies: Human,35),item(Job: Dark Warrior%rOnline: 1h,36))%r[rule(Quote)]%rHooooo?,Mannaz Byron,78,{{\"open\":\"<< \",\"close\":\" >>\"}})");

		await Assert.That(result.ToPlainText()).IsEqualTo(Lines(
			"+=============================<< Mannaz Byron >>=============================+",
			"| Sex: Male                           | Job: Dark Warrior                    |",
			"| Species: Human                      | Online: 1h                           |",
			"+=================================<< Quote >>================================+",
			"| Hooooo?                                                                    |",
			"+============================================================================+"));
	}

	/// <summary>The portal draws the same layout as page structure, not as box art.</summary>
	[Test]
	public async Task Box_IsACardInTheBrowser()
	{
		var html = (await Eval("box(flex({{\"sep\":\" | \"}},item(Left,20),item(Right,20))%r[rule(Quote)]%rHooooo?,Title,50)")).Render(MarkupFormat.Html);

		await Assert.That(html).StartsWith("<div class=\"ms-layout\" style=\"max-width:50ch\"><fieldset class=\"ms-box ms-border-mush\"><legend class=\"ms-box-title\">Title</legend>");
		await Assert.That(html).Contains("<div class=\"ms-flex ms-divided\"");
		await Assert.That(html).Contains("<div class=\"ms-divider ms-border-mush\" role=\"separator\"><span class=\"ms-rule-title\">Quote</span></div>");
		await Assert.That(html).DoesNotContain("+===");
	}

	/// <summary>A box given a width keeps it inside a wider box, and fits a narrower one; with none it fills the box.</summary>
	[Test]
	public async Task Box_InABox_TakesTheWidthOfTheBoxAroundIt()
	{
		await Assert.That(TrimLines(await Eval("box(box(Hi,,12,{{\"border\":\"ascii\"}}),,30,{{\"border\":\"ascii\"}})"))).IsEqualTo(Lines(
			"+----------------------------+",
			"| +----------+               |",
			"| | Hi       |               |",
			"| +----------+               |",
			"+----------------------------+"));
		await Assert.That(TrimLines(await Eval("box(box(Hi,,40,{{\"border\":\"ascii\"}}),,20,{{\"border\":\"ascii\"}})"))).IsEqualTo(Lines(
			"+------------------+",
			"| +--------------+ |",
			"| | Hi           | |",
			"| +--------------+ |",
			"+------------------+"));
		await Assert.That(TrimLines(await Eval("box(box(Hi,,,{{\"border\":\"ascii\"}}),,20,{{\"border\":\"ascii\"}})"))).IsEqualTo(Lines(
			"+------------------+",
			"| +--------------+ |",
			"| | Hi           | |",
			"| +--------------+ |",
			"+------------------+"));
	}

	/// <summary>Boxes with widths sit side by side at those widths.</summary>
	[Test]
	public async Task Boxes_WithWidthsInAFlex_KeepThem()
		=> await Assert.That(TrimLines(await Eval("flex({{\"border\":\"ascii\"}},box(a,,12),box(b,,12))"))).StartsWith(Lines(
			"+----------+  +----------+",
			"| a        |  | b        |"));

	/// <summary>In the portal the inner box is held to its width too.</summary>
	[Test]
	public async Task Box_InABox_KeepsItsWidthInTheBrowser()
		=> await Assert.That((await Eval("box(box(Hi,,12),,30)")).Render(MarkupFormat.Html))
			.Contains("<div class=\"ms-bounded\" style=\"max-width:12ch\"><fieldset class=\"ms-box");

	[Test]
	public async Task JoinedFlex_InABox_SharesItsEdges()
	{
		await Assert.That((await Eval("box(flex({{\"join\":true}},item(a%r[rule()]%rb,8),c),,20,{{\"border\":\"single\"}})")).ToPlainText()).IsEqualTo(Lines(
			"┌────────┬─────────┐",
			"│ a      │ c       │",
			"├────────┤         │",
			"│ b      │         │",
			"└────────┴─────────┘"));
		await Assert.That((await Eval("box(flex({{\"join\":true}},a,b),,20)")).Render(MarkupFormat.Html))
			.Contains("<div class=\"ms-flex ms-joined\"");
	}

	[Test]
	public async Task JoinedFlex_OutsideABox_IsAPlainRow()
		=> await Assert.That((await Eval("flex({{\"join\":true,\"width\":20}},a,b)")).ToPlainText())
			.IsEqualTo((await Eval("flex({{\"width\":20}},a,b)")).ToPlainText());

	[Test]
	public async Task Box_TakesAPresetAndItsOwnPieces()
	{
		await Assert.That((await Eval("box(Hello there.,,30,{{\"border\":\"rounded\"}})")).ToPlainText()).IsEqualTo(Lines(
			"╭────────────────────────────╮",
			"│ Hello there.               │",
			"╰────────────────────────────╯"));
		await Assert.That((await Eval("box(x,,20,{{\"top\":\"-=\",\"corner\":\"*\"}})")).ToPlainText()).IsEqualTo(Lines(
			"*-=-=-=-=-=-=-=-=-=*",
			"| x                |",
			"*==================*"));
	}

	[Test]
	public async Task Rule_SetsItsTitleIntoTheLine()
		=> await Assert.That((await Eval("rule(Factions,40)")).ToPlainText())
			.IsEqualTo("==============< Factions >==============");

	[Test]
	public async Task Rule_TakesTitlesOnBothSides()
		=> await Assert.That((await Eval("rule(Wren [chr(183)] pose 17,40,{{\"title\":\"left\",\"titles\":\\[{\"text\":\"Scene 5\",\"side\":\"right\"}]}})")).ToPlainText())
			.IsEqualTo("=< Wren · pose 17 >=========< Scene 5 >=");

	[Test]
	public async Task Rule_LeavesOutTheHighestPriorityTitleWhenNarrow()
	{
		const string titles = "\\[{\"text\":\"A\",\"side\":\"left\",\"priority\":2},\"B\",{\"text\":\"C\",\"side\":\"right\",\"priority\":1}]";
		await Assert.That((await Eval($"rule(,30,{{{{\"titles\":{titles}}}}})")).ToPlainText()).IsEqualTo("=< A >=======< B >======< C >=");
		await Assert.That((await Eval($"rule(,18,{{{{\"titles\":{titles}}}}})")).ToPlainText()).IsEqualTo("=< A >======< C >=")
			.Because("the middle B takes its side's priority, 3, the highest");
		await Assert.That((await Eval($"rule(,12,{{{{\"titles\":{titles}}}}})")).ToPlainText()).IsEqualTo("======< C >=")
			.Because("A's own priority, 2, goes before C's 1, though a left title would otherwise stay longest");
	}

	[Test]
	public async Task Rule_KeepsATitlesColour()
	{
		var rule = await Eval("rule(,30,{{\"titles\":\\[{\"text\":\"[ansi(r,Red)]\",\"side\":\"right\"}]}})");
		await Assert.That(rule.ToPlainText()).IsEqualTo("======================< Red >=");
		await Assert.That(rule.Render(MarkupFormat.Ansi)).Contains("\u001b[31mRed");
	}

	[Test]
	public async Task Box_PutsTitlesInItsBottomEdge()
		=> await Assert.That((await Eval("box(x,,16,{{\"bottomtitles\":\\[{\"text\":\"1/3\",\"side\":\"right\"}]}})")).ToPlainText().Split('\n')[^1])
			.IsEqualTo("+======< 1/3 >=+");

	[Test]
	public async Task Flex_PutsItemsSideBySide()
		=> await Assert.That(TrimLines(await Eval("flex({{\"sep\":\" | \",\"width\":40}},item(Strength%rAgility,18),item(High%rLow,19))")))
			.IsEqualTo(Lines(
				"Strength           | High",
				"Agility            | Low"));

	[Test]
	public async Task Flex_StacksItemsThatDoNotFit()
		=> await Assert.That(TrimLines(await Eval("flex({{\"width\":20}},item(Left,15,15),item(Right,15,15))")))
			.IsEqualTo(Lines("Left", "Right"));

	[Test]
	public async Task Figure_FlowsTextBesideItsArt()
	{
		var result = await Eval("figure(https://example.com/cat.png,A cat,/|_/|%r=^.^=%r%b> <,left,The cat sits by the fire and watches the door all night long.,24)");

		await Assert.That(TrimLines(result)).IsEqualTo(Lines(
			"/|_/|  The cat sits by",
			"=^.^=  the fire and",
			" > <   watches the door",
			"all night long."));
		await Assert.That(result.Render(MarkupFormat.Html))
			.Contains("<img class=\"ms-figure-image\" src=\"https://example.com/cat.png\" alt=\"A cat\" style=\"width:5ch;max-height:3lh;");
	}

	/// <summary>
	/// A ifpicture() section of a box is laid out as the reader sees it: left out, with no line of its own, for a
	/// client that draws no pictures in the box, and a section of the box for one that does.
	/// </summary>
	[Test]
	public async Task IfPicture_IsASectionOfTheBoxOnlyForAReaderThatDrawsItsPictures()
	{
		var card = await Eval("box(Name: Ada%r[ifpicture([rule(Picture)]%r[figure(https://example.com/cat.png,A cat,=^.^=)])]%rAge: 30,,20,{{\"border\":\"ascii\"}})");

		await Assert.That(TrimLines(card)).IsEqualTo(Lines(
			"+------------------+",
			"| Name: Ada        |",
			"| Age: 30          |",
			"+------------------+"));

		var drawn = BlockLayout.Relayout(card, 20, new LayoutContext { Pictures = (_, _) => new PictureCells(5, 1) });
		await Assert.That(TrimLines(drawn)).IsEqualTo(Lines(
			"+------------------+",
			"| Name: Ada        |",
			"+----< Picture >---+",
			"| =^.^=            |",
			"| Age: 30          |",
			"+------------------+"));

		var html = card.Render(MarkupFormat.Html);
		await Assert.That(html).Contains("<img class=\"ms-figure-image\" src=\"https://example.com/cat.png\" alt=\"A cat\" style=\"width:5ch;max-height:1lh;");
		await Assert.That(html).Contains("ms-divider");
	}

	/// <summary>On its own, ifpicture() shows its second argument, or nothing and no line, to a reader without pictures.</summary>
	[Test]
	public async Task IfPicture_OnItsOwnShowsTheOtherTextOrNothing()
	{
		var withOther = await Eval("ifpicture(figure(https://example.com/cat.png,A cat,=^.^=),See https://example.com/cat.png)");
		var alone = await Eval("Before%r[ifpicture(figure(https://example.com/cat.png,A cat,=^.^=))]%rAfter");

		await Assert.That(BlockLayout.Relayout(withOther, 40, LayoutContext.Default).ToPlainText().TrimEnd()).IsEqualTo("See https://example.com/cat.png");
		await Assert.That(BlockLayout.Relayout(alone, 40, LayoutContext.Default).ToPlainText()).IsEqualTo("Before\nAfter");
	}

	/// <summary>
	/// An iflink() section of a box is left out, with no line of its own, for a client that follows no links, and is a
	/// section of the box for one that does. The portal shows it.
	/// </summary>
	[Test]
	public async Task IfLink_IsASectionOfTheBoxOnlyForAReaderThatFollowsLinks()
	{
		var card = await Eval("box(Count me in.%r[iflink([rule()]%r[cmdlink(Reply,@mail/reply 1=)])],,20,{{\"border\":\"ascii\"}})");

		await Assert.That(TrimLines(card)).IsEqualTo(Lines(
			"+------------------+",
			"| Count me in.     |",
			"+------------------+"));

		var linked = BlockLayout.Relayout(card, 20, new LayoutContext { Links = true });
		await Assert.That(TrimLines(linked)).IsEqualTo(Lines(
			"+------------------+",
			"| Count me in.     |",
			"+------------------+",
			"| Reply            |",
			"+------------------+"));

		await Assert.That(card.Render(MarkupFormat.Html)).Contains("Reply");
	}

	/// <summary>On its own, iflink() shows its second argument, or nothing and no line, to a reader that follows no links.</summary>
	[Test]
	public async Task IfLink_OnItsOwnShowsTheOtherTextOrNothing()
	{
		var withOther = await Eval("iflink(cmdlink(Reply,@mail/reply 1=),Type @mail/reply 1=)");
		var alone = await Eval("Before%r[iflink(cmdlink(Reply,@mail/reply 1=))]%rAfter");

		await Assert.That(BlockLayout.Relayout(withOther, 40, LayoutContext.Default).ToPlainText().TrimEnd()).IsEqualTo("Type @mail/reply 1=");
		await Assert.That(BlockLayout.Relayout(alone, 40, LayoutContext.Default).ToPlainText()).IsEqualTo("Before\nAfter");
		await Assert.That(TrimLines(BlockLayout.Relayout(alone, 40, new LayoutContext { Links = true }))).IsEqualTo(Lines("Before", "Reply", "After"));
	}

	/// <summary>
	/// A callout is its kind's icon and word, its title and its body beside a bar: <c>|</c> and a letter for the icon
	/// to a client without UTF-8, the kind's colour on all of it, and a coloured strip beside a box in the portal.
	/// </summary>
	[Test]
	public async Task Callout_IsATitledBodyBesideABarInItsKindsColour()
	{
		var callout = await Eval("callout(warning,Poses here are logged.,Combat zone)");

		await Assert.That(TrimLines(AsAscii(callout))).IsEqualTo(Lines(
			"| ! Warning: Combat zone",
			"| Poses here are logged."));
		await Assert.That(TrimLines(BlockLayout.Relayout(callout, 40, LayoutContext.Default))).IsEqualTo(Lines(
			"\u2503 \u26a0 Warning: Combat zone",
			"\u2503 Poses here are logged."));

		var html = callout.Render(MarkupFormat.Html);
		await Assert.That(html).Contains("ms-side-bar");
		await Assert.That(html).Contains("tone-warning");
	}

	/// <summary>A callout without a title is titled with its kind's word alone; info and caution name note and warning.</summary>
	[Test]
	[Arguments("callout(info,Read the rules.)", "| i Note")]
	[Arguments("callout(caution,Mind the gap.)", "| ! Warning")]
	[Arguments("callout(SECRET,Ask staff.)", "| # Secret")]
	public async Task Callout_WithoutATitleShowsItsKind(string code, string head)
		=> await Assert.That(TrimLines(AsAscii(await Eval(code))).Split('\n')[0]).IsEqualTo(head);

	/// <summary>A screen reader hears a callout's title and body, with no bar.</summary>
	[Test]
	public async Task Callout_ReadsWithoutItsBar()
	{
		var callout = await Eval("callout(tip,Use +help first.,Stuck?)");
		var heard = BlockLayout.Relayout(callout, 40, new LayoutContext { Linear = true }).ToPlainText();

		await Assert.That(heard).DoesNotContain("\u2503");
		await Assert.That(heard).Contains("Tip: Stuck?");
		await Assert.That(heard).Contains("Use +help first.");
	}

	/// <summary>
	/// details() is a show/hide the portal opens; a telnet client is sent the summary, or the otherwise when there is
	/// one, and never the content.
	/// </summary>
	[Test]
	public async Task Details_IsAShowHideThePortalOpensAndTelnetSeesTheSummaryOf()
	{
		var plain = await Eval("details(House rules,No godmoding.)");
		var other = await Eval("details(House rules,No godmoding.,Type +rules to read them.)");
		var open = await Eval("details(House rules,No godmoding.,,{{\"open\":true}})");

		await Assert.That(TrimLines(BlockLayout.Relayout(plain, 40, LayoutContext.Default))).IsEqualTo("House rules");
		await Assert.That(TrimLines(BlockLayout.Relayout(other, 40, LayoutContext.Default))).IsEqualTo("Type +rules to read them.");
		await Assert.That(plain.Render(MarkupFormat.Html)).Contains("<details class=\"ms-disclosure\"><summary class=\"ms-summary\">House rules</summary>");
		await Assert.That(plain.Render(MarkupFormat.Html)).Contains("No godmoding.");
		await Assert.That(open.Render(MarkupFormat.Html)).Contains("<details class=\"ms-disclosure\" open>");
	}

	/// <summary>
	/// A badge is a pill in the portal, its brackets hidden there, and a telnet screen reader hears it without them;
	/// every other telnet client is sent it as it reads, and never the span.
	/// </summary>
	[Test]
	public async Task Badge_IsAPillInThePortalAndHasNoBracketsForAScreenReader()
	{
		var badge = await Eval("Raya [badge(Online,ok)]");

		var html = badge.Render(MarkupFormat.Html);
		await Assert.That(html).Contains("<span class=\"badge\">Online</span>");
		await Assert.That(html).Contains("<span class=\"badge-edge\" aria-hidden=\"true\">[</span>");
		await Assert.That(NoticeMarkup.ForTelnet(badge, screenReader: true).ToPlainText()).IsEqualTo("Raya Online");
		var telnet = NoticeMarkup.ForTelnet(badge, screenReader: false);
		await Assert.That(telnet.ToPlainText()).IsEqualTo("Raya [Online]");
		await Assert.That(ToneMarkup.ForTelnet(telnet, null).Render(MarkupFormat.Pueblo)).DoesNotContain("span");
	}

	/// <summary>Only an http, https or relative address is a picture; anything else leaves the art.</summary>
	[Test]
	public async Task Figure_RefusesAnAddressThatIsNotAPicture()
	{
		var html = (await Eval("figure(javascript:alert\\(1\\),A cat,=^.^=)")).Render(MarkupFormat.Html);

		await Assert.That(html).DoesNotContain("<img");
		await Assert.That(html).Contains("<pre class=\"ms-figure-art\" role=\"img\" aria-label=\"A cat\">=^.^=</pre>");
	}

	[Test]
	public async Task Fields_LineTheValuesUp()
		=> await Assert.That(TrimLines(await Eval("fields({{\"width\":40}},Sex,Male,Species,Human,Origin,Super Robot Wars AG)")))
			.IsEqualTo(Lines(
				"Sex:     Male",
				"Species: Human",
				"Origin:  Super Robot Wars AG"));

	[Test]
	public async Task Fields_TakeALeaderAndRightAlignedLabels()
	{
		await Assert.That(TrimLines(await Eval("fields({{\"width\":40,\"leader\":\".\"}},Sex,Male,Species,Human)")))
			.IsEqualTo(Lines("Sex....: Male", "Species: Human"));
		await Assert.That(TrimLines(await Eval("fields({{\"width\":40,\"align\":\"right\"}},Sex,Male,Species,Human)")))
			.IsEqualTo(Lines("    Sex: Male", "Species: Human"));
	}

	/// <summary>lfields() is fields() with the labels and values as two lists, split on a space or the delimiter given.</summary>
	[Test]
	public async Task ListFields_PairEachLabelWithTheValueAtItsPlace()
	{
		await Assert.That(TrimLines(await Eval("lfields({{\"width\":40}},Sex Species,Male Human)")))
			.IsEqualTo(Lines("Sex:     Male", "Species: Human"));
		await Assert.That(TrimLines(await Eval("lfields({{\"width\":40}},Full Name|Origin,Mannaz Byron|Super Robot Wars AG,|)")))
			.IsEqualTo(Lines("Full Name: Mannaz Byron", "Origin:    Super Robot Wars AG"));
		await Assert.That((await Eval("lfields(,,)")).ToPlainText()).IsEqualTo(string.Empty);
	}

	/// <summary>A value is any text or layout, as in fields(), and the lists are split before the values are laid out.</summary>
	[Test]
	public async Task ListFields_TakeLayoutsAndOptionsAsFieldsDoes()
		=> await Assert.That(TrimLines(await Eval("box(lfields({{\"cols\":2}},Sex|Species|Job|Online,Male|Human|Dark Warrior|1h,|),Mannaz Byron,60)")))
			.IsEqualTo(Lines(
				"+=====================< Mannaz Byron >=====================+",
				"| Sex:     Male                 Job:    Dark Warrior       |",
				"| Species: Human                Online: 1h                 |",
				"+==========================================================+"));

	/// <summary>The finger box the layout functions were made for, with its key/value pairs as fields.</summary>
	[Test]
	public async Task Fields_InsideABox_MakeAFingerSheet()
	{
		var result = await Eval("box(fields({{\"cols\":2}},Sex,Male,Species,Human,Job,Dark Warrior,Online,1h)%r[rule(Quote)]%rHooooo?,Mannaz Byron,60)");

		await Assert.That(result.ToPlainText()).IsEqualTo(Lines(
			"+=====================< Mannaz Byron >=====================+",
			"| Sex:     Male                 Job:    Dark Warrior       |",
			"| Species: Human                Online: 1h                 |",
			"+=========================< Quote >========================+",
			"| Hooooo?                                                  |",
			"+==========================================================+"));
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<dl class=\"ms-fields\"><div class=\"ms-field\"><dt class=\"ms-field-label\">Sex:</dt>");
	}

	[Test]
	public async Task Tree_DrawsNodesUnderTheirParents()
	{
		var result = await Eval("tree({{\"width\":30}},node(Channels,node(Public,+chat,+ooc),node(Staff,+admin)))");

		await Assert.That(TrimLines(result)).IsEqualTo(Lines(
			"Channels",
			"├─ Public",
			"│  ├─ +chat",
			"│  └─ +ooc",
			"└─ Staff",
			"   └─ +admin"));
		await Assert.That(result.Render(MarkupFormat.Html)).StartsWith("<div class=\"ms-layout\" style=\"max-width:30ch\"><ul class=\"ms-tree ms-guide-line\">");
	}

	[Test]
	public async Task NamedTreesAndItemsKeepTheirShapeInsideAnother()
	{
		// A nested tree's items join the outer tree; a named item is sized as the item says.
		await Assert.That(TrimLines(await Eval("tree({{\"width\":30}},node(Mail,tree({{\"class\":\"child\"}},Inbox,Sent)))")))
			.IsEqualTo(Lines("Mail", "├─ Inbox", "└─ Sent"));
		await Assert.That(TrimLines(await Eval("flex({{\"sep\":\" | \",\"width\":40}},flex({{\"class\":\"left\"}},item(Left,20)),item(Right,15))")))
			.IsEqualTo(TrimLines(await Eval("flex({{\"sep\":\" | \",\"width\":40}},item(Left,20),item(Right,15))")));
	}

	[Test]
	public async Task Tree_TakesAGuideAndItsOwnPieces()
	{
		await Assert.That(TrimLines(await Eval("tree({{\"width\":30,\"guide\":\"ascii\"}},node(Mail,Inbox,Sent))")))
			.IsEqualTo(Lines("Mail", "|- Inbox", "`- Sent"));
		await Assert.That(TrimLines(await Eval("tree({{\"width\":30,\"branch\":\"+> \",\"last\":\"*> \"}},node(Mail,Inbox,Sent))")))
			.IsEqualTo(Lines("Mail", "+> Inbox", "*> Sent"));
	}

	/// <summary>A list form draws what its variadic form draws given the same items, in a terminal and in the portal.</summary>
	[Test]
	[Arguments("lflex({{\"sep\":\" | \",\"width\":40}},iter(Strength Agility,item(##,12),,^),^)", "flex({{\"sep\":\" | \",\"width\":40}},item(Strength,12),item(Agility,12))")]
	[Arguments("ltree({{\"width\":30}},iter(Public Staff,lnode(##,switch(##,Public,+chat +ooc,+admin)),,^),^)", "tree({{\"width\":30}},node(Public,+chat,+ooc),node(Staff,+admin))")]
	[Arguments("lnode(Mail,Inbox^Sent,^)", "node(Mail,Inbox,Sent)")]
	[Arguments("ldatatable({{\"width\":30}},Name|>Idle,Mannaz|0s Raya|5m)", "datatable({{\"width\":30}},Name|>Idle,Mannaz|0s,Raya|5m)")]
	[Arguments("ldatatable({{\"width\":30,\"delim\":\";\"}},Name;Doing,Raya;In the garden%rMannaz;Hooooo?,%r)", "datatable({{\"width\":30,\"delim\":\";\"}},Name;Doing,Raya;In the garden,Mannaz;Hooooo?)")]
	public async Task AListForm_DrawsWhatItsVariadicFormDraws(string listForm, string variadic)
	{
		var fromList = await Eval(listForm);
		var fromArguments = await Eval(variadic);

		await Assert.That(fromList.ToPlainText()).IsEqualTo(fromArguments.ToPlainText());
		await Assert.That(fromList.Render(MarkupFormat.Html)).IsEqualTo(fromArguments.Render(MarkupFormat.Html));
	}

	/// <summary>
	/// A layout in a place that holds one line (a title, a label, a heading, a grid item, a badge) is its text
	/// there, as a screen reader hears it, in a terminal and in the portal.
	/// </summary>
	[Test]
	[Arguments("box(The Very First Room,item(Room Zero),40)", "box(The Very First Room,Room Zero,40)")]
	[Arguments("box(The Very First Room,item(Room Zero,-),40)", "box(The Very First Room,Room Zero,40)")]
	[Arguments("box(Body,The [item(Room)] Zero,40)", "box(Body,The Room Zero,40)")]
	[Arguments("box(Body,box(Inner,In),40)", "box(Body,In Inner,40)")]
	[Arguments("rule(item(Title),30)", "rule(Title,30)")]
	[Arguments("fields({{\"width\":30}},item(Name),Mannaz)", "fields({{\"width\":30}},Name,Mannaz)")]
	[Arguments("lfields({{\"width\":30}},[item(Name)]|Race,Mannaz|Human,|)", "lfields({{\"width\":30}},Name|Race,Mannaz|Human,|)")]
	[Arguments("gauge(3,10,item(HP),{{\"width\":30}})", "gauge(3,10,HP,{{\"width\":30}})")]
	[Arguments("datatable({{\"width\":30,\"delim\":\";\"}},[item(Name)];Idle,Mannaz;0s)", "datatable({{\"width\":30,\"delim\":\";\"}},Name;Idle,Mannaz;0s)")]
	[Arguments("datacolumns({{\"width\":30,\"delim\":\";\"}},[item(Name)];Mannaz,Idle;0s)", "datacolumns({{\"width\":30,\"delim\":\";\"}},Name;Mannaz,Idle;0s)")]
	[Arguments("grid([box(North)]^South,^,{{\"width\":30}})", "grid(North^South,^,{{\"width\":30}})")]
	[Arguments("badge(item(New),ok)", "badge(New,ok)")]
	[Arguments("callout(note,x,item(Rules))", "callout(note,x,Rules)")]
	[Arguments("details(item(More),x)", "details(More,x)")]
	[Arguments("notice(item(Jobs),Done)", "notice(Jobs,Done)")]
	public async Task ALayoutInALinesPlace_IsItsText(string nested, string flat)
	{
		var fromLayout = await Eval(nested);
		var fromText = await Eval(flat);

		await Assert.That(fromLayout.ToPlainText()).IsEqualTo(fromText.ToPlainText());
		await Assert.That(fromLayout.Render(MarkupFormat.Html)).IsEqualTo(fromText.Render(MarkupFormat.Html));
	}

	/// <summary>An empty list draws nothing, a node alone or a table's headings alone, once the options are read.</summary>
	[Test]
	public async Task AListForm_GivenAnEmptyList_DrawsWhatItHas()
	{
		await Assert.That((await Eval("lflex({{\"width\":20}},)")).ToPlainText()).IsEqualTo(string.Empty);
		await Assert.That((await Eval("ltree(,%b)")).ToPlainText()).IsEqualTo(string.Empty);
		await Assert.That((await Eval("lnode(Mail,)")).ToPlainText()).IsEqualTo((await Eval("node(Mail)")).ToPlainText());
		await Assert.That(TrimLines(await Eval("ldatatable({{\"width\":20}},Name|Idle,)"))).IsEqualTo(TrimLines(await Eval("datatable({{\"width\":20}},Name|Idle)")));
		await Assert.That((await Eval("lflex({{\"width\":0}},)")).ToPlainText()).IsEqualTo(ErrorMessages.Returns.ArgRange);
		await Assert.That((await Eval("ltree({{\"guide\":\"nope\"}},a b)")).ToPlainText()).IsEqualTo("#-1 UNKNOWN GUIDE STYLE");
	}

	/// <summary>A list holding only a sound is not empty: the sound reaches the client as it does from the variadic form.</summary>
	[Test]
	[Arguments("lflex(,sound(door.wav))", "flex(,sound(door.wav))")]
	[Arguments("ltree(,sound(door.wav))", "tree(,sound(door.wav))")]
	[Arguments("ldatatable(,Sound,sound(door.wav))", "datatable(,Sound,sound(door.wav))")]
	public async Task AListForm_KeepsAListOfOnlyASound(string listForm, string variadic)
	{
		var fromList = (await Eval(listForm)).Render(MarkupFormat.Mxp);

		await Assert.That(fromList).Contains("<SOUND door.wav>");
		await Assert.That(fromList).IsEqualTo((await Eval(variadic)).Render(MarkupFormat.Mxp));
	}

	[Test]
	public async Task Gradient_ColoursEachCharacterAlongTheWay_SkippingSpaces()
	{
		var ansi = (await Eval("gradient(a b,#ff0000|#0000ff)")).Render(MarkupFormat.Ansi);

		await Assert.That(ansi).Contains("\u001b[38;2;255;0;0ma");
		await Assert.That(ansi).Contains("\u001b[38;2;0;0;255mb");
	}

	/// <summary>A tone stop names its theme colour, so each reader's theme can colour it; an ansi() stop does not.</summary>
	[Test]
	public async Task Gradient_ToneStops_FollowTheReadersTheme()
	{
		var html = (await Eval("gradient(box(x),primary|#0000ff,{{\"target\":\"borders\"}})")).Render(MarkupFormat.Html);
		var gauge = (await Eval("gauge(6,12,,{{\"bar\":4,\"gradient\":\"#ff0000|secondary\"}})")).Render(MarkupFormat.Html);

		await Assert.That(html).Contains("var(--ms-tone-primary, #").And.Contains(", #0000ff)");
		await Assert.That(gauge).Contains("#ff0000, var(--ms-tone-secondary, #");
	}

	[Test]
	public async Task Gauge_Gradient_IsDrawnInTheSameSpaceOnTheWeb()
	{
		var html = (await Eval("gauge(6,12,,{{\"bar\":4,\"gradient\":\"#ff0000|#00ff00\"}})")).Render(MarkupFormat.Html);

		await Assert.That(html).Contains("linear-gradient(to right in oklch, #ff0000, #00ff00)");
		await Assert.That(html).Contains("<div class=\"ms-gauge-fill\" style=\"width:50%;");
	}

	[Test]
	public async Task Gauge_ShadedByValue_IsOneColour()
		=> await Assert.That((await Eval("gauge(12,12,,{{\"bar\":2,\"show\":\"none\",\"open\":\"\",\"close\":\"\",\"shade\":\"value\",\"space\":\"hsl\",\"gradient\":\"#ff0000|#0000ff\"}})")).Render(MarkupFormat.Ansi))
			.Contains("\u001b[38;2;0;0;255m██");

	[Test]
	public async Task Gradient_FlowsDownTheLines_EachLineOneColour()
	{
		var ansi = (await Eval("gradient(ab%rcd,#ff0000|#0000ff,{{\"flow\":\"down\"}})")).Render(MarkupFormat.Ansi);

		await Assert.That(ansi).Contains("\u001b[38;2;255;0;0mab");
		await Assert.That(ansi).Contains("\u001b[38;2;0;0;255mcd");
	}

	[Test]
	public async Task Gradient_MirrorAndRepeat_RunTheColoursAgain()
	{
		var mirrored = (await Eval("gradient(abc,#ff0000|#0000ff,{{\"mirror\":true}})")).Render(MarkupFormat.Ansi);
		var repeated = (await Eval("gradient(abcde,#ff0000|#0000ff,{{\"repeat\":2}})")).Render(MarkupFormat.Ansi);

		await Assert.That(mirrored).Contains("\u001b[38;2;255;0;0mc");
		await Assert.That(repeated).Contains("\u001b[38;2;255;0;0mc");
	}

	[Test]
	public async Task Gradient_OverALayout_ShadesTheBlockAndKeepsItALayout()
	{
		var shaded = await Eval("gradient(box(Hi,T,12),#ff0000|#0000ff,{{\"flow\":\"diagonal\"}})");

		await Assert.That(BlockLayout.AsBlock(shaded)).IsTypeOf<Shaded>();
		await Assert.That(shaded.Render(MarkupFormat.Html)).Contains("ms-shaded");
		await Assert.That(shaded.Render(MarkupFormat.Ansi)).Contains("\u001b[38;2;255;0;0m");
	}

	[Test]
	public async Task Box_ADividerWithNoBorderOfItsOwn_TakesTheBoxs()
		=> await Assert.That(TrimLines(await Eval("box(a%r[rule()]%rb,,9,{{\"border\":\"double\"}})")))
			.IsEqualTo(Lines("╔═══════╗", "║ a     ║", "╠═══════╣", "║ b     ║", "╚═══════╝"));

	/// <summary>A string option may hold a newline as <c>%r</c> writes it, though JSON would have it escaped.</summary>
	[Test]
	public async Task ANewlineInAnOptionStringIsKept()
	{
		var inline = TrimLines(await Eval("datacolumns({{\"width\":30,\"delim\":\"%r\",\"grow\":\"%r1\"}},Name%rMannaz,Doing%rIn the garden)"));
		await Assert.That(inline).IsEqualTo(Lines("Name    Doing", "------------------------------", "Mannaz  In the garden"));
		await Assert.That(inline).IsEqualTo(TrimLines(await Eval("datacolumns(json(object,width,30,delim,json(string,%r),grow,json(string,%r1)),Name%rMannaz,Doing%rIn the garden)")));
	}

	/// <summary>Each layout function's help lists exactly the option keys its schema takes.</summary>
	[Test]
	public async Task TheHelpListsEveryOptionEachFunctionTakes()
	{
		var help = LayoutHelp();
		var borders = File.ReadAllLines(Path.Join(TestPaths.Helpfiles.FullName, "layout-borders.md"));
		var borderPieces = OptionKeys(Topic(borders, "Layout Borders").SkipWhile(line => !line.StartsWith("Any part of the style", StringComparison.Ordinal)).Skip(1));

		foreach (var (function, keys) in SharpMUSH.Implementation.Functions.Functions.LayoutOptionKeys)
		{
			var topic = Topic(help, function == "datacolumns" ? "datatable()" : $"{function}()");
			var options = topic.SkipWhile(line => !line.StartsWith("Options", StringComparison.Ordinal)).Skip(1).ToArray();
			var documented = OptionKeys(options);
			if (options.TakeWhile(line => line.StartsWith("- ", StringComparison.Ordinal)).Any(line => line.Contains("[LAYOUT BORDERS]")))
				documented.UnionWith(borderPieces);

			await Assert.That(documented.Order()).IsEquivalentTo(keys.Order()).Because($"{function}() help and schema differ");
		}
	}

	/// <summary>The lines of a help topic, from its heading to the next.</summary>
	private static IEnumerable<string> Topic(string[] help, string name) =>
		help.SkipWhile(line => line != $"# {name}").Skip(1).TakeWhile(line => !line.StartsWith("# ", StringComparison.Ordinal));

	/// <summary>The keys a list of options names: every <c>`key:...`</c> or <c>`key`</c> before the dash that explains it.</summary>
	private static HashSet<string> OptionKeys(IEnumerable<string> lines) =>
		[.. lines.TakeWhile(line => line.StartsWith("- ", StringComparison.Ordinal))
			.SelectMany(line => System.Text.RegularExpressions.Regex.Matches(line.Split(" - ")[0], "`\"?([a-z]+)[^`]*`").Select(match => match.Groups[1].Value))];

	/// <summary>
	/// The layout help's files: the functions, those with a topic of their own, and the topics on layouts, borders,
	/// themes and <c>@theme</c>.
	/// </summary>
	private static readonly string[] LayoutHelpFiles =
	[
		"layout.md", "layout-functions.md", "layout-borders.md", "layout-themes.md", "theme-command.md",
		"box-function.md", "bullets-function.md", "datatable-function.md", "datacolumns-function.md", "fields-function.md", "figure-function.md",
		"card-function.md", "gallery-function.md", "form-function.md", "formtrigger-function.md", "field-function.md", "steps-function.md", "tabs-function.md", "timeline-function.md",
		"flex-function.md", "gauge-function.md", "gradient-function.md", "notice-function.md", "rule-function.md",
		"swatch-function.md", "tone-function.md", "tree-function.md", "callout-function.md", "details-function.md", "layout-web-functions.md"
	];

	private static string[] LayoutHelp() =>
		[.. LayoutHelpFiles.SelectMany(file => File.ReadAllLines(Path.Join(TestPaths.Helpfiles.FullName, file)))];

	/// <summary>Every <c>&gt; think</c> example in the layout help, with the lines under it as its output.</summary>
	public static IEnumerable<Func<(string Code, string Expected)>> HelpExamples()
	{
		var lines = LayoutHelp();
		for (var i = 0; i < lines.Length; i++)
		{
			if (!lines[i].StartsWith("> think ", StringComparison.Ordinal)) continue;
			var code = lines[i]["> think ".Length..];
			var output = lines.Skip(i + 1).TakeWhile(line => !line.StartsWith('>') && !line.StartsWith("```", StringComparison.Ordinal)).ToArray();
			yield return () => (code, string.Join("\n", output));
		}
	}

	/// <summary>
	/// Each help example draws what it shows, as a client without Unicode is sent it: help examples
	/// stay ASCII, and the text round them says what a Unicode client sees instead.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(HelpExamples))]
	public async Task TheHelpExamplesShowWhatTheyDraw(string code, string expected)
		=> await Assert.That(TrimLines(AsAscii(await Eval(code)))).IsEqualTo(expected);

	private static MString AsAscii(MString text) => BlockLayout.Relayout(text, 0, new LayoutContext { AsciiOnly = true, Fold = AsciiFold.Default });

	/// <summary>The layout help is ASCII throughout.</summary>
	[Test]
	public async Task TheLayoutHelpIsAscii()
	{
		var help = LayoutHelp();
		await Assert.That(help.Where(line => line.Any(c => c > '\u007f'))).IsEmpty();
	}

	/// <summary>
	/// A notice's badge and kind word share the kind's colour, the one the engine's own notices have in every reader's
	/// theme, and the text keeps its own; an empty source leaves the badge out.
	/// </summary>
	[Test]
	public async Task ANoticeColoursItsBadgeAndWordForItsKind()
	{
		var error = (await Eval("notice(JOBS,There is [ansi(u,no)] job 12.,error)")).Render(MarkupFormat.Ansi);
		var written = await Eval("notice(JOBS,x,error)");
		await Assert.That(written.Render(MarkupFormat.Html)).Contains("tone tone-error").Because("the portal colours it from its theme");
		var engine = NoticeMarkup.Message("JOBS", "x", NoticeKind.Error);
		ThemePalette?[] themes = [null, ThemePalette.TryParse("nord", out var nord, out _) ? nord : throw new InvalidOperationException("nord does not read")];
		foreach (var theme in themes)
		{
			await Assert.That(ForTelnet(written, theme)).IsEqualTo(ForTelnet(engine, theme));
		}

		static string ForTelnet(MString text, ThemePalette? theme) =>
			ToneMarkup.ForTelnet(NoticeMarkup.ForTelnet(text, false), theme).Render(MarkupFormat.Ansi);
		await Assert.That(error).Contains("There is ").And.Contains((await Eval("ansi(u,no)")).Render(MarkupFormat.Ansi));

		await Assert.That((await Eval("notice(,Saved.,ok)")).ToPlainText()).IsEqualTo("Done: Saved.");
		await Assert.That((await Eval("notice(JOBS,Quiet.,muted)")).ToPlainText()).IsEqualTo("[JOBS] Quiet.");
		await Assert.That((await Eval("notice(JOBS,Priority is low\\, normal or high \\(or green\\, red\\).,error)")).ToPlainText())
			.IsEqualTo("[JOBS] Error: Priority is low, normal or high (or green, red).");
	}

	/// <summary>
	/// tone() names a theme colour rather than a colour: the portal colours the span from its theme, and a
	/// telnet reader's own @theme decides the colour when their output is rendered.
	/// </summary>
	[Test]
	public async Task AToneIsColouredByTheReadersThemeWhenItIsRendered()
	{
		var tone = await Eval("tone(info,Calls [ansi(u,in)].)");
		await Assert.That(tone.ToPlainText()).IsEqualTo("Calls in.");
		await Assert.That((await Eval("tone(muted,<OOC> Back in five.)")).ToPlainText()).IsEqualTo("<OOC> Back in five.");
		await Assert.That(tone.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-info\"");

		if (!ThemePalette.TryParse("fantasy", out var fantasy, out _)) throw new InvalidOperationException("fantasy does not read");
		var themed = ToneMarkup.ForTelnet(tone, fantasy).Render(MarkupFormat.Ansi);
		var colour = MarkupText.Wrap(AnsiTheme.Paint(fantasy![ThemeRole.Info]!.Value), "x").Render(MarkupFormat.Ansi);
		await Assert.That(themed).StartsWith(colour[..colour.IndexOf('x')] + "Calls ")
			.Because("the theme's info colour paints the text, and the text's own underline stays");
		await Assert.That(themed).DoesNotContain("span");
		await Assert.That(ToneMarkup.ForTelnet(await Eval("tone(foreground,plain)"), null).Render(MarkupFormat.Ansi))
			.IsEqualTo("plain").Because("the text colour has no standard colour to fall back on");
	}

	/// <summary>
	/// tone() takes the theme's hues by name, as a terminal's colour scheme decides what its red looks like;
	/// <c>strong</c> is the text colour in bold, and <c>highlight</c> paints behind the text.
	/// </summary>
	[Test]
	public async Task ToneTakesHuesStrongAndHighlight()
	{
		if (!ThemePalette.TryParse("nord", out var nord, out _)) throw new InvalidOperationException("nord does not read");
		string Painted(ThemeColor colour, ThemePaint paint) =>
			MarkupText.Wrap(AnsiTheme.Paint(colour, paint), "x").Render(MarkupFormat.Ansi) is var sample ? sample[..sample.IndexOf('x')] : "";

		var purple = await Eval("tone(purple,Rose)");
		await Assert.That(purple.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-purple\"");
		await Assert.That(ToneMarkup.ForTelnet(purple, nord).Render(MarkupFormat.Ansi))
			.StartsWith(Painted(nord![ThemeRole.Purple]!.Value, ThemePaint.Text) + "Rose");

		var highlight = await Eval("tone(HIGHLIGHT,found)");
		await Assert.That(ToneMarkup.ForTelnet(highlight, nord).Render(MarkupFormat.Ansi))
			.StartsWith(Painted(nord[ThemeRole.Highlight]!.Value, ThemePaint.Background) + "found");

		var strong = await Eval("tone(strong,Name)");
		await Assert.That(strong.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-strong\"");
		await Assert.That(ToneMarkup.ForTelnet(strong, nord).Render(MarkupFormat.Ansi))
			.StartsWith(Painted(nord[ThemeRole.Foreground]!.Value, ThemePaint.Bold) + "Name");
		await Assert.That(ToneMarkup.ForTelnet(strong, null).Render(MarkupFormat.Ansi))
			.IsEqualTo(MarkupText.Wrap(AnsiMarkup.Create(bold: true), "Name").Render(MarkupFormat.Ansi))
			.Because("with no colour to send, strong is still bold");
	}

	/// <summary>A theme's own heading colour paints table headings, also those a package wrote in the strong tone.</summary>
	[Test]
	public async Task StrongTableHeadings_TakeAThemesHeadingColour()
	{
		ThemePalette.TryParse("""{"colors":{"primary":5,"foreground":7,"heading":2}}""", out var own, out _);
		ThemePalette.TryParse("""{"colors":{"primary":5,"foreground":7}}""", out var none, out _);
		string Painted(int slot, string word) => MarkupText.Wrap(AnsiTheme.Paint(ThemeColor.Standard(slot), ThemePaint.Bold), word).Render(MarkupFormat.Ansi)[..^4];
		var table = await Eval("datacolumns(,[tone(strong,Name)]|[tone(strong,Wren)])");

		var green = ToneMarkup.ForTelnet(table, own).Render(MarkupFormat.Ansi);
		await Assert.That(green).Contains(Painted(2, "Name"));
		await Assert.That(green).Contains(Painted(7, "Wren")).Because("a cell is not a heading");
		await Assert.That(ToneMarkup.ForTelnet(table, none).Render(MarkupFormat.Ansi)).Contains(Painted(7, "Name"));
		await Assert.That(table.Render(MarkupFormat.Html)).Contains("class=\"tone tone-strong tone-heading\"");

		var game = ToneMarkup.InHeading(ToneMarkup.Build(ToneMarkup.Tones["strong"], MarkupText.Plain("Name"), ThemeColor.Standard(7)), ThemeColor.Standard(2));
		await Assert.That(ToneMarkup.ForTelnet(game, null).Render(MarkupFormat.Ansi)).Contains(Painted(2, "Name"))
			.Because("a reader without a theme sees the game's heading colour");
	}

	/// <summary>
	/// The options are one JSON object, written inside a second pair of braces or built with
	/// <c>json()</c>; a string keeps its colour and an escaped quote is a quote.
	/// </summary>
	[Test]
	public async Task OptionsAreAJsonObject()
	{
		var literal = await Eval("box(Hi,T,16,{{\"border\":\"double\",\"pad\":2}})");
		var built = await Eval("box(Hi,T,16,json(object,border,\"double\",pad,2))");
		await Assert.That(built.ToPlainText()).IsEqualTo(literal.ToPlainText());
		await Assert.That(literal.ToPlainText()).StartsWith("╔");

		await Assert.That(TrimLines(await Eval("box(x,Q,14,{{\"open\":\"\\\\\"\",\"close\":\"\\\\\"\"}})")).Split('\n')[0]).Contains("\"Q\"");

		var coloured = (await Eval("box(x,,10,{{\"top\":\"[ansi(hb,=)]\"}})")).Render(MarkupFormat.Ansi);
		await Assert.That(coloured).Contains("\u001b[");
	}

	/// <summary>
	/// The border options on a layout that holds others set the border of every box and rule inside
	/// it that names none; one that names its own keeps it.
	/// </summary>
	[Test]
	[Arguments("flex({{\"border\":\"double\"}},box(a,,8),box(b,,8,{{\"border\":\"ascii\"}}))", "╔", "+-")]
	[Arguments("fields({{\"border\":\"rounded\"}},Bio,box(text,,10))", "╭", null)]
	[Arguments("box([rule()]%r[box(inner,,10)],,16,{{\"border\":\"heavy\"}})", "┏", null)]
	[Arguments("datatable({{\"border\":\"double\",\"width\":30,\"delim\":\";\"}},A,box(x,,8))", "╔", null)]
	public async Task ABorderOnALayoutReachesTheBoxesInsideIt(string code, string inner, string? kept)
	{
		var lines = (await Eval(code)).ToPlainText().Split('\n');
		await Assert.That(lines.Any(line => line.Contains(inner))).IsTrue();
		await Assert.That(lines.Any(line => line.Contains("+="))).IsFalse().Because("no box inside fell back to layout_border");
		if (kept is not null) await Assert.That(lines.Any(line => line.Contains(kept))).IsTrue().Because("a box that names its own border keeps it");
	}

	/// <summary>
	/// A quoted space is the delimiter of the space lists other functions return, and an empty
	/// column under it splits into nothing: it is a column with no heading and no cells.
	/// </summary>
	[Test]
	[Arguments("datacolumns({{\"delim\":\" \"}},,Name Mannaz Raya)", "Mannaz")]
	[Arguments("datacolumns({{\"delim\":\" \"}},Name Mannaz Raya,)", "Raya")]
	[Arguments("datacolumns({{\"delim\":\" \"}},,)", "")]
	public async Task DataColumnsTakeAQuotedSpaceAndAnEmptyColumn(string code, string cell)
	{
		var text = (await Eval(code)).ToPlainText();
		await Assert.That(text).DoesNotStartWith("#-1");
		await Assert.That(text).Contains(cell);
	}

	/// <summary>
	/// A table or grid spans its width, with a growing column or without one; <c>"fill":false</c> leaves it as wide
	/// as its cells.
	/// </summary>
	[Test]
	[Arguments("datatable({{\"width\":30,\"grow\":\"|1\"}},A|B,1|2)", 30)]
	[Arguments("datatable({{\"width\":30}},A|B,1|2)", 30)]
	[Arguments("datatable({{\"width\":30,\"fill\":false}},A|B,1|2)", 4)]
	[Arguments("datacolumns({{\"width\":30}},A|1,B|2)", 30)]
	[Arguments("grid(Ash Birch Cedar,,{{\"width\":32}})", 27)]
	[Arguments("grid(Ash Birch Cedar,,{{\"width\":32,\"fill\":false}})", 19)]
	public async Task ATableOrGridFillsItsWidth(string code, int width)
	{
		var lines = (await Eval(code)).ToPlainText().Split('\n');
		await Assert.That(lines.Max(line => line.TrimEnd().Length)).IsEqualTo(width);
	}

	[Test]
	[Arguments("box(x,,20,{{\"colour\":\"red\"}})", "#-1 UNKNOWN LAYOUT OPTION COLOUR")]
	[Arguments("box(x,,20,border:double)", "#-1 LAYOUT OPTIONS MUST BE A JSON OBJECT")]
	[Arguments("box(x,,20,{{[\"border\"]}})", "#-1 LAYOUT OPTIONS: EXPECTED : AT CHARACTER 10")]
	[Arguments("box(x,,20,{{\"pad\":{\"n\":1}}})", "#-1 LAYOUT OPTION PAD: INVALID ARGUMENT")]
	[Arguments("box(x,,20,{{\"pad\":1}} extra)", "#-1 LAYOUT OPTIONS: TEXT AFTER THE OBJECT AT CHARACTER 11")]
	[Arguments("box(x,,20,{{\"pad\":1,\"PAD\":2}})", "#-1 DUPLICATE LAYOUT OPTION PAD")]
	[Arguments("flex({{\"gap\":\"2\"}},a,b)", "#-1 LAYOUT OPTION GAP: INVALID ARGUMENT")]
	[Arguments("box(x,,20,{{\"border\":true}})", "#-1 LAYOUT OPTION BORDER: INVALID ARGUMENT")]
	[Arguments("box(x,,20,{{\"border\":\"wavy\"}})", "#-1 UNKNOWN BORDER STYLE")]
	[Arguments("box(x,,20,{{\"title\":\"middle\"}})", "#-1 LAYOUT OPTION TITLE: INVALID ARGUMENT")]
	[Arguments("box(x,,0)", ErrorMessages.Returns.ArgRange)]
	[Arguments("box(x,,1001)", ErrorMessages.Returns.ArgRange)]
	[Arguments("rule(x,abc)", ErrorMessages.Returns.ArgRange)]
	[Arguments("rule(x,20,{{\"titles\":\"Scene 5\"}})", "#-1 LAYOUT OPTION TITLES: INVALID ARGUMENT")]
	[Arguments("rule(x,20,{{\"titles\":\\[{\"text\":\"a\",\"side\":\"up\"}]}})", "#-1 LAYOUT OPTION TITLES: INVALID ARGUMENT")]
	[Arguments("rule(x,20,{{\"titles\":\\[{\"text\":\"a\",\"priority\":0}]}})", "#-1 LAYOUT OPTION TITLES: ARGUMENT OUT OF RANGE")]
	[Arguments("rule(x,20,{{\"bottomtitles\":\\[\"a\"]}})", "#-1 UNKNOWN LAYOUT OPTION BOTTOMTITLES")]
	[Arguments("flex({{\"gap\":99}},a,b)", "#-1 LAYOUT OPTION GAP: ARGUMENT OUT OF RANGE")]
	[Arguments("flex({{\"vertical\":\"maybe\"}},a,b)", "#-1 LAYOUT OPTION VERTICAL: INVALID ARGUMENT")]
	[Arguments("item(x,wide)", ErrorMessages.Returns.InvalidArgument)]
	[Arguments("figure(a.png,,,up)", ErrorMessages.Returns.InvalidArgument)]
	[Arguments("fields(,Sex,Male,Species)", "#-1 FUNCTION (FIELDS) EXPECTS AN EVEN NUMBER OF ARGUMENTS")]
	[Arguments("fields({{\"cols\":0}},Sex,Male)", "#-1 LAYOUT OPTION COLS: ARGUMENT OUT OF RANGE")]
	[Arguments("fields({{\"cols\":\"x\"}},Sex,Male)", "#-1 LAYOUT OPTION COLS: INVALID ARGUMENT")]
	[Arguments("lfields(,Sex Species,Male)", ErrorMessages.Returns.NumberOfWordsMustBeEqual)]
	[Arguments("lfields({{\"cols\":0}},Sex,Male)", "#-1 LAYOUT OPTION COLS: ARGUMENT OUT OF RANGE")]
	[Arguments("tree({{\"guide\":\"wavy\"}},a)", "#-1 UNKNOWN GUIDE STYLE")]
	[Arguments("tree({{\"colour\":\"red\"}},a)", "#-1 UNKNOWN LAYOUT OPTION COLOUR")]
	[Arguments("gauge(a,12)", ErrorMessages.Returns.Numbers)]
	[Arguments("gauge(1,0)", ErrorMessages.Returns.ArgRange)]
	[Arguments("gauge(1,2,,{{\"show\":\"all\"}})", "#-1 LAYOUT OPTION SHOW: INVALID ARGUMENT")]
	[Arguments("bullets(a b,,{{\"style\":\"wavy\"}})", "#-1 LAYOUT OPTION STYLE: INVALID ARGUMENT")]
	[Arguments("bullets(a b,,{{\"start\":0}})", "#-1 LAYOUT OPTION START: ARGUMENT OUT OF RANGE")]
	[Arguments("grid(a b,,{{\"gap\":99}})", "#-1 LAYOUT OPTION GAP: ARGUMENT OUT OF RANGE")]
	[Arguments("datatable({{\"nowrap\":\"4\"}},A|B,1|2)", "#-1 LAYOUT OPTION NOWRAP: ARGUMENT OUT OF RANGE")]
	[Arguments("datatable({{\"priority\":\"1|2|3\"}},A|B,1|2)", "#-1 LAYOUT OPTION PRIORITY: ARGUMENT OUT OF RANGE")]
	[Arguments("datatable({{\"min\":\"x\"}},A|B,1|2)", "#-1 LAYOUT OPTION MIN: INVALID ARGUMENT")]
	[Arguments("badge(x,purple)", "#-1 UNKNOWN BADGE KIND")]
	[Arguments("notice(JOBS,x,purple)", "#-1 UNKNOWN BADGE KIND")]
	[Arguments("callout(hint,x)", "#-1 UNKNOWN CALLOUT KIND")]
	[Arguments("details(More,x,,{{\"group\":\"a\"}})", "#-1 UNKNOWN LAYOUT OPTION GROUP")]
	[Arguments("tone(background,x)", "#-1 UNKNOWN TONE")]
	[Arguments("tone(mauve,x)", "#-1 UNKNOWN TONE")]
	[Arguments("gradient(x,h|r)", "#-1 UNKNOWN COLOR")]
	[Arguments("gradient(x,r|g,{{\"rgb\":\"\"}})", "#-1 UNKNOWN LAYOUT OPTION RGB")]
	[Arguments("gradient(x,r|g,{{\"space\":\"rgb\"}})", "#-1 LAYOUT OPTION SPACE: INVALID ARGUMENT")]
	[Arguments("gradient(x,r|g,{{\"flow\":\"sideways\"}})", "#-1 LAYOUT OPTION FLOW: INVALID ARGUMENT")]
	[Arguments("gradient(x,r|g,{{\"repeat\":0}})", "#-1 LAYOUT OPTION REPEAT: ARGUMENT OUT OF RANGE")]
	[Arguments("gradient(x,r|g,{{\"target\":\"edges\"}})", "#-1 LAYOUT OPTION TARGET: INVALID ARGUMENT")]
	[Arguments("gradient(x,r|g,{{\"gradient\":\"b\"}})", "#-1 UNKNOWN LAYOUT OPTION GRADIENT")]
	[Arguments("gauge(1,2,,{{\"gradient\":\"r\",\"space\":\"rgb\"}})", "#-1 LAYOUT OPTION SPACE: INVALID ARGUMENT")]
	[Arguments("datacolumns({{\"nowrap\":\"3\"}},A|1,B|2)", "#-1 LAYOUT OPTION NOWRAP: ARGUMENT OUT OF RANGE")]
	[Arguments("datatable({{\"grow\":\"101\"}},A|B,1|2)", "#-1 LAYOUT OPTION GROW: ARGUMENT OUT OF RANGE")]
	[Arguments("box(x,,20,{{width:3}})", "#-1 LAYOUT OPTIONS: EXPECTED A KEY IN DOUBLE QUOTES AT CHARACTER 2")]
	[Arguments("box(x,,20,{{\"pad\":#-1 NO}})", "#-1 LAYOUT OPTIONS: EXPECTED A VALUE AT CHARACTER 8")]
	[Arguments("box(x,,20,{{\"pad\":1 \"title\":\"left\"}})", "#-1 LAYOUT OPTIONS: EXPECTED , OR } AT CHARACTER 10")]
	[Arguments("datacolumns({{\"delim\":\"%r\",\"grow\":\"1|2\"}},A%r1,B%r2)", "#-1 LAYOUT OPTION GROW: INVALID ARGUMENT")]
	public async Task ABadArgumentIsRefused(string code, string error)
		=> await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(error);
}
