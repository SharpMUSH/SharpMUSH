using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

public class RoomTilesTests
{
	[Test]
	public async Task ASmallTownIsReadWhole()
	{
		await Assert.That(RoomTiles.Window([])).IsNull();
		await Assert.That(RoomTiles.Window([(0, 0, 0, 0), (2, -1, 3, 0)], (50, 50))).IsEqualTo((-5, -9, 17, 5));
	}

	[Test]
	public async Task ALargeTownIsReadAroundTheMiddleOfTheView()
	{
		(int, int, int, int)[] town = [(0, 0, 0, 0), (99, 0, 99, 0)];

		var (left, _, right, _) = RoomTiles.Window(town, (50, 0))!.Value;
		await Assert.That(right - left).IsEqualTo(127);
		await Assert.That(left < 50 * 4 && right > 50 * 4).IsTrue();
		await Assert.That(RoomTiles.Window(town, (52, 0))).IsEqualTo(RoomTiles.Window(town, (51, 0))).Because("a small move of the view keeps the pictures it has");
		await Assert.That(RoomTiles.Window(town, (0, 0))!.Value.Left).IsEqualTo(-5);
		await Assert.That(RoomTiles.Window(town, (500, 0))!.Value.Right).IsEqualTo(401);
	}

	[Test]
	public async Task RoomsFurtherApartTakeMoreTiles()
	{
		await Assert.That(RoomTiles.Window([(0, 0, 0, 0), (2, -1, 3, 0)], 8)).IsEqualTo((-5, -13, 29, 5));
	}
}
