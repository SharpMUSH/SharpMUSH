using System.Text.Json.Nodes;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>The colours of a level that has night effects: part of the way from its palette to the tile set's <c>night</c> palette.</summary>
public class MapNightTests
{
	private const int Grass = 0x40A040, Roof = 0xA04030, NightGrass = 0x204020, NightRoof = 0x402010, LitGrass = 0x60A050, LitRoof = 0xC06040;

	private static readonly MapPaletteDto Day = new("day", "", TileColours.Join([0, Grass, Roof]), null) { Light = new(Clouds: 10) };
	private static readonly MapPaletteDto Autumn = new("autumn", "Autumn", TileColours.Join([0, 0xA08040, Roof]), null);
	private static readonly MapPaletteDto Night = new("night", "Night", TileColours.Join([0, NightGrass, NightRoof]), TileColours.Join([0, LitGrass, LitRoof])) { Light = new(Glow: 40) };

	private static MapPaletteDto Shown(MapPaletteDto palette, IReadOnlyList<MapPaletteDto> palettes, params (int Strength, int Warmth)[] nights) =>
		MapNight.Over(palette, palettes, new([16, 0, 0, -16], [.. nights.Select(night => new MapLaidEffectDto(
			[new(MapDrawing.Night.Id, new Dictionary<string, MapSetting> { ["strength"] = night.Strength, ["warmth"] = night.Warmth })]))]));

	private static int[] Colours(MapPaletteDto palette) => TileColours.Split(palette.Colours);
	private static int[] Lit(MapPaletteDto palette) => TileColours.Split(palette.Lit!);

	[Test]
	public async Task AtFullStrengthItIsTheSetsNightUnderTheNameOfTheMapsPalette()
	{
		var shown = Shown(Day, [Day, Autumn, Night], (100, 0));

		await Assert.That((shown.Id, shown.Colours, shown.Lit, shown.Light)).IsEqualTo(("day", Night.Colours, Night.Lit, Night.Light! with { Clouds = 0 }));
		await Assert.That(shown.Day).IsEqualTo(Day).Because("a reader who asks for more contrast sees the palette without the night");
	}

	[Test]
	public async Task HalfwayTheLandIsHalfDarkAndTheLampsAreMostlyLit()
	{
		var shown = Shown(Day, [Day, Night], (50, 0));

		await Assert.That(Colours(shown)).IsEquivalentTo([0, 0x307030, 0x703020]);
		await Assert.That(Lit(shown)[1] >> 16).IsBetween(0x55, LitGrass >> 16).Because("windows are lit before the land is dark");
		await Assert.That(shown.Light).IsEqualTo(new MapLightDto(Glow: 20, Clouds: 5));
	}

	[Test]
	public async Task WarmLightMakesTheLandMoreOrange()
	{
		static int RedOverBlue(int colour) => (colour >> 16) - (colour & 255);
		var (plain, warm) = (Shown(Day, [Day, Night], (30, 0)), Shown(Day, [Day, Night], (30, 80)));

		await Assert.That(RedOverBlue(Colours(warm)[1])).IsGreaterThan(RedOverBlue(Colours(plain)[1]));
		await Assert.That((Colours(warm)[0], warm.Day)).IsEqualTo((0, Day)).Because("number 0 is see-through");
	}

	[Test]
	public async Task APaletteTheMapChoseGetsDarkToo() =>
		await Assert.That(Colours(Shown(Autumn, [Day, Autumn, Night], (50, 0)))[1]).IsEqualTo(0x606030);

	[Test]
	public async Task WithoutANightPaletteOrAnEffectNothingChanges()
	{
		await Assert.That(Shown(Day, [Day, Autumn], (100, 50))).IsEqualTo(Day);
		await Assert.That(Shown(Day, [Day, Night])).IsEqualTo(Day);
		await Assert.That(MapNight.Over(Day, [Day, Night], null)).IsEqualTo(Day);
	}

	[Test]
	[Arguments(0)]
	[Arguments(80)]
	public async Task TheLastNightOfALevelCounts(int warmth) =>
		await Assert.That(Shown(Day, [Day, Night], (100, 0), (0, warmth)).Colours).IsEqualTo(Day.Colours).Because("a map's own effect comes after a package's");

	[Test]
	public async Task ABorrowedPicturesColoursGetDarkWithTheRest()
	{
		static MapPaletteDto With(MapPaletteDto palette, int colour) => palette with { Pages = [new(3, TileColours.Join([0, colour]), null)] };

		var shown = Shown(With(Day, 0x808080), [With(Day, 0x808080), With(Night, 0x202040)], (100, 0));

		await Assert.That(shown.Pages.Single().Colours).IsEqualTo(TileColours.Join([0, 0x202040]));
	}

	[Test]
	[Arguments("level", true)]
	[Arguments("places", false)]
	public async Task APackagesKindWithNightLiesOnTheWholeLevel(string lies, bool fits)
	{
		var kind = MapEffectKindJson.Read((JsonObject)JsonNode.Parse($$"""{"id":"eclipse","lies":"{{lies}}","parts":[{"draw":"night","set":{"strength":90} }]}""")!);

		await Assert.That(kind is MapEffectKind).IsEqualTo(fits);
		if (kind is Error<string> error) await Assert.That(error.Value).Contains("'lies: level'");
	}
}
