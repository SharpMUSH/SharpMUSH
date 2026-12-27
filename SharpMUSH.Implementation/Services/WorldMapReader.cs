using System.Globalization;
using System.Runtime.CompilerServices;
using Mediator;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The world-map package's maps, read for one viewer. A map is an object holding its own <c>MAP`KIND</c>; its rooms
/// are the rooms zoned to it, and a map zoned to another map is a region inside that one. Setting <c>MAP`KIND</c> publishes the map, so a viewer who may not examine its rooms
/// still sees the ones they can perceive and that are not DARK. What the map says about its rooms (their coordinates,
/// where a variable exit goes) is read as the map's owner, the builder who published it, never as the viewer.
/// A map whose places a map source (<see cref="IWorldMapSource"/>, from a plugin) stores is read the same way, and its
/// places a window at a time from that source.
/// With realities, a map is drawn in one the viewer perceives it in: its places and settings are that reality's, from
/// <see cref="MapRealities"/>, and the ordinary ones where that says nothing.
/// </summary>
public sealed class WorldMapReader(IMediator mediator, IPermissionService permissions, IRealityPolicy reality,
	IAttributeService attributes, IConnectionService connections, IEnumerable<IWorldMapSource>? sources = null,
	IRealityLayers? layers = null)
{
	public const string KindAttribute = "MAP`KIND";
	public const string WidthAttribute = "MAP`SIZE`W";
	public const string HeightAttribute = "MAP`SIZE`H";
	public const string LevelAttribute = "MAP`LEVEL";
	public const string BackdropAttribute = "MAP`BACKDROP";
	/// <summary>The place a room stands on, as the World plugin records it: <c>#map:created/x,y,z</c>.</summary>
	public const string PlaceAttribute = "MAP`PLACE";
	public const string LegendAttribute = "MAP`LEGEND";

	/// <summary>The tile set the map's places are drawn with, <c>package/set</c>.</summary>
	public const string TilesAttribute = "MAP`TILES";

	/// <summary>The tile set <paramref name="level"/> is drawn with in place of the map's.</summary>
	public static string LevelTiles(int level) => string.Create(CultureInfo.InvariantCulture, $"{LevelAttribute}`{level}`TILES");

	/// <summary>The palette the tile set is shown in, run as a function for each viewer.</summary>
	public const string PaletteAttribute = "MAP`PALETTE";

	/// <summary>The palettes a map defines: each leaf is one, as the JSON <see cref="MapPaletteSpec"/> reads.</summary>
	public const string PalettesAttribute = "MAP`PALETTE";

	/// <summary>What lies over the tile pictures: each leaf is one effect, as the JSON <see cref="MapEffectSpec"/> reads or softcode that gives it for each viewer.</summary>
	public const string EffectsAttribute = "MAP`EFFECT";

	/// <summary>What a tile set draws a room as on a map of rooms: the id of one of its grounds, or a picture (<see cref="TilePictureName"/>).</summary>
	public const string TileAttribute = "MAP`TILE";

	/// <summary>What a room offers, such as a shop: the words on its sign. Its <c>ICON</c> and <c>TONE</c> leaves say how the sign looks.</summary>
	public const string MarkAttribute = "MAP`MARK";

	/// <summary>The number the tile set's chances are taken from; another one draws the same map differently.</summary>
	public const string SeedAttribute = "MAP`SEED";

	/// <summary>How many tiles apart a tile set draws the rooms of a map of rooms (<see cref="MapDto.Spacing"/>).</summary>
	public const string SpacingAttribute = "MAP`SPACING";

	/// <summary>Whether a tile set draws the streets between rooms straight or with bends (<see cref="StreetShapes"/>), on a room or for the whole map.</summary>
	public const string StreetsAttribute = "MAP`STREETS";

	/// <summary>The settings the map's land was last made with (<see cref="LandRecipe"/>).</summary>
	public const string LandAttribute = "MAP`SEED`LAND";

	/// <summary>The tree a map's own pictures are in, one leaf each (<see cref="MapPictureSpec"/>).</summary>
	public const string PicturesAttribute = "MAP`PICTURES";

	/// <summary>What <see cref="TilesAttribute"/> holds for a map that is drawn plain, whatever the map it is inside uses.</summary>
	public const string NoTiles = MapTilesDto.Plain;

	/// <summary>A room's terrain: the attribute gmcp sends a MUD client's mapper by default. On an exit, the kind of street it is.</summary>
	public const string EnvironmentAttribute = "ENVIRONMENT";

	/// <summary>What stands on a room's terrain, such as an inn.</summary>
	public const string LandmarkAttribute = "MAP`LANDMARK";

	/// <summary>The attributes a room's picture is read from, the first that is set, as the Play page's banner is.</summary>
	public static readonly IReadOnlyList<string> PictureAttributes = ["IMAGE`BANNER", "IMAGE"];
	public const int MaxMaps = 500;
	public const int MaxRooms = 2000;
	public const int MaxExits = 8000;

	/// <summary>How many connected players one map read looks at for who is where.</summary>
	public const int MaxPeople = 1000;

	/// <summary>How many kinds of place one map's legend names.</summary>
	public const int MaxLegend = 100;

	/// <summary>How many rooms a route search reaches before it gives up.</summary>
	public const int MaxRouteRooms = 5000;

	/// <summary>How many rooms on no map a builder is offered to add.</summary>
	public const int MaxNearby = 50;

	/// <summary>How many zones up from the viewer's room a region is looked for.</summary>
	public const int MaxDepth = 32;

	/// <summary>A room's cell on a coordinate or compass map.</summary>
	public static readonly IReadOnlyList<string> Coordinates = ["MAP`COORDS`X", "MAP`COORDS`Y", "MAP`COORDS`Z"];

	/// <summary>A room's point on a graph map's image.</summary>
	public static readonly IReadOnlyList<string> ImagePosition = ["MAP`POS`X", "MAP`POS`Y"];

	private static readonly IReadOnlyList<string> Size = [WidthAttribute, HeightAttribute];

	private const int IndexPage = 200;

	/// <summary>
	/// Every map <paramref name="viewer"/> may see, by name: one with a room or a stored place on it, or one they control,
	/// so a map someone started and left empty is not listed for everyone. Empty while the world-map package is not installed.
	/// </summary>
	public async Task<IReadOnlyList<MapSummaryDto>> ListAsync(AnySharpObject viewer, CancellationToken ct)
	{
		var maps = new List<AnySharpObject>();
		IndexedAttributeCursor? after = null;
		do
		{
			var spec = new IndexedAttributeQuerySpec(KindAttribute, IndexedAttributeOperation.First, string.Empty, null, after,
				IndexPage, Facts: false);
			if (await mediator.Send(new GetIndexedAttributeQuery(spec), ct) is not IndexedAttributePage page) break;
			foreach (var hit in page.Hits)
			{
				if (maps.Count == MaxMaps) break;
				if (await MapAsync(viewer, hit.Number, ct) is { } map
					&& maps.All(known => known.Object().DBRef.Number != hit.Number)
					&& await ShownAsync(viewer, map, ct)) maps.Add(map);
			}
			after = maps.Count < MaxMaps ? page.Next : null;
		} while (after is not null);

		var summaries = new List<MapSummaryDto>(maps.Count);
		foreach (var map in maps) summaries.Add(await SummaryAsync(viewer, map, ct));
		return [.. summaries.OrderBy(map => map.Name, StringComparer.OrdinalIgnoreCase).ThenBy(map => Number(map.Id))];
	}

	/// <summary>The map <paramref name="number"/>, with the rooms and exits <paramref name="viewer"/> may see; NotFound when it is no map they may see.</summary>
	/// <param name="placesOnly">
	/// Reads only what says where rooms are and how they are drawn in text: no regions, pictures, people, or what the viewer may edit.
	/// </param>
	/// <param name="kind">
	/// Reads the map as this one of <see cref="MapKinds"/>, whatever its own is.
	/// </param>
	/// <param name="unpublished">
	/// Also reads an object with no kind of its own, for a viewer who may examine it: nobody has published it to anyone else.
	/// </param>
	/// <param name="asked">
	/// The reality to draw it in, when the viewer perceives the map in it; else the one they last chose. <see cref="MapRealities.Every"/>
	/// is the ordinary land, which someone who controls the map edits for every reality.
	/// </param>
	public async Task<Found<MapDto>> ReadAsync(AnySharpObject viewer, int number, CancellationToken ct, bool placesOnly = false, string? kind = null,
		bool unpublished = false, string? asked = null)
	{
		if (await MapAsync(viewer, number, unpublished, ct) is not { } map) return new NotFound();
		var (shown, perceived) = await ChoiceAsync(viewer, map, asked, ct);
		var publisher = new AnySharpObject(await map.Object().Owner.WithCancellation(ct));
		var summary = await SummaryAsync(viewer, map, ct);
		if (kind is not null) summary = summary with { Kind = kind };
		var position = summary.Kind == MapKinds.Graph ? ImagePosition : Coordinates;
		var truncated = false;
		// Only someone who controls the map may plan changes to it; they may change only the rooms they control.
		var canEdit = !placesOnly && await permissions.Controls(viewer, map);
		var land = await LandAsync(map, shown, ct);

		var rooms = new List<(AnySharpObject Room, MapRoomDto Dto)>();
		var regions = new List<MapRoomDto>();
		await foreach (var member in mediator.CreateStream(new GetObjectsByZoneQuery(map.Object().DBRef), ct))
		{
			if (!string.Equals(member.Type, "ROOM", StringComparison.OrdinalIgnoreCase))
			{
				if (!placesOnly && regions.Count < MaxMaps && await RegionAsync(viewer, map, member, position, ct) is { } region)
				{
					regions.Add(region.Dto with { Editable = canEdit && await permissions.Controls(viewer, region.Map) });
				}
				continue;
			}
			if (rooms.Count == MaxRooms)
			{
				truncated = true;
				break;
			}
			if (await mediator.Send(new GetObjectNodeQuery(member.DBRef), ct) is not AnySharpObject room || !room.IsRoom) continue;
			if (!await VisibleAsync(viewer, room, ct)) continue;
			// A room's place is read as the room, as a region's is: a builder may dig a room into a map someone else owns.
			// A room standing on a place of a stored map has no coordinates of its own: it is drawn at its place, and left
			// off the map with it when the place is hidden from the viewer.
			var place = land is null ? null : PlacePosition(await OwnValueAsync(room, room, PlaceAttribute), map);
			var at = await NumbersAsync(room, room, position, ct);
			var hidden = land is not null && place is not null
				&& await land.HiddenAsync(viewer, (int)place[0], (int)place[1], (int)place[2], ct);
			if (at is null && hidden) continue;
			at ??= place;
			var name = land?.Reality is not null && place is not null && !hidden
				&& await land.LentNameAsync((int)place[0], (int)place[1], (int)place[2], ct) is string lent
				? lent
				: room.Object().Name;
			rooms.Add((room, new($"#{room.Object().DBRef.Number}", name, at,
				Positive(await NumbersAsync(room, room, Size, ct), LeastRoom))
			{
				Editable = canEdit && await permissions.Controls(viewer, room),
				OnPlace = place is not null,
				Place = hidden ? null : place,
				Environment = await OwnValueAsync(room, room, EnvironmentAttribute) is { Length: > 0 } environment
					? environment.ToLowerInvariant()
					: null,
				Landmark = await OwnValueAsync(room, room, LandmarkAttribute) is { Length: > 0 } landmark ? landmark.Trim().ToLowerInvariant() : null,
				Tile = land is null && await OwnValueAsync(room, room, TileAttribute) is { Length: > 0 } tile ? tile.Trim().ToLowerInvariant() : null,
				Streets = land is null ? StreetShapes.Read(await OwnValueAsync(room, room, StreetsAttribute)) : null,
				Picture = placesOnly ? null : await PictureAsync(viewer, room),
				Marks = !placesOnly && await MarkAsync(room) is { } mark ? [mark] : [],
			}));
		}

		// Leave out the rooms on places the viewer has never seen.
		var unseen = new HashSet<int>();
		if (land is not null && await land.SeenAsync(viewer, [.. rooms.Select(entry => Level(entry.Dto.Place)).OfType<(int X, int Y, int Level)>()], ct)
			is IReadOnlySet<(int X, int Y, int Level)> seen)
		{
			unseen.UnionWith(rooms.Where(entry => entry.Dto.OnPlace && !(Level(entry.Dto.Place) is { } on && seen.Contains(on)))
				.Select(entry => entry.Room.Object().DBRef.Number));
			rooms.RemoveAll(entry => unseen.Contains(entry.Room.Object().DBRef.Number));
		}

		if (land is not null) regions = await FoundAsync(viewer, land, regions, ct);

		var onMap = rooms.Select(entry => entry.Room.Object().DBRef.Number).ToHashSet();
		// People are shown only on the places the viewer sees now.
		var inSight = placesOnly || land is null ? null : await land.InSightAsync(viewer, perceived, ct) is IReadOnlySet<(int X, int Y, int Level)> now ? now : null;
		var peopled = inSight is null ? onMap : [.. rooms.Where(entry => !entry.Dto.OnPlace || (Level(entry.Dto.Place) is { } on && inSight.Contains(on)))
			.Select(entry => entry.Room.Object().DBRef.Number)];
		var people = placesOnly ? [] : await PeopleAsync(viewer, peopled, shown, ct);
		rooms = [.. rooms.Select(entry => people.TryGetValue(entry.Room.Object().DBRef.Number, out var here)
			? (entry.Room, entry.Dto with
			{
				People = [.. here.Select(person => person.Name)],
				Faded = [.. here.Where(person => person.Faded).Select(person => person.Name)],
				Figures = here,
			})
			: entry)];
		var exits = new List<MapExitDto>();
		var otherMaps = new Dictionary<int, MapSummaryDto?>();
		foreach (var (room, dto) in rooms.OrderBy(entry => entry.Room.Object().DBRef.Number))
		{
			if (truncated && exits.Count == MaxExits) break;
			await foreach (var exit in mediator.CreateStream(new GetExitsQuery(room.Object().DBRef), ct))
			{
				if (exits.Count == MaxExits)
				{
					truncated = true;
					break;
				}
				var target = new AnySharpObject(exit);
				if (!await VisibleAsync(viewer, target, ct)) continue;
				// An exit already destroyed waits only to be purged.
				if (await exit.Object.IsGoingAsync()) continue;
				// A stale list entry must not draw an exit moved out of the room.
				if ((await exit.Location.WithCancellation(ct)).Object().DBRef != room.Object().DBRef) continue;
				var (destination, destinationName, destinationMap) = await DestinationAsync(viewer, publisher, exit, map, onMap, unseen, otherMaps, ct);
				exits.Add(new($"#{exit.Object.DBRef.Number}", exit.Object.Name, [.. target.Aliases ?? []], dto.Id, destination,
					destinationMap)
				{
					DestinationName = destinationName,
					Editable = canEdit && await permissions.Controls(viewer, target),
					Environment = land is null && await OwnValueAsync(target, target, EnvironmentAttribute) is { Length: > 0 } street ? street.Trim().ToLowerInvariant() : null,
				});
			}
		}

		var where = (await viewer.Where()).Object();
		var here = where.DBRef.Number;
		var nearby = canEdit ? await NearbyAsync(viewer, exits, onMap, ct) : [];
		var entered = canEdit ? await EnteredFromOutsideAsync(viewer, rooms, exits, onMap, ct) : [];
		return new MapDto(summary, Positive(await NumbersAsync(map, map, Size, ct)),
			[.. rooms.Select(entry => entered.Contains(entry.Dto.Id) ? entry.Dto with { EnteredFromOutside = true } : entry.Dto)], exits,
			onMap.Contains(here) ? $"#{here}" : null, truncated)
		{
			Regions = regions,
			CanEdit = canEdit,
			Nearby = nearby,
			HereRegion = await HereRegionAsync(where, map, regions, ct),
			Level = int.TryParse(await OwnSettingAsync(map, LevelAttribute, shown), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
				out var level) ? level : null,
			LevelNames = await LevelNamesAsync(map, shown),
			Legend = await LegendAsync(map, shown, ct),
			Backdrop = await OwnSettingAsync(map, BackdropAttribute, shown) is { Length: > 0 } backdrop ? backdrop : null,
			Tiles = placesOnly || summary.Kind == MapKinds.Graph && land is null ? null : await TileSettingsAsync(map, land is null, shown, Edited(shown, perceived), canEdit, ct),
			Spacing = land is null ? Spacing(await OwnSettingAsync(map, SpacingAttribute, shown)) : TileRoomsSpec.Spacing,
			Streets = land is null ? StreetShapes.Read(await OwnSettingAsync(map, StreetsAttribute, shown)) : null,
			Space = land is null ? null : await ReachAsync(land, perceived, ct),
			Realities = perceived.Count < 2 ? [] : await RealityNamesAsync(map, perceived, ct),
			Reality = Edited(shown, perceived),
			Sight = canEdit && land is not null
				? new(await OwnSettingAsync(map, MapSight.WallAttribute, shown) is { Length: > 0 } wall ? wall : null,
					await OwnSettingAsync(map, MapSight.LockAttribute, shown) is { Length: > 0 } locked ? locked : null)
				{ Explore = MapSight.Explore(await OwnSettingAsync(map, MapSight.ExploreAttribute, shown)) }
				: null,
			OwnSettings = canEdit && Edited(shown, perceived) is { } edited ? await BranchAsync(map, edited) : [],
		};
	}

	/// <summary>
	/// The places of <paramref name="window"/> on map <paramref name="number"/>, from the map source that stores them, as
	/// <paramref name="viewer"/> may see them; NotFound when it is no map they may see, or no source stores its places.
	/// </summary>
	/// <param name="unpublished">Also reads an object with no kind of its own, as <see cref="ReadAsync"/> does.</param>
	/// <param name="asked">The reality to draw it in, as <see cref="ReadAsync"/> has it.</param>
	public async Task<Found<MapCellsDto>> CellsAsync(AnySharpObject viewer, int number, MapWindow window, CancellationToken ct,
		bool unpublished = false, string? asked = null)
	{
		if (await MapAsync(viewer, number, unpublished, ct) is not { } map) return new NotFound();
		var (shown, perceived) = await ChoiceAsync(viewer, map, asked, ct);
		return await LandAsync(map, shown, ct) is { } land ? await land.CellsAsync(viewer, window, perceived, ct) : new NotFound();
	}

	/// <summary>
	/// The places of <paramref name="window"/> marked as seen by the character called <paramref name="character"/>, or for everyone when that is empty, for
	/// whoever controls the map; NotFound for anyone else, and when there is no such character.
	/// </summary>
	public async Task<Found<MapMarksDto>> MarksAsync(AnySharpObject viewer, int number, MapWindow window, string character, CancellationToken ct, string? asked = null)
	{
		if (await MapAsync(viewer, number, unpublished: false, ct) is not { } map || !await permissions.Controls(viewer, map)) return new NotFound();
		AnySharpObject? found = null;
		if (character.Length > 0)
		{
			if (await mediator.CreateStream(new GetPlayerQuery(character), ct).FirstOrDefaultAsync(ct) is not { } player) return new NotFound();
			found = player;
		}
		var (shown, _) = await ChoiceAsync(viewer, map, asked, ct);
		return await LandAsync(map, shown, ct) is { Source: IWorldMapRealitySource source } land
			? await source.MarksAsync(map, found, land.Reality, window, ct)
			: new NotFound();
	}

	/// <summary>The realities <paramref name="viewer"/> perceives <paramref name="map"/> in, and the one it is drawn in.</summary>
	private async ValueTask<MapRealityChoice> ChoiceAsync(AnySharpObject viewer, AnySharpObject map, string? asked, CancellationToken ct)
	{
		if (layers is null) return MapRealityChoice.Ordinary;
		var choice = await MapRealityChoice.OfAsync(layers, attributes, viewer, map, asked, ct);
		return asked == MapRealities.Every && choice.Perceived.Count > 1 && await permissions.Controls(viewer, map) ? choice with { Shown = null } : choice;
	}

	/// <summary>The reality a builder's changes to a map drawn in <paramref name="shown"/> are for: with one alone there is nothing to tell apart, and they are for every one.</summary>
	private static string? Edited(string? shown, IReadOnlyList<string> perceived) => perceived.Count < 2 ? null : shown;

	/// <summary>
	/// The space <paramref name="land"/> takes with that of every reality in <paramref name="perceived"/>, so that switching between them
	/// leaves the map where it is, and a place only one of them has can be pointed out in the others.
	/// </summary>
	private static async Task<MapSpaceDto> ReachAsync(MapLand land, IReadOnlyList<string> perceived, CancellationToken ct)
	{
		var reach = land.Space;
		if (perceived.Count < 2) return reach;
		foreach (var layer in perceived.Where(layer => layer != land.Reality))
		{
			if (await MapLand.OfAsync(land.Source, land.Map, layer, ct) is { Space: var other }) reach = reach.With(other);
		}
		return reach;
	}

	/// <summary>The settings <paramref name="map"/> has for reality <paramref name="reality"/> alone, as the ordinary attributes they take the place of.</summary>
	private async Task<IReadOnlyList<string>> BranchAsync(AnySharpObject map, string reality)
	{
		var root = MapRealities.Of(reality);
		return
		[
			.. (await ChildrenAsync(map, $"{root}`**")).Where(attribute => attribute.Value.ToPlainText().Trim().Length > 0)
				.Select(attribute => MapRealities.Setting(attribute.LongName[(root.Length + 1)..])).Order(StringComparer.Ordinal),
		];
	}

	/// <summary>What <paramref name="map"/>, or the nearest map around it that says, calls each of <paramref name="realities"/>.</summary>
	private async Task<IReadOnlyList<MapRealityDto>> RealityNamesAsync(AnySharpObject map, IReadOnlyList<string> realities, CancellationToken ct)
	{
		var named = new List<MapRealityDto>(realities.Count);
		foreach (var layer in realities) named.Add(new(layer, (await InheritedAsync(map, MapRealities.Of(layer), null, ct))?.Value ?? layer));
		return named;
	}

	/// <summary>
	/// Map <paramref name="number"/> as a tile set draws it for <paramref name="viewer"/>: its places' source, the set it or the
	/// nearest map around it names, its seed and what its legend draws each terrain as. NotFound when it is no map they may
	/// see, no source stores its places, or it is drawn plain.
	/// </summary>
	/// <param name="look">What a builder is trying on the map before setting it; for anyone else it changes nothing.</param>
	/// <param name="asked">The reality to draw it in, as <see cref="ReadAsync"/> has it.</param>
	/// <param name="level">The level to draw, which may have a set of its own.</param>
	public async Task<Found<TiledMap>> TiledAsync(AnySharpObject viewer, int number, MapLook look, CancellationToken ct, string? asked = null, int level = 0)
	{
		if (await MapAsync(viewer, number, ct) is not { } map) return new NotFound();
		var (shown, perceived) = await ChoiceAsync(viewer, map, asked, ct);
		if ((await LandAsync(map, shown, ct) ?? await RoomsAsync(viewer, map, asked, ct)) is not { } land) return new NotFound();
		if (look != default && !await permissions.Controls(viewer, map)) look = default;
		// With one reality alone what is tried is for every one, and what that one has of its own still comes first.
		if (look != default && shown is not null && Edited(shown, perceived) is null) look = look.Under(await BranchAsync(map, shown), level);
		if (land.Source is RoomMapSource source && (look.Rooms is { Count: > 0 } || look.Spacing is not null)) land = land with { Source = source.Drawn(look.Rooms ?? new Dictionary<string, string>(), look.Spacing) };
		var set = look.Set ?? await SetAsync(map, land.Source is RoomMapSource, level, shown, ct);
		if (set is null || IsPlain(set)) return new NotFound();
		var palette = await InheritedAsync(map, PaletteAttribute, shown, ct);
		var regions = MapKinds.Parse(await OwnValueAsync(map, map, KindAttribute)) is MapKinds.Graph ? [] : Tried(await RegionsAsync(viewer, map, ct), look.Rooms);
		var legend = await LegendAsync(map, shown, ct);
		return new TiledMap(map, look.Ground is { } ground ? land.With(ground) : land, set, palette?.Holder,
			look.Seed ?? Seed(await OwnSettingAsync(map, SeedAttribute, shown)),
			Legend(legend, look.Types),
			await PalettesAsync(map, shown, ct), await EffectsAsync(map, look.Effects, shown, ct, Edited(shown, perceived)))
		{
			PaletteAttribute = palette?.Attribute ?? PaletteAttribute,
			Pictures = [.. (await PicturesAsync(map, look.Pictures, shown, ct)).Select(picture => picture with { Spec = picture.Spec.Drawn })],
			Regions = land.Source is RoomMapSource ? regions : await FoundAsync(viewer, land, regions, ct),
			TriedItems = (look.Items ?? []).DistinctBy(item => (item.X, item.Y)).ToDictionary(item => (item.X, item.Y)),
			Tried = look != default,
			Heights = Heights(legend, look.Heights),
			TriedEdge = look.Edge,
		};
	}

	/// <summary>
	/// The map <paramref name="member"/> of <paramref name="map"/>'s zone, with where it stands and what it is drawn as; null when it is
	/// no map, or not one <paramref name="viewer"/> may see.
	/// </summary>
	private async Task<(AnySharpObject Map, MapRoomDto Dto)?> RegionAsync(AnySharpObject viewer, AnySharpObject map, SharpObject member, IReadOnlyList<string> position, CancellationToken ct)
	{
		if (member.DBRef == map.Object().DBRef || await MapAsync(viewer, member.DBRef.Number, ct) is not { } region) return null;
		return (region, new($"#{member.DBRef.Number}", region.Object().Name, await NumbersAsync(region, region, position, ct), Positive(await NumbersAsync(region, region, Size, ct)))
		{
			Tile = await OwnValueAsync(region, region, TileAttribute) is { Length: > 0 } tile ? tile.Trim().ToLowerInvariant() : null,
			Landmark = await OwnValueAsync(region, region, LandmarkAttribute) is { Length: > 0 } landmark ? landmark.Trim().ToLowerInvariant() : null,
		});
	}

	/// <summary>The maps inside <paramref name="map"/>, a map of places or of rooms in cells, that <paramref name="viewer"/> may see.</summary>
	private async Task<List<MapRoomDto>> RegionsAsync(AnySharpObject viewer, AnySharpObject map, CancellationToken ct)
	{
		var regions = new List<MapRoomDto>();
		await foreach (var member in mediator.CreateStream(new GetObjectsByZoneQuery(map.Object().DBRef), ct))
		{
			if (regions.Count == MaxMaps) break;
			if (!string.Equals(member.Type, "ROOM", StringComparison.OrdinalIgnoreCase) && await RegionAsync(viewer, map, member, Coordinates, ct) is { } region) regions.Add(region.Dto);
		}

		return regions;
	}

	/// <summary><paramref name="regions"/> where and as a builder is <paramref name="trying"/> them, by dbref and <see cref="MapRoomKeys"/>.</summary>
	private static List<MapRoomDto> Tried(List<MapRoomDto> regions, IReadOnlyDictionary<string, string>? trying)
	{
		if (trying is not { Count: > 0 }) return regions;
		return [.. regions.Select(region => region with
		{
			Tile = Given(region.Id, region.Tile),
			Landmark = Given(region.Id + MapRoomKeys.Landmark, region.Landmark),
			Position = trying.TryGetValue(region.Id + MapRoomKeys.At, out var at) ? Numbers(at, 3) : region.Position,
			Size = trying.TryGetValue(region.Id + MapRoomKeys.Size, out var size) ? Positive(Numbers(size, 2)) : region.Size,
		})];

		string? Given(string key, string? stored) =>
			!trying.TryGetValue(key, out var given) ? stored : string.IsNullOrWhiteSpace(given) ? null : given.Trim().ToLowerInvariant();

		static double[]? Numbers(string text, int count)
		{
			var parts = text.Split(',');
			var numbers = new double[parts.Length];
			for (var i = 0; i < parts.Length; i++)
				if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return null;
			return numbers.Length == count ? numbers : null;
		}
	}

	/// <summary>
	/// Those of <paramref name="regions"/> that <paramref name="viewer"/> may know of on <paramref name="land"/>: not the ones on a place that is
	/// hidden from them, or that they have yet to see on a map they explore. One beside the land, or with no place, always shows.
	/// </summary>
	private static async Task<List<MapRoomDto>> FoundAsync(AnySharpObject viewer, MapLand land, List<MapRoomDto> regions, CancellationToken ct)
	{
		var found = new List<(MapRoomDto Region, IReadOnlyList<(int X, int Y, int Level)> Places)>();
		foreach (var region in regions)
		{
			var places = Places(region);
			var hidden = places.Count > 0;
			foreach (var (x, y, level) in places) hidden = hidden && await land.HiddenAsync(viewer, x, y, level, ct);
			if (!hidden) found.Add((region, places));
		}

		if (found.All(entry => entry.Places.Count == 0) || await land.SeenAsync(viewer, [.. found.SelectMany(entry => entry.Places).Distinct()], ct) is not IReadOnlySet<(int X, int Y, int Level)> seen)
			return [.. found.Select(entry => entry.Region)];
		return [.. found.Where(entry => entry.Places.Count == 0 || entry.Places.Any(seen.Contains)).Select(entry => entry.Region)];

		// A large region is looked at in a few places, evenly spread.
		List<(int X, int Y, int Level)> Places(MapRoomDto region)
		{
			const int most = 8;
			if (Level(region.Position) is not var (left, bottom, level) || !land.Space.Levels.Contains(level)) return [];
			var (wide, high) = region.Size is [var w, var h, ..] ? (Math.Min(w, int.MaxValue / 4), Math.Min(h, int.MaxValue / 4)) : (1, 1);
			return
			[
				.. from y in Spread(bottom, high) from x in Spread(left, wide)
					 where x >= land.Space.Left && x <= land.Space.Right && y >= land.Space.Bottom && y <= land.Space.Top select (x, y, level),
			];

			static IEnumerable<int> Spread(int from, double length) =>
				Enumerable.Range(0, (int)Math.Min(most, length)).Select(at => from + (int)(length <= most ? at : at * (length - 1) / (most - 1))).Distinct();
		}
	}

	/// <summary>
	/// The tile set <paramref name="map"/> names for <paramref name="level"/>, or for the whole map when that is null. What it has for
	/// reality <paramref name="shown"/> comes first, and in each a level's own comes before the map's. A painted map with none has that of
	/// the nearest map around it. A map of rooms has only its own, so that a house inside a painted world is not drawn as a town.
	/// </summary>
	private async Task<string?> SetAsync(AnySharpObject map, bool rooms, int? level, string? shown, CancellationToken ct)
	{
		foreach (var reality in shown is null ? (string?[])[null] : [shown, null])
		{
			if (level is { } on && await OwnValueAsync(map, map, MapRealities.Branch(reality, LevelTiles(on))) is { Length: > 0 } its) return its;
			if (await OwnValueAsync(map, map, MapRealities.Branch(reality, TilesAttribute)) is { Length: > 0 } own) return own;
		}

		return rooms || await ParentMapAsync(map, ct) is not { } above ? null : (await InheritedAsync(above, TilesAttribute, shown, ct))?.Value;
	}

	/// <summary>The sets <paramref name="map"/> itself gives its levels, for <paramref name="reality"/> alone or, for null, in every one.</summary>
	private async Task<IReadOnlyList<MapLevelSetDto>> LevelSetsAsync(AnySharpObject map, string? reality)
	{
		var root = MapRealities.Branch(reality, LevelAttribute);
		return
		[
			.. (await ChildrenAsync(map, $"{root}`*`TILES"))
				.Select(attribute => (Set: attribute.Value.ToPlainText().Trim(), Level: attribute.LongName[(root.Length + 1)..].Split('`')))
				.Where(found => found is { Set.Length: > 0, Level.Length: 2 })
				.SelectMany(found => int.TryParse(found.Level[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level) ? (MapLevelSetDto[])[new(level, found.Set)] : [])
				.DistinctBy(set => set.Level).OrderBy(set => set.Level),
		];
	}

	/// <summary>The rooms of a map whose places no source stores, for a tile set to lay out; null when they stand on a picture instead of cells.</summary>
	private async Task<MapLand?> RoomsAsync(AnySharpObject viewer, AnySharpObject map, string? asked, CancellationToken ct) =>
		MapKinds.Parse(await OwnValueAsync(map, map, KindAttribute)) is not MapKinds.Graph
			&& await ReadAsync(viewer, map.Object().DBRef.Number, ct, placesOnly: true, asked: asked) is MapDto rooms
			? new(new RoomMapSource(rooms), map, null, RoomMapSource.Nowhere)
			: null;

	/// <summary>What each terrain type is drawn as, with what a builder is <paramref name="trying"/> in place of it; empty text leaves a type to the set.</summary>
	private static Dictionary<string, string> Legend(IReadOnlyList<MapLegendDto> written, IReadOnlyDictionary<string, string>? trying)
	{
		var legend = written.Where(entry => entry.Tile is not null).ToDictionary(entry => entry.Type, entry => entry.Tile!, StringComparer.Ordinal);
		foreach (var (type, tile) in (trying ?? new Dictionary<string, string>()).Take(MaxLegend))
			if (string.IsNullOrWhiteSpace(tile)) legend.Remove(type.ToLowerInvariant());
			else legend[type.ToLowerInvariant()] = tile.Trim().ToLowerInvariant();
		return legend;
	}

	/// <summary>How high each terrain type's ground is, with what a builder is <paramref name="trying"/> in place of what is written.</summary>
	private static Dictionary<string, int> Heights(IReadOnlyList<MapLegendDto> written, IReadOnlyDictionary<string, string>? trying)
	{
		var heights = written.Where(entry => entry.Height is not null).ToDictionary(entry => entry.Type, entry => entry.Height!.Value, StringComparer.Ordinal);
		foreach (var (type, height) in (trying ?? new Dictionary<string, string>()).Take(MaxLegend)) heights[type.ToLowerInvariant()] = MapSight.Height(height);
		return heights;
	}

	/// <summary>The effects of <paramref name="map"/> and the maps around it, the nearest map's of each name, in order of name.</summary>
	/// <param name="tried">What a builder is trying in place of the map's own.</param>
	/// <param name="edited">The reality they are trying it for; null for every one.</param>
	private async Task<IReadOnlyList<MapEffectText>> EffectsAsync(AnySharpObject map, IReadOnlyDictionary<string, string>? tried, string? shown, CancellationToken ct,
		string? edited = null)
	{
		var found = new Dictionary<string, MapEffectText>(StringComparer.Ordinal);
		var seen = new HashSet<int>();
		for (AnySharpObject? at = map; at is not null && seen.Count < MaxDepth && seen.Add(at.Object().DBRef.Number); at = await ParentMapAsync(at, ct))
		{
			var stored = (await OwnTextsAsync(at, EffectsAttribute, shown, MapEffectSpec.Most)).ToDictionary(effect => effect.Id);
			foreach (var (id, text) in seen.Count == 1 && tried is not null
				? await TriedAsync(at, tried)
				: stored.Values.Select(effect => (effect.Id, effect.Text)))
			{
				var held = stored.TryGetValue(id, out var own) && own.Text == text;
				found.TryAdd(id, new(id, text, at) { Stored = held, Attribute = held ? own.Attribute : "" });
			}
		}

		return [.. found.Values.OrderBy(effect => effect.Id, StringComparer.Ordinal).Take(MapEffectSpec.Most)];

		// What is tried stands for the tree it is for; the map's other tree for this reality stays, and the reality's own counts for more.
		async Task<IEnumerable<(string Id, string Text)>> TriedAsync(AnySharpObject at, IReadOnlyDictionary<string, string> texts)
		{
			var trying = texts.Where(effect => MapPaletteSpec.IsId(effect.Key) && effect.Value.Trim().Length > 0)
				.Select(effect => (Id: effect.Key.ToLowerInvariant(), Text: effect.Value.Trim())).ToList();
			if (shown is null) return trying;
			var others = (await LeavesAsync(at, [edited is null ? MapRealities.Branch(shown, EffectsAttribute) : EffectsAttribute], MapEffectSpec.Most))
				.Select(effect => (effect.Id, effect.Text)).ToList();
			var (over, under) = edited is null ? (others, trying) : (trying, others);
			return over.Concat(under.Where(effect => over.All(own => own.Id != effect.Id)));
		}
	}

	/// <summary>The palettes <paramref name="map"/> and the maps around it define, the nearest map's first; one that cannot be read is left out.</summary>
	private async Task<IReadOnlyDictionary<string, MapPaletteSpec>> PalettesAsync(AnySharpObject map, string? shown, CancellationToken ct)
	{
		var palettes = new Dictionary<string, MapPaletteSpec>(StringComparer.Ordinal);
		var seen = new HashSet<int>();
		for (AnySharpObject? at = map; at is not null && seen.Count < MaxDepth && seen.Add(at.Object().DBRef.Number); at = await ParentMapAsync(at, ct))
		{
			foreach (var written in await OwnTextsAsync(at, PalettesAttribute, shown, MapPaletteSpec.Most))
			{
				if (palettes.Count == MapPaletteSpec.Most) return palettes;
				if (MapPaletteSpec.Read(written.Text) is MapPaletteSpec palette) palettes.TryAdd(written.Id, palette);
			}
		}

		return palettes;
	}

	/// <summary>The pictures <paramref name="map"/> and the maps around it bring, the nearest map's of each id, in order of id; one that cannot be read is left out.</summary>
	/// <param name="tried">What a builder is trying in place of the map's own of the same id; empty text takes that away, so the one of a map around it shows.</param>
	private async Task<IReadOnlyList<MapOwnPicture>> PicturesAsync(AnySharpObject map, IReadOnlyDictionary<string, string>? tried, string? shown, CancellationToken ct)
	{
		var pictures = new SortedDictionary<string, MapOwnPicture>(StringComparer.Ordinal);
		var changed = (tried ?? new Dictionary<string, string>()).Where(picture => MapPaletteSpec.IsId(picture.Key)).Take(MapPictureSpec.Most * 2)
			.DistinctBy(picture => picture.Key.ToLowerInvariant()).ToDictionary(picture => picture.Key.ToLowerInvariant(), picture => picture.Value);
		foreach (var (id, text) in changed)
			if (MapPictureSpec.Read(text ?? "") is MapPictureSpec spec) pictures.TryAdd(id, new(id, spec));
		var seen = new HashSet<int>();
		for (AnySharpObject? at = map; at is not null && seen.Count < MaxDepth && seen.Add(at.Object().DBRef.Number); at = await ParentMapAsync(at, ct))
		{
			var own = seen.Count == 1;
			foreach (var (id, text, _) in await OwnTextsAsync(at, PicturesAttribute, shown, MapPictureSpec.Most))
				if (!(own && changed.ContainsKey(id)) && MapPictureSpec.Read(text) is MapPictureSpec spec) pictures.TryAdd(id, new(id, spec));
		}

		return [.. pictures.Values.Take(MapPictureSpec.Most)];
	}

	/// <summary>
	/// What each leaf of <paramref name="tree"/> on <paramref name="map"/> itself holds, by name in lower case, in order of
	/// name, and the attribute it is in. In reality <paramref name="shown"/> its branch's leaves take the place of the ordinary ones of their names.
	/// </summary>
	private Task<IReadOnlyList<(string Id, string Text, string Attribute)>> OwnTextsAsync(AnySharpObject map, string tree, string? shown, int most) =>
		LeavesAsync(map, Trees(tree, shown), most);

	/// <summary>The leaves of <paramref name="roots"/> on <paramref name="map"/>, a later root's in place of an earlier one's of that name.</summary>
	private async Task<IReadOnlyList<(string Id, string Text, string Attribute)>> LeavesAsync(AnySharpObject map, string[] roots, int most)
	{
		var leaves = new Dictionary<string, (string Id, string Text, string Attribute)>(StringComparer.Ordinal);
		foreach (var root in roots)
		{
			foreach (var attribute in await ChildrenAsync(map, $"{root}`*"))
			{
				var (id, text) = (attribute.LongName[(root.Length + 1)..].ToLowerInvariant(), attribute.Value.ToPlainText().Trim());
				if (!MapPaletteSpec.IsId(id) || text.Length == 0) continue;
				// An effect keeps the word, which leaves out one of the map around it too.
				if (roots[0] is PalettesAttribute or PicturesAttribute && root != roots[0] && MapRealities.IsNone(text)) leaves.Remove(id);
				else leaves[id] = (id, text, attribute.LongName);
			}
		}

		return [.. leaves.Values.OrderBy(leaf => leaf.Id, StringComparer.Ordinal).Take(most)];
	}

	/// <summary>Where the settings under <paramref name="tree"/> are for reality <paramref name="shown"/>, those that count for more later.</summary>
	private static string[] Trees(string tree, string? shown) => shown is null ? [tree] : [tree, MapRealities.Branch(shown, tree)];

	/// <summary>The attributes on <paramref name="map"/> itself that <paramref name="pattern"/> names, read as the map.</summary>
	private async Task<SharpAttribute[]> ChildrenAsync(AnySharpObject map, string pattern) =>
		await attributes.GetAttributePatternAsync(map, map, pattern, checkParents: false, IAttributeService.AttributePatternMode.Wildcard) is SharpAttribute[] found ? found : [];

	/// <param name="edited">The reality the settings are edited for: its own then are the map's own, over the ordinary ones.</param>
	/// <param name="rooms">Whether it is a map of rooms, which takes no tile set from the maps around it.</param>
	private async Task<MapTilesDto> TileSettingsAsync(AnySharpObject map, bool rooms, string? shown, string? edited, bool own, CancellationToken ct)
	{
		var set = await SetAsync(map, rooms, null, shown, ct);
		var (ordinary, alone) = (await LevelSetsAsync(map, null), shown is null ? [] : await LevelSetsAsync(map, shown));
		var settings = new MapTilesDto(set is null || IsPlain(set) ? null : set)
		{
			LevelSets = shown is null ? ordinary
				: MapTilesDto.Levels(alone, await OwnValueAsync(map, map, MapRealities.Branch(shown, TilesAttribute)) is { Length: > 0 } its ? its : null, ordinary),
		};
		if (!own) return settings;
		var above = await ParentMapAsync(map, ct);
		var ownSet = await OwnValueAsync(map, map, MapRealities.Branch(edited, TilesAttribute));
		var ordinarySet = edited is null ? "" : await OwnValueAsync(map, map, TilesAttribute);
		var under = above is null ? [] : (await EffectsAsync(above, null, shown, ct)).ToDictionary(effect => effect.Id, effect => effect.Text);
		if (edited is not null) foreach (var effect in await LeavesAsync(map, [EffectsAttribute], MapEffectSpec.Most)) under[effect.Id] = effect.Text;
		return settings with
		{
			OwnSet = ownSet.Length > 0 ? ownSet : null,
			OwnLevelSets = edited is null ? ordinary : alone,
			InheritedLevelSets = edited is null ? [] : ordinary,
			OwnPalette = await OwnSettingAsync(map, PaletteAttribute, shown) is { Length: > 0 } palette ? palette : null,
			OwnPalettes = [.. (await OwnTextsAsync(map, PalettesAttribute, shown, MapPaletteSpec.Most)).Select(palette => new MapOwnPaletteDto(palette.Id, palette.Text))],
			OwnPictures = [.. (await OwnTextsAsync(map, PicturesAttribute, shown, MapPictureSpec.Most)).Select(picture => new MapOwnPictureDto(picture.Id, picture.Text))],
			InheritedPictures = above is null ? [] : [.. (await PicturesAsync(above, null, shown, ct)).Select(picture => new MapOwnPictureDto(picture.Id, picture.Spec.Write()))],
			OwnEffects = [.. (await LeavesAsync(map, [MapRealities.Branch(edited, EffectsAttribute)], MapEffectSpec.Most)).Select(effect => new MapOwnEffectDto(effect.Id, effect.Text))],
			InheritedEffects = [.. under.OrderBy(effect => effect.Key, StringComparer.Ordinal)
				.Select(effect => new MapOwnEffectDto(effect.Key, MapEffectSpec.IsWritten(effect.Value) ? effect.Value : ""))],
			InheritedSet = ordinarySet.Length > 0 ? ordinarySet : above is null || rooms ? null : (await InheritedAsync(above, TilesAttribute, shown, ct))?.Value,
			Seed = Seed(await OwnSettingAsync(map, SeedAttribute, shown)),
			Land = await OwnSettingAsync(map, LandAttribute, shown) is { Length: > 0 } land ? land : null,
		};
	}

	private static bool IsPlain(string set) => MapTilesDto.IsPlain(set);

	/// <summary>The distance between rooms that <paramref name="value"/> sets; the ordinary one when it is none of <see cref="TileRoomsSpec.Spacings"/>.</summary>
	private static int Spacing(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var tiles) && TileRoomsSpec.Spacings.Contains(tiles) ? tiles : TileRoomsSpec.Spacing;

	private static int Seed(string value) => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seed) ? seed : 0;

	/// <summary>
	/// The value of setting <paramref name="name"/> on <paramref name="map"/>, or on the nearest map it is inside that sets it,
	/// which that is, and the attribute that holds it. On each map its branch for reality <paramref name="shown"/> comes first.
	/// </summary>
	private async Task<(string Value, AnySharpObject Holder, string Attribute)?> InheritedAsync(AnySharpObject map, string name, string? shown, CancellationToken ct)
	{
		var seen = new HashSet<int>();
		for (AnySharpObject? at = map; at is not null && seen.Count < MaxDepth && seen.Add(at.Object().DBRef.Number); at = await ParentMapAsync(at, ct))
			if (await SettingAsync(at, name, shown) is var (value, attribute)) return (value, at, attribute);
		return null;
	}

	/// <summary>Setting <paramref name="name"/> on <paramref name="map"/> itself, from its branch for reality <paramref name="shown"/> or else the ordinary one, and which.</summary>
	private async Task<(string Value, string Attribute)?> SettingAsync(AnySharpObject map, string name, string? shown)
	{
		foreach (var attribute in Trees(name, shown).Reverse())
			if (await OwnValueAsync(map, map, attribute) is { Length: > 0 } value) return (value, attribute);
		return null;
	}

	/// <summary><see cref="SettingAsync"/>'s value; empty when unset, or when the reality's branch takes it away.</summary>
	private async Task<string> OwnSettingAsync(AnySharpObject map, string name, string? shown) =>
		await SettingAsync(map, name, shown) is var (value, attribute) && !(attribute != name && name != TilesAttribute && MapRealities.IsNone(value)) ? value : "";

	/// <summary>
	/// Whether the map list shows <paramref name="map"/> to <paramref name="viewer"/>: they control it, a map source stores
	/// places on it, or a room or region on it is one they may see.
	/// </summary>
	private async Task<bool> ShownAsync(AnySharpObject viewer, AnySharpObject map, CancellationToken ct)
	{
		if (await permissions.Controls(viewer, map) || await LandAsync(map, null, ct) is not null) return true;
		await foreach (var member in mediator.CreateStream(new GetObjectsByZoneQuery(map.Object().DBRef), ct))
		{
			if (member.DBRef == map.Object().DBRef) continue;
			if (string.Equals(member.Type, "ROOM", StringComparison.OrdinalIgnoreCase))
			{
				if (await mediator.Send(new GetObjectNodeQuery(member.DBRef), ct) is AnySharpObject { IsRoom: true } room
					&& await VisibleAsync(viewer, room, ct)) return true;
			}
			else if (await MapAsync(viewer, member.DBRef.Number, ct) is not null) return true;
		}
		return false;
	}

	/// <summary><paramref name="map"/>'s places in reality <paramref name="shown"/>, from the first map source that stores them.</summary>
	private async Task<MapLand?> LandAsync(AnySharpObject map, string? shown, CancellationToken ct)
	{
		foreach (var source in sources ?? [])
		{
			if (await MapLand.OfAsync(source, map, shown, ct) is { } land) return land;
		}
		return null;
	}

	/// <summary>
	/// The connected players in each room of <paramref name="rooms"/> that <paramref name="viewer"/> may know are there, by
	/// room: ones <c>loc()</c> would find for them (<c>Can_Locate</c>), that they can see, and that have not hidden from
	/// <c>WHO</c>, unless they may examine them. At most <see cref="MaxPeople"/> players are looked at. One who is not in
	/// reality <paramref name="shown"/> is faded.
	/// </summary>
	private async Task<Dictionary<int, IReadOnlyList<MapPersonDto>>> PeopleAsync(AnySharpObject viewer, HashSet<int> rooms, string? shown, CancellationToken ct)
	{
		var people = new List<(int Room, MapPersonDto Person)>();
		await foreach (var (player, at) in ConnectedAsync(ct))
		{
			var room = at.Object().DBRef.Number;
			if (rooms.Contains(room) && await PersonAsync(viewer, player, shown, ct) is { } person) people.Add((room, person));
		}
		return ByRoom(people);
	}

	private static Dictionary<int, IReadOnlyList<MapPersonDto>> ByRoom(IEnumerable<(int Room, MapPersonDto Person)> people) =>
		people.GroupBy(entry => entry.Room, entry => entry.Person).ToDictionary(room => room.Key,
			room => (IReadOnlyList<MapPersonDto>)[.. room.OrderBy(person => person.Name, StringComparer.OrdinalIgnoreCase).ThenBy(person => person.Id, StringComparer.Ordinal)]);

	/// <summary>The players logged in, and the room each is in. At most <see cref="MaxPeople"/>.</summary>
	private async IAsyncEnumerable<(AnySharpObject Player, AnySharpObject Room)> ConnectedAsync([EnumeratorCancellation] CancellationToken ct)
	{
		var players = connections.GetAll()
			.Where(connection => connection.Ref is not null && connection.State == IConnectionService.ConnectionState.LoggedIn)
			.Select(connection => connection.Ref!.Value.Number)
			.Distinct()
			.Take(MaxPeople);
		await foreach (var number in players.WithCancellation(ct))
		{
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is not AnySharpObject { IsPlayer: true } player) continue;
			yield return (player, (await player.Where()).WithExitOption());
		}
	}

	/// <summary><paramref name="player"/> as <paramref name="viewer"/> may know of them; null when they may not know where they are.</summary>
	private async Task<MapPersonDto?> PersonAsync(AnySharpObject viewer, AnySharpObject player, string? shown, CancellationToken ct)
	{
		if (!await permissions.CanLocate(viewer, player) || !await permissions.CanSee(viewer, player)) return null;
		var id = player.Object().DBRef;
		if (await connections.IsPlayerHiddenAsync(id) && !await permissions.CanExamine(viewer, player)) return null;
		return new(id.ToString(), player.Object().Name)
		{
			You = id.Number == viewer.Object().DBRef.Number,
			Faded = shown is not null && layers is not null && !(await layers.TransmittedAsync(id, ct)).Contains(shown),
		};
	}

	/// <summary>What <paramref name="room"/>'s own <see cref="MarkAttribute"/> says it offers; null when it says nothing.</summary>
	private async Task<MapMarkDto?> MarkAsync(AnySharpObject room)
	{
		var (label, icon) = (await OwnValueAsync(room, room, MarkAttribute), await OwnValueAsync(room, room, $"{MarkAttribute}`ICON"));
		if (label.Length == 0) label = icon;
		if (label.Length == 0) return null;
		var tone = await OwnValueAsync(room, room, $"{MarkAttribute}`TONE");
		return new(label.Length > MapMarkDto.MaxLabel ? label[..MapMarkDto.MaxLabel] : label)
		{
			Icon = icon.Length > 0 ? icon : null,
			Tone = tone.Length > 0 ? tone : null,
		};
	}

	/// <summary>
	/// Who is where on map <paramref name="number"/>, and which of <paramref name="marks"/> are on rooms <paramref name="viewer"/> may see
	/// there, without reading the rest of the map. NotFound when it is no map they may see.
	/// </summary>
	/// <param name="marks">What packages mark rooms with, by room.</param>
	/// <param name="asked">The reality the map is drawn in, as <see cref="ReadAsync"/> has it.</param>
	public async Task<Found<MapNowDto>> NowAsync(AnySharpObject viewer, int number, IReadOnlyDictionary<int, IReadOnlyList<MapMarkDto>> marks, CancellationToken ct, string? asked = null)
	{
		if (await MapAsync(viewer, number, ct) is not { } map) return new NotFound();
		var (shown, perceived) = await ChoiceAsync(viewer, map, asked, ct);
		var land = await LandAsync(map, shown, ct);
		var inSight = land is not null && await land.InSightAsync(viewer, perceived, ct) is IReadOnlySet<(int X, int Y, int Level)> now ? now : null;
		var position = MapKinds.Parse(await OwnValueAsync(map, map, KindAttribute)) == MapKinds.Graph ? ImagePosition : Coordinates;
		var standing = new Dictionary<int, (bool OnMap, bool InSight)>();

		var people = new List<(int Room, MapPersonDto Person)>();
		await foreach (var (player, at) in ConnectedAsync(ct))
		{
			if ((await StandingAsync(at)).InSight && await PersonAsync(viewer, player, shown, ct) is { } person) people.Add((at.Object().DBRef.Number, person));
		}
		var marked = new Dictionary<int, IReadOnlyList<MapMarkDto>>();
		foreach (var (room, given) in marks)
		{
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef(room)), ct) is AnySharpObject { IsRoom: true } at && (await StandingAsync(at)).OnMap) marked[room] = given;
		}
		var where = (await viewer.Where()).WithExitOption();
		var here = where.Object().DBRef.Number;
		var present = ByRoom(people);
		return new MapNowDto((await StandingAsync(where)).OnMap ? $"#{here}" : null,
			[.. present.Keys.Union(marked.Keys).Order().Select(room => new MapRoomNowDto($"#{room}", present.GetValueOrDefault(room) ?? [], marked.GetValueOrDefault(room) ?? []))]);

		// Whether the map shows the viewer a room, and whether they see who is in it now.
		async Task<(bool OnMap, bool InSight)> StandingAsync(AnySharpObject room)
		{
			var id = room.Object().DBRef.Number;
			if (!standing.TryGetValue(id, out var known)) standing[id] = known = await StandsAsync(room);
			return known;
		}

		async Task<(bool OnMap, bool InSight)> StandsAsync(AnySharpObject room)
		{
			if (!room.IsRoom || await room.Object().Zone.WithCancellation(ct) is not AnySharpObject zone || zone.Object().DBRef != map.Object().DBRef
				|| !await VisibleAsync(viewer, room, ct)) return default;
			if (land is null || Level(PlacePosition(await OwnValueAsync(room, room, PlaceAttribute), map)) is not { } place) return (true, true);
			var hidden = await land.HiddenAsync(viewer, place.X, place.Y, place.Level, ct);
			if (hidden && await NumbersAsync(room, room, position, ct) is null) return default;
			// What a map keeps from characters who have not been there is kept here too.
			if (await land.SeenAsync(viewer, hidden ? [] : [place], ct) is IReadOnlySet<(int X, int Y, int Level)> seen && !seen.Contains(place)) return default;
			return (true, inSight is null || !hidden && inSight.Contains(place));
		}
	}

	/// <summary>
	/// The rooms <paramref name="viewer"/> may edit that no exit on the map leads to, and that an exit they can see leads to from a room
	/// off the map, such as the gate of a town with a map of its own.
	/// </summary>
	private async Task<HashSet<string>> EnteredFromOutsideAsync(AnySharpObject viewer,
		IReadOnlyList<(AnySharpObject Room, MapRoomDto Dto)> rooms, List<MapExitDto> exits, HashSet<int> onMap, CancellationToken ct)
	{
		var reached = exits.Where(exit => exit.Destination != exit.Source).Select(exit => exit.Destination).ToHashSet();
		var entered = new HashSet<string>();
		foreach (var (room, dto) in rooms.Where(entry => entry.Dto is { Editable: true, OnPlace: false } && !reached.Contains(entry.Dto.Id)))
			await foreach (var exit in mediator.CreateStream(new GetEntrancesQuery(room.Object().DBRef), ct))
			{
				if (onMap.Contains((await exit.Location.WithCancellation(ct)).Object().DBRef.Number)
					|| await exit.Object.IsGoingAsync() || !await VisibleAsync(viewer, new AnySharpObject(exit), ct)) continue;
				entered.Add(dto.Id);
				break;
			}

		return entered;
	}

	/// <summary>
	/// The rooms this map's exits lead to that are on no map, and that <paramref name="viewer"/> controls: the rooms a
	/// builder may add to it. At most <see cref="MaxNearby"/>, lowest-numbered first.
	/// </summary>
	private async Task<List<MapRoomDto>> NearbyAsync(AnySharpObject viewer, List<MapExitDto> exits, HashSet<int> onMap,
		CancellationToken ct)
	{
		var nearby = new List<MapRoomDto>();
		var candidates = exits
			.Where(exit => exit.Destination is not null && exit.DestinationMap is null)
			.Select(exit => Number(exit.Destination!))
			.Where(number => !onMap.Contains(number))
			.Distinct()
			.Order();
		foreach (var number in candidates)
		{
			if (nearby.Count == MaxNearby) break;
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is not AnySharpObject room || !room.IsRoom) continue;
			// A room zoned to a map is on that map already, whether or not the viewer may see the map.
			if (await room.Object().Zone.WithCancellation(ct) is AnySharpObject zone
				&& MapKinds.Parse(await OwnValueAsync(zone, zone, KindAttribute)) is not null) continue;
			if (!await permissions.Controls(viewer, room)) continue;
			nearby.Add(new($"#{number}", room.Object().Name, null, null) { Editable = true });
		}
		return nearby;
	}

	/// <summary>Where <paramref name="viewer"/> stands, and the map that is on when it is one they may see.</summary>
	public async Task<MapHereDto> HereAsync(AnySharpObject viewer, CancellationToken ct)
	{
		var where = (await viewer.Where()).Object();
		var map = await where.Zone.WithCancellation(ct) is AnySharpObject zone && await MapAsync(viewer, zone.Object().DBRef.Number, ct) is { } found
			? await SummaryAsync(viewer, found, ct)
			: null;
		return new($"#{where.DBRef.Number}", where.Name, map);
	}

	/// <summary>
	/// The fewest exits from where <paramref name="viewer"/> stands to room <paramref name="number"/>, over exits and rooms
	/// they may see, on any map or none; among equal routes, the one through lower-numbered exits. Locks are not
	/// tried: <c>walk</c> stops at one that refuses. NotFound when the room is not one they may see, or no route
	/// within <see cref="MaxRouteRooms"/> rooms reaches it.
	/// </summary>
	public async Task<Found<MapRouteDto>> RouteAsync(AnySharpObject viewer, int number, CancellationToken ct)
	{
		if (await RoomAsync(viewer, number, ct) is not AnySharpObject) return new NotFound();
		var start = (await viewer.Where()).Object().DBRef;
		if (start.Number == number) return new MapRouteDto([], null);

		var came = new Dictionary<int, (SharpExit Exit, AnySharpObject Room, int From)>();
		var queue = new Queue<DBRef>([start]);
		while (queue.Count > 0 && came.Count < MaxRouteRooms)
		{
			var at = queue.Dequeue();
			var exits = mediator.CreateStream(new GetExitsQuery(at), ct)
				.OrderBy(exit => exit.Object.DBRef.Number)
				.Where(async (exit, token) => await VisibleAsync(viewer, new AnySharpObject(exit), token)
					// A stale list entry must not route through an exit moved out of the room.
					&& (await exit.Location.WithCancellation(token)).Object().DBRef.Number == at.Number);
			await foreach (var exit in exits.WithCancellation(ct))
			{
				var reader = new AnySharpObject(await exit.Object.Owner.WithCancellation(ct));
				if (await LinkedRoomAsync(reader, exit, ct) is not { } room || !await VisibleAsync(viewer, room, ct)) continue;
				var next = room.Object().DBRef;
				if (next.Number == start.Number || !came.TryAdd(next.Number, (exit, room, at.Number))) continue;
				if (next.Number == number) return await StepsAsync(viewer, came, start.Number, number, ct);
				queue.Enqueue(next);
			}
		}
		return new NotFound();
	}

	/// <summary>Room <paramref name="number"/>, when it is a room <paramref name="viewer"/> may see.</summary>
	public async Task<Found<AnySharpObject>> RoomAsync(AnySharpObject viewer, int number, CancellationToken ct) =>
		number >= 0 && await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is AnySharpObject { IsRoom: true } room
			&& await VisibleAsync(viewer, room, ct)
			? room
			: new NotFound();

	private async Task<MapRouteDto> StepsAsync(AnySharpObject viewer,
		Dictionary<int, (SharpExit Exit, AnySharpObject Room, int From)> came, int start, int end, CancellationToken ct)
	{
		var path = new List<(SharpExit Exit, AnySharpObject Room, int From)>();
		for (var at = end; at != start; at = came[at].From) path.Insert(0, came[at]);

		var maps = new Dictionary<int, MapSummaryDto?>();
		var steps = new List<MapStepDto>(path.Count);
		var words = new List<string?>(path.Count);
		foreach (var (exit, room, from) in path)
		{
			MapSummaryDto? map = null;
			if (await room.Object().Zone.WithCancellation(ct) is AnySharpObject zone)
			{
				var zoneNumber = zone.Object().DBRef.Number;
				if (!maps.TryGetValue(zoneNumber, out map))
				{
					map = await MapAsync(viewer, zoneNumber, ct) is { } found ? await SummaryAsync(viewer, found, ct) : null;
					maps[zoneNumber] = map;
				}
			}
			steps.Add(new($"#{exit.Object.DBRef.Number}", exit.Object.Name, $"#{from}", $"#{room.Object().DBRef.Number}",
				room.Object().Name, map));
			words.Add(Word(exit.Object.Name, new AnySharpObject(exit).Aliases ?? []));
		}
		return new MapRouteDto(steps, words.Contains(null) ? null : "walk " + string.Join(' ', words));
	}

	/// <summary>
	/// What to type to take an exit in a <c>walk</c> line: its name, or its first alias with no space or double quote,
	/// or else its name in double quotes; null when it has no name <c>walk</c> can take.
	/// </summary>
	public static string? Word(string name, IEnumerable<string> aliases) =>
		new[] { name }.Concat(aliases)
			.Select(word => word.Trim())
			.FirstOrDefault(word => word.Length > 0 && !word.Any(letter => char.IsWhiteSpace(letter) || letter == '"'))
		?? (name.Trim() is { Length: > 0 } spaced && !spaced.Contains('"') ? $"\"{spaced}\"" : null);

	/// <summary>
	/// The region of <paramref name="regions"/> that <paramref name="where"/> is inside: up its zone, and that zone's zone,
	/// until one is zoned to <paramref name="map"/>. Null when its own zone is the map, or the chain never reaches it.
	/// </summary>
	private static async Task<string?> HereRegionAsync(SharpObject where, AnySharpObject map, List<MapRoomDto> regions,
		CancellationToken ct)
	{
		string? inside = null;
		var at = where;
		for (var step = 0; step < MaxDepth && await at.Zone.WithCancellation(ct) is AnySharpObject zone; step++)
		{
			if (zone.Object().DBRef == map.Object().DBRef) return regions.Any(region => region.Id == inside) ? inside : null;
			(inside, at) = ($"#{zone.Object().DBRef.Number}", zone.Object());
		}
		return null;
	}

	/// <summary>The names <paramref name="map"/> gives its levels, one <c>MAP`LEVEL`&lt;level&gt;</c> each; a blank one names nothing.</summary>
	private async Task<IReadOnlyDictionary<int, string>> LevelNamesAsync(AnySharpObject map, string? shown)
	{
		var names = new Dictionary<int, string>();
		foreach (var root in Trees(LevelAttribute, shown))
		{
			foreach (var attribute in await ChildrenAsync(map, $"{root}`*"))
			{
				var name = attribute.Value.ToPlainText().Trim();
				if (name.Length == 0 || !int.TryParse(attribute.LongName.AsSpan(root.Length + 1), NumberStyles.AllowLeadingSign,
					CultureInfo.InvariantCulture, out var level)) continue;
				if (root != LevelAttribute && MapRealities.IsNone(name)) names.Remove(level);
				else names[level] = name;
			}
		}
		return names;
	}

	/// <summary>
	/// The legend <paramref name="map"/> draws its rooms by: each <c>MAP`LEGEND`&lt;type&gt;`TONE</c>, <c>`ICON</c>,
	/// <c>`CHAR</c>, <c>`TILE</c>, <c>`SIGHT</c>, <c>`HEIGHT</c> and <c>`LABEL</c> on it, then on the map it is zoned to, and so up; a type takes all of them from the nearest map that
	/// names it. Each map's legend is read as that map. A type the map names itself also carries the entry the nearest
	/// map above it gives the type, which a client shows once the map's own is cleared. On each map, what its branch for reality
	/// <paramref name="shown"/> says of a type takes the place of the ordinary field of that name.
	/// </summary>
	private async Task<IReadOnlyList<MapLegendDto>> LegendAsync(AnySharpObject map, string? shown, CancellationToken ct)
	{
		var legend = new Dictionary<string, MapLegendDto>(StringComparer.Ordinal);
		var seen = new HashSet<int>();
		for (AnySharpObject? at = map; at is not null && legend.Count < MaxLegend && seen.Count < MaxDepth
			&& seen.Add(at.Object().DBRef.Number); at = await ParentMapAsync(at, ct))
		{
			var types = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
			foreach (var root in Trees(LegendAttribute, shown))
			{
				foreach (var attribute in await ChildrenAsync(at, $"{root}`*`*"))
				{
					var value = attribute.Value.ToPlainText().Trim();
					if (value.Length == 0 || attribute.LongName[(root.Length + 1)..].Split('`') is not [var name, var field]) continue;
					name = name.ToLowerInvariant();
					if (!types.TryGetValue(name, out var fields)) types[name] = fields = new(StringComparer.OrdinalIgnoreCase);
					if (root != LegendAttribute && MapRealities.IsNone(value)) fields.Remove(field);
					else fields[field] = value;
				}
			}
			foreach (var (type, fields) in types)
			{
				string? Field(string field) => fields.GetValueOrDefault(field);
				var entry = new MapLegendDto(type, Field("LABEL") ?? type, Field("TONE")?.ToLowerInvariant(), Field("ICON"))
				{
					Char = Field("CHAR"),
					Tile = Field("TILE")?.ToLowerInvariant(),
					// The game looks at the map alone for these, so what a map around it says does not count.
					Sight = seen.Count == 1 ? Field(MapSight.LegendSight)?.ToLowerInvariant() : null,
					Height = seen.Count == 1 && Field(MapSight.LegendHeight) is { } height ? MapSight.Height(height) : null,
					Inherited = seen.Count > 1,
				};
				legend[type] = legend.GetValueOrDefault(type) switch
				{
					null => entry,
					{ Inherited: false, Parent: null } own => own with { Parent = entry },
					var nearer => nearer,
				};
			}
		}
		return [.. legend.Values.OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase).Take(MaxLegend)];
	}

	/// <summary>The map <paramref name="map"/> is zoned to, when that holds a <c>MAP`KIND</c> of its own.</summary>
	private async Task<AnySharpObject?> ParentMapAsync(AnySharpObject map, CancellationToken ct)
		=> await map.Object().Zone.WithCancellation(ct) is AnySharpObject zone
			&& MapKinds.Parse(await OwnValueAsync(zone, zone, KindAttribute)) is not null
				? zone
				: null;

	/// <summary>Object <paramref name="number"/> when it holds its own <c>MAP`KIND</c> naming a kind, and <paramref name="viewer"/> may see it.</summary>
	private async Task<AnySharpObject?> MapAsync(AnySharpObject viewer, int number, CancellationToken ct)
	{
		if (number < 0 || await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is not AnySharpObject map) return null;
		return MapKinds.Parse(await OwnValueAsync(map, map, KindAttribute)) is not null && await VisibleAsync(viewer, map, ct)
			? map
			: null;
	}

	/// <summary>The map <paramref name="number"/>, or with <paramref name="unpublished"/> an object with no kind that <paramref name="viewer"/> may examine.</summary>
	private async Task<AnySharpObject?> MapAsync(AnySharpObject viewer, int number, bool unpublished, CancellationToken ct) =>
		await MapAsync(viewer, number, ct) ?? (unpublished ? await ExaminedAsync(viewer, number, ct) : null);

	/// <summary>Object <paramref name="number"/>, when <paramref name="viewer"/> may see it and examine it.</summary>
	private async Task<AnySharpObject?> ExaminedAsync(AnySharpObject viewer, int number, CancellationToken ct) =>
		await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is AnySharpObject found
			&& await VisibleAsync(viewer, found, ct) && await permissions.CanExamine(viewer, found)
			? found
			: null;

	private async Task<MapSummaryDto> SummaryAsync(AnySharpObject viewer, AnySharpObject map, CancellationToken ct)
	{
		var kind = MapKinds.Parse(await OwnValueAsync(map, map, KindAttribute)) ?? MapKinds.Graph;
		var parent = await map.Object().Zone.WithCancellation(ct) is AnySharpObject zone
			&& zone.Object().DBRef.Number is var number && number != map.Object().DBRef.Number
			&& await MapAsync(viewer, number, ct) is not null
				? $"#{number}"
				: null;
		return new($"#{map.Object().DBRef.Number}", map.Object().Name, kind, parent);
	}

	/// <summary>
	/// Where <paramref name="exit"/> leads, as far as <paramref name="viewer"/> may know: a room they can see, and the
	/// map it is on when that is another one. A variable or HOME link, or one the publisher cannot read, leads nowhere
	/// on the map, and the destination relation is never resolved for it.
	/// </summary>
	private async Task<(string? Room, string? Name, MapSummaryDto? Map)> DestinationAsync(AnySharpObject viewer,
		AnySharpObject publisher, SharpExit exit, AnySharpObject map, HashSet<int> onMap, HashSet<int> unseen, Dictionary<int, MapSummaryDto?> otherMaps,
		CancellationToken ct)
	{
		if (await LinkedRoomAsync(publisher, exit, ct) is not { } room) return (null, null, null);
		var number = room.Object().DBRef.Number;
		var name = room.Object().Name;
		if (onMap.Contains(number)) return ($"#{number}", name, null);
		if (unseen.Contains(number)) return (null, null, null);
		if (!await VisibleAsync(viewer, room, ct)) return (null, null, null);
		if (await room.Object().Zone.WithCancellation(ct) is not AnySharpObject zone
			|| zone.Object().DBRef.Number == map.Object().DBRef.Number) return ($"#{number}", name, null);
		var zoneNumber = zone.Object().DBRef.Number;
		if (!otherMaps.TryGetValue(zoneNumber, out var other))
		{
			other = await MapAsync(viewer, zoneNumber, ct) is { } found ? await SummaryAsync(viewer, found, ct) : null;
			otherMaps[zoneNumber] = other;
		}
		return ($"#{number}", name, other);
	}

	/// <summary>A place as the store counts it; null for none.</summary>
	private static (int X, int Y, int Level)? Level(double[]? place) => place is [var x, var y, var level, ..] ? ((int)x, (int)y, (int)level) : null;

	/// <summary>
	/// The room <paramref name="exit"/> is linked to, as <paramref name="reader"/> may know it; null for a variable or HOME
	/// link, one the reader cannot read, or a link to something other than a room. The destination relation is never
	/// resolved for a variable or HOME link.
	/// </summary>
	private async Task<AnySharpObject?> LinkedRoomAsync(AnySharpObject reader, SharpExit exit, CancellationToken ct)
	{
		var marker = await attributes.GetAttributeAsync(reader, new AnySharpObject(exit), "_LINKTYPE",
			IAttributeService.AttributeMode.Read, parent: false);
		if (marker is Error<string>) return null;
		if (marker is SharpAttribute[] { Length: > 0 } chain
			&& chain[^1].Value.ToPlainText().Trim().ToLowerInvariant() is "variable" or "home") return null;
		if (await exit.Home.WithCancellation(ct) is not AnySharpContainer destination) return null;
		var room = destination.WithExitOption();
		return room.IsRoom ? room : null;
	}

	/// <summary>Whether <paramref name="viewer"/> perceives <paramref name="target"/>, and it is not DARK or they may examine it.</summary>
	private async Task<bool> VisibleAsync(AnySharpObject viewer, AnySharpObject target, CancellationToken ct) =>
		await reality.CanPerceiveAsync(viewer.Object().DBRef, target.Object().DBRef, ct)
		&& (!await target.IsDark() || await permissions.CanExamine(viewer, target));

	/// <summary>The value of <paramref name="name"/> stored on <paramref name="target"/> itself, read as <paramref name="reader"/>; empty when unset or unreadable.</summary>
	private async Task<string> OwnValueAsync(AnySharpObject reader, AnySharpObject target, string name)
		=> await attributes.GetAttributeAsync(reader, target, name, IAttributeService.AttributeMode.Read, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
			? chain[^1].Value.ToPlainText().Trim()
			: string.Empty;

	/// <summary>
	/// A room's banner, else its picture, as <paramref name="viewer"/> may read them: an owner who makes one private keeps
	/// it off the map. Null when there is neither.
	/// </summary>
	private async Task<string?> PictureAsync(AnySharpObject viewer, AnySharpObject room)
	{
		foreach (var name in PictureAttributes)
		{
			if (await OwnValueAsync(viewer, room, name) is { Length: > 0 } url) return url;
		}

		return null;
	}

	/// <summary>
	/// The numbers in <paramref name="names"/> on <paramref name="target"/>, as gmcp reads coordinates: a missing one
	/// is 0, and with none set, or one that is not a number, there are none.
	/// </summary>
	private async Task<double[]?> NumbersAsync(AnySharpObject reader, AnySharpObject target, IReadOnlyList<string> names,
		CancellationToken ct)
	{
		var values = new string[names.Count];
		for (var i = 0; i < values.Length; i++)
		{
			ct.ThrowIfCancellationRequested();
			values[i] = await OwnValueAsync(reader, target, names[i]);
		}
		if (values.All(string.IsNullOrEmpty)) return null;
		var axes = new double[values.Length];
		for (var i = 0; i < values.Length; i++)
		{
			if (values[i].Length == 0) continue;
			if (!double.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out axes[i]) || !double.IsFinite(axes[i])) return null;
		}
		return axes;
	}

	/// <summary>
	/// The position in a room's <see cref="PlaceAttribute"/>, <c>#map:created/x,y,z</c>, when the place is on
	/// <paramref name="map"/>; null for a place on another map or a value that is no place.
	/// </summary>
	private static double[]? PlacePosition(string place, AnySharpObject map)
	{
		var slash = place.IndexOf('/');
		if (slash < 1 || place[0] != '#') return null;
		var id = place[1..slash].Split(':');
		if (!int.TryParse(id[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number != map.Object().DBRef.Number) return null;
		if (id.Length > 1 && (!long.TryParse(id[1], NumberStyles.None, CultureInfo.InvariantCulture, out var created)
			|| created != map.Object().CreationTime)) return null;
		var axes = place[(slash + 1)..].Split(',');
		if (axes.Length != 3) return null;
		var position = new double[3];
		for (var i = 0; i < 3; i++)
		{
			if (!int.TryParse(axes[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var axis)) return null;
			position[i] = axis;
		}
		return position;
	}

	/// <summary>The smallest a room's side may be, in cells: a tile set with walls draws a room under 1 smaller than the others.</summary>
	private const double LeastRoom = 0.25;

	/// <summary>A size: each side at least <paramref name="least"/>, a missing one as 1.</summary>
	private static double[]? Positive(double[]? size, double least = 1) => size?.Select(side => side <= 0 ? 1 : Math.Max(side, least)).ToArray();

	private static int Number(string dbref) => int.Parse(dbref.AsSpan(1), CultureInfo.InvariantCulture);
}

/// <summary>A tile set, seed and effects to draw a map with in place of its own; null for any leaves the map's.</summary>
/// <param name="Items">What stands on single places of the level drawn, over what is there.</param>
/// <param name="Pictures">Pictures the map is to bring, as written, beside those it has.</param>
/// <param name="Types">What terrain types are to be drawn as, in place of what its legend says; empty text for as the set decides.</param>
/// <param name="Ground">The terrain a builder's plan paints.</param>
/// <param name="Rooms">What rooms are to be drawn as, by dbref, in place of their <c>MAP`TILE</c>; empty text lets the room's type decide.</param>
/// <param name="Spacing">How many tiles apart the rooms are to be.</param>
/// <param name="Heights">How high the ground of terrain types is to be, as numbers, in place of what its legend says; empty text for level 0.</param>
public readonly record struct MapLook(string? Set, int? Seed, IReadOnlyDictionary<string, string>? Effects = null, string? Edge = null,
	IReadOnlyList<MapItemSpot>? Items = null, IReadOnlyDictionary<string, string>? Pictures = null, IReadOnlyDictionary<string, string>? Types = null, MapGround? Ground = null,
	IReadOnlyDictionary<string, string>? Rooms = null, int? Spacing = null, IReadOnlyDictionary<string, string>? Heights = null)
{
	/// <summary>What of it shows where <paramref name="own"/>, named as the ordinary attributes, are set for the reality on show.</summary>
	/// <param name="level">The level drawn.</param>
	public MapLook Under(IReadOnlyList<string> own, int level) => this with
	{
		Set = own.Contains(WorldMapReader.TilesAttribute) || own.Contains(WorldMapReader.LevelTiles(level)) ? null : Set,
		Seed = own.Contains(WorldMapReader.SeedAttribute) ? null : Seed,
		Spacing = own.Contains(WorldMapReader.SpacingAttribute) ? null : Spacing,
		Rooms = own.Contains(WorldMapReader.StreetsAttribute) ? Rooms?.Where(room => room.Key != MapRoomKeys.Streets).ToDictionary() : Rooms,
		Pictures = Pictures?.Where(picture => !own.Contains($"{WorldMapReader.PicturesAttribute}`{picture.Key.ToUpperInvariant()}")).ToDictionary(),
		Types = Types?.Where(type => !own.Contains($"{WorldMapReader.LegendAttribute}`{type.Key.ToUpperInvariant()}`TILE")).ToDictionary(),
		Heights = Heights?.Where(type => !own.Contains($"{WorldMapReader.LegendAttribute}`{type.Key.ToUpperInvariant()}`{MapSight.LegendHeight}")).ToDictionary(),
	};
}

/// <summary>Which buildings of a map of rooms are drawn without a roof, besides the one the viewer is in.</summary>
/// <param name="Rooms">Any room of each, by dbref.</param>
/// <param name="All">Whether every one of them is.</param>
public readonly record struct MapOpen(IReadOnlyList<string>? Rooms, bool All = false)
{
	/// <summary>The most rooms one request names.</summary>
	private const int Most = 64;

	/// <summary>Reads <paramref name="text"/>: rooms with commas between them, or <see cref="MapBuildingDto.All"/>.</summary>
	public static MapOpen Read(string? text) =>
		string.Equals(text?.Trim(), MapBuildingDto.All, StringComparison.OrdinalIgnoreCase) ? new(null, true)
		: new(text?.Split(',', Most + 1, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(Most).ToList());

	/// <summary>The rooms of <paramref name="map"/> whose buildings are open. A room is the one of its number, with its creation time or without.</summary>
	public IReadOnlySet<string> In(MapDto map)
	{
		if (All) return map.Rooms.Select(room => room.Id).ToHashSet();
		var numbers = (Rooms ?? []).Append(map.Here ?? "").Select(Number).ToHashSet(StringComparer.Ordinal);
		return map.Rooms.Select(room => room.Id).Where(id => numbers.Contains(Number(id))).ToHashSet();

		static string Number(string room) => room.Split(':')[0];
	}
}

/// <summary>An effect as written on a map.</summary>
/// <param name="Holder">The map it is on: this one or one around it.</param>
public sealed record MapEffectText(string Id, string Text, AnySharpObject Holder)
{
	/// <summary>Whether that map holds it, rather than a builder trying it: only then is softcode run for it.</summary>
	public bool Stored { get; init; }

	/// <summary>The attribute of <see cref="Holder"/> that holds it, when <see cref="Stored"/>.</summary>
	public string Attribute { get; init; } = "";
}

/// <summary>A stored map's places as they are in one reality.</summary>
/// <param name="Reality">The reality's layer; null for the ordinary land, which is all a source that keeps no realities has.</param>
/// <param name="Space">The space they are in and how far they reach there.</param>
public sealed record MapLand(IWorldMapSource Source, AnySharpObject Map, string? Reality, MapSpaceDto Space)
{
	/// <summary><paramref name="map"/>'s places from <paramref name="source"/>; null when it does not store them.</summary>
	public static async ValueTask<MapLand?> OfAsync(IWorldMapSource source, AnySharpObject map, string? reality, CancellationToken ct) =>
		await (source is IWorldMapRealitySource realities ? realities.SpaceAsync(map, reality, ct) : source.SpaceAsync(map, ct)) is MapSpaceDto space
			? new(source, map, reality, space)
			: null;

	private MapGround? _planned;

	/// <summary>The same map with the terrain of a builder's plan.</summary>
	public MapLand With(MapGround ground) => this with { Space = ground.Over(Space), _planned = ground };

	/// <summary>The places of <paramref name="window"/>, marking those that are otherwise in another of <paramref name="perceived"/>.</summary>
	public async ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, MapWindow window, IReadOnlyList<string> perceived, CancellationToken ct)
	{
		var cells = Source is IWorldMapRealitySource realities
			? await realities.CellsAsync(viewer, Map, window, Reality, [.. perceived.Where(layer => layer != Reality)], ct)
			: await Source.CellsAsync(viewer, Map, window, ct);
		return _planned?.Over(cells) ?? cells;
	}

	/// <summary>What the room lent to a place is called there, where that is not its own name; NotFound when it is.</summary>
	public ValueTask<Found<string>> LentNameAsync(int x, int y, int level, CancellationToken ct) =>
		Source is IWorldMapRealitySource realities ? realities.LentNameAsync(Map, x, y, level, Reality, ct) : new(new NotFound());

	/// <summary>Those of <paramref name="places"/> the viewer has seen on a map they explore; NotFound when it shows them everything.</summary>
	public ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> SeenAsync(AnySharpObject viewer, IReadOnlyCollection<(int X, int Y, int Level)> places, CancellationToken ct) =>
		Source is IWorldMapRealitySource realities ? realities.SeenAsync(viewer, Map, Reality, places, ct) : new(new NotFound());

	/// <summary>The places <paramref name="viewer"/> sees now on a map they explore, in any of <paramref name="perceived"/>; NotFound when it shows them everything.</summary>
	public ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> InSightAsync(AnySharpObject viewer, IReadOnlyList<string> perceived, CancellationToken ct) =>
		Source is IWorldMapRealitySource realities ? realities.InSightAsync(viewer, Map, perceived, ct) : new(new NotFound());

	/// <summary>Whether a place is hidden from <paramref name="viewer"/>.</summary>
	public ValueTask<bool> HiddenAsync(AnySharpObject viewer, int x, int y, int level, CancellationToken ct) =>
		Source is IWorldMapRealitySource realities
			? realities.HiddenAsync(viewer, Map, x, y, level, Reality, ct)
			: Source.HiddenAsync(viewer, Map, x, y, level, ct);
}

/// <summary>A picture a map brings itself, and the id its places name it by.</summary>
public sealed record MapOwnPicture(string Id, MapPictureSpec Spec);

/// <summary>A stored map drawn with a tile set.</summary>
/// <param name="Set">The set it names, <c>package/set</c>, installed or not.</param>
/// <param name="PaletteFrom">The map, this one or one around it, whose <see cref="PaletteAttribute"/> picks the palette; null when none does.</param>
/// <param name="Seed">Its <see cref="WorldMapReader.SeedAttribute"/>, 0 when unset.</param>
/// <param name="Legend">The ground or way of the set each terrain type is drawn as, where the legend says so.</param>
/// <param name="Palettes">The palettes it and the maps around it define, by id.</param>
/// <param name="Effects">What lies over its pictures, on any level.</param>
public sealed record TiledMap(AnySharpObject Map, MapLand Land, string Set, AnySharpObject? PaletteFrom, int Seed,
	IReadOnlyDictionary<string, string> Legend, IReadOnlyDictionary<string, MapPaletteSpec> Palettes,
	IReadOnlyList<MapEffectText> Effects)
{
	/// <summary>The attribute that picks the palette: <see cref="WorldMapReader.PaletteAttribute"/>, or its place in a reality's branch.</summary>
	public string PaletteAttribute { get; init; } = WorldMapReader.PaletteAttribute;

	/// <summary>The space its places are in and how far they reach.</summary>
	public MapSpaceDto Space => Land.Space;

	/// <summary>The pictures it and the maps around it bring themselves, in order of id.</summary>
	public IReadOnlyList<MapOwnPicture> Pictures { get; init; } = [];

	/// <summary>The maps inside it that the viewer may see, each at its place.</summary>
	public IReadOnlyList<MapRoomDto> Regions { get; init; } = [];

	/// <summary>Those of <see cref="Regions"/> with a picture, on the level drawn.</summary>
	public IReadOnlyList<MapRegionSpot> Spots { get; init; } = [];

	/// <summary>How high the ground of terrain types is; 0 for one that is not listed.</summary>
	public IReadOnlyDictionary<string, int> Heights { get; init; } = new Dictionary<string, int>();

	/// <summary>Whether some of it is what a builder is trying, who may edit the map.</summary>
	public bool Tried { get; init; }

	/// <summary>What a builder is trying on single places of the level drawn, in place of what stands there.</summary>
	public IReadOnlyDictionary<(int X, int Y), MapItemSpot> TriedItems { get; init; } = new Dictionary<(int X, int Y), MapItemSpot>();

	/// <summary>The effect a builder is trying for the ground past the edge, in place of the map's, or <c>none</c>; null for the map's.</summary>
	public string? TriedEdge { get; init; }
}
