using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>The palettes a map defines (<c>MAP`PALETTES`&lt;NAME&gt;</c>): reading and writing one, what it makes of a tile set's colours, and what it says is wrong.</summary>
public class MapPaletteSpecTests
{
	private const int Grass = 0x40A040, Roof = 0xA04030;

	private static readonly MapPaletteDto[] Set =
	[
		new("day", "", TileColours.Join([0, Grass, Roof]), null) { Light = new(Clouds: 10) },
		new("night", "Night", TileColours.Join([0, 0x183828, 0x381818]), TileColours.Join([0, 0x60A050, 0xC06040])) { Light = new(Glow: 40) },
	];

	private static MapPaletteSpec Read(string text) => MapPaletteSpec.Read(text).Expect<MapPaletteSpec>();
	private static int[] Colours(string text) => TileColours.Split(Read(text).Of("mine", Set).Colours);

	[Test]
	public async Task WhatIsWrittenReadsBackTheSame()
	{
		const string text = """{"name":"Blood moon","from":"night","brightness":-10,"contrast":20,"saturation":30,"hue":-45,"shadows":"#200010","highlights":"#ff8060","strength":70,"only":["#200010","#ff8060"],"swap":{"#40a040":"#a04878"},"light":{"glow":60,"clouds":5,"mist":20,"blur":30}}""";

		await Assert.That(Read(text).Write()).IsEqualTo(text);
		await Assert.That(Read("{}").Write()).IsEqualTo("{}");
	}

	[Test]
	public async Task APaletteThatChangesNothingIsTheOneItStartsFrom()
	{
		var same = Read("""{"from":"Night"}""").Of("mine", Set);

		await Assert.That((same.Id, same.Name, same.Colours, same.Lit, same.Light)).IsEqualTo(("mine", "mine", Set[1].Colours, Set[1].Lit, Set[1].Light));
		await Assert.That(Read("""{"from":"gone"}""").Of("mine", Set).Colours).IsEqualTo(Set[0].Colours).Because("a palette the set lacks leaves the set's own");
	}

	[Test]
	public async Task GreyHasNoHueAndNumberZeroStaysNothing()
	{
		var colours = Colours("""{"saturation":-100}""");

		await Assert.That(colours[0]).IsEqualTo(0);
		foreach (var colour in colours[1..]) await Assert.That(Math.Abs((colour >> 16) - (colour & 255))).IsLessThanOrEqualTo(2);
	}

	[Test]
	public async Task LighterAndDarkerAreThat()
	{
		static int Sum(int colour) => (colour >> 16) + (colour >> 8 & 255) + (colour & 255);

		await Assert.That(Sum(Colours("""{"brightness":40}""")[1])).IsGreaterThan(Sum(Grass));
		await Assert.That(Sum(Colours("""{"brightness":-40}""")[1])).IsLessThan(Sum(Grass));
	}

	[Test]
	public async Task ASwappedColourIsExactlyThatAndTheRestStay()
		=> await Assert.That(Colours("""{"swap":{"#40a040":"#a04878"}}""")).IsEquivalentTo([0, 0xA04878, Roof]);

	[Test]
	public async Task OnlyLeavesTheListedColours()
		=> await Assert.That(Colours("""{"only":["#306030","#ffffff","#c03020"]}""")).IsEquivalentTo([0, 0x306030, 0xC03020]);

	[Test]
	public async Task ASmoothSetIsGradedButPassesOverSingleColours()
	{
		var every = Enumerable.Range(0, 9 * 9 * 9).Select(at => (at / 81 * 255 / 8) << 16 | (at / 9 % 9 * 255 / 8) << 8 | at % 9 * 255 / 8).Prepend(0).ToArray();
		MapPaletteDto[] smooth = [new("day", "", TileColours.Join(every), null)];

		await Assert.That(smooth[0].Smooth).IsTrue();
		await Assert.That(Set[0].Smooth).IsFalse();
		await Assert.That(Read("""{"only":["#ffffff"],"swap":{"#ffffff":"#000000"}}""").Of("mine", smooth).Colours).IsEqualTo(smooth[0].Colours);
		await Assert.That(Read("""{"brightness":-30}""").Of("mine", smooth).Colours).IsNotEqualTo(smooth[0].Colours);
	}

	[Test]
	[Arguments("{", "This is not JSON (line 1, character 2).")]
	[Arguments("night", "This is not JSON (line 1, character 2).")]
	[Arguments("[1]", "A palette is a JSON object, such as {\"brightness\":20}.")]
	[Arguments("{\"glow\":20}", "'glow' is not part of a palette: it has name, from, brightness, contrast, saturation, hue, shadows, highlights, strength, only, swap, light.")]
	[Arguments("{\"hue\":400}", "'hue' is a number from -180 to 180.")]
	[Arguments("{\"shadows\":\"blue\"}", "'shadows' needs a colour such as \"#3a5f8c\".")]
	[Arguments("{\"light\":{\"fog\":3}}", "'fog' is not part of 'light': it has glow, clouds, mist, blur.")]
	public async Task AMistakeIsNamed(string text, string problem)
		=> await Assert.That(MapPaletteSpec.Read(text).Expect<Error<string>>().Value).IsEqualTo(problem);

	[Test]
	[Arguments("blood-moon", true)]
	[Arguments("", false)]
	[Arguments("blood moon", false)]
	[Arguments("a`b", false)]
	public async Task AnIdIsOneWord(string id, bool good) => await Assert.That(MapPaletteSpec.IsId(id)).IsEqualTo(good);
}
