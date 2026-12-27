using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.Packages;

/// <summary>How a tile set draws ground of different heights: the cliffs, and what stands on high ground.</summary>
public class TileHeightTests
{
	/// <summary>The colour of the top and of the foot of the cliffs in <see cref="WithCliffAsync"/>.</summary>
	private const uint Edge = 0x503018, Foot = 0x281808;

	/// <summary>The set of <see cref="TileMapFixture.Set"/> with a cliff on its mountains, which its other grounds use as well.</summary>
	private static Task<TileSet> WithCliffAsync() => TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("tiles: t/rock.png }", "tiles: t/rock.png, cliff: t/cliff.png }")
		.Replace("patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }", ""), ("t/cliff.png", TileMapFixture.Png(16, 6, (_, y) => y < 3 ? Edge : Foot)));

	private static TileGrid Grid(TileSet set, TileLattice lattice, int left, int top, int width, int height, Func<int, int, string> land, Func<int, int, int> heights)
	{
		var grid = TileGrid.Around(set, lattice, left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
		{
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
			{
				grid[x, y] = set.Code(land(x, y));
				if (heights(x, y) is not 0 and var tall) grid.Heights[(x, y)] = tall;
			}
		}
		return grid;
	}

	private static string Mixed(int x, int y) => ((x * 7 + y * 3) & 7) switch { 0 => "forest", 1 => "mountain", 2 => "village", _ => y == 2 ? "road" : "grass" };

	private static int Terraces(int x, int y) => Math.Max(0, 5 - (Math.Abs(x) + Math.Abs(y)) / 2);

	/// <summary>The colour of a pixel of the first frame, in a pixel set.</summary>
	private static uint Colour(TileSet set, TilePicture picture, int x, int y) => (uint)set.Palettes[0].Colours[picture.Pixels[(y * picture.Width + x) * 4]];

	[Test]
	[Arguments(MapSpaces.Square, false, false)]
	[Arguments(MapSpaces.Hex, false, false)]
	[Arguments(MapSpaces.PointyHex, false, false)]
	[Arguments(MapSpaces.Square, false, true)]
	[Arguments(MapSpaces.Hex, false, true)]
	[Arguments(MapSpaces.Square, true, false)]
	[Arguments(MapSpaces.Hex, true, false)]
	public async Task CliffsAndTheirShadowsGoOnFromOnePictureToTheNext(string space, bool smooth, bool apart)
	{
		var set = smooth ? await TileMapFixture.SmoothAsync() : await WithCliffAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		const int half = 192;
		TilePicture Draw(int left, int top, int side) => TileDrawing.Draw(set, lattice, Grid(set, lattice, left, top, side, side, Mixed, Terraces), 7, left, top, side, side, apart);
		var whole = Draw(-half, -half, 2 * half);

		var differs = 0;
		foreach (var (left, top) in new[] { (-half, -half), (0, -half), (-half, 0), (0, 0) })
		{
			var part = Draw(left, top, half);
			for (var y = 0; y < half; y++)
				if (!part.Pixels.AsSpan(y * part.Width * 4, half * 4).SequenceEqual(whole.Pixels.AsSpan(((y + top + half) * whole.Width + left + half) * 4, half * 4))) differs++;
		}
		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task TallFlowersNearACliffGoOnFromOnePictureToTheNext(string space)
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.FloweringSet("count: 12").Replace("t/blooms.png", "t/tall.png"));
		var lattice = TileLattice.For(space, set.Side)!;
		const int half = 192;
		TilePicture Draw(int top, int height) => TileDrawing.Draw(set, lattice, Grid(set, lattice, 0, top, 2 * half, height, (_, _) => "grass", (x, y) => TileNoise.At(5, x, y, 1) % 4), 7, 0, top, 2 * half, height, false);
		var whole = Draw(-half, 2 * half);

		var differs = 0;
		foreach (var top in new[] { -half, -half / 2, 0 })
		{
			var part = Draw(top, half);
			for (var y = 0; y < half; y++)
				if (!part.Pixels.AsSpan(y * part.Width * 4, half * 8).SequenceEqual(whole.Pixels.AsSpan((y + top + half) * whole.Width * 4, half * 8))) differs++;
		}
		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	public async Task ACliffFacesTheReaderBelowHighGroundAndGrowsWithItsHeight()
	{
		var set = await WithCliffAsync();
		var lattice = TileLattice.Square(set.Side);
		int Rows(int height)
		{
			// High ground in the north half, seen down the middle of a place.
			var picture = TileDrawing.Draw(set, lattice, Grid(set, lattice, -64, -64, 128, 128, (_, _) => "grass", (_, y) => y > 0 ? height : 0), 1, -64, -64, 128, 128);
			return Enumerable.Range(0, 128).Count(y => Colour(set, picture, 64, y) is Edge or Foot);
		}

		var rows = new[] { 0, 1, 2, 5, 1000 }.Select(Rows).ToList();
		await Assert.That(rows[0]).IsEqualTo(0);
		await Assert.That(rows[1]).IsGreaterThanOrEqualTo(set.Side / 4);
		await Assert.That(rows).IsInOrder();
		await Assert.That(rows[4]).IsGreaterThan(rows[1]).And.IsLessThan(set.Side).Because("a cliff never hides a whole place");
	}

	[Test]
	public async Task NoCliffFacesTheReaderAtTheBackOfHighGround()
	{
		var set = await WithCliffAsync();
		var lattice = TileLattice.Square(set.Side);
		var picture = TileDrawing.Draw(set, lattice, Grid(set, lattice, -64, -64, 128, 128, (_, _) => "grass", (_, y) => y < 0 ? 4 : 0), 1, -64, -64, 128, 128);

		await Assert.That(Enumerable.Range(0, 128).Any(y => Colour(set, picture, 64, y) is Edge or Foot)).IsFalse();
	}

	[Test]
	public async Task GroundForAViewThatRaisesItHasNoCliffsButTheirStripsComeOnASheet()
	{
		var set = await WithCliffAsync();
		var lattice = TileLattice.Square(set.Side);
		var picture = TileDrawing.Draw(set, lattice, Grid(set, lattice, -64, -64, 128, 128, (_, _) => "grass", Terraces), 1, -64, -64, 128, 128, apart: true);
		var colours = from y in Enumerable.Range(0, 128) from x in Enumerable.Range(0, 128) select Colour(set, picture, x, y);

		await Assert.That(colours.Any(colour => colour is Edge or Foot)).IsFalse();
		var cut = set.CliffSheet.Cuts[set.CliffUnder(set.Code("grass"))];
		await Assert.That((cut.Width, cut.Height, cut.Frames)).IsEqualTo((16, 6, 1));
		await Assert.That(set.CliffUnder(set.Code("road"))).IsBetween(0, set.CliffSheet.Cuts.Count - 1).Because("a road lies on ground that has a cliff");
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	public async Task WhatStandsOnHighGroundSaysHowHighItIs(string space)
	{
		var set = await WithCliffAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = Grid(set, lattice, -160, -160, 320, 320, (_, _) => "village", (x, y) => x + y > 1 ? 3 : 0);
		grid.Lowest = -2;

		var things = TileDrawing.Things(set, lattice, grid, 5, -160, -160, 320, 320).ToList();

		await Assert.That(things.Select(thing => thing.Height).Distinct()).IsEquivalentTo([-2, 1]);
		foreach (var thing in things)
		{
			var (x, y) = lattice.At(thing.X, thing.Y - 1);
			await Assert.That(thing.Height).IsEqualTo(x + y > 1 ? 1 : -2);
		}
	}

	[Test]
	public async Task ASetWithNoCliffHasOneOfItsOwnGroundInShadow()
	{
		var set = await TileMapFixture.CompiledAsync();
		var lattice = TileLattice.Square(set.Side);
		TilePicture Draw(int height) => TileDrawing.Draw(set, lattice, Grid(set, lattice, -64, -64, 128, 128, (_, _) => "mountain", (_, y) => y > 0 ? height : 0), 1, -64, -64, 128, 128);

		await Assert.That(Draw(3).Pixels.AsSpan().SequenceEqual(Draw(0).Pixels)).IsFalse();
	}

	/// <summary>A network of roads over land of any height, with a bridge, villages and stretches several places wide.</summary>
	private static string Travelled(int x, int y) => TileNoise.Mod(x, 5) == 0 || TileNoise.Mod(y, 6) < 2 && x > -3 || x == y || x == 1 - y ? "road" : (x, y) is ( < -3, 3) ? "water" : TileNoise.At(9, x, y, 2) % 9 == 0 ? "village" : "grass";

	private static int Uneven(int x, int y) => TileNoise.At(3, TileNoise.Mod(x, 100) / 2, TileNoise.Mod(y, 100) / 2, 1) % 5 - 1;

	/// <summary>The set of <see cref="WithCliffAsync"/> with roads that fill the ground between their lanes.</summary>
	private static Task<TileSet> WithWideRoadsAsync() => TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("tiles: t/rock.png }", "tiles: t/rock.png, cliff: t/cliff.png }")
		.Replace("tiles: t/road.png, width: 8", "tiles: t/road.png, width: 8, wide: true"), ("t/cliff.png", TileMapFixture.Png(16, 6, (_, y) => y < 3 ? Edge : Foot)));

	[Test]
	[Arguments(MapSpaces.Square, false)]
	[Arguments(MapSpaces.Hex, false)]
	[Arguments(MapSpaces.PointyHex, false)]
	[Arguments(MapSpaces.Square, true)]
	[Arguments(MapSpaces.Hex, true)]
	public async Task RoadsThatClimbGoOnFromOnePictureToTheNext(string space, bool apart)
	{
		var set = await WithWideRoadsAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		const int half = 160;
		TileGrid Ground(int left, int top, int side) => Grid(set, lattice, left, top, side, side, Travelled, Uneven);
		var whole = TileDrawing.Draw(set, lattice, Ground(-half, -half, 2 * half), 7, -half, -half, 2 * half, 2 * half, apart);
		var all = TileDrawing.Slopes(set, lattice, Ground(-half, -half, 2 * half), 7, -half, -half, 2 * half, 2 * half).ToHashSet();
		await Assert.That(all.Count).IsGreaterThan(50);

		var differs = 0;
		var listed = new HashSet<TileSlope>();
		foreach (var (left, top) in new[] { (-half, -half), (0, -half), (-half, 0), (0, 0) })
		{
			var part = TileDrawing.Draw(set, lattice, Ground(left, top, half), 7, left, top, half, half, apart);
			listed.UnionWith(TileDrawing.Slopes(set, lattice, Ground(left, top, half), 7, left, top, half, half));
			for (var y = 0; y < half; y++)
				if (!part.Pixels.AsSpan(y * part.Width * 4, half * 4).SequenceEqual(whole.Pixels.AsSpan(((y + top + half) * whole.Width + left + half) * 4, half * 4))) differs++;
		}
		await Assert.That(differs).IsEqualTo(0);
		await Assert.That(listed).IsEquivalentTo(all).Because("the pictures on both sides of a border list the same slopes across it");
	}

	/// <summary>The slopes on a map of grass with roads at the places given, each with its height.</summary>
	private static async Task<List<TileSlope>> SlopesAsync(string space, Func<int, int, int> heights, Func<int, int, string> land, Action<TileGrid>? change = null)
	{
		var set = await WithWideRoadsAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = Grid(set, lattice, -160, -160, 320, 320, land, heights);
		change?.Invoke(grid);
		return [.. TileDrawing.Slopes(set, lattice, grid, 1, -160, -160, 320, 320)];
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ARoadClimbsUpToTheHigherGroundFromEverySide(string space)
	{
		foreach (var (dx, dy) in TileLattice.For(space, 16)!.Around)
		{
			// A road straight through the middle, along one direction, that goes up at the step from (0, 0).
			bool On(int x, int y) => x * dy == y * dx && (dx == 0 || x % dx == 0) && (dy == 0 || y % dy == 0);
			int Along(int x, int y) => dx != 0 ? x / dx : y / dy;
			async Task<TileSlope> OneAsync(int height) => (await SlopesAsync(space, (x, y) => On(x, y) && Along(x, y) > 0 ? height : 0, (x, y) => On(x, y) ? "road" : "grass")).Single();

			foreach (var (height, long_) in new[] { (1, 1f), (2, 1f), (3, 2f), (50, 2f) })
			{
				var slope = await OneAsync(height);
				var up = slope.From == (0, 0);
				await Assert.That((up ? slope.To : slope.From, up ? slope.From : slope.To)).IsEqualTo(((dx, dy), (0, 0)));
				await Assert.That(slope.Length).IsEqualTo(long_);
				await Assert.That(up ? slope.Start + slope.Length : 1 - slope.Start).IsEqualTo(0.5f).Because($"it is at the top at the edge of the high ground, going {dx},{dy}");
			}

			// Down into a pit, the road is at the foot at the same distance on the lower side.
			var down = await OneAsync(-3);
			await Assert.That((down.From == (0, 0) ? down.Start : 1 - down.Start - down.Length, down.Length)).IsEqualTo((0.5f, 2f));
		}
	}

	[Test]
	public async Task ARoadThatBendsOrMeetsAnotherClimbsFromOneMiddleToTheNext()
	{
		static int East(int x, int y) => x > 0 ? 4 : 0;
		async Task<(float, float)> AcrossAsync(Func<int, int, bool> road) =>
			(await SlopesAsync(MapSpaces.Square, East, (x, y) => road(x, y) ? "road" : "grass")).Single(slope => slope is { From: (0, 0), To: (1, 0) }) is var slope ? (slope.Start, slope.Length) : default;

		await Assert.That(await AcrossAsync((x, y) => y == 0)).IsEqualTo((-1.5f, 2f));
		await Assert.That(await AcrossAsync((x, y) => y == 0 && x >= 0 || x == 0 && y > 0)).IsEqualTo((0f, 1f));
		await Assert.That(await AcrossAsync((x, y) => y == 0 || x == -1)).IsEqualTo((-0.5f, 1f)).Because("one place before the crossing is left");
		await Assert.That(await AcrossAsync((x, y) => y == 0 && x >= 0)).IsEqualTo((-0.5f, 1f)).Because("the road starts there");
	}

	[Test]
	public async Task RoadsDownTwoSidesOfAValleyShareIt()
	{
		async Task<List<(float, float)>> ValleyAsync(int wide) => [.. (await SlopesAsync(MapSpaces.Square, (x, _) => x > 0 && x <= wide ? 0 : 9, (_, y) => y == 0 ? "road" : "grass")).OrderBy(slope => slope.From.X).Select(slope => (slope.Start, slope.Length))];

		await Assert.That(await ValleyAsync(1)).IsEquivalentTo([(0f, 1f), (0f, 1f)]).Because("one place is too short for two slopes before the middle");
		await Assert.That(await ValleyAsync(2)).IsEquivalentTo([(0.5f, 1f), (-0.5f, 1f)]);
		await Assert.That(await ValleyAsync(4)).IsEquivalentTo([(0.5f, 2f), (-1.5f, 2f)]);
	}

	[Test]
	public async Task WhatARoadLeadsToAndABridgeStayLevel()
	{
		var village = (await SlopesAsync(MapSpaces.Square, (x, _) => x > 0 ? 0 : 2, (x, y) => y != 0 ? "grass" : x == 1 ? "village" : "road")).Single(slope => slope.To == (1, 0));
		await Assert.That((village.From, village.Start, village.Length)).IsEqualTo(((0, 0), -0.5f, 1f));

		var bridge = (await SlopesAsync(MapSpaces.Square, (x, _) => x == 1 ? 0 : 2, (x, y) => y == 0 ? "road" : x == 1 ? "water" : "grass")).OrderBy(slope => slope.From.X).ToList();
		await Assert.That(bridge.Select(slope => (slope.Start, slope.Length))).IsEquivalentTo([(-0.5f, 1f), (0.5f, 1f)]);
	}

	[Test]
	public async Task NoRoadClimbsToUnexploredLandOrOnLevelGround()
	{
		static string Road(int x, int y) => y == 0 ? "road" : "grass";
		await Assert.That((await SlopesAsync(MapSpaces.Square, (_, _) => 3, Road)).Count).IsEqualTo(0);
		await Assert.That((await SlopesAsync(MapSpaces.Square, (x, _) => x > 0 ? 3 : 0, Road, grid => grid.Bare.Add((1, 0)))).Count).IsEqualTo(0);
	}

	[Test]
	public async Task TheLanesOfAWideRoadClimbTogether()
	{
		var square = (await SlopesAsync(MapSpaces.Square, (_, y) => y > 0 ? 2 : 0, (x, _) => x is 0 or 1 ? "road" : "grass")).OrderBy(slope => slope.From.X).ToList();
		await Assert.That(square.Select(slope => (slope.From.X, slope.Left, slope.Right))).IsEquivalentTo([(0, false, true), (1, true, false)]);
		await Assert.That(square[0].At(0, 0.49f)).IsEqualTo(square[0].At(0, 0));

		var hex = await SlopesAsync(MapSpaces.Hex, (_, y) => y > 0 ? 2 : 0, (x, _) => x is 0 or 1 ? "road" : "grass");
		await Assert.That(hex.All(slope => (slope.Start, slope.Length) == (0, 1))).IsTrue();
		await Assert.That(hex.Count(slope => slope.Left && slope.Right)).IsEqualTo(1).Because("the way from one lane to the other has road on both sides");
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	public async Task ACliffHasAGapWhereARoadGoesThroughItAndGetsLowerTowardsIt(string space)
	{
		var set = await WithCliffAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		TilePicture Draw(bool road) => TileDrawing.Draw(set, lattice, Grid(set, lattice, -64, -64, 128, 128, (x, _) => road && x == 0 ? "road" : "grass", (_, y) => y > 0 ? 6 : 0), 1, -64, -64, 128, 128);
		var (through, closed) = (Draw(true), Draw(false));
		int Rows(TilePicture picture, int x) => Enumerable.Range(0, 128).Count(y => Colour(set, picture, 64 + x, y) is Edge or Foot);

		await Assert.That(Rows(closed, 0)).IsGreaterThan(3);
		foreach (var x in new[] { -2, 0, 2 }) await Assert.That(Rows(through, x)).IsEqualTo(0).Because("the road goes on from the low ground to the high");
		if (space == MapSpaces.Square) await Assert.That(Rows(through, 24)).IsEqualTo(Rows(closed, 24)).Because("the cliff is whole again a place further on");
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ARoadClimbsAlongTheEdgeOfTheMap(string space)
	{
		// Only the places of the roads are on the map, so there is none beside any slope.
		var set = await WithCliffAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = Grid(set, lattice, -160, -160, 320, 320, (_, _) => "grass", (_, _) => 0);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++) for (var x = grid.Left; x < grid.Left + grid.Width; x++) grid[x, y] = -1;
		foreach (var (dx, dy) in lattice.Around)
		{
			for (var at = 1; at < 5; at++)
			{
				grid[at * dx, at * dy] = set.Code("road");
				grid.Heights[(at * dx, at * dy)] = at * at % 5;
			}
		}

		var picture = TileDrawing.Draw(set, lattice, grid, 1, -160, -160, 320, 320);

		var past = lattice.Centre(6, 0);
		await Assert.That(Colour(set, picture, 160 + past.X, 160 + past.Y)).IsEqualTo((uint)set.Palettes[0].Colours[0]).Because("nothing is drawn past the road");
	}

	[Test]
	public async Task ANarrowRoadClimbsToAWiderKindAndTheOtherWayRound()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("- { id: road, types: [road]", "- { id: lane, types: [alley], joins: [road], tiles: t/road.png, width: 4 }\n      - { id: road, types: [road]").Replace("joins: [village], tiles: t/road.png, width: 8", "joins: [village, lane], tiles: t/road.png, width: 8"));
		var lattice = TileLattice.Square(set.Side);
		foreach (var (lane, road) in new[] { (0, 2), (2, 0) })
		{
			var grid = Grid(set, lattice, -160, -160, 320, 320, (x, y) => x == 1 ? "road" : y == 0 && x < 1 ? "alley" : "grass", (x, _) => x > 0 ? road : lane);
			var slope = TileDrawing.Slopes(set, lattice, grid, 1, -160, -160, 320, 320).Single();
			await Assert.That((slope.From, slope.To, slope.Half)).IsEqualTo(((0, 0), (1, 0), 2f / set.Side));
			await Assert.That((slope.Start, slope.Length)).IsEqualTo(lane < road ? (-0.5f, 1f) : (0f, 1f)).Because("the wider road goes on both ways where they meet");
		}
	}
}
