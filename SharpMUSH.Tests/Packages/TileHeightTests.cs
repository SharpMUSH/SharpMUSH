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
}
