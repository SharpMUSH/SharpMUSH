using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>What stands between two squares of a dungeon.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum DungeonSideKind
{
	Wall,

	/// <summary>A door that anyone can open.</summary>
	Door,

	/// <summary>A door that looks like a wall.</summary>
	Secret,
}

/// <summary>A side of the square (<paramref name="X"/>, <paramref name="Y"/>), which is its north side (<c>n</c>) or its east side (<c>e</c>).</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct DungeonSide(int X, int Y, string Side, DungeonSideKind Kind);

/// <summary>A dungeon to put on a square map.</summary>
/// <param name="Places">The terrain type of every square of its rooms and passages.</param>
/// <param name="Sides">The walls and doors. The sides of its squares that are not here are open.</param>
/// <param name="Rooms">The number of rooms.</param>
/// <param name="Entrance">The square where people come in.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeDungeon(IReadOnlyDictionary<(int X, int Y), string> Places, IReadOnlyList<DungeonSide> Sides, int Rooms, (int X, int Y) Entrance)
{
	public int Count(DungeonSideKind kind) => Sides.Count(side => side.Kind == kind);
}

/// <summary>
/// Makes a dungeon: rooms, the passages between them, and the walls and doors around both. Every room can be reached. The same settings always give the
/// same dungeon, in the portal and on the server.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class DungeonMaker
{
	private const int Rock = -1, Passage = 0;

	private static readonly (int Dx, int Dy)[] Steps = [(0, 1), (1, 0), (0, -1), (-1, 0)];

	private readonly DungeonRecipe _recipe;
	private readonly DungeonTypes _types;
	private readonly int _width, _height;

	/// <summary>What each square belongs to: <see cref="Rock"/>, <see cref="Passage"/>, or the number of a room, from 1.</summary>
	private readonly int[,] _parts;
	private readonly List<List<(int X, int Y)>> _rooms = [];

	/// <summary>The sides between a room and a passage that a way leads through, in the order they were made.</summary>
	private readonly List<(int X, int Y, bool Up)> _openings = [];
	private readonly HashSet<(int X, int Y, bool Up)> _opened = [];
	private uint _state;

	private DungeonMaker(DungeonRecipe recipe, DungeonTypes types)
	{
		(_recipe, _types, _width, _height) = (recipe, types, recipe.Width, recipe.Height);
		_parts = new int[_width, _height];
		for (var x = 0; x < _width; x++)
			for (var y = 0; y < _height; y++)
				_parts[x, y] = Rock;
		_state = unchecked((uint)recipe.Seed * 7919u + 13u);
	}

	private bool Cave => _recipe.Kind == DungeonKinds.Cave;
	private bool Mine => _recipe.Kind == DungeonKinds.Mine;

	/// <summary>Makes the dungeon with its southwest corner at (<paramref name="x"/>, <paramref name="y"/>).</summary>
	/// <param name="types">Must have a type for the floor (<see cref="DungeonTypes.HasFloor"/>).</param>
	public static MadeDungeon Make(DungeonRecipe recipe, DungeonTypes types, int x, int y) => new DungeonMaker(recipe, types).Make(x, y);

	private MadeDungeon Make(int left, int bottom)
	{
		PlaceRooms();
		foreach (var (from, to) in Links()) Dig(from, to);
		var secrets = Secrets();
		var kinds = _openings.ToDictionary(side => side, side => secrets.Contains(side) ? DungeonSideKind.Secret : Next() < Doors ? DungeonSideKind.Door : (DungeonSideKind?)null);
		var entrance = new List<(int X, int Y)>();
		var places = Furnish(secrets, entrance);
		return new(places.ToDictionary(place => (place.Key.X + left, place.Key.Y + bottom), place => place.Value),
			[.. Sides(kinds).Select(side => side with { X = side.X + left, Y = side.Y + bottom })], _rooms.Count, (entrance[0].X + left, entrance[0].Y + bottom));
	}

	/// <summary>The share of the ways into rooms that have a door.</summary>
	private double Doors => _recipe.Kind switch
	{
		DungeonKinds.Cave => 0,
		DungeonKinds.Mine => 0.25,
		_ => 0.7,
	};

	private void PlaceRooms()
	{
		var (leastWide, mostWide, leastHigh, mostHigh) = _recipe.Kind switch
		{
			DungeonKinds.Cave => (5, 10, 4, 8),
			DungeonKinds.Mine => (2, 5, 2, 4),
			_ => (3, 8, 3, 6),
		};
		var boxes = new List<(int X, int Y, int Width, int Height)>();
		for (var tries = _recipe.Rooms * 80; tries > 0 && boxes.Count < _recipe.Rooms; tries--)
		{
			var (width, height) = (Between(leastWide, Math.Min(mostWide, _width - 2)), Between(leastHigh, Math.Min(mostHigh, _height - 2)));
			var (x, y) = (Between(1, _width - width - 1), Between(1, _height - height - 1));
			// Two squares of rock or more between rooms, so that a passage with its walls fits.
			if (boxes.Any(box => x < box.X + box.Width + 2 && x + width + 2 > box.X && y < box.Y + box.Height + 2 && y + height + 2 > box.Y)) continue;
			boxes.Add((x, y, width, height));
			_rooms.Add(Cave ? Chamber(x, y, width, height) : [.. from down in Enumerable.Range(y, height) from right in Enumerable.Range(x, width) select (right, down)]);
			foreach (var square in _rooms[^1]) _parts[square.X, square.Y] = _rooms.Count;
		}
	}

	/// <summary>An uneven chamber that fills most of the box, in one piece.</summary>
	private List<(int X, int Y)> Chamber(int left, int bottom, int width, int height)
	{
		var (middleX, middleY) = (left + (width - 1) / 2d, bottom + (height - 1) / 2d);
		var inside = new HashSet<(int X, int Y)>();
		for (var y = bottom; y < bottom + height; y++)
		{
			for (var x = left; x < left + width; x++)
			{
				var (dx, dy) = ((x - middleX) / (width / 2d), (y - middleY) / (height / 2d));
				if (dx * dx + dy * dy < 0.75 + Next() * 0.5) inside.Add((x, y));
			}
		}

		var middle = ((int)middleX, (int)middleY);
		inside.Add(middle);
		return [.. Flood(middle, (from, to) => inside.Contains(to)).OrderBy(square => square.Y).ThenBy(square => square.X)];
	}

	/// <summary>The rooms to join: each with the nearest one that is joined already, and some more that are close to each other.</summary>
	private List<(int From, int To)> Links()
	{
		var links = new List<(int From, int To)>();
		var joined = new List<int> { 0 };
		while (joined.Count < _rooms.Count)
		{
			var next = (from one in joined
									from other in Enumerable.Range(0, _rooms.Count)
									where !joined.Contains(other)
									orderby Apart(one, other), one, other
									select (one, other)).First();
			links.Add(next);
			joined.Add(next.other);
		}

		for (var one = 0; one < _rooms.Count; one++)
			for (var other = one + 1; other < _rooms.Count; other++)
				if (!links.Contains((one, other)) && !links.Contains((other, one)) && Apart(one, other) < Math.Max(12, _width * 0.45) && Next() * DungeonRecipe.MostWays < _recipe.Ways * 0.5)
					links.Add((one, other));
		return links;
	}

	private int Apart(int one, int other)
	{
		var (from, to) = (Middle(one), Middle(other));
		return Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y);
	}

	/// <summary>The square of a room that is nearest its middle.</summary>
	private (int X, int Y) Middle(int room)
	{
		var squares = _rooms[room];
		var (x, y) = (squares.Average(square => square.X), squares.Average(square => square.Y));
		return squares.MinBy(square => (square.X - x) * (square.X - x) + (square.Y - y) * (square.Y - y));
	}

	/// <summary>
	/// Digs the cheapest way from one room to another. It follows passages where there are any, and goes through as few rooms and doors as it can.
	/// </summary>
	private void Dig(int from, int to)
	{
		var (start, end) = (Middle(from), Middle(to));
		var cost = new Dictionary<(int X, int Y), double> { [start] = 0 };
		var before = new Dictionary<(int X, int Y), (int X, int Y)>();
		var open = new PriorityQueue<(int X, int Y), (double Cost, int Order)>();
		var bumps = new Dictionary<(int X, int Y), double>();
		var order = 0;
		open.Enqueue(start, (0, order));
		while (open.TryDequeue(out var at, out var known))
		{
			if (at == end) break;
			if (known.Cost > cost[at]) continue;
			foreach (var (dx, dy) in Steps)
			{
				var next = (X: at.X + dx, Y: at.Y + dy);
				if (!Inside(next)) continue;
				var straight = !before.TryGetValue(at, out var last) || (at.X - last.X, at.Y - last.Y) == (dx, dy);
				var total = known.Cost + Ground(next) + (straight ? 0 : Turn) + Through(at, next);
				if (cost.TryGetValue(next, out var least) && least <= total) continue;
				(cost[next], before[next]) = (total, at);
				open.Enqueue(next, (total, ++order));
			}
		}

		for (var at = end; at != start; at = before[at])
		{
			var back = before[at];
			if (Part(at) == Rock) _parts[at.X, at.Y] = Passage;
			if (Part(back) == Rock) _parts[back.X, back.Y] = Passage;
			if (Part(at) != Part(back) && _opened.Add(Side(at, back))) _openings.Add(Side(at, back));
		}

		double Ground((int X, int Y) square) => Part(square) switch
		{
			Rock => 2 + (Cave ? Bump(square) : 0),
			Passage => 0.6,
			_ => 1,
		};

		// Tunnels in a cave wind round the harder rock.
		double Bump((int X, int Y) square) => bumps.TryGetValue(square, out var bump) ? bump : bumps[square] = Next() * 4;

		double Through((int X, int Y) one, (int X, int Y) other)
		{
			var (here, there) = (Part(one), Part(other));
			if (Math.Max(here, Passage) == Math.Max(there, Passage) || _opened.Contains(Side(one, other))) return 0;
			var strange = there > Passage && there != from + 1 && there != to + 1 ? 12 : 0;
			return 5 + strange + (Beside(one, other).Any(_opened.Contains) ? 8 : 0);
		}
	}

	private double Turn => Cave ? 0 : Mine ? 4 : 1.5;

	/// <summary>The sides in line with the one between two squares, on both ends of it.</summary>
	private static IEnumerable<(int X, int Y, bool Up)> Beside((int X, int Y) one, (int X, int Y) other)
	{
		var side = Side(one, other);
		return side.Up ? [side with { X = side.X - 1 }, side with { X = side.X + 1 }] : [side with { Y = side.Y - 1 }, side with { Y = side.Y + 1 }];
	}

	/// <summary>
	/// Chooses the secret doors. The first ones hide a room, as long as two thirds of the rooms can be reached without them. The rest hide
	/// a second way. A side that lies behind another secret door is left as it is.
	/// </summary>
	private HashSet<(int X, int Y, bool Up)> Secrets()
	{
		var secrets = new HashSet<(int X, int Y, bool Up)>();
		var start = Middle(0);
		var most = _rooms.Count / 3;
		var choices = _openings.OrderBy(_ => Next()).ToList();
		while (secrets.Count < _recipe.Secrets)
		{
			var now = Hidden(secrets);
			var reached = Reached(secrets);
			var able = choices.Where(side => !secrets.Contains(side) && reached.Contains((side.X, side.Y)) && reached.Contains(side.Up ? (side.X, side.Y + 1) : (side.X + 1, side.Y))).Select(side => (Side: side, Hides: Hidden([.. secrets, side]))).Where(choice => choice.Hides <= most).ToList();
			if (able.Count == 0) break;
			var hiding = able.Where(choice => choice.Hides > now).ToList();
			secrets.Add((hiding.Count > 0 ? hiding.MinBy(choice => choice.Hides) : able[0]).Side);
		}

		return secrets;

		int Hidden(HashSet<(int X, int Y, bool Up)> shut)
		{
			var reached = Reached(shut);
			return _rooms.Count(room => !reached.Contains(room[0]));
		}

		HashSet<(int X, int Y)> Reached(HashSet<(int X, int Y, bool Up)> shut) => Flood(start, (one, other) => Open(one, other) && !shut.Contains(Side(one, other)));
	}

	/// <summary>Whether a way leads from a square to the one beside it, through a door or not.</summary>
	private bool Open((int X, int Y) one, (int X, int Y) other) =>
		Inside(other) && Part(other) != Rock && (Part(one) == Part(other) || _opened.Contains(Side(one, other)));

	private IEnumerable<DungeonSide> Sides(Dictionary<(int X, int Y, bool Up), DungeonSideKind?> openings)
	{
		for (var y = -1; y < _height; y++)
		{
			for (var x = -1; x < _width; x++)
			{
				foreach (var up in (bool[])[true, false])
				{
					var (one, other) = ((x, y), up ? (x, y + 1) : (x + 1, y));
					var (here, there) = (Inside(one) ? Part(one) : Rock, Inside(other) ? Part(other) : Rock);
					if (here == there) continue;
					var kind = openings.TryGetValue((x, y, up), out var opening) ? opening : DungeonSideKind.Wall;
					if (kind is { } stands) yield return new(x, y, up ? "n" : "e", stands);
				}
			}
		}
	}

	/// <summary>The terrain of every square: the floors, and what stands on them.</summary>
	/// <param name="entrance">Is given the square where people come in.</param>
	private Dictionary<(int X, int Y), string> Furnish(HashSet<(int X, int Y, bool Up)> secrets, List<(int X, int Y)> entrance)
	{
		var places = new Dictionary<(int X, int Y), string>();
		for (var y = 0; y < _height; y++)
			for (var x = 0; x < _width; x++)
				if (_parts[x, y] != Rock) places[(x, y)] = _types[_parts[x, y] == Passage ? DungeonPart.Passage : DungeonPart.Floor]!;

		// Where people walk in stays free, and so does the middle of a room, which the ways lead to.
		var free = _openings.SelectMany(side => ((int X, int Y)[])[(side.X, side.Y), side.Up ? (side.X, side.Y + 1) : (side.X + 1, side.Y)]).Concat(Enumerable.Range(0, _rooms.Count).Select(Middle)).ToHashSet();
		var way = Corners(0).FirstOrDefault(Middle(0));
		entrance.Add(way);
		Put(DungeonPart.Stairs, [way]);
		if (_rooms.Count > 1)
		{
			var largest = Enumerable.Range(1, _rooms.Count - 1).MaxBy(room => _rooms[room].Count);
			var reached = Flood(Middle(0), (one, other) => Open(one, other) && !secrets.Contains(Side(one, other)));
			Put(DungeonPart.Throne, Along(largest).Take(1));
			for (var room = 1; room < _rooms.Count; room++)
			{
				if (!reached.Contains(_rooms[room][0]) || room != largest && Next() < 0.2) Put(DungeonPart.Treasure, Corners(room).Take(1));
				else if (room != largest && Next() < 0.35) Put(DungeonPart.Tomb, Corners(room).Take(Between(1, 3)));
				if (Next() < 0.4) Put(DungeonPart.Water, Pool(room));
				if (Next() < 0.5) Put(DungeonPart.Mushrooms, Corners(room).Take(Between(1, 3)));
			}
		}

		return places;

		void Put(DungeonPart part, IEnumerable<(int X, int Y)> squares)
		{
			if (_types[part] is not { } type) return;
			foreach (var square in squares.ToList())
			{
				places[square] = type;
				free.Add(square);
			}
		}

		// The free squares of a room with rock on two sides or more, in no order.
		IEnumerable<(int X, int Y)> Corners(int room) =>
			_rooms[room].Where(square => !free.Contains(square) && Steps.Count(step => Outside(square, step, room)) >= 2).OrderBy(_ => Next()).ToList();

		// The free squares along the north wall of a room, the middle one first.
		IEnumerable<(int X, int Y)> Along(int room) =>
			_rooms[room].Where(square => !free.Contains(square) && Outside(square, (0, 1), room)).OrderBy(square => Math.Abs(square.X - Middle(room).X)).ThenBy(square => square.X).ToList();

		// A pool in a corner that leaves the rest of the chamber in one piece.
		IEnumerable<(int X, int Y)> Pool(int room)
		{
			var pool = new HashSet<(int X, int Y)>();
			if (Corners(room).ToList() is not [var first, ..]) return pool;
			foreach (var square in _rooms[room].Where(square => !free.Contains(square)).OrderBy(square => Math.Abs(square.X - first.X) + Math.Abs(square.Y - first.Y)).Take(Between(3, 8)))
			{
				pool.Add(square);
				var dry = Flood(Middle(room), (_, to) => Inside(to) && Part(to) == room + 1 && !pool.Contains(to));
				if (dry.Count + pool.Count != _rooms[room].Count) pool.Remove(square);
			}

			return pool;
		}
	}

	private bool Outside((int X, int Y) square, (int Dx, int Dy) step, int room) =>
		(square.X + step.Dx, square.Y + step.Dy) is var next && (!Inside(next) || Part(next) != room + 1);

	private static HashSet<(int X, int Y)> Flood((int X, int Y) start, Func<(int X, int Y), (int X, int Y), bool> leads)
	{
		var reached = new HashSet<(int X, int Y)> { start };
		var next = new Queue<(int X, int Y)>([start]);
		while (next.TryDequeue(out var at))
			foreach (var (dx, dy) in Steps)
				if ((at.X + dx, at.Y + dy) is var to && !reached.Contains(to) && leads(at, to))
				{
					reached.Add(to);
					next.Enqueue(to);
				}

		return reached;
	}

	/// <summary>The side between two squares beside each other, as the north or east side of one of them.</summary>
	private static (int X, int Y, bool Up) Side((int X, int Y) one, (int X, int Y) other) => (Math.Min(one.X, other.X), Math.Min(one.Y, other.Y), one.X == other.X);

	private bool Inside((int X, int Y) square) => square.X >= 0 && square.Y >= 0 && square.X < _width && square.Y < _height;

	private int Part((int X, int Y) square) => _parts[square.X, square.Y];

	/// <summary>The next number from 0 up to 1. It depends on the seed alone.</summary>
	private double Next()
	{
		unchecked
		{
			_state += 0x6D2B79F5;
			var mixed = (_state ^ (_state >> 15)) * (1 | _state);
			mixed = (mixed + (mixed ^ (mixed >> 7)) * (61 | mixed)) ^ mixed;
			return (mixed ^ (mixed >> 14)) / 4294967296d;
		}
	}

	/// <summary>A whole number from <paramref name="least"/> to <paramref name="most"/>, both included.</summary>
	private int Between(int least, int most) => most <= least ? least : least + (int)(Next() * (most - least + 1));
}
