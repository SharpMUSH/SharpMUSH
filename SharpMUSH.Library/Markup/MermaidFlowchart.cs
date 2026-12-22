using System.Text.RegularExpressions;
using MarkupString.Layout;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Markup;

/// <summary>
/// The part of Mermaid's flowchart syntax <c>graph()</c> and <c>mermaid_json()</c> read: the <c>flowchart</c> or
/// <c>graph</c> header and its direction, nodes with a label in <c>[ ]</c>, <c>( )</c> or <c>{ }</c>, the edges
/// <c>--&gt;</c>, <c>---</c>, <c>-.-&gt;</c> and <c>==&gt;</c>, and an edge label written <c>--&gt;|text|</c>.
/// Statements end at a <c>;</c> outside a label or at a line break, and a statement starting <c>%%</c> is a comment. Ids
/// ignore case, as the graph functions' names do, so two that differ only by case are refused. Anything else is
/// refused with the line it is on, rather than drawn with parts missing: <c>click</c> above all, since a link
/// written by whoever sent the text would be a command link the author never wrote.
/// </summary>
public static partial class MermaidFlowchart
{
	/// <summary>A node: its id, the label it was given (null for none) and its shape.</summary>
	public sealed record Node(string Id, string? Label, GraphShape Shape);

	/// <summary>An edge, its label (null for none) and how it is drawn.</summary>
	public sealed record Edge(string From, string To, string? Label, GraphLine Line);

	/// <summary>A flowchart: the way it runs, its nodes in the order first named, and its edges in order.</summary>
	public sealed record Chart(GraphDirection Direction, IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

	/// <summary>What a statement this reader does not take answers, with its line.</summary>
	public static string Unsupported(int line) => $"#-1 MERMAID: UNSUPPORTED AT LINE {line}";

	/// <summary>The flowchart <paramref name="text"/> writes, or <see cref="Unsupported"/> for the first statement it cannot read.</summary>
	public static Result<Chart> Parse(string text)
	{
		var statements = Statements(text).ToList();
		if (statements.Count == 0) return new Error<string>(Unsupported(1));

		var (headerLine, header) = statements[0];
		if (HeaderPattern().Match(header) is not { Success: true } headerMatch) return new Error<string>(Unsupported(headerLine));

		var direction = headerMatch.Groups["dir"].Value.ToUpperInvariant() switch
		{
			"LR" => GraphDirection.Right,
			"RL" => GraphDirection.Left,
			"BT" => GraphDirection.Up,
			_ => GraphDirection.Down,
		};

		var nodes = new List<Node>();
		var edges = new List<Edge>();
		foreach (var (line, statement) in statements.Skip(1))
		{
			if (!ReadStatement(statement, nodes, edges)) return new Error<string>(Unsupported(line));
		}

		return new Chart(direction, nodes, edges);
	}

	/// <summary>Each statement with the line it starts on, comments and blanks left out.</summary>
	private static IEnumerable<(int Line, string Text)> Statements(string text)
	{
		var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		for (var i = 0; i < lines.Length; i++)
		{
			foreach (var statement in Pieces(lines[i]).Select(piece => piece.Trim())
				.Where(statement => statement.Length > 0 && !statement.StartsWith("%%", StringComparison.Ordinal)))
				yield return (i + 1, statement);
		}
	}

	/// <summary>
	/// A line cut at each <c>;</c> outside a label: one in <c>[ ]</c>, <c>( )</c>, <c>{ }</c>, <c>| |</c> or quotes is the
	/// label's. Only the bracket a label opened with closes it, so other brackets inside it are text, and so is a quote
	/// that does not start the label's text.
	/// </summary>
	private static IEnumerable<string> Pieces(string line)
	{
		var start = 0;
		char? open = null;
		var depth = 0;
		var textAt = -1; // where the open label's text starts
		var quoted = false;
		var piped = false;
		for (var i = 0; i < line.Length; i++)
		{
			var c = line[i];
			// A quote is quoting only outside a label, or where it opens a label's text (A["x ] y"]); else it is text.
			if (c == '"' && (quoted || (open is null && !piped) || i == textAt)) quoted = !quoted;
			else if (quoted) continue;
			else if (open is { } opener)
			{
				if (c == opener) depth++;
				else if (c == Closer(opener) && --depth == 0) open = null;
			}
			else if (c == '|')
			{
				piped = !piped;
				textAt = i + 1;
			}
			else if (piped) continue;
			else if (c is '[' or '(' or '{')
			{
				open = c;
				depth = 1;
				textAt = i + 1;
			}
			else if (c == ';')
			{
				yield return line[start..i];
				start = i + 1;
			}
		}
		yield return line[start..];
	}

	private static char Closer(char opener) => opener switch { '[' => ']', '(' => ')', _ => '}' };

	/// <summary>A chain of nodes joined by edges, added to <paramref name="nodes"/> and <paramref name="edges"/>; false when it is not one.</summary>
	private static bool ReadStatement(string statement, List<Node> nodes, List<Edge> edges)
	{
		var position = 0;
		if (ReadNode(statement, ref position, nodes) is not { } from) return false;

		while (true)
		{
			SkipSpaces(statement, ref position);
			if (position == statement.Length) return true;
			if (EdgePattern().Match(statement, position) is not { Success: true } edge || edge.Index != position) return false;
			position += edge.Length;

			var line = edge.Groups["arrow"].Value switch
			{
				"---" => GraphLine.Plain,
				"-.->" => GraphLine.Dotted,
				"==>" => GraphLine.Thick,
				_ => GraphLine.Arrow,
			};
			var label = edge.Groups["label"].Success ? Unquote(edge.Groups["label"].Value) : null;

			if (ReadNode(statement, ref position, nodes) is not { } to) return false;
			edges.Add(new Edge(from, to, label is { Length: > 0 } ? label : null, line));
			from = to;
		}
	}

	/// <summary>The id of the node at <paramref name="position"/>, recorded in <paramref name="nodes"/>, or null when none is there.</summary>
	private static string? ReadNode(string statement, ref int position, List<Node> nodes)
	{
		SkipSpaces(statement, ref position);
		if (NodePattern().Match(statement, position) is not { Success: true } match || match.Index != position) return null;
		position += match.Length;

		var id = match.Groups["id"].Value;
		var (label, shape) = match.Groups["box"].Success ? (match.Groups["box"].Value, GraphShape.Box)
			: match.Groups["round"].Success ? (match.Groups["round"].Value, GraphShape.Round)
			: match.Groups["diamond"].Success ? (match.Groups["diamond"].Value, GraphShape.Diamond)
			: ((string?)null, GraphShape.Box);

		// A graph's names ignore case, so two ids that differ only by case would be one node: refused rather than merged.
		var index = nodes.FindIndex(node => string.Equals(node.Id, id, StringComparison.OrdinalIgnoreCase));
		if (index >= 0 && nodes[index].Id != id) return null;
		if (index < 0) nodes.Add(new Node(id, label is null ? null : Unquote(label), shape));
		else if (label is not null) nodes[index] = new Node(id, Unquote(label), shape);
		return id;
	}

	private static void SkipSpaces(string text, ref int position)
	{
		while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
	}

	private static string Unquote(string text)
	{
		var trimmed = text.Trim();
		return trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"' ? trimmed[1..^1] : trimmed;
	}

	[GeneratedRegex(@"^(?:flowchart|graph)(?:\s+(?<dir>TD|TB|BT|LR|RL))?$", RegexOptions.IgnoreCase)]
	private static partial Regex HeaderPattern();

	// A label holds no bracket of its own kind, so a nested shape such as ((circle)) or [[subroutine]] is refused.
	[GeneratedRegex(@"\G(?<id>[A-Za-z0-9_]+)(?:\[(?<box>[^\[\]]*)\]|\((?<round>[^()]*)\)|\{(?<diamond>[^{}]*)\})?(?![\[({])")]
	private static partial Regex NodePattern();

	[GeneratedRegex(@"\G\s*(?<arrow>-\.->|==>|-->|---)(?:\|(?<label>[^|]*)\|)?")]
	private static partial Regex EdgePattern();
}
