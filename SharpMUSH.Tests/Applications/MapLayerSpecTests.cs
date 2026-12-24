using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>The layers over a map's pictures (<c>MAP`LAYERS`&lt;NAME&gt;</c>): reading and writing one, and what it says is wrong.</summary>
public class MapLayerSpecTests
{
	private static MapLayerSpec Read(string text) => MapLayerSpec.Read(text).Expect<MapLayerSpec>();

	[Test]
	[Arguments("""{"kind":"light","name":"Torches","levels":-1,"on":["torch","camp"],"at":[[3,4],[-5,6]],"colour":"#ffa040","strength":90,"reach":4.5,"flicker":60}""")]
	[Arguments("""{"kind":"fog","levels":"0:","on":"marsh","area":[0,0,12,8],"strength":40,"drift":0}""")]
	[Arguments("""{"kind":"dark","levels":"-9:-1","colour":"#000010","strength":85}""")]
	[Arguments("""{"kind":"sky","sprite":"bat","count":9}""")]
	[Arguments("""{"kind":"fog"}""")]
	[Arguments("""{"kind":"weather","effect":"snow","on":"mountain","strength":90,"wind":-40}""")]
	[Arguments("""{"kind":"weather","effect":"storm","wind":0}""")]
	public async Task WhatIsWrittenReadsBackTheSame(string text) => await Assert.That(Read(text).Write()).IsEqualTo(text);

	[Test]
	public async Task WhatIsLeftOutIsAsUsual()
	{
		var light = Read("""{"kind":"Light","at":[4,7]}""");

		await Assert.That((light.Strength, light.Reach, light.Flicker, light.Levels)).IsEqualTo((70, 3.0, 0, (MapLevels?)null));
		await Assert.That(light.At.Single()).IsEqualTo(new MapSpot(4, 7)).Because("one place may stand by itself");
		await Assert.That(Read("""{"kind":"light","strength":70,"colour":"#ffb45a"}""").Write()).IsEqualTo("""{"kind":"light"}""");
		await Assert.That(Read("""{"kind":"weather","effect":"Storm","colour":"#cfe2f4","wind":45}""").Write()).IsEqualTo("""{"kind":"weather","effect":"storm"}""");
	}

	[Test]
	[Arguments("""{"kind":"rain"}""", "'kind' is one of light, fog, dark, sky, weather.")]
	[Arguments("""{"kind":"dark","reach":3}""", "'reach' is not part of a dark layer: it has kind, name, levels, colour, strength.")]
	[Arguments("""{"kind":"light","reach":50}""", "'reach' is a number of places from 0.5 to 20.")]
	[Arguments("""{"kind":"fog","area":[5,0,1,3]}""", "'area' is [left, bottom, right, top]")]
	[Arguments("""{"kind":"fog","at":[1,2,3]}""", "'at' is a place, such as [4,7]")]
	[Arguments("""{"kind":"fog","levels":"up"}""", "'levels' is a level")]
	[Arguments("""{"kind":"sky"}""", "A sky layer names one of the tile set's sky pictures as 'sprite'.")]
	[Arguments("""{"kind":"sky","sprite":"bat","count":0}""", "'count' is a number from 1 to 60.")]
	[Arguments("""{"kind":"weather"}""", "'effect' is one of rain, storm, snow, hail,")]
	[Arguments("""{"kind":"weather","effect":"frogs"}""", "'effect' is one of rain,")]
	[Arguments("""{"kind":"weather","effect":"rain","wind":200}""", "'wind' is a number from -100 to 100.")]
	[Arguments("""{"kind":"fog","kind":"dark"}""", "This names a field twice.")]
	[Arguments("[1]", "A layer is a JSON object")]
	public async Task AMistakeIsNamed(string text, string message) =>
		await Assert.That(MapLayerSpec.Read(text).Expect<Error<string>>().Value).Contains(message);

	[Test]
	public async Task APaletteNamingAFieldTwiceIsAMistakeToo() =>
		await Assert.That(MapPaletteSpec.Read("""{"hue":1,"hue":2}""").Expect<Error<string>>().Value).IsEqualTo("This names a field twice.");

	[Test]
	[Arguments("-1", -1, -1)]
	[Arguments("-3:-1", -3, -1)]
	[Arguments("0:", 0, int.MaxValue)]
	[Arguments(":-1", int.MinValue, -1)]
	public async Task LevelsAreOneOrARange(string text, int first, int last)
	{
		var levels = MapLevels.Read(text)!.Value;
		await Assert.That((levels.First, levels.Last, levels.ToString())).IsEqualTo((first, last, text));
	}

	[Test]
	[Arguments("9,4:0,-2", 0, -2, 9, 4)]
	[Arguments("3, 5", 3, 5, 3, 5)]
	public async Task AnAreaIsTwoOppositeCorners(string text, int left, int bottom, int right, int top) =>
		await Assert.That(MapArea.Read(text)).IsEqualTo(new MapArea(left, bottom, right, top));

	[Test]
	public async Task WhatIsNoRangeAndNoAreaIsNeither()
	{
		foreach (var text in (string[])["", ":", "2:1", "a", "1:2:3"]) await Assert.That(MapLevels.Read(text)).IsNull().Because(text);
		foreach (var text in (string[])["", "1", "1,2,3", "1,2:3", "a,b"]) await Assert.That(MapArea.Read(text)).IsNull().Because(text);
	}

	[Test]
	[Arguments("none", true)]
	[Arguments(" {\"kind\":\"fog\"}", true)]
	[Arguments("u(me/fog,%0)", false)]
	public async Task AnythingThatIsNotJsonIsSoftcode(string text, bool written) => await Assert.That(MapLayerSpec.IsWritten(text)).IsEqualTo(written);
}
