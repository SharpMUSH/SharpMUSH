using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>Where roads, bridges and rivers meet: the ground under a bridge, a rim for each neighbour, wide roads, and rivers that run across corners.</summary>
public class TileCrossingTests
{
	private const uint Water = 0x2040A0, Salt = 0xE0E0D0, Deck = 0x705030, Road = 0x909090, Shoulder = 0x404040, Rail = 0xFF00FF, RailShade = 0x800080,
		Sill = 0x00FFFF, Kerb = 0x00FF00;

	/// <summary>A river that passes straight under a bridge two places wide, north at the top.</summary>
	private static readonly string[] Aligned =
	[
		"....~....",
		"....~....",
		"====B====",
		"====B====",
		"....~....",
		"....~....",
	];

	/// <summary>The same bridge over a river that bends beneath it.</summary>
	private static readonly string[] Offset =
	[
		".....~...",
		".....~...",
		"====B====",
		"====B====",
		"...~.....",
		"...~.....",
	];

	/// <summary>A set whose roads and bridges are grounds.</summary>
	private const string Grounds = """
		    scale: overworld
		    ground:
		      - { id: water, types: [water], tiles: water.png, liquid: true }
		      - { id: salt, types: [salt], tiles: salt.png }
		      - { id: deck, types: [bridge], tiles: deck.png, joins: [road], edges: [{ to: [water], rim: rail.png, rim_shade: railshade.png }] }
		      - { id: road, types: [road], tiles: road.png, rim: shoulder.png }
		""";

	/// <summary>A set whose roads and bridges are ways.</summary>
	private const string Ways = """
		    scale: overworld
		    ground:
		      - { id: water, types: [water], tiles: water.png, liquid: true }
		      - { id: salt, types: [salt], tiles: salt.png }
		    ways:
		      - { id: road, types: [road], joins: [bridge], tiles: road.png, width: WIDTH, rim: shoulder.png, wide: true }
		      - { id: bridge, types: [bridge], on: water, tiles: planks.png, width: WIDTH, turn: true, wide: true, edges: [{ to: [water], rim: rail.png, rim_shade: railshade.png }, { to: [road], rim: sill.png }] }
		""";

	private static string Yaml(string parts, bool smooth) => TileMapFixture.Manifest(format: "\"1.34\"", sets: $"""
		  - id: crossing
		    name: Crossing
		    size: {(smooth ? 32 : 16)}
		    style: {(smooth ? "smooth" : "pixel")}
		{parts.Replace("WIDTH", smooth ? "24" : "12")}
		""");

	private static Dictionary<string, byte[]> Pictures(int side)
	{
		byte[] Plain(uint colour) => TileMapFixture.Png(side, side, (_, _) => colour);
		byte[] Strip(uint colour) => TileMapFixture.Png(side / 2, side / 8, (_, _) => colour);
		return new()
		{
			["water.png"] = Plain(Water),
			["salt.png"] = Plain(Salt),
			["deck.png"] = Plain(Deck),
			["road.png"] = Plain(Road),
			// The first column of each tile along the way is a gap between planks.
			["planks.png"] = TileMapFixture.Png(side, side, (x, _) => x < side / 8 ? 0x302010u : Deck),
			["shoulder.png"] = Strip(Shoulder),
			["rail.png"] = Strip(Rail),
			["railshade.png"] = Strip(RailShade),
			["sill.png"] = Strip(Sill),
			["kerb.png"] = Strip(Kerb),
		};
	}

	private static async Task<TileSet> SetAsync(string parts, bool smooth = false) =>
		TileSet.Compile((await TileMapFixture.LoadedAsync(Yaml(parts, smooth), Pictures(smooth ? 32 : 16))).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();

	/// <summary>A drawn rectangle in the set's own colours.</summary>
	private sealed record Picture(int Left, int Top, int Width, int Height, int Side, uint[] Pixels)
	{
		/// <summary>The colour at a point of the map, in tiles from the middle of the place in the bottom left corner.</summary>
		public uint At(double x, double y) => Pixels[((int)Math.Floor(-y * Side) - Top) * Width + (int)Math.Floor(x * Side) - Left];

		/// <summary>Every colour between two points of the map.</summary>
		public HashSet<uint> Within(double left, double bottom, double right, double top)
		{
			var colours = new HashSet<uint>();
			for (var y = bottom; y < top; y += 0.5 / Side)
				for (var x = left; x < right; x += 0.5 / Side) colours.Add(At(x, y));
			return colours;
		}
	}

	private static Picture Draw(TileSet set, string[] rows, Dictionary<(int X, int Y), string>? under = null, string space = MapSpaces.Square, (int Left, int Top, int Width, int Height)? box = null)
	{
		var lattice = TileLattice.For(space, set.Side)!;
		var (left, top, width, height) = box ?? (-set.Side / 2, -rows.Length * set.Side + set.Side / 2, rows[0].Length * set.Side, rows.Length * set.Side);
		var grid = TileGrid.Around(set, lattice, left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
		{
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
			{
				if (y < 0 || y >= rows.Length || x < 0 || x >= rows[0].Length || rows[rows.Length - 1 - y][x] == ' ') continue;
				grid[x, y] = set.Code(rows[rows.Length - 1 - y][x] switch { '~' => "water", '=' => "road", 'B' => "bridge", 'S' => "shrine", _ => "salt" });
				if (under?.GetValueOrDefault((x, y)) is { } named) grid.Under[(x, y)] = set.Code(named);
			}
		}

		var sheet = TileDrawing.Draw(set, lattice, grid, 5, left, top, width, height);
		var drawn = TileDrawing.Colour(sheet, width, height, set, set.Palettes[0]);
		return new(left, top, width, height, set.Side, [.. Enumerable.Range(0, width * height).Select(at => Named(drawn.Pixels[at * 4], drawn.Pixels[at * 4 + 1], drawn.Pixels[at * 4 + 2]))]);
	}

	/// <summary>One of the set's colours for a pixel close to it, since a painted set's come out a little off; else the pixel's own.</summary>
	private static uint Named(byte red, byte green, byte blue)
	{
		foreach (var colour in (ReadOnlySpan<uint>)[Water, Salt, Deck, Road, Shoulder, Rail, RailShade, Sill, Kerb])
			if (Math.Abs((int)(colour >> 16) - red) + Math.Abs((int)(colour >> 8 & 255) - green) + Math.Abs((int)(colour & 255) - blue) <= 24) return colour;
		return (uint)(red << 16 | green << 8 | blue);
	}

	/// <summary>Whether a colour is mostly the water's: at a shore a painted set blends it with the land's.</summary>
	private static bool IsWet(uint colour) => (int)(colour & 255) - (int)(colour >> 16) > 30;

	private static string[] Turned(string[] rows) =>
		[.. Enumerable.Range(0, rows[0].Length).Select(x => string.Concat(Enumerable.Range(0, rows.Length).Select(y => rows[rows.Length - 1 - y][x])))];

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task AStraightRiverRunsUnderAWideBridge(bool smooth)
	{
		// Nothing says what is under this bridge.
		var set = await SetAsync(Ways.Replace("on: water, ", ""), smooth);

		var picture = Draw(set, Aligned);

		// Beside the deck, past its edge, in both of its rows.
		await Assert.That(picture.At(4, 3.45)).IsEqualTo(Water);
		await Assert.That(picture.At(4, 1.55)).IsEqualTo(Water);
		await Assert.That(picture.At(4.2, 2.5)).IsEqualTo(Deck).Because("the bridge covers the water between");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task APlaceMayNameTheGroundUnderItsBridge(bool smooth)
	{
		var set = await SetAsync(Ways.Replace("on: water, ", ""), smooth);

		var around = Draw(set, Offset);
		var named = Draw(set, Offset, new() { [(4, 3)] = "water", [(4, 2)] = "water" });

		await Assert.That(around.At(4, 3.45)).IsEqualTo(Salt);
		await Assert.That(IsWet(named.At(4, 3.42))).IsTrue();
		await Assert.That(IsWet(named.At(4, 1.58))).IsTrue();
		await Assert.That(Draw(set, Offset).Pixels).IsEquivalentTo(around.Pixels).Because("without the names it is as it was");
	}

	[Test]
	public async Task GroundWithItsOwnTilesHasNoOtherUnderIt()
	{
		var set = await SetAsync(Ways);

		await Assert.That(Draw(set, Aligned, new() { [(1, 5)] = "water" }).Pixels).IsEquivalentTo(Draw(set, Aligned).Pixels);
	}

	[Test]
	public async Task AWayMayAlwaysBeOnOneGround()
	{
		var set = await SetAsync(Ways);

		var picture = Draw(set, Offset);

		await Assert.That(picture.At(4, 3.45)).IsEqualTo(Water);
		await Assert.That(picture.At(4, 1.55)).IsEqualTo(Water);
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	[Arguments(true, true)]
	public async Task ABridgeOfGroundHasARailOnTheWaterAndIsOpenToTheRoad(bool turned, bool smooth)
	{
		var set = await SetAsync(Grounds, smooth);
		var picture = Draw(set, turned ? Turned(Aligned) : Aligned);
		// The same point of the map as in Aligned, whichever way round it is drawn.
		uint At(double x, double y) => turned ? picture.At(y, x) : picture.At(x, y);
		HashSet<uint> Within(double left, double bottom, double right, double top) => turned ? picture.Within(bottom, left, top, right) : picture.Within(left, bottom, right, top);

		// Nothing but road and deck where the road goes on over the bridge.
		if (!smooth) await Assert.That(Within(2, 1.9, 6, 3.1)).IsEquivalentTo([Road, Deck]);
		await Assert.That(Within(2, 1.9, 6, 3.1)).DoesNotContain(Salt).And.DoesNotContain(Shoulder).And.DoesNotContain(Rail);
		// The river is as wide at the bridge as further off.
		await Assert.That(IsWet(At(3.75, 3.65))).IsTrue();
		await Assert.That(IsWet(At(4.25, 3.65))).IsTrue();
		var rails = Within(3.7, 3.2, 4.3, 3.6).Concat(Within(3.7, 1.4, 4.3, 1.8)).ToHashSet();
		if (!smooth) await Assert.That(rails).Contains(Rail).And.Contains(RailShade);
		else await Assert.That(rails.Any(colour => (colour >> 16 & 255) > 90 && (colour >> 8 & 255) < 40)).IsTrue().Because("a painted rail is blended with the deck");
		if (!smooth) await Assert.That(Within(1, 3.2, 2, 3.7)).Contains(Shoulder).Because("beside salt the road has its ordinary rim");
	}

	[Test]
	public async Task OnlyOneOfTwoGroundsHasARimAlongTheirEdge()
	{
		// The salt names a rim for the road that lies over it, so the road's own is not drawn there.
		var set = await SetAsync(Grounds.Replace("tiles: salt.png }", "tiles: salt.png, edges: [{ to: [road], rim: kerb.png }] }"));

		var colours = Draw(set, Aligned).Within(0, 3, 3, 4);

		await Assert.That(colours).Contains(Kerb).And.DoesNotContain(Shoulder);
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ABridgeThatIsAWayHasRailsAndASillWhereTheRoadStarts(bool turned)
	{
		var set = await SetAsync(Ways);
		var picture = Draw(set, turned ? Turned(Aligned) : Aligned);
		HashSet<uint> Within(double left, double bottom, double right, double top) => turned ? picture.Within(bottom, left, top, right) : picture.Within(left, bottom, right, top);

		await Assert.That(Within(3.8, 3.1, 4.2, 3.5)).Contains(Rail).Or.Contains(RailShade);
		await Assert.That(Within(3.8, 1.5, 4.2, 1.9)).Contains(Rail).Or.Contains(RailShade);
		await Assert.That(Within(3.5, 2, 3.7, 3)).Contains(Sill);
		await Assert.That(Within(4.3, 2, 4.5, 3)).Contains(Sill);
		await Assert.That(Within(3.7, 2, 4.3, 3)).DoesNotContain(Rail).And.DoesNotContain(RailShade).Because("the two halves of the deck are one");
		// The gap between planks runs across the way, so it is met going along it and not going over it.
		await Assert.That(Within(3.7, 2.5, 4.3, 2.55).Count).IsEqualTo(2);
	}

	[Test]
	[Arguments("...........|.====......|.====......|.====......|...........", 1, 1, 4, 3)]
	[Arguments("...........|.=========.|.=========.|...........", 1, 1, 9, 2)]
	[Arguments("...........|.=====.....|...........", 1, 1, 5, 1)]
	public async Task RoadsSideBySideAreOneWideRoad(string map, int left, int bottom, int right, int top)
	{
		foreach (var smooth in (bool[])[false, true])
		{
			var set = await SetAsync(Ways, smooth);

			var picture = Draw(set, map.Split('|'));

			await Assert.That(picture.Within(left, bottom - 0.05, right, top + 0.05)).IsEquivalentTo([Road]);
			await Assert.That(picture.At((left + right) / 2.0, top + 0.6)).IsEqualTo(Salt);
		}
	}

	[Test]
	public async Task AGapBetweenRoadsStaysOpenAndAWideRoadGoesOnAsANarrowOne()
	{
		var set = await SetAsync(Ways);

		var picture = Draw(set,
		[
			"..........",
			".==.=.=...",
			".==.=.=...",
			".==.=.=...",
			"..=.......",
			"..====....",
			"..........",
		]);

		await Assert.That(picture.Within(5, 3, 5.05, 5)).IsEquivalentTo([Salt]);
		await Assert.That(picture.Within(1, 3, 2, 5)).IsEquivalentTo([Road]);
		await Assert.That(picture.Within(2, 1, 2.05, 3)).IsEquivalentTo([Road]);
		await Assert.That(picture.At(1, 2)).IsEqualTo(Salt);
		await Assert.That(picture.At(3, 2)).IsEqualTo(Salt);
	}

	[Test]
	public async Task AWideRoadGoesOnAroundAPlaceWithAPicture()
	{
		var set = await SetAsync(Ways.Replace("tiles: salt.png }", "tiles: salt.png }\n      - { id: shrine, types: [shrine], on: salt }").Replace("joins: [bridge]", "joins: [bridge, shrine]"));

		var along = Draw(set, [".....", "==S==", "=====", "....."]);
		var corner = Draw(set, [".....", "===S.", "====.", "....."]);
		var bend = Draw(set, [".....", ".=S..", ".==..", "....."]);

		await Assert.That(along.Within(1, 1.2, 3, 1.9)).IsEquivalentTo([Road]);
		await Assert.That(corner.Within(2, 1.2, 3, 1.9)).IsEquivalentTo([Road]);
		await Assert.That(bend.Within(1.4, 1.4, 1.6, 1.6)).Contains(Salt).Because("no wide road runs up to this one");
	}

	[Test]
	public async Task RoadsAreLinesOfTheirOwnUnlessTheSetSaysWide()
	{
		var set = await SetAsync(Ways.Replace("wide: true", "wide: false").Replace("width: 12", "width: 6").Replace("WIDTH", "6"));

		await Assert.That(Draw(set, ["....", ".==.", ".==.", "...."]).At(1.5, 1.5)).IsEqualTo(Salt);
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	[Arguments(true, true)]
	public async Task AcrossACornerARiverRunsOnOnlyWhereTheSetSaysSo(bool mirrored, bool smooth)
	{
		string[] rows = mirrored ? ["....", "..~.", ".~..", "...."] : ["....", ".~..", "..~.", "...."];

		var apart = Draw(await SetAsync(Grounds, smooth), rows);
		var joined = Draw(await SetAsync(Grounds.Replace("liquid: true", "liquid: true, diagonal: true"), smooth), rows);

		await Assert.That(apart.At(1.5, 1.5)).IsNotEqualTo(Water);
		await Assert.That(joined.At(1.5, 1.5)).IsEqualTo(Water);
		await Assert.That(joined.At(mirrored ? 1.05 : 1.95, 1.95)).IsEqualTo(Salt).Because("the banks stay dry");
	}

	[Test]
	public async Task ARiverDoesNotRunOnWhereALandPlaceIsMissingOrARoadGoesThrough()
	{
		var set = await SetAsync(Ways.Replace("liquid: true", "liquid: true, diagonal: true"));

		var missing = Draw(set, ["....", ".~..", ". ~.", "...."]);
		var road = Draw(set, ["....", ".~=.", ".=~.", "...."]);

		await Assert.That(missing.At(1.6, 1.6)).IsNotEqualTo(0u);
		await Assert.That(road.At(1.5, 1.5)).IsEqualTo(Road);
		await Assert.That(road.Within(1.2, 1.7, 1.3, 1.8)).DoesNotContain(Deck);
	}

	/// <summary>Land with all of it: wide roads, bridges, and rivers that turn corners.</summary>
	private static readonly string[] Mixed =
	[
		"~...==....~...",
		".~..==..~~....",
		"..~.==.~.====.",
		"====BB===.==..",
		"====BB=======.",
		"...~~..~~.==..",
		"..~..===.~====",
		".~=B=====.~.==",
		"~.=~=..==..~..",
		"..BBB..=B===..",
	];

	[Test]
	[Arguments(MapSpaces.Square, false)]
	[Arguments(MapSpaces.Hex, false)]
	[Arguments(MapSpaces.PointyHex, false)]
	[Arguments(MapSpaces.Square, true)]
	[Arguments(MapSpaces.Hex, true)]
	[Arguments(MapSpaces.PointyHex, true)]
	public async Task PicturesOfItSideBySideMeetWithoutASeam(string space, bool smooth)
	{
		foreach (var parts in new[] { Grounds, Ways, Ways.Replace("on: water, ", "") })
		{
			var set = await SetAsync(parts.Replace("liquid: true", "liquid: true, diagonal: true"), smooth);
			var part = 7 * set.Side / 2;
			var (left, top) = (-set.Side, -9 * set.Side);
			var whole = Draw(set, Mixed, space: space, box: (left, top, 4 * part, 3 * part));

			var differs = 0;
			for (var down = 0; down < 3; down++)
			{
				for (var across = 0; across < 4; across++)
				{
					var one = Draw(set, Mixed, space: space, box: (left + across * part, top + down * part, part, part));
					for (var at = 0; at < one.Pixels.Length; at++)
						if (one.Pixels[at] != whole.Pixels[(down * part + at / part) * whole.Width + across * part + at % part]) differs++;
				}
			}

			await Assert.That(differs).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments("joins: [road]", "joins: [water]", "'water' is not another ground")]
	[Arguments("to: [water]", "to: [lava]", "'lava' is not another ground")]
	[Arguments("to: [water]", "to: [water, deck]", "'deck' is not another ground")]
	[Arguments("rim_shade: railshade.png }]", "rim_shade: railshade.png }, { to: [water], rim: kerb.png }]", "'water' has more than one edge")]
	[Arguments("tiles: road.png,", "tiles: road.png, diagonal: true,", "'diagonal' is for ground that is 'liquid'")]
	public async Task AGroundsMistakesAreNamed(string given, string mistake, string problem) => await RefusedAsync(Grounds.Replace(given, mistake), problem);

	[Test]
	[Arguments("on: water", "on: lava", "'lava' is not a ground")]
	[Arguments("on: water", "on: water, over: [salt]", "A way that is 'on' one ground is over no other")]
	[Arguments("joins: [bridge]", "joins: [ferry]", "'ferry' is not a ground or way")]
	[Arguments("to: [road]", "to: [bridge]", "'bridge' is not a ground")]
	public async Task AWaysMistakesAreNamed(string given, string mistake, string problem) => await RefusedAsync(Ways.Replace(given, mistake), problem);

	private static async Task RefusedAsync(string parts, string problem)
	{
		var refused = TileMapFixture.Parse(Yaml(parts, false)).Expect<PackageManifestFailure>();

		await Assert.That(string.Join('\n', refused.Issues.Select(issue => issue.Message))).Contains(problem);
	}
}
