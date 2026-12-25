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
}
