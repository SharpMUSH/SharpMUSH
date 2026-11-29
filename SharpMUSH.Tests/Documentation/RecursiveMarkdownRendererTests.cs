using SharpMUSH.Library.Markup;
namespace SharpMUSH.Tests.Documentation;

// These assertions are about the ANSI byte stream the terminal renderer produces. ToString() used
// to be that stream; it is the plain text now, so they name the format.
public class RecursiveMarkdownRendererTests
{
	private const string ESC = "\u001b";
	private const string Bold = "\u001b[1m";
	private const string Underlined = "\u001b[4m";
	private static string Foreground(byte r, byte g, byte b) => $"\u001b[38;2;{r};{g};{b}m";

	/// <summary>What a telnet reader is sent: each tone in <paramref name="palette"/>'s colour, as the rendering worker sends it.</summary>
	private static string Telnet(MString rendered, ThemePalette? palette = null) =>
		ToneMarkup.ForTelnet(rendered, palette).Render(MarkupFormat.Ansi);

	private static ThemePalette Nord() =>
		ThemePalette.TryParse("nord", out var nord, out _) ? nord! : throw new InvalidOperationException("nord does not read");

	/// <summary>
	/// Help and wiki text is rendered once and sent to every kind of client. A table is laid out by its
	/// own spacing, and a Pueblo client reads the stream as HTML, where runs of spaces collapse and a
	/// proportional font ignores every column width, so the layout has to say what it is; the portal
	/// draws the table itself.
	/// </summary>
	[Test]
	public async Task RenderTable_IsPreformattedForPuebloAndATableInHtml()
	{
		var markdown = "| a | b |\n|---|---|\n| 1 | 2 |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.Render(MarkupFormat.Pueblo)).Contains("<BR>")
			.Because("a Pueblo client after xch_mode=purehtml breaks a row only at <BR>");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<table");
	}

	[Test]
	public async Task RenderCodeBlock_IsPreformatted()
	{
		var markdown = "```\nthink hello\n  indented\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		var html = result.Render(MarkupFormat.Html);

		await Assert.That(html).Contains("<pre");
		await Assert.That(html).Contains("  indented")
			.Because("the indentation is the code, and inside the region it survives");
		await Assert.That(result.Render(MarkupFormat.Pueblo)).Contains("<BR>\n")
			.Because("a Pueblo client after xch_mode=purehtml breaks a line only at <BR>");
	}

	/// <summary>Prose around them is ordinary text, and ends its lines the way the format does.</summary>
	[Test]
	public async Task RenderProse_IsNotPreformatted()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("Hello, world!");

		await Assert.That(result.Render(MarkupFormat.Html)).DoesNotContain("<pre");
	}

	[Test]
	public async Task RenderPlainText_ShouldWork()
	{
		var markdown = "Hello, world!";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Hello, world!");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("Hello, world!");
	}

	/// <summary>
	/// Markdig keeps the blank line that ends a list inside the list, on its last item, so the document
	/// has to look there for it as well as between the two blocks.
	/// </summary>
	[Test]
	[Arguments("Before.\n\n- one\n- two\n\nAfter.", "Before.\n\n* one\n* two\n\nAfter.")]
	[Arguments("1. one\n2. two\n\nAfter.", "1. one\n2. two\n\nAfter.")]
	[Arguments("- one\n  - inner\n\nAfter.", "* one\n  * inner\n\nAfter.")]
	[Arguments("- one\n\n- two\n\nAfter.", "* one\n* two\n\nAfter.")]
	[Arguments("- one\n\n\nAfter.", "* one\n\n\nAfter.")]
	[Arguments("> - quoted\n\nAfter.", "  * quoted\n\nAfter.")]
	[Arguments("- one\n\n> After.", "* one\n\n  After.")]
	[Arguments("- one\n- two\n\n- three", "* one\n* two\n* three")]
	public async Task RenderList_KeepsTheBlankLineAfterIt(string markdown, string expected)
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task RenderBoldText_ShouldApplyMarkup()
	{
		var markdown = "This is **bold** text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is bold text");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-strong\"");

		var fullString = Telnet(result);
		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
		await Assert.That(AnsiStream.SetsForeground(fullString, 255, 255, 255)).IsFalse()
			.Because("bold is the reader's own text colour, never a fixed white a light theme can't show");
		var boldIndex = fullString.IndexOf("bold");
		var ansiIndex = fullString.IndexOf(Bold);
		await Assert.That(ansiIndex).IsLessThan(boldIndex);
	}

	/// <summary>
	/// Output that never reaches the rendering worker, such as <c>render()</c> or the Discord bridge, keeps the bold:
	/// it is plain markup under the <c>strong</c> tone, not only the tone.
	/// </summary>
	[Test]
	public async Task RenderBoldText_StaysBoldWithoutTheRenderingWorker()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("**bold**");

		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 1)).IsTrue();
		await Assert.That(result.Render(MarkupFormat.Markdown)).IsEqualTo("**bold**");
	}

	[Test]
	public async Task RenderItalicText_ShouldApplyMarkup()
	{
		var markdown = "This is *italic* text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		// italic is rendered as bold in this implementation
		await Assert.That(result.ToPlainText()).IsEqualTo("This is italic text");

		var fullString = Telnet(result);
		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
		await Assert.That(AnsiStream.SetsForeground(fullString, 255, 255, 255)).IsFalse();
		var italicIndex = fullString.IndexOf("italic");
		var ansiIndex = fullString.IndexOf(Bold);
		await Assert.That(ansiIndex).IsLessThan(italicIndex);
	}

	[Test]
	public async Task RenderTable_WithMaxWidth_ShouldConstrainColumns()
	{
		var markdown = @"| Column1 | Column2 | Column3 |
| --- | --- | --- |
| A | B | C |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown, maxWidth: 50);

		var plainText = result.ToPlainText();
		var lines = plainText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		foreach (var line in lines)
		{
			await Assert.That(line.Length).IsLessThanOrEqualTo(50);
		}

		await Assert.That(plainText.Contains("Column1")).IsTrue();
		await Assert.That(plainText.Contains("Column2")).IsTrue();
		await Assert.That(plainText.Contains("Column3")).IsTrue();
	}

	[Test]
	public async Task RenderTable_WithAlignment_ShouldUseAlignFunction()
	{
		var markdown = @"| Left | Center | Right |
| :--- | :---: | ---: |
| L1 | C1 | R1 |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		var plainText = result.ToPlainText();
		await Assert.That(plainText.Length).IsGreaterThan(0);

		await Assert.That(plainText.Contains("Left")).IsTrue();
		await Assert.That(plainText.Contains("Center")).IsTrue();
		await Assert.That(plainText.Contains("Right")).IsTrue();
		await Assert.That(plainText.Contains("L1")).IsTrue();
		await Assert.That(plainText.Contains("C1")).IsTrue();
		await Assert.That(plainText.Contains("R1")).IsTrue();

		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 2)).IsTrue();
	}

	/// <summary>
	/// A bullet list renders one item per line with a faint marker, matching
	/// <see cref="RenderOrderedList_ShouldHaveFaintNumbers"/> immediately below.
	///
	/// <para>It used to join the items with ", " and emit no marker, so a markdown bullet list came
	/// out as "Item 1, Item 2" — in helpfiles, in <c>@wiki</c> pages, and in <c>+help</c> topics.
	/// The old expectation was asserted here without a rationale, two lines from the ordered branch
	/// that has always rendered one per line.</para>
	/// </summary>
	[Test]
	public async Task RenderList_WithBullets_RendersOnePerLine()
	{
		var markdown = "- Item 1\n- Item 2";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("* Item 1\n* Item 2");
	}

	[Test]
	public async Task RenderOrderedList_NumbersEachItem()
	{
		var markdown = "1. First\n2. Second";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("1. First\n2. Second");
	}

	[Test]
	public async Task RenderList_WrappedItem_HangsUnderItsText()
	{
		static string[] Lines(string markdown) => SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, maxWidth: 16).ToPlainText().Split('\n');

		await Assert.That(Lines("* one two three four five six")).IsEquivalentTo(["* one two three", "  four five six"]);
		await Assert.That(Lines("10. ten\n11. eleven words that wrap")).IsEquivalentTo(["10. ten", "11. eleven words", "    that wrap"]);
	}

	[Test]
	public async Task RenderHeading1_ShouldHaveUnderlineAndBold()
	{
		var markdown = "# Heading 1";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Heading 1");
		var fullString = Telnet(result);
		await Assert.That(AnsiStream.Sets(fullString, 4)).IsTrue();
		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
		await Assert.That(fullString.Contains("Heading 1")).IsTrue();
	}

	[Test]
	public async Task RenderHeading2_ShouldHaveUnderlineAndBold()
	{
		var markdown = "## Heading 2";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Heading 2");
		var fullString = Telnet(result);
		await Assert.That(AnsiStream.Sets(fullString, 4)).IsTrue();
		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
		await Assert.That(fullString.Contains("Heading 2")).IsTrue();
	}

	[Test]
	public async Task RenderHeading3_ShouldHaveUnderline()
	{
		var markdown = "### Heading 3";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Heading 3");
		var fullString = result.Render(MarkupFormat.Ansi);
		await Assert.That(AnsiStream.Sets(fullString, 4)).IsTrue();
		await Assert.That(fullString.Contains("Heading 3")).IsTrue();
	}

	[Test]
	public async Task RenderCodeBlock_ShouldPreserveContent()
	{
		var markdown = "```\ncode line 1\ncode line 2\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).Contains("code line 1");
		await Assert.That(result.ToPlainText()).Contains("code line 2");
		await Assert.That(result.Render(MarkupFormat.Ansi).Contains(ESC)).IsTrue();
	}

	[Test]
	public async Task RenderCodeBlock_UnlabeledFenced_ShouldApplyBackground()
	{
		var markdown = "```\nhello world\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).Contains("hello world");
		await Assert.That(AnsiStream.SetsBackground(result.Render(MarkupFormat.Ansi), 45, 45, 45)).IsTrue();
	}

	[Test]
	public async Task RenderInlineCode_ShouldPreserveContent()
	{
		var markdown = "This is `inline code` here";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is inline code here");
		await Assert.That(Telnet(result).Contains(ESC)).IsTrue();
	}

	[Test]
	public async Task RenderInlineCode_IsTheInfoTone()
	{
		var markdown = "Use `name()` to get the name";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Use name() to get the name");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-info\"")
			.Because("the portal colours it from the reader's theme, light or dark");
		await Assert.That(AnsiStream.SetsForeground(Telnet(result), 0x9C, 0xDC, 0xFE)).IsFalse();

		var nord = Nord();
		var colour = MarkupText.Wrap(AnsiTheme.Paint(nord[ThemeRole.Info]!.Value), "x").Render(MarkupFormat.Ansi);
		await Assert.That(Telnet(result, nord)).Contains(colour[..colour.IndexOf('x')] + "name()")
			.Because("a telnet reader's @theme decides the colour");
	}

	[Test]
	public async Task RenderQuote_ShouldIndent()
	{
		var markdown = "> This is a quote";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		var plainText = result.ToPlainText();
		await Assert.That(plainText).IsEqualTo("  This is a quote");
	}

	[Test]
	public async Task RenderLink_ShouldShowTextAndUrl()
	{
		var markdown = "[Link Text](https://example.com)";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Link Text");
		var fullString = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullString).Contains("https://example.com");
		await Assert.That(fullString).Contains("\u001b]8;;");
	}

	[Test]
	public async Task RenderTable_ColumnsTakeTheirWidestCell()
	{
		var markdown = @"| A | Bee |
|---|---|
| 1 | 2 |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("A   | Bee\n---------\n1   | 2");
	}

	[Test]
	public async Task RenderList_NestedList_IndentsUnderItsItem()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("* one\n  * inner\n* two");

		await Assert.That(result.ToPlainText()).IsEqualTo("* one\n  * inner\n* two");
	}

	/// <summary>
	/// A code block in a list item sits under the item's text with its own indentation, one line per
	/// line: its lines are padded to the width beside the marker, not the whole width, so none wraps.
	/// </summary>
	[Test]
	[Arguments("* one\n  ```\n  {\n    \"a\": 1\n  }\n  ```", "* one\n    {\n      \"a\": 1\n    }")]
	[Arguments("* one\n  ```json\n  {\n    \"a\": 1\n  }\n  ```", "* one\n    {\n      \"a\": 1\n    }")]
	[Arguments("* one\n  * two\n    ```json\n    {\n      \"a\": 1\n    }\n    ```", "* one\n  * two\n      {\n        \"a\": 1\n      }")]
	[Arguments("  ```\n  {\n    \"a\": 1\n  }\n  ```", "  {\n    \"a\": 1\n  }")]
	public async Task RenderList_CodeBlockInAnItem_KeepsOneLinePerLine(string markdown, string expected)
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(string.Join("\n", result.ToPlainText().Split('\n').Select(line => line.TrimEnd()))).IsEqualTo(expected);
	}

	/// <summary>The two table examples in <c>help rendermarkdown()</c>, as printed there.</summary>
	[Test]
	public async Task RenderTable_HelpExamples()
	{
		var small = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(
			"| Name | Age |\n|------|-----|\n| Alice | 30 |\n| Bob | 25 |");
		var narrow = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(
			"| Topic | Summary |\n|---|---|\n| @lock | Sets a lock on an object, which decides who may pass it. |", maxWidth: 40);

		await Assert.That(small.ToPlainText()).IsEqualTo("Name  | Age\n-----------\nAlice | 30\nBob   | 25");
		await Assert.That(narrow.ToPlainText()).IsEqualTo(
			"Topic | Summary\n" + new string('-', 40) + "\n@lock | Sets a lock on an object, which\n      | decides who may pass it.");
	}

	[Test]
	public async Task RenderTable_DefaultWidthIs78()
	{
		var markdown = @"| Column 1 | Column 2 | Column 3 |
|---|---|---|
| A | B | C |";

		var resultDefault = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);
		var linesDefault = resultDefault.ToPlainText().Split('\n', StringSplitOptions.RemoveEmptyEntries);

		var result78 = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown, maxWidth: 78);
		var lines78 = result78.ToPlainText().Split('\n', StringSplitOptions.RemoveEmptyEntries);

		await Assert.That(linesDefault[0].Length).IsEqualTo(lines78[0].Length);
		await Assert.That(resultDefault.ToPlainText()).IsEqualTo(result78.ToPlainText());
	}

	[Test]
	public async Task RenderHtml_BoldTag_ShouldApplyMarkup()
	{
		var markdown = "This is <b>bold</b> text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is bold text");
		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 1)).IsTrue();
	}

	[Test]
	public async Task RenderHtml_ItalicTag_ShouldApplyMarkup()
	{
		var markdown = "This is <i>italic</i> text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is italic text");
		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 3)).IsTrue();
	}

	[Test]
	public async Task RenderHtml_UnderlineTag_ShouldApplyMarkup()
	{
		var markdown = "This is <u>underlined</u> text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is underlined text");
		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 4)).IsTrue();
	}

	[Test]
	public async Task RenderHtml_FontColorTag_ShouldApplyMarkup()
	{
		var markdown = @"This is <font color=""red"">red</font> text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is red text");
		await Assert.That(AnsiStream.SetsForeground(result.Render(MarkupFormat.Ansi), 255, 0, 0)).IsTrue();
	}

	[Test]
	public async Task RenderHtml_SpanWithStyle_ShouldApplyMarkup()
	{
		var markdown = @"This is <span style=""color: #FF0000"">red</span> text";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("This is red text");
		await Assert.That(AnsiStream.SetsForeground(result.Render(MarkupFormat.Ansi), 255, 0, 0)).IsTrue();
	}

	[Test]
	public async Task RenderHtml_BrTag_ShouldRenderAsNewline()
	{
		// <br> is a self-closing void element within a paragraph
		var markdown = "Line one<br>Line two";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("Line one\nLine two");
	}

	[Test]
	public async Task RenderHtmlBlock_ShouldPreserveContent()
	{
		// <div> is a block-level tag, parsed as HtmlBlock by Markdig.
		// HtmlBlock is a LeafBlock — Markdig doesn't recurse into it, so the
		// raw HTML is passed through as-is.
		var markdown = "<div>block content</div>";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("<div>block content</div>");
	}

	[Test]
	public async Task RenderCodeBlock_WithJsonLanguage_ShouldApplyAnsiColours()
	{
		var markdown = "```json\n{\"hello\": 42}\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);
		var ansi = result.Render(MarkupFormat.Ansi);

		await Assert.That(result.ToPlainText().Trim()).Contains("hello");
		await Assert.That(result.ToPlainText().Trim()).Contains("42");

		await Assert.That(ansi.Contains(ESC)).IsTrue();

		// The opening brace must appear without an immediately preceding ANSI colour code.
		await Assert.That(ansi).Contains("{");
		// The brace must NOT be inside an ANSI colour sequence — it should appear either right
		// after the 2-space indent or right after a reset code, never inside a colour span.
		await Assert.That(ansi).DoesNotContain(Foreground(0xFF, 0x87, 0x00) + "{");
	}

	[Test]
	public async Task RenderCodeBlock_WithPythonLanguage_ShouldApplyAnsiColours()
	{
		var markdown = "```python\ndef hello():\n    return 42\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).Contains("def");
		await Assert.That(result.ToPlainText()).Contains("hello");

		await Assert.That(result.Render(MarkupFormat.Ansi).Contains(ESC)).IsTrue();
	}

	[Test]
	public async Task RenderCodeBlock_WithUnknownLanguage_ShouldRenderLikeAnUnlabeledFence()
	{
		// A tag neither the softcode highlighter nor ColorCode recognises (```text, ```gdscript, ...)
		// gets no *syntax* colouring, but it is still a fenced code block and must keep the same
		// code background as an unlabeled fence — otherwise labelling a block for indexing purposes
		// would silently change how it looks in-game.
		var markdown = "```xyz_unknown_language\nsome code here\n```";
		var unlabeled = "```\nsome code here\n```";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);
		var unlabeledResult = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(unlabeled);

		await Assert.That(result.ToPlainText().Trim()).Contains("some code here");
		await Assert.That(AnsiStream.SetsBackground(result.Render(MarkupFormat.Ansi), 45, 45, 45)).IsTrue();
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo(unlabeledResult.Render(MarkupFormat.Ansi));
	}

	[Test]
	public async Task RenderCodeBlock_WithNoLanguageTag_ShouldFallBackToPlainText()
	{
		// indented code block (no language tag)
		var markdown = "    plain indented code";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText().Trim()).Contains("plain indented code");
		await Assert.That(result.Render(MarkupFormat.Ansi).Contains(ESC)).IsFalse();
	}

	[Test]
	public async Task RenderHelpTopicLink_ShouldCreateCommandLink()
	{
		// bare [topic] with no URL definition is parsed by HelpTopicInlineParser
		// into a command LinkInline whose URL is "help <topic>".
		var markdown = "See [newbie2] for more.";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("See help newbie2 for more.");

		// It is a command link: HTML renders xch_cmd (not href), ANSI has no OSC 8 link.
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("xch_cmd=\"help newbie2\"");
		await Assert.That(result.Render(MarkupFormat.Ansi)).DoesNotContain("]8;;");
	}

	[Test]
	public async Task RenderRegularLink_ShouldBeNavigationLink()
	{
		// an explicit [text](url) link is a navigation link, not a command.
		var markdown = "[Site](https://example.com)";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.Render(MarkupFormat.Html)).Contains("href=\"https://example.com\"");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("target=\"_blank\"");
		await Assert.That(result.Render(MarkupFormat.Html)).DoesNotContain("xch_cmd");
	}

	[Test]
	public async Task RenderLink_WithTitle_CarriesHint()
	{
		// markdown link title becomes the link hint (HTML title / xch_hint / MXP HINT).
		var markdown = "[Site](https://example.com \"Open the site\")";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.Render(MarkupFormat.Html)).Contains("title=\"Open the site\"");
	}

	[Test]
	public async Task RenderHelpTopicLink_NormalLinkUnchanged()
	{
		// [text](url) must NOT be treated as a help topic link
		var markdown = "See [topic](https://example.com) for more.";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("See topic for more.");
		await Assert.That(result.Render(MarkupFormat.Ansi)).Contains("https://example.com");
		await Assert.That(result.Render(MarkupFormat.Ansi)).DoesNotContain("help topic");
	}

	[Test]
	public async Task RenderTable_WithEmptyHeaders_ShouldBeWithoutBorders()
	{
		// table whose header row has all empty cells (like the COMMANDS list)
		var markdown =
			"|              |              |\n" +
			"|--------------|--------------|  \n" +
			"| CmdA         | CmdB         |\n" +
			"| CmdC         | CmdD         |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);
		var plainText = result.ToPlainText();

		await Assert.That(plainText).DoesNotContain("|");
		await Assert.That(plainText).Contains("CmdA");
		await Assert.That(plainText).Contains("CmdB");
		await Assert.That(plainText).Contains("CmdC");
		await Assert.That(plainText).Contains("CmdD");
	}

	[Test]
	public async Task RenderTable_WithNonEmptyHeaders_ShouldHaveBorders()
	{
		// table whose header row has cell content (should keep bordered format)
		var markdown =
			"| Col1 | Col2 |\n" +
			"|------|------|\n" +
			"| A    | B    |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);
		var plainText = result.ToPlainText();

		await Assert.That(plainText).Contains("|");
		await Assert.That(plainText).Contains("Col1");
		await Assert.That(plainText).Contains("Col2");
		await Assert.That(plainText).Contains("A");
		await Assert.That(plainText).Contains("B");
	}

	[Test]
	public async Task RenderHeading_H1_ShouldApplyBoldUnderlineInTheReadersColour()
	{
		var markdown = "# test";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("test");

		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-strong\"");
		var ansi = Telnet(result);
		await Assert.That(AnsiStream.Sets(ansi, 1)).IsTrue();
		await Assert.That(AnsiStream.Sets(ansi, 4)).IsTrue();
		await Assert.That(AnsiStream.SetsForeground(ansi, 255, 255, 255)).IsFalse();
		var textIdx = ansi.IndexOf("test");
		await Assert.That(textIdx).IsGreaterThan(ansi.IndexOf(Bold));
		await Assert.That(textIdx).IsGreaterThan(ansi.IndexOf(Underlined));
	}

	[Test]
	public async Task RenderHeading_H2_ShouldApplyBoldUnderlineInTheReadersColour()
	{
		var markdown = "## heading two";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("heading two");

		await Assert.That(result.Render(MarkupFormat.Html)).Contains("<span class=\"tone tone-strong\"");
		var ansi = Telnet(result);
		await Assert.That(AnsiStream.Sets(ansi, 1)).IsTrue();
		await Assert.That(AnsiStream.Sets(ansi, 4)).IsTrue();
		await Assert.That(AnsiStream.SetsForeground(ansi, 255, 255, 255)).IsFalse();
		var textIdx = ansi.IndexOf("heading two");
		await Assert.That(textIdx).IsGreaterThan(ansi.IndexOf(Bold));
		await Assert.That(textIdx).IsGreaterThan(ansi.IndexOf(Underlined));
	}

	[Test]
	public async Task RenderHeading_H3_ShouldApplyUnderlineWithoutBold()
	{
		var markdown = "### heading three";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("heading three");

		var ansi = Telnet(result);
		await Assert.That(AnsiStream.Sets(ansi, 4)).IsTrue();
		await Assert.That(AnsiStream.Sets(ansi, 1)).IsFalse();
		await Assert.That(AnsiStream.SetsForeground(ansi, 255, 255, 255)).IsFalse();
		var textIdx = ansi.IndexOf("heading three");
		await Assert.That(textIdx).IsGreaterThan(ansi.IndexOf(Underlined));
	}

	[Test]
	public async Task RenderHeading_H4_ShouldRenderPlainText()
	{
		var markdown = "#### heading four";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).IsEqualTo("heading four");
	}

	/// <summary>
	/// A level-1 heading is bold in the reader's own text colour (the <c>strong</c> tone), so it reads on a
	/// light theme as on a dark one; a game whose layout_theme sets a text colour sends that colour.
	/// </summary>
	[Test]
	public async Task MarkdownToMString_Header_BoldInTheThemesTextColour()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("# Section Title");

		var fullString = Telnet(result);

		await Assert.That(result.ToPlainText()).IsEqualTo("Section Title");
		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
		await Assert.That(AnsiStream.SetsForeground(fullString, 255, 255, 255)).IsFalse();

		var nord = Nord();
		var colour = System.Text.RegularExpressions.Regex.Match(
			MarkupText.Wrap(AnsiTheme.Paint(nord[ThemeRole.Foreground]!.Value), "x").Render(MarkupFormat.Ansi), @"38;2;(\d+);(\d+);(\d+)");
		byte Channel(int group) => byte.Parse(colour.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
		await Assert.That(AnsiStream.SetsForeground(Telnet(result, nord), Channel(1), Channel(2), Channel(3))).IsTrue()
			.Because("a reader's @theme gives the heading its text colour");
	}

	/// <summary>
	/// <c>**bold**</c> and <c>_italic_</c> must both produce ANSI equivalents —
	/// both map to the <c>strong</c> tone in this renderer.
	/// </summary>
	[Test]
	public async Task MarkdownToMString_BoldItalic_AnsiEquivalents()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("**bold** _italic_");

		var fullString = Telnet(result);
		var plainText = result.ToPlainText();

		await Assert.That(plainText.Contains("bold")).IsTrue();
		await Assert.That(plainText.Contains("italic")).IsTrue();
		await Assert.That(fullString.Contains("**")).IsFalse();
		await Assert.That(fullString.Contains("_italic_")).IsFalse();

		await Assert.That(AnsiStream.Sets(fullString, 1)).IsTrue();
	}

	/// <summary>
	/// A Markdown table must render as fixed-width aligned text:
	/// each line must stay within <c>maxWidth</c> and all cell values must appear.
	/// </summary>
	[Test]
	public async Task MarkdownToMString_Table_FixedWidthAligned()
	{
		var markdown = @"| Name    | Role   | Level |
| ---     | ---    | ---   |
| Arthas  | Paladin | 60   |
| Jaina   | Mage    | 58   |";

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, maxWidth: 60);

		var plainText = result.ToPlainText();
		var lines = plainText.Split('\n', System.StringSplitOptions.RemoveEmptyEntries);

		foreach (var line in lines)
			await Assert.That(line.Length).IsLessThanOrEqualTo(60);

		await Assert.That(plainText.Contains("Name")).IsTrue();
		await Assert.That(plainText.Contains("Arthas")).IsTrue();
		await Assert.That(plainText.Contains("Jaina")).IsTrue();

		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 2)).IsTrue();
	}

	/// <summary>
	/// Images in Markdown are not renderable as ANSI graphics in a terminal/MUSH
	/// context.  The renderer should emit a faint <c>[image: alt text]</c>
	/// placeholder so the reader at least knows an image was here.
	/// </summary>
	[Test]
	public async Task MarkdownToMString_Image_FallsBackToAltTextPlaceholder()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("![A cute cat](https://example.com/cat.jpg)", maxWidth: 78);

		var plainText = result.ToPlainText();
		await Assert.That(plainText).Contains("[image: A cute cat]");
	}

	/// <summary>
	/// An image with no alt text should still produce a sensible placeholder.
	/// </summary>
	[Test]
	public async Task MarkdownToMString_ImageNoAlt_FallsBackToImagePlaceholder()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("![](https://example.com/bg.png)", maxWidth: 78);

		var plainText = result.ToPlainText();
		await Assert.That(plainText).Contains("[image]");
	}

	/// <summary>
	/// A <c>[[Page Name]]</c> wiki link is followable under <c>@wiki</c>, because <c>@wiki</c> is how a
	/// terminal session navigates the wiki. The target the base renderer discards becomes the command.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_UnderWikiCommand_ShouldCreateCommandLink()
	{
		var renderer = new SharpMUSH.Implementation.Commands.WikiCommand.WikiCommandRenderer();

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("See [[Getting Started]] for details.", renderer);

		await Assert.That(result.ToPlainText()).IsEqualTo("See Getting Started for details.");

		// Command link, not navigation: xch_cmd rather than href, and no OSC 8 in the ANSI.
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("xch_cmd=\"@wiki main:getting_started\"");
		await Assert.That(result.Render(MarkupFormat.Html)).DoesNotContain("href=");
		await Assert.That(result.Render(MarkupFormat.Ansi)).DoesNotContain("]8;;");

		// Pueblo and MXP carry the same command; a plain telnet client still just sees underline.
		await Assert.That(result.Render(MarkupFormat.Pueblo)).Contains("XCH_CMD=\"@wiki main:getting_started\"");
		await Assert.That(result.Render(MarkupFormat.Mxp)).Contains("HREF=\"@wiki main:getting_started\"");
		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 4)).IsTrue();
	}

	/// <summary>
	/// The emitted reference is always fully qualified <c>namespace:category:slug</c> — the same grammar
	/// every <c>@wiki</c> listing prints — so it round-trips back to the page the link named.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_UnderWikiCommand_QualifiesNamespaceAndCategory()
	{
		var renderer = new SharpMUSH.Implementation.Commands.WikiCommand.WikiCommandRenderer();

		var namespaced = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("[[Help:Markdown Guide]]", renderer);
		await Assert.That(namespaced.ToPlainText()).IsEqualTo("Markdown Guide");
		await Assert.That(namespaced.Render(MarkupFormat.Html))
			.Contains("xch_cmd=\"@wiki help:markdown_guide\"");

		var categorised = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("[[Help:Guides:Getting Started]]", renderer);
		await Assert.That(categorised.Render(MarkupFormat.Html))
			.Contains("xch_cmd=\"@wiki help:guides:getting_started\"");
	}

	/// <summary>
	/// A content pack's full link, <c>[[Blinded|Main:blinded]]</c>, runs <c>@wiki main:blinded</c> and shows
	/// only its display text: <c>Main:</c> is read as the namespace, not as part of the page.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_UnderWikiCommand_FullMainLinkNamesTheMainPage()
	{
		var renderer = new SharpMUSH.Implementation.Commands.WikiCommand.WikiCommandRenderer();

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("See [[Blinded|Main:blinded]].", renderer);

		await Assert.That(result.ToPlainText()).IsEqualTo("See Blinded.");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("xch_cmd=\"@wiki main:blinded\"");
	}

	/// <summary>
	/// <c>[[Display Text|Target]]</c> keeps the author's wording on screen while the command still names
	/// the target page.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_UnderWikiCommand_KeepsDisplayTextAndTargetsTheLink()
	{
		var renderer = new SharpMUSH.Implementation.Commands.WikiCommand.WikiCommandRenderer();

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("[[Click here|Help:Markdown Guide]]", renderer);

		await Assert.That(result.ToPlainText()).IsEqualTo("Click here");
		await Assert.That(result.Render(MarkupFormat.Html))
			.Contains("xch_cmd=\"@wiki help:markdown_guide\"");
	}

	/// <summary>
	/// The shared renderer — the one <c>rendermarkdown()</c>, <c>rendermarkdowncustom()</c>, help and
	/// news all use — must not gain the command link: those surfaces hand their output to softcode that
	/// may present a wiki link however it likes, and none of them can navigate the wiki.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_ByDefault_IsStyledProseNotACommandLink()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("See [[Getting Started]] for details.");

		await Assert.That(result.ToPlainText()).IsEqualTo("See Getting Started for details.");
		await Assert.That(result.Render(MarkupFormat.Html)).DoesNotContain("xch_cmd");
		await Assert.That(result.Render(MarkupFormat.Html)).DoesNotContain("@wiki");
		await Assert.That(result.Render(MarkupFormat.Pueblo)).DoesNotContain("XCH_CMD");
		await Assert.That(AnsiStream.Sets(result.Render(MarkupFormat.Ansi), 4)).IsTrue();
	}

	/// <summary>
	/// A command link only replaces the styling; it never replaces the text. An empty display text is
	/// still nothing at all, and the ANSI a plain telnet client receives is byte-identical either way,
	/// because OSC 8 cannot express a command and is therefore not emitted for one.
	/// </summary>
	[Test]
	public async Task RenderWikiLink_UnderWikiCommand_AnsiIsUnchangedFromDefault()
	{
		var command = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("See [[Getting Started]] for details.",
				new SharpMUSH.Implementation.Commands.WikiCommand.WikiCommandRenderer());
		var standard = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown("See [[Getting Started]] for details.");

		await Assert.That(command.Render(MarkupFormat.Ansi)).IsEqualTo(standard.Render(MarkupFormat.Ansi));
	}
}

/// <summary>
/// These tests colour code blocks with a real <see cref="IMUSHCodeParser"/>'s semantic tokens, which
/// need the built-in function library but no world (<see cref="SyntaxOnlyParser"/>).
/// </summary>
public class RecursiveMarkdownRendererWithParserTests
{
	private const string ESC = "\u001b";

	[Test]
	public async Task RenderSharpCodeBlock_WithRealParser_ShouldApplyFunctionColour()
	{
		var markdown = "```sharp\nname(%#)\n```";
		var parser = SyntaxOnlyParser.Instance;

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, 78, parser);
		var ansi = result.Render(MarkupFormat.Ansi);

		await Assert.That(result.ToPlainText()).Contains("name");
		await Assert.That(result.ToPlainText()).Contains("%#");

		await Assert.That(ansi.Contains(ESC)).IsTrue();

		await Assert.That(AnsiStream.SetsForeground(ansi, 0xDC, 0xDC, 0xAA)).IsTrue();

		await Assert.That(AnsiStream.SetsForeground(ansi, 0x4F, 0xC1, 0xFF)).IsTrue();
	}

	/// <summary>
	/// The portal colours a help entry's <c>sharp</c> block by the tokens the terminal colours: each token a
	/// class the theme gives a colour, the prompt and untokenised text plain, every character kept.
	/// </summary>
	[Test]
	public async Task HelpHtml_SharpCodeBlock_MarksTheTerminalsTokens()
	{
		var markdown = "```sharp\n> think add(12,%#)\nadd(1,2)\n```";

		var html = SharpMUSH.Documentation.MarkdownToAsciiRenderer.HelpHtmlRenderer
			.RenderToHtml(markdown, _ => null, parser: SyntaxOnlyParser.Instance);

		await Assert.That(html).StartsWith("<pre><code class=\"language-sharp\">&gt; ");
		await Assert.That(html).Contains("\n<span class=\"sx-function sx-builtin\">add</span><span class=\"sx-depth-0\">(</span>");
		await Assert.That(html).Contains("<span class=\"sx-number\">12</span>");
		await Assert.That(html).Contains("<span class=\"sx-substitution\">%#</span>");
		await Assert.That(html).DoesNotContain("sx-text");
		await Assert.That(System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "")).TrimEnd())
			.IsEqualTo("> think add(12,%#)\nadd(1,2)");
	}

	[Test]
	public async Task HelpHtml_SharpCodeBlock_IsPlainWithoutAParser()
	{
		var html = SharpMUSH.Documentation.MarkdownToAsciiRenderer.HelpHtmlRenderer
			.RenderToHtml("```sharp\n> think add(1,2)\n```", _ => null);

		await Assert.That(html).DoesNotContain("sx-");
	}

	[Test]
	public async Task RenderSharpCodeBlock_WithRealParser_ShouldApplyObjectReferenceColour()
	{
		var markdown = "```sharp\nget(#1/ATTR)\n```";
		var parser = SyntaxOnlyParser.Instance;

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, 78, parser);

		await Assert.That(result.ToPlainText()).Contains("get");
		await Assert.That(result.ToPlainText()).Contains("#1");

		await Assert.That(result.Render(MarkupFormat.Ansi).Contains(ESC)).IsTrue();
	}

	[Test]
	public async Task RenderCommandLines_WithRealParser_EmitsAnsi()
	{
		var markdown = """
			# SharpMUSH Command Highlighting Demo

			```sharp
			&CHECKS me=@assert [orflags(%#,Wr)]; @break [gt(words(lwho()),%0)]
			&CMD1 me=$cmd *: @include me/CHECKS; @pemit %#=You passed.
			&CMD2 me=$othercmd *: @include me/CHECKS; @@ Do something else...
			```
			""";

		var parser = SyntaxOnlyParser.Instance;

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, 78, parser);
		var ansi = result.Render(MarkupFormat.Ansi);

		await Assert.That(result.ToPlainText()).Contains("@assert");
		await Assert.That(result.ToPlainText()).Contains("@break");
		await Assert.That(result.ToPlainText()).Contains("@pemit");

		await Assert.That(ansi.Contains(ESC)).IsTrue();
	}

	[Test]
	public async Task RenderSyntaxHighlightingDemo_WithRealParser_EmitsAnsi()
	{
		var markdown = """
			# Syntax Highlighting Demo

			## SharpMUSH code (```sharp tag)
			```sharp
			name(%#)
			get(#1/ATTR)
			%q<myvar>
			```

			## JSON (```json tag)
			```json
			{"hello": 42, "active": true}
			```

			## Python (```python tag)
			```python
			def greet(name):
			    return "Hello, " + name
			```

			## Plain (no tag — fallback)
			```
			var x = 42;
			var y = 100;
			```
			""";

		var parser = SyntaxOnlyParser.Instance;

		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
			.RenderMarkdown(markdown, 78, parser);
		var ansi = result.Render(MarkupFormat.Ansi);

		await Assert.That(result.ToPlainText()).Contains("name");
		await Assert.That(result.ToPlainText()).Contains("hello");
		await Assert.That(result.ToPlainText()).Contains("def");

		await Assert.That(ansi.Contains(ESC)).IsTrue();

		await Assert.That(AnsiStream.SetsForeground(ansi, 0xDC, 0xDC, 0xAA)).IsTrue();
	}

	/// <summary>
	/// Every shipped helpfile is rendered through the real <c>IMUSHCodeParser</c>, which is the only
	/// path that exercises the ```sharp softcode highlighter. A block tagged ```sharp whose contents
	/// the tokeniser cannot handle would otherwise blow up in-game on a <c>help</c> lookup with
	/// nothing in CI to catch it, so this pins that all of them survive a render.
	/// </summary>
	[Test]
	public async Task RenderHelpfiles_WithRealParser_ShouldNotThrow()
	{
		var helpDir = FindHelpfilesDirectory();
		if (helpDir is null) return; // running outside the repo

		var parser = SyntaxOnlyParser.Instance;
		var files = Directory.EnumerateFiles(helpDir, "*.md", SearchOption.AllDirectories).Order().ToList();

		await Assert.That(files).IsNotEmpty();

		foreach (var file in files)
		{
			var markdown = await File.ReadAllTextAsync(file);

			var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper
				.RenderMarkdown(markdown, 78, parser);

			await Assert.That(result.ToPlainText()).IsNotEmpty().Because($"{Path.GetFileName(file)} rendered empty");
		}
	}

	private static string? FindHelpfilesDirectory()
	{
		var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
		while (dir is not null)
		{
			var candidate = Path.Join(dir.FullName, "SharpMUSH.Documentation", "Helpfiles", "SharpMUSH");
			if (Directory.Exists(candidate)) return candidate;
			dir = dir.Parent;
		}
		return null;
	}

	/// <summary>~~text~~ is struck through, and a client that draws no strike-through reads the text alone.</summary>
	[Test]
	public async Task RenderStrikethrough_StrikesTheTextAndDropsTheTildes()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("a ~~b~~ c");

		await Assert.That(result.ToPlainText()).IsEqualTo("a b c");
		await Assert.That(result.Render(MarkupFormat.Ansi)).Contains("\u001b[9m");
	}

	/// <summary>
	/// A soft break is one space. The next line's indentation is not more of it: a list item's wrapped
	/// line read "holding the  scene.close".
	/// </summary>
	[Test]
	[Arguments("- holding the\n  `scene.close` permission", "holding the scene.close permission")]
	[Arguments("- bare\n  gives you two", "bare gives you two")]
	[Arguments("one\n   two", "one two")]
	public async Task RenderSoftBreak_IsOneSpaceWhateverTheNextLinesIndent(string markdown, string expected)
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown(markdown);

		await Assert.That(result.ToPlainText()).Contains(expected);
	}

	/// <summary>A line after a &lt;br&gt; keeps its indentation: the help index lines its entries up with it.</summary>
	[Test]
	public async Task RenderBreakTag_KeepsTheNextLinesIndent()
	{
		var result = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("  one<br>\n  two");

		await Assert.That(result.ToPlainText()).Contains("\n  two");
	}
}
