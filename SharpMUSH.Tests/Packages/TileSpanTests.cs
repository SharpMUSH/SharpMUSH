using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Packages;

/// <summary>Roads on high bridges, and water that falls down a cliff, on maps drawn with a tile set.</summary>
public class TileSpanTests
{
	/// <summary>The colour of every cliff in <see cref="SetAsync"/>.</summary>
	private const uint Cliff = 0x503018;

	private const int Half = 160;

	/// <summary>The set of <see cref="TileMapFixture.Set"/> with a cliff, wide roads and, with <paramref name="sky"/>, open sky.</summary>
	private static Task<TileSet> SetAsync(bool sky = false) => TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("tiles: t/rock.png }", "tiles: t/rock.png, cliff: t/cliff.png }")
		.Replace("patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }", "").Replace("tiles: t/road.png, width: 8", "tiles: t/road.png, width: 8, wide: true").Replace("tiles: t/bridge.png, width: 8", "tiles: t/bridge.png, width: 8, wide: true")
		.Replace("types: [water, sea]", sky ? "types: [water, sky]" : "types: [water, sea]"), ("t/cliff.png", TileMapFixture.Png(16, 6, (_, _) => Cliff)));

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

	private static async Task<IReadOnlyDictionary<(int X, int Y), TileSpan>> BridgesAsync(string space, Func<int, int, string> land, Func<int, int, int> heights) => (await ReliefAsync(space, land, heights)).Spans;

	private static async Task<TileRelief> ReliefAsync(string space, Func<int, int, string> land, Func<int, int, int> heights, bool sky = false)
	{
		var set = await SetAsync(sky);
		var lattice = TileLattice.For(space, set.Side)!;
		var relief = new TileRelief();
		TileDrawing.Relief(relief, set, lattice, Grid(set, lattice, -Half, -Half, 2 * Half, 2 * Half, land, heights), 1, -Half, -Half, 2 * Half, 2 * Half);
		return relief;
	}

	/// <summary>The colour of a pixel of a frame of a picture that starts at <see cref="Half"/> to the left and above the middle.</summary>
	private static uint Colour(TileSet set, TilePicture picture, int x, int y, int frame = 0) => (uint)set.Palettes[0].Colours[picture.Pixels[((y + Half) * picture.Width + x + Half) * 4 + frame]];

	/// <summary>A road from west to east at the height of the land on both sides of a valley from -2 to 2.</summary>
	private static string Road(int x, int y) => y == 0 ? "road" : "grass";

	private static int Valley(int x, int y, int deep) => y == 0 || Math.Abs(x) > 2 ? deep : 0;

	[Test]
	[Arguments(1, 0)]
	[Arguments(2, 5)]
	[Arguments(9, 5)]
	public async Task ARoadOverLandAtLeastTwoLowerIsABridge(int deep, int bridges)
	{
		var spans = await BridgesAsync(MapSpaces.Square, Road, (x, y) => Valley(x, y, deep));

		await Assert.That(spans.Keys.Order()).IsEquivalentTo(Enumerable.Range(-2, bridges).Select(x => (x, 0)));
		foreach (var span in spans.Values) await Assert.That((span.Deck, span.Under, span.Leads, span.Lanes, span.Passed)).IsEqualTo((deep, 0, 0b0101, 0, false));
	}

	[Test]
	public async Task ARoadAlongTheEdgeOfHighGroundIsNoBridge()
		=> await Assert.That(await BridgesAsync(MapSpaces.Square, Road, (_, y) => y >= 0 ? 4 : 0)).IsEmpty();

	[Test]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task ARoadOnAMapOfHexesHasBridgesToo(string space)
	{
		var spans = await BridgesAsync(space, Road, (x, y) => Valley(x, y, 4));

		await Assert.That(spans.Keys).Contains((0, 0));
		await Assert.That(spans[(0, 0)].Leads).IsEqualTo(0b001001);
	}

	[Test]
	[Arguments(2, 2)]
	[Arguments(4, 4)]
	[Arguments(5, 0)]
	public async Task AWideRoadIsABridgeUpToFourPlacesAcross(int lanes, int across)
	{
		var spans = await BridgesAsync(MapSpaces.Square, (_, y) => y >= 0 && y < lanes ? "road" : "grass", (x, y) => y >= 0 && y < lanes || Math.Abs(x) > 2 ? 4 : 0);

		await Assert.That(spans.Keys.Count(place => place.X == 0)).IsEqualTo(across);
	}

	[Test]
	public async Task ABridgeMayBendAndMeetAnother()
	{
		// Along y = 0, and from the middle of it to the north.
		static bool Way(int x, int y) => y == 0 || x == 0 && y > 0;
		var spans = await BridgesAsync(MapSpaces.Square, (x, y) => Way(x, y) ? "road" : "grass", (x, y) => Way(x, y) || Math.Abs(x) > 3 ? 4 : 0);
		await Assert.That(spans[(0, 0)].Leads).IsEqualTo(0b0111);

		var bend = await BridgesAsync(MapSpaces.Square, (x, y) => y == 0 && x <= 0 || x == 0 && y > 0 ? "road" : "grass", (x, y) => y == 0 && x <= 0 || x == 0 && y > 0 ? 4 : 0);
		await Assert.That(bend[(0, 0)].Leads).IsEqualTo(0b0110);
	}

	[Test]
	[Arguments("road", TileMapFixture.Road)]
	[Arguments("water", TileMapFixture.Water)]
	public async Task ARoadOrARiverGoesOnUnderABridge(string kind, uint colour)
	{
		var set = await SetAsync();
		var lattice = TileLattice.Square(set.Side);
		string Land(int x, int y) => y == 0 ? "road" : x == 0 ? kind : "grass";
		int Heights(int x, int y) => Valley(x, y, 4);
		var spans = await BridgesAsync(MapSpaces.Square, Land, Heights);
		await Assert.That((spans[(0, 0)].Passed, spans[(1, 0)].Passed)).IsEqualTo((kind == "road", false));

		// A view that raises the ground has the road or the river in place of the bridge.
		var ground = TileDrawing.Draw(set, lattice, Grid(set, lattice, -Half, -Half, 2 * Half, 2 * Half, Land, Heights), 1, -Half, -Half, 2 * Half, 2 * Half, apart: true);
		var (cx, cy) = lattice.Centre(0, 0);
		var seen = Enumerable.Range(-2, 5).SelectMany(x => Enumerable.Range(-8, 16).Select(y => Colour(set, ground, cx + x, cy + y))).ToList();
		await Assert.That(seen).Contains(colour).And.DoesNotContain(TileMapFixture.Plank);
		// In the shadow of the bridge it is darker, and the road is still more red than green and the water more blue, unlike the grass.
		await Assert.That(seen.All(pixel => (kind == "road" ? pixel >> 16 : pixel & 0xFF) > (pixel >> 8 & 0xFF))).IsTrue();
	}

	[Test]
	public async Task ABridgeIsDrawnAsTheOneTheSetHasOverWaterWithItsPiersBelow()
	{
		var set = await SetAsync();
		var lattice = TileLattice.Square(set.Side);
		var picture = TileDrawing.Draw(set, lattice, Grid(set, lattice, -Half, -Half, 2 * Half, 2 * Half, Road, (x, y) => Valley(x, y, 6)), 1, -Half, -Half, 2 * Half, 2 * Half);
		var (cx, cy) = lattice.Centre(0, 0);

		await Assert.That(Colour(set, picture, cx, cy)).IsEqualTo(TileMapFixture.Plank);
		var below = Enumerable.Range(1, set.Side).Select(row => Colour(set, picture, cx, cy + row)).ToList();
		await Assert.That(below.Any(colour => colour is not TileMapFixture.Plank and not TileMapFixture.Grass and not 0x389038)).IsTrue().Because("a pier stands in the middle of each place");
		await Assert.That(below.Contains(Cliff)).IsFalse().Because("there is no bank of earth under a bridge");
		await Assert.That(Enumerable.Range(6, set.Side - 6).Select(row => Colour(set, picture, cx + 7, cy + row))).Contains(TileMapFixture.Grass).Because("the ground shows between the piers");
	}

	/// <summary>Rivers, roads and hills all over, with bridges and falls among them.</summary>
	private static string Mixed(int x, int y) => TileNoise.Mod(y, 5) == 0 || TileNoise.Mod(x, 7) == 3 ? "road" : TileNoise.Mod(x, 6) == 0 ? "water" : "grass";

	private static int Uneven(int x, int y) => Mixed(x, y) == "road" ? 4 : TileNoise.Mod(TileNoise.Mod(y, 9) / 3 + x / 8, 3) * 2;

	[Test]
	[Arguments(MapSpaces.Square, false, false)]
	[Arguments(MapSpaces.Hex, false, false)]
	[Arguments(MapSpaces.PointyHex, false, false)]
	[Arguments(MapSpaces.Square, true, false)]
	[Arguments(MapSpaces.Hex, true, false)]
	[Arguments(MapSpaces.Square, false, true)]
	[Arguments(MapSpaces.Hex, false, true)]
	public async Task BridgesAndFallsGoOnFromOnePictureToTheNext(string space, bool apart, bool smooth)
	{
		var set = smooth ? await TileMapFixture.SmoothAsync() : await SetAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var all = new TileRelief();
		var whole = Draw(-Half, -Half, 2 * Half, all);
		await Assert.That((all.Spans.Count, all.Falls.Count)).Satisfies(count => (smooth || count.Item1 > 10) && count.Item2 > 10).Because("there are bridges and falls all over, and the smooth map is all water");

		var (differs, listed) = (0, new TileRelief());
		foreach (var (left, top) in new[] { (-Half, -Half), (0, -Half), (-Half, 0), (0, 0) })
		{
			var part = Draw(left, top, Half, listed);
			for (var y = 0; y < Half; y++)
				if (!part.Pixels.AsSpan(y * part.Width * 4, Half * 4).SequenceEqual(whole.Pixels.AsSpan(((y + top + Half) * whole.Width + left + Half) * 4, Half * 4))) differs++;
		}

		await Assert.That(differs).IsEqualTo(0);
		await Assert.That(listed.Spans).IsEquivalentTo(all.Spans);
		await Assert.That(listed.Falls).IsEquivalentTo(all.Falls);

		TilePicture Draw(int left, int top, int side, TileRelief relief)
		{
			TileDrawing.Relief(relief, set, lattice, Grid(set, lattice, left, top, side, side, (x, y) => smooth ? "water" : Mixed(x, y), Uneven), 7, left, top, side, side);
			return TileDrawing.Draw(set, lattice, Grid(set, lattice, left, top, side, side, (x, y) => smooth ? "water" : Mixed(x, y), Uneven), 7, left, top, side, side, apart);
		}
	}

	[Test]
	public async Task ARiverFallsDownACliffAndMoves()
	{
		var set = await SetAsync();
		var lattice = TileLattice.Square(set.Side);
		TilePicture Draw(string foot) => TileDrawing.Draw(set, lattice, Grid(set, lattice, -Half, -Half, 2 * Half, 2 * Half, (x, y) => Math.Abs(x) > 1 ? "grass" : y > 0 ? "water" : foot, (_, y) => y > 0 ? 6 : 0), 1, -Half, -Half, 2 * Half, 2 * Half);
		// The rows below the edge of the high ground, in the middle of the river and beside it.
		var (cx, edge) = (lattice.Centre(0, 0).X, lattice.Centre(0, 0).Y - set.Side / 2);
		List<uint> Down(TilePicture picture, int x, int frame = 0) => [.. Enumerable.Range(0, set.Side / 2).Select(row => Colour(set, picture, x, edge + row, frame))];

		var (falls, dry) = (Draw("water"), Draw("grass"));

		await Assert.That(Down(falls, cx)).DoesNotContain(Cliff);
		await Assert.That(Enumerable.Range(-8, 16).Any(x => !Down(falls, cx + x).SequenceEqual(Down(falls, cx + x, 1)))).IsTrue();
		await Assert.That(Down(falls, cx + 4 * set.Side)).Contains(Cliff);
		await Assert.That(Down(dry, cx)).Contains(Cliff).Because("water at the edge of dry land does not run over it");
	}

	[Test]
	public async Task TheOpenSkyDoesNotFall()
	{
		static string Land(int x, int y) => "water";
		static int Heights(int x, int y) => y > 0 ? 4 : 0;

		await Assert.That((await ReliefAsync(MapSpaces.Square, Land, Heights)).Falls).IsNotEmpty();
		await Assert.That((await ReliefAsync(MapSpaces.Square, Land, Heights, sky: true)).Falls).IsEmpty();
	}

	[Test]
	public async Task AViewThatRaisesTheGroundGetsThePicturesOfBridgesAndFallsByNumber()
	{
		var set = await SetAsync();
		var lattice = TileLattice.Square(set.Side);
		static string Land(int x, int y) => y == 0 ? "road" : x == 0 ? "water" : "grass";
		static int Heights(int x, int y) => y == 0 || y > 3 || Math.Abs(x) > 2 ? 4 : 0;
		var types = new Dictionary<string, int> { ["grass"] = set.Code("grass") };
		var relief = await ReliefAsync(MapSpaces.Square, Land, Heights);

		var drawn = relief.Drawn(set, lattice, types, (_, name) => name);

		var bridges = drawn.Bridges!.Chunk(9).ToDictionary(bridge => (bridge[0], bridge[1]));
		await Assert.That(bridges.Keys).Contains((0, 0)).And.Contains((1, 0));
		// The ground is at 0, the road goes east and west in one lane, and what is left of its 8 pixels without the ragged edge is 6 of the 16 of a tile.
		await Assert.That(string.Join(' ', bridges[(0, 0)][2..6])).IsEqualTo("0 5 0 188");
		foreach (var number in bridges.Values.SelectMany(bridge => bridge[6..])) await Assert.That(number).IsBetween(0, drawn.Cuts.Count - 1);
		var fall = drawn.Falls!.Chunk(5).Single(fall => fall[0] == 0);
		await Assert.That(fall[..4]).IsEquivalentTo([0, 4, 0, 3]);
		await Assert.That(drawn.Cuts[fall[4]]).IsEqualTo(drawn.Cuts[fall[4]] with { Width = 16, Height = 20, Frames = 2 });

		// The same kinds of picture on other places are on the same sheet, at the same address.
		var moved = (await ReliefAsync(MapSpaces.Square, (x, y) => Land(x, y - 1), (x, y) => Heights(x, y - 1))).Drawn(set, lattice, types, (_, name) => name);
		await Assert.That((moved.Address, moved.Bridges!.Count)).IsEqualTo((drawn.Address, drawn.Bridges!.Count));
		await Assert.That(moved.Bridges.Chunk(9).Select(bridge => string.Join(' ', bridge[2..]))).IsEquivalentTo(drawn.Bridges.Chunk(9).Select(bridge => string.Join(' ', bridge[2..])));
	}

	[Test]
	public async Task TheGroundUnderABridgeIsAsHighAsTheMapSaysWhateverIsLowestInItsPicture()
	{
		var set = await SetAsync();
		var lattice = TileLattice.Square(set.Side);
		var grid = Grid(set, lattice, -Half, -Half, 2 * Half, 2 * Half, Road, (x, y) => Valley(x, y, 4));
		grid.Lowest = 10;
		var relief = new TileRelief();
		TileDrawing.Relief(relief, set, lattice, grid, 1, -Half, -Half, 2 * Half, 2 * Half);

		await Assert.That((relief.Spans[(0, 0)].Under, relief.Spans[(0, 0)].Deck)).IsEqualTo((10, 14));
	}

	[Test]
	public async Task EachShapeOfPlaceHasBridgePicturesOfItsOwn()
	{
		var set = await SetAsync();
		var addresses = new List<string>();
		foreach (var space in new[] { MapSpaces.Square, MapSpaces.Hex, MapSpaces.PointyHex })
			addresses.Add((await ReliefAsync(space, Road, (x, y) => Valley(x, y, 4))).Drawn(set, TileLattice.For(space, set.Side)!, new Dictionary<string, int>(), (_, name) => name).Address);

		await Assert.That(addresses).HasDistinctItems();
		var span = new TileSpan(4, 0, set.Code("road"), 0b001001, 0, false);
		await Assert.That(set.Deck(TileLattice.For(MapSpaces.Hex, set.Side)!, span)).IsSameReferenceAs(set.Deck(TileLattice.For(MapSpaces.Hex, set.Side)!, span)).Because("a picture is drawn once for every map of the shape");
	}
}
