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
		var lattice = TileLattice.For(space)!;
		var grid = TileGrid.Around(set, lattice, left, top, width, height);
		for (var y = grid.Bottom; y < grid.Bottom + grid.Height; y++)
			for (var x = grid.Left; x < grid.Left + grid.Width; x++)
				if ((land ?? Land)(x, y) is { } type) grid[x, y] = set.Code(type);
		return TileDrawing.Draw(set, lattice, grid, seed, left, top, width, height);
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
