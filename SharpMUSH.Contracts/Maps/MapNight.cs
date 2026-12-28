using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// Mixes the colours of a level's palette with those of the tile set's <see cref="Palette"/> palette, as a
/// <see cref="MapDrawing.Night"/> asks. The flat map, the 3D map and <c>mapimage()</c> all get their colours here.
/// </summary>
/// <param name="Strength">0, for the palette as it is, to 100, for night.</param>
/// <param name="Warmth">How orange the light is, as at sunset, 0 to 100.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct MapNight(double Strength, double Warmth)
{
	/// <summary>The id of a tile set's night palette. The colours of a set without one do not change.</summary>
	public const string Palette = "night";

	/// <summary>Lit windows and lamps change this many times faster than the land, so they are lit before it is dark.</summary>
	private const double LampsFirst = 1.6;

	/// <summary>At sunset light parts turn towards orange and dark parts towards plum, by at most this many percent.</summary>
	private const int Orange = 0xff8c42, Plum = 0x7a4468, MostLean = 50;

	/// <summary>The palette to show <paramref name="pictures"/> in: the one the map asks for, as the level's night effects change it.</summary>
	public static MapPaletteDto Shown(MapPicturesDto pictures) =>
		Over(pictures.Palettes.FirstOrDefault(palette => palette.Id == pictures.Palette) ?? pictures.Palettes[0], pictures.Palettes, pictures.Effects);

	/// <summary><paramref name="palette"/>, as the night effects among <paramref name="effects"/> change it.</summary>
	/// <param name="palettes">Every palette the pictures may be shown in.</param>
	public static MapPaletteDto Over(MapPaletteDto palette, IReadOnlyList<MapPaletteDto> palettes, MapEffectsDto? effects)
	{
		if (effects?.Effects.SelectMany(effect => effect.Parts).LastOrDefault(part => part.Draw == MapDrawing.Night.Id) is not { } part) return palette;
		return new MapNight(part.Settings[MapDrawing.Strength].Number, part.Settings["warmth"].Number).Of(palette, palettes);
	}

	private MapPaletteDto Of(MapPaletteDto day, IReadOnlyList<MapPaletteDto> palettes)
	{
		if (palettes.FirstOrDefault(palette => palette.Id == Palette) is not { } night) return day;
		var (dark, lamps) = (Math.Clamp(Strength / 100, 0, 1), Math.Clamp(Strength / 100 * LampsFirst, 0, 1));
		var mixed = day with
		{
			Colours = Mix(day.Colours, night.Colours, dark),
			Lit = Mix(day.Lit ?? day.Colours, night.Lit ?? night.Colours, lamps),
			Light = Mix(day.Light, night.Light, dark),
			Pages = [.. day.Pages.Select(page => night.Pages.FirstOrDefault(other => other.Page == page.Page) is not { } other ? page
				: page with { Colours = Mix(page.Colours, other.Colours, dark), Lit = Mix(page.Lit ?? page.Colours, other.Lit ?? other.Colours, lamps) })],
		};
		var warmed = Strength <= 0 || Warmth <= 0 ? mixed
			: new MapPaletteSpec { Name = day.Name, Highlights = Orange, Shadows = Plum, Strength = (int)Math.Round(Warmth * MostLean / 100) }.Of(day.Id, [mixed]);
		return warmed with { Name = day.Name, Defined = day.Defined, Day = day };
	}

	private static MapLightDto? Mix(MapLightDto? from, MapLightDto? to, double part)
	{
		if (from is null && to is null) return null;
		var (first, last) = (from ?? new(0, 0, 0, 0), to ?? new(0, 0, 0, 0));
		int Between(int one, int other) => (int)Math.Round(one + (other - one) * part);
		return new(Between(first.Glow, last.Glow), Between(first.Clouds, last.Clouds), Between(first.Mist, last.Mist), Between(first.Blur, last.Blur));
	}

	/// <summary>Two lists of colours, <paramref name="part"/> of the way from one to the other.</summary>
	private static string Mix(string from, string to, double part)
	{
		if (part <= 0 || from.Length != to.Length) return from;
		var (first, last) = (TileColours.Split(from), TileColours.Split(to));
		return TileColours.Join(first.Select((colour, at) =>
		{
			int Channel(int shift) => (int)Math.Round((colour >> shift & 255) + ((last[at] >> shift & 255) - (colour >> shift & 255)) * part) << shift;
			return Channel(16) | Channel(8) | Channel(0);
		}));
	}
}
