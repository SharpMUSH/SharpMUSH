using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Softcode;
using Range = SharpMUSH.Library.Models.Range;

namespace SharpMUSH.Documentation.MarkdownToAsciiRenderer;

/// <summary>
/// One line of a <c>sharp</c> fenced code block, split into the <c>&gt; </c> prompt a helpfile example
/// starts with and the softcode after it, with the softcode's semantic tokens. The terminal
/// (<see cref="RecursiveMarkdownRenderer"/>) and the portal (<see cref="HelpHtmlRenderer"/>) colour the
/// same tokens, and paint each matched <c>(</c>/<c>)</c>, <c>[</c>/<c>]</c> and <c>{</c>/<c>}</c> pair in
/// the colour of its nesting depth.
/// </summary>
/// <param name="Prompt">The leading spaces and <c>&gt; </c>, or empty.</param>
/// <param name="Code">The rest of the line.</param>
/// <param name="Tokens">The tokens of <paramref name="Code"/>, in order, on line 0.</param>
/// <param name="Brackets">
/// The matched delimiters of <paramref name="Code"/>, by offset, as <c>@examine</c> finds them
/// (<see cref="SoftcodeLayout.ComputeDelimiterDepths"/>): an opener and its closer share a depth.
/// </param>
public sealed record SharpCodeLine(
	string Prompt,
	string Code,
	IReadOnlyList<SemanticToken> Tokens,
	IReadOnlyList<SoftcodeDelimiter> Brackets)
{
	/// <summary>
	/// Tokenises <paramref name="line"/>. A line after a <c>&gt; </c> prompt, or one whose code starts
	/// with <c>&amp;</c> (attribute) or <c>@</c> (command), is a command as typed: its first word is the
	/// command, and what follows is read as the command's arguments, each side of a top-level <c>=</c>
	/// on its own. An attribute's value that starts with <c>@</c> is an action list. A line starting with <c>$</c> or <c>^</c> is an attribute's pattern and the action
	/// list after its <c>:</c>. Anything else is a function expression.
	/// </summary>
	public static SharpCodeLine Parse(IMUSHCodeParser parser, string line)
	{
		var trimmed = line.TrimStart();
		var prompt = trimmed.StartsWith("> ") ? line[..(line.Length - trimmed.Length + 2)] : string.Empty;
		var code = line[prompt.Length..];
		var first = code.TrimStart() is { Length: > 0 } rest ? rest[0] : '\0';
		var tokens = new List<SemanticToken>();
		var brackets = new List<SoftcodeDelimiter>();
		var reader = new Reader(parser, code, tokens, brackets);
		switch (first)
		{
			case '$' or '^':
				reader.PatternAndActions(0, code.Length);
				break;
			case '&' or '@':
				reader.Command(0, code.Length);
				break;
			case not '\0' when prompt.Length > 0:
				reader.Command(0, code.Length);
				break;
			default:
				reader.Expression(0, code.Length);
				break;
		}
		return Line(prompt, code, tokens, brackets);
	}

	/// <summary><paramref name="code"/> read as a function expression, as DEBUG traces one.</summary>
	public static SharpCodeLine ParseExpression(IMUSHCodeParser parser, string code)
	{
		var tokens = new List<SemanticToken>();
		var brackets = new List<SoftcodeDelimiter>();
		new Reader(parser, code, tokens, brackets).Expression(0, code.Length);
		return Line(string.Empty, code, tokens, brackets);
	}

	/// <summary><paramref name="code"/> read as one command as typed, as VERBOSE traces one.</summary>
	public static SharpCodeLine ParseCommand(IMUSHCodeParser parser, string code)
	{
		var tokens = new List<SemanticToken>();
		var brackets = new List<SoftcodeDelimiter>();
		new Reader(parser, code, tokens, brackets).Command(0, code.Length);
		return Line(string.Empty, code, tokens, brackets);
	}

	private static SharpCodeLine Line(string prompt, string code, List<SemanticToken> tokens, List<SoftcodeDelimiter> brackets) =>
		new(prompt, code, tokens
			.OrderBy(t => t.Range.Start.Line)
			.ThenBy(t => t.Range.Start.Character)
			.ToList(), brackets.OrderBy(b => b.Offset).ToList());

	/// <summary>Reads the parts of one line, adding each part's tokens at its place in the line.</summary>
	private sealed class Reader(IMUSHCodeParser parser, string code, List<SemanticToken> tokens, List<SoftcodeDelimiter> brackets)
	{
		private Func<string, SoftcodeCallKind>? classifier;

		/// <summary>
		/// One command: the command word (through its switches), then its arguments. <c>"</c>, <c>:</c>,
		/// <c>;</c> and <c>\</c> are commands of one character (say, pose, semipose, emit).
		/// </summary>
		public void Command(int start, int end)
		{
			start = SkipSpaces(start, end);
			if (start >= end)
			{
				return;
			}

			var wordEnd = code[start] is '"' or ':' or ';' or '\\'
				? start + 1
				: WordEnd(start, end);
			var word = code[start..wordEnd];
			if (word == "@@")
			{
				// A comment: nothing after it is read.
				Add(start, code[start..end], SemanticTokenType.Comment, SemanticTokenModifier.None);
				return;
			}
			Add(start, word, SemanticTokenType.Command, SemanticTokenModifier.None);

			var equals = TopLevel('=', wordEnd, end);
			if (equals < 0)
			{
				Expression(wordEnd, end);
				return;
			}

			Expression(wordEnd, equals);
			Add(equals, "=", SemanticTokenType.Operator, SemanticTokenModifier.None);
			var value = SkipSpaces(equals + 1, end);
			switch (word.StartsWith('&') && value < end ? code[value] : '\0')
			{
				case '$' or '^':
					PatternAndActions(value, end);
					break;
				case '@':
					Actions(value, end);
					break;
				default:
					Expression(equals + 1, end);
					break;
			}
		}

		/// <summary>
		/// A <c>$</c>-command or <c>^</c>-listen attribute: the pattern up to the first unescaped
		/// <c>:</c> (as the engine splits it, brackets or not), then the action list.
		/// </summary>
		public void PatternAndActions(int start, int end)
		{
			start = SkipSpaces(start, end);
			var colon = UnescapedColon(start + 1, end);
			if (colon < 0)
			{
				Expression(start, end);
				return;
			}

			Add(start, code[start..colon], SemanticTokenType.String, SemanticTokenModifier.None);
			Add(colon, ":", SemanticTokenType.Operator, SemanticTokenModifier.None);
			Actions(colon + 1, end);
		}

		/// <summary>An action list: commands separated by top-level <c>;</c>.</summary>
		private void Actions(int from, int end)
		{
			while (from <= end)
			{
				var semicolon = TopLevel(';', from, end);
				var stop = semicolon < 0 ? end : semicolon;
				Command(from, stop);
				if (semicolon < 0)
				{
					break;
				}
				Add(semicolon, ";", SemanticTokenType.Operator, SemanticTokenModifier.None);
				from = semicolon + 1;
			}
		}

		/// <summary>The text from <paramref name="start"/> to <paramref name="end"/> as a function expression.</summary>
		public void Expression(int start, int end)
		{
			start = SkipSpaces(start, end);
			if (start >= end)
			{
				return;
			}

			var text = MarkupText.Plain(code[start..end]);
			classifier ??= SoftcodeLayout.ClassifierFor(parser);
			foreach (var bracket in SoftcodeLayout.ComputeDelimiterDepths(parser.Tokenize(text), classifier))
			{
				brackets.Add(bracket with { Offset = start + bracket.Offset });
			}

			foreach (var token in parser.GetSemanticTokens(text, ParseType.Function))
			{
				if (token.Range.Start.Line != 0 || token.Range.End.Line != 0)
				{
					continue;
				}
				tokens.Add(token with
				{
					Range = new Range
					{
						Start = new Position(0, start + token.Range.Start.Character),
						End = new Position(0, start + token.Range.End.Character)
					}
				});
			}
		}

		private void Add(int at, string text, SemanticTokenType type, SemanticTokenModifier modifiers) =>
			tokens.Add(new SemanticToken
			{
				Range = new Range { Start = new Position(0, at), End = new Position(0, at + text.Length) },
				TokenType = type,
				Modifiers = modifiers,
				Text = text
			});

		private int SkipSpaces(int start, int end)
		{
			while (start < end && char.IsWhiteSpace(code[start]))
			{
				start++;
			}
			return start;
		}

		/// <summary>The end of the command word: the first space or <c>=</c>.</summary>
		private int WordEnd(int start, int end)
		{
			var at = start;
			while (at < end && !char.IsWhiteSpace(code[at]) && code[at] != '=')
			{
				at++;
			}
			return at;
		}

		/// <summary>The first <c>:</c> not escaped by a backslash, or -1.</summary>
		private int UnescapedColon(int start, int end)
		{
			for (var at = start; at < end; at++)
			{
				if (code[at] == '\\')
				{
					at++;
				}
				else if (code[at] == ':')
				{
					return at;
				}
			}
			return -1;
		}

		/// <summary>
		/// The first <paramref name="wanted"/> outside every bracket, brace and parenthesis and not
		/// escaped, or -1.
		/// </summary>
		private int TopLevel(char wanted, int start, int end)
		{
			var depth = 0;
			for (var at = start; at < end; at++)
			{
				switch (code[at])
				{
					case '\\':
						at++;
						break;
					case '[' or '{' or '(':
						depth++;
						break;
					case ']' or '}' or ')' when depth > 0:
						depth--;
						break;
					default:
						if (depth == 0 && code[at] == wanted)
						{
							return at;
						}
						break;
				}
			}
			return -1;
		}
	}
}
