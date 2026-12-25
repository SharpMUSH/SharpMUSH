using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.BUnit.Components;

public class MapGroundBlockTests
{
	private static List<MapGroundBlock> Blocks(IReadOnlyList<MapCellDto> places, params MapLegendDto[] legend) =>
		MapGroundBlock.Of(places, new HashSet<MapCellDto>(), new("square", legend.ToDictionary(entry => entry.Type), new HashSet<string>()));

	private static List<MapCellDto> Land() => [.. from y in Enumerable.Range(-20, 40) from x in Enumerable.Range(-20, 40) select new MapCellDto(x, y, "grass")];

	[Test]
	public async Task PaintingAPlaceChangesItsBlockAlone()
	{
		var before = Blocks(Land());
		var after = Blocks([.. Land().Select(place => (place.X, place.Y) == (-1, 17) ? place with { Type = "sand" } : place)]);

		await Assert.That(before.Sum(block => block.Places.Count)).IsEqualTo(1600);
		await Assert.That(after.Except(before).Select(block => (block.Column, block.Row))).IsEquivalentTo([(-1, 1)]);
	}

	[Test]
	public async Task ANewToneInTheLegendChangesEveryBlock()
	{
		var before = Blocks(Land(), new MapLegendDto("grass", "Grass", "green", null));

		await Assert.That(Blocks(Land(), new MapLegendDto("grass", "Grass", "green", null)).Except(before)).IsEmpty();
		await Assert.That(Blocks(Land(), new MapLegendDto("grass", "Grass", "gold", null)).Except(before).Count()).IsEqualTo(before.Count);
	}

	[Test]
	public async Task ABlockThatLooksTheSameIsKeptWithItsIcons()
	{
		var before = Blocks(Land());
		var after = MapGroundBlock.Of([.. Land().Select(place => (place.X, place.Y) == (-1, 17) ? place with { Type = "sand" } : place)], new HashSet<MapCellDto>(),
			new("square", new Dictionary<string, MapLegendDto>(), new HashSet<string>()), before);

		await Assert.That(after.Where(block => !before.Any(there => ReferenceEquals(there, block))).Select(block => (block.Column, block.Row))).IsEquivalentTo([(-1, 1)]);
	}

	[Test]
	public async Task IconsAreNumberedTheSameWhicheverPlaceComesFirst()
	{
		MapIconKind forest = new("<path d='M0,0'/>", "--room-tone: green;", false, false), hill = new("<path d='M1,1'/>", null, false, false);

		var icons = MapIconKinds.Of([forest, hill, forest], "square");

		await Assert.That(icons.Numbers.Count).IsEqualTo(2);
		await Assert.That(MapIconKinds.Of([hill, forest], "square")).IsEqualTo(icons);
		await Assert.That(MapIconKinds.Of([hill, forest with { Odd = true }], "square")).IsNotEqualTo(icons);
		await Assert.That(MapIconKinds.Of([hill, forest], "hex")).IsNotEqualTo(icons).Because("a hex map's icons stand further apart");
	}
}
