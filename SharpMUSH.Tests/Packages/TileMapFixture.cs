using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SkiaSharp;

namespace SharpMUSH.Tests.Packages;

/// <summary>A small tile map package with pictures made here, each ground and way in colours of its own so a test can tell them apart.</summary>
internal static class TileMapFixture
{
	public const uint Water = 0x2040A0, Deep = 0x102060, Grass = 0x40A040, Flower = 0xF0E060, Rock = 0x807870, Road = 0xC0A060, Plank = 0x705030,
		Trunk = 0x104010, House = 0xA04030, Window = 0x203050, Bank = 0x604020;

	public static string Manifest(string version = "1.0.0", string format = "\"1.33\"", string? sets = null, string extra = "") => $"""
		format: {format}
		package: small-land
		title: Small land
		version: {version}
		kind: tile_map
		license: CC0-1.0
		{extra}
		tile_maps:
		{sets ?? Set("land", "Land")}
		""";

	public static string Set(string id, string name) => $$"""
		  - id: {{id}}
		    name: {{name}}
		    scale: overworld
		    ground:
		      - { id: water, types: [water, sea], tiles: t/water.png, frames: 2, liquid: true, deep: t/deep.png }
		      - id: grass
		        types: [grass]
		        tiles: t/grass.png
		        bank: t/bank.png
		        patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }
		      - id: forest
		        types: [forest]
		        on: grass
		        cover:
		          - { file: t/trees.png, variants: 2, frames: 2, shadow: cast, stray: 5, chance: 0.8 }
		      - id: village
		        types: [village]
		        on: grass
		        cover:
		          - { file: t/house.png, light: [[0, -4, 24]] }
		      - { id: rock, types: [mountain], tiles: t/rock.png }
		    ways:
		      - { id: road, types: [road], joins: [village], tiles: t/road.png, width: 8 }
		      - { id: bridge, types: [road], over: [water], tiles: t/bridge.png, width: 8 }
		    palettes:
		      - { id: autumn, name: Autumn, colours: t/autumn.png }
		      - { id: night, name: Night, colours: t/windows.png, night: true }
		""";

	/// <summary><see cref="Set"/> with light of its own: mountains that glow, a flame at the house, and birds to put in the air.</summary>
	public static string LitSet => Set("land", "Land")
		.Replace("light: [[0, -4, 24]]", "light: [[0, -4, 24]], flame: { colour: \"#ffa040\", strength: 80, flicker: 50 }")
		.Replace("tiles: t/rock.png }", "tiles: t/rock.png, light: { colour: \"#ff2010\", reach: 1.5 } }")
		+ """

		    sky:
		      - { id: bird, name: Birds, file: t/bird.png, frames: 2, speed: 1.6, height: 2.5 }
		      - { id: snow, name: Snow, file: t/snow.png, variants: 2, motion: fall }
		""";

	/// <summary><see cref="Set"/> with straight edges to its mountains, or edges of <paramref name="worn"/> stones.</summary>
	public static string StraightSet(bool worn) => Set("land", "Land").Replace("tiles: t/rock.png }", $"tiles: t/rock.png, straight: true, worn: {(worn ? "true" : "false")} }}");

	/// <summary><see cref="Set"/> with a category on the village and on the picture of the trees.</summary>
	public static string SortedSet => Set("land", "Land")
		.Replace("types: [village]", "types: [village]\n        category: homes\n        tags: [brick]")
		.Replace("file: t/trees.png,", "file: t/trees.png, category: plants, tags: [tall],");

	/// <summary><see cref="Set"/> with smoke over the house.</summary>
	public static string SmokingSet => Set("land", "Land")
		.Replace("light: [[0, -4, 24]]", "light: [[0, -4, 24]], smoke: { at: [[3, -16]], colour: \"#404040\", strength: 80, size: 0.5, rise: 2 }");

	/// <summary>The petals of the two kinds of flower in <see cref="FloweringSet"/>.</summary>
	public const uint Daisy = 0xF8F8F8, Poppy = 0xE02020;

	/// <summary><see cref="Set"/> with two kinds of flower on the grass, set out as <paramref name="scatter"/> says, and without its patches.</summary>
	public static string FloweringSet(string scatter = "count: 6") => Set("land", "Land")
		.Replace("patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }", $"scatter: [ {{ file: t/blooms.png, variants: 2, kinds: 2, {scatter} }} ]");

	/// <summary>
	/// <see cref="Set"/> with rules for maps of rooms: a town on rock with roads over grass, or with <paramref name="indoors"/> floors of
	/// rock, water for its walls and grass outside.
	/// </summary>
	public static string RoomsSet(bool indoors = false) => Set("land", "Land").Replace("types: [village]", "types: [village]\n        category: homes") + (indoors
		? "\n    rooms: { layout: indoors, room: mountain, exit: mountain, around: [water, grass] }"
		: "\n    rooms: { room: mountain, exit: road, around: [grass, forest], buildings: [village], houses: [house] }");

	/// <summary>The colours of the front wall, the roof and the floor in <see cref="TownSet"/>.</summary>
	public const uint Front = 0xD0C090, Roof = 0x8040A0, Floor = 0xB06A30;

	/// <summary>
	/// <see cref="RoomsSet"/> of a town whose buildings have a front wall and a roof, with <paramref name="more"/> kinds of building after the first, and the set
	/// <c>den</c> that draws the rooms in them. The pictures are those of <see cref="TownPictures"/>.
	/// </summary>
	public static string TownSet(string more = "", string inside = "den") => RoomsSet()
		.Replace("    ways:", """
			      - id: roofs
			        on: rock
			        cover:
			          - { file: t/front.png, variants: 4 }
			          - { file: t/door.png }
			          - { file: t/window.png, variants: 2, light: [[0, -6, 16]] }
			          - { file: t/roof.png, variants: 4 }
			          - { file: t/ridge.png, variants: 3 }
			          - { file: t/chimney.png }
			          - { file: t/behind.png, variants: 3 }
			          - { file: t/back.png, variants: 3 }
			          - { file: t/thatch.png, variants: 3 }
			    ways:
			""".TrimEnd('\n'))
		.Replace("houses: [house] }", $"houses: [house], inside: {inside}, building: [ {{ front: front, door: door, window: window, roof: roof, ridge: ridge, chimney: chimney, behind: behind, back: back }}{more} ] }}")
		+ "\n" + RoomsSet(indoors: true).Replace("id: land", "id: den").Replace("name: Land", "name: Den").Replace("tiles: t/rock.png", "tiles: t/floor.png, cover: [ { file: t/stove.png } ]").Replace("types: [mountain]", "types: [mountain, inside, kitchen, cellar]");

	/// <summary>Pictures of <see cref="TownSet"/>.</summary>
	public static (string File, byte[] Png)[] TownPictures =>
	[
		("t/front.png", Png(64, 20, (_, _) => Front)), ("t/door.png", Png(16, 20, (_, _) => Front)), ("t/window.png", Png(32, 20, (_, _) => Front)),
		("t/floor.png", Png(16, 16, (_, _) => Floor)), ("t/roof.png", Png(64, 16, (_, _) => Roof)), ("t/chimney.png", Png(16, 24, (_, _) => Roof)),
		("t/stove.png", Png(6, 6, (_, _) => Trunk)),
		.. new[] { "ridge", "behind", "back", "thatch" }.Select(name => ($"t/{name}.png", Png(48, 16, (_, _) => Roof))),
	];

	/// <summary>Pictures of <see cref="FloweringSet"/>.</summary>
	public static Dictionary<string, byte[]> FloweringPictures() => new(Pictures()) { ["t/blooms.png"] = Png(6, 3, (x, _) => x < 3 ? Daisy : Poppy), ["t/tall.png"] = Png(6, 16, (x, _) => x < 3 ? Daisy : Poppy) };

	/// <summary>Pictures of <see cref="LitSet"/>.</summary>
	public static Dictionary<string, byte[]> LitPictures() => new(Pictures())
	{
		["t/bird.png"] = Png(12, 16, (_, y) => y < 8 ? 0xF0F0F0u : 0xC0C0C0),
		["t/snow.png"] = Png(6, 3, (_, _) => 0xFFFFFF),
	};

	/// <summary>A smooth set, 32 pixels to a tile: water that moves, grass with a soft edge, and a house with a soft edge and a lamp.</summary>
	public const string SmoothSet = """
		  - id: painted
		    name: Painted
		    scale: overworld
		    style: smooth
		    size: 32
		    light: { clouds: 20 }
		    ground:
		      - { id: water, types: [water], tiles: s/water.png, texture: true, frames: 2, liquid: true }
		      - { id: grass, types: [grass], tiles: s/grass.png, texture: true, soft: 60 }
		      - id: village
		        types: [village]
		        on: grass
		        cover:
		          - { file: s/house.png, light: [[0, -8, 40]] }
		    palettes:
		      - { id: dusk, name: Dusk, grade: { brightness: -40 }, light: { glow: 50 } }
		      - { id: night, name: Night, night: true }
		""";

	/// <summary>A smooth set for the insides of buildings, <paramref name="size"/> pixels to a tile.</summary>
	public static Task<TileSet> InsideAsync(int size) => CompiledAsync($$"""
		  - id: halls
		    name: Halls
		    scale: room
		    style: smooth
		    size: {{size}}
		    ground:
		      - { id: floor, types: [inside], tiles: s/floor.png, texture: true }
		      - { id: wall, types: [wall], tiles: s/floor.png, texture: true }
		    rooms: { layout: indoors, room: inside, exit: inside, around: [wall] }
		""", ("s/floor.png", Png(size, size, (_, _) => Floor)));

	/// <summary>Pictures of <see cref="SmoothSet"/>.</summary>
	public static Dictionary<string, byte[]> SmoothPictures() => new()
	{
		["s/water.png"] = Png(32, 64, (_, y) => y < 32 ? Water : 0x3050B0),
		["s/grass.png"] = Png(64, 64, (x, y) => (x / 8 + y / 8) % 2 == 0 ? Grass : 0x389038),
		["s/blooms.png"] = Png(12, 6, (x, _) => x < 6 ? Daisy : Poppy),
		["s/house.png"] = Png(24, 24, (_, _) => House, (x, y) => x is 0 or 23 ? (byte)0x40 : x is 1 or 22 ? (byte)0xC0 : (byte)0xFF),
	};

	public static async Task<TileSet> SmoothAsync(string house = "", string grass = "") =>
		TileSet.Compile((await LoadedAsync(Manifest(sets: SmoothSet.Replace("file: s/house.png,", $"file: s/house.png, {house}").Replace("soft: 60", $"soft: 60{grass}")), SmoothPictures())).PackagedTileMaps.Single(), new TilePictureCodec()).Expect<TileSet>();

	public static Dictionary<string, byte[]> Pictures() => new()
	{
		["t/water.png"] = Png(16, 32, (x, y) => (x + y) % 7 == 0 ? 0x3050B0 : Water),
		["t/deep.png"] = Png(16, 32, (_, _) => Deep),
		["t/grass.png"] = Png(32, 16, (x, y) => (x * 3 + y) % 11 == 0 ? 0x389038 : Grass),
		["t/bank.png"] = Png(8, 3, (_, _) => Bank),
		["t/flowers.png"] = Png(16, 16, (x, y) => x % 4 == 0 && y % 4 == 0 ? Flower : Grass),
		["t/trees.png"] = Png(32, 40, (x, y) => x % 16 is > 3 and < 12 && y % 20 > 3 ? Trunk : null),
		["t/house.png"] = Png(14, 14, (x, y) => x is > 5 and < 8 && y is > 5 and < 9 ? Window : House),
		["t/rock.png"] = Png(16, 16, (_, _) => Rock),
		["t/road.png"] = Png(16, 16, (_, _) => Road),
		["t/bridge.png"] = Png(16, 16, (_, _) => Plank),
		["t/autumn.png"] = Png(1, 2, (_, y) => y == 0 ? Grass : 0xB08030),
		["t/windows.png"] = Png(1, 2, (_, y) => y == 0 ? Window : 0xFFE080),
	};

	/// <summary>A PNG of the colour <paramref name="at"/> gives each pixel, <c>0xrrggbb</c>, see-through where it gives none, and as solid as <paramref name="alpha"/> says.</summary>
	public static byte[] Png(int width, int height, Func<int, int, uint?> at, Func<int, int, byte>? alpha = null)
	{
		using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
		for (var y = 0; y < height; y++)
			for (var x = 0; x < width; x++)
				bitmap.SetPixel(x, y, at(x, y) is { } colour ? new SKColor((uint)(alpha?.Invoke(x, y) ?? 0xFF) << 24 | colour) : SKColors.Empty);
		using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return data.ToArray();
	}

	public static PackageManifestResult<ParsedPackageManifest> Parse(string yaml) => new PackageManifestService().ParseManifest(yaml);

	public static async Task<PackageManifest> LoadedAsync(string? yaml = null, Dictionary<string, byte[]>? pictures = null) =>
		(await PackageThemeFiles.LoadAsync(Parse(yaml ?? Manifest()).Expect<ParsedPackageManifest>().Manifest, new Files(pictures ?? Pictures())))
			.Expect<PackageManifest>();

	/// <summary><see cref="RoomsSet"/> with corridors between walls whose face is <paramref name="face"/> pixels high, on tiles of 16.</summary>
	public static Task<TileSet> WalledAsync(int face) => CompiledAsync(RoomsSet(indoors: true)
		.Replace("    ways:", "      - { id: wall, types: [wall], tiles: t/rock.png, cliff: t/face.png }\n    ways:")
		.Replace("around: [water, grass]", "around: [wall, grass]"), ("t/face.png", Png(16, face, (_, _) => Bank)));

	/// <summary>The colour of the first picture of a town wall, of its towers, its gates and its pieces on a hex map. Each picture after it is one step lighter.</summary>
	public const uint Wall = 0x900000, Tower = 0x009000, Gate = 0x000090, Hex = 0x909000, Diagonal = 0x900090, Arch = 0x009090, Step = 0x030303;

	/// <summary><see cref="RoomsSet"/> with a town wall that runs up to the village, its gates and its towers, and <paramref name="keys"/> more for the wall.</summary>
	public static string WalledTown(string keys = "", string tower = "", string use = "wall") => RoomsSet()
		.Replace("    ways:", $$"""
		      - { id: wall, types: [wall], wall: { file: t/wall.png, tower: { file: t/tower.png{{tower}} }, gate: { file: t/gate.png }, hex: { file: t/hex.png }, joins: [village]{{keys}} } }
		      - { id: gate, types: [gate], wall: { of: wall, part: gate } }
		      - { id: turret, types: [turret], wall: { of: wall, part: tower } }
		    ways:
		""")
		.Replace("rooms: {", $"rooms: {{ {use}: wall,");

	/// <summary>The set of <see cref="WalledTown"/>. Each picture of its wall is in a colour of its own, those in <c>t/wall2.png</c> numbered on from the first, and those for hex maps in a row of their own too. The first four diagonal ones show only at the top of a place.</summary>
	public static Task<TileSet> WalledTownAsync(string keys = "", string tower = "", string use = "wall", string? set = null) => CompiledAsync(set ?? WalledTown(keys, tower, use),
		("t/wall.png", Pieces(TileWallSpec.Pieces, Wall)), ("t/wall2.png", Pieces(TileWallSpec.Pieces, Wall + TileWallSpec.Pieces * Step)), ("t/tower.png", Pieces(TileWallSpec.Pieces, Tower)), ("t/gate.png", Pieces(TileWallSpec.GatePieces, Gate)),
		("t/hex.png", Png(16 * TileWallSpec.HexPieces, TileWallSpec.HexPieces, (x, y) => x / 16 == y ? Hex + (uint)y * Step : null)),
		("t/diagonal.png", Png(16 * TileWallSpec.DiagonalPieces, 16, (x, y) => x >= 4 * 16 || y == 0 ? Diagonal + (uint)(x / 16) * Step : null)), ("t/arch.png", Pieces(TileWallSpec.WaterPieces, Arch)));

	/// <summary>The keys of a wall in <see cref="WalledTown"/> that runs diagonally too, and has a gate for water.</summary>
	public const string Slanting = ", diagonal: { file: t/diagonal.png }, water: { file: t/arch.png }";

	private static byte[] Pieces(int count, uint first) => Png(16 * count, 16, (x, _) => first + (uint)(x / 16) * Step);

	/// <summary>The top of the walls of <see cref="HouseSet"/>, their face, and a door.</summary>
	public const uint Top = Plank, Face = Bank, Door = 0x00C0C0;

	/// <summary>
	/// An indoor set whose walls are <paramref name="width"/> pixels wide on tiles of 16, 0 for as wide as a place. A bed is 20 pixels high and a
	/// place wide.
	/// </summary>
	public static string HouseSet(int width) => RoomsSet(indoors: true)
		.Replace("    ways:", """
		      - { id: wall, types: [wall], tiles: t/bridge.png, cliff: t/face.png }
		      - { id: door, types: [door], on: rock, cover: [ { file: t/door.png } ] }
		      - { id: bed, types: [bedroom], on: rock, cover: [ { file: t/bed.png } ] }
		    ways:
		""")
		.Replace("around: [water, grass]", $"around: [wall, grass], door: door, wall_width: {width}");

	/// <summary>Pictures of <see cref="HouseSet"/>, whose walls have a face <paramref name="face"/> pixels high.</summary>
	public static Dictionary<string, byte[]> HousePictures(int face = 8) => new(Pictures())
	{
		["t/face.png"] = Png(16, face, (_, _) => Face),
		["t/door.png"] = Png(10, 6, (_, _) => Door),
		["t/bed.png"] = Png(16, 20, (_, _) => House),
	};

	public static Task<TileSet> HouseAsync(int width, int face = 8) => CompiledAsync(HouseSet(width), [.. HousePictures(face).Select(picture => (picture.Key, picture.Value))]);

	/// <summary><see cref="Set"/> with the overlays <paramref name="keys"/> name on its mountains. <c>t/moss.png</c> is a picture for one, all of the colour <see cref="Bank"/>.</summary>
	public static string OverlaidSet(string keys) => Set("land", "Land").Replace("tiles: t/rock.png }", $"tiles: t/rock.png, overlay: [ {keys} ] }}");

	/// <summary><see cref="OverlaidSet"/> with the picture its overlays use, <paramref name="side"/> pixels square.</summary>
	public static Task<Result<TileSet>> OverlaidAsync(string keys, int side = 16) => ResultAsync(OverlaidSet(keys), ("t/moss.png", Png(side, side, (_, _) => Bank)));

	public static async Task<TileSet> CompiledAsync(string? set = null, params (string File, byte[] Png)[] more) => (await ResultAsync(set, more)).Expect<TileSet>();

	/// <summary>The set of <paramref name="set"/>, or what is wrong with it, with <paramref name="more"/> pictures than <see cref="Pictures"/>.</summary>
	public static async Task<Result<TileSet>> ResultAsync(string? set, params (string File, byte[] Png)[] more)
	{
		var pictures = FloweringPictures();
		foreach (var (file, png) in more) pictures[file] = png;
		return TileSet.Compile((await LoadedAsync(set is null ? null : Manifest(sets: set), pictures)).PackagedTileMaps[0], new TilePictureCodec());
	}

	/// <summary><see cref="CompiledAsync"/> with a village that is one house where it is a single group of places, and nothing elsewhere.</summary>
	public static async Task<TileSet> LandmarkAsync()
	{
		var yaml = Manifest(sets: Set("land", "Land").Replace("house.png, light: [[0, -4, 24]] }", "house.png, landmark: true }"));
		var manifest = Parse(yaml).Expect<ParsedPackageManifest>().Manifest;
		return TileSet.Compile((await PackageThemeFiles.LoadAsync(manifest, new Files(Pictures()))).Expect<PackageManifest>().PackagedTileMaps.Single(),
			new TilePictureCodec()).Expect<TileSet>();
	}

	internal sealed class Files(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default) =>
			Task.FromResult(files.TryGetValue(path, out var bytes) ? bytes : null);
	}
}
