namespace SharpMUSH.Library.Services;

/// <summary>
/// Where a <see cref="DebugTrace"/> keeps what it shows instead of telling its watcher: the trace of one HTTP request
/// a portal application made, sent back with its response. It holds at most <see cref="MaxLines"/> lines and
/// <see cref="MaxCharacters"/> characters of plain text; past either it keeps nothing more and says so.
/// </summary>
public sealed class DebugTraceLog
{
	/// <summary>The most lines one log keeps.</summary>
	public const int MaxLines = 2000;

	/// <summary>The most characters one log keeps, all lines together.</summary>
	public const int MaxCharacters = 256 * 1024;

	private readonly Lock _lock = new();
	private readonly List<string> _lines = [];
	private readonly List<int> _outputs = [];
	private int _characters;

	/// <summary>The lines kept, oldest first.</summary>
	public IReadOnlyList<string> Lines
	{
		get
		{
			lock (_lock) return [.. _lines];
		}
	}

	/// <summary>
	/// For each of <see cref="Lines"/>, how many characters at its end are the output it reports (the <c>3</c> of
	/// <c>#17! add(1,2) =&gt; 3</c>); 0 when it reports none.
	/// </summary>
	public IReadOnlyList<int> Outputs
	{
		get
		{
			lock (_lock) return [.. _outputs];
		}
	}

	/// <summary>Whether a line was left out because the log was full.</summary>
	public bool Truncated { get; private set; }

	/// <summary>Keeps <paramref name="line"/>, as plain text, unless the log is full.</summary>
	public void Add(MString line) => Add(line, 0);

	/// <summary>
	/// Keeps <paramref name="line"/>, as plain text, unless the log is full; its last <paramref name="output"/>
	/// characters are the output it reports.
	/// </summary>
	public void Add(MString line, int output)
	{
		var text = line.ToPlainText();
		output = Math.Clamp(output, 0, text.Length);
		lock (_lock)
		{
			if (_lines.Count >= MaxLines || _characters + text.Length > MaxCharacters)
			{
				Truncated = true;
				return;
			}

			_lines.Add(text);
			_outputs.Add(output);
			_characters += text.Length;
		}
	}
}
