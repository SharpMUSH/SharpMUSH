using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Components.Kit;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What the map settings call the kinds of layer and their settings, and what a new layer starts as.</summary>
public static class MapLayerWords
{
	/// <summary>A kind's own name, or the portal's word for its id.</summary>
	public static string Kind(IStringLocalizer words, MapLayerKind kind) => kind.Name ?? words[Key(kind.Id)];

	public static string Field(IStringLocalizer words, MapField field) => field.Name ?? (words[Key(field.Id)] is { ResourceNotFound: false } word ? word : $"{char.ToUpperInvariant(field.Id[0])}{field.Id[1..].Replace('_', ' ')}");

	private static string Key(string id) => $"NavMapLayer{char.ToUpperInvariant(id[0])}{id[1..]}";

	/// <summary><paramref name="layer"/> with the first picture or ground there is wherever its kind needs one named.</summary>
	public static MapLayerSpec Filled(MapLayerSpec layer, IReadOnlyList<TilePaletteNameDto> sky, IReadOnlyList<(string Id, string Name)> grounds) =>
		layer.Kind.Fields.Where(field => layer.Value(field.Id) is null).Aggregate(layer, (filled, field) => field.Type switch
		{
			MapFieldType.Sprite when sky.Count > 0 => filled.With(field.Id, sky[0].Id),
			MapFieldType.Terrain when grounds.Count > 0 => filled.With(field.Id, grounds[0].Id),
			_ => filled,
		});
}

/// <summary>Layers as a view in this browser takes them.</summary>
public static class MapLayerAddresses
{
	/// <summary>Every address of a picture the game serves, made whole.</summary>
	public static MapLayersDto Resolved(this MapLayersDto layers) => layers with
	{
		Layers = [.. layers.Layers.Select(layer => layer with { Parts = [.. layer.Parts.Select(Resolved)] })],
	};

	private static MapPartDto Resolved(MapPartDto part)
	{
		if (part.Sprite is { } sprite) return part with { Sprite = sprite with { Sheet = ApiUrl.Resolve(sprite.Sheet) } };
		if (part.Picture is { } drawn) return part with { Picture = drawn with { Address = ApiUrl.Resolve(drawn.Address) } };
		if (part.Script is { } script) return part with { Script = ApiUrl.Resolve(script) };
		if (part.Draw != MapDrawing.Backdrop.Id || part.Settings["picture"].Text is not { Length: > 0 } picture) return part;
		return part with { Settings = new Dictionary<string, MapSetting>(part.Settings) { ["picture"] = ApiUrl.Resolve(picture) } };
	}
}
