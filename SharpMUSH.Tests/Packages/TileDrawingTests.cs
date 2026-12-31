using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>Drawing a map with a tile set: the same land always comes out the same, whichever pictures it is cut into.</summary>
public class TileDrawingTests
{
	/// <summary>Land with coasts, a river a road crosses, a wood, a village and mountains.</summary>
	private static string? Land(int x, int y)
	{
		if (y == 3 && x is > -20 and < 30) return "road";
		if (Math.Abs(x - 6 - y / 4) < 2) return "water";
		return (x * x + y * y, (x + 40) / 5 % 4, (y + 40) / 5 % 3) switch
		{
			( > 900, _, _) => "sea",
			(_, 0, 1) => "forest",
			(_, 1, 2) => "mountain",
			(_, 2, 0) when (x + y) % 3 != 0 => "village",
			_ => "grass",
		};
	}

	private static TilePicture Draw(TileSet set, string space, int left, int top, int width, int height, int seed = 0, Func<int, int, string?>? land = null, bool apart = false)
	{
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = TileGrid.Around(set, lattice, left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
				if ((land ?? Land)(x, y) is { } type) grid[x, y] = set.Code(type);
		return TileDrawing.Draw(set, lattice, grid, seed, left, top, width, height, apart);
	}

	/// <summary>The colour and alpha of a pixel of a smooth picture's first frame.</summary>
	private static (uint Colour, byte Alpha) Painted(TilePicture sheet, int x, int y)
	{
		var pixel = sheet.Pixels.AsSpan((y * sheet.Width + x) * 4, 4);
		return ((uint)(pixel[0] << 16 | pixel[1] << 8 | pixel[2]), pixel[3]);
	}

	/// <summary>The palette number and lamp light of a pixel of one frame.</summary>
	private static (byte Number, byte Light) At(TilePicture sheet, int width, int height, int frame, int x, int y)
	{
		var at = ((frame / 2 * height + y) * sheet.Width + frame % 2 * width + x) * 4;
		return (sheet.Pixels[at], sheet.Pixels[at + 1]);
	}

	private static IEnumerable<uint> Shown(TileSet set, TilePicture sheet, int width, int height) =>
		from y in Enumerable.Range(0, height)
		from x in Enumerable.Range(0, width)
		select (uint)set.Palettes[0].Colours[At(sheet, width, height, 0, x, y).Number];

	/// <summary>A floor above the ground ends in the air: its outer wall is drawn over the empty place south of it.</summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheOuterWallOfAFloorHangsOverTheEmptyPlaceSouthOfIt(bool open)
	{
		const int face = 8;
		var set = await TileMapFixture.WalledAsync(face);
		var side = set.Side;
		var lattice = TileLattice.For(MapSpaces.Square, side)!;
		var grid = TileGrid.Around(set, lattice, 0, 0, side, side * 2) with { Open = open };
		grid[0, 0] = set.Code("wall");
		var (cx, cy) = lattice.Centre(0, 0);

		var sheet = TileDrawing.Draw(set, lattice, grid, 0, cx - side / 2, cy - side / 2, side, side * 2);

		await Assert.That(At(sheet, side, side * 2, 0, side / 2, side / 2).Number).IsNotEqualTo((byte)0);
		await Assert.That(At(sheet, side, side * 2, 0, side / 2, side + face / 2).Number != 0).IsEqualTo(open);
		await Assert.That(At(sheet, side, side * 2, 0, side / 2, side + face + 2).Number).IsEqualTo((byte)0);
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task PicturesSideBySideMeetWithoutASeam(string space)
	{
		var set = await TileMapFixture.CompiledAsync();
		const int half = 192;
		var whole = Draw(set, space, -half, -half, 2 * half, 2 * half, 7);

		var differs = 0;
		foreach (var (left, top) in new[] { (-half, -half), (0, -half), (-half, 0), (0, 0) })
		{
			var part = Draw(set, space, left, top, half, half, 7);
			for (var frame = 0; frame < set.Frames; frame++)
				for (var y = 0; y < half; y++)
					for (var x = 0; x < half; x++)
						if (At(part, half, half, frame, x, y) != At(whole, 2 * half, 2 * half, frame, x + left + half, y + top + half)) differs++;
		}

		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	public async Task OldPavingHasAnUnevenEdgeWithoutASeam()
	{
		const int side = 192;
		static string? Square(int x, int y) => x is > 2 and < 9 && y is > -9 and < -2 ? "mountain" : "grass";
		var (straight, worn) = (await TileMapFixture.CompiledAsync(TileMapFixture.StraightSet(false)), await TileMapFixture.CompiledAsync(TileMapFixture.StraightSet(true)));

		// The first pixel of stone on each row through the middle of the square.
		int[] Edge(TileSet set)
		{
			var colours = Shown(set, Draw(set, MapSpaces.Square, 0, 0, side, side, 7, Square), side, side).ToArray();
			return [.. Enumerable.Range(64, 64).Select(y => Array.IndexOf(colours, TileMapFixture.Rock, y * side, side) - y * side)];
		}

		await Assert.That(Edge(straight).Distinct().Count()).IsEqualTo(1);
		await Assert.That(Edge(worn).Distinct().Count()).IsGreaterThan(2);
		await Assert.That(Edge(worn).All(at => Math.Abs(at - Edge(straight)[0]) <= 8)).IsTrue().Because("no stone lies more than half a place from the straight edge");

		var whole = Draw(worn, MapSpaces.Square, 0, 0, side, side, 7, Square);
		var right = Draw(worn, MapSpaces.Square, 56, 0, side - 56, side, 7, Square);
		var differs = (from y in Enumerable.Range(0, side) from x in Enumerable.Range(56, side - 56) where At(whole, side, side, 0, x, y) != At(right, side - 56, side, 0, x - 56, y) select (x, y)).Count();
		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	public async Task OldPavingLeavesNoHolesWhereTheMapEnds()
	{
		const int side = 192;
		static string? Ending(int x, int y) => y < -6 ? null : x % 4 < 2 ? "mountain" : "grass";
		var worn = await TileMapFixture.CompiledAsync(TileMapFixture.StraightSet(true));

		var picture = Draw(worn, MapSpaces.Square, 0, 0, side, side, 7, Ending);

		var rows = Enumerable.Range(0, side).Select(y => Enumerable.Range(0, side).Count(x => At(picture, side, side, 0, x, y).Number > 0)).ToList();
		await Assert.That(rows.Distinct()).IsEquivalentTo([side, 0]).Because("the last row of places ends in a straight line");
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task GroundCoversEveryPixelOfPaintedLand(string space)
	{
		var set = await TileMapFixture.CompiledAsync();

		var drawn = Draw(set, space, 0, 0, 256, 256);

		await Assert.That(Shown(set, drawn, 256, 256).Count(colour => colour == 0)).IsEqualTo(0);
	}

	[Test]
	public async Task TheSameSeedDrawsTheSamePictureAndAnotherSeedAnother()
	{
		var set = await TileMapFixture.CompiledAsync();

		var first = Draw(set, MapSpaces.Square, 0, 0, 256, 256, 41);

		await Assert.That(Draw(set, MapSpaces.Square, 0, 0, 256, 256, 41).Pixels.SequenceEqual(first.Pixels)).IsTrue();
		await Assert.That(Draw(set, MapSpaces.Square, 0, 0, 256, 256, 42).Pixels.SequenceEqual(first.Pixels)).IsFalse();
	}

	[Test]
	public async Task ARoadIsABridgeOverWater()
	{
		var set = await TileMapFixture.CompiledAsync();
		static string? Crossing(int x, int y) => y == 0 ? "road" : x is > -3 and < 3 ? "water" : "grass";

		// Place (0, 0) is mid-river, place (10, 0) on dry land.
		var river = Shown(set, Draw(set, MapSpaces.Square, -8, -8, 16, 16, land: Crossing), 16, 16).ToList();
		var land = Shown(set, Draw(set, MapSpaces.Square, 152, -8, 16, 16, land: Crossing), 16, 16).ToList();

		await Assert.That(river).Contains(TileMapFixture.Plank);
		await Assert.That(river).DoesNotContain(TileMapFixture.Road);
		await Assert.That(land).Contains(TileMapFixture.Road);
		await Assert.That(land).DoesNotContain(TileMapFixture.Plank);
	}

	[Test]
	public async Task APatchCoversPartOfTheGroundItMayBeOn()
	{
		var set = await TileMapFixture.CompiledAsync();

		var flowers = Shown(set, Draw(set, MapSpaces.Square, 0, 0, 512, 512, land: (_, _) => "grass"), 512, 512)
			.Count(colour => colour == TileMapFixture.Flower);

		// One pixel in 16 of a patch is a flower, and three tenths of the land is in one.
		await Assert.That(flowers / (512.0 * 512 / 16)).IsBetween(0.1, 0.5);
	}

	[Test]
	public async Task AnOverlayLiesOnPartOfItsGround()
	{
		var set = (await TileMapFixture.OverlaidAsync("{ tiles: t/moss.png, size: 3, chance: 0.3 }")).Expect<TileSet>();

		var shown = Shown(set, Draw(set, MapSpaces.Square, 0, 0, 512, 512, land: (_, _) => "mountain"), 512, 512).ToList();

		await Assert.That(shown.Count(colour => colour == TileMapFixture.Bank) / (512.0 * 512)).IsBetween(0.15, 0.45);
		await Assert.That(shown.All(colour => colour is TileMapFixture.Bank or TileMapFixture.Rock)).IsTrue();
	}

	[Test]
	public async Task AnOverlayWithAnEdgeLiesOnlyBesideOtherLand()
	{
		var set = (await TileMapFixture.OverlaidAsync("{ tiles: t/moss.png, size: 1, chance: 1, edge: 1 }")).Expect<TileSet>();
		const int side = 512;

		var drawn = Draw(set, MapSpaces.Square, 0, 0, side, side, land: (x, _) => x < 16 ? "mountain" : "forest");

		var moss = (from y in Enumerable.Range(0, side) from x in Enumerable.Range(0, side) where set.Palettes[0].Colours[At(drawn, side, side, 0, x, y).Number] == (int)TileMapFixture.Bank select x).ToList();
		await Assert.That(moss.Count).IsGreaterThan(side);
		// The mountains end half a tile before the forest's first place, and the moss reaches a tile in from there.
		await Assert.That((moss.Min(), moss.Max()) is ( > 14 * 16, < 16 * 16)).IsTrue().Because($"{moss.Min()} to {moss.Max()}");
	}

	[Test]
	public async Task AnOverlayWithoutAChanceLiesNowhere()
	{
		var set = (await TileMapFixture.OverlaidAsync("{ tiles: t/moss.png, size: 1, chance: 0, edge: 1 }")).Expect<TileSet>();

		var shown = Shown(set, Draw(set, MapSpaces.Square, 0, 0, 512, 512, land: (_, _) => "mountain"), 512, 512).ToList();

		await Assert.That(shown.Count(colour => colour != TileMapFixture.Rock)).IsEqualTo(0);
	}

	[Test]
	public async Task GroundsThatBothHaveAnOverlayAlongTheirEdgeShowItWhereTheyMeet()
	{
		static string Edge(string picture) => $"overlay: [ {{ tiles: t/{picture}.png, size: 1, chance: 1, edge: 1 }} ]";
		var picture = TileMapFixture.Png(16, 16, (_, _) => TileMapFixture.Bank);
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("tiles: t/rock.png }", $"tiles: t/rock.png, {Edge("moss")} }}\n      - {{ id: scree, types: [scree], tiles: t/rock.png, {Edge("road")} }}"), ("t/moss.png", picture));
		const int side = 512;

		var drawn = Draw(set, MapSpaces.Square, 0, 0, side, side, land: (x, _) => x < 16 ? "mountain" : "scree");

		var moss = Across(TileMapFixture.Bank);
		var gravel = Across(TileMapFixture.Road);
		await Assert.That(Math.Min(moss.Count, gravel.Count)).IsGreaterThan(side).Because($"{moss.Count} on the mountains, {gravel.Count} on the scree");
		// They meet half a tile before the scree's first place, and each reaches a tile in from there.
		await Assert.That((moss.Min(), moss.Max()) is ( > 14 * 16, < 16 * 16)).IsTrue().Because($"{moss.Min()} to {moss.Max()}");
		await Assert.That((gravel.Min(), gravel.Max()) is ( > 15 * 16 - 8, < 17 * 16)).IsTrue().Because($"{gravel.Min()} to {gravel.Max()}");

		List<int> Across(uint colour) => (from y in Enumerable.Range(0, side) from x in Enumerable.Range(0, side) where set.Palettes[0].Colours[At(drawn, side, side, 0, x, y).Number] == (int)colour select x).ToList();
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task OverlaysMeetFromOnePictureToTheNext(string space)
	{
		var set = (await TileMapFixture.OverlaidAsync("{ tiles: t/moss.png, size: 3, chance: 0.3 }, { tiles: t/road.png, size: 1, chance: 0.9, edge: 1 }")).Expect<TileSet>();
		const int half = 128;
		Func<int, int, string?> land = (x, y) => (x / 3 + y / 4) % 2 == 0 ? "mountain" : "grass";
		var whole = Draw(set, space, 0, 0, 2 * half, half, 7, land);

		foreach (var left in new[] { 0, half })
		{
			var part = Draw(set, space, left, 0, half, half, 7, land);
			var differs = (from y in Enumerable.Range(0, half) from x in Enumerable.Range(0, half) where At(part, half, half, 0, x, y) != At(whole, 2 * half, half, 0, x + left, y) select 1).Count();
			await Assert.That(differs).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AnOverlayIsAsLargeAsTheTilesBelowIt()
	{
		var error = (await TileMapFixture.OverlaidAsync("{ tiles: t/moss.png }", side: 32)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("t/moss.png is 32 by 32; an overlay is as large as the ground's own tiles, 16 by 16.");
	}

	[Test]
	public async Task LandNobodyPaintedIsSeeThrough()
	{
		var set = await TileMapFixture.CompiledAsync();

		var drawn = Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (_, _) => null);

		await Assert.That(Shown(set, drawn, 64, 64).All(colour => colour == 0)).IsTrue();
	}

	[Test]
	public async Task WaterMovesAndLandStaysStill()
	{
		var set = await TileMapFixture.CompiledAsync();
		static bool Still(TilePicture sheet) => Enumerable.Range(0, 64 * 64).All(i => At(sheet, 64, 64, 0, i % 64, i / 64) == At(sheet, 64, 64, 1, i % 64, i / 64));

		await Assert.That(set.Frames).IsEqualTo(2);
		await Assert.That(Still(Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (_, _) => "mountain"))).IsTrue();
		await Assert.That(Still(Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (x, _) => x < 2 ? "water" : "grass"))).IsFalse();
	}

	[Test]
	public async Task AVillageIsLitAndItsWindowsShowAtNight()
	{
		var set = await TileMapFixture.CompiledAsync();

		var drawn = Draw(set, MapSpaces.Square, -64, -64, 128, 128, land: (x, y) => x == 0 && y == 0 ? "village" : "grass");

		await Assert.That((int)At(drawn, 128, 128, 0, 64, 60).Light).IsGreaterThan(0);
		await Assert.That((int)At(drawn, 128, 128, 0, 2, 2).Light).IsEqualTo(0);
		var night = set.Palettes.Single(palette => palette.Id == "night");
		var window = Array.IndexOf(set.Palettes[0].Colours, (int)TileMapFixture.Window);
		await Assert.That(night.Lit![window]).IsEqualTo(0xFFE080);
		await Assert.That(set.Palettes.Select(palette => palette.Id)).IsEquivalentTo([TilePaletteIds.Own, "autumn", "night"]);
	}

	[Test]
	public async Task TheLegendMayDrawATypeAsAnotherGround()
	{
		var set = await TileMapFixture.CompiledAsync();

		await Assert.That(set.Code("ooc")).IsEqualTo(-1);
		await Assert.That(set.Code("ooc", "forest")).IsEqualTo(set.Code("forest"));
		await Assert.That(set.Code("grass", "no-such-ground")).IsEqualTo(set.Code("grass"));
	}

	[Test]
	public async Task ALosslessPictureReadsBackAsWritten()
	{
		var codec = new TilePictureCodec();
		var set = await TileMapFixture.CompiledAsync();
		var drawn = Draw(set, MapSpaces.Square, 0, 0, 128, 128);

		var read = codec.Read(codec.Write(drawn)).Expect<TilePicture>();

		await Assert.That((read.Width, read.Height)).IsEqualTo((drawn.Width, drawn.Height));
		await Assert.That(read.Pixels.SequenceEqual(drawn.Pixels)).IsTrue();
	}

	[Test]
	[Arguments(MapSpaces.Square, 32)]
	[Arguments(MapSpaces.Hex, 32)]
	[Arguments(MapSpaces.PointyHex, 32)]
	[Arguments(MapSpaces.Square, 16)]
	public async Task SmoothPicturesSideBySideMeetWithoutASeam(string space, int side)
	{
		var set = (await TileMapFixture.SmoothAsync("stray: 9, soft: 50,")).At(side);
		const int half = 192;
		static string Terrain(int x, int y) => (Math.Abs(x * 3 + y * 5) % 11) switch { < 4 => "water", 9 => "village", _ => "grass" };
		var whole = Draw(set, space, -half, -half, 2 * half, 2 * half, 7, Terrain);

		var differs = 0;
		foreach (var (left, top) in new[] { (-half, -half), (0, -half), (-half, 0), (0, 0) })
		{
			var part = Draw(set, space, left, top, half, half, 7, Terrain);
			for (var y = 0; y < half; y++)
				for (var x = 0; x < half; x++)
					if (Painted(part, x, y) != Painted(whole, x + left + half, y + top + half)) differs++;
		}

		await Assert.That(set.Side).IsEqualTo(side);
		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	public async Task ASetIsDrawnAtTheSmallestSizeThatIsLargeEnough()
	{
		var set = await TileMapFixture.SmoothAsync();

		await Assert.That(new[] { 0, 16, 17, 32, 500 }.Select(detail => set.At(detail).Side).ToArray()).IsEquivalentTo([16, 16, 32, 32, 32]);
		await Assert.That((await TileMapFixture.CompiledAsync()).At(0).Side).IsEqualTo(16).Because("a tile is never smaller than that");
	}

	[Test]
	public async Task SmoothGroundsBlendWhereTheyMeet()
	{
		var set = await TileMapFixture.SmoothAsync();

		var drawn = Draw(set, MapSpaces.Square, 0, 0, 256, 256, land: (x, _) => x < 4 ? "grass" : "water");

		var colours = Enumerable.Range(0, 256 * 256).Select(at => Painted(drawn, at % 256, at / 256).Colour).ToHashSet();
		await Assert.That(colours.Contains(TileMapFixture.Grass) && colours.Contains(TileMapFixture.Water)).IsTrue();
		await Assert.That(colours.Count).IsGreaterThan(20).Because("a soft edge has many shades between the two");
	}

	[Test]
	public async Task ASmoothPictureWithNothingMovingHasOneFrame()
	{
		var set = await TileMapFixture.SmoothAsync();

		await Assert.That(Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (_, _) => "grass").Width).IsEqualTo(64);
		await Assert.That(Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (_, _) => "water").Width).IsEqualTo(128);
	}

	[Test]
	public async Task ASmoothPictureKeepsItsLampLightInItsAlpha()
	{
		var set = await TileMapFixture.SmoothAsync();

		var drawn = Draw(set, MapSpaces.Square, -128, -128, 256, 256, land: (x, y) => x == 0 && y == 0 ? "village" : "grass");

		await Assert.That((int)Painted(drawn, 2, 2).Alpha).IsEqualTo(255);
		await Assert.That((int)Painted(drawn, 128, 128).Alpha).IsBetween(155, 254);
		await Assert.That((int)Painted(Draw(set, MapSpaces.Square, 0, 0, 64, 64, land: (_, _) => null), 5, 5).Alpha).IsEqualTo(0);
	}

	[Test]
	public async Task ASmoothSetsPalettesGradeEveryColour()
	{
		var set = await TileMapFixture.SmoothAsync();

		var (own, dusk, night) = (set.Palettes[0], set.Palettes.Single(palette => palette.Id == "dusk"), set.Palettes.Single(palette => palette.Id == "night"));

		await Assert.That(own.Colours.Length).IsEqualTo(9 * 9 * 9 + 1);
		await Assert.That((own.Colours[1], own.Colours[^1])).IsEqualTo((0, 0xFFFFFF)).Because("a set's own colours are left as they are");
		await Assert.That(dusk.Colours[^1] & 255).IsLessThan(255);
		await Assert.That((own.Light, dusk.Light)).IsEqualTo((new MapLightDto(Clouds: 20), new MapLightDto(Glow: 50)));
		await Assert.That(night.Lit).IsNotNull();
	}

	[Test]
	public async Task NothingStandsOnAPlaceDrawnBare()
	{
		var set = await TileMapFixture.SmoothAsync();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Around(set, lattice, -64, -64, 128, 128);
		grid[0, 0] = grid[2, 0] = set.Code("village");
		grid.Bare.Add((0, 0));

		var ground = TileDrawing.Draw(set, lattice, grid, 0, -64, -64, 128, 128);
		var (x, y) = lattice.Centre(0, 0);
		await Assert.That(TileDrawing.Things(set, lattice, grid, 0, -128, -128, 256, 256).Count()).IsEqualTo(1);
		await Assert.That(Painted(ground, x + 64, y + 64).Alpha).IsEqualTo((byte)255).Because("its ground is still drawn");
		await Assert.That(Painted(ground, x + 64, y + 64).Colour).IsNotEqualTo(TileMapFixture.House);
	}

	[Test]
	public async Task AnItemStandsAsFarOffTheMiddleAsTheGridSays()
	{
		var own = await TileMapFixture.SmoothAsync();
		var set = own.With([own.Lend(new("small-land/land", "house"), own, 1, 1, item: true).Expect<TileLoan>()]);
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Around(set, lattice, -set.Side, -set.Side, 4 * set.Side, 2 * set.Side);
		foreach (var x in new[] { 0, 1 }) (grid[x, 0], grid.Items[(x, 0)]) = (set.Code("grass"), 0);
		grid.Off[(1, 0)] = (0.25f, -0.125f);

		var things = TileDrawing.Things(set, lattice, grid, 3, -set.Side, -set.Side, 4 * set.Side, 2 * set.Side)
			.Where(thing => thing.Cut == set.Sheet.Number(set.Loans[0].Covers[0])).OrderBy(thing => thing.X).ToList();

		await Assert.That((things.Count, things[1].X - things[0].X, things[1].Y - things[0].Y)).IsEqualTo((2, set.Side * 5 / 4, -set.Side / 8));
	}

	[Test]
	public async Task WhatStandsOnTheGroundMayComeApartFromIt()
	{
		var set = await TileMapFixture.SmoothAsync();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Around(set, lattice, -64, -64, 128, 128);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
				grid[x, y] = set.Code((x, y) == (0, 0) ? "village" : "grass");

		var thing = TileDrawing.Things(set, lattice, grid, 0, -64, -64, 128, 128).Single();
		var ground = TileDrawing.Draw(set, lattice, grid, 0, -64, -64, 128, 128, apart: true);
		var whole = TileDrawing.Draw(set, lattice, grid, 0, -64, -64, 128, 128);
		var (sheet, cut) = (set.Sheet.Draw(set.Smooth), set.Sheet.Cuts[thing.Cut]);

		var (middleX, middleY) = (thing.X + 64, thing.Y + 64 - cut.Height / 2);
		await Assert.That(Painted(whole, middleX, middleY).Colour).IsEqualTo(TileMapFixture.House);
		await Assert.That(Painted(ground, middleX, middleY).Colour).IsNotEqualTo(TileMapFixture.House);
		await Assert.That(thing.Light).IsGreaterThan(0);
		await Assert.That((cut.Width, cut.Height, cut.Frames)).IsEqualTo((24, 24, 1));
		await Assert.That((int)Painted(sheet, cut.Left, cut.Top + 12).Alpha).IsGreaterThanOrEqualTo(155).Because("alpha holds the light, not how solid it is");
		await Assert.That(new[] { 0, 1, 2 }.Select(x => Painted(sheet, sheet.Width / 2 + cut.Left + x, cut.Top + 12).Colour).ToArray())
			.IsEquivalentTo([0x404040u, 0xC0C0C0u, 0xFFFFFFu]).Because("how solid each pixel is stands in the sheet's other half");
	}

	[Test]
	[Arguments("grass", false)]
	[Arguments("water", false)]
	[Arguments("grass", true)]
	[Arguments("water", true)]
	public async Task GroundFillsItsPlacesToTheEndOfTheMap(string ground, bool smooth)
	{
		var set = smooth ? await TileMapFixture.SmoothAsync() : await TileMapFixture.CompiledAsync();
		var side = 12 * set.Side;

		var drawn = Draw(set, MapSpaces.Square, 0, 0, side, side, land: (x, y) => x is > 1 and < 9 && y is < -1 and > -9 && (x, y) is not (3, -3) ? ground : null);

		var wrong = 0;
		for (var y = 0; y < side; y++)
		{
			for (var x = 0; x < side; x++)
			{
				var (placeX, placeY) = ((x + set.Side / 2) / set.Side, (y + set.Side / 2) / set.Side);
				var there = placeX is > 1 and < 9 && placeY is > 1 and < 9 && (placeX, placeY) is not (3, 3);
				if (there != (smooth ? Painted(drawn, x, y).Alpha > 0 : drawn.Pixels[(y * drawn.Width + x) * 4] > 0)) wrong++;
			}
		}

		await Assert.That(wrong).IsEqualTo(0);
	}

	[Test]
	public async Task ARoadPassesARowOfHousesAndLeadsIntoTheOneAtItsEnd()
	{
		var set = await TileMapFixture.CompiledAsync();
		static string? Street(int x, int y) => (x, y) switch { ( < 5, 0) => "road", ( >= 5, 0) or (_, 1) or (8, _) => "village", _ => "grass" };

		// Between the street and the next row up, and between its end and the house there.
		var beside = Shown(set, Draw(set, MapSpaces.Square, -4, -11, 8, 6, land: Street), 8, 6).ToList();
		var ahead = Shown(set, Draw(set, MapSpaces.Square, 70, -2, 3, 4, land: Street), 3, 4).ToList();

		await Assert.That(beside).DoesNotContain(TileMapFixture.Road);
		await Assert.That(ahead).Contains(TileMapFixture.Road);
	}

	[Test]
	[Arguments("mountain", TileMapFixture.Rock)]
	[Arguments("grass", TileMapFixture.Grass)]
	public async Task ABroadRoadThatEndsWithTheMapLiesOnTheLandBesideIt(string land, uint ground)
	{
		// In this set, the first dry ground is one that is not on the map.
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land")
			.Replace("      - id: grass\n", "      - { id: beach, types: [beach], tiles: t/bridge.png }\n      - id: grass\n"));

		// The middle place of the road's end, three places wide, with nothing of the map to the right of it.
		var end = Shown(set, Draw(set, MapSpaces.Square, -8, -8, 16, 16, land: (x, y) => x > 0 ? null : y is >= -1 and <= 1 ? "road" : land), 16, 16).ToList();

		await Assert.That(end).Contains(ground);
		await Assert.That(end).DoesNotContain(TileMapFixture.Plank);
	}

	[Test]
	public async Task ARoadRunsOnUnderAGateBetweenTwoStretchesOfIt()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land")
			.Replace("    ways:", "      - { id: gate, types: [gate], on: grass }\n    ways:").Replace("joins: [village], tiles: t/road.png, width: 8 }", "joins: [gate], tiles: t/road.png, width: 2 }\n      - { id: street, types: [street], joins: [road], tiles: t/road.png, width: 2 }"));

		var through = Middle((x, y) => (x, y) switch { (0, 0) => "gate", (_, 0) => "road", _ => "grass" });
		var ending = Middle((x, y) => (x, y) switch { (0, 0) => "gate", ( < 0, 0) => "road", _ => "grass" });
		// A street joins the road, but does not lead into a gate.
		var other = Middle((x, y) => (x, y) switch { (0, 0) => "gate", ( < 0, 0) => "road", (_, 0) => "street", _ => "grass" });
		// The road on the right goes by a pair of gates.
		var beside = Middle((x, y) => (x, y) switch { (0, 0 or 1) => "gate", ( < 0, 0) or (1, 0 or 1) => "road", _ => "grass" });

		await Assert.That(through).Contains(TileMapFixture.Road);
		await Assert.That(ending).DoesNotContain(TileMapFixture.Road);
		await Assert.That(other).DoesNotContain(TileMapFixture.Road);
		await Assert.That(beside).DoesNotContain(TileMapFixture.Road);

		// The column of pixels in the middle of the gate's place.
		List<uint> Middle(Func<int, int, string?> land) => Shown(set, Draw(set, MapSpaces.Square, 0, -4, 1, 8, land: land), 1, 8).ToList();
	}

	[Test]
	[Arguments("wall", new[] { "0,3", "1,3", "2,3", "3,3" })]
	[Arguments("apart", new[] { "1,2" })]
	public async Task FurnitureLeavesSpaceInAPaintedRoom(string stands, string[] places)
	{
		var set = await FurnishedAsync(stands);

		await Assert.That(Furnished(set, (x, y) => x is >= 0 and < 4 && y is >= 0 and < 4 ? "village" : "mountain")).IsEquivalentTo(places);
	}

	[Test]
	public async Task TablesThatStandApartKeepOffEveryWall()
	{
		var set = await FurnishedAsync("apart");

		foreach (var left in (int[])[0, 1])
		{
			var tables = Furnished(set, (x, y) => x >= left && x < left + 5 && y is >= -1 and < 4 ? "village" : "mountain");
			await Assert.That(tables).IsNotEmpty();
			await Assert.That(tables.Where(at => at.StartsWith($"{left},") || at.StartsWith($"{left + 4},") || at.EndsWith(",3") || at.EndsWith(",-1"))).IsEmpty();
		}
	}

	[Test]
	public async Task NoFurnitureStandsBesideADoor()
	{
		var set = await FurnishedAsync("wall");

		await Assert.That(Furnished(set, (x, y) => (x, y) is (1, 4) or (4, 3) ? "door" : x is >= 0 and < 4 && y is >= 0 and < 4 ? "village" : "mountain")).IsEquivalentTo(["0,3", "2,3"]);
	}

	/// <summary>A set in which the village is a room with houses for its furniture, and a door.</summary>
	private static Task<TileSet> FurnishedAsync(string stands) => TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land")
		.Replace("file: t/house.png, light: [[0, -4, 24]]", $"file: t/house.png, stands: {stands}")
		.Replace("    ways:", "      - { id: door, types: [door], tags: [entrance], on: rock }\n    ways:"));

	/// <summary>The places of a room, four by four, that a piece of furniture stands on.</summary>
	private static IEnumerable<string> Furnished(TileSet set, Func<int, int, string?> land) =>
		from x in Enumerable.Range(-1, 8)
		from y in Enumerable.Range(-1, 6)
		where Shown(set, Draw(set, MapSpaces.Square, x * 16 + 3, -y * 16 - 1, 2, 2, land: land), 2, 2).Contains(TileMapFixture.House)
		select $"{x},{y}";

	[Test]
	public async Task ARoadRunningPastTheCornerOfASquareSendsNothingIntoIt()
	{
		var set = await TileMapFixture.CompiledAsync();
		// One place of the village is beside the road, which runs on both ways, and the rest are further in.
		static string? Corner(int x, int y) => (x, y) switch { (0, _) => "road", ( > 0 and < 4, 1) or (2 or 3, 2) => "village", _ => "grass" };

		var beside = Shown(set, Draw(set, MapSpaces.Square, 5, -20, 6, 8, land: Corner), 6, 8).ToList();

		await Assert.That(beside).DoesNotContain(TileMapFixture.Road);
	}

	[Test]
	public async Task ARoadAcrossPavingDoesNotTurnOffIntoIt()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("joins: [village]", "joins: [village, rock]"));

		// Rock on every side of a road that goes up to the right, one place across and one up at a time.
		var above = Shown(set, Draw(set, MapSpaces.Square, -2, -12, 4, 3, land: (x, y) => x == y ? "road" : "mountain"), 4, 3).ToList();
		var ending = Shown(set, Draw(set, MapSpaces.Square, 11, -2, 3, 4, land: (x, y) => (x, y) == (0, 0) ? "road" : x == 1 && y == 0 ? "mountain" : "grass"), 3, 4).ToList();

		await Assert.That(above).DoesNotContain(TileMapFixture.Road);
		await Assert.That(ending).Contains(TileMapFixture.Road).Because("a road over grass leads up to paving at its end");
	}

	[Test]
	public async Task AGardenPathEndsAtTheDoorOfAHouseAlsoBesideACornerItTurns()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.StraightSet(worn: false).Replace("joins: [village]", "over: [grass], joins: [village, rock]"));
		// The path comes from the south to a place with a house on it, and turns east there, to the floor.
		static string? Place(int x, int y) => (x, y) switch { (0, 0) => "village", (0, < 0) or (1, 0) => "road", (2, _) => "mountain", _ => "grass" };

		var before = Shown(set, Draw(set, MapSpaces.Square, 20, -2, 3, 4, land: Place), 3, 4).ToList();
		var after = Shown(set, Draw(set, MapSpaces.Square, 24, -8, 12, 16, land: Place), 12, 16).ToList();

		await Assert.That(before.Distinct().Single()).IsEqualTo(TileMapFixture.Road);
		await Assert.That(after).DoesNotContain(TileMapFixture.Road);
	}

	[Test]
	public async Task NothingStandsOnAPlaceThatIsCleared()
	{
		var set = await TileMapFixture.CompiledAsync();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Around(set, lattice, -8, -16, 16, 16);
		grid[0, 0] = set.Code("village");
		var house = Shown(set, TileDrawing.Draw(set, lattice, grid, 0, -8, -16, 16, 16), 16, 16).ToList();
		grid.Bare.Add((0, 0));
		var bare = Shown(set, TileDrawing.Draw(set, lattice, grid, 0, -8, -16, 16, 16), 16, 16).ToList();

		await Assert.That(house).Contains(TileMapFixture.House);
		await Assert.That(bare).DoesNotContain(TileMapFixture.House);
	}

	[Test]
	public async Task ARoadLeadsIntoTheHouseAheadWhenOnlyAPathRunsBesideIt()
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("    palettes:", "      - { id: path, types: [path], tiles: t/bridge.png, width: 8 }\n    palettes:"));
		static string? Place(int x, int y) => (x, y) switch { (0, 0) => "road", (1, 0) => "path", (0, 1) or (1, 1) => "village", _ => "grass" };

		// Between the road and the house above it.
		var ahead = Shown(set, Draw(set, MapSpaces.Square, -2, -10, 4, 4, land: Place), 4, 4).ToList();

		await Assert.That(ahead).Contains(TileMapFixture.Road);
	}

	[Test]
	public async Task WhatStandsOnAGroundStraysFromTheMiddleOfItsPlaces()
	{
		var set = await TileMapFixture.CompiledAsync();
		var lattice = TileLattice.Square(set.Side);
		var grid = TileGrid.Around(set, lattice, 0, -320, 320, 320);
		Array.Fill(grid.Codes, (short)set.Code("forest"));

		var things = TileDrawing.Things(set, lattice, grid, 0, 0, -320, 320, 320).ToList();

		var strays = things.Select(thing => Within(thing.X, 16)).ToHashSet();
		await Assert.That(strays.Count).IsEqualTo(11).Because("up to 5 pixels to each side");

		static int Within(int value, int side) => (value % side + side) % side;
	}

	private static List<TileThing> Standing(TileSet set, string space, int side, Func<int, int, string> land, int seed = 0)
	{
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = TileGrid.Around(set, lattice, 0, -side, side, side);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++) grid[x, y] = set.Code(land(x, y));
		return [.. TileDrawing.Things(set, lattice, grid, seed, 0, -side, side, side)];
	}

	private static async Task<TileSet> WoodAsync(string trees, int variants = 2) =>
		await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("variants: 2, frames: 2, shadow: cast, stray: 5, chance: 0.8", $"variants: {variants}, frames: 2, {trees}"));

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	public async Task WhatGrowsInClumpsStandsTogether(string space)
	{
		const int side = 960;
		var spread = Standing(await WoodAsync("chance: 0.25"), space, side, (_, _) => "forest");
		var clumped = Standing(await WoodAsync("clump: { size: 5, chance: 0.25 }"), space, side, (_, _) => "forest");

		await Assert.That(clumped.Count).IsBetween(spread.Count / 2, spread.Count * 2).Because("both cover about a quarter of the land");
		await Assert.That(Neighbours(clumped)).IsGreaterThan(2 * Neighbours(spread));

		// How many others are within a tile and a half of each, on average.
		static double Neighbours(List<TileThing> things) =>
			things.Average(one => (double)things.Count(other => other != one && Math.Abs(other.X - one.X) <= 24 && Math.Abs(other.Y - one.Y) <= 24));
	}

	[Test]
	public async Task TreesOfOneKindStandNearEachOther()
	{
		const int side = 960;
		var mixed = Standing(await WoodAsync("chance: 1"), MapSpaces.Square, side, (_, _) => "forest");
		var kinds = Standing(await WoodAsync("kinds: 2"), MapSpaces.Square, side, (_, _) => "forest");

		await Assert.That(Alike(mixed)).IsBetween(0.4, 0.6);
		await Assert.That(Alike(kinds)).IsGreaterThan(0.7);
		await Assert.That(kinds.Select(tree => tree.Variant).Distinct().Count()).IsEqualTo(2);

		// The share of trees that are the same as the one to the right.
		static double Alike(List<TileThing> things)
		{
			var at = things.ToDictionary(thing => (thing.X, thing.Y), thing => thing.Variant);
			var pairs = at.Where(thing => at.ContainsKey((thing.Key.X + 16, thing.Key.Y))).ToList();
			return (double)pairs.Count(thing => at[(thing.Key.X + 16, thing.Key.Y)] == thing.Value) / pairs.Count;
		}
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task FlowersMeetAtTheEdgeOfAPictureWithoutASeam(string space)
	{
		var (pixel, smooth) = (await TileMapFixture.CompiledAsync(TileMapFixture.FloweringSet("count: 12")),
			await TileMapFixture.SmoothAsync(grass: ", scatter: [ { file: s/blooms.png, variants: 2, count: 12 } ]"));
		foreach (var set in new[] { pixel, smooth, smooth.At(16) })
		{
			const int side = 192;
			var whole = Draw(set, space, -side, 0, 2 * side, side, 7);
			var right = Draw(set, space, 0, 0, side, side, 7);

			var differs = 0;
			for (var y = 0; y < side; y++)
				for (var x = 0; x < side; x++)
					if (set.Smooth ? Painted(whole, x + side, y) != Painted(right, x, y) : At(whole, 2 * side, side, 0, x + side, y) != At(right, side, side, 0, x, y)) differs++;

			await Assert.That(differs).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments("t/blooms.png")]
	[Arguments("t/tall.png")]
	public async Task FlowersLieOnTheirGroundAndNotOnARoadOrWater(string picture)
	{
		const int side = 320;
		static string Land(int x, int y) => y == -5 ? "road" : x < 5 || y == -2 ? "water" : "grass";
		var bare = await TileMapFixture.CompiledAsync(TileMapFixture.FloweringSet().Replace(", count: 6", ", count: 1, chance: 0"));
		var full = await TileMapFixture.CompiledAsync(TileMapFixture.FloweringSet("count: 16").Replace("t/blooms.png", picture));
		var before = Shown(bare, Draw(bare, MapSpaces.Square, 0, 0, side, side, 7, Land), side, side).ToList();
		var after = Shown(full, Draw(full, MapSpaces.Square, 0, 0, side, side, 7, Land), side, side).ToList();

		var flowers = Enumerable.Range(0, side * side).Where(at => after[at] is TileMapFixture.Daisy or TileMapFixture.Poppy).ToList();

		await Assert.That(before.Any(colour => colour is TileMapFixture.Daisy or TileMapFixture.Poppy)).IsFalse();
		await Assert.That(flowers.Count).IsGreaterThan(1000);
		await Assert.That(flowers.Count(at => before[at] is TileMapFixture.Water or 0x3050B0 or TileMapFixture.Deep)).IsEqualTo(0);
		await Assert.That(flowers.Count(at => before[at] == TileMapFixture.Road)).IsEqualTo(0);
	}

	[Test]
	[Arguments("", true)]
	[Arguments("scatter: []", false)]
	public async Task AGroundHasTheFlowersOfTheGroundItIsOnUnlessItSaysOtherwise(string own, bool flowers)
	{
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.FloweringSet().Replace("types: [village]", own == "" ? "types: [village]" : $"types: [village]\n        {own}"));

		var shown = Shown(set, Draw(set, MapSpaces.Square, 0, 0, 192, 192, 7, (_, _) => "village"), 192, 192).ToHashSet();

		await Assert.That(shown.Contains(TileMapFixture.Daisy) || shown.Contains(TileMapFixture.Poppy)).IsEqualTo(flowers);
	}

	[Test]
	public async Task FlowersFillThePictureTheyAreChosenBy()
	{
		const int side = 96;
		var set = await TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("    ways:", "      - { id: meadow, types: [meadow], on: grass, scatter: [ { file: t/blooms.png, variants: 2, count: 12 } ] }\n    ways:"));

		var (grid, left, top, wide) = TileSample.Ground(set, set.Code("meadow"), side);
		var shown = Shown(set, TileDrawing.Draw(set, TileLattice.Square(set.Side), grid, 0, left, top, wide, wide), wide, wide).ToList();

		var quarters = shown.Index().Where(pixel => pixel.Item is TileMapFixture.Daisy or TileMapFixture.Poppy)
			.Select(pixel => (pixel.Index % wide / (wide / 2), pixel.Index / wide / (wide / 2))).ToHashSet();
		await Assert.That(quarters.Count).IsEqualTo(4);
	}

	[Test]
	public async Task APatchEndsWithinATileRatherThanAlongIt()
	{
		const int side = 320, tile = 16;
		var set = await TileMapFixture.CompiledAsync();
		var shown = Shown(set, Draw(set, MapSpaces.Square, -tile / 2, -tile / 2, side, side, 7, (_, _) => "grass"), side, side).ToList();

		// A tile all in a patch has 16 flowers.
		var flowers = Enumerable.Range(0, side * side).Where(at => shown[at] == TileMapFixture.Flower).CountBy(at => (at % side / tile, at / side / tile)).Select(entry => entry.Value).ToList();

		await Assert.That(flowers).Contains(16);
		await Assert.That(flowers.Count(count => count is > 2 and < 14)).IsGreaterThan(5);
	}

	[Test]
	public async Task ARingLeavesItsMiddleOpenAndIsOfOneKind()
	{
		const int side = 64;
		var pictures = TileMapFixture.Pictures();
		pictures["t/blooms.png"] = TileMapFixture.Png(2, 1, (x, _) => x == 0 ? TileMapFixture.Daisy : TileMapFixture.Poppy);
		var yaml = TileMapFixture.Manifest(sets: TileMapFixture.FloweringSet("count: 12, ring: true").Replace("    ways:", "      - { id: lawn, types: [lawn], on: grass, scatter: [] }\n    ways:"));
		var set = TileSet.Compile((await TileMapFixture.LoadedAsync(yaml, pictures)).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();
		for (var seed = 0; seed < 20; seed++)
		{
			var shown = Shown(set, Draw(set, MapSpaces.Square, -24, -24, side, side, seed, (x, y) => (x, y) == (0, 0) ? "grass" : "lawn"), side, side).ToList();
			var caps = Enumerable.Range(0, side * side).Where(at => shown[at] is TileMapFixture.Daisy or TileMapFixture.Poppy).ToList();

			await Assert.That(caps.Select(at => shown[at]).Distinct().Count()).IsEqualTo(1);
			var (midX, midY) = (caps.Average(at => at % side), caps.Average(at => at / side));
			await Assert.That(caps.Min(at => Math.Sqrt(Math.Pow(at % side - midX, 2) + Math.Pow(at / side - midY, 2)))).IsGreaterThan(2.5);
		}
	}

	[Test]
	[Arguments("", 4, 5, true)]
	[Arguments("", 4, 6, false)]
	[Arguments("", 5, 5, false)]
	[Arguments(", landmark: true", 10, 18, true)]
	[Arguments(", landmark: true", 10, 19, false)]
	[Arguments(", landmark: true", 11, 18, false)]
	public async Task ALandmarkMayBeLargerThanOtherPictures(string landmark, int wide, int high, bool fits)
	{
		var pictures = TileMapFixture.Pictures();
		pictures["t/house.png"] = TileMapFixture.Png(16 * wide, 16 * high, (_, _) => TileMapFixture.House);
		var yaml = TileMapFixture.Manifest(sets: TileMapFixture.Set("land", "Land").Replace("house.png, light: [[0, -4, 24]] }", $"house.png{landmark} }}"));
		var result = TileSet.Compile((await TileMapFixture.LoadedAsync(yaml, pictures)).PackagedTileMaps.Single(), new TilePictureCodec());

		if (fits) await Assert.That(result.Expect<TileSet>().Tallest).IsEqualTo(16 * high);
		else await Assert.That(result.Expect<Error<string>>().Value).Contains(landmark == "" ? "t/house.png: each picture may be at most 64 by 80 pixels." : "t/house.png: each picture may be at most 160 by 288 pixels.");
	}

	[Test]
	public async Task APictureThatLiesOnTheGroundIsAtMostOneTile()
	{
		var pictures = TileMapFixture.Pictures();
		pictures["t/blooms.png"] = TileMapFixture.Png(40, 8, (_, _) => TileMapFixture.Daisy);
		var manifest = await TileMapFixture.LoadedAsync(TileMapFixture.Manifest(sets: TileMapFixture.FloweringSet()), pictures);

		var error = TileSet.Compile(manifest.PackagedTileMaps.Single(), new TilePictureCodec()).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("t/blooms.png: each picture may be at most one tile, 16 by 16 pixels.");
	}

	[Test]
	[Arguments(MapSpaces.Square, new[] { 3, 3, 4, 3, 3, 4, 4, 4 }, 1)]
	[Arguments(MapSpaces.Square, new[] { 2, 2, 3, 2, 2, 3, 3, 3 }, 1)]
	[Arguments(MapSpaces.Square, new[] { 3, 3, 4, 3, 3, 4 }, 0)]
	[Arguments(MapSpaces.Square, new[] { 3, 3, 4, 3, 5, 3, 3, 4, 4, 4, 5, 4 }, 0)]
	[Arguments(MapSpaces.Hex, new[] { 3, 3 }, 0)]
	public async Task ALandmarkStandsOnOneWholeGroup(string space, int[] places, int landmarks)
	{
		var set = await TileMapFixture.LandmarkAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = TileGrid.Around(set, lattice, 0, -160, 160, 160);
		Array.Fill(grid.Codes, (short)set.Code("grass"));
		foreach (var place in places.Chunk(2)) grid[place[0], place[1]] = set.Code("village");

		await Assert.That(TileDrawing.Things(set, lattice, grid, 0, 0, -160, 160, 160).Count()).IsEqualTo(landmarks);
	}

	[Test]
	[Arguments(MapSpaces.Square, new[] { 3, 3, 4, 3, 3, 4, 4, 4 })]
	[Arguments(MapSpaces.Hex, new[] { 3, 3, 4, 3, 3, 4 })]
	public async Task EveryPlaceOfALandmarkHasTheBoxOfItsOnePicture(string space, int[] places)
	{
		var set = await TileMapFixture.LandmarkAsync();
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = TileGrid.Around(set, lattice, 0, -160, 160, 160);
		Array.Fill(grid.Codes, (short)set.Code("grass"));
		foreach (var place in places.Chunk(2)) grid[place[0], place[1]] = set.Code("village");
		var house = TileDrawing.Things(set, lattice, grid, 0, 0, -160, 160, 160).Single();
		var cover = set.Covers.Single(cover => cover.Spec.Landmark);

		foreach (var place in places.Chunk(2))
		{
			await Assert.That(TileDrawing.StandingAt(set, lattice, grid, 0, place[0], place[1]))
				.IsEqualTo((house.X - cover.Width / 2, house.Y - cover.Height, cover.Width, cover.Height));
		}

		await Assert.That(TileDrawing.StandingAt(set, lattice, grid, 0, 6, 6)).IsNull().Because("nothing stands on the grass there");
	}

	private static Task<TileSet> WithRangesAsync() => TileMapFixture.CompiledAsync(TileMapFixture.Set("land", "Land").Replace("tiles: t/rock.png }",
		"tiles: t/rock.png, cover: [ { file: t/house.png, group: true, stray: 6 }, { file: t/trees.png, variants: 2, frames: 2, between: true } ] }"));

	[Test]
	public async Task GroupsSideBySideDoNotStandInOneBand()
	{
		var set = await WithRangesAsync();
		var lattice = TileLattice.For(MapSpaces.Square, set.Side)!;
		var grid = TileGrid.Around(set, lattice, 0, 0, 256, 256);
		Array.Fill(grid.Codes, (short)set.Code("mountain"));
		var big = set.Sheet.Number(set.Covers.First(cover => cover.Spec.Group));

		// One group follows another every 32 pixels down. Where a column's stand in that is an angle, and its neighbours' is the opposite one.
		var columns = TileDrawing.Things(set, lattice, grid, 3, 0, 0, 256, 256).Where(thing => thing.Cut == big)
			.GroupBy(thing => (int)Math.Round((thing.X - 16) / 32.0)).OrderBy(column => column.Key)
			.Select(column => (Across: column.Average(thing => Math.Cos(thing.Y * Math.PI / 16)), Down: column.Average(thing => Math.Sin(thing.Y * Math.PI / 16)))).ToList();

		await Assert.That(columns.Count).IsGreaterThan(6);
		await Assert.That(columns.Zip(columns.Skip(1)).All(pair => pair.First.Across * pair.Second.Across + pair.First.Down * pair.Second.Down < 0)).IsTrue();
	}

	[Test]
	public async Task MountainsMeetAtTheEdgeOfAPictureWithoutASeam()
	{
		var set = await WithRangesAsync();
		const int half = 160;
		static string Range(int x, int y) => (x * 7 + y * 3) % 23 == 0 ? "grass" : "mountain";
		var whole = Draw(set, MapSpaces.Square, 0, 0, 2 * half, half, 7, Range);
		var parts = new[] { Draw(set, MapSpaces.Square, 0, 0, half, half, 7, Range), Draw(set, MapSpaces.Square, half, 0, half, half, 7, Range) };

		var differs = Enumerable.Range(0, 2 * half * half).Count(at => At(parts[at % (2 * half) / half], half, half, 0, at % half, at / (2 * half)) != At(whole, 2 * half, half, 0, at % (2 * half), at / (2 * half)));
		await Assert.That(differs).IsEqualTo(0);
	}

	[Test]
	public async Task ASoftPictureMeltsTowardItsFoot()
	{
		var (hard, soft) = (await TileMapFixture.SmoothAsync(), await TileMapFixture.SmoothAsync("soft: 100,"));
		var (before, after) = (hard.Sheet.Draw(true), soft.Sheet.Draw(true));
		int Solid(TilePicture sheet, int y) => Enumerable.Range(0, 24).Sum(x => (int)(Painted(sheet, sheet.Width / 2 + x, y).Colour & 255));

		await Assert.That(Solid(after, 0)).IsEqualTo(Solid(before, 0));
		await Assert.That(Solid(after, 12)).IsLessThan(Solid(after, 2));
		await Assert.That(Solid(after, 21)).IsLessThan(Solid(after, 12));
	}

	private static async Task<TileSet> WithHouseAsync(string keys, byte[]? depth = null, byte[]? house = null)
	{
		var pictures = TileMapFixture.Pictures();
		if (depth is not null) pictures["t/house-depth.png"] = depth;
		if (house is not null) pictures["t/house.png"] = house;
		var yaml = TileMapFixture.Manifest(sets: TileMapFixture.Set("land", "Land").Replace("t/house.png, light: [[0, -4, 24]]", $"t/house.png, {keys}"));
		return TileSet.Compile((await TileMapFixture.LoadedAsync(yaml, pictures)).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();
	}

	[Test]
	[Arguments("shadow: cast")]
	[Arguments("shadow: cast, depth: 0.375")]
	public async Task AShadowStartsWhereTheObjectTouchesTheGround(string shadow)
	{
		static string? Village(int x, int y) => (x, y) == (0, 0) ? "village" : "mountain";
		var (plain, set) = (await WithHouseAsync("chance: 1"), await WithHouseAsync(shadow));
		var without = Shown(plain, Draw(plain, MapSpaces.Square, -32, -32, 64, 64, land: Village), 64, 64).ToList();
		var with = Shown(set, Draw(set, MapSpaces.Square, -32, -32, 64, 64, land: Village), 64, 64).ToList();
		var house = Enumerable.Range(0, 64 * 64).Where(at => without[at] is TileMapFixture.House).ToList();
		var foot = house.Max(at => at / 64);

		var shaded = Enumerable.Range(0, 64 * 64).Where(at => with[at] != without[at]).ToList();

		await Assert.That(shaded).IsNotEmpty();
		await Assert.That(shaded.Max(at => at / 64) <= foot).IsTrue().Because("a shadow below the bottom of the house makes the house look as if it hovers");
		await Assert.That(shaded.Any(at => at % 64 > house.Max(one => one % 64))).IsTrue().Because("the light comes from the left");
	}

	[Test]
	public async Task AFloatingObjectHasARoundShadowBelowItOnTheFlatMapAndASlantedShadowInTheOtherViews()
	{
		var plain = await WithHouseAsync("chance: 1");
		var (low, high) = (await WithHouseAsync("float: 0.5, depth: 0.375"), await WithHouseAsync("float: 2, depth: 0.375"));

		var (below, belowHigh) = (Shade(low, apart: false), Shade(high, apart: false));
		var (off, offHigh) = (Shade(low, apart: true), Shade(high, apart: true));

		// The middle of the house's place is 32 pixels from the left here.
		await Assert.That(below.Average(at => at % 80)).IsBetween(30, 33).Because("the shadow is directly below the house");
		await Assert.That(belowHigh.Average(at => at % 80)).IsBetween(30, 33);
		await Assert.That(off.Average(at => at % 80)).IsGreaterThan(below.Average(at => at % 80) + 2).Because("the light comes from the left");
		await Assert.That(offHigh.Average(at => at % 80)).IsGreaterThan(off.Average(at => at % 80) + 5);
		await Assert.That(offHigh.Average(at => at / 80)).IsLessThan(off.Average(at => at / 80) - 3);

		int[] Shade(TileSet set, bool apart)
		{
			static string? Village(int x, int y) => (x, y) == (0, 0) ? "village" : "mountain";
			var (without, with) = (Ground(plain), Ground(set));
			return [.. Enumerable.Range(0, 80 * 80).Where(at => with[at] != without[at])];

			List<uint> Ground(TileSet drawn) => [.. Shown(drawn, Draw(drawn, MapSpaces.Square, -32, -48, 80, 80, land: Village, apart: apart), 80, 80)];
		}
	}

	[Test]
	public async Task APictureWithADepthIsCutIntoSlicesThatEachStandOnTheGround()
	{
		var (flat, set) = (await WithHouseAsync("chance: 1"), await WithHouseAsync("depth: 0.375"));

		var slices = Slices(set);

		await Assert.That(flat.Sheet.Cuts.Any(cut => cut.Slices is not null)).IsFalse();
		await Assert.That(slices.Select(slice => slice.Back).ToArray()).IsEquivalentTo([0, 1, 2, 3, 4, 5, 6], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(slices.Select(slice => slice.Up).Distinct().Count()).IsEqualTo(1).Because("every slice starts at the ground, or the land would show through the house");
		await Assert.That(slices.Select(slice => slice.Height).Distinct().Count()).IsEqualTo(1).Because("the roof is flat, so its slices have the same height");
		await Assert.That(Slices(set.At(8)).Max(slice => slice.Back)).IsEqualTo(6).Because("tiles are drawn at 16 pixels or more, so the depth stops shrinking there");
	}

	[Test]
	public async Task ASheetOfManyLargePicturesStaysWithinTheSizeThatGraphicsCardsCanLoad()
	{
		var house = (await WithHouseAsync("chance: 1")).Covers.First();
		var covers = Enumerable.Range(0, 60).Select(_ => house with { Picture = new TileSet.Art(480, 480, new int[480 * 480]) });

		var sheet = new TileSheet(covers, 32, pixel => pixel);

		await Assert.That(sheet.Cuts.Count).IsEqualTo(60);
		await Assert.That(sheet.Height).IsLessThanOrEqualTo(4096).Because("at 2048 pixels wide it would be 7200 high");
		await Assert.That(sheet.Cuts.Max(cut => cut.Left + 480)).IsLessThanOrEqualTo(4096);
	}

	/// <summary>The solid shape of the only picture in the set that has a depth; null when it is slices.</summary>
	private static MapSolidCutDto? Solid(TileSet set) => set.Sheet.Cuts.Single(cut => cut.Slices is not null).Solid?.Single();

	[Test]
	public async Task ABuildingWithADepthIsASolidShapeWhenItsSetSaysSo()
	{
		var set = await WithHouseAsync("solid: true, depth: 0.375");

		var solid = Solid(set)!;

		await Assert.That(set.Sheet.Cuts.Single(cut => cut.Solid is not null).Slices!.Single()).IsEmpty().Because("it is one or the other");
		await Assert.That(solid.Surfaces).IsEquivalentTo([0, 14, 0, 8, 0, 0, 0, 14, 8, 14, 0, 6], TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("the front wall is eight rows high, and the roof goes six rows back");
		await Assert.That(solid.Ends).IsEquivalentTo([0, 14, 6, 0], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("the roof is flat, so the back is a wall");
		await Assert.That((solid.Side[2], solid.Rear[2], solid.Tall)).IsEqualTo((6, 14, 8));
	}

	[Test]
	public async Task ARoofThatSlopesUpEndsInARidge()
	{
		// Five rows of wall, and nine of roof that go one pixel back for every two of them.
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (_, y) => (uint)(y > 8 ? 0 : (9 - y) / 2) * 0x010101));

		await Assert.That(Solid(set)!.Ends).IsEquivalentTo([0, 14, 4, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ARoofThatSlopesToAllFourSidesEndsInARidgeInTheMiddleOfTheHouse()
	{
		// The four columns at each end show how deep the house is: eight pixels. Those between them slope up to its middle.
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png",
			TileMapFixture.Png(14, 14, (x, y) => (uint)(y > 8 ? 0 : x is < 4 or > 9 ? Math.Min(8, 9 - y) : (9 - y) / 2) * 0x010101));

		await Assert.That(Solid(set)!.Ends).IsEquivalentTo([0, 14, 4, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AKeepBehindTwoTowersEndsWhereTheKeepDoes()
	{
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png",
			TileMapFixture.Png(14, 14, (x, y) => (uint)Math.Max(0, (x is < 4 or > 9 ? 3 : 9) - y) * 0x010101));

		await Assert.That(Solid(set)!.Ends).IsEquivalentTo([0, 14, 9, 0], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("the towers are three pixels deep and the keep nine");
	}

	[Test]
	public async Task TheOutlineAtTheTopOfARoofDoesNotMakeTheHouseDeeper()
	{
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (_, y) => (uint)(y > 8 ? 0 : y is 0 ? 12 : (9 - y) / 2) * 0x010101));

		await Assert.That(Solid(set)!.Ends).IsEquivalentTo([0, 14, 4, 1], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task SomethingAboveARoofWithAGapUnderItKeepsItsOwnDepth()
	{
		static bool IsThere(int x, int y) => y > 2 || y is 0 && x is 5;
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (x, y) => (uint)(!IsThere(x, y) || y > 8 ? 0 : y is 0 ? 12 : (9 - y) / 2) * 0x010101),
			TileMapFixture.Png(14, 14, (x, y) => IsThere(x, y) ? TileMapFixture.House : null));

		await Assert.That(Solid(set)!.Surfaces.Chunk(6).Single(surface => surface[2] is 13)).IsEquivalentTo([5, 1, 13, 14, 12, 12], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	[Arguments(1, 0)]
	[Arguments(2, 1)]
	public async Task ARoundTableEndsWhereItsTopDoesAndARoundTowerIsAsDeepBehindItsMiddle(int rows, int behind)
	{
		// Its front curves back to both sides. The top of a table goes back a pixel with every row, and the roof of a tower one with every two.
		static int Front(int x) => Math.Abs(2 * x - 13) / 2;
		static int Foot(int x) => 13 - Front(x);
		var deepest = 13 / rows;
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (x, y) => (uint)Math.Min(deepest, Front(x) + Math.Max(0, Foot(x) - y) / rows) * 0x010101),
			TileMapFixture.Png(14, 14, (x, y) => y <= Foot(x) ? TileMapFixture.House : null));

		await Assert.That(Solid(set)!.Ends.Chunk(4).Single()[3]).IsEqualTo(behind);
	}

	[Test]
	[Arguments(1, false)]
	[Arguments(4, true)]
	public async Task WhatStandsFarAboveARoofIsAChimneyAndItsRoundedEdgeIsNot(int rows, bool chimney)
	{
		var set = await WithHouseAsync("roof: 0.25", house: TileMapFixture.Png(14, 14, (x, y) => y >= rows || x is > 4 and < 9 ? TileMapFixture.House : null));

		await Assert.That(set.Sheet.Cuts.Single(cut => cut.Roof is not null).Roof!.Chimney is not null).IsEqualTo(chimney);
	}

	[Test]
	[Arguments("depth: 0.375")]
	[Arguments("solid: true, soft: 6, depth: 0.375")]
	[Arguments("solid: true, float: 1, depth: 0.375")]
	public async Task APictureThatIsNotToBeSolidIsDrawnInSlices(string keys)
	{
		var set = await WithHouseAsync(keys);

		await Assert.That(Solid(set)).IsNull();
		await Assert.That(Slices(set)).IsNotEmpty();
	}

	[Test]
	public async Task AHouseThatStandsAtAnAngleIsDrawnInSlices()
	{
		// Its corner is in front, and both walls go back from there.
		var set = await WithHouseAsync("solid: true, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (x, _) => (uint)Math.Abs(x - 7) * 0x010101));

		await Assert.That(Solid(set)).IsNull();
		await Assert.That(Slices(set)).IsNotEmpty();
	}

	[Test]
	[Arguments("", true)]
	[Arguments(", solid: false", false)]
	public async Task ASetSaysForAllItsPicturesWhetherTheyAreSolid(string own, bool solid)
	{
		var yaml = TileMapFixture.Manifest(sets: TileMapFixture.Set("land", "Land").Replace("t/house.png, light: [[0, -4, 24]]", $"t/house.png, depth: 0.375{own}").Replace("\n    ground:", "\n    solid: true\n    ground:"));
		var set = TileSet.Compile((await TileMapFixture.LoadedAsync(yaml, TileMapFixture.Pictures())).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();

		await Assert.That(Solid(set) is not null).IsEqualTo(solid);
	}

	[Test]
	public async Task ADoorOnAWallIsNotSolidInASetWhoseFurnitureIs()
	{
		var yaml = TileMapFixture.HouseSet(4).Replace("t/door.png }", "t/door.png, depth: 0.375 }").Replace("t/bed.png }", "t/bed.png, depth: 0.375 }").Replace("\n    ground:", "\n    solid: true\n    ground:");
		var set = await TileMapFixture.CompiledAsync(yaml, [.. TileMapFixture.HousePictures().Select(picture => (picture.Key, picture.Value))]);

		await Assert.That(Cut("bed").Solid).IsNotNull();
		await Assert.That(Cut("door").Solid).IsNull().Because("a solid door would be inside the wall");
		await Assert.That(Cut("door").Slices!.Single()).IsNotEmpty();

		MapCutDto Cut(string picture) => set.Sheet.Cuts[set.Covers.ToList().FindIndex(cover => TileSet.PictureOf(cover) == picture)];
	}

	[Test]
	public async Task ADepthPictureGivesTheDepthOfEachPixel()
	{
		// The left half is a wall at the front. The right half is a wall nine pixels back.
		var set = await WithHouseAsync("depth: t/house-depth.png", TileMapFixture.Png(14, 14, (x, _) => x < 7 ? 0u : 0x090909));

		var slices = Slices(set);

		await Assert.That(slices.Select(slice => slice.Back).ToArray()).IsEquivalentTo([0, 9]);
		await Assert.That(slices.Select(slice => slice.Width).Distinct().Count()).IsEqualTo(1);
		await Assert.That(slices[1].From - slices[0].From).IsEqualTo(7);
	}

	[Test]
	public async Task ADepthPictureThatStartsTooFarBackStillPutsTheFootOnTheGround()
	{
		// An upright wall under a flat roof, right in the first picture and six pixels too far back in the second.
		static byte[] Depth(uint start) => TileMapFixture.Png(14, 14, (_, y) => (start + (uint)Math.Max(0, 4 - y)) * 0x010101);
		var (right, sunk) = (await WithHouseAsync("depth: t/house-depth.png", Depth(0)), await WithHouseAsync("depth: t/house-depth.png", Depth(6)));

		await Assert.That(sunk.Covers.Single(cover => cover.Back is not null).Back!.Pixels).IsEquivalentTo(right.Covers.Single(cover => cover.Back is not null).Back!.Pixels, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AnObjectThatBobsMovesForwardByTheSameInEveryFrame()
	{
		// Two frames of a boat whose lowest row is at the bottom in the first and one row higher in the second, five pixels too far back.
		var set = await WithHouseAsync("frames: 2, depth: t/house-depth.png", TileMapFixture.Png(14, 28, (_, _) => 0x050505),
			TileMapFixture.Png(14, 28, (_, y) => y is > 3 and < 14 or > 16 and < 27 ? TileMapFixture.House : null));

		var back = set.Covers.Single(cover => cover.Back is not null).Back!;

		await Assert.That(back.At(3, 13)).IsEqualTo(1);
		await Assert.That(back.At(3, 26)).IsEqualTo(1);
		await Assert.That(back.At(3, 27)).IsEqualTo(0);
	}

	[Test]
	[Arguments(5, 8)]
	[Arguments(0, 13)]
	public async Task TheSidesUnderAWideTopAreAsDeepAsWhatHoldsItUp(int first, int last)
	{
		// Four rows of flat roof, one pixel further back each, over two rows of its front and eight of a stem or a wall in the middle of its depth.
		bool Filled(int x, int y) => y < 6 || (x >= first && x <= last);
		var set = await WithHouseAsync("depth: t/house-depth.png",
			TileMapFixture.Png(14, 14, (_, y) => (uint)(y < 4 ? 2 * (3 - y) : first == 0 || y < 6 ? 0 : 3) * 0x010101), TileMapFixture.Png(14, 14, (x, y) => Filled(x, y) ? TileMapFixture.House : null));

		var back = Slices(set).MaxBy(slice => slice.Back)!;

		await Assert.That(back.Height > 6 + 2 * Around).IsEqualTo(first == 0).Because("a wall under the whole roof goes down to the ground at the back, and a stem is not that deep");
	}

	[Test]
	public async Task TwoGroundsWithTheSamePictureShareItOnTheSheetUnlessItsLightDiffers()
	{
		var pictures = TileMapFixture.Pictures();
		pictures["t/house-depth.png"] = TileMapFixture.Png(14, 14, (x, _) => x < 7 ? 0u : 0x090909);
		const string House = "file: t/house.png, depth: t/house-depth.png";
		string[] covers = [$"{{ {House} }}", $"{{ {House}, chance: 0.5, stray: 2 }}", $"{{ {House}, light: [[0, -4, 24]] }}"];
		var yaml = TileMapFixture.Manifest(sets: TileMapFixture.Set("land", "Land").Replace("{ file: t/house.png, light: [[0, -4, 24]] }", string.Join("\n          - ", covers)));
		var set = TileSet.Compile((await TileMapFixture.LoadedAsync(yaml, pictures)).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();

		var at = set.Sheet.Cuts.Where(cut => cut.Slices is not null).Select(cut => string.Join(' ', cut.Slices!.Single())).ToList();

		await Assert.That(at.Count).IsEqualTo(3);
		await Assert.That(at[1]).IsEqualTo(at[0]);
		await Assert.That(at[2]).IsNotEqualTo(at[0]).Because("the light of a lamp is part of the picture on the sheet");
	}

	[Test]
	public async Task AFloatingIslandHasGroundBehindItsHousesAndItsLowestPixelAboveItsPlace()
	{
		// An island with flat ground, each row one pixel further back, a post in front of the middle, and a point of rock below, five pixels back.
		var set = await WithHouseAsync("float: 1, depth: t/house-depth.png",
			TileMapFixture.Png(14, 14, (x, y) => (uint)(y > 9 ? 5 : x is > 5 and < 8 ? 0 : 9 - y) * 0x010101));

		var slices = Slices(set);

		await Assert.That(slices.Select(slice => slice.Back).Min()).IsEqualTo(-5);
		await Assert.That(slices.Select(slice => slice.Back).Max()).IsEqualTo(4);
		await Assert.That(slices.Single(slice => slice.Back == 0).Up).IsEqualTo(16 - Around).Because("the lowest pixel is one tile above the ground");
		await Assert.That(slices.Where(slice => slice.Back > 0).Select(slice => slice.Width).Distinct()).IsEquivalentTo([14 + 2 * Around]).Because("the ground is filled in behind the post");
		await Assert.That(slices.Where(slice => slice.Back > 2).Max(slice => slice.Height)).IsLessThanOrEqualTo(3 + 2 * Around).Because("a floating object has no walls down to the ground");
	}

	[Test]
	public async Task ADepthWhosePixelsWereAllSoftenedAwayHasNoSlice()
	{
		// The bottom row is nine pixels back and `soft` removes all of it.
		var set = await WithHouseAsync("soft: 6, depth: t/house-depth.png", TileMapFixture.Png(14, 14, (_, y) => y == 13 ? 0x090909 : 0u));

		var slices = Slices(set);

		await Assert.That(slices.Select(slice => slice.Back)).IsEquivalentTo([0]);
		await Assert.That(slices.Single().Width).IsBetween(1, 14 + 2 * Around);
	}

	[Test]
	public async Task EachVariantOfAPictureHasItsOwnFirstAndLastColumn()
	{
		// Two pictures side by side, seven pixels wide each: the first is filled on its left, the second on its right.
		var set = await WithHouseAsync("variants: 2, float: 1", house: TileMapFixture.Png(14, 14, (x, _) => x < 3 || x > 10 ? TileMapFixture.House : null));

		var cover = set.Covers.Single(one => one.Spec.File == "t/house.png");

		await Assert.That(cover.Columns(0)).IsEqualTo((0, 2));
		await Assert.That(cover.Columns(1)).IsEqualTo((4, 6));
	}

	[Test]
	public async Task AFloatingObjectWithAnEmptyPictureHasNoShadow()
	{
		// The first variant is empty. The second one is filled.
		var set = await WithHouseAsync("variants: 2, float: 1", house: TileMapFixture.Png(14, 14, (x, _) => x < 7 ? null : TileMapFixture.House));

		var cover = set.Covers.Single(one => one.Spec.File == "t/house.png");
		var (first, last) = cover.Columns(0);

		await Assert.That(last).IsLessThan(first).Because("an empty picture has no first and last column to draw a shadow between");
	}

	/// <summary>The number of empty pixels on each side of a slice.</summary>
	private const int Around = 2;

	[Test]
	public async Task ADepthPictureOfAnotherSizeIsRefused()
	{
		var error = await Assert.ThrowsAsync<Exception>(async () => await WithHouseAsync("depth: t/house-depth.png", TileMapFixture.Png(14, 12, (_, _) => 0u)));

		await Assert.That(error!.Message).Contains("t/house-depth.png is 14 by 12 pixels, but t/house.png is 14 by 14.");
	}

	/// <summary>The slices of the only picture in the set that has a depth.</summary>
	private static List<(int Width, int Height, int From, int Up, int Back)> Slices(TileSet set) =>
		[.. set.Sheet.Cuts.Single(cut => cut.Slices is not null).Slices!.Single().Chunk(7).Select(slice => (slice[2], slice[3], slice[4], slice[5], slice[6]))];

	[Test]
	public async Task PicturesOfTheWrongShapeAreNamed()
	{
		var pictures = TileMapFixture.Pictures();
		pictures["t/rock.png"] = TileMapFixture.Png(20, 16, (_, _) => TileMapFixture.Rock);
		pictures["t/road.png"] = TileMapFixture.Png(16, 16, (x, _) => x == 0 ? null : TileMapFixture.Road);
		var spec = (await TileMapFixture.LoadedAsync(pictures: pictures)).PackagedTileMaps.Single();

		var error = TileSet.Compile(spec, new TilePictureCodec()).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("t/rock.png is 20 by 16; it needs a row of 16 by 16 tiles.");
		await Assert.That(error.Value).Contains("t/road.png has see-through pixels; ground has none.");
	}
}
