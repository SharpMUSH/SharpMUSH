using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// An area of land of any shape as text, such as <c>g:grass w:water|3g2w/4g.w</c>. First come the terrain types, each with a letter. After the
/// bar come the rows from north to south, with a slash between them. A number before a letter repeats it. <see cref="Leave"/> skips a place and
/// <see cref="Erase"/> erases it. The text has no characters with a meaning in softcode.
/// </summary>
/// <param name="Places">The places, each with its distance to the right of and below the first place, and its terrain type; a null type erases the place.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record LandRows(IReadOnlyList<(int Right, int Down, string? Type)> Places)
{
	public const char Leave = '.', Erase = '-';

	/// <summary>Stands for a space inside a value, as spaces separate the values.</summary>
	private const char Space = '+';

	/// <summary>The letters used when the first letters of a type's name are taken. After these come letters of other alphabets.</summary>
	private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

	/// <summary>Reads the text that <see cref="Write"/> gives, with at most <paramref name="most"/> places.</summary>
	/// <param name="isType">Checks that a name is allowed as a terrain type.</param>
	public static Result<LandRows> Read(string text, int most, Func<string, bool> isType) => Read(text, most,
		type => isType(type) ? type : new Error<string>($"'{type}' can't be a terrain type. Use letters, digits, _ and -."),
		"Give the terrain types, a |, and then the rows. Example: g:grass w:water|3g2w/4gw");

	/// <summary>Reads rows of values that are not terrain types, such as heights.</summary>
	/// <param name="value">Gives a value as it is stored, or what is wrong with it.</param>
	/// <param name="form">What to say when the text has no rows.</param>
	public static Result<LandRows> Read(string text, int most, Func<string, Result<string>> value, string form = "Give the values, each with a letter, a |, and then the rows. Example: a:1 b:2|3a2b/4ab")
	{
		if (text.Trim().Split('|') is not [var named, var rows]) return new Error<string>(form);
		var types = new Dictionary<char, string?> { [Erase] = null };
		foreach (var entry in named.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (entry is not [var letter, ':', .. var type] || !char.IsLetter(letter)) return new Error<string>($"I don't understand '{entry}'. Give a letter, a colon and what the letter stands for, such as g:grass.");
			var read = value(type.Replace(Space, ' '));
			if (read is not string stored) return new Error<string>(read is Error<string> error ? error.Value : "");
			if (!types.TryAdd(letter, stored)) return new Error<string>($"The letter {letter} stands for two things. Give each its own letter.");
		}

		var places = new List<(int, int, string?)>();
		foreach (var (down, row) in rows.Split('/').Index())
		{
			var (right, run) = (0, 0);
			foreach (var letter in row.Where(letter => letter != ' '))
			{
				if (char.IsAsciiDigit(letter))
				{
					run = run * 10 + (letter - '0');
					if (run > most) return TooMany();
					continue;
				}

				var count = Math.Max(1, run);
				run = 0;
				if (letter != Leave)
				{
					if (!types.TryGetValue(letter, out var type)) return new Error<string>($"The rows use the letter {letter}, but no type has that letter.");
					if (places.Count + count > most) return TooMany();
					for (var at = 0; at < count; at++) places.Add((right + at, down, type));
				}

				right += count;
				if (right > most) return TooMany();
			}
		}

		return new LandRows(places);

		Error<string> TooMany() => new($"You can paint at most {most} places at once. Split the rows into several commands.");
	}

	/// <summary>
	/// Writes <paramref name="places"/> as text, and gives the place where its first row starts: the leftmost column and the highest row. A null
	/// type means nothing is painted there.
	/// </summary>
	public static (int X, int Y, string Text) Write(IReadOnlyDictionary<(int X, int Y), string?> places)
	{
		if (places.Count == 0) return (0, 0, "|");
		var (left, right) = (places.Keys.Min(place => place.X), places.Keys.Max(place => place.X));
		var (bottom, top) = (places.Keys.Min(place => place.Y), places.Keys.Max(place => place.Y));
		var letters = new Dictionary<string, char>(StringComparer.Ordinal);
		var taken = new HashSet<char>();
		foreach (var type in places.Values.OfType<string>().Distinct().Order(StringComparer.Ordinal))
			letters[type] = type.Where(char.IsAsciiLetter).Concat(Letters).Concat(Enumerable.Range(0x100, char.MaxValue - 0x100).Select(code => (char)code).Where(char.IsLetter)).First(taken.Add);
		var rows = Enumerable.Range(0, top - bottom + 1).Select(down => Row(Enumerable.Range(left, right - left + 1)
			.Select(x => places.TryGetValue((x, top - down), out var type) ? type is null ? Erase : letters[type] : Leave)));
		return (left, top, $"{string.Join(' ', letters.Select(type => $"{type.Value}:{type.Key.Replace(' ', Space)}"))}|{string.Join('/', rows)}");
	}

	/// <summary>Writes one row, with repeated letters as a number and the letter. Skipped places at the end of the row are left out.</summary>
	private static string Row(IEnumerable<char> letters)
	{
		var row = new StringBuilder();
		var (run, last) = (0, Leave);
		foreach (var letter in letters)
		{
			if (run > 0 && letter != last) End();
			(run, last) = (run + 1, letter);
		}

		if (last != Leave) End();
		return row.ToString();

		void End()
		{
			if (run > 1) row.Append(run.ToString(CultureInfo.InvariantCulture));
			row.Append(last);
			run = 0;
		}
	}
}
