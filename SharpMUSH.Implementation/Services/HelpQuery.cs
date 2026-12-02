using Markdig;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Services.Interfaces;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpMUSH.Implementation.Services;

/// <summary>One help entry a <see cref="HelpQuery"/> matched, with the fragment of its text that shows why.</summary>
/// <param name="Topic">The entry's name, as <c>help</c> lists it.</param>
/// <param name="Snippet">About ten words around the matches, each match underlined.</param>
public sealed record HelpQueryMatch(string Topic, MString Snippet);

/// <summary>
/// PennMUSH's <c>help/query</c>: a full-text query in SQLite FTS5's syntax, run over the text of each help entry.
/// </summary>
/// <remarks>
/// <para>
/// A query is one or more phrases. A phrase is a word, or several words in quote marks, and a <c>*</c> after it
/// makes its last word a prefix. Phrases next to each other must all match, and bind tighter than any operator;
/// <c>NOT</c>, <c>AND</c> and <c>OR</c> (upper case, tightest first) combine them, and parentheses group them.
/// <c>NEAR(phrase phrase ..., N)</c> matches when every phrase is found with at most <c>N</c> words (10 when left
/// out) between the end of the first and the start of the last.
/// </para>
/// <para>
/// Words are read as FTS5's default tokenizer reads them: runs of letters and digits, compared without case or
/// accents, so <c>@trigger</c> is the word <c>trigger</c>. A bare word may hold other characters here (FTS5 asks for
/// quote marks around one), and they separate words as they would inside quotes.
/// </para>
/// </remarks>
public sealed class HelpQuery
{
	/// <summary>How many words a snippet shows, as PennMUSH's <c>snippet(..., 10)</c> does.</summary>
	private const int SnippetWords = 10;

	private const int DefaultNearDistance = 10;

	private static readonly Ansi Underline = Ansi.Create(underlined: true);
	private static readonly ConditionalWeakTable<HelpEntry, Document> Documents = new();
	private static readonly MarkdownPipeline PlainTextPipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

	private readonly Node _root;

	private HelpQuery(Node root) => _root = root;

	/// <summary>Reads <paramref name="query"/>, or says why it cannot be read.</summary>
	public static Result<HelpQuery> Parse(string query) =>
		new Parser(Lex(query)).ParseQuery() switch
		{
			Node root => new HelpQuery(root),
			Error<string> error => error
		};

	/// <summary>
	/// Every entry in <paramref name="corpus"/> the query matches, in the order <c>help</c> lists topics, with a
	/// snippet of each.
	/// </summary>
	public async ValueTask<IReadOnlyList<HelpQueryMatch>> SearchAsync(IHelpTopicResolver resolver, string corpus)
	{
		var matches = new List<HelpQueryMatch>();
		foreach (var topic in await resolver.ListTopicsAsync(corpus))
		{
			if (await resolver.GetExactAsync(corpus, topic) is not { } entry) continue;

			var document = Documents.GetValue(entry, static entry => Document.Read(Content(entry)));
			var hits = new List<Span>();
			if (Evaluate(_root, document, hits))
			{
				matches.Add(new HelpQueryMatch(topic, Snippet(document, hits)));
			}
		}
		return matches;
	}

	/// <summary>The entry's own text, without the links to its other sections: what <c>help/search</c> reads.</summary>
	private static string Content(HelpEntry entry) =>
		entry.Article is { } article
			? entry.SectionId is null ? article.Overview : article.Sections.First(section => section.Id == entry.SectionId).Markdown
			: entry.Markdown;

	private static bool Evaluate(Node node, Document document, List<Span> hits) => node switch
	{
		Phrase phrase => Collect(Instances(phrase, document), hits),
		Near near => EvaluateNear(near, document, hits),
		And and => Evaluate(and.Left, document, hits) & Evaluate(and.Right, document, hits),
		Or or => Evaluate(or.Left, document, hits) | Evaluate(or.Right, document, hits),
		Not not => Evaluate(not.Left, document, hits) && !Evaluate(not.Right, document, []),
		_ => false
	};

	private static bool Collect(List<Span> found, List<Span> hits)
	{
		hits.AddRange(found);
		return found.Count > 0;
	}

	private static List<Span> Instances(Phrase phrase, Document document)
	{
		var found = new List<Span>();
		var words = phrase.Words;
		if (words.Length == 0) return found;

		for (var start = 0; start + words.Length <= document.Words.Length; start++)
		{
			if (PhraseAt(phrase, document, start))
			{
				found.Add(new Span(start, words.Length));
			}
		}
		return found;
	}

	private static bool PhraseAt(Phrase phrase, Document document, int start)
	{
		for (var i = 0; i < phrase.Words.Length; i++)
		{
			var word = document.Words[start + i].Term;
			var matched = phrase.Prefixes[i]
				? word.StartsWith(phrase.Words[i], StringComparison.Ordinal)
				: word == phrase.Words[i];
			if (!matched) return false;
		}
		return true;
	}

	/// <summary>
	/// Whether some instance of each phrase can be picked so that at most <see cref="Near.Distance"/> words lie
	/// between the end of every picked instance and the start of the last one, as FTS5 counts it. The last start is
	/// always some instance's start, so each is tried in turn as that bound.
	/// </summary>
	private static bool EvaluateNear(Near near, Document document, List<Span> hits)
	{
		var instances = near.Phrases.Select(phrase => Instances(phrase, document)).ToList();
		if (instances.Any(found => found.Count == 0)) return false;

		foreach (var lastStart in instances.SelectMany(found => found).Select(span => span.Start).Distinct())
		{
			if (instances.All(found => found.Any(span => span.Start <= lastStart && lastStart - span.End <= near.Distance)))
			{
				hits.AddRange(instances.SelectMany(found => found));
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The <see cref="SnippetWords"/> words that hold the most matches, centred on them, with every match
	/// underlined and <c>...</c> where the entry's text goes on.
	/// </summary>
	private static MString Snippet(Document document, List<Span> hits)
	{
		var words = document.Words;
		if (words.Length == 0) return MString.Empty;

		var marked = new bool[words.Length];
		foreach (var hit in hits)
		{
			for (var i = hit.Start; i < hit.End; i++) marked[i] = true;
		}

		var (start, end) = Window(words.Length, hits);
		var pieces = new List<MString>();
		if (start > 0) pieces.Add(MString.Plain("..."));

		var from = start == 0 ? 0 : words[start].Start;
		string Between(int to) => from == 0 ? Collapse(document.Text[..to]).TrimStart() : Collapse(document.Text[from..to]);

		var index = start;
		while (index <= end)
		{
			if (!marked[index])
			{
				index++;
				continue;
			}
			var runEnd = index;
			while (runEnd < end && marked[runEnd + 1]) runEnd++;

			pieces.Add(MString.Plain(Between(words[index].Start)));
			pieces.Add(MString.Wrap(Underline, Collapse(document.Text[words[index].Start..words[runEnd].End])));
			from = words[runEnd].End;
			index = runEnd + 1;
		}

		pieces.Add(MString.Plain(Between(end == words.Length - 1 ? document.Text.Length : words[end].End).TrimEnd()));
		if (end < words.Length - 1) pieces.Add(MString.Plain("..."));

		return MString.Concat(pieces);
	}

	/// <summary>
	/// The window of <see cref="SnippetWords"/> words holding the most matches, centred on them: FTS5's
	/// <c>snippet()</c> in outline.
	/// </summary>
	private static (int Start, int End) Window(int count, List<Span> hits)
	{
		if (count <= SnippetWords || hits.Count == 0)
		{
			return (0, Math.Min(count, SnippetWords) - 1);
		}

		var ordered = hits.Distinct().OrderBy(hit => hit.Start).ToList();
		var best = (Score: -1, Start: 0);
		var after = 0;
		for (var anchor = 0; anchor < ordered.Count; anchor++)
		{
			// The matches that fit in a window starting at this one: a run of the list, since it is in order.
			after = Math.Max(after, anchor + 1);
			while (after < ordered.Count && ordered[after].End <= ordered[anchor].Start + SnippetWords) after++;

			var score = after - anchor;
			if (score <= best.Score) continue;

			var first = ordered[anchor].Start;
			var last = Math.Min(ordered.Skip(anchor).Take(score).Max(hit => hit.End), first + SnippetWords);
			best = (score, Math.Clamp(first - (SnippetWords - (last - first)) / 2, 0, count - SnippetWords));
		}
		return (best.Start, best.Start + SnippetWords - 1);
	}

	private static string Collapse(string text) => Regex.Replace(text, @"\s+", " ");

	private readonly record struct Span(int Start, int Length)
	{
		public int End => Start + Length;
	}

	private readonly record struct Word(string Term, int Start, int End);

	private sealed record Document(string Text, Word[] Words)
	{
		public static Document Read(string markdown)
		{
			var text = Markdown.ToPlainText(markdown, PlainTextPipeline);
			return new Document(text, Tokenize(text).ToArray());
		}
	}

	/// <summary>The words of <paramref name="text"/>, folded as FTS5's <c>unicode61</c> tokenizer folds them.</summary>
	private static IEnumerable<Word> Tokenize(string text)
	{
		var index = 0;
		while (index < text.Length)
		{
			while (index < text.Length && !IsWordAt(text, index, out _)) index += RuneLength(text, index);
			if (index >= text.Length) yield break;

			var start = index;
			while (index < text.Length && IsWordAt(text, index, out var length)) index += length;
			yield return new Word(Fold(text[start..index]), start, index);
		}
	}

	private static int RuneLength(string text, int index) =>
		Rune.DecodeFromUtf16(text.AsSpan(index), out _, out var length) == System.Buffers.OperationStatus.Done ? length : 1;

	private static bool IsWordAt(string text, int index, out int length)
	{
		if (Rune.DecodeFromUtf16(text.AsSpan(index), out var rune, out length) != System.Buffers.OperationStatus.Done)
		{
			length = 1;
			return false;
		}
		return Rune.GetUnicodeCategory(rune) switch
		{
			UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
				or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
				or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber
				or UnicodeCategory.PrivateUse or UnicodeCategory.NonSpacingMark => true,
			_ => false
		};
	}

	private static string Fold(string word)
	{
		var decomposed = word.ToLowerInvariant().Normalize(NormalizationForm.FormD);
		var folded = new StringBuilder(decomposed.Length);
		foreach (var c in decomposed)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(c);
		}
		return folded.ToString().Normalize(NormalizationForm.FormC);
	}

	private abstract record Node;

	/// <param name="Prefixes">For each word, whether it matches as a prefix.</param>
	private sealed record Phrase(string[] Words, bool[] Prefixes) : Node;

	private sealed record Near(IReadOnlyList<Phrase> Phrases, int Distance) : Node;

	private sealed record And(Node Left, Node Right) : Node;

	private sealed record Or(Node Left, Node Right) : Node;

	private sealed record Not(Node Left, Node Right) : Node;

	private enum TokenKind { Text, Quoted, Open, Close, Comma, Star, Plus }

	private readonly record struct Token(TokenKind Kind, string Text = "");

	/// <summary>The query's tokens, or the reason it has none: an unclosed quote mark.</summary>
	private static Result<List<Token>> Lex(string query)
	{
		var tokens = new List<Token>();
		var index = 0;
		while (index < query.Length)
		{
			var c = query[index];
			if (char.IsWhiteSpace(c))
			{
				index++;
				continue;
			}
			switch (c)
			{
				case '(': tokens.Add(new Token(TokenKind.Open)); index++; continue;
				case ')': tokens.Add(new Token(TokenKind.Close)); index++; continue;
				case ',': tokens.Add(new Token(TokenKind.Comma)); index++; continue;
				case '*': tokens.Add(new Token(TokenKind.Star)); index++; continue;
				case '+': tokens.Add(new Token(TokenKind.Plus)); index++; continue;
				case '"':
					{
						var quoted = new StringBuilder();
						index++;
						while (true)
						{
							if (index >= query.Length) return new Error<string>("unterminated string");
							if (query[index] == '"')
							{
								if (index + 1 < query.Length && query[index + 1] == '"')
								{
									quoted.Append('"');
									index += 2;
									continue;
								}
								index++;
								break;
							}
							quoted.Append(query[index++]);
						}
						tokens.Add(new Token(TokenKind.Quoted, quoted.ToString()));
						continue;
					}
			}

			var start = index;
			while (index < query.Length && !char.IsWhiteSpace(query[index]) && "()\",*+".IndexOf(query[index]) < 0) index++;
			tokens.Add(new Token(TokenKind.Text, query[start..index]));
		}
		return tokens;
	}

	/// <summary>Recursive descent over FTS5's grammar: OR over AND over NOT over side-by-side operands (an implicit AND, which binds tightest), each a phrase, a NEAR group or parentheses.</summary>
	private sealed class Parser(Result<List<Token>> lexed)
	{
		private readonly List<Token> _tokens = lexed is List<Token> tokens ? tokens : [];
		private readonly Error<string>? _lexError = lexed is Error<string> error ? error : null;
		private int _position;
		private bool _malformed;

		private Token? Peek(int ahead = 0) => _position + ahead < _tokens.Count ? _tokens[_position + ahead] : null;

		private bool PeekOperator(string name) => Peek() is { Kind: TokenKind.Text } token && token.Text == name;

		private bool PeekNear() => PeekOperator("NEAR") && Peek(1) is { Kind: TokenKind.Open };

		public Result<Node> ParseQuery()
		{
			if (_lexError is { } lexError) return lexError;
			if (_tokens.Count == 0) return new Error<string>("empty query");

			return ParseOr() switch
			{
				Node when _malformed => new Error<string>("syntax error"),
				Node root when Peek() is null => root,
				Node => new Error<string>("syntax error"),
				Error<string> error => error
			};
		}

		private Result<Node> ParseOr() => ParseBinary(ParseAnd, () => TakeOperator("OR"), (left, right) => new Or(left, right));

		private Result<Node> ParseAnd() => ParseBinary(ParseNot, () => TakeOperator("AND"), (left, right) => new And(left, right));

		private Result<Node> ParseNot() => ParseBinary(ParseAdjacent, () => TakeOperator("NOT"), (left, right) => new Not(left, right));

		/// <summary>Operands side by side: FTS5 reads <c>a NOT b c</c> as <c>a NOT (b AND c)</c>.</summary>
		private Result<Node> ParseAdjacent() => ParseBinary(ParsePrimary, StartsPrimary, (left, right) => new And(left, right));

		private Result<Node> ParseBinary(Func<Result<Node>> operand, Func<bool> next, Func<Node, Node, Node> combine)
		{
			if (operand() is not Node left) return new Error<string>("syntax error");
			while (next())
			{
				if (operand() is not Node right) return new Error<string>("syntax error");
				left = combine(left, right);
			}
			return left;
		}

		private bool TakeOperator(string name)
		{
			if (!PeekOperator(name)) return false;
			_position++;
			return true;
		}

		/// <summary>Whether a phrase, a NEAR group or a parenthesis comes next: two operands side by side are AND.</summary>
		private bool StartsPrimary() => Peek() switch
		{
			{ Kind: TokenKind.Open } or { Kind: TokenKind.Quoted } => true,
			{ Kind: TokenKind.Text, Text: "AND" or "OR" or "NOT" } => false,
			{ Kind: TokenKind.Text } => true,
			_ => false
		};

		private Result<Node> ParsePrimary()
		{
			if (Peek() is { Kind: TokenKind.Open })
			{
				_position++;
				if (ParseOr() is not Node inner || Peek() is not { Kind: TokenKind.Close }) return new Error<string>("syntax error");
				_position++;
				return inner;
			}
			if (PeekNear()) return ParseNear();
			return ParsePhrase() switch
			{
				Phrase phrase => (Node)phrase,
				_ => new Error<string>("syntax error")
			};
		}

		private Result<Node> ParseNear()
		{
			_position += 2;
			var phrases = new List<Phrase>();
			while (ParsePhrase() is Phrase phrase) phrases.Add(phrase);

			var distance = DefaultNearDistance;
			if (Peek() is { Kind: TokenKind.Comma })
			{
				_position++;
				if (Peek() is not { Kind: TokenKind.Text } number
					|| !int.TryParse(number.Text, NumberStyles.None, CultureInfo.InvariantCulture, out distance))
				{
					return new Error<string>("syntax error");
				}
				_position++;
			}
			if (phrases.Count == 0 || Peek() is not { Kind: TokenKind.Close }) return new Error<string>("syntax error");
			_position++;
			return (Node)new Near(phrases, distance);
		}

		/// <summary>
		/// A word or quoted words, a <c>*</c> making the last one a prefix, and <c>+</c> joining the next. Null when
		/// no phrase comes next, or when a <c>+</c> has none after it, which also marks the query unreadable.
		/// </summary>
		private Phrase? ParsePhrase()
		{
			if (PeekNear() || Peek() is not { } token || token is not ({ Kind: TokenKind.Quoted } or { Kind: TokenKind.Text, Text: not ("AND" or "OR" or "NOT") }))
			{
				return null;
			}
			_position++;
			var words = Tokenize(token.Text).Select(word => word.Term).ToArray();
			var prefixes = new bool[words.Length];
			if (Peek() is { Kind: TokenKind.Star })
			{
				_position++;
				if (words.Length > 0) prefixes[^1] = true;
			}
			if (Peek() is { Kind: TokenKind.Plus })
			{
				_position++;
				if (ParsePhrase() is not { } rest)
				{
					_malformed = true;
					return null;
				}
				return new Phrase([.. words, .. rest.Words], [.. prefixes, .. rest.Prefixes]);
			}
			return new Phrase(words, prefixes);
		}
	}
}
