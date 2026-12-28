using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// The buildings of a town whose rooms are on the map as well. The rooms with an indoor terrain that exits join are one building: it
/// covers them and the walls around them, and a front wall and a roof are put together over it from the pictures of the set.
/// </summary>
public sealed partial class RoomPlan
{
	/// <summary>Numbers for more kinds of random choice, after those the rest of the plan uses.</summary>
	private const int Wall = 60, Tiles = 61, Flue = 62, Kind = 63;

	/// <summary>How far the wall around a room is from the middle of it, in tiles.</summary>
	private int WallAway => _spacing / 2;

	/// <summary>The buildings on the level.</summary>
	public IReadOnlyList<PlanBuilding> Buildings => _buildings;

	private readonly List<PlanBuilding> _buildings = [];

	/// <summary>The rooms that are in a building.</summary>
	private readonly HashSet<string> _enclosed = [];

	/// <summary>The places of the buildings, the walls among them.</summary>
	private readonly HashSet<(int X, int Y)> _covered = [];

	/// <summary>The places of the corridors between the rooms the plan is only of, the walls beside them included.</summary>
	private readonly HashSet<(int X, int Y)> _halls = [];

	/// <summary>
	/// The places of the corridor between two rooms of a building that are not in neighbouring cells, with the walls beside it. None when another room
	/// is between them.
	/// </summary>
	private IEnumerable<(int X, int Y)> Hall(Room from, Room to)
	{
		if (string.CompareOrdinal(from.Id, to.Id) > 0) (from, to) = (to, from);
		var ((x, y), (toX, toY)) = (from.Nearest(to), to.Nearest(from));
		if (Math.Max(Math.Abs(toX - x), Math.Abs(toY - y)) <= _spacing) return [];
		var line = new List<(int X, int Y)> { (x, y) };
		while ((x, y) != (toX, toY)) line.Add((x, y) = (x + Math.Sign(toX - x), y + Math.Sign(toY - y)));
		return line.Any(at => _rooms.Any(room => room.Id != from.Id && room.Id != to.Id && room.Holds(at.X, at.Y))) ? []
			: line.SelectMany(at => from downY in Enumerable.Range(at.Y - 1, 3) from acrossX in Enumerable.Range(at.X - 1, 3) select (acrossX, downY));
	}

	/// <summary>Whether a room is part of a building here: its terrain is one of those indoors, and neither it nor its types have a picture chosen for them.</summary>
	private bool IsWithin(MapRoomDto room) => _spec.Building.Count > 0 && room.Tile is null
		&& StandardTypes.Of(room.Environment ?? "")?.Group == StandardTypeGroup.Indoors && !_legend.ContainsKey(room.Environment!) && !_legend.ContainsKey(room.Landmark ?? "");

	/// <summary>Whether the plan is only of some rooms, and these two are among them.</summary>
	private bool IsBoth(Room from, Room to) => _within is not null && _within.Contains(from.Id) && _within.Contains(to.Id);

	/// <summary>
	/// <paramref name="room"/> as a corridor to <paramref name="other"/> comes from it. The door of an open building is in its front wall, so a corridor from a
	/// street across a corner comes from straight below the door.
	/// </summary>
	private Room ToDoor(Room room, Room other) => _within is null || _within.Contains(room.Id) || !_within.Contains(other.Id) || room.Top >= other.Bottom || (room.Left <= other.Right && room.Right >= other.Left) ? room
		: room with { X = room.Right < other.Left ? other.X : other.X + other.Width - 1, Width = 1 };

	/// <summary>Whether a place is in one of the rooms the plan is only of, in a corridor between two of them, or in the walls around those.</summary>
	private bool IsWithin(int x, int y)
	{
		if (_halls.Contains((x, y))) return true;
		var ((left, right), (bottom, top)) = (Cells(x), Cells(y));
		for (var cellY = bottom; cellY <= top; cellY++)
			for (var cellX = left; cellX <= right; cellX++)
				if (_cells.TryGetValue((cellX, cellY), out var room) && _within!.Contains(room.Id)) return true;
		return false;
	}

	/// <summary>Finds the buildings: the rooms indoors that exits join, and the door each exit to the outside goes through.</summary>
	/// <param name="open">Rooms whose buildings have no roof.</param>
	private void House(IReadOnlyList<(Room From, Room To)> joined, IReadOnlySet<string>? open)
	{
		var rooms = _rooms.Where(room => room.Within).ToDictionary(room => room.Id);
		var beside = joined.SelectMany(way => new[] { (way.From, way.To), (From: way.To, To: way.From) }).ToLookup(way => way.From.Id, way => way.To);
		foreach (var first in rooms.Values)
		{
			if (_enclosed.Contains(first.Id)) continue;
			var (inside, next) = (new List<Room>(), new Queue<Room>([first]));
			var seen = new HashSet<string> { first.Id };
			while (next.TryDequeue(out var room))
			{
				inside.Add(room);
				foreach (var other in beside[room.Id].Where(other => other.Within && seen.Add(other.Id))) next.Enqueue(other);
			}

			var places = inside.SelectMany(room => from y in Enumerable.Range(room.Bottom - WallAway, room.Top - room.Bottom + 2 * WallAway + 1)
																						 from x in Enumerable.Range(room.Left - WallAway, room.Right - room.Left + 2 * WallAway + 1)
																						 select (x, y))
				.Concat(inside.SelectMany(room => beside[room.Id].Where(other => other.Within).SelectMany(other => Hall(room, other)))).ToHashSet();
			// The way in from the south is the one with a door to see.
			var ways = inside.SelectMany(room => beside[room.Id].Where(other => !other.Within).Select(other => (Room: room, Other: other)))
				.OrderBy(way => way.Other.Top < way.Room.Bottom ? 0 : 1).ThenBy(way => CompassPlaces.Number(way.Room.Id)).ToList();
			var fronts = ways.Where(way => way.Other.Top < way.Room.Bottom).Select(way => (Door: (way.Room.Nearest(way.Other).X, Y: way.Room.Bottom - WallAway), From: way.Other.Nearest(way.Room).X)).ToList();
			_fronts.AddRange(fronts);
			var building = new PlanBuilding(ways.Count > 0 ? ways[0].Room.Id : inside.MinBy(room => CompassPlaces.Number(room.Id))!.Id, [.. inside.Select(room => room.Id)], places,
				fronts.Select(front => front.Door).ToHashSet(), inside.Any(room => open?.Contains(room.Id) == true));
			_enclosed.UnionWith(building.Rooms);
			// Of two buildings side by side, the first has the wall between them.
			places.ExceptWith(_covered);
			_covered.UnionWith(places);
			if (places.Count > 0) _buildings.Add(building);
			else
			{
				// Where another building already has every place of it, the two are drawn as one.
				var at = _buildings.FindIndex(other => other.Places.Contains((inside[0].Left, inside[0].Bottom)));
				var other = _buildings[at];
				_buildings[at] = other with { Rooms = [.. other.Rooms, .. building.Rooms], Doors = other.Doors.Union(building.Doors).ToHashSet(), Open = other.Open || building.Open };
			}
		}
	}

	/// <summary>The doors in the front walls, and how far east the room is that the street of each comes from.</summary>
	private readonly List<((int X, int Y) Door, int From)> _fronts = [];

	/// <summary>Takes a street that comes to a building across a corner on along its front, to the place before its door.</summary>
	private void Approach(int x, int y, int from)
	{
		var step = Math.Sign(from - x);
		if (_streets.Contains((x, y)) || step == 0) return;
		var way = Enumerable.Range(0, Math.Abs(from - x) + 1).Select(away => (X: x + away * step, Y: y)).TakeWhile(at => !_covered.Contains(at)).ToList();
		var end = way.FindIndex(_streets.Contains);
		if (end < 0) return;
		foreach (var at in way.Take(end))
		{
			_streets.Add(at);
			if (_kinds.TryGetValue(way[end], out var kind)) _kinds[at] = kind;
		}
	}

	/// <summary>Puts the front wall and the roof of each building over its places, but for those that are open.</summary>
	private void Raise()
	{
		_streets.ExceptWith(_covered);
		foreach (var ((x, y), from) in _fronts) Approach(x, y - 1, from);
		_taken.UnionWith(_covered);
		for (var number = 0; number < _buildings.Count; number++)
		{
			var building = _buildings[number];
			foreach (var (x, y) in building.Places)
			{
				_yards[(x, y)] = _built;
				// The roof hides what is right behind the building.
				if (!_covered.Contains((x, y + 1))) _taken.Add((x, y + 1));
			}

			if (building.Open) continue;
			var types = building.Rooms.Select(id => _types.GetValueOrDefault(id)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
			var spec = _spec.Building.FirstOrDefault(kind => kind.Types.Any(type => types.Contains(type) || types.Any(other => StandardTypes.Of(other) is { } standard && standard == StandardTypes.Of(type))))
				?? Plain(building);
			var roofs = Blocks(building.Places).Select(block => new PlanRoof(block.Left, block.Bottom, block.Right, block.Top)).ToList();
			foreach (var roof in roofs) Roof(building, spec, roof);
			_buildings[number] = building with { Roofs = roofs };
		}
	}

	/// <summary>The kind of a building whose rooms are for nothing in particular: one of those that name no types.</summary>
	private TileBuildingSpec Plain(PlanBuilding building)
	{
		var plain = _spec.Building.Where(kind => kind.Types.Count == 0).ToList();
		return plain.Count == 0 ? _spec.Building[0] : plain[TileNoise.At(_seed, CompassPlaces.Number(building.Entrance), 0, Kind) % plain.Count];
	}

	/// <summary>The rectangles that <paramref name="places"/> make up, from the south-west: each as wide as it can be, and then as high.</summary>
	private static List<(int Left, int Bottom, int Right, int Top)> Blocks(IReadOnlySet<(int X, int Y)> places)
	{
		var (blocks, done) = (new List<(int, int, int, int)>(), new HashSet<(int X, int Y)>());
		foreach (var (x, y) in places.OrderBy(place => place.Y).ThenBy(place => place.X))
		{
			if (done.Contains((x, y))) continue;
			var (right, top) = (x, y);
			while (Has(right + 1, y)) right++;
			while (Enumerable.Range(x, right - x + 1).All(at => Has(at, top + 1)) && !Has(x - 1, top + 1) && !Has(right + 1, top + 1)) top++;
			for (var atY = y; atY <= top; atY++)
				for (var atX = x; atX <= right; atX++) done.Add((atX, atY));
			blocks.Add((x, y, right, top));
		}

		return blocks;

		bool Has(int x, int y) => places.Contains((x, y)) && !done.Contains((x, y));
	}

	/// <summary>Puts the pictures of <paramref name="spec"/> on the places of one rectangle of a building.</summary>
	private void Roof(PlanBuilding building, TileBuildingSpec spec, PlanRoof roof)
	{
		var (left, bottom, right, top) = roof;
		var flue = right - left < 3 ? -1 : left + 1 + TileNoise.At(_seed, left, bottom, Flue) % (right - left - 1);
		string?[] hasEnds = [spec.Front, spec.Roof, spec.Ridge, spec.Behind, spec.Back];
		for (var y = bottom; y <= top; y++)
		{
			for (var x = left; x <= right; x++)
			{
				var end = x == left && !building.Places.Contains((x - 1, y)) ? 0 : x == right && !building.Places.Contains((x + 1, y)) ? 1 : -1;
				// A wall with more of the building in front of it is behind that part's roof.
				var front = y == bottom && !building.Places.Contains((x, y - 1));
				var name = front ? Face(x, y, end >= 0) : Slope(x, y);
				if (Pictures([name]) is not [var cover]) continue;
				var variants = cover.Spec.Variants;
				var chance = TileNoise.At(_seed, x, y, front ? Wall : Tiles);
				// The first two looks of a picture with ends are its west and its east end.
				var look = !hasEnds.Contains(name) ? chance % variants : end >= 0 ? end : chance % (variants - 2) + 2;
				_standing[(x, y)] = new(_key, TileSet.PictureOf(cover), look + 1);
			}
		}

		// The picture of the front wall at a place.
		string Face(int x, int y, bool atEnd) =>
			(atEnd ? null : building.Doors.Contains((x, y)) ? spec.Door : TileNoise.Mod(x - left, 2) == 0 ? spec.Window : null) ?? spec.Front;

		// The picture of the roof at a place, from the front slope up to the ridge and down behind it.
		string Slope(int x, int y) => y.CompareTo(roof.Ridge) switch
		{
			< 0 => spec.Roof,
			0 => (x == flue ? spec.Chimney : null) ?? spec.Ridge,
			_ => y == top ? spec.Back : spec.Behind,
		};
	}
}

/// <summary>A building of a town and the rooms in it.</summary>
/// <param name="Entrance">The room its door leads to, or the lowest numbered when no exit goes outside.</param>
/// <param name="Rooms">Every room in it.</param>
/// <param name="Places">The places it covers, its outer walls among them.</param>
/// <param name="Doors">The places in its front wall that an exit to the south goes out through.</param>
/// <param name="Open">Whether it is drawn without its roof and front wall.</param>
public sealed record PlanBuilding(string Entrance, IReadOnlyList<string> Rooms, IReadOnlySet<(int X, int Y)> Places, IReadOnlySet<(int X, int Y)> Doors, bool Open)
{
	/// <summary>The roofs over it, one for each rectangle of its places. Empty while it is open.</summary>
	public IReadOnlyList<PlanRoof> Roofs { get; init; } = [];
}

/// <summary>A roof over a rectangle of places. It slopes up from the front and from the back to a ridge from west to east.</summary>
public sealed record PlanRoof(int Left, int Bottom, int Right, int Top)
{
	/// <summary>The row of places whose middle the ridge is over.</summary>
	public int Ridge => Bottom + (Top - Bottom + 1) / 2;
}
