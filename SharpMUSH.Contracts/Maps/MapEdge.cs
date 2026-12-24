using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>The ground a map's layers put past its edge.</summary>
/// <param name="Ground">The terrain type, or the ground of the tile set, it is.</param>
/// <param name="Reach">How many places past the map's outermost it goes.</param>
public sealed record MapEdge(string Ground, int Reach)
{
	/// <summary>The first of <paramref name="layers"/> that has one; null when none does.</summary>
	public static MapEdge? Of(IEnumerable<MapLayerSpec> layers) => layers
		.SelectMany(layer => layer.Kind.Parts.Where(part => part.Drawing == MapDrawing.Ground).Select(part => part.Of(layer)))
		.Select(settings => new MapEdge(settings["ground"].Text, (int)settings["reach"].Number))
		.FirstOrDefault(edge => edge.Ground.Length > 0);
}

/// <summary>What shows behind a map.</summary>
public static class MapBackdrop
{
	/// <summary>The level's backdrop as a CSS <c>background</c>, for the box a view draws its map in; null when it has none.</summary>
	public static string? Css(this MapLayersDto? layers)
	{
		if (layers?.Layers.SelectMany(layer => layer.Parts).FirstOrDefault(part => part.Draw == MapDrawing.Backdrop.Id) is not { } part) return null;
		// Written into a style, so each is read again rather than trusted.
		string Colour(string id) => "#" + TileColours.Hex(TileColours.Read(part.Settings[id].Text) ?? 0);
		var sky = $"linear-gradient({Colour("top")}, {Colour("bottom")})";
		return part.Settings["picture"].Text is { Length: > 0 } picture
			? $"url(\"{picture.Replace("\\", "%5C").Replace("\"", "%22").Replace("\n", "")}\") center / cover no-repeat, {sky}"
			: sky;
	}
}
