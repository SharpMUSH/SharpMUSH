using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The name of a picture that stands on a map, whichever tile set the map is drawn with: <c>package/set/picture</c>, or
/// <c>own/picture</c> for one the map itself brings. <c>:2</c> after it picks the second of a picture's variants, and
/// <c> on grass</c> the ground of the map's own set that it stands on.
/// </summary>
/// <param name="Set">The tile set, <c>package/set</c>, or <see cref="Own"/>.</param>
/// <param name="Picture">The picture's file name without its folder and ending; in a legend also the id of one of the set's grounds.</param>
/// <param name="Variant">Which of its variants, from 1; 0 for any of them.</param>
/// <param name="On">The ground it stands on; null for what is around it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TilePictureName(string Set, string Picture, int Variant = 0, string? On = null)
{
	/// <summary>What stands in for the set in the name of a picture the map brings.</summary>
	public const string Own = "own";

	/// <summary>The name <paramref name="text"/> writes; null when it writes none, as a ground's id does.</summary>
	public static TilePictureName? Read(string? text)
	{
		var written = (text ?? "").Trim().ToLowerInvariant();
		string? on = null;
		if (written.IndexOf(" on ", StringComparison.Ordinal) is > 0 and var at) (written, on) = (written[..at].TrimEnd(), written[(at + 4)..].Trim());
		var variant = 0;
		if (written.LastIndexOf(':') is > 0 and var colon)
		{
			if (!int.TryParse(written.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out variant) || variant is < 1 or > 99) return null;
			written = written[..colon];
		}

		if (written.LastIndexOf('/') is not (> 0 and var slash) || on is { Length: 0 }) return null;
		var (set, picture) = (written[..slash], written[(slash + 1)..]);
		return IsPart(picture) && (set == Own || set.Split('/') is [var package, var id] && IsPart(package) && IsPart(id)) ? new(set, picture, variant, on) : null;
	}

	/// <summary>The most a picture may be enlarged, and the least.</summary>
	public const double LeastSize = 0.25, MostSize = 4;

	/// <summary>Reads a picture's name with an optional size after a <c>*</c>, such as <c>tiles-scifi/frontier/wreck*2</c>. Null when <paramref name="text"/> is not a picture's name.</summary>
	public static (string Tile, double Size)? ReadSized(string text)
	{
		var (name, size) = (text, 1d);
		if (name.IndexOf('*') is >= 0 and var star)
		{
			if (!double.TryParse(name.AsSpan(star + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out size) || size is not (>= LeastSize and <= MostSize)) return null;
			name = name[..star];
		}

		return Read(name) is { } picture ? (picture.ToString(), size) : null;
	}

	public override string ToString() => $"{Set}/{Picture}{(Variant > 0 ? $":{Variant.ToString(CultureInfo.InvariantCulture)}" : "")}{(On is null ? "" : $" on {On}")}";

	private static bool IsPart(string part) => part.Length is > 0 and <= 80 && part.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' or '.');
}
