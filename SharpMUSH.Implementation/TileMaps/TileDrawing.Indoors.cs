namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What stands or hangs beside the walls of an indoor set.</summary>
public abstract partial class TileDrawing
{
	/// <summary>How far into a room a tall piece may come forward from the wall behind it, in tiles from the wall's top edge.</summary>
	private const int Forward = 2;

	/// <summary>The layer of an indoor set's walls; -1 for a set of the outdoors.</summary>
	private readonly int _wall;

	/// <summary>The ground around the building of an indoor set, by its number; -1 for none.</summary>
	private readonly int _outside;

	/// <summary>The layer of an indoor set's walls and the number of the ground around its buildings.</summary>
	private static (int Wall, int Outside) Around(TileSet set)
	{
		if (set.Spec.Rooms is not { Indoors: true } rooms || Number(0) is not (>= 0 and var wall)) return (-1, -1);
		return (set.Grounds[wall].Layer, Number(1));

		int Number(int at) => at < rooms.Around.Count && set.Code(rooms.Around[at], null) is >= 0 and var code && code < set.Grounds.Count ? code : -1;
	}

	/// <summary>
	/// Moves a thing off the walls around its place. Seen from above, the top of a wall is nearer than all that is in the room, so nothing may
	/// lie over it: a tall piece comes forward until it is no higher than the wall behind it, and a wide one goes to the side. A window is in the
	/// middle of the wall's face. A door is a part of the wall and stays.
	/// </summary>
	private Thing Beside(Thing thing, int x, int y)
	{
		if (_wall < 0 || _set.Spec.Rooms is not { } rooms || Is(rooms.SideDoor)) return thing;
		var door = Is(rooms.Door) || Is(rooms.FrontDoor);
		if (door && _half <= 0) return thing;
		if (IsWall(x, y)) return door ? thing with { X = _lattice.Centre(x, y).X, Y = _lattice.Centre(x, y).Y + _side / 2 - Gained + FaceOf(_wall) + 1, Hung = true } : thing;
		var (behind, west, east, inside) = (IsWall(x, y + 1), IsWall(x - 1, y), IsWall(x + 1, y), _grid[x, y] != _outside);
		if (!behind && !west && !east && !inside) return thing;
		var (first, last, highest, lowest) = thing.Cover.Solid(thing.Variant);
		if (last < first) return thing;
		var (cx, cy) = _lattice.Centre(x, y);
		// Where the walls are thin, they are that much further away.
		var bare = _half > 0 && PartOf(x, y) == Part.Floor ? Gained : 0;
		var (left, right, top, tall) = (cx - _side / 2 - bare, cx + _side / 2 + bare, cy - _side / 2 - bare, thing.Cover.Height - highest);
		if (_set.Layers[_wall].Cliff is { Height: var high })
		{
			if (behind)
			{
				if (door) return thing with { X = cx, Y = top + high + 1, Hung = true };
				if (rooms.Windows.Any(Is)) return thing with { X = cx, Y = top + tall + Math.Max(1, (high - (lowest - highest + 1)) / 2), Hung = true };
				thing = thing with { Y = Math.Max(thing.Y - (inside ? bare : 0), top + Math.Min(tall, Forward * _side)) };
				// Its back is in front of the wall as well.
				if (inside) thing = thing with { Y = Math.Max(thing.Y, top + Math.Min(high + thing.Cover.Deep(thing.Variant), Forward * _side)) };
			}

			if (inside) thing = thing with { Lying = Math.Clamp(tall - high, 0, behind ? Math.Max(0, thing.Y - top - high) : tall) };
		}

		if (door) return thing;
		if (inside && west != east) thing = thing with { X = thing.X + (west ? -bare : bare) };
		var start = thing.X - thing.Cover.Width / 2;
		var (over, past) = (west ? Math.Max(0, left - start - first) : 0, east ? Math.Max(0, start + last + 1 - right) : 0);
		return over > 0 && past > 0 ? thing : thing with { X = thing.X + over - past };

		bool Is(string? name) => name is not null && TileSet.PictureOf(thing.Cover) == name;
	}

	/// <summary>Whether a pixel of the picture shows the top of a wall.</summary>
	private bool OnWall(int x, int y) => _wall >= 0 && _layer[(y + _pad) * _w + x + _pad] == _wall;
}
