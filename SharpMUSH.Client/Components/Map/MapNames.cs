using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

public static class MapNames
{
	/// <summary>An id as words: <c>old-mill</c> is <c>Old mill</c>.</summary>
	public static string Words(string id)
	{
		var words = id.Replace('-', ' ').Replace('_', ' ').Trim();
		return words.Length == 0 ? id : char.ToUpperInvariant(words[0]) + words[1..];
	}

	/// <summary>What to call a picture by the name a place has it under: one the map brings has the name it was given.</summary>
	public static string Picture(string tile, MapTilesDto? tiles) =>
		TilePictureName.Read(tile) is not { } name ? tile : (name.Set == TilePictureName.Own ? Given(name.Picture, tiles) : null) ?? Words(name.Picture);

	private static string? Given(string id, MapTilesDto? tiles) =>
		tiles?.OwnPictures.Concat(tiles.InheritedPictures).FirstOrDefault(own => own.Id == id) is { } own && MapPictureSpec.Read(own.Text) is MapPictureSpec spec ? spec.Name : null;

	/// <summary>The id a name gives a palette or an effect, for softcode to call it by: null while there is no letter or digit in it.</summary>
	public static string? Id(string name)
	{
		var lower = name.ToLowerInvariant();
		var id = string.Join('-', lower.Split([.. lower.Where(letter => !char.IsAsciiLetterOrDigit(letter))], StringSplitOptions.RemoveEmptyEntries));
		return id.Length == 0 ? null : id[..Math.Min(id.Length, 40)].TrimEnd('-');
	}

	/// <summary>What to call a kind of map (<see cref="MapKinds"/>).</summary>
	public static string Kind(IStringLocalizer<SharedResource> loc, string kind) => kind switch
	{
		MapKinds.Coordinates => loc["NavMapKindCoordinates"],
		MapKinds.Compass => loc["NavMapKindCompass"],
		_ => loc["NavMapKindGraph"],
	};
}
