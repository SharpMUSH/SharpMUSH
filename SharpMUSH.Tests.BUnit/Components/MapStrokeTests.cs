using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>What a drag of the wall pen draws, on squares and on both kinds of hexagon.</summary>
public class MapStrokeTests
{
	private static MapLayout Layout(string space) =>
		new(new(new("#50", "Vale", MapKinds.Coordinates, null), null, [], [], null, false) { Space = new(space, -9, -9, 9, 9, [0]) });

	private static MapStroke Stroke(MapLayout layout, bool around, params (double X, double Y)[] points)
	{
		var stroke = new MapStroke(layout, around, _ => true, points[0].X, points[0].Y);
		foreach (var (x, y) in points.Skip(1)) stroke.To(x, y);
		return stroke;
	}

	private static string Drawn(MapStroke stroke) => string.Join(' ', stroke.Sides().Select(side => $"{side.X},{side.Y}/{side.Side}"));

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ASideIsTheSameLineFromTheOtherSideOfIt(string space)
	{
		var layout = Layout(space);
		foreach (var side in layout.Sides)
		{
			var (x, y, back) = MapSides.Beyond(space, 2, 3, side);
			var here = layout.SideLine(2, 3, side)!.Value;
			var there = layout.SideLine(x, y, back)!.Value;
			await Assert.That((Corner.At(here.X1, here.Y1), Corner.At(here.X2, here.Y2))).IsEqualTo((Corner.At(there.X2, there.Y2), Corner.At(there.X1, there.Y1)))
				.Because($"{side} of a {space} place is {back} of the one beyond");
			await Assert.That(MapSides.Owner(space, 2, 3, side)).IsEqualTo(MapSides.Owner(space, x, y, back));
			await Assert.That(MapSides.Beyond(space, x, y, back)).IsEqualTo((2, 3, side));
		}
	}

	[Test]
	public async Task ADragGoesAlongTheSidesAndRoundTheCorners()
	{
		// Places are 96 across, and y runs down the drawing: the top of place 0,0 is at -96.
		var layout = Layout(MapSpaces.Square);

		// A loose line east along the top of 0,0 to 2,0, then down the east side of 2,0. The place on its left has each side.
		await Assert.That(Drawn(Stroke(layout, false, (5, -90), (150, -104), (283, -92), (290, -4)))).IsEqualTo("0,1/s 1,1/s 2,1/s 3,0/w");
		// One jump of the pointer draws what a slow drag does.
		await Assert.That(Drawn(Stroke(layout, false, (5, -90), (283, -92)))).IsEqualTo("0,1/s 1,1/s 2,1/s");
		// Going back takes the last side away, and all the way back leaves the side pressed on.
		await Assert.That(Drawn(Stroke(layout, false, (5, -90), (190, -96), (100, -96)))).IsEqualTo("0,1/s");
		// The same side drawn twice counts once.
		await Assert.That(Drawn(Stroke(layout, false, (0, -96), (96, -96), (96, 0), (0, 0), (0, -96), (96, -96)))).IsEqualTo("0,1/s 1,0/w 0,-1/n -1,0/e");
	}

	[Test]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ADragFollowsTheSidesOfHexagons(string space)
	{
		var layout = Layout(space);
		// All the way round one hexagon, in straight lines from corner to corner.
		var corners = layout.HexCorners(1, 1);
		var round = Stroke(layout, false, [.. corners, corners[0]]);

		await Assert.That(round.Sides().Select(side => MapSides.Owner(space, side.X, side.Y, side.Side)))
			.IsEquivalentTo(layout.Sides.Select(side => MapSides.Owner(space, 1, 1, side)));
		// Clockwise, so the places outside are on its left.
		await Assert.That(round.Sides().Any(side => (side.X, side.Y) == (1, 1))).IsFalse();
	}

	[Test]
	public async Task APressTakesTheNearestSideOfThePlaceUnderIt()
	{
		var square = Layout(MapSpaces.Square);
		await Assert.That(Drawn(Stroke(square, false, (48, -90)))).IsEqualTo("0,0/n");
		await Assert.That(Drawn(Stroke(square, false, (48, -102)))).IsEqualTo("0,1/s");
		await Assert.That(Drawn(Stroke(square, false, (90, -40), (91, -41)))).IsEqualTo("0,0/e");

		foreach (var hex in (MapLayout[])[Layout(MapSpaces.Hex), Layout(MapSpaces.PointyHex)])
		{
			var (cx, cy) = hex.PlaceCentre(2, -1);
			foreach (var side in hex.Sides)
			{
				var (_, _, _, _, dx, dy) = hex.SideLine(2, -1, side)!.Value;
				await Assert.That(Drawn(Stroke(hex, false, (cx + dx * 30, cy + dy * 30)))).IsEqualTo($"2,-1/{side}");
			}
		}
	}

	[Test]
	public async Task ABoxGoesRoundThePlacesItCovers()
	{
		var square = Layout(MapSpaces.Square);
		// Over the middles of 0,0 and 1,0, dragged from right to left.
		await Assert.That(Drawn(Stroke(square, true, (180, -10), (20, -80)))).IsEqualTo("0,0/n 0,0/s 0,0/w 1,0/n 1,0/e 1,0/s");
		await Assert.That(Drawn(Stroke(square, true, (40, -10), (44, -12)))).IsEqualTo("0,0/n 0,0/e 0,0/s 0,0/w").Because("a box over no middle is the place pressed on");

		var hex = Layout(MapSpaces.Hex);
		var (x, y) = hex.PlaceCentre(1, 1);
		await Assert.That(Stroke(hex, true, (x - 2, y - 2), (x + 2, y + 2)).Sides()).Count().IsEqualTo(6);
	}

	[Test]
	public async Task ASideWithNoPlaceOnEitherHandIsLeftOut()
	{
		var stroke = new MapStroke(Layout(MapSpaces.Square), false, place => place == (0, 0), 5, -96);
		stroke.To(290, -96);
		await Assert.That(Drawn(stroke)).IsEqualTo("0,1/s");
	}
}
