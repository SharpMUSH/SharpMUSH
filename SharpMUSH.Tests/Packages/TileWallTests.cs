using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using static SharpMUSH.Tests.Packages.TileMapFixture;

namespace SharpMUSH.Tests.Packages;

/// <summary>Walls whose places join: a town's, with towers and gates, and those between the rooms of a building.</summary>
public class TileWallTests
{
	/// <summary>The first frame of a drawn map in the set's own colours, with the middle of the place in its bottom left corner at 0, 0.</summary>
	private sealed record Picture(TileLattice Lattice, int Left, int Top, int Width, uint[] Pixels)
	{
		/// <summary>The colour a number of pixels to the right of the middle of a place and below it.</summary>
		public uint At(int x, int y, int right = 0, int down = 0)
		{
			var (cx, cy) = Lattice.Centre(x, y);
			return Pixels[(cy + down - Top) * Width + cx + right - Left];
		}

		/// <summary>Which pixels have a colour.</summary>
		public List<int> Where(uint colour) => [.. Enumerable.Range(0, Pixels.Length).Where(at => Pixels[at] == colour)];
	}

	/// <summary>The places of <paramref name="rows"/>, north at the top.</summary>
	private static TileGrid Places(TileSet set, TileLattice lattice, string[] rows, (int Left, int Top, int Width, int Height) box)
	{
		var grid = TileGrid.Around(set, lattice, box.Left, box.Top, box.Width, box.Height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
				grid[x, y] = set.Code(y < 0 || y >= rows.Length || x < 0 || x >= rows[0].Length ? "grass" : rows[rows.Length - 1 - y][x] switch
				{
					'#' => "wall",
					'G' => "gate",
					'T' => "turret",
					'=' => "road",
					'~' => "water",
					'v' => "village",
					'f' => "mountain",
					'D' => "door",
					'b' => "bedroom",
					_ => "grass",
				});
		return grid;
	}

	private static Picture Draw(TileSet set, string[] rows, string space = MapSpaces.Square, (int Left, int Top, int Width, int Height)? of = null, int seed = 3)
	{
		var lattice = TileLattice.For(space, set.Side)!;
		var box = of ?? (-48, -set.Side * (rows.Length + 3), set.Side * (rows[0].Length + 6), set.Side * (rows.Length + 6));
		var sheet = TileDrawing.Draw(set, lattice, Places(set, lattice, rows, box), seed, box.Left, box.Top, box.Width, box.Height);
		var colours = set.Palettes[0].Colours;
		return new(lattice, box.Left, box.Top, box.Width,
			[.. from y in Enumerable.Range(0, box.Height) from x in Enumerable.Range(0, box.Width) select (uint)colours[sheet.Pixels[(y * sheet.Width + x) * 4]]]);
	}

	/// <summary>The picture of the wall on each place of <paramref name="rows"/>, as a letter and its number, or "-" for none, north at the top.</summary>
	private static string[] Pieces(TileSet set, string[] rows, (int, int, int, int)? of = null)
	{
		var picture = Draw(set, rows, of: of);
		return [.. rows.Select((row, at) => string.Join(' ', row.Select((_, x) => Named(picture.At(x, rows.Length - 1 - at)))))];

		static string Named(uint colour)
		{
			foreach (var (first, name, count) in new[] { (Wall, "w", 32), (Tower, "t", 16), (Gate, "g", 2), (Diagonal, "d", 18), (Arch, "a", 4) })
				if (colour >= first && (colour - first) % Step == 0 && (colour - first) / Step < count) return name + (colour - first) / Step;
			return "-";
		}
	}

	[Test]
	public async Task AWallHasATowerWhereItTurnsEndsOrBranches()
	{
		// North is 1, east 2, south 4 and west 8.
		await Assert.That(Pieces(await WalledTownAsync(),
		[
			"#####",
			"#.#..",
			"###.#",
		])).IsEquivalentTo(
		[
			"t6 w10 t14 w10 t8",
			"w5 - w5 - -",
			"t3 w10 t9 - t0",
		]);
	}

	[Test]
	public async Task AWallWithNoTowersTurnsByItself()
	{
		var set = await CompiledAsync(WalledTown().Replace(" tower: { file: t/tower.png },", "").Replace("      - { id: turret, types: [turret], wall: { of: wall, part: tower } }\n", ""),
			("t/wall.png", Png(256, 16, (x, _) => Wall + (uint)(x / 16) * Step)), ("t/gate.png", Png(32, 16, (_, _) => Gate)), ("t/hex.png", Png(176, 11, (_, _) => Hex)));

		await Assert.That(Pieces(set, ["##", "#."])).IsEquivalentTo(["w6 w8", "w1 -"]);
	}

	[Test]
	public async Task ALongWallHasATowerEverySoManyPlaces()
	{
		var plain = await WalledTownAsync();
		var towered = await WalledTownAsync(tower: ", every: 4");

		await Assert.That(Pieces(plain, ["############"]).Single().Split(' ').Count(piece => piece == "w10")).IsEqualTo(10);
		await Assert.That(Pieces(towered, ["############"])).IsEquivalentTo(["t2 w10 w10 w10 t10 w10 w10 w10 t10 w10 w10 t8"]);
		await Assert.That(Pieces(towered, ["###=########"]).Single()).IsEqualTo("t2 w10 w10 g0 w10 w10 w10 w10 t10 w10 w10 t8").Because("no tower stands beside a gate");
	}

	[Test]
	public async Task TheMapMayPlaceTowersAndGates()
		=> await Assert.That(Pieces(await WalledTownAsync(), ["##T##G##"])).IsEquivalentTo(["t2 w10 t10 w10 w10 g0 w10 t8"]);

	[Test]
	public async Task ARoadGoesThroughAWallByAGate()
	{
		var set = await WalledTownAsync();

		await Assert.That(Pieces(set, ["...=...", "###=###", "...=..."])).IsEquivalentTo(["- - - - - - -", "t2 w10 w10 g0 w10 w10 t8", "- - - - - - -"]);
		await Assert.That(Pieces(set, [".#.", ".#.", "===", ".#.", ".#."])).IsEquivalentTo(["- t4 -", "- w5 -", "- g1 -", "- w5 -", "- t1 -"]);
		await Assert.That(Pieces(set, [".==.", "#==#", ".==."])[1]).IsEqualTo("t2 g0 g0 t8").Because("a road two places wide has a gate that wide");
		await Assert.That(Pieces(set, [".===.", "#===#", ".===."])[1]).IsEqualTo("t0 - - - t0").Because("a wider one is a gap in the wall");
	}

	[Test]
	public async Task ARoadBesideAWallHasNoGate()
	{
		await Assert.That(Pieces(await WalledTownAsync(), ["######", "======"])).IsEquivalentTo(["t2 w10 w10 w10 w10 t8", "- - - - - -"]);
		await Assert.That(Pieces(await WalledTownAsync(), [".#.#.", ".#=#.", ".#=#.", ".#=#.", ".#.#."])[2]).IsEqualTo("- w5 - w5 -").Because("the road runs between two walls");
	}

	[Test]
	public async Task AWallRunsThroughCornersWhereTheSetHasPicturesForThat()
	{
		string[] rows = [".####.", "#....#", "#....#", ".####."];

		await Assert.That(Pieces(await WalledTownAsync(Slanting), rows)).IsEquivalentTo(["- d8 w10 w10 d13 -", "d11 - - - - d10", "d6 - - - - d7", "- d9 w10 w10 d12 -"]);
		await Assert.That(Pieces(await WalledTownAsync(), rows)).IsEquivalentTo(["- t2 w10 w10 t8 -", "t4 - - - - t4", "t1 - - - - t1", "- t2 w10 w10 t8 -"]);
		await Assert.That(Pieces(await WalledTownAsync(Slanting), ["...#", "..#.", ".#..", "#..."])).IsEquivalentTo(["- - - t0", "- - d4 -", "- d4 - -", "t0 - - -"]);
		await Assert.That(Pieces(await WalledTownAsync(Slanting), ["#...", ".#..", "..#.", "...#"])).IsEquivalentTo(["t0 - - -", "- d5 - -", "- - d5 -", "- - - t0"]);
	}

	[Test]
	public async Task AWallHasATowerWhereItTurnsBetweenTwoStraightStretches()
		=> await Assert.That(Pieces(await WalledTownAsync(Slanting), ["###...", "...#..", "....#.", ".....#"])).IsEquivalentTo(["t2 w10 t8 - - -", "- - - d5 - -", "- - - - d5 -", "- - - - - t0"]);

	[Test]
	public async Task AWallThatFillsTheStepsGoesRoundThem()
		=> await Assert.That(Pieces(await WalledTownAsync(Slanting), ["##.", ".##"])).IsEquivalentTo(["t2 t12 -", "- t3 t8"]);

	[Test]
	public async Task ARoadGoesThroughASlantingWallByAGate()
	{
		var set = await WalledTownAsync(Slanting);

		await Assert.That(Pieces(set, ["..=.#", "..=#.", "..=..", ".#=..", "#.=.."])).IsEquivalentTo(["- - - - t0", "- - - d4 -", "- - d14 - -", "- d4 - - -", "t0 - - - -"]);
		await Assert.That(Pieces(set, ["#....", ".#...", "=====", "...#.", "....#"])).IsEquivalentTo(["t0 - - - -", "- d5 - - -", "- - d17 - -", "- - - d5 -", "- - - - t0"]);
		await Assert.That(Pieces(set, ["#.=....", ".#=....", "..=####", "..=...."])).IsEquivalentTo(["t0 - - - - - -", "- d5 - - - - -", "- - g0 w10 w10 w10 t8", "- - - - - - -"]).Because("the gate is where the wall turns");
	}

	[Test]
	public async Task WaterRunsThroughAWallByAWaterGate()
	{
		var set = await WalledTownAsync(Slanting);

		await Assert.That(Pieces(set, ["..~~..", "##~~##", "..~~.."])).IsEquivalentTo(["- - - - - -", "t2 w10 a0 a0 w10 t8", "- - - - - -"]);
		await Assert.That(Pieces(set, [".#.", ".#.", "~~~", ".#.", ".#."])).IsEquivalentTo(["- t4 -", "- w5 -", "- a1 -", "- w5 -", "- t1 -"]);
		await Assert.That(Pieces(set, ["#...", ".#~~", ".~~.", "~~.#"])).IsEquivalentTo(["t0 - - -", "- d5 - -", "- - a3 -", "- - - t0"]);
		await Assert.That(Pieces(set, ["#~~~~#"])).IsEquivalentTo(["t0 - - - - t0"]).Because("wider water is a gap in the wall");
		await Assert.That(Pieces(await WalledTownAsync(), ["#~#"])).IsEquivalentTo(["t0 - t0"]).Because("the set has no picture for it");
	}

	[Test]
	public async Task WaterBetweenTwoWallsThatTurnAtItsBanksHasNoWaterGate()
	{
		var set = await WalledTownAsync(Slanting);

		await Assert.That(Pieces(set, ["##~~##", ".#~~#.", ".#~~#."])[0]).IsEqualTo("t2 t12 - - t6 t8");
		await Assert.That(Pieces(set, ["##~##", "##~##"]).All(row => row.Split(' ')[2] == "a0")).IsTrue().Because("the wall is two places thick, and does not turn");
		await Assert.That(Pieces(set, ["##~##", ".#~.."])[0].Split(' ')[2]).IsEqualTo("a0").Because("it turns on one side only");
	}

	[Test]
	public async Task ARiverThatIsNotLiquidRunsThroughAWallTooAndOtherLandDoesNot()
	{
		var river = WalledTown(Slanting).Replace("types: [water, sea]", "types: [water, river]").Replace(", liquid: true, deep: t/deep.png", "");
		string[] rows = [".~.", "#~#", ".~."];

		await Assert.That(Pieces(await WalledTownAsync(set: river), rows)[1]).IsEqualTo("t2 a0 t8");
		await Assert.That(Pieces(await WalledTownAsync(set: river.Replace("[water, river]", "[water, paddy]")), rows)[1]).IsEqualTo("t0 - t0");
	}

	[Test]
	public async Task ARoadBetweenTwoSlantingWallsHasNoGate()
		=> await Assert.That(Pieces(await WalledTownAsync(Slanting), ["#..#.....", ".#..#....", "..#==#...", "...#==#..", "....#..#.", ".....#..#"])).IsEquivalentTo(["t0 - - t0 - - - - -", "- d5 - - d5 - - - -", "- - d5 - - d5 - - -", "- - - d5 - - d5 - -", "- - - - d5 - - d5 -", "- - - - - t0 - - t0"]);

	[Test]
	public async Task ASlantingWallRunsUpToWhatItJoinsAndNotToOtherLand()
	{
		await Assert.That(Pieces(await WalledTownAsync(Slanting), ["v...", ".#..", "..#.", "...f"])).IsEquivalentTo(["- - - -", "- d5 - -", "- - t0 -", "- - - -"]);
	}

	[Test]
	public async Task AWallRunsUpToWhatItJoinsAndNotToOtherLand()
		=> await Assert.That(Pieces(await WalledTownAsync(), ["v##f"]).Single()).IsEqualTo("- w10 t8 -");

	[Test]
	public async Task AWallWithMoreLooksHasOneOfThemAtEachPlace()
	{
		var pieces = Pieces(await WalledTownAsync(", looks: [ { file: t/wall2.png } ]"), [new string('#', 30)]).Single().Split(' ')[1..^1];

		await Assert.That(pieces.Distinct().Order()).IsEquivalentTo(["w10", "w26"]);
	}

	[Test]
	public async Task AWallStandsOnTheGroundAroundIt()
	{
		// The pictures for hex maps cover one row of pixels each.
		var picture = Draw(await WalledTownAsync(), ["....", ".##.", "...."], MapSpaces.Hex);

		await Assert.That(new[] { Grass, 0x389038u, Flower }).Contains(picture.At(1, 1, down: -6));
	}

	[Test]
	public async Task OnAHexMapAWallGoesToEachOfItsSixSides()
	{
		var set = await WalledTownAsync();
		var lattice = TileLattice.For(MapSpaces.Hex, set.Side)!;
		for (var side = 0; side < 6; side++)
		{
			// Three places in a line, and then the middle one with a neighbour on one side only.
			var step = lattice.Around[side];
			var rows = Rows((2, 2), (2 + step.X, 2 + step.Y), (2 - step.X, 2 - step.Y));
			await Assert.That(On(Draw(set, rows, MapSpaces.Hex))).IsEquivalentTo([8 + side % 3]).Because($"the wall is straight through side {side}");
			await Assert.That(On(Draw(set, Rows((2, 2), (2 + step.X, 2 + step.Y)), MapSpaces.Hex))).IsEquivalentTo([0, 2 + side]).Because($"the wall ends in a tower with side {side} joined");
		}

		// The pictures on the place 2, 2, by the row each is alone in.
		int[] On(Picture picture) => [.. Enumerable.Range(0, TileWallSpec.HexPieces).Where(piece => picture.At(2, 2, down: 8 - TileWallSpec.HexPieces + piece) == Hex + (uint)piece * Step)];

		static string[] Rows(params (int X, int Y)[] walls) =>
			[.. Enumerable.Range(0, 5).Select(row => string.Concat(Enumerable.Range(0, 5).Select(x => walls.Contains((x, 4 - row)) ? '#' : '.')))];
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task AWallMeetsAtTheEdgeOfAPictureWithoutASeam(string space)
	{
		var set = await WalledTownAsync(tower: ", every: 3");
		string[] rows = ["#########", "#.......#", "#..###..#", "====#.===", "#...#...#", "####=####"];
		var whole = Draw(set, rows, space, (-32, -160, 256, 256));

		foreach (var (left, top) in new[] { (-32, -160), (96, -160), (-32, -32), (96, -32) })
		{
			var part = Draw(set, rows, space, (left, top, 128, 128));
			var differs = Enumerable.Range(0, 128 * 128).Count(at => part.Pixels[at] != whole.Pixels[(at / 128 + top + 160) * 256 + at % 128 + left + 32]);
			await Assert.That(differs).IsEqualTo(0).Because($"the picture from {left}, {top}");
		}
	}

	/// <summary>Two rooms with a wall between them, north at the top.</summary>
	private static readonly string[] House =
	[
		"#########",
		"#fff#fff#",
		"#fff#fff#",
		"#fff#fff#",
		"#########",
	];

	private static string[] With(string[] rows, int x, int y, char place) => [.. rows.Select((row, at) => at == rows.Length - 1 - y ? row[..x] + place + row[(x + 1)..] : row)];

	/// <summary>How many of the pixels on a line through the middle of a place, as wide as the place, are of a colour.</summary>
	private static int Across(Picture picture, int x, int y, uint colour) => Enumerable.Range(-8, 16).Count(right => picture.At(x, y, right) == colour);

	private static int Down(Picture picture, int x, int y, uint colour) => Enumerable.Range(-8, 16).Count(down => picture.At(x, y, down: down) == colour);

	[Test]
	public async Task AnIndoorWallIsAsWideAsItsSetSays()
	{
		var thin = Draw(await HouseAsync(6), House);
		var wide = Draw(await HouseAsync(0), House);

		await Assert.That(Across(thin, 4, 2, Top)).IsEqualTo(6);
		await Assert.That(Across(wide, 4, 2, Top)).IsGreaterThanOrEqualTo(14).Because("the edge of a wide wall is a little uneven");
		await Assert.That((Across(thin, 4, 2, Rock), Across(thin, 0, 2, Rock))).IsEqualTo((10, 5)).Because("the floor runs up to the wall from each side that has one");
		await Assert.That(Down(thin, 2, 4, Top)).IsEqualTo(6);
		await Assert.That(Enumerable.Range(0, 24).Count(down => thin.At(2, 4, down: down) == Face)).IsEqualTo(8).Because("the face starts below the wall's top");
		await Assert.That((thin.At(2, 4, down: 3), thin.At(2, 4, down: 10), thin.At(2, 4, down: 11))).IsEqualTo((Face, Face, Rock));
	}

	[Test]
	public async Task AWayEastHasAnOpeningInTheWall()
	{
		// The face of a tall wall hides most of the place south of it, so the opening is two places high.
		var picture = Draw(await HouseAsync(6, face: 12), With(With(House, 4, 2, 'f'), 4, 1, 'f'));

		await Assert.That((Across(picture, 4, 0, Top), Across(picture, 4, 3, Top))).IsEqualTo((16, 6)).Because("the wall goes on past the opening");
		await Assert.That(Enumerable.Range(0, 48).Count(down => picture.At(4, 3, down: down) is Rock)).IsBetween(10, 12).Because("the opening is as wide as a door");
	}

	[Test]
	public async Task AnOpeningInAWallIsInLineWithAPathInFlatAndSlantedViews()
	{
		var set = await HouseAsync(6, face: 12);
		string[] rows = ["#########", "#fff#fff#", "#fffffff#", "#fffffff#", "#fff#fff#", "#########"];
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var (x, y) = lattice.Centre(4, 2);

		var picture = Draw(set, rows);
		var gap = Enumerable.Range(0, 48).Where(down => picture.At(4, 4, down: down) is Rock).ToList();
		await Assert.That((gap[0] + gap[^1] + 1) / 2).IsBetween(31, 33).Because("the middle of the place is two places down");

		// The slanted view looks down at 0.62 radians, so a wall hides this much of the floor behind it.
		var hidden = (int)Math.Ceiling(set.Sheet.Wall!.Height / Math.Sin(0.62));
		var tops = TileDrawing.Solids(set, lattice, Places(set, lattice, rows, Around), 3, Around.Left, Around.Top, Around.Width, Around.Height).Chunk(5).Where(part => part[4] == 0).ToList();
		await Assert.That(tops.Any(part => x >= part[0] && x < part[0] + part[2] && part[1] < y + 3 + hidden && part[1] + part[3] > y - 3)).IsFalse().Because("no wall stands on the path or hides it");
		await Assert.That(tops.Any(part => x >= part[0] && x < part[0] + part[2] && part[1] >= y)).IsTrue().Because("the wall goes on past the opening");
	}

	[Test]
	public async Task ADoorHangsOnTheFaceOfAWallThatGoesOnOverIt()
	{
		string[] rows = ["#####", "#fff#", "##D##", "#fff#", "#####"];
		var picture = Draw(await HouseAsync(6), rows);

		await Assert.That(Across(picture, 2, 2, Top)).IsEqualTo(16);
		await Assert.That(picture.Where(Door).Count).IsEqualTo(60);
		await Assert.That((picture.At(2, 2, down: 4), picture.At(2, 2, down: 6), picture.At(2, 2, down: 11), picture.At(2, 2, down: 12))).IsEqualTo((Face, Door, Door, Rock));
	}

	[Test]
	[Arguments(0, 40)] // The edge of a wide wall is uneven, by a pixel or two.
	[Arguments(6, 0)]
	public async Task NothingInARoomLiesOverTheTopOfAWall(int width, int uneven)
	{
		var set = await HouseAsync(width);
		var bare = Draw(set, House).Where(Top);

		foreach (var (x, y) in from x in Enumerable.Range(1, 3) from y in Enumerable.Range(1, 3) select (x, y))
		{
			var picture = Draw(set, With(House, x, y, 'b'));

			await Assert.That(bare.Except(picture.Where(Top)).Count()).IsLessThanOrEqualTo(uneven).Because($"a bed is at {x}, {y}");
			await Assert.That(picture.Where(TileMapFixture.House).Count).IsGreaterThan(200);
		}
	}

	[Test]
	[Arguments("#fbf#", 5, "", 48)]
	[Arguments("#fbf#", 2, "", 32)]
	[Arguments("#bbf#", 5, ", landmark: true", 48)]
	public async Task ADeepPieceStandsClearOfTheWallBehindItWhereTheRoomHasFloorForIt(string row, int floor, string keys, int forward)
	{
		// 40 pixels deep, and the wall's face is 8 high.
		var pictures = HousePictures();
		pictures["t/bed.png"] = Png(16, 60, (_, _) => TileMapFixture.House);
		var set = await CompiledAsync(HouseSet(6).Replace("file: t/bed.png", $"file: t/bed.png, depth: 2.5{keys}"), [.. pictures.Select(picture => (picture.Key, picture.Value))]);
		string[] rows = ["#####", .. Enumerable.Repeat(row, keys == "" ? 1 : 2), .. Enumerable.Repeat("#fff#", floor - (keys == "" ? 1 : 2)), "#####"];
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var top = lattice.Centre(2, floor).Y - set.Side / 2 - (set.Side - 6) / 2;

		var bed = TileDrawing.Things(set, lattice, Places(set, lattice, rows, Around), 3, Around.Left, Around.Top, Around.Width, Around.Height).Single();

		await Assert.That(set.Covers.Single(cover => cover.Spec.File == "t/bed.png").Deep(0)).IsEqualTo(40);
		await Assert.That(bed.Y - top).IsEqualTo(forward);
	}

	private static readonly (int Left, int Top, int Width, int Height) Around = (-48, -128, 240, 176);

	/// <summary>The parts of the walls around <see cref="House"/> that face one way: their left, top, width and depth.</summary>
	private static async Task<List<(int Left, int Top, int Width, int Depth)>> SolidsAsync(int facing, (int, int, int, int)? edge = null)
	{
		var set = await HouseAsync(6);
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		return [.. TileDrawing.Solids(set, lattice, Places(set, lattice, House, Around), 3, Around.Left, Around.Top, Around.Width, Around.Height, edge)
			.Chunk(5).Where(part => part[4] == facing).Select(part => (part[0], part[1], part[2], part[3]))];
	}

	[Test]
	public async Task AWallIsSolidOnItsOwnPartOfTheFloor()
	{
		var set = await HouseAsync(6);
		var face = set.Sheet.Wall!.Height;
		var top = Draw(set, House, of: Around).Where(Top).Select(at => (X: at % Around.Width + Around.Left, Y: at / Around.Width + Around.Top)).ToHashSet();

		var parts = await SolidsAsync(0);
		var floor = parts.SelectMany(part => from x in Enumerable.Range(part.Left, part.Width) from y in Enumerable.Range(part.Top, part.Depth) select (X: x, Y: y)).ToList();

		await Assert.That(floor.Distinct().Count()).IsEqualTo(floor.Count).Because("no part lies over another");
		await Assert.That(floor.Select(at => (at.X, Y: at.Y - face)).Where(at => at.Y >= Around.Top).ToHashSet().SetEquals(top.Where(at => at.Y + face < Around.Top + Around.Height))).IsTrue()
			.Because("the flat map shows the top of a wall as far up the screen as the wall is high");
	}

	[Test]
	public async Task AWallHasASideWhereverItEnds()
	{
		var tops = await SolidsAsync(0);
		bool On(int x, int y) => tops.Any(part => x >= part.Left && x < part.Left + part.Width && y >= part.Top && y < part.Top + part.Depth);

		foreach (var (facing, dx, dy) in new[] { (1, 0, -1), (2, 1, 0), (3, 0, 1), (4, -1, 0) })
		{
			var sides = await SolidsAsync(facing);
			await Assert.That(sides).IsNotEmpty();
			foreach (var (left, top, width, depth) in sides)
			{
				await Assert.That(dx == 0 ? depth : width).IsEqualTo(0);
				// A pixel of the wall next to the middle of the side, and the one next to that outside it.
				var (x, y) = (left + width / 2 - (dx > 0 ? 1 : 0), top + depth / 2 - (dy > 0 ? 1 : 0));
				await Assert.That((On(x, y), x + dx >= Around.Left && y + dy >= Around.Top && On(x + dx, y + dy))).IsEqualTo((true, false));
			}
		}
	}

	[Test]
	public async Task AWallEndsWhereTheLandDoes()
	{
		var edge = (Left: -8, Top: -64, Right: 40, Bottom: 0);
		var south = await SolidsAsync(3, edge);

		await Assert.That((await SolidsAsync(0, edge)).All(part => part.Left >= -8 && part.Top >= -64 && part.Left + part.Width <= 40 && part.Top + part.Depth <= 0)).IsTrue();
		await Assert.That(south.Any(part => part.Top == 0)).IsTrue().Because("a wall that the edge cuts through has a side there");
	}

	[Test]
	public async Task ThePictureForSolidWallsHasTheirTopsOnTheFloorAndNoFaces()
	{
		var set = await HouseAsync(6);
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var tops = await SolidsAsync(0);
		var sheet = TileDrawing.Draw(set, lattice, Places(set, lattice, House, Around), 3, Around.Left, Around.Top, Around.Width, Around.Height, apart: true);
		var colours = set.Palettes[0].Colours;
		var drawn = (from y in Enumerable.Range(0, Around.Height)
								 from x in Enumerable.Range(0, Around.Width)
								 select (Colour: (uint)colours[sheet.Pixels[(y * sheet.Width + x) * 4]], X: x + Around.Left, Y: y + Around.Top)).ToList();

		await Assert.That(drawn.Any(pixel => pixel.Colour == Face)).IsFalse();
		await Assert.That(drawn.Count(pixel => pixel.Colour == Top)).IsEqualTo(tops.Sum(part => part.Width * part.Depth));
		await Assert.That(drawn.Where(pixel => pixel.Colour == Top).All(pixel => tops.Any(part => pixel.X >= part.Left && pixel.X < part.Left + part.Width && pixel.Y >= part.Top && pixel.Y < part.Top + part.Depth))).IsTrue();
	}

	[Test]
	public async Task AWallOfAnotherSetHasThePicturesMadeForTheMap()
	{
		var own = await WalledTownAsync();
		var loan = own.Lend(new("small-land/land", "wall"), own, 1, 1, item: false).Expect<TileLoan>();
		var set = own.With([loan]);
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = Places(set, lattice, ["."], Around);
		for (var x = 0; x < 4; x++) grid[x, 0] = set.FirstLoan;

		var cuts = TileDrawing.Things(set, lattice, grid, 3, Around.Left, Around.Top, Around.Width, Around.Height).Select(thing => thing.Cut).ToHashSet();

		await Assert.That(cuts).IsNotEmpty();
		await Assert.That(cuts.IsSubsetOf(loan.Covers.Select(cover => set.Sheet.Number(cover)))).IsTrue();
		await Assert.That(cuts.All(cut => set.Sheet.Cuts[cut].Joins)).IsTrue();
	}

	/// <summary>
	/// A walled town whose wall, tower and gate have a depth. The wall is 8 high and 6 deep where it runs from west to east, and 6 wide where it runs from north to south, where its
	/// picture shows no more than its top. The tower has a roof that ends halfway across its place. The gate is the wall with an archway 4 wide and 5 high.
	/// </summary>
	private static async Task<TileSet> DeepTownAsync()
	{
		const int High = 24;
		var town = WalledTown().Replace("{ file: t/wall.png,", "{ file: t/deep-wall.png, depth: t/deep-wall-depth.png,").Replace("file: t/tower.png", "file: t/deep-tower.png, depth: t/deep-tower-depth.png")
			.Replace("file: t/gate.png", "file: t/deep-gate.png, depth: t/deep-gate-depth.png");
		(string, byte[])[] pictures = [.. Both("t/deep-wall", TileWallSpec.Pieces, Wall, AtWall), .. Both("t/deep-tower", TileWallSpec.Pieces, Tower, (_, x, row) => AtTower(x, row)), .. Both("t/deep-gate", TileWallSpec.GatePieces, Gate, AtGate),
			("t/hex.png", Png(16 * TileWallSpec.HexPieces, 16, (_, _) => Hex))];
		return await CompiledAsync(town, pictures);

		// How far back the point is that a piece of a wall shows, or null for none. It is as high as its row less that.
		static int? AtWall(int sides, int x, int row) => (sides & 10) != 0
			? row is >= 4 and < 12 ? 4 : row is >= 12 and < 18 ? row - 8 : null
			: x is >= 5 and < 11 && row is >= 8 and < 24 ? row - 8 : null;

		static int? AtTower(int x, int row) => x is < 4 or >= 12 ? null : row is >= 4 and < 14 ? 4 : row is >= 14 and < 20 ? 4 + (row - 14) * 2 / 3 : null;

		static int? AtGate(int variant, int x, int row) => variant == 0 && x is >= 6 and < 10 && row < 9 ? null : AtWall(variant == 0 ? 10 : 5, x, row);

		static (string, byte[])[] Both(string name, int count, uint first, Func<int, int, int, int?> at) =>
		[
			($"{name}.png", Png(16 * count, High, (x, y) => at(x / 16, x % 16, High - 1 - y) is null ? null : first + (uint)(x / 16) * Step)),
			($"{name}-depth.png", Png(16 * count, High, (x, y) => (uint)(at(x / 16, x % 16, High - 1 - y) ?? 0) * 0x010101)),
		];
	}

	private static (TileSet.Cover Cover, MapCutDto Cut) Deep(TileSet set, string name) => set.Covers.Where(cover => cover.Spec.File == $"t/deep-{name}.png").Select(cover => (cover, set.Sheet.Cuts[set.Sheet.Number(cover)])).Single();

	[Test]
	public async Task AWallWithADepthIsSolidEvenInASetWhoseBuildingsAreNot()
	{
		var set = await DeepTownAsync();
		var (_, wall) = Deep(set, "wall");

		await Assert.That(wall.Solid!.All(solid => solid is not null)).IsTrue();
		await Assert.That(wall.Slices!.All(slices => slices.Count == 0)).IsTrue();
		await Assert.That(wall.Solid![10]!.Ends).IsEquivalentTo([0, 16, 9, 0], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("its top is flat, so its back is a wall");
		await Assert.That(wall.Solid![5]!.Ends).IsEquivalentTo([5, 6, 16, 0], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task TheSidesOfAWallAreDrawnLikeTheWallSeenFromTheFront()
	{
		var set = await DeepTownAsync();
		var (cover, _) = Deep(set, "wall");
		var front = cover.Picture.At(10 * 16, 24 - 1 - 6);

		var side = TileSolid.Of(cover, 5, set.FaceOf(cover))!.Side(pixel => pixel);

		await Assert.That(front).IsNotEqualTo(0);
		await Assert.That(side.Pixels.All(pixel => pixel == front)).IsTrue().Because("the picture of a wall from north to south shows only its top");
	}

	[Test]
	public async Task TheSideOfAGateHasItsArchway()
	{
		var set = await DeepTownAsync();
		var (cover, _) = Deep(set, "gate");

		var side = TileSolid.Of(cover, 1, set.FaceOf(cover))!.Side(pixel => pixel);

		// Under the arch, over it and beside it.
		await Assert.That(new[] { side.At(7, side.Height - 1), side.At(7, 0), side.At(2, side.Height - 1) }.Select(pixel => pixel != 0)).IsEquivalentTo([false, true, true], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ATowerInAWallIsTheTowerAloneAndTheWallThroughIt()
	{
		var set = await DeepTownAsync();
		var ((towers, tower), (walls, wall)) = (Deep(set, "tower"), Deep(set, "wall"));
		var (one, other) = (set.Sheet.Number(towers), set.Sheet.Number(walls));

		await Assert.That(tower.Solid![0]!.Ends[3]).IsEqualTo(1).Because("its roof ends in the middle, so its back is like its front");
		await Assert.That(tower.Parts![0]).IsEquivalentTo([one, 0], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(tower.Parts![9]).IsEquivalentTo([one, 0, other, 9], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(wall.Parts).IsNull();
	}

	[Test]
	public async Task OnlyThePiecesOfATownsWallJoin()
	{
		var set = await WalledTownAsync();

		var joined = set.Covers.Where(cover => set.Sheet.Cuts[set.Sheet.Number(cover)].Joins).Select(cover => cover.Spec.File).ToHashSet();

		await Assert.That(joined).IsEquivalentTo(["t/wall.png", "t/tower.png", "t/gate.png", "t/hex.png"]);
	}

	[Test]
	public async Task OnlyADoorIsListedAsOnTheFaceOfAWall()
	{
		string[] rows = ["#####", "#fff#", "##D##", "#fbf#", "#####"];
		var set = await HouseAsync(6);
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = Places(set, lattice, rows, Around);
		var lines = TileDrawing.Solids(set, lattice, grid, 3, Around.Left, Around.Top, Around.Width, Around.Height).Chunk(5).Where(part => part[4] == 3).Select(part => part[1]).ToHashSet();

		var hung = TileDrawing.Things(set, lattice, grid, 3, Around.Left, Around.Top, Around.Width, Around.Height).Where(thing => thing.Lying == TileThing.OnWall).ToList();

		await Assert.That(hung.Select(thing => set.Covers.First(cover => set.Sheet.Number(cover) == thing.Cut).Spec.File).Distinct()).IsEquivalentTo(["t/door.png"]);
		await Assert.That(hung.All(thing => lines.Contains(thing.Y - 1))).IsTrue().Because("a door reaches the floor, a pixel in front of its wall");
	}
}
