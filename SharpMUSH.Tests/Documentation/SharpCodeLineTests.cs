using SharpMUSH.Documentation.MarkdownToAsciiRenderer;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Documentation;

/// <summary>
/// A <c>sharp</c> line is read as the game reads it: after a <c>&gt; </c> prompt, or starting with
/// <c>&amp;</c> or <c>@</c>, the first word is a command and its arguments are softcode, so the command
/// word and the functions in its arguments are coloured, not left as text.
/// </summary>
public class SharpCodeLineTests
{
	private static IReadOnlyList<(string Text, SemanticTokenType Type)> Tokens(string line) =>
		SharpCodeLine.Parse(SyntaxOnlyParser.Instance, line).Tokens
			.Where(token => token.TokenType != SemanticTokenType.Text)
			.Select(token => (token.Text, token.TokenType))
			.ToList();

	[Test]
	public async Task PromptLine_ColoursTheCommandAndTheFunctionAfterIt()
	{
		var tokens = Tokens("> think discordlink(123)");

		await Assert.That(tokens).IsEquivalentTo(new[]
		{
			("think", SemanticTokenType.Command),
			("discordlink(", SemanticTokenType.Function),
			("123", SemanticTokenType.Number),
			(")", SemanticTokenType.Operator)
		});
	}

	[Test]
	public async Task PromptLine_ColoursIterationTokensAndRegisters()
	{
		var tokens = Tokens("> say iter(lnum(5), mul(add(%i0,#@),2))");

		await Assert.That(tokens[0]).IsEqualTo(("say", SemanticTokenType.Command));
		await Assert.That(tokens).Contains(("iter(", SemanticTokenType.Function));
		await Assert.That(tokens).Contains(("#@", SemanticTokenType.Substitution));
		await Assert.That(tokens).Contains(("i0", SemanticTokenType.Register));
	}

	[Test]
	public async Task EachParenthesisPairSharesItsDepth()
	{
		const string line = "> think add(1,mul(2,3))";
		var parsed = SharpCodeLine.Parse(SyntaxOnlyParser.Instance, line);
		var pairs = parsed.Brackets.Select(b => (parsed.Code[b.Offset], b.Depth)).ToList();

		await Assert.That(pairs).IsEquivalentTo(new[] { ('(', 0), ('(', 1), (')', 1), (')', 0) });
	}

	[Test]
	public async Task BracketsAndBracesShareTheDepthCount()
	{
		var parsed = SharpCodeLine.Parse(SyntaxOnlyParser.Instance, "&fn me=@pemit %#=[u(me/x,{a;b})]");
		var pairs = parsed.Brackets.Select(b => (parsed.Code[b.Offset], b.Depth)).ToList();

		await Assert.That(pairs).IsEquivalentTo(new[] { ('[', 0), ('(', 1), ('{', 2), ('}', 2), (')', 1), (']', 0) });
	}

	[Test]
	public async Task HighlightSharp_GivesAPairOneDepthClass()
	{
		var html = HelpHtmlRenderer.HighlightSharp("> think add(1,2)", SyntaxOnlyParser.Instance);

		await Assert.That(html).Contains("<span class=\"sx-depth-0\">(</span>");
		await Assert.That(html).Contains("<span class=\"sx-depth-0\">)</span>");
	}

	[Test]
	public async Task AttributeWithCommandPattern_ColoursThePatternAndEachAction()
	{
		var tokens = Tokens("&cmd me=$+foo *:@pemit %#=[u(me/fn,%0)];think hi");

		await Assert.That(tokens[0]).IsEqualTo(("&cmd", SemanticTokenType.Command));
		await Assert.That(tokens).Contains(("$+foo *", SemanticTokenType.String));
		await Assert.That(tokens).Contains(("@pemit", SemanticTokenType.Command));
		await Assert.That(tokens).Contains(("u(", SemanticTokenType.Function));
		await Assert.That(tokens).Contains(("think", SemanticTokenType.Command));
	}

	[Test]
	public async Task AttributeHoldingAnActionList_ColoursEachCommand()
	{
		var tokens = Tokens("&CHECKS me=@assert [orflags(%#,Wr)]; @break [gt(words(lwho()),%0)]");

		await Assert.That(tokens).Contains(("@assert", SemanticTokenType.Command));
		await Assert.That(tokens).Contains(("@break", SemanticTokenType.Command));
		await Assert.That(tokens).Contains(("lwho(", SemanticTokenType.Function));
	}

	[Test]
	[Arguments("> \"Hello [name(me)]", "\"")]
	[Arguments("> :waves.", ":")]
	[Arguments("> @pemit/silent %#=Hi", "@pemit/silent")]
	public async Task CommandWord_IsTheFirstWordOrTheOneCharacterShortcut(string line, string command) =>
		await Assert.That(Tokens(line)[0]).IsEqualTo((command, SemanticTokenType.Command));

	/// <summary>The engine splits a <c>$</c>-pattern at its first unescaped colon, brackets or not.</summary>
	[Test]
	public async Task CommandPattern_EndsAtTheFirstUnescapedColon()
	{
		var tokens = Tokens("&CMD me=$hello (\\: x:think done");

		await Assert.That(tokens).Contains(("$hello (\\: x", SemanticTokenType.String));
		await Assert.That(tokens).Contains(("think", SemanticTokenType.Command));
	}

	[Test]
	public async Task Comment_TakesTheRestOfItsCommand()
	{
		var tokens = Tokens("&CMD me=$hi:@@ add(1,2) %q0;think done");

		await Assert.That(tokens).Contains(("@@ add(1,2) %q0", SemanticTokenType.Comment));
		await Assert.That(tokens).DoesNotContain(("add(", SemanticTokenType.Function));
		await Assert.That(tokens).Contains(("think", SemanticTokenType.Command));
	}

	/// <summary>The portal swaps a block's text for this HTML, so every line of the block comes back, blank ones too.</summary>
	[Test]
	[Arguments("> think hi\n", 1)]
	[Arguments("> think hi\n\n", 2)]
	[Arguments("> think hi", 1)]
	public async Task HighlightSharp_KeepsEveryLine(string code, int newlines) =>
		await Assert.That(HelpHtmlRenderer.HighlightSharp(code, SyntaxOnlyParser.Instance).Count(c => c == '\n')).IsEqualTo(newlines);

	/// <summary>A line with no prompt that is not a command is output or an expression, never a command.</summary>
	[Test]
	[Arguments("You say, \"4 2 1 4 7\"")]
	[Arguments("iter(a b, ##)")]
	public async Task LineWithoutPrompt_HasNoCommand(string line) =>
		await Assert.That(Tokens(line).Select(token => token.Type)).DoesNotContain(SemanticTokenType.Command);

	/// <summary>Every token lies inside the code at the place its text is.</summary>
	[Test]
	[Arguments("> think discordlink(123)")]
	[Arguments("&cmd me=$+foo *:@pemit %#=[u(me/fn,%0)];think hi")]
	[Arguments("> @dolist lnum(3)=say ##")]
	public async Task TokensSitWhereTheirTextIs(string line)
	{
		var parsed = SharpCodeLine.Parse(SyntaxOnlyParser.Instance, line);

		foreach (var token in parsed.Tokens)
		{
			await Assert.That(parsed.Code.Substring(token.Range.Start.Character, token.Text.Length)).IsEqualTo(token.Text);
		}
	}
}
