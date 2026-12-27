namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Walls of an indoor set that are thinner than the places they are on.</summary>
/// <remarks>
/// A wall keeps to the middle of its places, and the floor on each side runs up to it. Where a floor goes through a wall, the wall has an
/// opening as wide as a door.
/// </remarks>
public abstract partial class TileDrawing
{
	/// <summary>
	/// How wide an opening in a wall is, and how far the one in a wall that runs up the screen is from the south side of its place, in tiles. The opening
	/// is in line with a path, which is in the middle of the place.
	/// </summary>
	private const float Opening = 0.69f, Sill = (1 - Opening) / 2;

	/// <summary>What a place is to the walls around it.</summary>
	private enum Part : byte
	{
		/// <summary>Floor, which reaches up to the walls beside it.</summary>
		Floor,
		Wall,

		/// <summary>Where the map has nothing.</summary>
		Nothing,

		/// <summary>An opening in a wall that runs across the screen.</summary>
		Across,

		/// <summary>An opening in a wall that runs up the screen: the only place of it, or the lower of two.</summary>
		Along,

		/// <summary>The upper place of an opening two places high.</summary>
		Above,
	}

	/// <summary>Half the width of a wall in pixels; 0 for walls as wide as their places.</summary>
	private readonly float _half;

	/// <summary>What each place of <see cref="_places"/> is. Empty for walls as wide as their places.</summary>
	private readonly Part[] _parts;

	/// <summary>How much of a place beside a wall's middle is floor, in pixels.</summary>
	private int Gained => _half > 0 ? (int)(_side / 2f - _half) : 0;

	private static float HalfOf(TileSet set, bool hex) => hex || set.Spec.Rooms is not { Indoors: true, WallWidth: > 0 and var width } ? 0 : width * (float)set.Side / (2f * set.Spec.Size);

	private int FaceOf(int layer) => _set.Layers[layer].Cliff?.Height ?? 0;

	/// <summary>Whether a place is painted as a door. One in a thin wall that runs across the screen hangs on the wall's face, and in one that runs up it there is an opening.</summary>
	private bool IsDoor(int x, int y) => _grid[x, y] is >= 0 and var code && code < _set.Grounds.Count && _set.Spec.Rooms!.Door is { } door
		&& _set.Grounds[code].Cover.Any(cover => TileSet.PictureOf(cover) == door);

	/// <summary>Whether a place is painted as wall.</summary>
	private bool IsBuilt(int x, int y) => _grid[x, y] is >= 0 and var code && code < _set.Grounds.Count && _set.Grounds[code].Layer == _wall && !IsDoor(x, y);

	private bool IsWall(int x, int y) => BaseLayer(x, y) == _wall;

	private bool IsFloor(int x, int y) => BaseLayer(x, y) is >= 0 and var layer && layer != _wall;

	private Part PartOf(int x, int y)
	{
		if (IsWall(x, y)) return Part.Wall;
		if (!IsFloor(x, y)) return Part.Nothing;
		if (IsWall(x - 1, y) && IsWall(x + 1, y)) return IsFloor(x, y + 1) && IsFloor(x, y - 1) && (IsRoom(x - 1, y, 0, 1) || IsRoom(x + 1, y, 0, 1)) ? Part.Across : Part.Floor;
		if (!IsFloor(x - 1, y) || !IsFloor(x + 1, y)) return Part.Floor;
		// The face of a tall wall hides most of the place south of it, so an opening there is two places high.
		var high = FaceOf(_wall) * 2 > _side && !(IsWall(x, y + 1) && IsWall(x, y - 1)) ? 2 : 1;
		var low = IsWall(x, y - 1) ? y : y - high + 1;
		if (!IsWall(x, low - 1) || !IsWall(x, low + high) || !IsRoom(x, low - 1, 1, 0) && !IsRoom(x, low + high, 1, 0)) return Part.Floor;
		return y == low ? Part.Along : Part.Above;
	}

	/// <summary>Whether a room, and not only a way as wide as an opening, is on some side of the wall beside an opening: one step from it or one step back.</summary>
	private bool IsRoom(int x, int y, int dx, int dy) => Holds(x + dx, y + dy) || Holds(x - dx, y - dy);

	private bool Holds(int x, int y) => IsFloor(x, y) && !(IsWall(x - 1, y) && IsWall(x + 1, y)) && !(IsWall(x, y - 1) && IsWall(x, y + 1));

	/// <summary>Gives the grounds around a pixel to the wall alone, or to the floor alone, by which side of a thin wall's edge it is on. A smooth set blends them there.</summary>
	/// <param name="u">The place coordinates of the pixel.</param>
	private void Narrow(double u, double v, Span<int> kinds, Span<float> shares)
	{
		var (x, y) = ((int)Math.Floor(u + 0.5), (int)Math.Floor(v + 0.5));
		var part = PartAt(x, y);
		var (across, down) = ((float)(u - x) * _side, (float)(y - v) * _side);
		var (beside, behind) = (across < 0 ? x - 1 : x + 1, down < 0 ? y + 1 : y - 1);
		var (sideways, upright) = (PartAt(beside, y) == Part.Floor, PartAt(x, behind) == Part.Floor);
		var inside = part switch
		{
			Part.Wall => Math.Min(Math.Min(sideways ? _half - Math.Abs(across) : _side, upright ? _half - Math.Abs(down) : _side),
				!sideways && !upright && PartAt(beside, behind) == Part.Floor ? _half - Math.Min(Math.Abs(across), Math.Abs(down)) : _side),
			Part.Across => Math.Min(upright ? _half - Math.Abs(down) : _side, Math.Abs(across) - Opening * _side / 2),
			Part.Along or Part.Above => Math.Min(sideways ? _half - Math.Abs(across) : _side, Beyond()),
			_ => -_side,
		};
		// The floor of an opening is its own; the rest of its place belongs to the rooms beside it.
		var (gap, own) = (part is Part.Across or Part.Along or Part.Above, BaseLayer(x, y));
		var within = gap && (part == Part.Across ? !upright || Math.Abs(down) <= _half : !sideways || Math.Abs(across) <= _half);
		var (nearest, rest) = (-1, 0f);
		Span<bool> floor = stackalloc bool[4];
		for (var k = 0; k < 4; k++)
		{
			// The places around a pixel are its own, those beside and behind it, and the one across the corner.
			var (atX, atY) = ((int)Math.Floor(u) + k % 2, (int)Math.Floor(v) + k / 2);
			var its = PartAt(atX, atY);
			floor[k] = kinds[k] >= 0 && its != Part.Wall && ((atX, atY) == (x, y) ? !gap || within : its == Part.Floor);
			if (!floor[k]) continue;
			rest += shares[k];
			if (nearest < 0 || shares[k] > shares[nearest]) nearest = k;
		}

		var under = nearest >= 0 ? kinds[nearest] : own;
		var share = _set.Smooth ? Math.Clamp(0.5f + inside / _side, 0, 1) : inside > 0 ? 1 : 0;
		if (share <= 0 && rest > 0)
		{
			for (var k = 0; k < 4; k++) (kinds[k], shares[k]) = floor[k] ? (kinds[k], shares[k] / rest) : (under, 0);
			return;
		}

		(kinds[0], kinds[1], kinds[2], kinds[3]) = (_wall, _wall, under, under);
		(shares[0], shares[1], shares[2], shares[3]) = (share, 0, 1 - share, 0);

		// How far outside the opening the pixel is. The end of the wall above it shows its face, and the opening is below that.
		float Beyond()
		{
			var line = part == Part.Above ? down - _side / 2f : down + _side / 2f;
			var (last, first) = ((1 - Sill) * _side, (1 - Sill - Opening) * _side - FaceOf(_wall));
			if (part == Part.Along && PartAt(x, y + 1) != Part.Above) first = Math.Max(first, 0);
			return Math.Max(first - line, line - last);
		}
	}

	/// <summary>Whether an opening is among the four places from one up and to the right.</summary>
	private bool IsGap(int x, int y)
	{
		for (var k = 0; k < 4; k++)
			if (PartAt(x + k % 2, y + k / 2) >= Part.Across) return true;
		return false;
	}

	private Part PartAt(int x, int y)
	{
		var at = (y - _placesBottom) * _placesAcross + x - _placesLeft;
		return at >= 0 && at < _parts.Length ? _parts[at] : Part.Nothing;
	}
}
