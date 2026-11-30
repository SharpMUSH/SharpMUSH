using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Documentation.MarkdownToAsciiRenderer;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Visitors;

/// <summary>
/// The lines DEBUG and VERBOSE send, in theme colours (<see cref="ToneMarkup"/>): the <c>#17!</c> or <c>#17]</c>
/// marker and the <c>:</c> and <c>=&gt;</c> between the parts muted, the code coloured as a <c>sharp</c> code
/// block is (function names, commands, substitutions), each matched bracket pair in its depth's colour and in
/// bold, and the result in bold, or in the error colour when it is an error (<c>#-1 …</c>).
/// </summary>
/// <remarks>
/// The plain text is the line PennMUSH sends, character for character: colour is only ever added, so a reader
/// without colour, or who cannot tell two colours apart, reads the same line, with the nesting in its
/// indentation and every bracket where it was.
/// </remarks>
internal static class DebugTraceText
{
	/// <summary>Code longer than this is sent without colour: each traced call would read it again.</summary>
	private const int LongestColouredCode = 4096;

	private static readonly ThemeRole[] BracketDepthRoles = [ThemeRole.Yellow, ThemeRole.Purple, ThemeRole.Cyan];

	private static readonly Ansi Bold = Ansi.Create(bold: true);

	/// <summary><c>#17! [add(1,2)] :</c>, a function call about to be evaluated.</summary>
	public static MString Entered(IMUSHCodeParser parser, int dbref, string indent, string expression) =>
		MarkupText.Concat([Marker(parser, $"#{dbref}!"), MarkupText.Plain(" " + indent), Expression(parser, expression),
			Muted(parser, " :")]);

	/// <summary><c>#17! [add(1,2)] =&gt; 3</c>, a function call and what it returned.</summary>
	public static MString Returned(IMUSHCodeParser parser, int dbref, string indent, string expression, string result) =>
		MarkupText.Concat([Marker(parser, $"#{dbref}!"), MarkupText.Plain(" " + indent), Expression(parser, expression),
			Muted(parser, " =>"), MarkupText.Plain(" "), Result(parser, result)]);

	/// <summary><c>#17] @pemit me=hi</c>, a command about to run (VERBOSE).</summary>
	public static MString Command(IMUSHCodeParser parser, int dbref, string command) =>
		MarkupText.Concat([Marker(parser, $"#{dbref}]"), MarkupText.Plain(" "),
			Code(parser, command, command.Length > LongestColouredCode ? null : SharpCodeLine.ParseCommand(parser, command))]);

	private static MString Expression(IMUSHCodeParser parser, string expression) =>
		Code(parser, expression, expression.Length > LongestColouredCode ? null : SharpCodeLine.ParseExpression(parser, expression));

	private static MString Marker(IMUSHCodeParser parser, string marker) => Muted(parser, marker);

	private static MString Muted(IMUSHCodeParser parser, string text) => Toned(parser, ThemeRole.Muted, text);

	private static MString Result(IMUSHCodeParser parser, string result) =>
		result.StartsWith("#-", StringComparison.Ordinal)
			? Toned(parser, ThemeRole.Error, result)
			: result.Length == 0 ? MarkupText.Empty : MarkupText.Wrap(Bold, result);

	/// <summary>
	/// <paramref name="code"/> with each token in its tone and each matched bracket in its depth's tone; plain when
	/// <paramref name="line"/> is null.
	/// </summary>
	private static MString Code(IMUSHCodeParser parser, string code, SharpCodeLine? line)
	{
		if (line is null || code.Length == 0) return MarkupText.Plain(code);

		var roles = new ThemeRole?[code.Length];
		var bold = new bool[code.Length];
		foreach (var (token, role) in line.Tokens.Select(token => (token, RoleOf(token.TokenType))).Where(pair => pair.Item2 is not null))
		{
			var end = Math.Min(token.Range.End.Character, code.Length);
			for (var at = Math.Max(token.Range.Start.Character, 0); at < end; at++) roles[at] = role;
		}
		foreach (var bracket in line.Brackets.Where(bracket => bracket.Offset >= 0 && bracket.Offset < code.Length))
		{
			roles[bracket.Offset] = BracketDepthRoles[Math.Max(bracket.Depth, 0) % BracketDepthRoles.Length];
			bold[bracket.Offset] = true;
		}

		var palette = Palette(parser);
		var parts = new List<MString>();
		var start = 0;
		for (var at = 1; at <= code.Length; at++)
		{
			if (at < code.Length && roles[at] == roles[start] && bold[at] == bold[start]) continue;
			var text = MarkupText.Plain(code[start..at]);
			var toned = roles[start] is { } role ? ToneMarkup.Build(role, text, Fallback(palette, role)) : text;
			parts.Add(bold[start] ? MarkupText.Wrap(Bold, toned) : toned);
			start = at;
		}
		return MarkupText.Concat(parts);
	}

	/// <summary>
	/// The tone a token is painted in, as a <c>sharp</c> code block colours it; null leaves it in the reader's own
	/// colour. Brackets are left to their depth.
	/// </summary>
	private static ThemeRole? RoleOf(SemanticTokenType type) => type switch
	{
		SemanticTokenType.Function => ThemeRole.Primary,
		SemanticTokenType.UserFunction => ThemeRole.Tertiary,
		SemanticTokenType.Command or SemanticTokenType.Keyword => ThemeRole.Secondary,
		SemanticTokenType.Substitution or SemanticTokenType.Register => ThemeRole.Green,
		SemanticTokenType.ObjectReference => ThemeRole.Link,
		SemanticTokenType.EscapeSequence => ThemeRole.Warning,
		SemanticTokenType.Comment or SemanticTokenType.Operator or SemanticTokenType.AnsiCode => ThemeRole.Muted,
		_ => null,
	};

	private static MString Toned(IMUSHCodeParser parser, ThemeRole role, string text)
	{
		var palette = Palette(parser);
		return ToneMarkup.Build(role, MarkupText.Plain(text), Fallback(palette, role));
	}

	private static ThemeColor? Fallback(ThemePalette? palette, ThemeRole role) => palette?[role] ?? ToneMarkup.Standard(role);

	/// <summary>The game's <c>layout_theme</c> palette, which a reader with no theme of their own is sent.</summary>
	private static ThemePalette? Palette(IMUSHCodeParser parser) =>
		parser.ServiceProvider.GetService<IHouseLookService>()?.Palette;
}
