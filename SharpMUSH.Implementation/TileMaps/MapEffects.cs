using System.Security.Cryptography;
using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What a map's effects come to over one level: what each draws and where, from the places a viewer may see.</summary>
public static class MapEffects
{
	/// <summary>The most lights one read lists: past it, the last effects' are left out.</summary>
	public const int MostLights = 6000;

	/// <summary>The most columns of smoke one read lists.</summary>
	public const int MostPlumes = 1500;

	/// <param name="effects">The effects on this level, in order.</param>
	/// <param name="places">The places of the level in and near the pictures, as the viewer may see them.</param>
	/// <param name="flames">The flames of what stands there.</param>
	/// <param name="smokes">The smoke of what stands there.</param>
	/// <param name="sheet">Gives the address of the set's sheet of what is in the air.</param>
	/// <param name="picture">Gives a picture that a package brings, as the browser may ask for it; null when it cannot be read.</param>
	public static MapEffectsDto Of(IReadOnlyList<MapEffectSpec> effects, TileSet set, TileLattice lattice, IReadOnlyList<EffectPlace> places,
		IEnumerable<(TileGlowSpec Glow, int X, int Y)> flames, IEnumerable<TileSmoke> smokes, Func<string> sheet, Func<MapEffectPart, MapPartPictureDto?> picture)
	{
		var laid = new Laying(set, places, sheet, picture);
		foreach (var effect in effects) laid.Lay(effect);
		laid.Shine(lattice, flames);
		laid.Smoke(smokes);
		return new([lattice.Ax, lattice.Ay, lattice.Bx, lattice.By], laid.Effects);
	}

	/// <summary>The light of the grounds of <paramref name="set"/> at <paramref name="places"/>.</summary>
	public static IEnumerable<(TileGlowSpec Glow, int X, int Y)> Lights(TileSet set, TileLattice lattice, IEnumerable<EffectPlace> places) =>
		places.Where(place => place.Code >= 0 && place.Code < set.Spec.Grounds.Count && set.Spec.Grounds[place.Code].Light is not null).Select(place =>
		{
			var (x, y) = lattice.Centre(place.X, place.Y);
			return (set.Spec.Grounds[place.Code].Light!, x, y);
		});

	/// <summary>A name for what the effects say, whatever land they are over.</summary>
	public static string Stamp(IEnumerable<MapEffectSpec> effects) =>
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', effects.Select(effect => $"{effect.Write()} {(effect.Kind.Package is null ? "" : MapEffectKindJson.Write(effect.Kind, pictures: true).ToJsonString())}")))))[..16];

	/// <summary>Lays one effect after another, up to the most a level may have of each.</summary>
	private sealed class Laying(TileSet set, IReadOnlyList<EffectPlace> places, Func<string> sheet, Func<MapEffectPart, MapPartPictureDto?> picture)
	{
		private readonly Dictionary<MapDrawing, int> _drawn = [];
		private int _covers, _lights, _plumes;

		public List<MapLaidEffectDto> Effects { get; } = [];

		public void Lay(MapEffectSpec effect)
		{
			if (!effect.Placed && effect.Kind.Ground is MapEffectGround.Places) return;
			var on = effect.Placed ? places.Where(Lies(effect)).ToList() : null;
			if (on is { Count: 0 }) return;
			var parts = new List<MapPartDto>();
			// Ground is in the pictures already.
			foreach (var part in effect.Kind.Parts.Where(part => part.Drawing != MapDrawing.Ground))
			{
				if (_drawn.GetValueOrDefault(part.Drawing) >= part.Drawing.Most || Part(part, effect) is not { } drawn) continue;
				if (part.Drawing == MapDrawing.Glow)
				{
					// Light comes from places, and only so many of them.
					if (on is null || _lights >= MostLights) continue;
					if (on.Count > MostLights - _lights) on = on[..(MostLights - _lights)];
					_lights += on.Count;
				}

				if (part.Drawing == MapDrawing.Plume)
				{
					if (on is null || _plumes >= MostPlumes) continue;
					if (on.Count > MostPlumes - _plumes) on = on[..(MostPlumes - _plumes)];
					_plumes += on.Count;
				}

				parts.Add(drawn);
				_drawn[part.Drawing] = _drawn.GetValueOrDefault(part.Drawing) + 1;
			}

			var covers = on is not null && parts.Any(part => part.Draw != MapDrawing.Glow.Id && part.Draw != MapDrawing.Plume.Id);
			if (parts.Count == 0 || covers && _covers++ >= MapEffectSpec.MostCovers) return;
			Effects.Add(new(parts) { Places = on is null ? null : Runs(on) });
		}

		/// <summary>The light the set gives off by itself: from its grounds, and from the flames of what stands on them.</summary>
		public void Shine(TileLattice lattice, IEnumerable<(TileGlowSpec Glow, int X, int Y)> flames)
		{
			foreach (var alike in Lights(set, lattice, places).Concat(flames).Where(light => light.Glow.Strength > 0).Take(Math.Max(0, MostLights - _lights)).GroupBy(light => light.Glow))
			{
				var glow = new Dictionary<string, MapSetting>
				{
					["colour"] = "#" + TileColours.Hex(alike.Key.Colour),
					[MapDrawing.Strength] = alike.Key.Strength,
					["reach"] = alike.Key.Reach,
					["flicker"] = alike.Key.Flicker,
				};
				Effects.Add(new([new(MapDrawing.Glow.Id, glow)]) { Points = [.. alike.SelectMany(light => (int[])[light.X, light.Y])] });
			}
		}

		/// <summary>The smoke of what stands on the set's grounds.</summary>
		public void Smoke(IEnumerable<TileSmoke> smokes)
		{
			foreach (var alike in smokes.Where(smoke => smoke.Spec.Strength > 0).Take(Math.Max(0, MostPlumes - _plumes)).GroupBy(smoke => (smoke.Spec, smoke.From)))
			{
				var ((spec, from), plume) = (alike.Key, MapDrawing.Plume.Fields.ToDictionary(field => field.Id, field => field.Default ?? 0));
				(plume["colour"], plume[MapDrawing.Strength]) = ("#" + TileColours.Hex(spec.Colour), spec.Strength);
				(plume["size"], plume["rise"], plume["from"]) = (spec.Size, spec.Rise, from);
				Effects.Add(new([new(MapDrawing.Plume.Id, plume)]) { Points = [.. alike.SelectMany(smoke => (int[])[smoke.X, smoke.Y])] });
			}
		}

		/// <summary>What a part draws for an effect; null for nothing.</summary>
		private MapPartDto? Part(MapEffectPart part, MapEffectSpec effect)
		{
			var settings = part.Of(effect);
			// The last night of a level counts, so one with strength 0 brings back the day after one before it.
			if (settings.TryGetValue(MapDrawing.Strength, out var strength) && strength.Number <= 0 && part.Drawing != MapDrawing.Night) return null;
			var drawn = new MapPartDto(part.Drawing.Id, settings);
			if (part.Drawing == MapDrawing.Flock) return Sprite(settings["sprite"].Text) is { } sprite ? drawn with { Sprite = sprite } : null;
			if (part.Drawing == MapDrawing.Script)
			{
				var told = effect.Kind.Fields.ToDictionary(field => field.Id, field => effect.Value(field.Id) ?? "");
				told[MapDrawing.Strength] = strength;
				return part.Script is { } script ? drawn with { Settings = told, Script = script } : null;
			}

			if (part.Picture is null) return drawn;
			if (picture(part) is not { } brought) return null;
			return part.Drawing == MapDrawing.Backdrop ? drawn with { Settings = new Dictionary<string, MapSetting>(settings) { ["picture"] = brought.Address } } : drawn with { Picture = brought };
		}

		private MapSpriteDto? Sprite(string id)
		{
			for (var at = 0; at < set.Spec.Sky.Count; at++)
			{
				if (set.Spec.Sky[at] is var sky && sky.Id == id) return new(sheet(), set.SkySheet.Cuts[at], sky.Variants, sky.Motion, sky.Speed, sky.Height);
			}

			return null;
		}
	}

	/// <summary>Whether an effect names a place: by its terrain, by itself, or by an area it is in.</summary>
	private static Func<EffectPlace, bool> Lies(MapEffectSpec effect)
	{
		var (types, spots) = (effect.On.ToHashSet(StringComparer.OrdinalIgnoreCase), effect.At.ToHashSet());
		return place => types.Contains(place.Type) || spots.Contains(new(place.X, place.Y)) || effect.Area is { } area && area.Holds(place.X, place.Y);
	}

	/// <summary>Places as runs eastward: the first one's x and y, and how many there are.</summary>
	private static List<int> Runs(IEnumerable<EffectPlace> places)
	{
		var runs = new List<int>();
		foreach (var place in places.OrderBy(place => place.Y).ThenBy(place => place.X))
		{
			if (runs is [.., var x, var y, var count] && y == place.Y && x + count == place.X) runs[^1]++;
			else runs.AddRange(place.X, place.Y, 1);
		}

		return runs;
	}
}

/// <summary>A place an effect may lie on.</summary>
/// <param name="Code">What the set draws it as (<see cref="TileSet.Code"/>); -1 when it does not.</param>
public readonly record struct EffectPlace(int X, int Y, string Type, int Code);
