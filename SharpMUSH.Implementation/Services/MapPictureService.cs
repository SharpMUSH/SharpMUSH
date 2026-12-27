using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The World map's pictures: which cover a window of a map for a viewer, and each one drawn when it is first asked for. A
/// picture is made only from the places as that viewer may see them, so two viewers who see the same land share one, and
/// one who sees less is sent another.
/// </summary>
public sealed partial class MapPictureService(
	TileMapService tiles,
	MapPictureStore store,
	IAttributeService attributes,
	MapEffectCatalog catalog,
	MapSoftcode softcode,
	ILogger<MapPictureService> logger)
{
	/// <summary>The width and height of a picture's frame, in pixels.</summary>
	public const int Side = MapPicturesDto.PictureSide;

	/// <summary>Raised when the same places would be drawn differently, so pictures kept from before are not used.</summary>
	private const int DrawingVersion = 18;

	/// <summary>How many listed pictures are remembered for the browser to ask for; past it, the oldest are listed again.</summary>
	private const int MaxRecipes = 4096;

	/// <summary>How many places past the edge of the land a viewer has seen their ground is still drawn, under the cover of unexplored land. A shore is never wider than this.</summary>
	private const int Onward = 2;

	private readonly ConcurrentDictionary<string, Func<byte[]>> _recipes = new(StringComparer.Ordinal);
	/// <summary>The walls in a listed picture, by its name. They take as long to find as the picture to draw.</summary>
	private readonly ConcurrentDictionary<string, IReadOnlyList<int>> _walls = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _listed = new();

	private sealed record Recipe(TileSet Set, TileLattice Lattice, TileGrid Grid, int Seed, int X, int Y, bool Apart, Fill? Fill)
	{
		/// <summary>The rooms of open buildings in this picture, drawn over it; null for none.</summary>
		public Recipe? Rooms { get; init; }

		/// <summary>The page that the colours of <see cref="Rooms"/> are on.</summary>
		public int RoomsPage { get; init; }

		/// <summary>
		/// How many pixels further south its set shows the floor than where it goes. The rooms of an open building with solid walls are as much further north as
		/// those are high, so that the walls stand on their own places, as the building's walls do when its roof is on.
		/// </summary>
		public int Down { get; init; }

		public IEnumerable<TileThing> Things() =>
			TileDrawing.Things(Set, Lattice, Grid, Seed, X * Side, Y * Side + Down, Side, Side).Select(thing => thing with { Y = thing.Y - Down });

		/// <summary>The walls between rooms, as <see cref="TileDrawing.Solids"/> gives them.</summary>
		public IReadOnlyList<int> Walls()
		{
			var parts = TileDrawing.Solids(Set, Lattice, Grid, Seed, X * Side, Y * Side + Down, Side, Side, Fill is { } fill ? (fill.Left, fill.Top, fill.Right, fill.Bottom) : null);
			return Down == 0 ? parts : [.. parts.Select((number, at) => at % 5 == 1 ? number - Down : number)];
		}

		/// <summary>What of the picture is inside the edge, in its own pixels; null for all of it.</summary>
		public (int Left, int Top, int Right, int Bottom)? Cut { get; } =
			Fill is not { } fill || fill.Left <= X * Side && fill.Top <= Y * Side && fill.Right >= (X + 1) * Side && fill.Bottom >= (Y + 1) * Side ? null
			: (Math.Max(0, fill.Left - X * Side), Math.Max(0, fill.Top - Y * Side), Math.Min(Side, fill.Right - X * Side), Math.Min(Side, fill.Bottom - Y * Side));

		public TilePicture Draw()
		{
			var drawn = TileDrawing.Draw(Set, Lattice, Grid, Seed, X * Side, Y * Side + Down, Side, Side, Apart);
			if (Cut is var (left, top, right, bottom)) drawn = drawn.Within(Side, left, top, right, bottom);
			return Rooms is null ? drawn : drawn.Under(Rooms.Draw(), Side, Side, Set.Smooth ? 0 : RoomsPage);
		}
	}

	/// <summary>The ground where a map has no place, as its set draws it, and the box it goes to, in pixels.</summary>
	private readonly record struct Fill(int Code, int Left, int Top, int Right, int Bottom, int Height)
	{
		public bool Holds(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

		/// <summary>Whether any of picture (<paramref name="x"/>, <paramref name="y"/>) is in the box.</summary>
		public bool Touches(int x, int y) => x * Side < Right && (x + 1) * Side > Left && y * Side < Bottom && (y + 1) * Side > Top;
	}

	/// <summary>The light and smoke that what stands in some pictures gives.</summary>
	private sealed class Given
	{
		public HashSet<(TileGlowSpec Glow, int X, int Y)> Flames { get; } = [];
		public HashSet<TileSmoke> Smokes { get; } = [];

		public void Add(Recipe of)
		{
			bool Holds(int x, int y) => of.Fill?.Holds(x, y) ?? true;
			Flames.UnionWith(TileDrawing.Flames(of.Set, of.Lattice, of.Grid, of.Seed, of.X * Side, of.Y * Side + of.Down, Side, Side).Select(flame => flame with { Y = flame.Y - of.Down }).Where(flame => Holds(flame.X, flame.Y)));
			Smokes.UnionWith(TileDrawing.Smokes(of.Set, of.Lattice, of.Grid, of.Seed, of.X * Side, of.Y * Side + of.Down, Side, Side).Select(smoke => smoke with { Y = smoke.Y - of.Down }).Where(smoke => Holds(smoke.X, smoke.Y)));
		}
	}

	/// <summary>
	/// Map <paramref name="number"/> as <paramref name="viewer"/> may see it, and the tile set that draws it. A map of rooms has the
	/// places its set lays out for <paramref name="level"/>. Null when there is nothing to draw.
	/// </summary>
	/// <param name="change">Takes the rooms of a map of rooms and returns them as they are to be drawn; null to draw them as they are.</param>
	/// <param name="open">The rooms whose buildings are to be open besides the one the viewer is in.</param>
	private async Task<TiledRooms?> TiledAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapLook look, int level, string? reality, CancellationToken ct,
		Func<RoomMapSource, TileSet, ValueTask<RoomMapSource>>? change = null, MapOpen open = default)
	{
		if (await reader.TiledAsync(viewer, number, look, ct, reality, level) is not TiledMap map || await tiles.FindAsync(map.Set) is not TileSet set) return null;
		var regions = MapRegionSpot.Of(map, set, level);
		if (map.Land.Source is not RoomMapSource rooms) return new(map with { Spots = regions }, set);
		if (set.Spec.Rooms is null) return null;
		if (change is not null) rooms = await change(rooms, set);
		var key = map.Set.ToLowerInvariant();
		// Without a set for the rooms in them, the buildings keep their roofs.
		var inside = await InsideAsync(set, key);
		var (laid, space) = rooms.On(level, set, key, map.Legend, map.Seed, inside is null ? null : open.In(rooms.Rooms), regions: regions);
		if (laid.IsCellar && regions.Count == 0 && inside is var (rock, cellar, _))
		{
			// The set for the rooms puts them in rock; the town's own would put lawn and trees around them.
			var (dug, around) = rooms.On(level, rock, cellar, map.Legend, map.Seed);
			return new(Drawn(dug, around), rock);
		}

		var drawn = Drawn(laid, space) with { Spots = regions };
		if (inside is not var (within, name, page) || laid.Buildings.Where(building => building.Open).SelectMany(building => building.Rooms).ToHashSet() is not { Count: > 0 } shown)
			return new(drawn, set) { Buildings = laid.Buildings };
		var (furnished, _) = rooms.On(level, within, name, map.Legend, map.Seed, within: shown);
		return new(drawn, set) { Buildings = laid.Buildings, Inside = new(Drawn(furnished, space) with { TriedItems = new Dictionary<(int X, int Y), MapItemSpot>() }, within, page) };

		// The legend has already been applied to the rooms, and does not apply to the streets and houses between them.
		TiledMap Drawn(RoomMapSource source, MapSpaceDto over) => map with { Land = map.Land with { Source = source, Space = over }, Legend = new Dictionary<string, string>(), Heights = new Dictionary<string, int>() };
	}

	/// <summary>A map and the set that draws it.</summary>
	private sealed record TiledRooms(TiledMap Map, TileSet Set)
	{
		public IReadOnlyList<PlanBuilding> Buildings { get; init; } = [];

		/// <summary>The rooms of the open buildings alone; null when none is open.</summary>
		public TiledInside? Inside { get; init; }
	}

	/// <summary>The rooms of open buildings, the set that draws them and the page its colours are on.</summary>
	private sealed record TiledInside(TiledMap Map, TileSet Set, int Page);

	/// <summary>
	/// The set that draws the rooms of <paramref name="set"/>'s buildings, what maps name it by, and the page its colours are on. Null when the set names
	/// none, it is not installed, or its pictures cannot lie over the set's own.
	/// </summary>
	private async Task<(TileSet Set, string Key, int Page)?> InsideAsync(TileSet set, string key)
	{
		if (set.InsideOf(key) is not { } name) return null;
		return await tiles.LenderAsync(name) is var (inside, page) && set.Suits(inside) ? (inside, name, page) : null;
	}

	/// <summary>
	/// The pictures that hold any place of <paramref name="window"/> on map <paramref name="number"/>, leaving out those with
	/// nothing to draw. NotFound when it is no map of places <paramref name="viewer"/> may see, or no installed tile set
	/// draws it.
	/// </summary>
	/// <param name="detail">
	/// How many pixels of the viewer's screen a place takes: the set is drawn at the smallest size that is at least as large,
	/// or a smaller one when the window would take more than <see cref="MapPicturesDto.MaxPictures"/>. 0 for the smallest.
	/// </param>
	/// <param name="look">What a builder is trying on the map before setting it.</param>
	/// <param name="apart">Lists what stands on the ground beside the pictures, instead of drawing it in them.</param>
	/// <param name="reality">The reality to draw it in, as <see cref="WorldMapReader.ReadAsync"/> has it.</param>
	/// <param name="open">The rooms whose buildings are drawn without a roof, besides the building the viewer is in.</param>
	public Task<Found<MapPicturesDto>> ListAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapWindow window, int detail,
		MapLook look, bool apart, CancellationToken ct, string? reality = null, MapOpen open = default) => ListAsync(reader, viewer, number, window, detail, look, apart, reality, open, 0, ct);

	/// <param name="over">How many floors this one is seen through.</param>
	private async Task<Found<MapPicturesDto>> ListAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapWindow window, int detail,
		MapLook look, bool apart, string? reality, MapOpen open, int over, CancellationToken ct)
	{
		if (await TiledAsync(reader, viewer, number, look, window.Level, reality, ct, open: open) is not { } tiled) return new NotFound();
		var (map, found) = tiled;
		var plan = map.Land.Source as RoomMapSource;
		window = plan?.Whole(window) ?? window;
		var effects = await EffectsAsync(map, window.Level, viewer, ct);
		// Where every level is drawn, the rock around the rooms of a cellar would show through the ground floor as a dark square.
		var hollow = apart && plan is { IsBuried: true };
		var edge = map.TriedEdge is not { } tried ? hollow ? MapEdge.Of(effects) : EdgeOf(map, effects) : MapEffectSpec.Read(tried, await catalog.KindsAsync()) is MapEffectSpec trying ? MapEdge.Of([trying]) : null;
		if (Fitted(found, map.Space.Kind, window, detail, edge?.Reach + 1 ?? 0) is not var (set, lattice, box)) return new NotFound();

		var fill = Filled(map, set, lattice, edge);
		var lending = new MapLending(map, set, map.Spots, tiles, ct);
		var reach = fill is null && !apart ? await ReachAsync(map, set, lattice, lending, viewer, window.Level, ct) : null;
		if (reach is { } past) box = Widened(box, lattice.Bounds(map.Space, 0), past);
		var pictures = new List<MapPictureDto>();
		var (things, furniture) = (new List<TileThing>(), new List<TileThing>());
		var walls = new List<int>();
		var slopes = new HashSet<TileSlope>();
		var given = new Given();
		var regions = new List<MapRegionPictureDto>();
		// Nothing covers the unexplored land of a floor seen through another, so none is drawn there.
		var (land, places, _) = await LandAsync(map, set, lattice, lending, viewer, window.Level, Area.Of(box), fill, ct, hollow ? place => new(plan!.IsRock(place.X, place.Y) ? null : place) : null, onward: over == 0, regions: regions);
		var composed = lending.Set;
		var rooms = land is null || tiled.Inside is not { } inside ? null : await FurnishedAsync(inside, set, lattice, viewer, window.Level, Area.Of(box), ct);
		if (rooms is not null) given.Flames.UnionWith(rooms.Lights);
		for (var y = box.Top; land is not null && y <= box.Bottom; y++)
		{
			for (var x = box.Left; x <= box.Right; x++)
			{
				if (fill?.Touches(x, y) == false || Part(land, set, composed, lattice, Area.Of((x, y, x, y))) is not var (with, grid)) continue;
				var recipe = new Recipe(with, lattice, grid, map.Seed, x, y, apart, fill)
				{
					Rooms = rooms?.At(Area.Of((x, y, x, y))) is var (furnished, floor) ? new(furnished, lattice, floor, map.Seed, x, y, apart, null) { Down = apart ? TileDrawing.Tall(furnished, lattice) : 0 } : null,
					RoomsPage = rooms?.Page ?? 0,
				};
				var contents = Contents(recipe);
				pictures.Add(new(x, y, List(contents, () => tiles.Write(recipe.Draw(), set.Smooth))));
				if (apart) walls.AddRange(Walls(contents, recipe.Rooms ?? recipe));
				if (apart)
				{
					things.AddRange(TileDrawing.Things(with, lattice, grid, map.Seed, x * Side, y * Side, Side, Side).Where(thing => fill?.Holds(thing.X, thing.Y) ?? true));
					slopes.UnionWith(TileDrawing.Slopes(with, lattice, grid, map.Seed, x * Side, y * Side, Side, Side));
				}

				if (apart && recipe.Rooms is { } within) furniture.AddRange(within.Things());
				given.Add(recipe);
				if (recipe.Rooms is { } lamps) given.Add(lamps);
			}
		}

		if (apart && rooms is not null)
		{
			furniture.AddRange(TileDrawing.StreetDoors(rooms.Set, lattice, tiled.Buildings.Where(building => building.Open).SelectMany(building => building.Doors))
				.Where(door => door.X >= box.Left * Side && door.X < (box.Right + 1) * Side && door.Y >= box.Top * Side && door.Y < (box.Bottom + 1) * Side));
		}

		var laid = MapEffects.Of(effects, set, lattice, places, given.Flames, given.Smokes, () => Sheet(set, set.SkySheet, "sky"), Brought);
		Forget();
		var palettes = Palettes(map, set, rooms is null ? lending.Pages : rooms.Pages.UnionBy(lending.Pages, page => page.Key));
		// What a builder tries on single places is for the level they have open.
		var under = !apart && over < MapPicturesDto.MaxUnder && FloorUnder(map, window.Level) is { } next && ShowsThrough(land, window, map.Space)
			&& await ListAsync(reader, viewer, number, window with { Level = next }, detail, look with { Items = null, Ground = null, Edge = null }, false, reality, open, over + 1, ct) is MapPicturesDto { Pictures.Count: > 0 } beneath
			? beneath : null;
		return new MapPicturesDto(map.Set, window.Level, Side, Math.Max(composed.Frames, rooms?.Set.Frames ?? 1), palettes, await PaletteAsync(map, palettes, viewer, window.Level),
			[.. places.Where(place => place.Code >= 0).Select(place => place.Type).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], pictures)
		{
			Size = set.Side,
			CellTiles = plan?.Rooms.Spacing ?? 1,
			Stairs = [.. new[] { plan, tiled.Inside?.Map.Land.Source as RoomMapSource }.SelectMany(laidOut => laidOut?.Stairs ?? []).Select(stair => new MapStairDto(stair.Room, stair.To, stair.Up, stair.At?.X, stair.At?.Y))],
			Smooth = set.Smooth,
			Beyond = set.Spec.Beyond,
			Standing = things.Count + furniture.Count + walls.Count > 0 ? Standing(composed, things, rooms, furniture, walls) : null,
			Buildings = [.. tiled.Buildings.Select(building => Shown(building, lattice))],
			Cliffs = apart && land is { Heights.Count: > 0 } ? Cliffs(set, places, slopes) : null,
			EdgeHeight = fill?.Height ?? 0,
			Reach = reach is var (left, top, right, bottom) ? [left, top, right, bottom] : null,
			Edge = fill is { } filled && land is not null ? [filled.Left, filled.Top, filled.Right, filled.Bottom] : null,
			Effects = laid.Effects.Count == 0 ? null : laid,
			Regions = regions,
			Under = under,
			Stamp = MapEffects.Stamp(effects),
		};
	}

	/// <summary>
	/// What a builder's <paramref name="tried"/> effects come to over a window of map <paramref name="number"/>, before they are
	/// on it. Softcode is run only where the map already holds it. NotFound as <see cref="ListAsync"/>, or when
	/// <paramref name="viewer"/> may not edit the map.
	/// </summary>
	public async Task<Found<MapEffectsDto>> TryEffectsAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapEffectsRequest tried, CancellationToken ct)
	{
		var window = new MapWindow(tried.Level, tried.Left, tried.Bottom, tried.Right, tried.Top);
		// The map is being edited, and then all of its buildings are open.
		if (await TiledAsync(reader, viewer, number, new(tried.Tiles, tried.Seed, tried.Effects, Items: MapItemSpot.Read(tried.Items), Pictures: tried.Pictures, Types: tried.Types, Ground: Ground(tried.Ground, tried.Level), Rooms: tried.Rooms, Spacing: tried.Spacing, Heights: tried.Heights), tried.Level, tried.Reality, ct, open: new(null, All: true)) is not { Map: { Tried: true } map, Set: var found } tiled
			|| Fitted(found, map.Space.Kind, window, tried.Detail, 0) is not var (set, lattice, box)) return new NotFound();
		var given = new Given();
		var lending = new MapLending(map, set, map.Spots, tiles, ct);
		var (land, places, _) = await LandAsync(map, set, lattice, lending, viewer, window.Level, Area.Of(box), null, ct);
		var composed = lending.Set;
		var rooms = land is null || tiled.Inside is not { } inside ? null : await FurnishedAsync(inside, set, lattice, viewer, window.Level, Area.Of(box), ct);
		if (rooms is not null) given.Flames.UnionWith(rooms.Lights);
		for (var y = box.Top; land is not null && y <= box.Bottom; y++)
		{
			for (var x = box.Left; x <= box.Right; x++)
			{
				var area = Area.Of((x, y, x, y));
				if (Part(land, set, composed, lattice, area) is var (with, grid)) given.Add(new(with, lattice, grid, map.Seed, x, y, false, null));
				if (rooms?.At(area) is var (furnished, floor)) given.Add(new(furnished, lattice, floor, map.Seed, x, y, false, null));
			}
		}

		var effects = await EffectsAsync(map, window.Level, viewer, ct);
		return MapEffects.Of(effects, set, lattice, places, given.Flames, given.Smokes, () => Sheet(set, set.SkySheet, "sky"), Brought);
	}

	/// <summary>Reads the terrain to paint on <paramref name="level"/> from <paramref name="text"/>; null when the text can't be read.</summary>
	public static MapGround? Ground(string? text, int level) => text is { Length: > 0 } && MapGround.Read(text, level) is MapGround ground ? ground : null;

	/// <summary>
	/// The effects on <paramref name="level"/>, as softcode has them for <paramref name="viewer"/>: those that packages put there,
	/// each package unless the map has an effect of its name, and over them the map's. One that cannot be read is left out.
	/// </summary>
	private async Task<IReadOnlyList<MapEffectSpec>> EffectsAsync(TiledMap map, int level, AnySharpObject viewer, CancellationToken ct)
	{
		var effects = new List<MapEffectSpec>();
		var kinds = await catalog.KindsAsync();
		foreach (var (package, holder, attribute) in await catalog.FillersAsync(ct))
		{
			if (map.Effects.Any(effect => effect.Id == package)) continue;
			if (await softcode.EvaluateAsync(holder, viewer, attribute, level.ToString(CultureInfo.InvariantCulture), map.Map.Object().DBRef.ToString()) is not string { Length: > 0 } given) continue;
			switch (MapEffectSpec.ReadSome(given, kinds))
			{
				case IReadOnlyList<MapEffectSpec> put: effects.AddRange(put.Where(spec => spec.Levels?.Holds(level) ?? true).Take(MapEffectSpec.Most - effects.Count)); break;
				case Error<string> error: logger.LogDebug("{Package} gives map {Map} no effect: {Problem}", package, map.Map.Object().DBRef, error.Value); break;
			}
		}

		foreach (var effect in map.Effects)
		{
			var text = MapEffectSpec.IsWritten(effect.Text) ? effect.Text
				: effect.Stored && await softcode.EvaluateAsync(effect.Holder, viewer, effect.Attribute, level.ToString(CultureInfo.InvariantCulture)) is string given ? given : null;
			if (text is not null && MapEffectSpec.Read(text, kinds) is MapEffectSpec spec && (spec.Levels?.Holds(level) ?? true)) effects.Add(spec);
		}

		return effects;
	}

	/// <summary>Forgets how to draw the oldest pictures when there are more than <see cref="MaxRecipes"/>.</summary>
	private void Forget()
	{
		while (_listed.Count > MaxRecipes && _listed.TryDequeue(out var oldest))
		{
			_recipes.TryRemove(oldest, out _);
			_walls.TryRemove(oldest, out _);
		}
	}

	/// <summary>The walls in a listed picture.</summary>
	private IReadOnlyList<int> Walls(byte[] contents, Recipe recipe)
	{
		if (recipe.Set.Spec.Rooms is not { Indoors: true }) return [];
		var name = store.Name(contents);
		var walls = _walls.GetOrAdd(name, _ => recipe.Walls());

		// Another listing may have made the service forget the picture in the meantime.
		if (!_recipes.ContainsKey(name)) _walls.TryRemove(name, out _);
		return walls;
	}

	/// <summary>Remembers how the picture with these <paramref name="contents"/> is drawn, and gives the address it is served at.</summary>
	private string List(byte[] contents, Func<byte[]> draw)
	{
		var name = store.Name(contents);
		if (_recipes.TryAdd(name, draw)) _listed.Enqueue(name);
		return $"/api/map-pictures/{name}.webp";
	}

	/// <summary>A package's pictures, read once for as long as its kinds are kept.</summary>
	private readonly ConditionalWeakTable<byte[], ReadPicture> _brought = [];

	private sealed record ReadPicture(string Name, TilePicture? Picture);

	/// <summary>A picture a package brings for part of an effect. It is written anew, so a browser is sent what was read and nothing else.</summary>
	private MapPartPictureDto? Brought(MapEffectPart part)
	{
		if (part.Picture is not { Content: { } content, Frames: var frames } picture) return null;
		var read = _brought.GetValue(content, bytes => new(Convert.ToHexStringLower(SHA256.HashData(bytes)), tiles.Read(bytes) is TilePicture drawn ? drawn : null));
		if (read.Picture is not { } whole || whole.Height < frames) return null;
		var painted = part.Drawing == MapDrawing.Backdrop;
		return new(List(Encoding.UTF8.GetBytes($"{DrawingVersion}|effect|{painted}|{read.Name}"), () => tiles.Write(whole, painted)), whole.Width, whole.Height / frames, frames, picture.Speed);
	}

	/// <summary>
	/// What stands on the ground, with the walls between rooms, and the <paramref name="furniture"/> of open buildings after it on the same sheet. Only one of the
	/// two sets has <paramref name="walls"/>: that of the rooms.
	/// </summary>
	private MapStandingDto Standing(TileSet set, List<TileThing> things, FurnishedRooms? rooms, List<TileThing> furniture, List<int> walls)
	{
		if (rooms is null || furniture.Count + walls.Count == 0) return Walled(new(Sheet(set, set.Sheet, "standing"), set.Sheet.Cuts, Numbers(things)) { Heights = Heights(things) }, set.Sheet.Wall);
		var (street, inside) = (set.Sheet, rooms.Set.Sheet);
		var under = street.Height;
		List<TileThing> all = [.. things, .. furniture.Select(thing => thing with { Cut = thing.Cut + street.Cuts.Count })];
		var contents = Encoding.UTF8.GetBytes($"{DrawingVersion}|{set.Version}|standing{string.Concat(set.Loans.Select(loan => $"|{loan.Key}"))}|{rooms.Page}|{rooms.Set.Version}{string.Concat(rooms.Set.Loans.Select(loan => $"|{loan.Key}"))}");
		return Walled(new(List(contents, () => tiles.Write(street.Draw(set.Smooth).Above(inside.Draw(set.Smooth), set.Smooth ? 0 : rooms.Page, set.Smooth), set.Smooth)),
			[.. street.Cuts, .. inside.Cuts.Select(cut => cut with
			{
				Top = cut.Top + under,
				Roof = cut.Roof is { } roof ? roof with { Side = [.. roof.Side.Select((number, at) => at % 3 == 1 ? number + under : number)] } : null,
				Slices = cut.Slices?.Select(slices => (IReadOnlyList<int>)[.. slices.Select((number, at) => at % 7 == 1 ? number + under : number)]).ToList(),
				Solid = cut.Solid?.Select(solid => solid is null ? null : solid with { Side = Lower(solid.Side), Rear = Lower(solid.Rear) }).ToList(),
			})],
			Numbers(all))
		{ Heights = Heights(all) }, inside.Wall is { } face ? face with { Top = face.Top + under } : null);

		IReadOnlyList<int> Lower(IReadOnlyList<int> corner) => [corner[0], corner[1] + under, corner[2]];

		MapStandingDto Walled(MapStandingDto standing, MapCutDto? wall) => walls.Count == 0 ? standing : standing with { Walls = walls, Wall = wall };

		// After Numbers has put the things in order.
		static IReadOnlyList<int>? Heights(List<TileThing> things) => things.Exists(thing => thing.Height != 0) ? [.. things.Select(thing => thing.Height)] : null;

		static IReadOnlyList<int> Numbers(List<TileThing> things)
		{
			things.Sort((a, b) => (a.Y, a.X).CompareTo((b.Y, b.X)));
			return [.. things.SelectMany(thing => (int[])[thing.Cut, thing.Variant, thing.X, thing.Y, thing.Lying * 32 + thing.Light * 4 + thing.Phase])];
		}
	}

	/// <summary>Where a building is in the pictures.</summary>
	private static MapBuildingDto Shown(PlanBuilding building, TileLattice lattice)
	{
		// Only a square map has rooms, so a place is as wide as it is high.
		var half = lattice.Ax / 2;
		var middles = building.Places.Select(place => lattice.Centre(place.X, place.Y)).ToList();
		return new(building.Entrance, building.Rooms, building.Open,
			[middles.Min(at => at.X) - half, middles.Min(at => at.Y) - half, middles.Max(at => at.X) + half, middles.Max(at => at.Y) + half])
		{
			Roofs = [.. building.Roofs.SelectMany(roof =>
			{
				var (first, last) = (lattice.Centre(roof.Left, roof.Top), lattice.Centre(roof.Right, roof.Bottom));
				return (int[])[first.X - half, first.Y - half, last.X + half, last.Y + half, lattice.Centre(roof.Left, roof.Ridge).Y];
			})],
		};
	}

	/// <summary>The rooms of open buildings over part of a map, ready to draw.</summary>
	/// <param name="Set">The set with what the rooms take from others.</param>
	/// <param name="Pages">Its own page and those of the others.</param>
	private sealed record FurnishedRooms(TileSet Plain, TileSet Set, TileGrid Land, TileLattice Lattice, int Page, IReadOnlyList<KeyValuePair<int, TileSet>> Pages)
	{
		/// <summary>The light of the grounds in them.</summary>
		public IEnumerable<(TileGlowSpec Glow, int X, int Y)> Lights { get; init; } = [];

		public (TileSet Set, TileGrid Grid)? At(Area area) => Part(Land, Plain, Set, Lattice, area);
	}

	private async Task<FurnishedRooms?> FurnishedAsync(TiledInside inside, TileSet over, TileLattice lattice, AnySharpObject viewer, int level, Area area, CancellationToken ct,
		Func<MapCellDto, ValueTask<MapCellDto?>>? change = null)
	{
		var set = inside.Set.At(over.Side);
		var lending = new MapLending(inside.Map, set, [], tiles, ct);
		var (land, places, _) = await LandAsync(inside.Map, set, lattice, lending, viewer, level, area, null, ct, change);
		return land is null ? null : new(set, lending.Set, land, lattice, inside.Page, over.Smooth ? [] : [new(inside.Page, set), .. lending.Pages.Where(page => page.Key != inside.Page)]) { Lights = MapEffects.Lights(set, lattice, places) };
	}

	private MapCliffsDto Cliffs(TileSet set, IReadOnlyList<EffectPlace> places, IReadOnlyCollection<TileSlope> slopes) => new(Sheet(set, set.CliffSheet, "cliffs"), set.CliffSheet.Cuts,
		places.DistinctBy(place => place.Type).ToDictionary(place => place.Type, place => set.CliffUnder(place.Code)))
	{
		Slopes = slopes.Count == 0 ? null : [.. slopes.OrderBy(slope => (slope.From, slope.To)).SelectMany(slope =>
			(int[])[slope.From.X, slope.From.Y, slope.To.X, slope.To.Y, (int)(2 * slope.Start), (int)(2 * slope.Length), (int)Math.Round(slope.Half * 1000), (slope.Left ? 1 : 0) + (slope.Right ? 2 : 0)])],
	};

	/// <summary>The address one of a set's sheets is served at.</summary>
	private string Sheet(TileSet set, TileSheet sheet, string name) =>
		List(Encoding.UTF8.GetBytes($"{DrawingVersion}|{set.Version}|{name}{string.Concat(set.Loans.Select(loan => $"|{loan.Key}"))}"), () => tiles.Write(sheet.Draw(set.Smooth), set.Smooth));

	/// <summary>The set's palettes, then those the map defines. One of the map's takes the place of the set's of the same name.</summary>
	/// <param name="pages">The sets that some places have pictures from, by the page those are on.</param>
	private static List<MapPaletteDto> Palettes(TiledMap map, TileSet set, IEnumerable<KeyValuePair<int, TileSet>> pages)
	{
		var given = set.Palettes.Select(palette => Palette(palette) with
		{
			Pages = [.. pages.Select(page =>
			{
				var (colours, lit) = page.Value.PageIn(set, palette);
				return new MapPalettePageDto(page.Key, TileColours.Join(colours), lit is null ? null : TileColours.Join(lit));
			})],
		}).ToList();
		var palettes = new List<MapPaletteDto>(given);
		foreach (var (id, spec) in map.Palettes)
		{
			var defined = spec.Of(id, given) with { Defined = true };
			var at = palettes.FindIndex(palette => palette.Id == id);
			if (at < 0) palettes.Add(defined);
			else palettes[at] = defined;
		}

		return palettes;
	}

	/// <summary>
	/// The picture named <paramref name="name"/>, as WebP. NotFound when it was never listed, or was so long ago that it has
	/// been dropped: the map's list then gives a new name for it.
	/// </summary>
	public async Task<Found<byte[]>> PictureAsync(string name, CancellationToken ct)
	{
		if (!MapPictureStore.IsName(name)) return new NotFound();
		if (_recipes.TryGetValue(name, out var draw)) return await store.GetAsync(name, draw, ct);
		return await store.ReadAsync(name, ct) is { } bytes ? bytes : new NotFound();
	}

	/// <summary>The ground past the map's edge: that of its effects, or on a map of rooms with none, what the set puts between the rooms.</summary>
	private static MapEdge? EdgeOf(TiledMap map, IReadOnlyList<MapEffectSpec> effects) =>
		MapEdge.Of(effects) ?? (map.Land.Source is RoomMapSource { Edge: { } edge } ? new(edge, RoomsEdge) : null);

	/// <summary>
	/// The floor that shows through the empty places of <paramref name="level"/>: the next one down, for a level above the ground. Null for level 0
	/// and those under it, where an empty place is the edge of the world and not the air above a floor.
	/// </summary>
	private static int? FloorUnder(TiledMap map, int level) => map.Land.Source is RoomMapSource rooms ? rooms.Under
		: map.Space.Levels.Where(other => other >= 0 && other < level).Select(other => (int?)other).Max();

	/// <summary>Whether any place of <paramref name="window"/> has no ground.</summary>
	private static bool ShowsThrough(TileGrid? land, MapWindow window, MapSpaceDto space)
	{
		if (land is null) return true;
		for (var y = Math.Max(window.Bottom, space.Bottom); y <= Math.Min(window.Top, space.Top); y++)
			for (var x = Math.Max(window.Left, space.Left); x <= Math.Min(window.Right, space.Right); x++)
				if (land[x, y] < 0) return true;
		return false;
	}

	/// <summary>How many places of ground a map of rooms has past what is laid out.</summary>
	private const int RoomsEdge = 2;

	/// <summary>The ground past the map's edge, as <paramref name="set"/> draws it; null for none, or when the set does not draw it.</summary>
	private static Fill? Filled(TiledMap map, TileSet set, TileLattice lattice, MapEdge? edge)
	{
		if (edge is null || set.Code(edge.Ground, map.Legend.GetValueOrDefault(edge.Ground) ?? edge.Ground) is not (>= 0 and var code)) return null;
		var (left, top, right, bottom) = lattice.Bounds(map.Space, edge.Reach);
		return new(code, left, top, right, bottom, map.Heights.GetValueOrDefault(edge.Ground));
	}

	/// <summary>The set at the size to draw it, where its places fall, and the pictures over a window and <paramref name="past"/> places round it; null when the map's places do not touch.</summary>
	private static (TileSet Set, TileLattice Lattice, (int Left, int Top, int Right, int Bottom) Box)? Fitted(TileSet found, string kind, MapWindow window, int detail, int past)
	{
		window = new(window.Level, window.Left - past, window.Bottom - past, window.Right + past, window.Top + past);
		for (var set = found.At(detail); TileLattice.For(kind, set.Side) is { } lattice;)
		{
			var box = lattice.Pictures(window, Side);
			var smaller = set.At(set.Side / 2);
			// With room for one more on each side but the south, for what stands out past the land.
			if (((long)box.Right - box.Left + 3) * ((long)box.Bottom - box.Top + 2) <= MapPicturesDto.MaxPictures || smaller == set) return (set, lattice, box);
			set = smaller;
		}

		return null;
	}

	/// <summary>The most places read whole to learn how far a level's pictures reach; of a larger one, only those along its sides are.</summary>
	private const int WholeLevel = 4096;

	/// <summary>The box a level's pictures take, in pixels of the map: its places, and what stands out past the outermost of them.</summary>
	private static async Task<(int Left, int Top, int Right, int Bottom)?> ReachAsync(TiledMap map, TileSet set, TileLattice lattice, MapLending lending, AnySharpObject viewer, int level, CancellationToken ct)
	{
		var space = map.Space;
		var reach = lattice.Bounds(space, 0);
		if (!space.Levels.Contains(level)) return null;

		foreach (var window in Outermost(space, level, Math.Max(set.Tallest / set.Side, TileSet.LentUp) + 1))
		{
			foreach (var place in (await map.Land.CellsAsync(viewer, window, [], ct)).Cells)
			{
				var (x, y) = lattice.Centre(place.X, place.Y);
				foreach (var cover in await lending.StandingAsync(lending.With(place)))
				{
					// A picture over four places stands between them: half a place in from the side, and on the row below the first.
					var (half, stray, inward) = (cover.Width / 2, cover.Spec.Stray, cover.Spec.Group ? set.Side / 2 : 0);
					reach = (Math.Min(reach.Left, x + inward - half - stray), Math.Min(reach.Top, y + 2 * inward - cover.Height - stray),
						Math.Max(reach.Right, x - inward + half + stray), reach.Bottom);
				}
			}
		}

		return reach;
	}

	/// <summary>The places whose pictures may stand out past a level: all of a small one, else the first <paramref name="rows"/> rows and the outer columns.</summary>
	private static IEnumerable<MapWindow> Outermost(MapSpaceDto space, int level, int rows)
	{
		var whole = new MapWindow(level, space.Left, space.Bottom, space.Right, space.Top);
		if (whole.Cells <= WholeLevel) return [whole];
		// As much of each side as one read may hold.
		var (across, down) = (Math.Min(space.Right, space.Left + MapWindow.MaxCells / rows - 1), Math.Max(space.Bottom, space.Top - MapWindow.MaxCells / 2 + 1));
		return
		[
			new(level, space.Left, Math.Max(space.Bottom, space.Top - rows + 1), across, space.Top),
			new(level, space.Left, down, Math.Min(space.Right, space.Left + 1), space.Top),
			new(level, Math.Max(space.Left, space.Right - 1), down, space.Right, space.Top),
		];
	}

	/// <summary>A box of pictures, with those past each side of the land it comes to that something stands out into.</summary>
	private static (int Left, int Top, int Right, int Bottom) Widened((int Left, int Top, int Right, int Bottom) box,
		(int Left, int Top, int Right, int Bottom) land, (int Left, int Top, int Right, int Bottom) reach)
	{
		return (At(land.Left) >= box.Left ? At(reach.Left) : box.Left, At(land.Top) >= box.Top ? At(reach.Top) : box.Top,
			At(land.Right - 1) <= box.Right ? At(reach.Right - 1) : box.Right, box.Bottom);

		static int At(int pixels) => (int)Math.Floor((double)pixels / Side);
	}

	/// <summary>A rectangle of a map's picture, in pixels from the middle of place 0, 0.</summary>
	private readonly record struct Area(int Left, int Top, int Width, int Height)
	{
		/// <summary>The rectangle that a box of pictures covers.</summary>
		public static Area Of((int Left, int Top, int Right, int Bottom) pictures) =>
			new(pictures.Left * Side, pictures.Top * Side, (pictures.Right - pictures.Left + 1) * Side, (pictures.Bottom - pictures.Top + 1) * Side);
	}

	/// <summary>
	/// Each place in and near a rectangle, as <paramref name="viewer"/> may see it, and the picture of each. There is no grid when the map has no places there.
	/// Past the edge of the land they have seen, its ground is repeated for <see cref="Onward"/> places with nothing standing on it. Otherwise a shore
	/// would be drawn along that edge. <c>Unseen</c> has every place that <paramref name="viewer"/> has not seen, those included.
	/// </summary>
	/// <param name="change">Takes a place as it is on the map and returns the place to draw, or null to leave it empty.</param>
	/// <param name="regions">Told the picture of each map that stands there.</param>
	/// <param name="onward">Whether to draw ground past the edge of the land they have seen.</param>
	private static async Task<(TileGrid? Land, IReadOnlyList<EffectPlace> Places, IReadOnlySet<(int X, int Y)> Unseen)> LandAsync(TiledMap map, TileSet set, TileLattice lattice, MapLending lending, AnySharpObject viewer, int level,
		Area area, Fill? fill, CancellationToken ct, Func<MapCellDto, ValueTask<MapCellDto?>>? change = null, bool onward = true, List<MapRegionPictureDto>? regions = null)
	{
		var space = map.Space;
		var (left, bottom, right, top) = Near(Math.Max(set.Reach, TileSet.LentReach * set.Side));
		var window = Inside();
		if (window.Cells > MapWindow.MaxCells)
		{
			// Too much for one read: what another set brings may then be cut off where it reaches in from outside.
			(left, bottom, right, top) = Near(set.Reach);
			window = Inside();
		}

		if (window.Right < window.Left || window.Top < window.Bottom || !space.Levels.Contains(level)) return (null, [], new HashSet<(int X, int Y)>());

		var grid = fill is null ? TileGrid.Empty(window.Left, window.Bottom, window.Right, window.Top) : TileGrid.Empty(left, bottom, right, top);
		if (map.Land.Source is RoomMapSource { Under: not null }) grid = grid with { Open = true };
		if (fill is { } filled)
		{
			Array.Fill(grid.Codes, (short)filled.Code);
			for (var at = 0; filled.Height != 0 && at < grid.Codes.Length; at++) grid.Heights[(grid.Left + at % grid.Width, grid.Bottom + at / grid.Width)] = filled.Height;
		}

		var places = new List<EffectPlace>();
		var towns = new List<MapRegionSpot>();
		var seen = await map.Land.CellsAsync(viewer, window, [], ct);
		foreach (var stored in seen.Cells)
		{
			if ((change is null ? lending.With(stored) : await change(lending.With(stored))) is not { } place)
			{
				// The grid may hold the ground of the edge here.
				grid[stored.X, stored.Y] = -1;
				continue;
			}

			var code = await lending.CodeAsync(place.Type);
			places.Add(new(place.X, place.Y, place.Type, code));
			grid[place.X, place.Y] = code;
			if (lending.Height(place) is not 0 and var height) grid.Heights[(place.X, place.Y)] = height;
			else grid.Heights.Remove((place.X, place.Y));
			if (lending.Under(place) is >= 0 and var under) grid.Under[(place.X, place.Y)] = under;
			var rooms = map.Land.Source as RoomMapSource;
			var region = lending.RegionAt(place.X, place.Y);
			if (await lending.ItemAsync(place) is >= 0 and var item)
			{
				grid.Items[(place.X, place.Y)] = item;
				if ((region?.Off ?? rooms?.Off(place.X, place.Y)) is { } off && off != default) grid.Off[(place.X, place.Y)] = off;
				if (region is not null && code >= 0) regions?.Add(Over(region, lending.Item(item)));
			}
			else if (region is { Yields: true } && place.Tile is null && code >= 0) towns.Add(region);
			else if (rooms?.Cleared(place.X, place.Y) == true) grid.Bare.Add((place.X, place.Y));
		}

		var unseen = (seen.Explored?.Unexplored ?? []).SelectMany(run => Enumerable.Range(run.From, run.To - run.From + 1).Select(x => (X: x, run.Y))).ToHashSet();
		if (onward) GoOn(grid, lattice, window, unseen);
		regions?.AddRange(towns.Select(Town));
		return (grid, places, unseen);

		// The box of the town or building that the map's own ground has there, or of the place when the ground draws none.
		MapRegionPictureDto Town(MapRegionSpot region)
		{
			var (x, y) = lattice.Centre(region.X, region.Y);
			var place = new Area(x - set.Side / 2, y - set.Side / 2, set.Side, set.Side);
			if (Part(grid, set, lending.Set, lattice, place) is var (with, near) && TileDrawing.StandingAt(with, lattice, near, map.Seed, region.X, region.Y) is var (left, top, width, height))
				return new(region.Id, left, top, width, height);
			return new(region.Id, place.Left, place.Top, place.Width, place.Height);
		}

		// The box of what stands there.
		MapRegionPictureDto Over(MapRegionSpot region, TileSet.Cover cover)
		{
			var (x, y) = lattice.Centre(region.X, region.Y);
			return new(region.Id, x + (int)Math.Round(region.Off.Across * set.Side) - cover.Width / 2, y + TileDrawing.Foot(set.Side) + (int)Math.Round(region.Off.Down * set.Side) - cover.Height, cover.Width, cover.Height);
		}

		(int Left, int Bottom, int Right, int Top) Near(int reach) =>
			lattice.Near(reach, area.Left, area.Top, area.Width, area.Height);
		MapWindow Inside() => new(level, Math.Max(left, space.Left), Math.Max(bottom, space.Bottom), Math.Min(right, space.Right), Math.Min(top, space.Top));
	}

	/// <summary>Gives the <paramref name="unseen"/> places of <paramref name="window"/> beside those the viewer has seen the ground of the nearest seen place.</summary>
	private static void GoOn(TileGrid grid, TileLattice lattice, MapWindow window, IReadOnlySet<(int X, int Y)> unseen)
	{
		var unknown = unseen.ToHashSet();
		bool Known((int X, int Y) place) => !unknown.Contains(place)
			&& place.X >= window.Left && place.X <= window.Right && place.Y >= window.Bottom && place.Y <= window.Top;

		for (var step = 0; step < Onward; step++)
		{
			var next = new List<((int X, int Y) Place, short Code, int Under, int Height)>();
			foreach (var place in unknown)
			{
				foreach (var (dx, dy) in lattice.Around)
				{
					if (!Known((place.X + dx, place.Y + dy))) continue;
					next.Add((place, (short)grid[place.X + dx, place.Y + dy], grid.Under.GetValueOrDefault((place.X + dx, place.Y + dy), -1), grid.Heights.GetValueOrDefault((place.X + dx, place.Y + dy))));
					break;
				}
			}
			foreach (var (place, code, under, height) in next)
			{
				if (under >= 0) grid.Under[place] = under;
				if (height != 0) grid.Heights[place] = height;
				else grid.Heights.Remove(place);
				grid[place.X, place.Y] = code;
				unknown.Remove(place);
				grid.Bare.Add(place);
			}
		}

		// The rest may hold the ground of the map's edge, and a view that covers them would show what stands on it.
		grid.Bare.UnionWith(unknown.Where(place => grid[place.X, place.Y] >= 0));
	}

	/// <summary>
	/// The part of <paramref name="land"/> in and near a rectangle, and the set to draw it with: <paramref name="composed"/>
	/// where something of another set's is near, else <paramref name="set"/>, so that the picture stays the same whatever is
	/// borrowed elsewhere. Null when nothing reaches into it.
	/// </summary>
	private static (TileSet Set, TileGrid Grid)? Part(TileGrid land, TileSet set, TileSet composed, TileLattice lattice, Area area)
	{
		if (composed != set && Part(land, composed, lattice, area) is { } near && (near.Items.Count > 0 || near.Codes.Any(code => code >= set.FirstLoan)))
			return (composed, near);
		return Part(land, set, lattice, area) is { } grid ? (set, grid) : null;
	}

	private static TileGrid? Part(TileGrid land, TileSet set, TileLattice lattice, Area area)
	{
		var (left, top, width, height) = area;
		var grid = TileGrid.Around(set, lattice, left, top, width, height) with { Open = land.Open };
		var any = false;
		var (lowest, highest) = (int.MaxValue, int.MinValue);
		for (var placeY = Math.Max(grid.Bottom, land.Bottom); placeY < Math.Min(grid.Bottom + grid.Height, land.Bottom + land.Height); placeY++)
		{
			for (var placeX = Math.Max(grid.Left, land.Left); placeX < Math.Min(grid.Left + grid.Width, land.Left + land.Width); placeX++)
			{
				var code = land[placeX, placeY];
				// The windows of an upper floor's outer walls stand on the empty places south of them.
				if (code < 0 && !(land.Open && land.Items.ContainsKey((placeX, placeY)))) continue;
				grid[placeX, placeY] = code;
				var tall = land.Heights.GetValueOrDefault((placeX, placeY));
				(lowest, highest) = (Math.Min(lowest, tall), Math.Max(highest, tall));
				if (land.Items.TryGetValue((placeX, placeY), out var item)) grid.Items[(placeX, placeY)] = item;
				if (land.Under.TryGetValue((placeX, placeY), out var under)) grid.Under[(placeX, placeY)] = under;
				if (land.Bare.Contains((placeX, placeY))) grid.Bare.Add((placeX, placeY));
				if (land.Off.TryGetValue((placeX, placeY), out var off)) grid.Off[(placeX, placeY)] = off;
				var (x, y) = lattice.Centre(placeX, placeY);
				any |= x > left - set.Reach && x < left + width + set.Reach && y > top - set.Reach && y < top + height + set.Reach;
			}
		}

		if (!any) return null;
		grid.Lowest = lowest;
		if (lowest == highest) return grid;
		foreach (var place in from y in Enumerable.Range(grid.Bottom, grid.Height) from x in Enumerable.Range(grid.Left, grid.Width) select (X: x, Y: y))
			if (grid[place.X, place.Y] >= 0 && land.Heights.GetValueOrDefault(place) - lowest is > 0 and var over) grid.Heights[place] = over;
		return grid;
	}

	/// <summary>Everything that decides how a picture comes out, as bytes.</summary>
	private static byte[] Contents(Recipe recipe) =>
		recipe.Rooms is not { } rooms ? Alone(recipe) : [.. Alone(recipe), .. Encoding.UTF8.GetBytes($"|rooms {recipe.RoomsPage}|"), .. Alone(rooms)];

	private static byte[] Alone(Recipe recipe)
	{
		var head = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"{DrawingVersion}|{recipe.Set.Version}|{recipe.Lattice}|{recipe.Seed}|{recipe.X},{recipe.Y}|{recipe.Grid.Left},{recipe.Grid.Bottom},{recipe.Grid.Width}|{(recipe.Apart ? "ground|" : "")}{(recipe.Grid.Open ? "open|" : "")}{(recipe.Cut is { } cut ? $"{cut}|" : "")}{(recipe.Grid.Bare.Count > 0 ? $"bare {string.Join('|', recipe.Grid.Bare.Order())}|" : "")}{(recipe.Grid.Off.Count > 0 ? $"off {string.Join('|', recipe.Grid.Off.OrderBy(place => place.Key).Select(place => FormattableString.Invariant($"{place.Key}{place.Value.Across},{place.Value.Down}")))}|" : "")}{(recipe.Grid.Under.Count > 0 ? $"under {string.Join('|', recipe.Grid.Under.OrderBy(place => place.Key).Select(place => $"{place.Key}{place.Value}"))}|" : "")}{(recipe.Grid.Heights.Count > 0 ? $"heights {string.Join('|', recipe.Grid.Heights.OrderBy(place => place.Key).Select(place => $"{place.Key}{place.Value}"))}|" : "")}"));
		if (recipe.Set.Loans.Count == 0) return [.. head, .. MemoryMarshal.AsBytes<short>(recipe.Grid.Codes)];

		// Which number a loan has depends on what else is in view, so those here are numbered again in the order they are met.
		var (first, met) = (recipe.Set.FirstLoan, new List<int>());
		short Met(int loan)
		{
			if (met.IndexOf(loan) is >= 0 and var known) return (short)(first + known);
			met.Add(loan);
			return (short)(first + met.Count - 1);
		}

		short[] codes = [.. recipe.Grid.Codes.Select(code => code < first ? code : Met(code - first))];
		var items = string.Join('|', recipe.Grid.Items.OrderBy(item => item.Key).Select(item => $"{item.Key}{Met(item.Value)}"));
		return [.. head, .. MemoryMarshal.AsBytes<short>(codes), .. Encoding.UTF8.GetBytes($"|{items}|{string.Join('|', met.Select(loan => recipe.Set.Loans[loan].Key))}")];
	}

	private static MapPaletteDto Palette(TilePalette palette) =>
		new(palette.Id, palette.Name, TileColours.Join(palette.Colours), palette.Lit is null ? null : TileColours.Join(palette.Lit)) { Light = palette.Light };

	/// <summary>
	/// The palette the map asks for: what its <c>MAP`PALETTE</c> gives, run as the map that sets it with the viewer as the
	/// enactor and <paramref name="level"/> as <c>%0</c>. The set's own when it names none there is, fails, or runs out of time.
	/// </summary>
	private async Task<string> PaletteAsync(TiledMap map, List<MapPaletteDto> palettes, AnySharpObject viewer, int level)
	{
		if (map.PaletteFrom is not { } holder) return palettes[0].Id;
		var asked = await softcode.EvaluateAsync(holder, viewer, map.PaletteAttribute, level.ToString(CultureInfo.InvariantCulture));
		return asked is string id && palettes.Find(palette => string.Equals(palette.Id, id, StringComparison.OrdinalIgnoreCase)) is { } chosen ? chosen.Id : palettes[0].Id;
	}
}
