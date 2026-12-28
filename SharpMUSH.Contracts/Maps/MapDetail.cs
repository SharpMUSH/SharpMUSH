using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The kinds of detail that can be painted on the places of a map besides their terrain, by name, and the values each takes. Every value is
/// a word, so a new kind needs a name here and a way to draw it, and nothing else.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class MapDetail
{
	/// <summary>How high the ground of a place is, as a whole number.</summary>
	public const string Height = "height";

	/// <summary>The picture that stands on a place, as <see cref="TilePictureName"/> writes it, with a size after a <c>*</c>.</summary>
	public const string Tile = "tile";

	/// <summary>The terrain type or ground under the road, bridge or picture on a place.</summary>
	public const string Ground = "ground";

	/// <summary>Whether the trees, stones and other things that the tile set puts on the ground are drawn on a place: <see cref="None"/> or <see cref="All"/>.</summary>
	public const string Decor = "decor";

	public static readonly IReadOnlyList<string> Kinds = [Height, Tile, Ground, Decor];

	/// <summary>Nothing of the kind: the height of the terrain type, no picture, the ground around the place, or nothing on the ground.</summary>
	public const string None = "none";

	/// <summary>For <see cref="Decor"/>, everything the tile set puts there.</summary>
	public const string All = "all";

	/// <summary><paramref name="text"/> as it is stored for <paramref name="kind"/>, or what is wrong with it.</summary>
	public static Result<string> Read(string kind, string text)
	{
		var given = text.Trim().ToLowerInvariant();
		if (given == None) return given;
		return kind switch
		{
			Height => int.TryParse(given, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var height) && Math.Abs((long)height) <= MapSight.MostHeight
				? height.ToString(CultureInfo.InvariantCulture)
				: new Error<string>($"'{given}' is not a height. Give a whole number from -{MapSight.MostHeight} to {MapSight.MostHeight}, or none."),
			Tile => TilePicture(given) is var (tile, size) && TilePictureName.Read(tile) is { On: var on } && (on is null || LandTypes.IsType(on)) ? TileText(tile, size)
				: new Error<string>($"'{given}' is not the name of a picture. Give <package>/<set>/<picture>, with *<size> after it for another size, or none."),
			Ground => given.Length > 0 && LandTypes.IsType(given) ? given
				: new Error<string>($"'{given}' can't be a ground. Give a terrain type, or none."),
			_ => given == All ? given : new Error<string>($"'{given}' is not a choice for decoration. Give none or all."),
		};
	}

	/// <summary>A picture and its size from the text that <see cref="Read"/> gives for <see cref="Tile"/>; null for no picture.</summary>
	public static (string Tile, double Size)? TilePicture(string? text) => text is null ? null : TilePictureName.ReadSized(text);

	/// <summary>The text for a picture and its size.</summary>
	public static string TileText(string tile, double size) => size == 1 ? tile : string.Create(CultureInfo.InvariantCulture, $"{tile}*{size}");
}
