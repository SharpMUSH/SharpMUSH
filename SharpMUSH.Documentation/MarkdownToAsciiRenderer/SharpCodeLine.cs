using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

/// <summary>
/// One line of a <c>sharp</c> fenced code block, split into the <c>&gt; </c> prompt a helpfile example
/// starts with and the softcode after it, with the softcode's semantic tokens. The terminal
/// (<see cref="RecursiveMarkdownRenderer"/>) and the portal (<see cref="HelpHtmlRenderer"/>) colour the
/// same tokens.
/// </summary>
/// <param name="Prompt">The leading spaces and <c>&gt; </c>, or empty.</param>
/// <param name="Code">The rest of the line.</param>
/// <param name="Tokens">The tokens of <paramref name="Code"/>, in order, on line 0.</param>
public sealed record SharpCodeLine(string Prompt, string Code, IReadOnlyList<SemanticToken> Tokens)
{
	/// <summary>
	/// Tokenises <paramref name="line"/>. A line whose code starts with <c>&amp;</c> (attribute),
	/// <c>@</c> (command) or <c>$</c> (trigger pattern) is a command list; anything else is a function
	/// expression.
	/// </summary>
	public static SharpCodeLine Parse(IMUSHCodeParser parser, string line)
	{
		var trimmed = line.TrimStart();
		var prompt = trimmed.StartsWith("> ") ? line[..(line.Length - trimmed.Length + 2)] : string.Empty;
		var code = line[prompt.Length..];
		var first = code.TrimStart() is { Length: > 0 } rest ? rest[0] : '\0';
		var parseType = first is '&' or '@' or '$' ? ParseType.CommandList : ParseType.Function;
		var tokens = parser.GetSemanticTokens(MarkupText.Plain(code), parseType)
			.OrderBy(t => t.Range.Start.Line)
			.ThenBy(t => t.Range.Start.Character)
			.ToList();
		return new SharpCodeLine(prompt, code, tokens);
	}
}
