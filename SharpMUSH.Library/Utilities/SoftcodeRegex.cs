using SharpMUSH.Library.ParserInterfaces;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Library.Utilities;

/// <summary>
/// Builds the regular expressions whose pattern text came from softcode.
/// </summary>
/// <remarks>
/// <para>
/// Two reasons this is not <c>new Regex(...)</c> at the call site.
/// </para>
/// <para>
/// <b>A pattern must not be able to stop the game.</b> The command queue runs one entry at a time
/// (<c>UseDefaultThreadPool(tp =&gt; tp.MaxConcurrency = 1)</c>, so the queue keeps PennMUSH's FIFO
/// order), and .NET's backtracking engine has no bound of its own. A pattern like <c>(a+)+$</c> against
/// input that cannot match runs for exponential time, so anyone who can set an attribute could stop
/// every player's commands, not just their own. <see cref="MatchTimeout"/> turns that into a
/// <see cref="RegexMatchTimeoutException"/> for the one command that asked for it.
/// </para>
/// <para>
/// <b>Construction is the expensive part.</b> A LISTEN pattern or a wildcard <c>lattr</c> was compiled
/// fresh for every message; the same text now hands back the same instance. Bounded, because the
/// pattern text is player-supplied and an unbounded map keyed by it is a memory leak with a name.
/// </para>
/// </remarks>
public static class SoftcodeRegex
{
	/// <summary>
	/// How long one match may run. Long enough that no honest pattern over a line of MUSH text comes
	/// near it, short enough that hitting it is not itself the outage.
	/// </summary>
	public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

	/// <summary>
	/// How many compiled patterns to keep. The pattern text is player-supplied, so an unbounded map
	/// keyed by it is a memory leak with a name.
	/// </summary>
	public const int Capacity = 1024;

	private static readonly RecentPatterns Cache = new();

	/// <summary>How many are held. For the test that the bound holds under concurrent misses.</summary>
	public static int CachedCount => Cache.Count;

	/// <summary>
	/// The last <see cref="Capacity"/> patterns used. A new one always gets in, by pushing out the one
	/// used longest ago. <c>MemoryCache</c> with a size limit does not do this: once full it turns the new
	/// entry away and makes room later on another thread, so the pattern is compiled again on its next use.
	/// </summary>
	private sealed class RecentPatterns
	{
		private readonly Lock _gate = new();
		private readonly Dictionary<(string Pattern, RegexOptions Options), LinkedListNode<((string, RegexOptions) Key, Regex Regex)>> _nodes = [];
		private readonly LinkedList<((string, RegexOptions) Key, Regex Regex)> _recency = [];

		public int Count
		{
			get
			{
				lock (_gate) return _nodes.Count;
			}
		}

		public Regex? Find((string, RegexOptions) key)
		{
			lock (_gate)
			{
				if (!_nodes.TryGetValue(key, out var node)) return null;
				_recency.Remove(node);
				_recency.AddFirst(node);
				return node.Value.Regex;
			}
		}

		/// <summary>Keeps <paramref name="regex"/>, or returns the one another caller kept for the key first.</summary>
		public Regex Keep((string, RegexOptions) key, Regex regex)
		{
			lock (_gate)
			{
				if (_nodes.TryGetValue(key, out var kept)) return kept.Value.Regex;
				if (_nodes.Count >= Capacity && _recency.Last is { } oldest)
				{
					_recency.RemoveLast();
					_nodes.Remove(oldest.Value.Key);
				}

				_nodes[key] = _recency.AddFirst((key, regex));
				return regex;
			}
		}
	}

	/// <summary>
	/// A regex for <paramref name="pattern"/>, time-bounded and shared with other callers asking for
	/// the same text and options.
	/// </summary>
	/// <exception cref="ArgumentException">The pattern is not a valid regular expression.</exception>
	public static Regex Create(string pattern, RegexOptions options)
	{
		ExecutionBudget.Current?.ThrowIfExceeded();
		// A near-deadline pattern must not borrow the cache's longer timeout.
		if (ExecutionBudget.Current is { } budget && budget.Remaining < MatchTimeout)
			return new Regex(PcreSyntax.ToDotNet(pattern), options, TimeSpan.FromMilliseconds(Math.Max(1, budget.Remaining.TotalMilliseconds)));
		var key = (pattern, options);
		if (Cache.Find(key) is { } cached)
		{
			return cached;
		}

		// Built before it is stored so an invalid pattern throws to the caller, and so the constructor
		// never runs while the cache holds its lock. A concurrent miss on the same key builds a second
		// instance; the first one kept is handed to both callers.
		return Cache.Keep(key, new Regex(PcreSyntax.ToDotNet(pattern), options, MatchTimeout));
	}

	/// <summary>
	/// <paramref name="regex"/> against <paramref name="input"/>, where a pattern that cannot finish in
	/// <see cref="MatchTimeout"/> does not match.
	/// </summary>
	/// <remarks>
	/// For the engine's own matching — command discovery, listen patterns, sitelock, help search — where
	/// there is no player waiting on a result to be told anything. Bounding the match turned a hang into
	/// a <see cref="RegexMatchTimeoutException"/>, and an exception nobody catches on those paths is a
	/// different outage, not a fix: it would abort command matching rather than let the next pattern be
	/// tried. Softcode functions do NOT use this — they have an answer to give, and say
	/// <c>#-1 REGEXP TIMEOUT</c>.
	/// </remarks>
	public static bool IsMatch(Regex regex, string input)
	{
		try
		{
			return regex.IsMatch(input);
		}
		catch (RegexMatchTimeoutException)
		{
			return false;
		}
	}

	/// <summary><see cref="IsMatch"/>, for the callers that need the groups. Null when it timed out.</summary>
	public static Match? Match(Regex regex, string input)
	{
		try
		{
			return regex.Match(input);
		}
		catch (RegexMatchTimeoutException)
		{
			return null;
		}
	}

	/// <summary>
	/// A regex for a MUSH wildcard pattern, matching what PennMUSH's <c>wild_match_test</c>
	/// (<c>src/wild.c</c>) does with the same pattern: whole-string, case-insensitive, one capture
	/// register per <c>*</c> or <c>?</c>, and <c>\</c> making the next character literal.
	/// </summary>
	/// <remarks>
	/// A single glob is linear no matter what it is matched against. Two or more can backtrack
	/// polynomially — a subject the pattern cannot match has to be re-split every way before the engine
	/// gives up, which measured at 2.3 seconds for six stars over sixty characters — so those, and only
	/// those, get the non-backtracking engine and its linear guarantee. It costs about half again as
	/// much per match, which is worth paying to remove seconds and not worth paying on the <c>tes*</c>
	/// that nearly every real pattern is. <c>Compiled</c> is dropped when it applies, the two being
	/// mutually exclusive.
	/// </remarks>
	/// <param name="caseSensitive">
	/// PennMUSH takes this as an argument: <c>quick_wild</c> passes 0, so a $-command, an @listen and
	/// grab() are all case-insensitive, and that is the default here. <c>grep_util</c> passes 1 unless
	/// the caller used the "i" variant, so wildgrep asks for true.
	/// </param>
	public static Regex Wildcard(string wildcardPattern, RegexOptions options = RegexOptions.None,
		bool caseSensitive = false)
	{
		var pattern = MushText.Glob.ToRegex(wildcardPattern);

		if (!caseSensitive)
		{
			options |= RegexOptions.IgnoreCase;
		}

		if (GlobGroups(pattern) >= 2)
		{
			options = (options & ~RegexOptions.Compiled) | RegexOptions.NonBacktracking;
		}

		return Create(pattern, options);
	}

	/// <summary>
	/// The .NET group number for each PCRE group number of <paramref name="regex"/>: element <c>n</c> is
	/// the group PennMUSH calls <c>$n</c>. PCRE numbers every capturing group in the order its <c>(</c>
	/// opens; .NET numbers the unnamed ones first and the named ones after them, so they differ as soon
	/// as a named group precedes an unnamed one.
	/// </summary>
	/// <remarks>
	/// Found by scanning the pattern for the groups that capture. An unnamed group captures nothing
	/// where <c>n</c> (explicit capture) is on: set by <c>(?n)</c> to the end of the enclosing group, or
	/// by <c>(?n:</c> for its own, as both engines scope it. A pattern the scan cannot account for — a
	/// name used twice, anything that leaves the count short of .NET's — keeps .NET's numbering rather
	/// than a wrong mapping.
	/// </remarks>
	public static int[] PcreGroupNumbers(Regex regex) => PcreNumbering.GetValue(regex, ComputePcreGroupNumbers);

	private static readonly ConditionalWeakTable<Regex, int[]> PcreNumbering = new();

	private static int[] ComputePcreGroupNumbers(Regex regex)
	{
		var dotNet = regex.GetGroupNumbers();
		if (dotNet.Length == 1 || regex.Options.HasFlag(RegexOptions.ExplicitCapture)
				|| regex.Options.HasFlag(RegexOptions.IgnorePatternWhitespace))
		{
			return dotNet;
		}

		var pattern = regex.ToString();
		var numbers = new List<int> { 0 };
		var unnamed = 0;
		// Whether explicit capture is on, and what it was in each group still open.
		var explicitCapture = false;
		var enclosing = new Stack<bool>();
		for (var i = 0; i < pattern.Length; i++)
		{
			switch (pattern[i])
			{
				case '\\':
					i++;
					break;
				case '[':
					i = EndOfClass(pattern, i);
					break;
				case ')':
					if (enclosing.TryPop(out var outer)) explicitCapture = outer;
					break;
				case '(' when i + 1 < pattern.Length && pattern[i + 1] != '?':
					enclosing.Push(explicitCapture);
					if (!explicitCapture) numbers.Add(++unnamed);
					break;
				case '(':
					if (InlineOptions(pattern, i + 2, explicitCapture) is var (end, scoped, on))
					{
						if (scoped) enclosing.Push(explicitCapture);
						explicitCapture = on;
						i = end;
						continue;
					}

					enclosing.Push(explicitCapture);
					if (GroupName(pattern, i + 2) is not { } name) continue;
					if (name.Length == 0 || char.IsAsciiDigit(name[0])) return dotNet;
					numbers.Add(regex.GroupNumberFromName(name));
					break;
			}
		}

		return numbers.Count == dotNet.Length && numbers.Distinct().Count() == numbers.Count ? [.. numbers] : dotNet;
	}

	/// <summary>
	/// The inline options that start at <paramref name="start"/>, just past a <c>(?</c>: where they end
	/// (the <c>)</c> of <c>(?imnsx-imnsx)</c> or the <c>:</c> of <c>(?imnsx-imnsx:</c>), whether they open
	/// a group of their own, and whether explicit capture is on after them. Null when the <c>(?</c> is not
	/// inline options.
	/// </summary>
	private static (int End, bool Scoped, bool ExplicitCapture)? InlineOptions(string pattern, int start, bool explicitCapture)
	{
		var on = true;
		for (var i = start; i < pattern.Length; i++)
		{
			switch (pattern[i])
			{
				case '-':
					on = false;
					break;
				case 'n':
					explicitCapture = on;
					break;
				case 'i' or 'm' or 's' or 'x':
					break;
				case ')' or ':' when i > start:
					return (i, pattern[i] == ':', explicitCapture);
				default:
					return null;
			}
		}

		return null;
	}

	/// <summary>
	/// The name of a <c>(?&lt;name&gt;</c> or <c>(?'name'</c> group whose name starts at
	/// <paramref name="start"/>, or null when the <c>(?</c> there does not capture: a lookbehind, a
	/// comment, a non-capturing or atomic group, inline options. A balancing group names its first part.
	/// </summary>
	private static string? GroupName(string pattern, int start)
	{
		if (start >= pattern.Length) return null;
		var close = pattern[start] switch
		{
			'<' when start + 1 < pattern.Length && pattern[start + 1] is not ('=' or '!') => '>',
			'\'' => '\'',
			_ => '\0'
		};
		if (close == '\0') return null;

		var end = pattern.IndexOf(close, start + 1);
		if (end < 0) return null;
		var name = pattern[(start + 1)..end];
		var balance = name.IndexOf('-');
		return balance < 0 ? name : name[..balance];
	}

	/// <summary>The index of the <c>]</c> closing the character class that opens at <paramref name="open"/>.</summary>
	private static int EndOfClass(string pattern, int open)
	{
		var i = open + 1;
		if (i < pattern.Length && pattern[i] == '^') i++;
		if (i < pattern.Length && pattern[i] == ']') i++;
		var depth = 1;
		for (; i < pattern.Length; i++)
		{
			switch (pattern[i])
			{
				case '\\':
					i++;
					break;
				case '[' when pattern[i - 1] == '-':
					depth++;
					break;
				case ']' when --depth == 0:
					return i;
			}
		}

		return pattern.Length;
	}

	/// <summary>How many <c>*</c> the pattern turned into, counted on the translated form.</summary>
	private static int GlobGroups(string pattern) => pattern.AsSpan().Count(GlobGroup);

	private const string GlobGroup = "(.*?)";
}
