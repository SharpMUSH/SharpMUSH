using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>What a command given <c>/then</c> says when its right side names nothing to run afterwards.</summary>
	private const string ThenNeedsACommand = "What do you want to run afterwards? Put it after the last comma.";

	/// <summary>
	/// The right side of a command given <c>/then</c>, split at its last comma outside braces, brackets and
	/// parentheses: what comes before it, and the command list to run afterwards, as written. None when
	/// there is no such comma, or nothing to run after it.
	/// </summary>
	private static (MString Before, MString After)? SplitThen(MString text)
	{
		var raw = text.Text;
		var depth = 0;
		var split = -1;
		for (var index = 0; index < raw.Length; index++)
		{
			switch (raw[index])
			{
				case '\\' or '%':
					index++;
					break;
				case '{' or '[' or '(':
					depth++;
					break;
				case '}' or ']' or ')' when depth > 0:
					depth--;
					break;
				case ',' when depth == 0:
					split = index;
					break;
			}
		}

		if (split < 0) return null;
		var after = text.Substring(split + 1, raw.Length - split - 1);
		return string.IsNullOrWhiteSpace(UnbraceCommands(after).Text) ? null : (text.Substring(0, split), after);
	}

	/// <summary>
	/// <paramref name="text"/> without its outer spaces and without the braces at its top level, as a command
	/// argument split without evaluation loses them. Braces inside brackets or a function's parentheses belong
	/// to that call and stay.
	/// </summary>
	private static MString Unbrace(MString text) => Unbrace(text, wholeCommandsOnly: false);

	/// <summary>
	/// <paramref name="text"/>, a command list, without the braces round a whole command: <c>{a;b}; c</c> is
	/// <c>a;b; c</c>. Braces inside a command, as in <c>@if x={a;b}</c>, belong to it and stay.
	/// </summary>
	private static MString UnbraceCommands(MString text) => Unbrace(text, wholeCommandsOnly: true);

	private static MString Unbrace(MString text, bool wholeCommandsOnly)
	{
		var raw = text.Text;
		var start = 0;
		var end = raw.Length;
		while (start < end && raw[start] == ' ') start++;
		while (end > start && raw[end - 1] == ' ') end--;

		var kept = new List<(int Start, int Length)>();
		var depth = 0;
		var nested = 0;
		var from = start;
		var open = start;
		// Whether only spaces lie between the start of a command and the character read.
		var atCommandStart = true;
		var opensCommand = false;
		for (var index = start; index < end; index++)
		{
			var character = raw[index];
			switch (character)
			{
				case '\\' or '%':
					index++;
					break;
				case '[' or '(' when depth == 0:
					nested++;
					break;
				case ']' or ')' when depth == 0 && nested > 0:
					nested--;
					break;
				case '{' or '}' when nested > 0:
					break;
				case '{':
					if (depth++ == 0) (open, opensCommand) = (index, atCommandStart);
					break;
				case '}' when depth > 0:
					if (--depth == 0 && (!wholeCommandsOnly || opensCommand && EndsCommand(raw, index + 1, end)))
					{
						kept.Add((from, open - from));
						kept.Add((open + 1, index - open - 1));
						from = index + 1;
					}
					break;
			}

			if (depth > 0 || nested > 0) atCommandStart = false;
			else if (character == ';') atCommandStart = true;
			else if (character != ' ') atCommandStart = false;
		}

		if (kept.Count == 0) return text.Substring(start, end - start);
		kept.Add((from, end - from));
		return MarkupText.Concat(kept.Where(part => part.Length > 0).Select(part => text.Substring(part.Start, part.Length)));
	}

	/// <summary>Whether the command in <paramref name="raw"/> has nothing but spaces left from <paramref name="index"/> on.</summary>
	private static bool EndsCommand(string raw, int index, int end)
	{
		while (index < end && raw[index] == ' ') index++;
		return index >= end || raw[index] == ';';
	}

	/// <summary>The state a <c>/then</c> command list runs with: the caller's, with how many runs it followed as %0.</summary>
	private static ParserState ThenState(ParserState state, int count)
		=> state.ForAttributeArguments(ArgumentList.Of(new CallState(count.ToString())));
}
