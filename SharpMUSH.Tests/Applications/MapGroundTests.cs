using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>Tests for the terrain a plan paints on a map, and for the areas land is made on.</summary>
public class MapGroundTests
{
	private static MapGround Ground(params (int X, int Y, string? Type)[] places) => new(0, places.ToDictionary(place => (place.X, place.Y), place => place.Type));

	[Test]
	public async Task PaintedPlacesKeepTheirNamesAndErasedPlacesAreRemoved()
	{
		var cells = new MapCellsDto(0, 0, 0, 9, 9,
			[new(1, 1, "grass") { Name = "Old Mill" }, new(2, 1, "water") { Closed = true, Reason = "Too deep." }, new(3, 1, "grass")], [], false);

		var shown = Ground((1, 1, "water"), (3, 1, null), (4, 1, "sand"), (30, 1, "sand")).Over(cells).Cells;

		await Assert.That(shown).IsEquivalentTo(
		[
			new MapCellDto(1, 1, "water") { Name = "Old Mill", Closed = true, Reason = "Too deep." },
			new(2, 1, "water") { Closed = true, Reason = "Too deep." },
			new(4, 1, "sand"),
		]).Because("a place is closed when the other places of its type are closed, and places outside the window are left out");
		await Assert.That(Ground((1, 1, "water")).Over(cells with { Level = 1 }).Cells).IsEquivalentTo(cells.Cells);
	}

	[Test]
	public async Task AMapGrowsToIncludePaintedPlaces()
	{
		var land = new MapSpaceDto(MapSpaces.Square, 0, 0, 9, 9, [0]);
		await Assert.That(Ground((-4, 2, "grass"), (20, 3, null)).Over(land) is { Left: -4, Bottom: 0, Right: 9, Top: 9 }).IsTrue();

		var hexes = new MapSpaceDto(MapSpaces.Hex, 0, 0, 2, 2, [0]) { LeanLeast = 0, LeanMost = 6 };
		var over = Ground((4, 4, "grass")).Over(hexes);
		await Assert.That((over.Right, over.Top, over.LeanMost)).IsEqualTo((4, 4, (int?)MapSpaceDto.Lean(MapSpaces.Hex, 4, 4)));
	}

	[Test]
	[Arguments("")]
	[Arguments("3,4")]
	[Arguments("3=g:grass|g")]
	[Arguments("x,4=g:grass|g")]
	[Arguments("99999999,4=g:grass|g")]
	[Arguments("3,4=g:Not a type!|g")]
	public async Task GroundThatCannotBeReadIsRefused(string text) => await Assert.That(MapGround.Read(text, 0) is Error<string>).IsTrue();

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task AnAreaIncludesBothCornersInAnyOrder(string space)
	{
		var (one, other) = ((-3, 5), (4, -2));
		var area = LandArea.Between(space, one, other);
		var places = area.Places.ToList();

		await Assert.That(places.Count).IsEqualTo((int)area.Count);
		await Assert.That(places).Contains(one).And.Contains(other);
		await Assert.That(LandArea.Between(space, other, one)).IsEqualTo(area);
	}

	[Test]
	public async Task TheWholeMapIncludesEveryPlace()
	{
		var square = LandArea.Whole(new(MapSpaces.Square, -5, -4, 5, 4, [0]))!;
		await Assert.That((square.X, square.Y, square.Width, square.Height)).IsEqualTo((-5, -4, 11, 9));
		await Assert.That(LandArea.Whole(new(MapSpaces.Square, 0, 0, 0, 0, []))).IsNull();

		var made = new LandArea(MapSpaces.Hex, 0, 0, 12, 8);
		var places = made.Places.ToList();
		var leans = places.Select(place => MapSpaceDto.Lean(MapSpaces.Hex, place.X, place.Y)).ToList();
		var whole = LandArea.Whole(new(MapSpaces.Hex, places.Min(place => place.X), places.Min(place => place.Y), places.Max(place => place.X), places.Max(place => place.Y), [0])
		{
			LeanLeast = leans.Min(),
			LeanMost = leans.Max(),
		});
		await Assert.That(whole).IsEqualTo(made);
	}
}
