using System.Globalization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// One level of a map of rooms as the places of a painted square map, for a tile set to draw: streets along the exits,
/// buildings beside the rooms and houses in the space left, or a floor for each room with walls around it. The set's
/// <see cref="TileRoomsSpec"/> names the terrain and pictures. The same rooms, set and seed always give the same places.
/// </summary>
public sealed partial class RoomPlan
{
	private int Margin => TileRoomsSpec.Past(_spacing);

	/// <summary>The furthest cell a room is drawn at, either way: past it a place's pixels no longer fit an <see cref="int"/>.</summary>
	internal const int Furthest = 500_000;

	/// <summary>A number for each kind of random choice, different from those of <see cref="TileNoise"/>, so that one choice does not affect another.</summary>
	private const int Shared = 40, Woods = 41, HouseKind = 42, HouseLook = 43, Single = 44, Garden = 45, CornerKind = 46, Afloat = 47, Look = 48, Fringe = 49, Window = 50, Piece = 51, Loose = 52, Bending = 53;

	/// <summary>How many places the paving of a town goes on beside a street where the blocks are large.</summary>
	private const int Paving = 2;

	/// <summary>How far something loose, such as a plain house, stands from the middle of its place at most, in tiles. A house stays clear of the street in front of it.</summary>
	private const float LooseAcross = 0.24f, LooseDown = 0.15f;

	/// <summary>A picture wider than this many tiles takes three places beside a street, and one no wider takes one.</summary>
	private const double Narrow = 1.75;

	/// <summary>A room on this level: the cells it covers, and what the set draws it as.</summary>
	/// <param name="Land">The terrain type of the ground around it.</param>
	/// <param name="Own">The terrain type of its own place, when something stands there; null for none.</param>
	/// <param name="Building">The picture that stands beside it; null for none.</param>
	/// <param name="Spacing">How many tiles there are to a cell.</param>
	/// <param name="ReachX">How many tiles its floor goes on to the east and west of the middles of its cells, on an indoor map.</param>
	/// <param name="ReachY">How many it goes on to the north and south.</param>
	private sealed record Room(string Id, int X, int Y, int Width, int Height, string Land, string? Own, Standing? Building, int Spacing, int ReachX, int ReachY)
	{
		/// <summary>Whether the room's terrain says what <see cref="Land"/> is, so that the ground around it does not change it.</summary>
		public bool Terrain { get; init; }

		/// <summary>Whether <see cref="Building"/> is a home or another building, and not a statue, a wreck or a monument.</summary>
		public bool Housed { get; init; }

		/// <summary>Whether the room's terrain is one of those indoors, so that it is part of a building in a set that has them.</summary>
		public bool Within { get; init; }

		/// <summary>What the room shares with a room beside it that has the same, when an exit joins them; null for a room that shares nothing.</summary>
		public string? Shared { get; init; }

		/// <summary>Whether the streets to rooms that have this too are drawn with bends.</summary>
		public bool Bends { get; init; }

		public bool Merges(Room other) => Shared is not null && (Shared, Land, Own) == (other.Shared, other.Land, other.Own);

		public int Left => X * Spacing;
		public int Bottom => Y * Spacing;
		public int Right => (X + Width - 1) * Spacing;
		public int Top => (Y + Height - 1) * Spacing;

		public (int Left, int Bottom, int Right, int Top) Cells => (X, Y, X + Width - 1, Y + Height - 1);

		public (int X, int Y) Nearest(Room to) =>
			(Math.Clamp(to.Left, Left, Right), Math.Clamp(to.Bottom, Bottom, Top));

		public bool Holds(int x, int y, int reach = 0) => x >= Left - reach && x <= Right + reach && y >= Bottom - reach && y <= Top + reach;

		/// <summary>Whether a place is on the floor of the room, on an indoor map.</summary>
		public bool HasFloor(int x, int y) => x >= Left - ReachX && x <= Right + ReachX && y >= Bottom - ReachY && y <= Top + ReachY;
	}

	/// <summary>A picture to stand on a place.</summary>
	/// <param name="Wide">How many tiles wide it is.</param>
	/// <param name="Tall">How many tiles high it is.</param>
	private sealed record Standing(TilePictureName Name, double Wide, double Tall);

	private readonly TileSet _set;
	private readonly string _key;
	private readonly TileRoomsSpec _spec;
	private readonly int _seed;

	/// <summary>How many tiles there are from the middle of one room to the middle of the next: the map's <see cref="MapDto.Spacing"/>.</summary>
	private readonly int _spacing;

	/// <summary>Whether the blocks between the streets are so large that houses stand only around their sides, with open land in the middle.</summary>
	private bool Wide => _spacing > TileRoomsSpec.Spacing;

	private readonly List<Room> _rooms = [];
	private readonly Dictionary<(int X, int Y), Room> _cells = [];
	private readonly HashSet<(int X, int Y)> _streets = [];

	/// <summary>The terrain type of each place of a street whose exit names a kind of its own, such as an alley.</summary>
	private readonly Dictionary<(int X, int Y), string> _kinds = [];
	private readonly HashSet<(int X, int Y)> _paths = [];

	/// <summary>The places where a street with bends is off the straight line between its two rooms.</summary>
	private readonly HashSet<(int X, int Y)> _bent = [];

	/// <summary>The places that a street with bends passes over a corner of, from one place to the next.</summary>
	private readonly HashSet<(int X, int Y)> _corners = [];
	private readonly Dictionary<(int X, int Y), TilePictureName> _standing = [];
	private readonly HashSet<(int X, int Y)> _taken = [];

	/// <summary>The places the foot of a room's own building is on.</summary>
	private readonly HashSet<(int X, int Y)> _landmarks = [];

	/// <summary>How far from the middle of its place a picture stands, where it does not stand there.</summary>
	private readonly Dictionary<(int X, int Y), (float Across, float Down)> _off = [];

	/// <summary>The ground around a building where it is not that of the nearest room: the town's paving, or the terrain of the building's own room.</summary>
	private readonly Dictionary<(int X, int Y), string> _yards = [];

	/// <summary>The rooms that say what ground their building stands on, by the building's place.</summary>
	private readonly Dictionary<(int X, int Y), Room> _grounded = [];

	/// <summary>The places at the edge of the town, away from its streets and houses, where the paving is worn away and any other land shows.</summary>
	private readonly HashSet<(int X, int Y)> _fringe = [];

	/// <summary>The places between two rooms that are one large room, where the wall would be, by one of the two.</summary>
	private readonly Dictionary<(int X, int Y), Room> _between = [];

	/// <summary>The rooms that share a large room or a building with the room of this id, itself among them. A room that shares nothing is not here.</summary>
	private readonly Dictionary<string, List<Room>> _merged = [];

	/// <summary>The rooms that leave what the rooms merged with them share, such as a throne or a building, to one of those.</summary>
	private readonly HashSet<string> _without = [];

	/// <summary>What each room indoors is for, or its terrain, by the room's id.</summary>
	private readonly Dictionary<string, string?> _types = [];
	private readonly HashSet<string> _liquids;

	/// <summary>The types of land that a wall is open for: the liquid ones, and rivers.</summary>
	private readonly HashSet<string> _waters;

	/// <summary>The places of the wall that have a door on their face.</summary>
	private readonly HashSet<(int X, int Y)> _closed = [];
	private readonly HashSet<string> _outdoors;
	private readonly IReadOnlyDictionary<string, string> _legend;
	private readonly string _built;

	/// <summary>Whether the face of an indoor wall hides more than half of the place south of it.</summary>
	private readonly bool _tall;

	/// <summary>How far down a piece of furniture against the north wall of a room stands, in tiles, to be in front of the face of the wall.</summary>
	private readonly float _ahead;

	/// <summary>The type of the rooms that stand on the land around the map.</summary>
	private readonly string _open;

	/// <summary>The open land behind the houses of a town, on a level with land around its rooms; null on another.</summary>
	private string? Behind => Edge is null ? null : _open;

	/// <summary>The rooms the plan is only of, for the inside of a building; null for the whole level.</summary>
	private readonly IReadOnlySet<string>? _within;

	/// <summary>The box of places the level takes.</summary>
	public (int Left, int Bottom, int Right, int Top) Box { get; private set; }

	/// <summary>The type of the land around the rooms of the level, which goes on past its edge; null on a floor above the ground, which has none.</summary>
	public string? Edge => Raised ? null : _spec.Indoors && _level == _building.Ground ? _spec.Around[^1] : _spec.Around[0];

	/// <summary>The floor under this one, which shows where this one has nothing; null on the ground floor and under it.</summary>
	public int? Under { get; }

	/// <summary>
	/// The box of places the level's own rooms take. <see cref="Box"/> is larger on an upper floor when the floors under it are larger,
	/// because they show around it.
	/// </summary>
	public (int Left, int Bottom, int Right, int Top) Own { get; }

	/// <summary>The exits that lead from this level to another, one up and one down for each room at most.</summary>
	public IReadOnlyList<Stair> Stairs => _stairs;

	/// <summary>An exit from a room to one on another level.</summary>
	/// <param name="Room">The room it leads from.</param>
	/// <param name="To">The room it leads to.</param>
	/// <param name="At">The place its picture stands on; null when the set has no picture for it, or the room has no space for one.</param>
	public sealed record Stair(string Room, string To, bool Up, (int X, int Y)? At);

	/// <summary>What the levels of one map share: where each room is, and the levels laid out so far.</summary>
	private sealed class Building
	{
		private readonly Dictionary<int, RoomPlan> _laid = [];

		public required MapDto Map { get; init; }
		public required TileSet Set { get; init; }
		public required string Key { get; init; }
		public required IReadOnlyDictionary<string, string> Legend { get; init; }
		public required int Seed { get; init; }
		public required CompassPlaces? Places { get; init; }

		/// <summary>Rooms whose buildings are drawn without their roofs and front walls.</summary>
		public required IReadOnlySet<string>? Open { get; init; }

		/// <summary>The pictures of the maps inside this one, and the level they are on.</summary>
		public required (int Level, IReadOnlyList<MapRegionSpot> Spots) Regions { get; init; }

		/// <summary>The rooms to draw alone; null for the whole level.</summary>
		public required IReadOnlySet<string>? Within { get; init; }

		/// <summary>The rooms of each level that are drawn, in the order of their dbrefs, with their cells.</summary>
		public required ILookup<int, (MapRoomDto Room, int X, int Y)> Rooms { get; init; }

		/// <summary>The level of every room that is drawn.</summary>
		public required IReadOnlyDictionary<string, int> LevelOf { get; init; }

		/// <summary>The exits between two rooms that are drawn, by the level they lead from, in the order of their dbrefs.</summary>
		public required ILookup<int, MapExitDto> Exits { get; init; }

		public static Building Of(MapDto map, TileSet set, string key, IReadOnlyDictionary<string, string> legend, int seed, IReadOnlySet<string>? without, IReadOnlySet<string>? open, IReadOnlySet<string>? within,
			(int Level, IReadOnlyList<MapRegionSpot> Spots) regions)
		{
			var places = map.Map.Kind == MapKinds.Compass ? CompassPlaces.Of(map) : null;
			var rooms = map.Rooms.DistinctBy(room => room.Id).Where(room => without?.Contains(room.Id) != true).OrderBy(room => CompassPlaces.Number(room.Id))
				.Select(room => (Room: room, Cell: places is null ? CompassPlaces.StoredCell(room) : places.Cells[room.Id]))
				.Where(room => room.Cell is var (x, y, _) && Math.Abs(x) <= Furthest && Math.Abs(y) <= Furthest)
				.Select(room => (room.Room, Cell: room.Cell.GetValueOrDefault())).ToList();
			var levels = rooms.ToDictionary(room => room.Room.Id, room => room.Cell.Z);
			return new()
			{
				Map = map,
				Set = set,
				Key = key,
				Legend = legend,
				Seed = seed,
				Places = places,
				Open = open,
				Regions = regions,
				Within = within,
				Rooms = rooms.ToLookup(room => room.Cell.Z, room => (room.Room, room.Cell.X, room.Cell.Y)),
				LevelOf = levels,
				Exits = map.Exits.Where(exit => exit.Destination is { } to && levels.ContainsKey(exit.Source) && levels.ContainsKey(to))
					.OrderBy(exit => CompassPlaces.Number(exit.Id)).ToLookup(exit => levels[exit.Source]),
			};
		}

		/// <summary>The rooms and corridors of a level, with nothing standing in them.</summary>
		public RoomPlan On(int level) => _laid.TryGetValue(level, out var plan) ? plan : _laid[level] = new(this, level);

		/// <summary>
		/// The level of the ground floor: 0, or the lowest level when that is higher. When a lower level has a room in the open, such as a
		/// garden, it is that one.
		/// </summary>
		public int Ground => _ground ??= FindGround();

		private int? _ground;

		private int FindGround()
		{
			var levels = Rooms.Select(level => level.Key).Order().ToList();
			var ground = levels is [> 0 and var lowest, ..] ? lowest : 0;
			return levels.TakeWhile(level => level < ground).Where(level => On(level).HasOpen).Append(ground).First();
		}
	}

	private readonly Building _building;

	/// <summary>Whether the level has nothing to draw.</summary>
	private readonly bool _empty;
	private readonly int _level;
	private readonly List<Stair> _stairs = [];

	/// <summary>The rooms of the level that an exit joins, one pair for each exit.</summary>
	private readonly IReadOnlyList<(Room From, Room To)> _joined = [];

	/// <summary>The places that stairs stand on.</summary>
	private readonly HashSet<(int X, int Y)> _climbed = [];

	/// <summary>Whether the level is above the ground floor. Such a floor has no land around it: the places with none of its own are empty.</summary>
	private bool Raised => _level > _building.Ground;

	/// <summary>Whether a room of the level is on open land.</summary>
	private bool HasOpen => _rooms.Any(room => _outdoors.Contains(room.Land));

	/// <summary>Lays out the rooms, streets and corridors of a level, and nothing that stands there.</summary>
	private RoomPlan(Building building, int level)
	{
		(_building, _level, _set, _key, _spec, _seed, _legend, _spacing) = (building, level, building.Set, building.Key, building.Set.Spec.Rooms!, building.Seed, building.Legend, building.Map.Spacing);
		_liquids = [.. _set.Spec.Grounds.Where(ground => ground.Liquid).SelectMany(ground => ground.Types)];
		_waters = [.. _set.Spec.Grounds.Where(TileSet.IsWater).SelectMany(ground => ground.Types)];
		_outdoors = _spec.Indoors && _spec.Around.Count > 1 ? [.. _set.Spec.Grounds.FirstOrDefault(ground => ground.Types.Contains(_spec.Around[1]))?.Types ?? []] : [];
		_built = _set.GroundAt(_set.Code(_spec.Room)) is { } floor ? Word(floor.Spec) : _spec.Room;
		_open = Ground(ground => ground.Types.Contains(_spec.Around[0])) ?? _spec.Around[0];
		if (_spec.Indoors && _set.GroundAt(_set.Code(_spec.Around[0])) is { } wall && _set.Layers[wall.Layer].Cliff is { } face)
			(_tall, _ahead) = (face.Height * 2 > _set.Side, Math.Max(0, (float)face.Height / _set.Side - 0.62f));

		foreach (var (room, x, y) in building.Rooms[level])
		{
			var drawn = IsWithin(room) ? new Room(room.Id, x, y, CompassPlaces.CellsOf(room, 0), CompassPlaces.CellsOf(room, 1), _built, null, null, _spacing, 0, 0) { Within = true }
				: Drawn(room, _legend, x, y) with { Bends = Wide && !_spec.Indoors && (room.Streets ?? building.Map.Streets) == StreetShapes.Bending };
			if (drawn.Within) _types[room.Id] = room.Landmark ?? room.Environment;
			_rooms.Add(drawn);
			for (var atY = 0; atY < drawn.Height; atY++)
				for (var atX = 0; atX < drawn.Width; atX++) _cells.TryAdd((drawn.X + atX, drawn.Y + atY), drawn);
		}

		var spots = building.Regions is var (on, there) && on == level ? there : [];
		_empty = _rooms.Count + spots.Count == 0;
		if (_empty) return;
		_within = building.Within;
		if (!_spec.Indoors) Pave();
		var ends = _rooms.Select(room => (room.Left, room.Bottom, room.Right, room.Top)).Concat(spots.Select(spot => (Left: spot.X, Bottom: spot.Y, Right: spot.X, Top: spot.Y))).ToList();
		Own = Box = (ends.Min(end => end.Left) - Margin, ends.Min(end => end.Bottom) - Margin, ends.Max(end => end.Right) + Margin, ends.Max(end => end.Top) + Margin);
		foreach (var spot in spots)
		{
			var cover = TilePictureName.Read(spot.Tile) is { } name && string.Equals(name.Set, _key, StringComparison.OrdinalIgnoreCase) ? _set.Covers.FirstOrDefault(cover => TileSet.PictureOf(cover) == name.Picture) : null;
			// The size of a picture from another set is not known yet. This leaves space for a large one.
			_taken.UnionWith(Footprint(spot.X, spot.Y, new(new(_key, ""), (double)(cover?.Width ?? 2 * _set.Side) / _set.Side, (double)(cover?.Height ?? 2 * _set.Side) / _set.Side)));
		}

		var byId = _rooms.ToDictionary(room => room.Id);
		// An exit and its way back are one street: with a kind of its own on only one of them, that is what both are drawn as.
		var kinds = building.Exits[level].Where(exit => Street(exit) is not null).ToLookup(exit => Ends(exit), Street);
		var joined = new List<(Room From, Room To, string? Kind)>();
		foreach (var exit in building.Exits[level])
			if (byId.TryGetValue(exit.Source, out var from) && byId.TryGetValue(exit.Destination!, out var to)
				&& CompassPlaces.IsStreet(exit, building.Places?.Strays.Contains(exit.Id) ?? false, from.Cells, to.Cells)) joined.Add((from, to, Street(exit) ?? kinds[Ends(exit)].FirstOrDefault()));
		_joined = [.. joined.Select(exit => (exit.From, exit.To))];
		if (_spec.Building.Count > 0) House(_joined, building.Open);
		_halls.UnionWith(_joined.Where(way => IsBoth(way.From, way.To)).SelectMany(way => Hall(way.From, way.To)));
		var bending = new List<(Room From, Room To, string? Kind)>();
		foreach (var (from, to, kind) in joined)
		{
			// Past the wall of a building, an exit is no longer part of the street.
			if (_enclosed.Contains(from.Id) && _enclosed.Contains(to.Id)) continue;
			if (from.Bends && to.Bends) bending.Add((from, to, kind));
			else Join(ToDoor(from, to), ToDoor(to, from), kind);
			Merge(from, to);
		}

		// The straight streets come first, so that the others can keep clear of them.
		foreach (var (from, to, kind) in bending.GroupBy(street => string.CompareOrdinal(street.From.Id, street.To.Id) < 0 ? (street.From.Id, street.To.Id) : (street.To.Id, street.From.Id))
			.Select(ways => ways.MaxBy(way => Width(way.Kind ?? _spec.Exit))))
			Join(from, to, kind);
		Mend();
		_without.UnionWith(_merged.Values.Distinct().SelectMany(rooms => rooms.Except([Main(rooms)])).Select(room => room.Id));
		// An exit from an indoor room to an outdoor one continues outside as a path.
		_paths.UnionWith(_streets.Where(at => Near(at.X, at.Y).Any(room => _outdoors.Contains(room.Land) && room.HasFloor(at.X, at.Y))));
	}

	/// <param name="set">The set, at any size, with a <see cref="PackageTileMapSpec.Rooms"/>.</param>
	/// <param name="key">What maps name the set by, <c>package/set</c>.</param>
	/// <param name="legend">What the map draws each terrain type as, where its legend says so.</param>
	/// <param name="without">Rooms to leave out of the picture; the others stay where they are.</param>
	/// <param name="open">Rooms whose buildings are drawn without their roofs and front walls.</param>
	/// <param name="within">Rooms to draw alone, each with the walls around it and nothing past them; null to draw the whole level.</param>
	/// <param name="regions">The pictures on the level of the maps inside this one, which nothing else is to stand on.</param>
	public RoomPlan(MapDto map, int level, TileSet set, string key, IReadOnlyDictionary<string, string> legend, int seed, IReadOnlySet<string>? without = null,
		IReadOnlySet<string>? open = null, IReadOnlySet<string>? within = null, IReadOnlyList<MapRegionSpot>? regions = null)
		: this(Building.Of(map, set, key, legend, seed, without, open, within, (level, regions ?? [])), level)
	{
		if (_empty) return;
		Under = Raised ? LookDown() : null;
		if (!_spec.Indoors)
		{
			Raise();
			Enclose(_joined);
			Build();
			return;
		}

		foreach (var climb in Climbs()) Climb(climb);
		Furnish();
		Doors();
		Arrange();
	}

	// ---- floors above and below

	/// <summary>
	/// The nearest floor below, down to the ground floor. Widens the picture to all of the floors below when one picture of a level can
	/// hold that many places.
	/// </summary>
	private int? LookDown()
	{
		var beneath = _building.Rooms.Select(rooms => rooms.Key).Where(level => level >= _building.Ground && level < _level).OrderDescending().ToList();
		var all = beneath.Select(level => _building.On(level).Own).Append(Own).ToList();
		var whole = (Left: all.Min(box => box.Left), Bottom: all.Min(box => box.Bottom), Right: all.Max(box => box.Right), Top: all.Max(box => box.Top));
		if (whole.Right - whole.Left < MapCellsDto.MaxSide && whole.Top - whole.Bottom < MapCellsDto.MaxSide) Box = whole;
		return beneath is [var nearest, ..] ? nearest : null;
	}

	/// <summary>
	/// The exits to other levels: for each room, the first that leads down and the first that leads up. The stairs of a room in a building are drawn
	/// with the inside of it.
	/// </summary>
	private IEnumerable<(Room From, MapExitDto Exit, bool Up)> Climbs()
	{
		var byId = _rooms.ToDictionary(room => room.Id);
		return _building.Exits[_level].Where(exit => _building.LevelOf[exit.Destination!] != _level && (_within?.Contains(exit.Source) ?? !_enclosed.Contains(exit.Source)))
			.Select(exit => (From: byId[exit.Source], Exit: exit, Up: _building.LevelOf[exit.Destination!] > _level))
			.DistinctBy(climb => (climb.From.Id, climb.Up)).OrderBy(climb => climb.Up);
	}

	/// <summary>Puts the stairs of an exit in its room.</summary>
	private void Climb((Room From, MapExitDto Exit, bool Up) climb)
	{
		var (room, exit, up) = climb;
		(int X, int Y)? at = null;
		if (StairsOf(up) is { } picture)
		{
			at = _spec.Indoors ? StairsAt(room, _building.On(_building.LevelOf[exit.Destination!]), exit.Destination!, up) : Corner(room, picture);
			if (at is { } place)
			{
				_climbed.Add(place);
				_standing[place] = picture.Name;
				if (_spec.Indoors && !_outdoors.Contains(room.Land) && Floor(place.X, place.Y + 1) is null) _off[place] = (0, _ahead);
			}

			// A room that is a stairwell has these stairs instead of those of its type.
			if (_spec.Indoors && room.Own is { } own && StandingOn(own).Any(cover => TileSet.PictureOf(cover) == picture.Name.Picture)) _without.Add(room.Id);
		}

		_stairs.Add(new(room.Id, exit.Destination!, up, at));
	}

	/// <summary>The set's picture of stairs that lead up or down.</summary>
	private Standing? StairsOf(bool up)
	{
		if ((up ? _spec.StairsUp : _spec.StairsDown)?.Split(':') is not [var name, .. var variant]) return null;
		return Pictures([name]) is [var cover, ..] ? Named(cover, variant is [var number] ? int.Parse(number, CultureInfo.InvariantCulture) - 1 : 0) : null;
	}

	/// <summary>
	/// The place for stairs in an indoor room: one that is free in the room on the other level too, when one is above the other, so
	/// that the stairs up and the stairs down are in the same corner. Against the north wall is best. The stairs from one level to the
	/// next start on the other side of the room than those to the level after, so that a room in the middle has space for both.
	/// </summary>
	private (int X, int Y)? StairsAt(Room room, RoomPlan other, string to, bool up)
	{
		var beyond = other._rooms.First(each => each.Id == to);
		var (lower, middle) = up ? (_level, room.Left + room.Right) : (other._level, beyond.Left + beyond.Right);
		var side = TileNoise.Mod(lower, 2) == 0 ? 1 : -1;
		var free = Places(room).Where(at => IsClear(room, at.X, at.Y)).Select(at => (at.X, at.Y)).ToList();
		var both = free.Where(at => other.Floor(at.X, at.Y)?.Id == to && other.IsClear(beyond, at.X, at.Y)).ToList();
		return (both.Count > 0 ? both : free).OrderBy(at => Floor(at.X, at.Y + 1) is null && (both.Count == 0 || other.Floor(at.X, at.Y + 1) is null) ? 0 : 1)
			.ThenBy(at => -Math.Sign(2 * at.X - middle) * side).ThenByDescending(at => Math.Abs(2 * at.X - middle)).ThenByDescending(at => at.Y)
			.Select(at => ((int X, int Y)?)at).FirstOrDefault();
	}

	private bool IsClear(Room room, int x, int y) => HasSpace(room, x, y) && !_paths.Contains((x, y));

	/// <summary>
	/// The place <paramref name="centre"/> names on the map of rooms <paramref name="map"/>: the one its room is at, or that of a
	/// position in cells. Null when the map does not show the room.
	/// </summary>
	public static (int X, int Y, int Z)? Centre(MapDto map, MapCentre centre)
	{
		if ((centre.Room is { } id ? OfRoom(id) : CompassPlaces.Cell(centre.At)) is not { } cell || Math.Abs(cell.X) > Furthest || Math.Abs(cell.Y) > Furthest) return null;
		return (cell.X * map.Spacing, cell.Y * map.Spacing, cell.Z);

		(int X, int Y, int Z)? OfRoom(string id) => map.Rooms.FirstOrDefault(room => room.Id == id) is not { } room ? null
			: map.Map.Kind == MapKinds.Compass ? CompassPlaces.Of(map).Cells[id]
			: CompassPlaces.StoredCell(room);
	}

	/// <summary>The place at <paramref name="x"/>, <paramref name="y"/>, inside <see cref="Box"/>; null where a floor above the ground has nothing. A place with no type has a picture and no ground.</summary>
	public MapCellDto? At(int x, int y)
	{
		var picture = _standing.GetValueOrDefault((x, y))?.ToString();
		var type = Type(x, y);
		// The windows in the outer wall of an upper floor are over the places south of it.
		if (_within is not null && !IsWithin(x, y) && (type is not null || !IsWithin(x, y + 1))) return null;
		return type is null && (picture is null || !_spec.Indoors) ? null : new(x, y, type ?? "") { Id = RoomAt(x, y)?.Id, Tile = picture };
	}

	/// <summary>
	/// Whether nothing stands on a place inside a room, whatever its ground has: its middle, the way to each exit, and some
	/// of the places along its south side, so that a store room or a library is not full from wall to wall. In a set with doors
	/// the corridors are clear too, and a room's furniture is what <see cref="Arrange"/> put there. In a town, a building stands on
	/// bare paving: no street lamp or tree is in its rooms while its roof is off.
	/// </summary>
	public bool Cleared(int x, int y) => _covered.Contains((x, y)) || _spec.Indoors && (Floor(x, y) is { } room ? IsKeptClear(room, x, y) : HasClearCorridor(x, y));

	private bool HasClearCorridor(int x, int y) => _spec.Door is not null && Corridor(x, y);

	private bool IsKeptClear(Room room, int x, int y)
	{
		if (OwnAt(room) == (x, y)) return false;
		var walked = _streets.Contains((x, y)) || _between.ContainsKey((x, y)) || room.Holds(x, y) || _climbed.Contains((x, y + 1));
		var arranged = _spec.Door is not null && !_outdoors.Contains(room.Land) && (Furniture(room) is not null || !HasSpace(room, x, y));
		return walked || arranged || HasClearCorridor(x, y) || y < room.Bottom && TileNoise.Share(_seed, x, y, Single) < 0.5;
	}

	/// <summary>
	/// How far to the right of the middle of its place, and below it, a picture stands, in tiles. The plain houses of a town
	/// each stand a little out of line; a room's own building does not.
	/// </summary>
	public (float Across, float Down) Off(int x, int y) => _off.GetValueOrDefault((x, y));

	/// <summary>The room whose south-west corner a place is.</summary>
	private Room? RoomAt(int x, int y) => TileNoise.Mod(x, _spacing) == 0 && TileNoise.Mod(y, _spacing) == 0
		&& _cells.TryGetValue((x / _spacing, y / _spacing), out var room) && (room.Left, room.Bottom) == (x, y) ? room : null;

	// ---- what each room is

	/// <summary>The type that gives a place the ground <paramref name="ground"/>: the one the land around the rooms has,
	/// else its first, but not one the map's legend draws as something else.</summary>
	private string Word(TileGroundSpec ground) =>
		_spec.Around.Concat(ground.Types).FirstOrDefault(type => ground.Types.Contains(type) && !_legend.ContainsKey(type)) ?? ground.Types[0];

	private Room Drawn(MapRoomDto room, IReadOnlyDictionary<string, string> legend, int x, int y)
	{
		if (room.Landmark is not { } landmark || TilePictureName.Read(room.Tile) is not null || _set.Code("", room.Tile) >= 0) return Drawn(room, room.Environment ?? "", legend, x, y);
		var stands = Drawn(room, landmark, legend, x, y);
		if (string.IsNullOrEmpty(room.Environment)) return stands;
		var on = Drawn(room, room.Environment, legend, x, y);
		// A kitchen is its floor. A landmark the set has nothing for leaves the terrain as it is.
		if (stands is { Own: null, Building: null }) return IsFloor(landmark, legend) ? stands : on;
		var unknown = _set.Code(room.Environment, legend.GetValueOrDefault(room.Environment)) < 0;
		// Nothing is built on water, so a building there keeps the ground of its own.
		var afloat = stands.Building is not null && _liquids.Contains(on.Land);
		// A study indoors, whose terrain is only a room, has the floor of a study.
		var furnished = _spec.Indoors && on.Land == _built && stands.Own is not null && !_outdoors.Contains(stands.Land);
		return unknown || afloat || furnished ? stands : stands with { Land = on.Land, Own = stands.Own ?? on.Own, Terrain = true };
	}

	/// <summary>Whether the set draws <paramref name="landmark"/>, or a landmark near it, as a kind of ground, such as a kitchen by its floor.</summary>
	private bool IsFloor(string landmark, IReadOnlyDictionary<string, string> legend)
	{
		if (StandardTypes.Of(landmark) is null || legend.ContainsKey(landmark)) return _set.Code(landmark, legend.GetValueOrDefault(landmark)) >= 0;
		return _spec.Indoors && StandardTypes.DrawnAs(landmark, word => _set.Spec.Grounds.Any(ground => ground.Types.Contains(word))) is { } drawn && StandardTypes.IsLandmark(drawn);
	}

	/// <summary><paramref name="room"/> drawn as <paramref name="type"/>, its terrain or its landmark.</summary>
	private Room Drawn(MapRoomDto room, string type, IReadOnlyDictionary<string, string> legend, int x, int y)
	{
		var (width, height) = (CompassPlaces.CellsOf(room, 0), CompassPlaces.CellsOf(room, 1));
		var asked = room.Tile ?? legend.GetValueOrDefault(type);
		if (TilePictureName.Read(asked) is { } picture)
		{
			var on = picture.On is { } id ? Ground(set => set.Id == id) : null;
			// The picture is loaded later, so its size is not known yet. This leaves space for a large one.
			return Of(on ?? _built, null, new(picture with { On = null }, 2, 2));
		}

		if (_set.GroundAt(_set.Code(type, asked)) is not { Spec: { Types.Count: > 0 } ground, Cover: var covers } || _spec.Indoors && asked is null && Outside(ground, type)) return Of(_built, null, null);
		// A gate is a part of its wall, and the street goes through it.
		if (ground.Wall is not null) return Of(_built, Word(ground), null);
		var shared = !Merges(ground, type) ? null : ground.Liquid ? ground.Id : Standard(type);
		if (ground.On is null || _spec.Land.Contains(ground.Id)) return Of(Word(ground), null, null) with { Shared = shared };
		var under = Ground(other => other.Id == ground.On) ?? _built;
		if (_spec.Indoors || !_spec.Buildings.Contains(ground.Id) || covers is not [var cover, ..]) return Of(under, Word(ground), null) with { Shared = shared };
		return Of(under, null, Named(cover, TileNoise.At(_seed, x, y, Look))) with { Housed = ground.Category is "homes" or "buildings", Shared = shared };

		Room Of(string land, string? own, Standing? building) => new(room.Id, x, y, width, height, land, own, building, _spacing, Reach(0), Reach(1));

		// A room of one cell or more leaves one place for the wall between it and the next. A smaller one has its share of those places, to the
		// nearest odd number, so that it keeps a middle for its exits.
		int Reach(int axis) => (int)Math.Round((Math.Min(1, room.Size is { Length: > 1 } size ? size[axis] : 1) * (_spacing - 1) - 1) / 2, MidpointRounding.AwayFromZero);
	}

	/// <summary>Whether rooms of a type drawn as <paramref name="ground"/> merge: the set names the type, or another word for it that has the same ground.</summary>
	private bool Merges(TileGroundSpec ground, string type) =>
		_spec.Merge.Contains(type) || _spec.Merge.Any(word => ground.Types.Contains(word) && Standard(word) == Standard(type));

	/// <summary>The standard type <paramref name="type"/> is a word for, or itself.</summary>
	private static string Standard(string type) => StandardTypes.Of(type)?.Name ?? type;

	/// <summary>
	/// Whether <paramref name="ground"/> is the rock, wall or open space around an indoor map, and only the nearest the set has to
	/// <paramref name="type"/>, such as a field. Such a room is drawn as a plain one. The open space also stands for the other words for it.
	/// </summary>
	private bool Outside(TileGroundSpec ground, string type) => !ground.Types.Contains(type)
		&& (ground.Types.Contains(_spec.Around[0]) || _spec.Around.Any(ground.Types.Contains) && StandardTypes.Of(type)?.Words.Any(ground.Types.Contains) != true);

	/// <summary>
	/// Gives the rooms of a town the ground of the town where their own is another: what stands in the middle of it, with most of
	/// the rooms around it in the town and at least two of them streets, and every home or building joined to it, one next to the
	/// other. Three such rooms or more side by side are a town of their own. A room that names its terrain keeps it.
	/// </summary>
	private void Pave()
	{
		Pave(_rooms.Where(room => room is { Building: not null, Terrain: false } && room.Land != _built).Where(room =>
		{
			var around = Around(room, 1).ToList();
			return around.Count(other => other.Land == _built) >= 2 && around.Count(other => other.Land == _built || other.Building is not null) >= 5;
		}).ToHashSet());

		var left = _rooms.Where(room => room is { Housed: true, Terrain: false } && room.Land != _built).ToHashSet();
		while (left.Count > 0)
		{
			var town = new HashSet<Room>();
			var (joined, next) = (false, new Queue<Room>([left.First()]));
			while (next.TryDequeue(out var room))
			{
				if (!left.Remove(room)) continue;
				town.Add(room);
				foreach (var beside in Around(room, 0))
				{
					joined |= beside.Land == _built;
					if (left.Contains(beside)) next.Enqueue(beside);
				}
			}

			if (joined || town.Count >= 3) Pave(town);
		}
	}

	private void Pave(HashSet<Room> rooms)
	{
		for (var i = 0; i < _rooms.Count; i++)
		{
			if (!rooms.Contains(_rooms[i])) continue;
			var room = _rooms[i] = _rooms[i] with { Land = _built };
			foreach (var cell in CellsOf(room).Where(cell => _cells[cell].Id == room.Id)) _cells[cell] = room;
		}
	}

	private static IEnumerable<(int X, int Y)> CellsOf(Room room) =>
		from y in Enumerable.Range(room.Y, room.Height) from x in Enumerable.Range(room.X, room.Width) select (x, y);

	/// <summary>The other rooms beside a room, on its four sides and, with a <paramref name="corner"/> of 1, at its corners.</summary>
	private IEnumerable<Room> Around(Room room, int corner)
	{
		var found = new HashSet<string> { room.Id };
		for (var y = room.Y - 1; y <= room.Y + room.Height; y++)
			for (var x = room.X - 1; x <= room.X + room.Width; x++)
			{
				var outside = (x < room.X || x >= room.X + room.Width ? 1 : 0) + (y < room.Y || y >= room.Y + room.Height ? 1 : 0);
				if (outside > 0 && outside <= 1 + corner && _cells.TryGetValue((x, y), out var other) && found.Add(other.Id)) yield return other;
			}
	}

	/// <summary>The first terrain type of the ground that <paramref name="which"/> picks; null when it has none.</summary>
	private string? Ground(Func<TileGroundSpec, bool> which) => _set.Spec.Grounds.FirstOrDefault(which) is { Types.Count: > 0 } ground ? Word(ground) : null;

	private Standing Named(TileSet.Cover cover, int chance) => new(new(_key, TileSet.PictureOf(cover), chance % cover.Spec.Variants + 1),
		(double)cover.Width / _set.Side, (double)cover.Height / _set.Side);

	/// <summary>The pictures of the set that <paramref name="names"/> name.</summary>
	private List<TileSet.Cover> Pictures(IReadOnlyList<string> names) =>
		[.. names.Select(name => _set.Covers.FirstOrDefault(cover => TileSet.PictureOf(cover) == name)).OfType<TileSet.Cover>()];

	// ---- streets

	/// <summary>
	/// The places from one room to the other: across corners first, then straight. A corridor has the place beside each
	/// corner too, so that no wall cuts it.
	/// </summary>
	/// <param name="kind">The type of the street; null for the ordinary one of the set.</param>
	private void Join(Room from, Room to, string? kind)
	{
		// The exit back takes the same way.
		if (string.CompareOrdinal(from.Id, to.Id) > 0) (from, to) = (to, from);
		var ((x, y), (toX, toY)) = (from.Nearest(to), to.Nearest(from));
		// Between two rooms in the open there is no corridor.
		var places = _outdoors.Contains(from.Land) && _outdoors.Contains(to.Land) ? _paths : _streets;
		Add(x, y);
		if (from.Bends && to.Bends && (x == toX || y == toY)) Bend();
		while ((x, y) != (toX, toY))
		{
			if (_spec.Indoors && x != toX && y != toY) places.Add((x + Math.Sign(toX - x), y));
			(x, y) = (x + Math.Sign(toX - x), y + Math.Sign(toY - y));
			Add(x, y);
		}

		// Goes on to the other room with bends, one cell of the map at a time. It is back on the straight line at the end of each.
		void Bend()
		{
			var (stepX, stepY) = (Math.Sign(toX - x), Math.Sign(toY - y));
			while ((x, y) != (toX, toY))
			{
				var last = (X: x, Y: y);
				foreach (var (at, aside) in Bends(x, y, stepX, stepY))
				{
					Add(at.X, at.Y);
					if (aside) _bent.Add(at);
					if (at.X != last.X && at.Y != last.Y) _corners.UnionWith([(at.X, last.Y), (last.X, at.Y)]);
					last = at;
				}

				(x, y) = (x + _spacing * stepX, y + _spacing * stepY);
			}
		}

		// Where streets of several kinds meet, the widest of them goes on through the others.
		void Add(int x, int y)
		{
			var type = kind ?? _spec.Exit;
			if (places.Add((x, y)) || Width(type) > Width(_kinds.GetValueOrDefault((x, y), _spec.Exit))) _kinds[(x, y)] = type;
		}
	}

	/// <summary>How far aside of the straight line a street of one cell is, at each place between its two ends, for each shape it may have.</summary>
	private static readonly Dictionary<int, int[][]> Shapes = new()
	{
		[6] = [[0, 1, 1, 0, 0], [0, 0, 1, 1, 0], [0, 1, 1, 1, 0]],
		[8] = [[0, 1, 1, 0, -1, -1, 0], [0, 0, 1, 1, 1, 0, 0], [0, 1, 1, 1, 1, 0, 0], [0, 1, 2, 2, 1, 0, 0], [0, 0, 1, 2, 2, 1, 0]],
	};

	/// <summary>
	/// The places of a street with bends from <paramref name="x"/>, <paramref name="y"/> over one cell of the map, and whether each is aside
	/// of the straight line. No bend comes beside another street, because the two would look like a crossing. Where none has space, the street is straight.
	/// </summary>
	private IEnumerable<((int X, int Y) At, bool Aside)> Bends(int x, int y, int stepX, int stepY)
	{
		var chance = TileNoise.At(_seed, 2 * x + _spacing * stepX, 2 * y + _spacing * stepY, Bending);
		var shapes = Shapes[_spacing];
		return Enumerable.Range(0, 2 * shapes.Length)
			.Select(turn => Places(shapes[(chance / 2 + turn / 2) % shapes.Length], (chance + turn) % 2 == 0 ? 1 : -1))
			.Append(Places(new int[_spacing - 1], 1))
			.First(places => !places.Any(place => place.Aside && Beside(place.At)));

		List<((int X, int Y) At, bool Aside)> Places(int[] shape, int side) =>
			[.. shape.Append(0).Select((aside, i) => ((x + (i + 1) * stepX + side * aside * stepY, y + (i + 1) * stepY + side * aside * stepX), aside != 0))];

		bool Beside((int X, int Y) at) =>
			(from dx in Enumerable.Range(-1, 3) from dy in Enumerable.Range(-1, 3) select (at.X + dx, at.Y + dy)).Any(_streets.Contains);
	}

	/// <summary>
	/// The type of street <paramref name="exit"/> is drawn as: its own terrain, when that is a way of the set or water, as a canal is.
	/// Null for the ordinary street, and on an indoor map, whose corridors are all alike.
	/// </summary>
	private string? Street(MapExitDto exit)
	{
		if (_spec.Indoors || exit.Environment is not { } type) return null;
		var code = _set.Code(type, _legend.GetValueOrDefault(type));
		return _set.WayType(code) ?? (_set.GroundAt(code) is { Spec: { Liquid: true, On: null } water } ? Word(water) : null);
	}

	/// <summary>The two rooms <paramref name="exit"/> joins, the same for the way back.</summary>
	private static (string, string) Ends(MapExitDto exit) =>
		string.CompareOrdinal(exit.Source, exit.Destination) < 0 ? (exit.Source, exit.Destination ?? "") : (exit.Destination ?? "", exit.Source);

	/// <summary>How wide a street of <paramref name="type"/> is, in pixels. A road crosses water on its way.</summary>
	private int Width(string type) => _set.WaysAt(_set.Code(type))?.Max(way => _set.Spec.Ways[way].Width) ?? 0;

	/// <summary>Makes two rooms side by side one large room, or gives them one building, when the set says rooms of their type share it.</summary>
	private void Merge(Room from, Room to)
	{
		if (from.Id == to.Id || !from.Merges(to)) return;
		var (left, right) = from.X <= to.X ? (from, to) : (to, from);
		var (low, high) = from.Y <= to.Y ? (from, to) : (to, from);
		var (bottom, top) = (Math.Max(from.Bottom, to.Bottom), Math.Min(from.Top, to.Top));
		var (first, last) = (Math.Max(from.Left, to.Left), Math.Min(from.Right, to.Right));
		// The opening is as wide as the narrower of the two.
		var (broad, tall) = (Math.Min(from.ReachX, to.ReachX), Math.Min(from.ReachY, to.ReachY));
		if (right.Left - left.Right == _spacing && bottom <= top) Open(left.Right + left.ReachX + 1, right.Left - right.ReachX - 1, bottom - tall, top + tall);
		else if (high.Bottom - low.Top == _spacing && first <= last) Open(first - broad, last + broad, low.Top + low.ReachY + 1, high.Bottom - high.ReachY - 1);
		else return;

		var (one, other) = (Together(from), Together(to));
		if (one == other) return;
		one.AddRange(other);
		foreach (var room in other) _merged[room.Id] = one;

		List<Room> Together(Room room) => _merged.TryGetValue(room.Id, out var rooms) ? rooms : _merged[room.Id] = [room];

		void Open(int fromX, int toX, int fromY, int toY)
		{
			for (var y = fromY; y <= toY; y++)
				for (var x = fromX; x <= toX; x++) _between.TryAdd((x, y), from);
		}
	}

	/// <summary>Takes away the piece of wall left where four rooms of one large room meet.</summary>
	private void Mend()
	{
		foreach (var ((x, y), room) in _between.ToList())
			foreach (var (atX, atY) in new[] { (x, y + 1), (x + 1, y) })
				if (!IsFloor(atX, atY) && IsFloor(atX, atY + 1) && IsFloor(atX, atY - 1) && IsFloor(atX + 1, atY) && IsFloor(atX - 1, atY)) _between[(atX, atY)] = room;

		bool IsFloor(int x, int y) => _between.ContainsKey((x, y));
	}

	/// <summary>The rooms drawn as one with <paramref name="room"/>, itself among them.</summary>
	private IReadOnlyList<Room> Whole(Room room) => _merged.TryGetValue(room.Id, out var rooms) ? rooms : [room];

	/// <summary>The one of the rooms drawn as one that has what they share: of the northernmost, the nearest to the middle.</summary>
	private static Room Main(List<Room> rooms)
	{
		var middle = rooms.Min(each => each.Left) + rooms.Max(each => each.Right);
		return rooms.OrderByDescending(each => each.Top).ThenBy(each => Math.Abs(each.Left + each.Right - middle)).ThenBy(each => each.X).First();
	}

	/// <summary>The room of an indoor map whose floor a place is; null for a wall, a corridor or the land outside.</summary>
	private Room? Floor(int x, int y) => Near(x, y).FirstOrDefault(room => room.HasFloor(x, y)) ?? _between.GetValueOrDefault((x, y));

	// ---- the ground

	/// <summary>The terrain type of a place; null for none.</summary>
	private string? Type(int x, int y) => _spec.Indoors ? Inside(x, y) : Outdoors(x, y);

	/// <summary>
	/// The ground of a place on a map with streets. Each layer has a type for its own places and null for the others, where the
	/// next layer shows.
	/// </summary>
	private string? Outdoors(int x, int y) =>
		OwnGround(x, y)
		?? (_streets.Contains((x, y)) ? _kinds.GetValueOrDefault((x, y), _spec.Exit) : null)
		?? (_wall.Contains((x, y)) ? _walled : null)
		?? (_rows.Contains((x, y)) ? _row : null)
		?? _yards.GetValueOrDefault((x, y))
		?? (_fringe.Contains((x, y)) ? Unpaved(x, y) : null)
		?? Outside(x, y);

	/// <summary>The ground a room has in its middle for what stands there; null where there is none.</summary>
	private string? OwnGround(int x, int y) => RoomAt(x, y) is { } room && !_without.Contains(room.Id) && !_opened.Contains(room.Id) ? room.Own : null;

	/// <summary>The ground of a place on a map of rooms with walls, in layers as <see cref="Outdoors"/> has them.</summary>
	private string? Inside(int x, int y)
	{
		var room = Floor(x, y);
		return (room is null ? null : OwnFloor(room, x, y))
			?? (_closed.Contains((x, y)) ? _spec.Around[0] : null)
			?? (_paths.Contains((x, y)) ? _set.Spec.Ways.FirstOrDefault()?.Types.FirstOrDefault() : null)
			?? room?.Land
			?? (Corridor(x, y) ? _spec.Exit : null)
			?? (InBuilding(x, y) ? _spec.Around[0] : null)
			?? Edge;
	}

	/// <summary>The ground at the place of an indoor room that is the room's own; null at the others. What stands on a floor the room names itself has that floor under it.</summary>
	private string? OwnFloor(Room room, int x, int y) => OwnAt(room) != (x, y) ? null : room.Terrain && _standing.ContainsKey((x, y)) ? room.Land : room.Own;

	/// <summary>Whether the level is an indoor one under the ground floor.</summary>
	public bool IsBuried => _spec.Indoors && _level < _building.Ground;

	/// <summary>Whether the level is one under the ground floor of a town, with nothing but the rooms of buildings on it.</summary>
	public bool IsCellar => !_spec.Indoors && _level < _building.Ground && _enclosed.Count > 0 && _enclosed.Count == _rooms.Count;

	/// <summary>Whether a place is only the rock or wall that fills an indoor level under the ground floor, away from its rooms, corridors and paths.</summary>
	public bool IsRock(int x, int y) => IsBuried && !_paths.Contains((x, y)) && Floor(x, y) is null && !InBuilding(x, y);

	/// <summary>Whether a place is in an indoor room or a corridor, or in the wall around one.</summary>
	private bool InBuilding(int x, int y)
	{
		// The wall of a room keeps to its cells, so it is thicker around a small room.
		if (Near(x, y).Any(other => !_outdoors.Contains(other.Land) && other.Holds(x, y, _spacing / 2))) return true;
		for (var dy = -1; dy <= 1; dy++)
			for (var dx = -1; dx <= 1; dx++)
				if (Corridor(x + dx, y + dy)) return true;
		return false;
	}

	/// <summary>
	/// Whether a place is part of a corridor. One that runs across the screen is two places high where the walls are tall: the face
	/// of the wall takes most of the upper one, so the floor that shows is level with the middle of the rooms and with the paths outside.
	/// </summary>
	private bool Corridor(int x, int y) => _streets.Contains((x, y))
		|| _tall && _streets.Contains((x, y - 1)) && !_paths.Contains((x, y - 1)) && (_streets.Contains((x - 1, y - 1)) || _streets.Contains((x + 1, y - 1)));

	/// <summary>
	/// The land at a place no street crosses: that of the room it is nearest to. Between two, built ground comes before
	/// open land, and open lands meet along a ragged line. A floor above the ground has only the land of its rooms. A town with a wall
	/// has ground out to its wall everywhere.
	/// </summary>
	private string? Outside(int x, int y)
	{
		var land = Unwalled(x, y);
		return _ringed.Contains((x, y)) && IsAir(land) && !Near(x, y).Any(room => room.Land == land) ? _built : land;

		// The sky around islands, the sea, and what is around a floor above the ground: a wall cannot stand there.
		bool IsAir(string? type) => type is null || _waters.Contains(_spec.Around[0]) && _spec.Around.Contains(type);
	}

	/// <summary>The land at a place no street crosses, on a map with no town walls.</summary>
	private string? Unwalled(int x, int y)
	{
		var near = Near(x, y).ToList();
		if (near.Count > 0)
		{
			var lands = near.Select(room => room.Land).Distinct(StringComparer.Ordinal).ToList();
			if (lands.Contains(_built)) return !Wide || NearStreet(x, y) ? _built : Behind;
			if (near.Count < Owners(x, y) && Edge is { } edge) lands.Add(edge);
			return lands.Count == 1 || TileNoise.InPatch(_seed, x, y, 3, 0.5, Shared) ? lands[0] : lands[1];
		}

		return Edge is not null && _spec.Around.Count > 1 && !_rooms.Any(room => room.Holds(x, y, _spacing + 1)) && TileNoise.InPatch(_seed, x, y, 5, 0.4, Woods) ? _spec.Around[1] : Edge;
	}

	private bool IsWet(int x, int y) => Outside(x, y) is { } land && _liquids.Contains(land);

	/// <summary>The land of the rooms nearest a place, leaving out those of the town, else the land around the rooms.</summary>
	private string? Unpaved(int x, int y) => Near(x, y).Select(room => room.Land).FirstOrDefault(land => land != _built) ?? Edge;

	/// <summary>The cells a place on one axis belongs to: the nearest, or both when it is midway.</summary>
	private (int First, int Last) Cells(int at)
	{
		var (cell, past) = ((int)Math.Floor((double)at / _spacing), TileNoise.Mod(at, _spacing));
		return past < _spacing / 2 ? (cell, cell) : past > _spacing / 2 ? (cell + 1, cell + 1) : (cell, cell + 1);
	}

	private int Owners(int x, int y) => (TileNoise.Mod(x, _spacing) == _spacing / 2 ? 2 : 1) * (TileNoise.Mod(y, _spacing) == _spacing / 2 ? 2 : 1);

	/// <summary>Whether a street or a room is close enough to a place for the paving of a town to reach it. The open land behind the houses is further away.</summary>
	private bool NearStreet(int x, int y)
	{
		for (var dy = -Paving; dy <= Paving; dy++)
			for (var dx = -Paving; dx <= Paving; dx++)
				if (_streets.Contains((x + dx, y + dy)) || RoomAt(x + dx, y + dy) is not null) return true;
		return false;
	}

	/// <summary>The rooms in the cells a place belongs to.</summary>
	private IEnumerable<Room> Near(int x, int y)
	{
		var ((left, right), (bottom, top)) = (Cells(x), Cells(y));
		for (var cellY = bottom; cellY <= top; cellY++)
			for (var cellX = left; cellX <= right; cellX++)
				if (_cells.TryGetValue((cellX, cellY), out var room)) yield return room;
	}

	// ---- buildings

	/// <summary>
	/// The place that has the ground of the room's own on an indoor map: the middle of the room. In a set with doors, a bed there
	/// would stand in front of the door north of it, so it is against the middle of the north wall when no door is there, else a corner
	/// with space for it, one at the south side when there is one, or at the north side for what stands at the wall. Null for a room with no ground of its own, or that leaves it to another.
	/// </summary>
	private (int X, int Y)? OwnAt(Room room)
	{
		if (room.Own is null || _without.Contains(room.Id)) return null;
		if (_spec.Door is null || _outdoors.Contains(room.Land)) return (room.Left, room.Bottom);
		var (one, other) = TileNoise.At(_seed, room.X, room.Y, Look) % 2 == 0 ? (room.Right + room.ReachX, room.Left - room.ReachX) : (room.Left - room.ReachX, room.Right + room.ReachX);
		(int X, int Y)[] spots = [((room.Left + room.Right) / 2, room.Top + room.ReachY), (one, room.Bottom - room.ReachY), (other, room.Bottom - room.ReachY), (one, room.Top + room.ReachY), (other, room.Top + room.ReachY)];
		if (Purpose(room)?.Spec.Stands == TileStanding.Wall) spots = [spots[0], .. spots[3..], .. spots[1..3]];
		return spots.Where(at => HasSpace(room, at.X, at.Y)).Append((room.Left, room.Bottom)).First();
	}

	/// <summary>
	/// Whether something can stand at a place inside a room of a house with doors: not in the middle or on the way to an exit, and not
	/// south of either, because furniture is higher than one place and would cover them.
	/// </summary>
	private bool HasSpace(Room room, int x, int y) => !Taken(x, y) && (Floor(x, y + 1) is null || !Taken(x, y + 1)) && !(y < room.Bottom && x >= room.Left && x <= room.Right);

	private bool Taken(int x, int y) => _streets.Contains((x, y)) || _climbed.Contains((x, y)) || Near(x, y).Any(room => room.Holds(x, y));

	/// <summary>
	/// The pictures that fill a room of this kind: those of its floor, such as the shelves of a library, else those of what it is for
	/// when there are several, such as the tombs of a crypt. Null for a room with none, or with only a few pieces here and there.
	/// </summary>
	private TileSet.Cover? Furniture(Room room) =>
		StandingOn(room.Land).FirstOrDefault(cover => cover.Spec is { Chance: >= 1, Group: false })
		?? (Purpose(room) is { Spec.Variants: > 1 } several ? several : null);

	/// <summary>The picture of what a room is for that takes one place, such as an altar; null for none.</summary>
	private TileSet.Cover? Purpose(Room room) => room.Own is null ? null
		: StandingOn(room.Own).FirstOrDefault(cover => cover.Spec is { Group: false, Landmark: false });

	/// <summary>The pictures that the set has for a terrain type.</summary>
	private IReadOnlyList<TileSet.Cover> StandingOn(string type) => _set.Standing(_set.Code(type));

	/// <summary>How far off the middle of its place something stands that is not in line with its neighbours.</summary>
	private (float Across, float Down) Astray(int x, int y)
	{
		return (Off(LooseAcross, 0), Off(LooseDown, 1));

		float Off(float most, int way) => (float)(2 * TileNoise.Share(_seed, x, y, Loose + 100 * way) - 1) * most;
	}

	/// <summary>The places of the floor of a room, with those between it and a room it is one with.</summary>
	private IEnumerable<(Room Room, int X, int Y)> Places(Room room) =>
		(from y in Enumerable.Range(room.Bottom - room.ReachY, room.Top - room.Bottom + 2 * room.ReachY + 1) from x in Enumerable.Range(room.Left - room.ReachX, room.Right - room.Left + 2 * room.ReachX + 1) select (room, x, y))
			.Concat(_between.Where(at => at.Value == room).Select(at => (room, at.Key.X, at.Key.Y)));

	/// <summary>How many pieces a room has of furniture that leaves space for people (<c>stands:</c>).</summary>
	private const int MostApart = 2;

	/// <summary>Puts the furniture in the rooms of a house with doors: first what the room is for, then each other piece once, on a place with space for it and nothing right behind or in front of it.</summary>
	private void Arrange()
	{
		// What stands outside a front door, such as a fountain, moves away from it far enough to show the door.
		foreach (var room in _rooms.Where(room => _outdoors.Contains(room.Land) && _standing.ContainsKey((room.Left, room.Top + room.ReachY))))
			if (OwnAt(room) is { } at && Purpose(room) is { } purpose && _standing.TryAdd(at, Named(purpose, TileNoise.At(_seed, room.X, room.Y, Piece)).Name)) _off[at] = (0, 0.5f);

		// Rooms that are one large room are furnished together.
		foreach (var room in _rooms.Where(room => !_outdoors.Contains(room.Land) && !_without.Contains(room.Id)))
		{
			var whole = Whole(room);
			var own = OwnAt(room);
			var (furniture, first, placed) = (Furniture(room), TileNoise.At(_seed, room.X, room.Y, Piece), 0);
			// The rooms of a set without doors are caves: what fills their floor grows there by itself, and the rest lies about in greater number.
			var cave = _spec.Door is null;
			if (cave && furniture != Purpose(room)) continue;
			if (own is { } at && Purpose(room) is { } purpose) Place(at.X, at.Y, purpose, purpose == furniture ? placed++ : 0);
			if (furniture is null) continue;
			var (stands, most) = (furniture.Spec.Stands, furniture.Spec.Stands == TileStanding.Anywhere ? furniture.Spec.Variants : MostApart);
			var spaces = whole.SelectMany(Places).Where(space => HasSpace(space.Room, space.X, space.Y) && (stands != TileStanding.Wall || Floor(space.X, space.Y + 1) is null))
				.OrderBy(space => TileNoise.At(_seed, space.X, space.Y, Piece));
			foreach (var (_, x, y) in spaces)
			{
				if (placed == most * (cave ? 2 : 1) * whole.Count) break;
				if (Holds(x, y) || Holds(x, y + 1) || Holds(x, y - 1)) continue;
				Place(x, y, furniture, placed++);
			}

			bool Holds(int x, int y) => (x, y) == own || _standing.ContainsKey((x, y));

			// What is against the north wall stands in front of the face of the wall.
			void Place(int x, int y, TileSet.Cover cover, int step)
			{
				_standing[(x, y)] = Named(cover, first % cover.Spec.Variants + step).Name;
				if (Floor(x, y + 1) is null) _off[(x, y)] = (0, _ahead);
				else if (cave) _off[(x, y)] = Astray(x, y);
			}
		}
	}

	/// <summary>A picture chosen for a room stands in the middle of it.</summary>
	private void Furnish()
	{
		foreach (var room in _rooms)
			if (room.Building is { } picture) _standing[((room.Left + room.Right) / 2, (room.Bottom + room.Top) / 2)] = picture.Name;
	}

	/// <summary>
	/// Hangs a door where a corridor goes straight through the wall of a room, and puts windows in the walls that have the open
	/// land behind them. What hangs on a wall stands on the place south of it, where the face of the wall is drawn.
	/// </summary>
	private void Doors()
	{
		var (door, side, front) = (Picture(_spec.Door), Picture(_spec.SideDoor), Picture(_spec.FrontDoor));
		var windows = Pictures(_spec.Windows);
		foreach (var room in _rooms.Where(room => !_outdoors.Contains(room.Land)))
		{
			for (var x = room.Left; x <= room.Right; x++)
			{
				if (Opens(x, room.Top + room.ReachY + 1, 0, 1)) HangDoor(x, room.Top + room.ReachY, 0, 1, door);
				var below = room.Bottom - room.ReachY - 2;
				if (Opens(x, below + 1, 0, -1)) HangDoor(x, below, 0, 1, IsOpen(x, below) ? front ?? door : door);
			}

			for (var y = room.Bottom; y <= room.Top; y++)
			{
				if (Opens(room.Right + room.ReachX + 1, y, 1, 0)) HangDoor(room.Right + room.ReachX + 1, y, 1, 0, side);
				if (Opens(room.Left - room.ReachX - 1, y, -1, 0)) HangDoor(room.Left - room.ReachX - 1, y, 1, 0, side);
			}
		}

		if (windows.Count == 0) return;
		foreach (var room in _rooms.Where(room => !_outdoors.Contains(room.Land)))
		{
			// A room full of furniture gives up one piece of it for a window, however wide the room is.
			var (full, given) = (Furniture(room) is not null, false);
			var own = OwnAt(room);
			var only = TileNoise.At(_seed, room.X, room.Y, Window) % 2 * 2 - 1;
			var (high, low) = (room.Top + room.ReachY, room.Bottom - room.ReachY - 2);
			for (var x = room.Left - room.ReachX; x <= room.Right + room.ReachX; x += 2)
			{
				if (IsOpen(x, high + 2) && (x, high) != own && (!full || !given && TileNoise.Mod(x - room.Left + room.ReachX, _spacing) - room.ReachX == only * room.ReachX))
				{
					Glaze(x, high);
					given = true;
				}

				if (IsOpen(x, low) && !_paths.Contains((x, low))) Glaze(x, low);
			}
		}

		// Whether a corridor crosses the wall here on its way straight out of the room, and does not turn inside the wall.
		bool Opens(int x, int y, int outX, int outY) => _streets.Contains((x, y)) && !_between.ContainsKey((x, y)) && _streets.Contains((x - outX, y - outY)) && _streets.Contains((x + outX, y + outY))
			&& !_streets.Contains((x + outY, y + outX)) && !_streets.Contains((x - outY, y - outX));

		void Hang(int x, int y, TileSet.Cover? cover)
		{
			if (cover is not null) _standing.TryAdd((x, y), Named(cover, TileNoise.At(_seed, x, y, Look)).Name);
		}

		// Two small rooms with a short corridor between them have one door there.
		void HangDoor(int x, int y, int alongX, int alongY, TileSet.Cover? cover)
		{
			if (_standing.ContainsKey((x + alongX, y + alongY)) || _standing.ContainsKey((x - alongX, y - alongY))) return;
			Hang(x, y, cover);
			// A thin wall goes on over a door in it.
			if (cover is not null && alongY > 0 && _spec.WallWidth > 0) _closed.Add((x, y + 1));
		}

		void Glaze(int x, int y)
		{
			var chance = TileNoise.At(_seed, x, y, Window + 100);
			Hang(x, y, windows[chance % windows.Count]);
		}

		TileSet.Cover? Picture(string? name) => name is null ? null : Pictures([name]).FirstOrDefault();
	}

	/// <summary>Whether a place is on the open land around an indoor map, and not in a room, a corridor or a wall.</summary>
	private bool IsOpen(int x, int y) => _spec.Around.Count > 1 && (_paths.Contains((x, y)) || Inside(x, y) is var type && (type is null || type == _spec.Around[1] || _outdoors.Contains(type)));

	private void Build()
	{
		// Rooms with the fewest free plots choose first.
		var plots = _rooms.Where(room => room.Building is not null && !_without.Contains(room.Id)).Select(room => (Room: room, Plots: PlotsOf(Whole(room)))).ToList();
		foreach (var (room, around) in plots.OrderBy(entry => entry.Plots.Count(plot => Fits(plot.X * _spacing + _spacing / 2, plot.Y * _spacing + 1, entry.Room.Building!))))
			if (Stand(room, room.Building!, around) is { } at)
			{
				_landmarks.UnionWith(Footprint(at.X, at.Y, room.Building!).Where(place => place.Y == at.Y));
				if (room.Terrain) _grounded[at] = room;
			}

		foreach (var climb in Climbs()) Climb(climb);
		var (corners, afloat) = (Pictures(_spec.Corners), Pictures(_spec.Afloat));
		foreach (var room in _rooms)
		{
			if (corners.Count > 0 && room.Land == _built && !IsGate(room) && TileNoise.Share(_seed, room.X, room.Y, CornerKind) < 0.6)
			{
				var chance = TileNoise.At(_seed, room.X, room.Y, CornerKind + 100);
				Corner(room, Named(corners[chance % corners.Count], chance / corners.Count));
			}

			if (afloat.Count > 0 && _liquids.Contains(room.Land)) Float(room, afloat);
		}

		Fill();
		Yards();
	}

	/// <summary>
	/// Paves the ground under and around each building that belongs to the town, so that none stands across the edge of the paving,
	/// and gives a building whose room names a terrain that terrain. A building without its roof keeps the paving it has with one.
	/// </summary>
	private void Yards()
	{
		var roofless = _buildings.Where(building => building.Open).SelectMany(building => building.Places).Where(place => !_standing.ContainsKey(place));
		foreach (var ((x, y), name) in _standing.Select(at => (at.Key, (TilePictureName?)at.Value)).Concat(roofless.Select(place => (place, (TilePictureName?)null))))
		{
			var own = _grounded.GetValueOrDefault((x, y))?.Land;
			if (own is null && !Belongs(x, y)) continue;
			var half = _set.Covers.FirstOrDefault(cover => TileSet.PictureOf(cover) == name?.Picture) is { } cover && cover.Width > Narrow * _set.Side ? 2 : 1;
			for (var dy = -1; dy <= 1; dy++)
				for (var dx = -half; dx <= half; dx++)
					if (!IsWet(x + dx, y + dy) && RoomAt(x + dx, y + dy) is null && (own is not null || !_yards.ContainsKey((x + dx, y + dy)))) _yards[(x + dx, y + dy)] = own ?? _built;
		}

		foreach (var room in _rooms.Where(room => room.Land == _built))
			for (var y = room.Bottom - _spacing / 2; y <= room.Top + _spacing / 2; y++)
				for (var x = room.Left - _spacing / 2; x <= room.Right + _spacing / 2; x++)
					if (AtEdge(x, y)) _fringe.Add((x, y));

		// Whether a place is two from the nearest street, with open land beyond it. More than half of those lose their paving, in runs.
		bool AtEdge(int x, int y)
		{
			if (Outside(x, y) != _built || TileNoise.InPatch(_seed, x, y, 2, 0.4, Fringe)) return false;
			for (var dy = -1; dy <= 1; dy++)
				for (var dx = -1; dx <= 1; dx++)
					if (_streets.Contains((x + dx, y + dy)) || RoomAt(x + dx, y + dy) is not null) return false;
			for (var dy = -1; dy <= 1; dy++)
				for (var dx = -1; dx <= 1; dx++)
					if (Outside(x + dx, y + dy) != _built) return true;
			return false;
		}
	}

	/// <summary>Whether the plot a place is on has a room of the town beside it.</summary>
	private bool Belongs(int x, int y) => Paves((int)Math.Floor((double)x / _spacing), (int)Math.Floor((double)y / _spacing));

	/// <summary>Whether the plot at cell <paramref name="left"/>, <paramref name="bottom"/> has a room of the town beside it.</summary>
	private bool Paves(int left, int bottom) => Enumerable.Range(0, 4).Any(at => _cells.TryGetValue((left + at % 2, bottom + at / 2), out var room) && room.Land == _built);

	/// <summary>The plots beside a room, the land between four cells, by the cell at their south-west corner: those on its north side first.</summary>
	private static IEnumerable<(int X, int Y)> Plots(Room room)
	{
		foreach (var y in new[] { room.Y + room.Height - 1, room.Y - 1 })
			for (var x = room.X + room.Width - 1; x >= room.X - 1; x--) yield return (x, y);
	}

	/// <summary>The plots beside any of <paramref name="rooms"/>, which have one building: those beside most of them first, then as <see cref="Plots"/> has them.</summary>
	private static List<(int X, int Y)> PlotsOf(IReadOnlyList<Room> rooms) => [.. rooms.SelectMany(Plots).GroupBy(plot => plot).OrderByDescending(plot => plot.Count())
		.ThenByDescending(plot => plot.Key.Y).ThenByDescending(plot => plot.Key.X).Select(plot => plot.Key)];

	/// <summary>Stands a room's building beside it, or in the middle of a large room. Gives where, or null when there is no space for it.</summary>
	private (int X, int Y)? Stand(Room room, Standing picture, List<(int X, int Y)> plots)
	{
		if (picture.Wide <= Narrow && Corner(room, picture) is { } corner) return corner;
		if (room.Width > 1 && room.Height > 1 && Put((room.Left + room.Right) / 2, (room.Bottom + room.Top) / 2, picture)) return ((room.Left + room.Right) / 2, (room.Bottom + room.Top) / 2);
		foreach (var (x, y) in plots.Select((plot, order) => (plot, order)).OrderBy(entry => Awkward(entry.plot)).ThenBy(entry => entry.order).Select(entry => entry.plot))
			if (Put(x * _spacing + _spacing / 2, y * _spacing + 1, picture)) return (x * _spacing + _spacing / 2, y * _spacing + 1);
		return null;

		// 0 for the best plot. Worse without a street in front of the building, and worst when a tall one hides a street behind it.
		double Awkward((int X, int Y) plot) => (picture.Tall > 3.2 && Street(plot.X, plot.Y + 1) ? 1 : 0) + (Street(plot.X, plot.Y) ? 0 : 0.5);
	}

	/// <summary>Whether a street runs along the south side of the plot at cell <paramref name="x"/>, <paramref name="y"/>.</summary>
	private bool Street(int x, int y) => Runs(x * _spacing + _spacing / 2, y * _spacing, 0, 1);

	/// <summary>Whether a street runs by a place halfway between two rooms, or aside of it in the direction given, where it bends.</summary>
	private bool Runs(int x, int y, int asideX, int asideY) => _streets.Contains((x, y))
		|| _bent.Count > 0 && new[] { -2, -1, 1, 2 }.Any(aside => _bent.Contains((x + aside * asideX, y + aside * asideY)));

	private (int X, int Y)? Corner(Room room, Standing picture)
	{
		foreach (var (x, y) in new[] { (room.Right + 1, room.Top + 1), (room.Left - 1, room.Top + 1), (room.Right + 1, room.Bottom - 1), (room.Left - 1, room.Bottom - 1) })
			if (Put(x, y, picture)) return (x, y);
		return null;
	}

	private void Float(Room room, List<TileSet.Cover> afloat)
	{
		(int X, int Y)[] spots = [(room.Right + 1, room.Bottom - 1), (room.Left - 1, room.Bottom - 2), (room.Right + 1, room.Top + 1)];
		for (var i = 0; i < spots.Length; i++)
		{
			var (x, y) = spots[i];
			if (TileNoise.Share(_seed, x, y, Afloat) > (i == 0 ? 0.8 : 0.3)) continue;
			if (!Enumerable.Range(-1, 3).All(dx => !_streets.Contains((x + dx, y)) && !_taken.Contains((x + dx, y)) && IsWet(x + dx, y))) continue;
			var chance = TileNoise.At(_seed, x, y, Afloat + 100);
			_standing[(x, y)] = Named(afloat[chance % afloat.Count], chance / afloat.Count).Name;
			_taken.Add((x, y));
		}
	}

	/// <summary>
	/// The places a picture takes up: those its foot is on, and those its front hides. Never deeper than the three places between
	/// two streets, so that the tallest tower still finds a place among them.
	/// </summary>
	private IEnumerable<(int X, int Y)> Footprint(int x, int y, Standing picture)
	{
		var (half, deep) = picture.Wide > Narrow ? (1, picture.Tall > 2.6 ? 3 : 2) : (0, Math.Min(1 + Hidden(picture.Tall), _spacing - 1));
		for (var dy = 0; dy < deep; dy++)
			for (var dx = -half; dx <= half; dx++) yield return (x + dx, y + dy);
	}

	/// <summary>How many places behind it a narrow picture hides, by how many tiles high it is.</summary>
	private static int Hidden(double tall) => Math.Max(0, (int)Math.Ceiling(tall - 2));

	private bool Fits(int x, int y, Standing picture) => Footprint(x, y, picture).All(at => Free(at.X, at.Y));

	/// <summary>Whether a place is dry, off the street and holds nothing.</summary>
	private bool Free(int x, int y) => !_streets.Contains((x, y)) && !_wall.Contains((x, y)) && !_corners.Contains((x, y)) && !_taken.Contains((x, y)) && !IsWet(x, y) && RoomAt(x, y)?.Own is null;

	private bool Put(int x, int y, Standing picture)
	{
		if (!Fits(x, y, picture)) return false;
		_standing[(x, y)] = Turned(x, y, picture.Name);
		_taken.UnionWith(Footprint(x, y, picture));
		return true;
	}

	/// <summary>
	/// The picture of a building that stands at a place, with its front to the nearest street. Where several are as near, the front is to
	/// the south, then the north, then the side.
	/// </summary>
	private TilePictureName Turned(int x, int y, TilePictureName front)
	{
		if (_spec.Facing.Count == 0 || front.Set != _key || !_spec.Facing.TryGetValue(front.Picture, out var sides)) return front;
		for (var away = 1; away <= 2; away++)
		{
			if (_streets.Contains((x, y - away))) return front;
			foreach (var (dx, dy, side) in new[] { (0, away, sides.North), (-away, 0, sides.West), (away, 0, sides.East) })
				if (_streets.Contains((x + dx, y + dy)))
					return side is not null && Pictures([side]) is [var cover] ? front with { Picture = side, Variant = (front.Variant - 1) % cover.Spec.Variants + 1 } : front;
		}

		return front;
	}

	/// <summary>
	/// Plain houses along the streets, on what is left of each plot beside a built room: two rows in the middle of the town,
	/// and at its edge one row with a garden behind. A home or a building away from any town has a few around it too, on the
	/// open land. None stands on the land of a room beside the town. In a large block they stand around its sides, where there is a street.
	/// </summary>
	private void Fill()
	{
		var (houses, gardens) = (Pictures(_spec.Houses), Pictures(_spec.Gardens));
		Rows();
		if (houses.Count == 0) return;
		var plots = _rooms.Where(room => room.Land == _built && !IsGate(room) || room.Housed && room.Land == _open && !Around(room, 1).Any(beside => beside.Land == _built)).SelectMany(Plots).Distinct().OrderByDescending(plot => plot.Y).ThenBy(plot => plot.X);
		foreach (var (x, y) in plots)
		{
			var (left, bottom) = (x * _spacing, y * _spacing);
			if (_row is not null && Paves(x, y)) continue;
			var (below, above) = (Street(x, y), Street(x, y + 1));
			if (!below && !above && !Runs(left, bottom + _spacing / 2, 1, 0) && !Runs(left + _spacing, bottom + _spacing / 2, 1, 0)) continue;
			var around = new[] { (x, y), (x + 1, y), (x, y + 1), (x + 1, y + 1) }.Count(_cells.ContainsKey);
			var inner = around >= 3 || Paved(left, bottom) >= 5;
			var last = -1;
			if (Wide)
			{
				Surround();
				continue;
			}

			var first = above && !below && !inner ? 2 : 1;
			for (var row = first; row <= (inner ? 3 : first); row += 2)
			{
				var chance = TileNoise.At(_seed, left, bottom + row, HouseKind);
				var cover = houses[chance % houses.Count];
				if ((double)cover.Width / _set.Side > Narrow)
				{
					Place(left + 2, bottom + row, cover);
					continue;
				}

				Place(left + 1, bottom + row, cover);
				// About half of the plots at the edge have one house instead of two.
				if (inner || TileNoise.Share(_seed, left, bottom, Single) < 0.55) Place(left + 3, bottom + row, cover);
			}

			if (gardens.Count > 0 && !inner && first == 1 && TileNoise.At(_seed, left, bottom, Garden) is var kind && kind % 3 > 0
				&& Enumerable.Range(left + 1, 3).All(at => Free(at, bottom + 2) && Free(at, bottom + 3)))
				Put(left + 2, bottom + 2, Named(gardens[kind / 3 % gardens.Count], kind / 7));

			// A house at every other place beside the streets around the block, with land behind them and a garden in it here and there.
			void Surround()
			{
				var end = _spacing - 1;
				// Beside a street that bends, the houses follow it, so any place may have one. The place where the straight street would be is the block's too.
				var bent = _bent.Any(at => at.X >= left - 2 && at.X <= left + _spacing + 2 && at.Y >= bottom - 2 && at.Y <= bottom + _spacing + 2);
				var (start, step) = bent ? (0, 1) : (1, 2);
				for (var up = start; up <= end; up += step)
				{
					for (var across = start; across <= end; across += step)
					{
						var (atX, atY) = (left + across, bottom + up);
						if (bent ? Crowded(atX, atY) : up > 1 && up < end && across > 1 && across < end) continue;
						if (!Beside(atX, atY)) continue;
						// About one place in six at the edge of the town, or away from it, has no house.
						var chance = TileNoise.At(_seed, atX, atY, HouseKind);
						if (!inner && TileNoise.Share(_seed, atX, atY, Single) < 0.17) continue;
						var narrow = houses.Where(house => (double)house.Width / _set.Side <= Narrow).ToList();
						var choice = narrow.Count > 0 ? narrow : houses;
						Place(atX, atY, choice[chance % choice.Count]);
					}
				}

				if (gardens.Count == 0) return;
				var kind = TileNoise.At(_seed, left, bottom, Garden);
				var middle = (X: left + _spacing / 2, Y: bottom + _spacing / 2 - 1);
				if (kind % 3 > 0 && Enumerable.Range(middle.X - 1, 3).All(at => Free(at, middle.Y) && Free(at, middle.Y + 1))) Put(middle.X, middle.Y, Named(gardens[kind / 3 % gardens.Count], kind / 7));
			}

			bool Crowded(int atX, int atY) => (from dx in Enumerable.Range(-1, 3) from dy in Enumerable.Range(-1, 3) select (atX + dx, atY + dy)).Any(_standing.ContainsKey);

			bool Beside(int atX, int atY) => new[] { (atX, atY - 1), (atX, atY + 1), (atX - 1, atY), (atX + 1, atY) }.Any(at => _streets.Contains(at) || _corners.Contains(at));

			void Place(int atX, int atY, TileSet.Cover chosen)
			{
				// A tower stands only where it hides no street, no other house and no part of a room's own building. Elsewhere a lower house takes its place.
				var from = houses.IndexOf(chosen);
				if (Enumerable.Range(0, houses.Count).Select(step => houses[(from + step) % houses.Count]).FirstOrDefault(house => Clear(house)) is not { } cover) return;
				var look = TileNoise.At(_seed, atX, atY, HouseLook) % cover.Spec.Variants;
				// Two alike do not stand side by side.
				if (look == last) look = (look + 1) % cover.Spec.Variants;
				last = look;
				// Only the place it stands on has to be free: the roofs in front may cover part of it.
				// The land of a room beside the town stays clear of the houses of the town.
				if (Belongs(atX, atY) && Near(atX, atY).Any(room => room.Land != _built)) return;
				if (!Free(atX, atY) || cover.Width > Narrow * _set.Side && !(Free(atX - 1, atY) && Free(atX + 1, atY))) return;
				_standing[(atX, atY)] = Turned(atX, atY, Named(cover, look).Name);
				_off[(atX, atY)] = Astray(atX, atY);
				for (var dx = cover.Width > Narrow * _set.Side ? -1 : 0; dx <= (cover.Width > Narrow * _set.Side ? 1 : 0); dx++) _taken.Add((atX + dx, atY));
				for (var dy = 1; dy <= Hidden((double)cover.Height / _set.Side); dy++) _taken.Add((atX, atY + dy));

				bool Clear(TileSet.Cover house)
				{
					var tall = (double)house.Height / _set.Side;
					var half = house.Width > Narrow * _set.Side ? 1 : 0;
					// In the slanted view, a house of about three tiles or more covers what stands across the street behind it too.
					var reach = Math.Max(tall > 2.9 ? _spacing : 0, (int)Math.Ceiling(tall - 1));
					// A low thing may stand in front of a building that rooms are in, but nothing that hides its wall.
					if (tall > 1.6 && Enumerable.Range(-half, 2 * half + 1).Any(dx => _covered.Contains((atX + dx, atY + 1)))) return false;
					return Enumerable.Range(1, Hidden(tall)).All(dy => !_streets.Contains((atX, atY + dy)) && !_taken.Contains((atX, atY + dy)))
						// A street that bends behind the house stays in sight.
						&& (_bent.Count == 0 || !Enumerable.Range(1, (int)Math.Ceiling(tall - 1)).Any(dy => _bent.Contains((atX, atY + dy)) || _corners.Contains((atX, atY + dy))))
						&& !Enumerable.Range(1, reach).Any(dy => Enumerable.Range(-half, 2 * half + 1).Any(dx => _landmarks.Contains((atX + dx, atY + dy))));
				}
			}
		}

		int Paved(int left, int bottom) => Enumerable.Range(0, 9).Count(at => Outside(left + 1 + at % 3 * (_spacing / 2 - 1), bottom + 1 + at / 3 * (_spacing / 2 - 1)) == _built);
	}
}

/// <summary>
/// The rooms and exits of a map no source stores places for, as its viewer may see them. It has no places until
/// <see cref="On"/> lays a level out for a tile set.
/// </summary>
internal sealed class RoomMapSource(MapDto rooms) : IWorldMapSource
{
	private RoomPlan? _plan;
	private int _level;
	private IReadOnlySet<string>? _without;

	public MapDto Rooms => rooms;

	/// <summary>The space of a map that is not laid out.</summary>
	public static MapSpaceDto Nowhere { get; } = new(MapSpaces.Square, 0, 0, -1, -1, []);

	/// <summary>
	/// The same map with each room <paramref name="tiles"/> names drawn as the ground or picture given there. Empty text lets the room's
	/// terrain and landmark decide. <see cref="MapRoomKeys.Terrain"/> and <see cref="MapRoomKeys.Landmark"/> after the room give it another of those,
	/// and the first after an exit makes it another kind of street. <see cref="MapRoomKeys.Streets"/> after the room, or alone for the whole map, gives the shape of streets.
	/// </summary>
	/// <param name="spacing">How many tiles apart the rooms are; null, or none of <see cref="TileRoomsSpec.Spacings"/>, for the map's own.</param>
	public RoomMapSource Drawn(IReadOnlyDictionary<string, string> tiles, int? spacing = null)
	{
		return new(rooms with
		{
			Rooms = [.. rooms.Rooms.Select(room => room with
			{
				Tile = Given(room.Id, room.Tile),
				Environment = Given(room.Id + MapRoomKeys.Terrain, room.Environment),
				Landmark = Given(room.Id + MapRoomKeys.Landmark, room.Landmark),
				Streets = StreetShapes.Read(Given(room.Id + MapRoomKeys.Streets, room.Streets)),
			})],
			Exits = [.. rooms.Exits.Select(exit => exit with { Environment = Given(exit.Id + MapRoomKeys.Terrain, exit.Environment) })],
			Spacing = spacing is { } apart && TileRoomsSpec.Spacings.Contains(apart) ? apart : rooms.Spacing,
			Streets = StreetShapes.Read(Given(MapRoomKeys.Streets, rooms.Streets)),
		});

		string? Given(string key, string? stored) =>
			!tiles.TryGetValue(key, out var given) ? stored : string.IsNullOrWhiteSpace(given) ? null : given.Trim().ToLowerInvariant();
	}

	/// <summary>
	/// The same map with each room of <paramref name="level"/> that is at most <paramref name="reach"/> cells from
	/// <paramref name="centre"/> as <paramref name="change"/> returns it. A room it returns null for is left out of the picture.
	/// </summary>
	public async ValueTask<RoomMapSource> ChangedAsync((int X, int Y) centre, int level, int reach, Func<MapRoomDto, ValueTask<MapRoomDto?>> change)
	{
		var places = rooms.Map.Kind == MapKinds.Compass ? CompassPlaces.Of(rooms) : null;
		var (changed, without) = (new List<MapRoomDto>(), new HashSet<string>());
		foreach (var room in rooms.Rooms)
		{
			var near = (places is null ? CompassPlaces.StoredCell(room) : places.Cells[room.Id]) is { } cell && cell.Z == level
				&& Math.Abs((long)cell.X - centre.X) <= reach && Math.Abs((long)cell.Y - centre.Y) <= reach;
			var drawn = near ? await change(room) : room;
			if (drawn is null) without.Add(room.Id);
			changed.Add(drawn ?? room);
		}

		return new(rooms with { Rooms = changed }) { _without = without };
	}

	/// <inheritdoc cref="RoomPlan.Cleared"/>
	public bool Cleared(int x, int y) => _plan?.Cleared(x, y) ?? false;

	/// <inheritdoc cref="RoomPlan.IsBuried"/>
	public bool IsBuried => _plan?.IsBuried ?? false;

	/// <inheritdoc cref="RoomPlan.IsCellar"/>
	public bool IsCellar => _plan?.IsCellar ?? false;

	/// <inheritdoc cref="RoomPlan.IsRock"/>
	public bool IsRock(int x, int y) => _plan?.IsRock(x, y) ?? false;

	/// <inheritdoc cref="RoomPlan.Stairs"/>
	public IReadOnlyList<RoomPlan.Stair> Stairs => _plan?.Stairs ?? [];

	/// <inheritdoc cref="RoomPlan.Edge"/>
	public string? Edge => _plan?.Edge;

	/// <inheritdoc cref="RoomPlan.Under"/>
	public int? Under => _plan?.Under;

	/// <summary><paramref name="window"/>, or all that is drawn of the level when the window holds all of the level's own rooms: on an upper floor, what shows of the floors under it too.</summary>
	public MapWindow Whole(MapWindow window) => _plan is { Own: var own, Box: var box } && window.Left <= own.Left && window.Bottom <= own.Bottom && window.Right >= own.Right && window.Top >= own.Top
		? new(window.Level, Math.Min(window.Left, box.Left), Math.Min(window.Bottom, box.Bottom), Math.Max(window.Right, box.Right), Math.Max(window.Top, box.Top)) : window;

	/// <inheritdoc cref="RoomPlan.Off"/>
	public (float Across, float Down) Off(int x, int y) => _plan?.Off(x, y) ?? default;

	/// <summary>The buildings on the level laid out.</summary>
	public IReadOnlyList<PlanBuilding> Buildings => _plan?.Buildings ?? [];

	/// <summary>The same map with the places of <paramref name="level"/>, and the space they take.</summary>
	/// <param name="open">Rooms whose buildings have no roof.</param>
	/// <param name="within">Rooms to lay out alone; null for all.</param>
	/// <param name="regions">The pictures of the maps inside this one.</param>
	public (RoomMapSource Source, MapSpaceDto Space) On(int level, TileSet set, string key, IReadOnlyDictionary<string, string> legend, int seed,
		IReadOnlySet<string>? open = null, IReadOnlySet<string>? within = null, IReadOnlyList<MapRegionSpot>? regions = null)
	{
		var plan = new RoomPlan(rooms, level, set, key, legend, seed, _without, open, within, regions);
		var (left, bottom, right, top) = plan.Box;
		return right > left ? (new(rooms) { _plan = plan, _level = level }, new(MapSpaces.Square, left, bottom, right, top, [level])) : (this, Nowhere);
	}

	public ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct) => new(new NotFound());

	public ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct)
	{
		var cells = new List<MapCellDto>();
		if (_plan is { Box: var (left, bottom, right, top) } plan && window.Level == _level)
		{
			for (var y = Math.Min(top, window.Top); y >= Math.Max(bottom, window.Bottom); y--)
				for (var x = Math.Max(left, window.Left); x <= Math.Min(right, window.Right); x++)
					if (plan.At(x, y) is { } place) cells.Add(place);
		}

		return new(new MapCellsDto(window.Level, window.Left, window.Bottom, window.Right, window.Top, cells, [], false));
	}

	public ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct) => new(false);
}
