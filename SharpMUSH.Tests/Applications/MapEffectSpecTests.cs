using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>The effects over a map's pictures (<c>MAP`EFFECT`&lt;NAME&gt;</c>): reading and writing one, and what it says is wrong.</summary>
public class MapEffectSpecTests
{
	private static MapEffectSpec Read(string text) => MapEffectSpec.Read(text, MapEffectKinds.BuiltIn).Expect<MapEffectSpec>();

	[Test]
	[Arguments("""{"kind":"light","name":"Torches","levels":-1,"on":["torch","camp"],"at":[[3,4],[-5,6]],"colour":"#ffa040","strength":90,"reach":4.5,"flicker":60}""")]
	[Arguments("""{"kind":"fog","levels":"0:","on":"marsh","area":[0,0,12,8],"strength":40,"drift":0}""")]
	[Arguments("""{"kind":"dark","levels":"-9:-1","colour":"#000010","strength":85}""")]
	[Arguments("""{"kind":"sky","sprite":"bat","count":9}""")]
	[Arguments("""{"kind":"fog"}""")]
	[Arguments("""{"kind":"snow","on":"mountain","strength":90,"wind":-40}""")]
	[Arguments("""{"kind":"storm","wind":0}""")]
	[Arguments("""{"kind":"dark","on":"mine"}""")]
	[Arguments("""{"kind":"night","levels":"0:","strength":40,"warmth":70}""")]
	[Arguments("""{"kind":"backdrop","top":"#203040","picture":"/assets/sky.webp"}""")]
	[Arguments("""{"kind":"edge","ground":"water","reach":4}""")]
	public async Task WhatIsWrittenReadsBackTheSame(string text) => await Assert.That(Read(text).Write()).IsEqualTo(text);

	[Test]
	public async Task WhatIsLeftOutIsAsUsual()
	{
		var light = Read("""{"kind":"Light","at":[4,7]}""");

		await Assert.That((light.Value("strength")!.Value.Number, light.Value("reach")!.Value.Number, light.Value("flicker")!.Value.Number, light.Levels)).IsEqualTo((70, 3, 0, (MapLevels?)null));
		await Assert.That(light.At.Single()).IsEqualTo(new MapSpot(4, 7)).Because("one place may stand by itself");
		await Assert.That(Read("""{"kind":"light","strength":70,"colour":"#ffb45a"}""").Write()).IsEqualTo("""{"kind":"light"}""");
		await Assert.That(Read("""{"kind":"Storm","colour":"#cfe2f4","wind":45}""").Write()).IsEqualTo("""{"kind":"storm"}""");
	}

	[Test]
	[Arguments("""{"kind":"frogs"}""", "'kind' is one of light, dark, night, fog, sky, backdrop, edge, rain,")]
	[Arguments("""{"kind":"dark","reach":3}""", "'reach' is not part of a 'dark' effect: it has kind, name, levels, on, at, area, colour, strength.")]
	[Arguments("""{"kind":"night","colour":"#000010"}""", "'colour' is not part of a 'night' effect: it has kind, name, levels, strength, warmth.")]
	[Arguments("""{"kind":"night","warmth":101}""", "'warmth' is a number from 0 to 100.")]
	[Arguments("""{"kind":"light","reach":50}""", "'reach' is a number from 0.5 to 20.")]
	[Arguments("""{"kind":"fog","area":[5,0,1,3]}""", "'area' is [left, bottom, right, top]")]
	[Arguments("""{"kind":"fog","at":[1,2,3]}""", "'at' is a place, such as [4,7]")]
	[Arguments("""{"kind":"fog","levels":"up"}""", "'levels' is a level")]
	[Arguments("""{"kind":"sky"}""", "'sprite' names one of the tile set's sky pictures.")]
	[Arguments("""{"kind":"sky","sprite":"bat","count":0}""", "'count' is a number from 1 to 60.")]
	[Arguments("""{"kind":"edge"}""", "'ground' names a terrain type")]
	[Arguments("""{"kind":"backdrop","on":"water"}""", "'on' is not part of a 'backdrop' effect")]
	[Arguments("""{"kind":"backdrop","picture":"javascript:alert(1)"}""", "'picture' is the address of a picture")]
	[Arguments("""{"kind":"backdrop","picture":"//elsewhere.example/sky.webp"}""", "'picture' is the address of a picture")]
	[Arguments("""{"kind":"backdrop","picture":"https://a.example/x\")\u007d"}""", "'picture' is the address of a picture")]
	[Arguments("""{"kind":"rain","wind":200}""", "'wind' is a number from -100 to 100.")]
	[Arguments("""{"kind":"fog","kind":"dark"}""", "This names a field twice.")]
	[Arguments("[1]", "An effect is a JSON object")]
	public async Task AMistakeIsNamed(string text, string message) =>
		await Assert.That(MapEffectSpec.Read(text, MapEffectKinds.BuiltIn).Expect<Error<string>>().Value).Contains(message);

	[Test]
	public async Task AnEffectOfAnotherKindKeepsWhereItLiesAndHowStrongItIs()
	{
		var fog = Read("""{"kind":"fog","name":"Smoke","on":"camp","strength":40,"drift":90}""");

		await Assert.That(fog.As(MapEffectKinds.BuiltIn.Find("snow")!).Write()).IsEqualTo("""{"kind":"snow","name":"Smoke","on":"camp","strength":40}""");
		await Assert.That(fog.As(MapEffectKinds.BuiltIn.Find("backdrop")!).Write()).IsEqualTo("""{"kind":"backdrop","name":"Smoke"}""");
	}

	[Test]
	public async Task AStrengthTheOtherKindDoesNotTakeIsLeftToItsDefault()
	{
		var dim = MapEffectKindJson.Read(System.Text.Json.Nodes.JsonNode.Parse("""{"id":"dim","fields":[{"id":"strength","most":50,"default":25}],"parts":[{"draw":"tint"}]}""")!.AsObject()).Expect<MapEffectKind>();

		await Assert.That(Read("""{"kind":"dark","strength":80}""").As(dim).Write()).IsEqualTo("""{"kind":"dim"}""");
		await Assert.That(Read("""{"kind":"dark","strength":40}""").As(dim).Write()).IsEqualTo("""{"kind":"dim","strength":40}""");
	}

	[Test]
	public async Task ManyEffectsAreAJsonListAndNothingMore()
	{
		await Assert.That(MapEffectSpec.ReadSome("""[{"kind":"fog"},{"kind":"rain"}]""", MapEffectKinds.BuiltIn).Expect<IReadOnlyList<MapEffectSpec>>().Count).IsEqualTo(2);
		await Assert.That(MapEffectSpec.ReadSome("""[{"kind":"fog"}],"ignored":true""", MapEffectKinds.BuiltIn) is Error<string>).IsTrue();
	}

	[Test]
	public async Task ANumberRoundsToOneItsFieldTakes()
	{
		var thick = MapField.Number("thick", 0.5, 10, 1);

		var least = thick.Read(System.Text.Json.Nodes.JsonValue.Create(0.5)).Expect<MapSetting>().Number;
		await Assert.That(least).IsEqualTo(0.5);
		await Assert.That(thick.Read(System.Text.Json.Nodes.JsonValue.Create(1.4)).Expect<MapSetting>().Number).IsEqualTo(1);
	}

	[Test]
	public async Task AKindThatIsNotTheGamesOwnIsReadAndDrawnAsItsDefinitionSays()
	{
		var spores = new MapEffectKind("spores", MapEffectGround.Anywhere, [MapField.Number("thick", 0, 10, 5), MapField.Number("strength", 0, 100, 50)],
			[new(MapDrawing.Haze, new Dictionary<string, MapSetting> { ["colour"] = "#80a040", ["strength"] = 60 }), new(MapDrawing.Flash)]);
		var kinds = new MapEffectKinds([.. MapEffectKinds.BuiltIn.All, spores]);

		var effect = MapEffectSpec.Read("""{"kind":"spores","thick":7}""", kinds).Expect<MapEffectSpec>();

		await Assert.That(effect.Write()).IsEqualTo("""{"kind":"spores","thick":7}""");
		var (haze, flash) = (spores.Parts[0].Of(effect), spores.Parts[1].Of(effect));
		await Assert.That((haze["colour"].Text, haze["strength"].Number, haze["drift"].Number)).IsEqualTo(("#80a040", 30, 30)).Because("the effect's strength scales the part's");
		await Assert.That(flash["strength"].Number).IsEqualTo(50);
		await Assert.That(MapEffectSpec.Read("""{"kind":"spores"}""", MapEffectKinds.BuiltIn) is Error<string>).IsTrue();
	}

	[Test]
	public async Task ABackdropIsWrittenAsCssThatItsAddressCannotLeave()
	{
		static MapEffectsDto Of(string picture) => new([16, 0, 0, -16],
			[new([new("backdrop", new Dictionary<string, MapSetting> { ["top"] = "#102030", ["bottom"] = "red;}", ["picture"] = picture })])]);

		await Assert.That(Of("").Css()).IsEqualTo("linear-gradient(#102030, #000000)");
		await Assert.That(Of("https://a.example/\");x").Css()).IsEqualTo("url(\"https://a.example/%22);x\") center / cover no-repeat, linear-gradient(#102030, #000000)");
		await Assert.That(((MapEffectsDto?)null).Css()).IsNull();
	}

	[Test]
	public async Task APaletteNamingAFieldTwiceIsAMistakeToo() =>
		await Assert.That(MapPaletteSpec.Read("""{"hue":1,"hue":2}""").Expect<Error<string>>().Value).IsEqualTo("This names a field twice.");

	[Test]
	[Arguments("-1", -1, -1)]
	[Arguments("-3:-1", -3, -1)]
	[Arguments("0:", 0, int.MaxValue)]
	[Arguments(":-1", int.MinValue, -1)]
	[Arguments(":2147483647", int.MinValue, int.MaxValue)]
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
	public async Task AnythingThatIsNotJsonIsSoftcode(string text, bool written) => await Assert.That(MapEffectSpec.IsWritten(text)).IsEqualTo(written);
}
