using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>What a drag of the wall pen draws, on squares and on both kinds of hexagon.</summary>
public class MapStrokeTests
{
	private static MapLayout Layout(string space) =>
		new(new(new("#50", "Vale", MapKinds.Coordinates, null), null, [], [], null, false) { Space = new(space, -9, -9, 9, 9, [0]) });

	/// <summary>Every place from -9, -9 to 9, 9, each a meadow unless <paramref name="terrain"/> says otherwise, with <paramref name="walls"/> between them.</summary>
	private static MapWallGround Ground(MapLayout layout, Func<int, int, string>? terrain = null, params MapWallDto[] walls) =>
		new(layout, new(0, -9, -9, 9, 9, [.. from y in Enumerable.Range(-9, 19) from x in Enumerable.Range(-9, 19) select new MapCellDto(x, y, terrain?.Invoke(x, y) ?? "meadow")], walls, false));

	private static MapStroke Stroke(MapLayout layout, MapWallShape shape, params (double X, double Y)[] points)
	{
		var stroke = new MapStroke(layout, shape, Ground(layout), points[0].X, points[0].Y);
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
		await Assert.That(Drawn(Stroke(layout, MapWallShape.Line, (5, -90), (150, -104), (283, -92), (290, -4)))).IsEqualTo("0,1/s 1,1/s 2,1/s 3,0/w");
		// One jump of the pointer draws what a slow drag does.
		await Assert.That(Drawn(Stroke(layout, MapWallShape.Line, (5, -90), (283, -92)))).IsEqualTo("0,1/s 1,1/s 2,1/s");
		// Going back takes the last side away, and all the way back leaves the side pressed on.
		await Assert.That(Drawn(Stroke(layout, MapWallShape.Line, (5, -90), (190, -96), (100, -96)))).IsEqualTo("0,1/s");
		// The same side drawn twice counts once.
		await Assert.That(Drawn(Stroke(layout, MapWallShape.Line, (0, -96), (96, -96), (96, 0), (0, 0), (0, -96), (96, -96)))).IsEqualTo("0,1/s 1,0/w 0,-1/n -1,0/e");
	}

	[Test]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ADragFollowsTheSidesOfHexagons(string space)
	{
		var layout = Layout(space);
		// All the way round one hexagon, in straight lines from corner to corner.
		var corners = layout.HexCorners(1, 1);
		var round = Stroke(layout, MapWallShape.Line, [.. corners, corners[0]]);

		await Assert.That(round.Sides().Select(side => MapSides.Owner(space, side.X, side.Y, side.Side)))
			.IsEquivalentTo(layout.Sides.Select(side => MapSides.Owner(space, 1, 1, side)));
		// Clockwise, so the places outside are on its left.
		await Assert.That(round.Sides().Any(side => (side.X, side.Y) == (1, 1))).IsFalse();
	}

	[Test]
	public async Task APressTakesTheNearestSideOfThePlaceUnderIt()
	{
		var square = Layout(MapSpaces.Square);
		await Assert.That(Drawn(Stroke(square, MapWallShape.Line, (48, -90)))).IsEqualTo("0,0/n");
		await Assert.That(Drawn(Stroke(square, MapWallShape.Line, (48, -102)))).IsEqualTo("0,1/s");
		await Assert.That(Drawn(Stroke(square, MapWallShape.Line, (90, -40), (91, -41)))).IsEqualTo("0,0/e");

		foreach (var hex in (MapLayout[])[Layout(MapSpaces.Hex), Layout(MapSpaces.PointyHex)])
		{
			var (cx, cy) = hex.PlaceCentre(2, -1);
			foreach (var side in hex.Sides)
			{
				var (_, _, _, _, dx, dy) = hex.SideLine(2, -1, side)!.Value;
				await Assert.That(Drawn(Stroke(hex, MapWallShape.Line, (cx + dx * 30, cy + dy * 30)))).IsEqualTo($"2,-1/{side}");
			}
		}
	}

	[Test]
	public async Task ABoxGoesRoundThePlacesItCovers()
	{
		var square = Layout(MapSpaces.Square);
		// Over the middles of 0,0 and 1,0, dragged from right to left.
		await Assert.That(Drawn(Stroke(square, MapWallShape.Rectangle, (180, -10), (20, -80)))).IsEqualTo("0,0/n 0,0/s 0,0/w 1,0/n 1,0/e 1,0/s");
		await Assert.That(Drawn(Stroke(square, MapWallShape.Rectangle, (40, -10), (44, -12)))).IsEqualTo("0,0/n 0,0/e 0,0/s 0,0/w").Because("a box over no middle is the place pressed on");

		var hex = Layout(MapSpaces.Hex);
		var (x, y) = hex.PlaceCentre(1, 1);
		await Assert.That(Stroke(hex, MapWallShape.Rectangle, (x - 2, y - 2), (x + 2, y + 2)).Sides()).Count().IsEqualTo(6);
	}

	[Test]
	public async Task ASideWithNoPlaceOnEitherHandIsLeftOut()
	{
		var layout = Layout(MapSpaces.Square);
		var stroke = new MapStroke(layout, MapWallShape.Line, new(layout, new(0, 0, 0, 0, 0, [new(0, 0, "meadow")], [], false)), 5, -96);
		stroke.To(290, -96);
		await Assert.That(Drawn(stroke)).IsEqualTo("0,1/s");
	}

	[Test]
	public async Task ShiftKeepsABoxAsWideAsItIsTall()
	{
		var layout = Layout(MapSpaces.Square);
		var stroke = new MapStroke(layout, MapWallShape.Rectangle, Ground(layout), 20, -20);
		stroke.To(270, -60, even: true);
		await Assert.That(stroke.Box).IsEqualTo((20, -270, 270, -20));
		await Assert.That(stroke.Sides()).Count().IsEqualTo(12).Because("three places by three");
	}

	[Test]
	public async Task AnEllipseLeavesOutTheCornersOfItsBox()
	{
		var layout = Layout(MapSpaces.Square);
		// Five places by five: the middle of each corner place is outside the circle.
		var stroke = Stroke(layout, MapWallShape.Ellipse, (0, 0), (480, -480));
		var inside = stroke.Sides().Select(side => (side.X, side.Y)).ToHashSet();
		await Assert.That(inside).DoesNotContain((0, 0)).And.DoesNotContain((4, 4)).And.Contains((1, 0)).And.Contains((0, 1));
		await Assert.That(stroke.Sides()).Count().IsEqualTo(20);
		await Assert.That(Stroke(layout, MapWallShape.Ellipse, (40, -40)).Sides()).Count().IsEqualTo(4).Because("a click is the clicked place");
	}

	[Test]
	[Arguments(MapSpaces.Square, 10)]
	[Arguments(MapSpaces.Hex, 18)]
	public async Task AClickDrawsAroundTheTerrainJoinedToThePlace(string space, int sides)
	{
		var layout = Layout(space);
		// Four places of water in a row, and one more that touches none of them.
		var ground = Ground(layout, (x, y) => y == 0 && x is >= 0 and < 4 || (x, y) == (6, 6) ? "water" : "meadow");
		var (x, y) = layout.PlaceCentre(2, 0);
		var stroke = new MapStroke(layout, MapWallShape.Terrain, ground, x, y);

		var drawn = stroke.Sides();
		await Assert.That(drawn.Select(side => (side.X, side.Y)).Distinct()).IsEquivalentTo([(0, 0), (1, 0), (2, 0), (3, 0)]);
		await Assert.That(drawn.Count).IsEqualTo(sides);
		await Assert.That(stroke.Cut).IsFalse();
	}

	[Test]
	public async Task AnOutlineStopsWhereTheLoadedPlacesEnd()
	{
		// The map goes from -9 to 9 across; only x 0 to 2 of it is loaded, and all of it is one meadow.
		var layout = Layout(MapSpaces.Square);
		var ground = new MapWallGround(layout, new(0, 0, -9, 2, 9, [.. from y in Enumerable.Range(-9, 19) from x in Enumerable.Range(0, 3) select new MapCellDto(x, y, "meadow")], [], false));
		var stroke = new MapStroke(layout, MapWallShape.Terrain, ground, 40, -40);

		await Assert.That(stroke.Sides().Select(side => side.Side).Distinct()).IsEquivalentTo(["n", "s"]).Because("nothing is known of the places west and east");
		await Assert.That(stroke.Cut).IsTrue();
	}

	[Test]
	public async Task WhatIsDrawnIsSelectedByAClickABoxAndByWhatItIsJoinedTo()
	{
		var layout = Layout(MapSpaces.Square);
		// An L of three walls, a door that leads west out of 1,1, and a wall on its own.
		var ground = Ground(layout, null, new(0, 0, "n", "wall", null), new(1, 0, "n", "wall", null), new(1, 0, "e", "wall", null), new(1, 1, "w", "oneway", null), new(5, 5, "n", "wall", null));
		IReadOnlyList<MapSide> Selected(params (double X, double Y)[] points)
		{
			var stroke = new MapStroke(layout, MapWallShape.Select, ground, points[0].X, points[0].Y);
			foreach (var (x, y) in points.Skip(1)) stroke.To(x, y);
			return stroke.Sides();
		}

		var clicked = Selected((48, -90));
		await Assert.That(clicked).IsEquivalentTo([ground.Owner(new(0, 0, "n"))]);
		await Assert.That(Selected((48, -10))).IsEmpty().Because("nothing is on that side");
		await Assert.That(Selected((-10, 10), (200, -200))).Count().IsEqualTo(4);
		await Assert.That(ground.Joined(clicked[0])).Count().IsEqualTo(4);
		await Assert.That(ground.Joined(new(5, 5, "n"))).Count().IsEqualTo(1);

		var tool = new MapWallTool();
		tool.Use(MapWallShape.Select);
		tool.Select(clicked, add: false);
		tool.Select([ground.Owner(new(5, 5, "n"))], add: true);
		await Assert.That(tool.Selected.Count).IsEqualTo(2);
		tool.Select(clicked, add: true);
		await Assert.That(tool.Selected).IsEquivalentTo([ground.Owner(new(5, 5, "n"))]).Because("a selected side added again leaves the selection");
		tool.Take(MapWallBrush.Window);
		await Assert.That((tool.Shape, tool.Selected.Count)).IsEqualTo((MapWallShape.Line, 0));
	}
}
