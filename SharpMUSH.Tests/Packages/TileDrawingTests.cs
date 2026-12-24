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

	private static TilePicture Draw(TileSet set, string space, int left, int top, int width, int height, int seed = 0, Func<int, int, string?>? land = null)
	{
		var lattice = TileLattice.For(space, set.Side)!;
		var grid = TileGrid.Around(set, lattice, left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
				if ((land ?? Land)(x, y) is { } type) grid[x, y] = set.Code(type);
		return TileDrawing.Draw(set, lattice, grid, seed, left, top, width, height);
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

		await Assert.That(set.Code("swamp")).IsEqualTo(-1);
		await Assert.That(set.Code("swamp", "forest")).IsEqualTo(set.Code("forest"));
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
	public async Task ARoadRunningPastTheCornerOfASquareSendsNothingIntoIt()
	{
		var set = await TileMapFixture.CompiledAsync();
		// One place of the village is beside the road, which runs on both ways, and the rest are further in.
		static string? Corner(int x, int y) => (x, y) switch { (0, _) => "road", ( > 0 and < 4, 1) or (2 or 3, 2) => "village", _ => "grass" };

		var beside = Shown(set, Draw(set, MapSpaces.Square, 5, -20, 6, 8, land: Corner), 6, 8).ToList();

		await Assert.That(beside).DoesNotContain(TileMapFixture.Road);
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
	public async Task ASoftPictureMeltsTowardItsFoot()
	{
		var (hard, soft) = (await TileMapFixture.SmoothAsync(), await TileMapFixture.SmoothAsync("soft: 100,"));
		var (before, after) = (hard.Sheet.Draw(true), soft.Sheet.Draw(true));
		int Solid(TilePicture sheet, int y) => Enumerable.Range(0, 24).Sum(x => (int)(Painted(sheet, 24 + x, y).Colour & 255));

		await Assert.That(Solid(after, 0)).IsEqualTo(Solid(before, 0));
		await Assert.That(Solid(after, 12)).IsLessThan(Solid(after, 2));
		await Assert.That(Solid(after, 21)).IsLessThan(Solid(after, 12));
	}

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
