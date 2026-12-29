using System.Globalization;

namespace SharpMUSH.Library.Models;

/// <summary>
/// The words of an attribute that stores object IDs only (<c>@attribute/objids</c>): dbrefs (<c>#12</c>) and objids
/// (<c>#12:1735430400000</c>), separated by spaces.
/// </summary>
public static class ObjidList
{
	/// <summary>The characters storing a dbref as an objid adds: a colon and the creation time in milliseconds.</summary>
	private const int CreationTimeLength = 14;

	/// <summary>The words of <paramref name="value"/>, in order.</summary>
	public static string[] Words(string value) => value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

	/// <summary>Reads one word as a dbref or an objid; false for any other word, a negative number included.</summary>
	public static bool TryRead(ReadOnlySpan<char> word, out DBRef id)
	{
		id = default;
		if (word.Length < 2 || word[0] != '#')
		{
			return false;
		}

		var digits = word[1..];
		var colon = digits.IndexOf(':');
		if (!int.TryParse(colon < 0 ? digits : digits[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
		{
			return false;
		}

		if (colon < 0)
		{
			id = new DBRef(number);
			return true;
		}

		if (!long.TryParse(digits[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var created))
		{
			return false;
		}

		id = new DBRef(number, created);
		return true;
	}

	/// <summary>The first word of <paramref name="value"/> that is neither a dbref nor an objid, or null when every word is one.</summary>
	public static string? FirstOtherWord(string value) => Words(value).FirstOrDefault(word => !TryRead(word, out _));

	/// <summary>The longest <paramref name="value"/> can become when its dbrefs are stored as objids, in characters.</summary>
	public static int StoredLength(string value)
		=> value.Length + (Words(value).Count(word => !word.Contains(':')) * CreationTimeLength);
}
