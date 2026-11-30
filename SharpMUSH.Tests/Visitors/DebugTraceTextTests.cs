using SharpMUSH.Implementation.Visitors;

namespace SharpMUSH.Tests.Visitors;

/// <summary>
/// DEBUG and VERBOSE lines in theme colours: the text is PennMUSH's line unchanged, and the colours are tone spans
/// the reader's theme fills in, never fixed colours.
/// </summary>
public class DebugTraceTextTests
{
	private static string Html(MString text) => text.Render(MarkupFormat.Html);

	[Test]
	public async Task Entered_KeepsPennMushText()
	{
		var line = DebugTraceText.Entered(SyntaxOnlyParser.Instance, 17, "  ", "[mul(add(1,2),3)]");

		await Assert.That(line.ToPlainText()).IsEqualTo("#17!   [mul(add(1,2),3)] :");
	}

	[Test]
	public async Task Returned_KeepsPennMushText()
	{
		var line = DebugTraceText.Returned(SyntaxOnlyParser.Instance, 17, " ", "add(1,2)", "3");

		await Assert.That(line.ToPlainText()).IsEqualTo("#17!  add(1,2) => 3");
	}

	[Test]
	public async Task Command_KeepsPennMushText()
	{
		var line = DebugTraceText.Command(SyntaxOnlyParser.Instance, 17, "@pemit me=[add(1,2)]");

		await Assert.That(line.ToPlainText()).IsEqualTo("#17] @pemit me=[add(1,2)]");
	}

	[Test]
	public async Task Brackets_TakeTheToneOfTheirDepth()
	{
		var html = Html(DebugTraceText.Entered(SyntaxOnlyParser.Instance, 17, "", "[mul(add(1,2),3)]"));

		await Assert.That(html).Contains("tone-yellow\" color=\"11\">[</span>");
		await Assert.That(html).Contains("tone-purple\" color=\"5\">(</span>");
		await Assert.That(html).Contains("tone-cyan\" color=\"14\">(</span>");
		await Assert.That(html).Contains("tone-cyan\" color=\"14\">)</span>");
		await Assert.That(html).Contains("tone-yellow\" color=\"11\">]</span>");
	}

	[Test]
	public async Task Parts_AreToned()
	{
		var html = Html(DebugTraceText.Returned(SyntaxOnlyParser.Instance, 17, "", "add(%0,1)", "2"));

		await Assert.That(html).Contains("tone-muted\" color=\"8\">#17!</span>");
		await Assert.That(html).Contains("tone-primary\" color=\"12\">add</span>");
		await Assert.That(html).Contains("tone-green\" color=\"10\">%0</span>");
		await Assert.That(html).Contains("tone-muted\" color=\"8\"> =&gt;</span>");
	}

	[Test]
	public async Task ErrorResult_IsInTheErrorTone()
	{
		var html = Html(DebugTraceText.Returned(SyntaxOnlyParser.Instance, 17, "", "nosuch()", "#-1 FUNCTION (NOSUCH) NOT FOUND"));

		await Assert.That(html).Contains("tone-error\" color=\"9\">#-1 FUNCTION (NOSUCH) NOT FOUND</span>");
	}

	[Test]
	public async Task VerboseCommand_ColoursTheCommandWord()
	{
		var html = Html(DebugTraceText.Command(SyntaxOnlyParser.Instance, 17, "@pemit me=hi"));

		await Assert.That(html).Contains("tone-muted\" color=\"8\">#17]</span>");
		await Assert.That(html).Contains("tone-secondary\" color=\"13\">@pemit</span>");
	}

	[Test]
	public async Task LongCode_IsSentWithoutColour()
	{
		var code = "add(" + new string('1', 5000) + ",1)";
		var line = DebugTraceText.Entered(SyntaxOnlyParser.Instance, 17, "", code);

		await Assert.That(Html(line)).DoesNotContain("tone-primary");
		await Assert.That(line.ToPlainText()).IsEqualTo($"#17! {code} :");
	}
}
