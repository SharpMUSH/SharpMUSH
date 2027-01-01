using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Implementation.Packages;
using SharpMUSH.Implementation.Handlers.Database;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using System.Text.Json;
using SharpMUSH.Maps.Tiles;
using SharpMUSH.Maps;
using static SharpMUSH.Tests.Packages.TileMapFixture;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Tile map packages (<c>kind: tile_map</c>, format 1.33): the manifest's <c>tile_maps:</c>, the pictures read with it, and
/// installing, upgrading and removing the sets a World map is drawn with.
/// </summary>
public class TileMapPackageTests
{
	private static IReadOnlyList<string> Errors(string yaml)
		=> Parse(yaml) is PackageManifestFailure failure
			? failure.Issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => $"{i.Path}: {i.Message}").ToList()
			: [];

	// ── The manifest ────────────────────────────────────────────────────────

	[Test]
	public async Task ATileMapPackageReadsItsSetsWithoutWarnings()
	{
		var parsed = Parse(Manifest()).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Select(i => $"{i.Path}: {i.Message}")).IsEmpty();
		await Assert.That(parsed.Manifest.Kind).IsEqualTo(PackageKind.TileMap);
		await Assert.That(PackageKindNames.Text(PackageKind.TileMap)).IsEqualTo("tile_map");
		var set = parsed.Manifest.PackagedTileMaps.Single();
		await Assert.That((set.Id, set.Name)).IsEqualTo(("land", "Land"));
		await Assert.That(set.Grounds.Select(ground => ground.Id).ToArray()).IsEquivalentTo(["water", "grass", "forest", "village", "rock"]);
		await Assert.That(set.Ways.Select(way => way.Id).ToArray()).IsEquivalentTo(["road", "bridge"]);
		await Assert.That(set.Palettes.Select(palette => palette.Id).ToArray()).IsEquivalentTo(["autumn", "night"]);
		await Assert.That(set.Files.Select(file => file.File).ToArray()).IsEquivalentTo(Pictures().Keys.ToArray());
		await Assert.That(set.Loaded).IsFalse();
	}

	[Test]
	public async Task TheKindNeedsFormat133()
		=> await Assert.That(Errors(Manifest(format: "\"1.32\""))).Contains("kind: 'kind: tile_map' needs format 1.33 or later; set format: \"1.33\".");

	[Test]
	public async Task ATileMapPackageShipsTileSetsOnly()
		=> await Assert.That(Errors(Manifest(extra: "settings:\n  money_name: Coin")))
			.Contains("settings: A tile map package ships tile sets only. Remove 'settings'.");

	[Test]
	[Arguments("on: grass", "on: rock", "'rock' is not a ground with tiles of its own, listed before this one.")]
	[Arguments("t/rock.png", "../rock.png", "'../rock.png' is not a picture in the package")]
	[Arguments("chance: 0.8", "chance: 8", "'8' is not a chance: a number from 0 to 1, such as 0.25.")]
	[Arguments("chance: 0.8", "kinds: 3", "2 variants cannot be shared equally between 3 kinds.")]
	[Arguments("chance: 0.8", "stands: middle", "'stands' can be 'wall' or 'apart', not 'middle'.")]
	[Arguments("chance: 0.8", "group: true, stands: wall", "'stands' is for a picture on one place, not for one with 'group' or 'landmark'.")]
	[Arguments("chance: 0.8", "clump: { size: 0 }", "'0' is not a whole number from 1 to 32.")]
	[Arguments("patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }", "scatter: [ { file: t/blooms.png, variants: 2, count: 17 } ]", "'17' is not a whole number from 1 to 16.")]
	[Arguments("patch: { tiles: t/flowers.png, size: 4, chance: 0.3 }", "scatter: [ { variants: 2 } ]", "scatter[0].file: A picture is needed here.")]
	[Arguments("over: [water]", "over: [lava]", "'lava' is not a ground of this set with tiles of its own.")]
	[Arguments("tiles: t/rock.png", "tiles: t/rock.png, worn: true", "Only ground with 'straight: true' can have a worn edge")]
	[Arguments("types: [mountain]", "types: [grass]", "The type 'grass' is drawn as two things.")]
	[Arguments("[[0, -4, 24]]", "[[0, -4]]", "Each light is [across, down, reach], in pixels from the picture's bottom middle.")]
	public async Task AMistakeInASetIsNamed(string good, string bad, string message)
		=> await Assert.That(Errors(Manifest().Replace(good, bad)).Any(error => error.Contains(message))).IsTrue()
			.Because(string.Join("\n", Errors(Manifest().Replace(good, bad))));

	[Test]
	[Arguments("category: homes", "category: castles", "'castles' is not a category: it is one of ground, water, roads, plants")]
	[Arguments("tags: [brick]", "tags: [red brick]", "'red brick' is not a tag: letters, digits and hyphens, at most 24 long.")]
	[Arguments("tags: [brick]", "tags: [a, b, c, d, e, f, g, h, i, j, k, l, m]", "At most 12 tags.")]
	public async Task AMistakeInACategoryOrATagIsNamed(string good, string bad, string message)
	{
		await Assert.That(Errors(Manifest(sets: SortedSet))).IsEmpty();
		await Assert.That(Errors(Manifest(sets: SortedSet.Replace(good, bad))).Single()).Contains(message);
	}

	[Test]
	public async Task ASetMaySayHowMapsOfRoomsAreDrawn()
	{
		var town = Parse(Manifest(sets: RoomsSet())).Expect<ParsedPackageManifest>();
		var house = Parse(Manifest(sets: RoomsSet(indoors: true))).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single().Rooms!;

		await Assert.That(town.Warnings).IsEmpty();
		var rooms = town.Manifest.PackagedTileMaps.Single().Rooms!;
		await Assert.That((rooms.Indoors, rooms.Room, rooms.Exit, string.Join(' ', rooms.Around), rooms.Buildings.Single(), rooms.Houses.Single()))
			.IsEqualTo((false, "mountain", "road", "grass forest", "village", "house"));
		await Assert.That((house.Indoors, house.Door, house.SideDoor, house.FrontDoor, house.Windows.Count)).IsEqualTo((true, null, null, null, 0));
		await Assert.That(Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single().Rooms).IsNull();
	}

	[Test]
	[Arguments("{ room", "{ layout: caves, room", "'caves' is not a layout: it is 'streets' or 'indoors'.")]
	[Arguments("room: mountain", "room: moon", "'room' needs a terrain type this set draws, not 'moon'.")]
	[Arguments("exit: road", "exit: river", "'exit' needs a terrain type this set draws, not 'river'.")]
	[Arguments("around: [grass, forest]", "around: []", "'around' needs one or two terrain types.")]
	[Arguments("buildings: [village]", "buildings: [house]", "'house' is not a ground of this set.")]
	[Arguments("houses: [house]", "houses: [shed]", "'shed' is not a picture that stands on one of the set's grounds.")]
	[Arguments("{ room", "{ layout: indoors, door: gate, room", "rooms.door: 'gate' is not a picture that stands on one of the set's grounds.")]
	[Arguments("{ room", "{ side_door: house, room", "'side_door' is only for 'layout: indoors'.")]
	[Arguments("{ room", "{ windows: [house], room", "'windows' is only for 'layout: indoors'.")]
	[Arguments("{ room", "{ merge: [inn], room", "'inn' is not a type of ground this set draws.")]
	[Arguments("{ room", "{ stairs_up: ladder, room", "rooms.stairs_up: 'ladder' is not a picture that stands on one of the set's grounds.")]
	[Arguments("{ room", "{ stairs_down: trees:3, room", "'trees:3' is not one of the variants of 'trees': it has 2, numbered from 1.")]
	[Arguments("{ room", "{ stairs_down: trees:0, room", "'trees:0' is not one of the variants of 'trees': it has 2, numbered from 1.")]
	[Arguments("{ room", "{ facing: { inn: { north: house } }, room", "'inn' is not a picture that stands on one of the set's grounds.")]
	[Arguments("{ room", "{ facing: { house: { north: inn } }, room", "'inn' is not a picture that stands on one of the set's grounds.")]
	[Arguments("{ room", "{ facing: { house: house }, room", "Name the pictures of the building's other sides: 'north', 'east' and 'west'.")]
	[Arguments("{ room", "{ facing: [house], room", "'facing' lists buildings by picture, each with the pictures of its other sides.")]
	[Arguments("{ room", "{ layout: indoors, facing: { house: { north: house } }, room", "'facing' is only for 'layout: streets'.")]
	public async Task AMistakeInTheRulesForRoomsIsNamed(string good, string bad, string message)
	{
		var errors = Errors(Manifest(sets: RoomsSet().Replace(good, bad)));

		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task ASetSaysItsScaleAndHowItsBuildingsAreRoofed()
	{
		var sets = Parse(Manifest(sets: TownSet().Replace("name: Land\n    scale: overworld", "name: Land\n    scale: room"))).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps;

		await Assert.That((sets[0].Scale, sets[1].Scale)).IsEqualTo(("room", "overworld"));
		await Assert.That((sets[0].Rooms!.Inside, sets[0].Rooms!.Building.Single().Door, sets[0].Rooms!.Building.Single().Ridge)).IsEqualTo(("den", "door", "ridge"));
	}

	/// <summary>A level roof has no ridge, so its set names no picture for one.</summary>
	[Test]
	public async Task ALevelRoofNeedsNoRidge()
	{
		const string Sloping = "roof: roof, ridge: ridge, chimney: chimney, behind: behind,", Level = "flat: true, roof: roof, chimney: chimney,";
		TileBuildingSpec Building(string roof) =>
			Parse(Manifest(sets: TownSet().Replace(Sloping, roof))).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps[0].Rooms!.Building.Single();
		(string, string, string?, bool) Kind(TileBuildingSpec building) => (building.Ridge, building.Behind, building.Chimney, building.Flat);

		await Assert.That(Kind(Building(Sloping))).IsEqualTo(("ridge", "behind", "chimney", false));
		await Assert.That(Kind(Building(Level))).IsEqualTo(("roof", "roof", "chimney", true));
		await Assert.That(Kind(Building(Level + " behind: behind,"))).IsEqualTo(("roof", "behind", "chimney", true));
	}

	[Test]
	[Arguments("    scale: overworld\n", "", "'scale' is required: how much ground one tile covers, one of galactic, planetary, overworld, district, room.")]
	[Arguments("scale: overworld", "scale: town", "'scale' is required: how much ground one tile covers, one of galactic, planetary, overworld, district, room.")]
	[Arguments("inside: den", "inside: a/b/c", "'a/b/c' is not a tile set: name one of this package, or 'package/set'.")]
	[Arguments("front: front,", "front: door,", "'door' needs at least three variants: the left end, the right end, and one to go between.")]
	[Arguments("front: front,", "front: gate,", "'front' needs a picture that stands on one of the set's grounds, not 'gate'.")]
	[Arguments("front: front,", "", "'front' needs a picture")]
	[Arguments("ridge: ridge, ", "", "'ridge' needs a picture")]
	[Arguments("ridge: ridge, ", "flat: false, ", "'ridge' needs a picture")]
	[Arguments("ridge: ridge, ", "flat: level, ", "'flat' is true or false")]
	[Arguments("back: back }", "back: back }, { flat: true, front: front, roof: roof, back: back }", "'roof' is used for a level roof and a sloping one. Give each its own picture.")]
	[Arguments("layout: indoors,", "layout: indoors, inside: land,", "'inside' is only for 'layout: streets'.")]
	public async Task AMistakeInAScaleOrARoofIsNamed(string good, string bad, string message)
	{
		await Assert.That(Errors(Manifest(sets: TownSet()))).IsEmpty();
		var errors = Errors(Manifest(sets: TownSet().Replace(good, bad)));

		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task AWallNamesItsPictures()
	{
		var parsed = Parse(Manifest(sets: WalledTown(", looks: [ { file: t/wall2.png } ]" + Slanting, ", every: 6"))).Expect<ParsedPackageManifest>();
		var set = parsed.Manifest.PackagedTileMaps.Single();
		var wall = set.Grounds.Single(ground => ground.Id == "wall");

		await Assert.That(parsed.Warnings).IsEmpty();
		await Assert.That(set.Rooms!.Wall).IsEqualTo("wall");
		await Assert.That((wall.Wall!.Looks, wall.Wall.Every, string.Join(' ', wall.Wall.Joins), wall.IsLand)).IsEqualTo((2, 6, "village", false));
		await Assert.That(wall.Cover.Select(cover => (cover.File, cover.Variants)))
			.IsEquivalentTo([("t/wall.png", 16), ("t/wall2.png", 16), ("t/tower.png", 16), ("t/gate.png", 2), ("t/hex.png", 11), ("t/diagonal.png", 18), ("t/arch.png", 4)]);
		await Assert.That((wall.Wall.Tower, wall.Wall.Gate, wall.Wall.Hex, wall.Wall.Pointy, wall.Wall.Diagonal, wall.Wall.Water)).IsEqualTo((2, 3, 4, -1, 5, 6));
		await Assert.That(set.Grounds.Where(ground => ground.Wall?.Of == "wall").Select(ground => (ground.Id, ground.Wall!.Part)))
			.IsEquivalentTo([("gate", TileWallPart.Gate), ("turret", TileWallPart.Tower)]);
	}

	[Test]
	[Arguments("part: gate }", "part: door }", "'door' is not a part of a wall: it is 'gate' or 'tower'.")]
	[Arguments("of: wall, part: gate", "of: fence, part: gate", "'fence' is not a ground with a 'wall' of its own, listed before this one.")]
	[Arguments("of: wall, part: gate", "of: wall, part: gate, looks: []", "A part of another wall has that one's pictures. Remove 'looks'.")]
	[Arguments(" gate: { file: t/gate.png },", "", "'wall' has no 'gate'.")]
	[Arguments(" tower: { file: t/tower.png },", "", "'wall' has no 'tower'.")]
	[Arguments("joins: [village]", "joins: [keep]", "'keep' is not another ground of this set.")]
	[Arguments("joins: [village]", "part: gate", "'part' is for a part of another wall, which 'of' names.")]
	[Arguments("joins: [village]", "looks: [ { depth: t/wall.png } ]", "wall.looks[0].file: A picture is needed here.")]
	[Arguments("wall: { file: t/wall.png,", "wall: {", "wall.file: A picture is needed here.")]
	[Arguments("types: [wall],", "types: [wall], tiles: t/rock.png,", "A wall has only the pictures in 'wall'. Remove 'tiles'.")]
	[Arguments("rooms: { wall: wall,", "rooms: { wall: rock,", "'rock' is not a ground of this set with a 'wall' of its own.")]
	[Arguments("rooms: { wall: wall,", "rooms: { wall: gate,", "'gate' is not a ground of this set with a 'wall' of its own.")]
	[Arguments("types: [wall],", "", "'wall' needs 'types' to stand in a town.")]
	[Arguments("rooms: { wall: wall,", "rooms: { rows: rock,", "rooms.rows: 'rock' is not a ground of this set with a 'wall' of its own.")]
	[Arguments("rooms: { wall: wall,", "rooms: { layout: indoors, wall: wall,", "'wall' is only for 'layout: streets'.")]
	[Arguments("rooms: { wall: wall,", "rooms: { wall_width: 6,", "'wall_width' is only for 'layout: indoors'.")]
	[Arguments("rooms: { wall: wall,", "rooms: { layout: indoors, wall_width: 17,", "'17' is not a whole number from 0 to 16.")]
	public async Task AMistakeInAWallIsNamed(string good, string bad, string message)
	{
		var set = WalledTown();
		await Assert.That(set).Contains(good);

		var errors = Errors(Manifest(sets: set.Replace(good, bad)));

		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task ASetOfOnlyWallsIsAMistake()
	{
		var errors = Errors(Manifest(sets: """
			tile_maps:
			  - id: walls
			    name: Walls
			    ground:
			      - { id: wall, types: [wall], wall: { file: t/wall.png } }
			"""));

		await Assert.That(errors.Any(error => error.Contains("A set needs a ground with 'tiles' for its walls to stand on."))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task ASetNamesItsStairs()
	{
		var rooms = Parse(Manifest(sets: RoomsSet(indoors: true).Replace("{ layout", "{ stairs_up: house, stairs_down: trees:2, layout")))
			.Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single().Rooms!;

		await Assert.That((rooms.StairsUp, rooms.StairsDown)).IsEqualTo(("house", "trees:2"));
	}

	[Test]
	public async Task AGroundNamesWhatLiesOverItsTiles()
	{
		IReadOnlyList<TileOverlaySpec> Overlay(string keys) => Parse(Manifest(sets: OverlaidSet(keys))).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single()
			.Grounds.Single(ground => ground.Id == "rock").Overlay;

		await Assert.That(Overlay("{ tiles: t/moss.png }, { tiles: t/road.png, size: 2, chance: 0.5, edge: 1 }"))
			.IsEquivalentTo([new TileOverlaySpec("t/moss.png", 4, 0.2, 0), new TileOverlaySpec("t/road.png", 2, 0.5, 1)]);
		await Assert.That(Errors(Manifest(sets: OverlaidSet("{ size: 2 }"))).Single()).Contains("overlay[0].tiles");
		await Assert.That(Errors(Manifest(sets: OverlaidSet("{ tiles: t/moss.png, edge: 2 }"))).Single()).Contains("'2' is not a number from 0 to 1.");
		await Assert.That(Errors(Manifest(sets: OverlaidSet(string.Join(", ", Enumerable.Repeat("{ tiles: t/moss.png }", 9))))).Single()).Contains("8");
		await Assert.That(Errors(Manifest(sets: Set("land", "Land").Replace("deep: t/deep.png", "deep: t/deep.png, overlay: [ { tiles: t/moss.png } ]"))).Single()).Contains("'overlay'");
	}

	[Test]
	public async Task ASetWithNoSkyNamesTheColourBehindItsSlantedMaps()
	{
		int? Beyond(string keys) => Parse(Manifest().Replace("\n    ground:", $"\n    {keys}ground:")).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single().Beyond;

		await Assert.That((Beyond(""), Beyond("beyond: \"#12101a\"\n    "))).IsEqualTo((null, 0x12101a));
		await Assert.That(Errors(Manifest().Replace("\n    ground:", "\n    beyond: cave\n    ground:")).Single()).Contains("'beyond' needs a colour such as");
	}

	[Test]
	public async Task ShadowAndFloatAreNotUsedTogetherAndDepthIsANumberOrAPicture()
	{
		TileCoverSpec Trees(string keys) => Parse(Manifest().Replace("shadow: cast", keys)).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single()
			.Grounds.Single(ground => ground.Id == "forest").Cover.Single();

		var (cast, floating) = (Trees("shadow: cast, depth: 0.75"), Trees("float: 1.25, depth: t/trees-depth.png"));

		await Assert.That((cast.Casts, cast.Float, cast.Depth, cast.DepthFile)).IsEqualTo((true, 0, 0.75, null));
		await Assert.That((floating.Casts, floating.Float, floating.Depth, floating.DepthFile)).IsEqualTo((false, 1.25, 0, "t/trees-depth.png"));
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "depth: ../a.png")).Single()).Contains("'../a.png' is not a picture in the package");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "depth: 40")).Single()).Contains("'40' is not a number from 0 to 3.");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "roof: 40")).Single()).Contains("'40' is not a number from 0 to 6.");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "roof: 1.5, depth: 1")).Single()).Contains("A picture with a 'roof' has no 'depth'.");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "shadow: 5")).Single()).Contains("use 'float' with a number of tiles");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "float: 9")).Single()).Contains("'9' is not a number from 0 to 4.");
		await Assert.That(Errors(Manifest().Replace("shadow: cast", "shadow: cast, float: 1")).Single()).Contains("can't be used together");
	}

	[Test]
	[Arguments("size: 32", "size: 20", "'size' is a multiple of 8, from 16 to 128.")]
	[Arguments("size: 32", "size: 256", "'256' is not a whole number from 16 to 128.")]
	[Arguments("style: smooth", "style: round", "'round' is not a style: it is 'pixel' or 'smooth'.")]
	[Arguments("style: smooth", "style: pixel", "Only a set with 'style: smooth' blends its grounds. Remove 'soft'.")]
	[Arguments("texture: true, soft: 60", "texture: true, weights: [1, 2]", "A texture's tiles lie in order, so none is picked. Remove 'weights'.")]
	[Arguments("name: Night, night: true", "name: Night, colours: s/night.png", "A smooth set has too many colours to list. Use 'grade'.")]
	[Arguments("grade: { brightness: -40 }, light: { glow: 50 }", "light: { glow: 50 }", "A palette needs 'colours', 'grade' or 'night: true'.")]
	[Arguments("glow: 50", "glow: 500", "'500' is not a whole number from 0 to 100.")]
	public async Task AMistakeInASmoothSetIsNamed(string good, string bad, string message)
	{
		await Assert.That(Errors(Manifest(sets: SmoothSet))).IsEmpty();
		var errors = Errors(Manifest(sets: SmoothSet.Replace(good, bad)));
		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task ASetMayBringLightAndWhatIsInTheAir()
	{
		var set = Parse(Manifest(sets: LitSet)).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single();

		await Assert.That(set.Grounds.Single(ground => ground.Id == "rock").Light).IsEqualTo(new TileGlowSpec(0xFF2010, 1.5, 70, 0));
		var flame = set.Grounds.Single(ground => ground.Id == "village").Cover.Single().Flame!;
		await Assert.That((flame.Colour, flame.Strength, flame.Flicker)).IsEqualTo((0xFFA040, 80, 50));
		await Assert.That(set.Sky.Select(sky => (sky.Id, sky.Motion, sky.Variants, sky.Frames, sky.Speed, sky.Height)).ToArray())
			.IsEquivalentTo([("bird", "fly", 1, 2, 1.6, 2.5), ("snow", "fall", 2, 1, 1.5, 2)]);
	}

	[Test]
	[Arguments("motion: fall", "motion: hop", "'hop' is not a motion: it is one of fly, flutter, fall.")]
	[Arguments("speed: 1.6", "speed: 60", "'60' is not a number from 0.1 to 10.")]
	[Arguments("id: snow", "id: bird", "'bird'")]
	[Arguments("reach: 1.5", "reach: 90", "'90' is not a number from 0.5 to 20.")]
	[Arguments("\"#ff2010\"", "red", "'colour' needs a colour such as \"#ffb45a\", in quotes.")]
	[Arguments("light: [[0, -4, 24]], flame", "flame", "A flame burns where the picture has a 'light'.")]
	public async Task AMistakeInLightOrSkyIsNamed(string good, string bad, string message)
	{
		await Assert.That(Errors(Manifest(sets: LitSet))).IsEmpty();
		var errors = Errors(Manifest(sets: LitSet.Replace(good, bad)));
		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task SmokeRisesFromOnePointOrFromSomeVariants()
	{
		TileSmokeSpec Smoke(string sets) => Parse(Manifest(sets: sets)).Expect<ParsedPackageManifest>().Manifest.PackagedTileMaps.Single()
			.Grounds.Single(ground => ground.Id == "village").Cover.Single().Smoke!;

		var one = Smoke(SmokingSet);
		await Assert.That((one.Colour, one.Strength, one.Size, one.Rise)).IsEqualTo((0x404040, 80, 0.5, 2));
		await Assert.That(one.Of(5)).IsEqualTo(new TilePoint(3, -16)).Because("one point is for every variant");

		var some = Smoke(SmokingSet.Replace("t/house.png, light", "t/house.png, variants: 2, light").Replace("[[3, -16]]", "[null, [3, -16]]"));
		await Assert.That((some.Of(0), some.Of(1))).IsEqualTo((null, new TilePoint(3, -16)));
	}

	[Test]
	[Arguments("at: [[3, -16]], ", "", "'at' needs one point, or one for each of the 1 variants with null for one without.")]
	[Arguments("[[3, -16]]", "[[3, -16], [4, -16]]", "'at' needs one point, or one for each of the 1 variants with null for one without.")]
	[Arguments("[[3, -16]]", "[[3, 900]]", "'900' is not a whole number from -64 to 0.")]
	[Arguments("rise: 2", "rise: 90", "'90' is not a number from 0.2 to 10.")]
	[Arguments("\"#404040\"", "grey", "'colour' needs a colour such as \"#c8c4c0\", in quotes.")]
	public async Task AMistakeInSmokeIsNamed(string good, string bad, string message)
	{
		await Assert.That(Errors(Manifest(sets: SmokingSet))).IsEmpty();
		var errors = Errors(Manifest(sets: SmokingSet.Replace(good, bad)));
		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	[Test]
	public async Task APictureThatIsTooLargeIsRefused()
	{
		var pictures = Pictures();
		pictures["t/rock.png"] = new byte[PackageThemeFiles.MaxTileBytes + 1];

		var error = (await PackageThemeFiles.LoadAsync(Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest, new Files(pictures))).Expect<Error<string>>();
		await Assert.That(error.Value).Contains("t/rock.png is larger than");
	}

	[Test]
	public async Task AMissingPictureIsRefused()
	{
		var pictures = Pictures();
		pictures.Remove("t/rock.png");

		var error = (await PackageThemeFiles.LoadAsync(Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest, new Files(pictures))).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("land: t/rock.png is not in the package.");
	}

	/// <summary>A set in which the package <c>tabletop</c> has something to say on every part that takes it.</summary>
	private static readonly string ExtendedSet = Set("land", "Land")
		.Replace("scale: overworld", "scale: overworld\n    extensions: { tabletop: { grid: 5, sheet: t/rock.png } }")
		.Replace("tiles: t/rock.png }", "tiles: t/rock.png, extensions: { tabletop: { cost: 2 }, weather-kit: { } } }")
		.Replace("chance: 0.8 }", "chance: 0.8, extensions: { tabletop: { cover: half } } }")
		.Replace("types: [road], joins", "types: [road], extensions: { tabletop: { cost: 1 } }, joins");

	[Test]
	public async Task WhatOtherPackagesSayOfASetIsKeptWithoutAWarning()
	{
		var parsed = Parse(Manifest(sets: ExtendedSet)).Expect<ParsedPackageManifest>();
		var set = parsed.Manifest.PackagedTileMaps.Single();
		var again = PackageManifestService.ReadTileMap(set.Source).Expect<PackageTileMapSpec>();

		await Assert.That(parsed.Warnings.Select(i => $"{i.Path}: {i.Message}")).IsEmpty();
		await Assert.That(set.Files.Select(file => file.File).ToArray()).IsEquivalentTo(Pictures().Keys.ToArray());
		await Assert.That(again.Source).IsEqualTo(set.Source);
		foreach (var kept in (string[])["\"grid\":\"5\"", "\"cost\":\"2\"", "\"weather-kit\":{}", "\"cover\":\"half\"", "\"cost\":\"1\""])
			await Assert.That(set.Source).Contains(kept);
	}

	[Test]
	public async Task APictureThatOnlyAnotherPackagesDataNamesIsKeptWithTheSet()
	{
		var pictures = Pictures();
		pictures["t/heights.png"] = pictures["t/rock.png"];
		var sets = ExtendedSet.Replace("sheet: t/rock.png", "sheet: t/heights.png, other: t/missing.png");

		var loaded = (await PackageThemeFiles.LoadAsync(Parse(Manifest(sets: sets)).Expect<ParsedPackageManifest>().Manifest, new Files(pictures))).Expect<PackageManifest>();

		await Assert.That(loaded.PackagedTileMaps.Single().Files.Select(file => file.File).ToArray()).IsEquivalentTo(pictures.Keys.ToArray());
	}

	[Test]
	[Arguments("{ tabletop: { grid: 5, sheet: t/rock.png } }", "[tabletop]", "'extensions' is a mapping with an entry for each package")]
	[Arguments("{ tabletop: { grid: 5, sheet: t/rock.png } }", "{ Table Top: { } }", "'Table Top' is not a package id")]
	[Arguments("{ tabletop: { cover: half } }", "{ tabletop: half }", "What 'tabletop' keeps here is a mapping")]
	public async Task AMistakeInWhatOtherPackagesSayIsNamed(string good, string bad, string message)
		=> await Assert.That(Errors(Manifest(sets: ExtendedSet.Replace(good, bad))).Single()).Contains(message);

	[Test]
	public async Task PicturesForANewerServerLeaveRoomForTheOnesTheNextSetNeeds()
	{
		static byte[] Large(byte[] picture) => [.. picture, .. new byte[PackageThemeFiles.MaxTileBytes - picture.Length]];

		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;
		var set = manifest.PackagedTileMaps.Single();
		var picture = Pictures()["t/rock.png"];
		var needed = Enumerable.Range(0, 4).Select(i => $"t/needed-{i}.png").ToList();
		var newer = Enumerable.Range(0, 6).Select(i => $"t/newer-{i}.png").ToList();
		var files = needed.Concat(newer).ToDictionary(file => file, _ => Large(picture));

		var loaded = (await PackageThemeFiles.LoadAsync(manifest with
		{
			TileMaps =
			[
				set with { Id = "first", Files = [.. newer.Select(file => new PackageTileFile(file) { Unknown = true })] },
				set with { Id = "second", Files = [.. needed.Select(file => new PackageTileFile(file))] },
			],
		}, new Files(files))).Expect<PackageManifest>();

		await Assert.That(loaded.PackagedTileMaps[1].Files.Select(file => file.File).ToArray()).IsEquivalentTo(needed.ToArray());
		await Assert.That(loaded.PackagedTileMaps[0].Files.Count).IsEqualTo(4);
	}

	// ── Installing ──────────────────────────────────────────────────────────

	private sealed class World
	{
		public Dictionary<string, InstalledPackageRecord> Installed { get; } = [];
		public List<PackageRevisionRecord> Revisions { get; } = [];
		public IPackageInstallService Inner { get; } = Substitute.For<IPackageInstallService>();
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();
		public TileMapService Tiles { get; }
		public PackageKindInstallService Installer { get; }

		public World()
		{
			Registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			Registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(call =>
				Task.FromResult(Installed.TryGetValue(call.Arg<string>(), out var found) ? new Found<InstalledPackageRecord>(found) : new NotFound()));
			Registry.GetInstalledPackagesAsync().Returns(_ => Task.FromResult<IReadOnlyList<InstalledPackageRecord>>(Installed.Values.ToList()));
			Registry.GetPackageDependentsAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			Registry.When(r => r.UpsertInstalledPackageAsync(Arg.Any<InstalledPackageRecord>()))
				.Do(call => Installed[call.Arg<InstalledPackageRecord>().Id] = call.Arg<InstalledPackageRecord>());
			Registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(call => Installed.Remove(call.Arg<string>()));
			Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(call => Revisions.Add(call.Arg<PackageRevisionRecord>()));
			Tiles = TileMapsInMemory();
			Installer = new PackageKindInstallService(Inner, Registry, new PackageOperationGate(),
				new EngineVersion(new PackageVersion(1, 4, 0)), [new TileMapPackageHandler(Tiles)]);
		}

		public async Task<Result<PackageApplyResult>> ApplyAsync(string yaml, string package = "small-land", Dictionary<string, byte[]>? pictures = null)
			=> await Installer.ApplyAsync(Parse(yaml.Replace("package: small-land", $"package: {package}")).Expect<ParsedPackageManifest>().Manifest,
				new PackageApplyRequest(new PackageApplySource("file:///srv/tiles", "small-land/", "abc123", "main"),
					new Dictionary<string, string>(), []), fileSource: new Files(pictures ?? Pictures()));
	}

	/// <summary>A service over a store in memory, which keeps what it is given as the database does.</summary>
	internal static TileMapService TileMapsInMemory(IWikiAssetService? assets = null, TileSetsInMemory? store = null)
	{
		store ??= new();
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetTileSetsQuery>(), Arg.Any<CancellationToken>()).Returns(_ => store.GetTileSetsAsync());
		mediator.Send(Arg.Any<GetTilePicturesQuery>(), Arg.Any<CancellationToken>()).Returns(call => store.GetTilePicturesAsync(call.Arg<GetTilePicturesQuery>().Hashes));
		mediator.When(m => m.Send(Arg.Any<ReplaceTileSetsCommand>(), Arg.Any<CancellationToken>())).Do(call =>
			store.Replace(call.Arg<ReplaceTileSetsCommand>()));
		return new TileMapService(mediator, new TilePictureCodec(), assets ?? Substitute.For<IWikiAssetService>(), NullLogger<TileMapService>.Instance);
	}

	internal sealed class TileSetsInMemory
	{
		public List<StoredTileSet> Sets { get; private set; } = [];
		public Dictionary<string, byte[]> Pictures { get; } = [];

		public ValueTask<IReadOnlyList<StoredTileSet>> GetTileSetsAsync() => ValueTask.FromResult<IReadOnlyList<StoredTileSet>>(Sets);

		public ValueTask<IReadOnlyDictionary<string, byte[]>> GetTilePicturesAsync(IReadOnlyCollection<string> hashes) =>
			ValueTask.FromResult<IReadOnlyDictionary<string, byte[]>>(Pictures.Where(picture => hashes.Contains(picture.Key)).ToDictionary());

		public void Replace(ReplaceTileSetsCommand command)
		{
			foreach (var (hash, bytes) in command.Pictures) Pictures[hash] = bytes;
			Sets =
			[
				.. Sets.Select(set => set.Package != command.Package ? set : command.Sets.FirstOrDefault(other => other.Id == set.Id)).OfType<StoredTileSet>(),
				.. command.Sets.Where(set => Sets.All(other => other.Key != set.Key)),
			];
		}
	}

	[Test]
	public async Task GroundsAndPicturesAreListedWithTheirCategoriesAndTags()
	{
		var world = new World();
		(await world.ApplyAsync(Manifest(sets: SortedSet))).Expect<PackageApplyResult>();

		var set = (await world.Tiles.ListAsync()).Sets.Single();
		var pictures = (await world.Tiles.PicturesAsync("small-land/land")).Expect<TilePicturesDto>().Pictures;

		await Assert.That(set.Grounds.Select(ground => $"{ground.Id} {ground.Category} {string.Join(',', ground.Tags)}").ToArray()).IsEquivalentTo(
			["water water moving", "grass ground ", "forest other moving", "village homes brick,lit", "rock ground ", "road roads "]);
		await Assert.That(pictures.Select(picture => $"{picture.Id} {picture.Category} {string.Join(',', picture.Tags)}").ToArray()).IsEquivalentTo(
			["trees plants tall,moving", "house homes brick,lit"]).Because("a picture has the category and the tags of its ground unless it names a category of its own");
	}

	[Test]
	public async Task AGroundWithTheTilesOfAMovingOneMovesToo()
	{
		var water = new TileGroundSpec("water", ["water"]) { Frames = 4 };

		await Assert.That(TileCategories.TagsOf(new("reef", ["reef"]) { On = "water", Tags = ["sea"] }, water)).IsEquivalentTo(["sea", "moving"]);
		await Assert.That(TileCategories.TagsOf(new("moor", ["moor"]) { Tags = ["heath"] }, null)).IsEquivalentTo(["heath"]);
	}

	[Test]
	public async Task EveryGroundAndRoadHasAPictureOnOneSheet()
	{
		var world = new World();
		(await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();
		var set = (await world.Tiles.ListAsync()).Sets.Single();

		await Assert.That(set.GroundPictures).StartsWith("/api/tile-maps/small-land/land/grounds.webp?v=");
		var sheet = new TilePictureCodec().Read((await world.Tiles.GroundsSheetAsync("small-land/land")).Expect<byte[]>()).Expect<TilePicture>();
		await Assert.That((sheet.Width, sheet.Height)).IsEqualTo((set.Grounds.Count * TileGroundDto.PictureSide, TileGroundDto.PictureSide));
		await Assert.That(Has("rock", Rock)).IsTrue();
		await Assert.That(Has("village", House) && Has("village", Grass)).IsTrue().Because("a house stands on the ground under it");
		await Assert.That(Has("road", Road) && Has("road", Grass)).IsTrue().Because("a road crosses open land");
		await Assert.That(await world.Tiles.GroundsSheetAsync("small-land/sea") is NotFound).IsTrue();

		bool Has(string ground, uint colour)
		{
			var at = set.Grounds.Index().Single(entry => entry.Item.Id == ground).Index * TileGroundDto.PictureSide;
			for (var y = 0; y < TileGroundDto.PictureSide; y++)
				for (var x = at; x < at + TileGroundDto.PictureSide; x++)
					if (sheet.Pixels.AsSpan((y * sheet.Width + x) * 4, 3).SequenceEqual([(byte)(colour >> 16), (byte)(colour >> 8), (byte)colour])) return true;
			return false;
		}
	}

	[Test]
	public async Task InstallingOffersTheSetToMapsWithAPreview()
	{
		var world = new World();

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Added tile set Land. A map's settings offer it now.");
		var set = (await world.Tiles.ListAsync()).Sets.Single();
		await Assert.That((set.Key, set.Name, set.Package)).IsEqualTo(("small-land/land", "Land", "small-land"));
		await Assert.That(set.Preview).StartsWith("/api/tile-maps/small-land/land/preview.webp?v=");
		await Assert.That(set.Credits?.License).IsEqualTo("CC0-1.0");
		await Assert.That(set.Palettes.Select(palette => palette.Id).ToArray()).IsEquivalentTo([TilePaletteIds.Own, "autumn", "night"]);
		var preview = (await world.Tiles.PreviewAsync("small-land/land")).Expect<byte[]>();
		await Assert.That(preview.AsSpan(8, 4).SequenceEqual("WEBP"u8)).IsTrue();
		await Assert.That(world.Installed["small-land"].Kind).IsEqualTo(PackageKind.TileMap);
		await Assert.That(world.Revisions.Single().Kind).IsEqualTo(PackageRevisionKind.Install);
	}

	[Test]
	public async Task ThePreviewIsTheSetsOwnSampleWhenItHasOne()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(format: "\"1.34\"", sets: Sampled("water grass village", "water road road")));

		var preview = new TilePictureCodec().Read((await world.Tiles.PreviewAsync("small-land/land")).Expect<byte[]>()).Expect<TilePicture>();

		await Assert.That((preview.Width, preview.Height)).IsEqualTo((48, 32)).Because("three places by two of 16 pixels");
	}

	[Test]
	[Arguments("water lagoon", "grass grass", "'lagoon' is not a type this set draws.")]
	[Arguments("water grass", "grass", "Every row of a sample has as many terrain types as the first.")]
	public async Task AMistakeInASampleIsNamed(string north, string south, string message)
	{
		var errors = Errors(Manifest(format: "\"1.34\"", sets: Sampled(north, south)));

		await Assert.That(errors.Any(error => error.Contains(message))).IsTrue().Because(string.Join("\n", errors));
	}

	private static string Sampled(params string[] rows) =>
		Set("land", "Land").Replace("name: Land", $"name: Land\n    sample: [{string.Join(", ", rows)}]");

	[Test]
	public async Task SetsForTheGamesGenreAreListedFirst()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(format: "\"1.34\"", sets: Set("land", "Land") + "\n"
			+ Set("stars", "Stars").Replace("name: Stars", "name: Stars\n    genres: [Science Fiction, Star Wars]") + "\n" + Set("isles", "Isles")));

		var plain = (await world.Tiles.ListAsync()).Sets;
		var sorted = (await world.Tiles.ListAsync(["Adult", "star wars"])).Sets;

		await Assert.That(plain.Select(set => set.Name).ToArray()).IsEquivalentTo(["Land", "Stars", "Isles"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(plain.Any(set => set.SuitsGame)).IsFalse();
		await Assert.That(sorted.Select(set => (set.Name, set.SuitsGame)).ToArray())
			.IsEquivalentTo([("Stars", true), ("Land", false), ("Isles", false)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task ThePlanShowsThePreviewBeforeAnythingIsInstalled()
	{
		var world = new World();

		var plan = await world.Installer.PlanAsync(await LoadedAsync());

		await Assert.That(plan.IsBlocked).IsFalse();
		var change = plan.TileMaps!.Single();
		await Assert.That(change.Action).IsEqualTo(PackageThemeAction.Add);
		await Assert.That(change.Preview).StartsWith("data:image/webp;base64,");
		await Assert.That(change.Scale).IsEqualTo((await LoadedAsync()).PackagedTileMaps.Single().Scale);
		await Assert.That((await world.Tiles.ListAsync()).Sets).IsEmpty();
	}

	[Test]
	public async Task ReviewingTheSameSetAgainReadsNoPicture()
	{
		var codec = new CountingCodec();
		var tiles = new TileMapService(Substitute.For<IMediator>(), codec, Substitute.For<IWikiAssetService>(), NullLogger<TileMapService>.Instance);
		var set = (await LoadedAsync()).PackagedTileMaps.Single();
		var other = set with { Files = [.. set.Files.Select(file => file with { Content = file.File == "t/rock.png" ? Png(16, 16, (_, _) => 0x909090) : file.Content })] };
		var broken = set with { Files = [.. set.Files.Select(file => file with { Content = [1, 2, 3] })] };

		var first = tiles.Review(set).Expect<byte[]>();
		var read = codec.Reads;
		await Assert.That(read).IsGreaterThan(0);
		await Assert.That(tiles.Review((await LoadedAsync()).PackagedTileMaps.Single()).Expect<byte[]>()).IsSameReferenceAs(first);
		await Assert.That(codec.Reads).IsEqualTo(read);

		tiles.Review(other).Expect<byte[]>();
		await Assert.That(codec.Reads).IsEqualTo(read * 2);
		await Assert.That(tiles.Review(broken).Expect<Error<string>>().Value).IsEqualTo(tiles.Review(broken).Expect<Error<string>>().Value);
		await Assert.That(tiles.Review(set).Expect<byte[]>()).IsSameReferenceAs(first);
	}

	private sealed class CountingCodec : ITilePictureCodec
	{
		private readonly TilePictureCodec _codec = new();
		public int Reads { get; private set; }

		public Result<TilePicture> Read(byte[] file)
		{
			Reads++;
			return _codec.Read(file);
		}

		public byte[] Write(TilePicture picture, bool painted = false) => _codec.Write(picture, painted);
		public byte[] Write(IReadOnlyList<TilePicture> frames, TimeSpan each, bool painted) => _codec.Write(frames, each, painted);
	}

	[Test]
	public async Task AnUpgradeUpdatesItsSetsAndDropsWhatItNoLongerShips()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(sets: Set("land", "Land") + "\n" + Set("isles", "Isles")));
		var before = (await world.Tiles.FindAsync("small-land/land")).Expect<SharpMUSH.Maps.Tiles.TileSet>().Version;
		var pictures = Pictures();
		pictures["t/rock.png"] = Png(16, 16, (_, _) => 0x909090);

		var applied = (await world.ApplyAsync(Manifest("1.1.0"), pictures: pictures)).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Updated tile set Land.");
		await Assert.That(applied.Notes).Contains("Removed tile set Isles. Maps that use it go back to plain drawing.");
		await Assert.That((await world.Tiles.ListAsync()).Sets.Select(set => set.Key).ToArray()).IsEquivalentTo(["small-land/land"]);
		await Assert.That((await world.Tiles.FindAsync("small-land/land")).Expect<SharpMUSH.Maps.Tiles.TileSet>().Version).IsNotEqualTo(before);
	}

	[Test]
	public async Task ASetWhosePicturesCannotBeDrawnWithBlocksThePlanAndTheInstall()
	{
		var world = new World();
		var pictures = Pictures();
		pictures["t/rock.png"] = Png(20, 16, (_, _) => Rock);

		var plan = await world.Installer.PlanAsync(await LoadedAsync(pictures: pictures));
		var error = (await world.ApplyAsync(Manifest(), pictures: pictures)).Expect<Error<string>>();

		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(error.Value).StartsWith("Plan is blocked: tile set land: t/rock.png is 20 by 16");
		await Assert.That((await world.Tiles.ListAsync()).Sets).IsEmpty();
		await Assert.That(world.Installed).IsEmpty();
	}

	[Test]
	public async Task ANameAnotherPackagesSetHasBlocksThePlan()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());

		var error = (await world.ApplyAsync(Manifest(), package: "more-land")).Expect<Error<string>>();

		await Assert.That(error.Value).IsEqualTo("Plan is blocked: tile set land: The small-land package's tile set is already named 'Land'.");
		await Assert.That(world.Installed.ContainsKey("more-land")).IsFalse();
	}

	[Test]
	public async Task AnInstallThatCannotBeRecordedIsPutBack()
	{
		var world = new World();
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ => throw new InvalidOperationException("disk full"));

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.ApplyAsync(Manifest()));

		await Assert.That((await world.Tiles.ListAsync()).Sets).IsEmpty();
		await Assert.That(world.Installed).IsEmpty();
	}

	[Test]
	public async Task UninstallingRemovesTheSets()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());

		(await world.Installer.UninstallAsync("small-land")).Expect<Success>();

		await Assert.That((await world.Tiles.ListAsync()).Sets).IsEmpty();
		await Assert.That(world.Installed).IsEmpty();
		await world.Inner.DidNotReceiveWithAnyArgs().UninstallAsync(default!);
	}

	[Test]
	public async Task ATileMapPackageCannotBeRolledBack()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());

		await Assert.That((await world.Installer.RollbackAsync("small-land", 1)).Expect<Error<string>>().Value).StartsWith("Cannot roll back 'small-land'");
	}
}
