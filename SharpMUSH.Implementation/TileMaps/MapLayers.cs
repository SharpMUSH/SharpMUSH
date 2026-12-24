using System.Security.Cryptography;
using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What a map's layers come to over one level: where each light burns and each fog lies, from the places a viewer may see.</summary>
public static class MapLayers
{
	/// <summary>The most lights one read lists: past it, the last layers' are left out.</summary>
	public const int MostLights = 6000;

	/// <param name="layers">The layers on this level, in order.</param>
	/// <param name="places">The places of the level in and near the pictures, as the viewer may see them.</param>
	/// <param name="flames">The flames of what stands there.</param>
	/// <param name="sheet">Gives the address of the set's sheet of what is in the air.</param>
	/// <returns>Null when nothing lies over the level.</returns>
	public static MapLayersDto? Of(IReadOnlyList<MapLayerSpec> layers, TileSet set, TileLattice lattice, IReadOnlyList<LayerPlace> places,
		IEnumerable<(TileGlowSpec Glow, int X, int Y)> flames, Func<string> sheet)
	{
		var lights = Lights(layers, set, lattice, places, flames);
		List<MapFlightDto> sky = [.. layers.Where(layer => layer.Kind is MapLayerKind.Sky).Select(layer => Flight(layer, set)).OfType<MapFlightDto>()];
		var fogs = layers.Where(layer => layer.Kind is MapLayerKind.Fog && layer.Strength > 0).Select(layer => Fog(layer, places))
			.Where(fog => fog.Places is not { Count: 0 }).Take(MapLayerSpec.MostFogs).ToList();
		var dark = layers.Where(layer => layer.Kind is MapLayerKind.Dark && layer.Strength > 0).MaxBy(layer => layer.Strength);
		var weathers = layers.Where(layer => layer.Kind is MapLayerKind.Weather && layer.Strength > 0).Select(layer => Weather(layer, places))
			.Where(weather => weather.Places is not { Count: 0 }).Take(MapLayerSpec.MostWeathers).ToList();
		if (lights.Count == 0 && sky.Count == 0 && fogs.Count == 0 && weathers.Count == 0 && dark is null) return null;
		return new([lattice.Ax, lattice.Ay, lattice.Bx, lattice.By])
		{
			Dark = dark is null ? null : new(Colour(dark), dark.Strength),
			Lights = lights,
			Fogs = fogs,
			Sky = sky,
			Weathers = weathers,
			Sheet = sky.Count == 0 ? null : sheet(),
		};
	}

	/// <summary>A name for what the layers say, whatever land they are over.</summary>
	public static string Stamp(IEnumerable<MapLayerSpec> layers) =>
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', layers.Select(layer => layer.Write())))))[..16];

	private static List<MapGlowDto> Lights(IReadOnlyList<MapLayerSpec> layers, TileSet set, TileLattice lattice, IReadOnlyList<LayerPlace> places,
		IEnumerable<(TileGlowSpec Glow, int X, int Y)> flames)
	{
		var lights = new Dictionary<TileGlowSpec, List<int>>();
		var left = MostLights;
		foreach (var layer in layers.Where(layer => layer.Kind is MapLayerKind.Light))
		{
			var glow = new TileGlowSpec(layer.Colour ?? MapLayerSpec.ColourOf(layer.Kind), layer.Reach, layer.Strength, layer.Flicker);
			foreach (var place in places.Where(Lies(layer))) Add(glow, lattice.Centre(place.X, place.Y));
		}

		foreach (var place in places)
		{
			if (place.Code >= 0 && place.Code < set.Spec.Grounds.Count && set.Spec.Grounds[place.Code].Light is { } glow) Add(glow, lattice.Centre(place.X, place.Y));
		}

		foreach (var (glow, x, y) in flames) Add(glow, (x, y));
		return [.. lights.Select(light => new MapGlowDto(TileColours.Hex(light.Key.Colour), light.Key.Reach, light.Key.Strength, light.Key.Flicker, light.Value))];

		void Add(TileGlowSpec glow, (int X, int Y) at)
		{
			if (glow.Strength == 0 || left-- <= 0) return;
			if (!lights.TryGetValue(glow, out var points)) lights[glow] = points = [];
			points.AddRange(at.X, at.Y);
		}
	}

	private static MapFogDto Fog(MapLayerSpec layer, IReadOnlyList<LayerPlace> places) => new(Colour(layer), layer.Strength, layer.Drift, Covered(layer, places));

	private static MapWeatherDto Weather(MapLayerSpec layer, IReadOnlyList<LayerPlace> places)
	{
		var effect = MapEffect.Find(layer.Effect)!;
		return new(effect.Shape.ToString().ToLowerInvariant(), Colour(layer), layer.Strength, Covered(layer, places))
		{
			Size = effect.Size,
			Length = effect.Length,
			Fall = effect.Fall,
			Height = effect.Height,
			Sway = effect.Sway,
			Wind = Math.Round(effect.Carry * (layer.Wind ?? effect.Wind) / 100, 2),
			Count = effect.Count,
			Splash = effect.Splash,
			Lightning = effect.Lightning,
			Veil = effect.Veil.Strength == 0 ? null : new(TileColours.Hex(effect.Veil.Colour), effect.Veil.Strength),
		};
	}

	/// <summary>The places a layer lies on, as <see cref="Runs"/> gives them; null for everywhere.</summary>
	private static List<int>? Covered(MapLayerSpec layer, IReadOnlyList<LayerPlace> places) =>
		layer is { On.Count: 0, At.Count: 0, Area: null } ? null : Runs(places.Where(Lies(layer)));

	/// <summary>Whether a layer names a place: by its terrain, by itself, or by an area it is in.</summary>
	private static Func<LayerPlace, bool> Lies(MapLayerSpec layer)
	{
		var (types, spots) = (layer.On.ToHashSet(StringComparer.OrdinalIgnoreCase), layer.At.ToHashSet());
		return place => types.Contains(place.Type) || spots.Contains(new(place.X, place.Y)) || layer.Area is { } area && area.Holds(place.X, place.Y);
	}

	/// <summary>Places as runs eastward: the first one's x and y, and how many there are.</summary>
	private static List<int> Runs(IEnumerable<LayerPlace> places)
	{
		var runs = new List<int>();
		foreach (var place in places.OrderBy(place => place.Y).ThenBy(place => place.X))
		{
			if (runs is [.., var x, var y, var count] && y == place.Y && x + count == place.X) runs[^1]++;
			else runs.AddRange(place.X, place.Y, 1);
		}

		return runs;
	}

	private static MapFlightDto? Flight(MapLayerSpec layer, TileSet set)
	{
		var at = set.Spec.Sky.Select((sky, number) => (sky, number)).FirstOrDefault(entry => entry.sky.Id == layer.Sprite, (null!, -1)).number;
		if (at < 0) return null;
		var sky = set.Spec.Sky[at];
		return new(set.SkySheet.Cuts[at], sky.Variants, sky.Motion, sky.Speed, sky.Height, layer.Count);
	}

	private static string Colour(MapLayerSpec layer) => TileColours.Hex(layer.Colour ?? layer.OwnColour);
}

/// <summary>A place a layer may lie on.</summary>
/// <param name="Code">What the set draws it as (<see cref="TileSet.Code"/>); -1 when it does not.</param>
public readonly record struct LayerPlace(int X, int Y, string Type, int Code);
