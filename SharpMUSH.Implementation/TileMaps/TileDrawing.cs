using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Draws a rectangle of a map with a tile set. Every pixel is worked out from the places near it alone, so two pictures
/// that meet always match, and a picture may be drawn again at any time and come out the same.
/// </summary>
/// <remarks>
/// The ground at a pixel is shared between the places whose centres surround it: four on a square map, three on a hex one.
/// What stands where, and where ways run, is settled here; <see cref="PixelDrawing"/> and <see cref="SmoothDrawing"/> each
/// paint it in their own style.
/// </remarks>
public abstract partial class TileDrawing
{
	/// <summary>How far ragged edges stray, on land and on liquid.</summary>
	private protected const float LandStray = 0.34f, LiquidStray = 0.10f;

	/// <summary>How far apart the innermost and outermost stones of a worn edge are, in tiles.</summary>
	private const float WornStray = 0.45f;
	private readonly bool _worn;
	/// <summary>How many places wide a bridge may be and still be known for one by the water on both sides of it.</summary>
	internal const int Broadest = 4;

	internal static readonly byte[] Dither = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

	private protected readonly TileSet _set;
	private protected readonly TileLattice _lattice;
	private protected readonly TileGrid _grid;
	private protected readonly int _seed, _left, _top, _width, _height;

	/// <summary>The side of a tile, and how far outside the picture the ground is worked out, for the edges that reach in.</summary>
	private protected readonly int _side, _pad;

	/// <summary>The width and height of the ground worked out, padding included, and its left and top.</summary>
	private protected readonly int _w, _h, _x0, _y0;

	/// <summary>The layer at each pixel, padding included; -1 where there is none.</summary>
	private protected readonly short[] _layer;

	/// <summary>The layer of each place the ground takes from, a row at a time from the bottom left.</summary>
	private readonly int[] _places;
	private readonly int _placesLeft, _placesBottom, _placesAcross;

	/// <summary>How many places share a pixel.</summary>
	private protected readonly int _corners;

	private readonly Walls _walls;

	/// <summary>Whether some grounds of the set join, and whether some liquid of it runs on across corners.</summary>
	private readonly bool _joins, _diagonal;

	private protected TileDrawing(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		(_set, _lattice, _grid, _seed, _left, _top, _width, _height) = (set, lattice, grid, seed, left, top, width, height);
		// A flower that reaches into the picture stands clear of cliffs, and the edge of the one it might touch is up to a tile further away.
		(_side, _pad, _corners) = (set.Side, set.Side * (grid.Heights.Count > 0 ? 2 : 1) + 2, lattice.Group.Count);
		(_w, _h, _x0, _y0) = (width + 2 * _pad, height + 2 * _pad, left - _pad, top - _pad);
		_layer = new short[_w * _h];
		_worn = !lattice.Hex && set.Layers.Any(layer => layer.Worn);
		(_joins, _diagonal) = (set.Layers.Any(layer => layer.Joins.Count > 0), !lattice.Hex && set.Layers.Any(layer => layer.Diagonal));
		_walls = new(this);
		(_wall, _outside) = Around(set);
		_half = _wall < 0 ? 0 : HalfOf(set, lattice.Hex);
		var box = _lattice.Box(_x0, _y0, _w, _h);
		(_placesLeft, _placesBottom, _placesAcross) = (box.Left - 1, box.Bottom - 1, box.Right - box.Left + 3);
		_places = new int[_placesAcross * (box.Top - box.Bottom + 3)];
		for (var i = 0; i < _places.Length; i++) _places[i] = LayerAt(_placesLeft + i % _placesAcross, _placesBottom + i / _placesAcross);
		_parts = _half <= 0 || !_places.Contains(_wall) ? [] : [.. Enumerable.Range(0, _places.Length).Select(i => PartOf(_placesLeft + i % _placesAcross, _placesBottom + i / _placesAcross))];
		if (grid.Heights.Count == 0) return;
		_heights = new int[_places.Length];
		for (var i = 0; i < _heights.Length; i++) _heights[i] = HeightAt(_placesLeft + i % _placesAcross, _placesBottom + i / _placesAcross);
		_tall = new int[_layer.Length];
	}

	private static TileDrawing Of(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		var spans = TileSpans.Of(set, lattice, grid);
		return set.Smooth
			? new SmoothDrawing(set, lattice, spans.Ground, seed, left, top, width, height) { _spans = spans.Places }
			: new PixelDrawing(set, lattice, spans.Ground, seed, left, top, width, height) { _spans = spans.Places };
	}

	/// <summary>
	/// The picture of a rectangle, its frames laid out two to a row. In a pixel set red is each pixel's palette number and
	/// green how much lamp light reaches it, from 0 to 4; blue is the number's page (<see cref="TileSet.PageSize"/>). In a smooth set a pixel is its colour, its alpha is
	/// <see cref="SmoothDrawing.Unlit"/> less the lamp light that reaches it, or 0 where nothing is drawn, and a picture in
	/// which nothing moves has one frame.
	/// </summary>
	/// <param name="apart">Leaves out what stands on the ground, but not its shadows and light: <see cref="Things"/> gives it. The walls between rooms are where <see cref="Solids"/> has them.</param>
	public static TilePicture Draw(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height, bool apart = false) =>
		apart && Tall(set, lattice) is > 0 and var tall
			? Lowered(set, lattice, grid, seed, left, top, width, height, tall)
			: Of(set, lattice, grid, seed, left, top, width, height).Painted(apart);

	private TilePicture Painted(bool apart)
	{
		_upright = apart;
		return Run(apart);
	}

	private protected abstract TilePicture Run(bool apart);

	/// <summary>Works out which layer each pixel shows.</summary>
	private protected abstract void Settle();

	/// <summary>What stands on the ground inside a rectangle, each thing listed by the one rectangle its foot is in.</summary>
	public static IEnumerable<TileThing> Things(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		var drawing = Of(set, lattice, grid, seed, left, top, width, height);
		var standing = drawing.Standing(new Ways(drawing));
		return standing.Where(thing => thing.X >= left && thing.X < left + width && thing.Y >= top && thing.Y < top + height)
			.Select(thing => new TileThing(set.Sheet.Number(thing.Cover), thing.Variant, thing.X, thing.Y, thing.Phase, drawing.LightAt(standing, thing.X, thing.Y), thing.Hung ? TileThing.OnWall : thing.Lying, drawing.HeightUnder(thing)));
	}

	/// <summary>
	/// The box, in pixels of the map, of the picture that stands on a place, also when it stands on several places and this is one of them. Null when nothing does.
	/// </summary>
	public static (int Left, int Top, int Width, int Height)? StandingAt(TileSet set, TileLattice lattice, TileGrid grid, int seed, int x, int y)
	{
		var (left, top) = lattice.Centre(x, y);
		var drawing = Of(set, lattice, grid, seed, left - set.Side / 2, top - set.Side / 2, set.Side, set.Side);
		var (firstX, firstY) = drawing.FirstOfGroup(x, y);
		return drawing.Stand(new(drawing), firstX, firstY).FirstOrDefault() is { Cover: not null } thing ? (thing.X - thing.Cover.Width / 2, thing.Y - thing.Cover.Height, thing.Cover.Width, thing.Cover.Height) : null;
	}

	/// <summary>
	/// The flames whose light reaches into a rectangle, each where it burns in pixels of the map and as far as it reaches in
	/// tiles. One near an edge is among those of both rectangles there.
	/// </summary>
	public static IEnumerable<(TileGlowSpec Flame, int X, int Y)> Flames(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		if (!set.Covers.Any(cover => cover.Spec.Flame is not null)) return [];
		var drawing = Of(set, lattice, grid, seed, left, top, width, height);
		return from thing in drawing.Standing(new Ways(drawing))
					 where thing.Cover.Spec.Flame is not null
					 from lamp in thing.Cover.Spec.Light
					 let x = thing.X + lamp.X
					 let y = thing.Y + lamp.Y
					 where x + lamp.Reach > left && x - lamp.Reach < left + width && y + lamp.Reach > top && y - lamp.Reach < top + height
					 select (thing.Cover.Spec.Flame! with { Reach = Math.Round((double)lamp.Reach / set.Side, 2) }, x, y);
	}

	/// <summary>The smoke of what stands in a rectangle: what it is like, the foot of what it rises from in pixels of the map, and how far over that it starts, in tiles.</summary>
	public static IEnumerable<TileSmoke> Smokes(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		if (!set.Covers.Any(cover => cover.Spec.Smoke is not null)) return [];
		var drawing = Of(set, lattice, grid, seed, left, top, width, height);
		return from thing in drawing.Standing(new Ways(drawing))
					 where thing.X >= left && thing.X < left + width && thing.Y >= top && thing.Y < top + height
					 let smoke = thing.Cover.Spec.Smoke
					 let at = smoke?.Of(thing.Variant)
					 where at is not null
					 select new TileSmoke(smoke, thing.X + at.X, thing.Y, Math.Round(-(double)at.Y / set.Side, 2));
	}

	/// <summary>The most lamp light, 0 to 4, that reaches a pixel of the map.</summary>
	private byte LightAt(List<Thing> standing, int x, int y) => standing
		.SelectMany(thing => thing.Cover.Spec.Painted.Select(lamp => Shine(lamp.Reach, x - thing.X - lamp.X, y - thing.Y - lamp.Y, x, y)))
		.DefaultIfEmpty((byte)0).Max();

	/// <summary>The first frame of a picture <see cref="Draw"/> made, <paramref name="width"/> by <paramref name="height"/>, in the colours of a palette.</summary>
	public static TilePicture Colour(TilePicture sheet, int width, int height, TileSet set, TilePalette palette) =>
		Colour(sheet, width, height, 0, set.Smooth, _ => (palette.Colours, palette.Lit));

	/// <summary>One frame of a picture <see cref="Draw"/> made, <paramref name="width"/> by <paramref name="height"/>, in the colours of a palette.</summary>
	/// <param name="frame">The frame's number, from 0.</param>
	/// <param name="smooth">Whether a smooth set drew it.</param>
	/// <param name="page">The colours of a page (<see cref="TileSet.PageSize"/>) by number: first the ordinary colours, then the colours beside a lamp. The second is null when lamps change nothing.</param>
	public static TilePicture Colour(TilePicture sheet, int width, int height, int frame, bool smooth, Func<int, (int[] Colours, int[]? Lit)> page)
	{
		var pixels = new byte[width * height * 4];
		var across = sheet.Width / width;
		var (left, top) = (frame % across * width, frame / across * height);
		var ((colours, lit), on) = (page(0), 0);
		for (var i = 0; i < width * height; i++)
		{
			var given = sheet.Pixels.AsSpan(((top + i / width) * sheet.Width + left + i % width) * 4, 4);
			if (smooth ? given[3] == 0 : given[0] == 0) continue;
			if (!smooth && given[2] != on) ((colours, lit), on) = (page(given[2]), given[2]);
			var light = lit is null ? 0 : smooth ? (SmoothDrawing.Unlit - given[3]) / (float)SmoothDrawing.LightSteps : given[1] / 4f;
			var dark = smooth ? SmoothDrawing.Graded(colours, given) : SmoothDrawing.Channels(colours[given[0]]);
			var shown = light <= 0 ? dark
				: System.Numerics.Vector3.Lerp(dark, smooth ? SmoothDrawing.Graded(lit!, given) : SmoothDrawing.Channels(lit![given[0]]), light);
			for (var channel = 0; channel < 3; channel++) pixels[i * 4 + channel] = (byte)shown[channel];
			pixels[i * 4 + 3] = 255;
		}

		return new(width, height, pixels);
	}

	/// <summary>How many frames of <paramref name="width"/> pixels a picture has room for across.</summary>
	private protected static int Across(int frames) => Math.Min(2, frames);

	private protected bool Moves(List<Thing> standing) =>
		_set.Frames > 1 && (Falling || standing.Any(thing => thing.Cover.Spec.Frames > 1) || _layer.Any(layer => layer >= 0 && _set.Layers[layer].Frames > 1));

	/// <summary>A distance given for tiles 16 pixels each way, in this set's pixels.</summary>
	private protected int Scaled(int pixels) => pixels * _side / TileSet.LeastSide;

	/// <summary>How far below the middle of a place of <paramref name="side"/> pixels the foot of what stands there is.</summary>
	internal static int Foot(int side) => 7 * side / TileSet.LeastSide;

	/// <summary>How far an edge strays at a pixel, about -0.5 to 0.5, bending as often for each tile whatever its size.</summary>
	private protected float Ragged(int x, int y) => _side == TileSet.LeastSide
		? TileNoise.Ragged(_seed, x, y)
		: TileNoise.Ragged(_seed, (float)x * TileSet.LeastSide / _side, (float)y * TileSet.LeastSide / _side);

	// ---- what each place is

	/// <summary>The layer a place's ground is, its liquid's deep middle where everything around it is that liquid; -1 for none.</summary>
	private int LayerAt(int x, int y) => BaseLayer(x, y) is >= 0 and var layer && _set.Layers[layer].Deep is >= 0 and var deep && _lattice.Around.All(step => BaseLayer(x + step.X, y + step.Y) == layer)
		? deep : BaseLayer(x, y);

	private readonly Dictionary<(int X, int Y), int> _baseLayers = [];

	/// <summary>
	/// The layer of a place's ground, before a liquid's deep middle is told apart; -1 for a place with nothing. It is the first of these that
	/// the place has: the wall a door is in, the ground the map names for it, the one that what is there always has, and the one it takes from the places around it.
	/// </summary>
	private int BaseLayer(int x, int y)
	{
		if (_grid[x, y] is not (>= 0 and var code)) return -1;
		if (_baseLayers.TryGetValue((x, y), out var known)) return known;
		return _baseLayers[(x, y)] = WallOfDoor(x, y) ?? NamedUnder(x, y, code) ?? _set.LayerUnder(code) ?? UnderWay(x, y);
	}

	/// <summary>The layer of the wall that a door is in, where walls are thinner than their places.</summary>
	private int? WallOfDoor(int x, int y) => _half > 0 && IsDoor(x, y) && (IsBuilt(x - 1, y) || IsBuilt(x + 1, y)) ? _wall : null;

	/// <summary>The layer the map names for the ground under what a place is. A ground with tiles of its own has no other under it.</summary>
	private int? NamedUnder(int x, int y, int code) => _grid.Under.TryGetValue((x, y), out var named) && !_set.IsOwnGround(code) ? _set.GroundAt(named)?.Layer : null;

	/// <summary>
	/// The ground a way crosses: a liquid with some on both sides of it, else the ground most of its neighbours have, else
	/// the nearest past the places of a broad way, else the set's open ground. The same goes for a place with something of another set's on it.
	/// </summary>
	private int UnderWay(int x, int y) => Flanking(x, y) ?? Crossed(x, y) ?? Surrounding(x, y) ?? Nearest(x, y) ?? _set.Open;

	/// <summary>The steps to the places across the sides of one.</summary>
	private IEnumerable<(int X, int Y)> Sides => _lattice.Around.Take(_lattice.Sides);

	private bool IsLiquid(int? layer) => layer is { } of && _set.Layers[of].Liquid;

	/// <summary>The liquid on two opposite sides of a place.</summary>
	private int? Flanking(int x, int y) => Sides.Select(step => (One: _set.GroundLayer(_grid[x + step.X, y + step.Y]), Other: _set.GroundLayer(_grid[x - step.X, y - step.Y])))
		.FirstOrDefault(beside => IsLiquid(beside.One) && beside.One == beside.Other).One;

	/// <summary>The dry ground most of the places around one have. Across a side counts for more than across a corner.</summary>
	private int? Surrounding(int x, int y) => _lattice.Around.Select((step, at) => (Layer: _set.GroundLayer(_grid[x + step.X, y + step.Y]), Weight: at < _lattice.Sides ? 3 : 1))
		.Where(beside => beside.Layer is not null && !IsLiquid(beside.Layer)).GroupBy(beside => beside.Layer, beside => beside.Weight)
		.OrderByDescending(layer => layer.Sum()).ThenBy(layer => layer.Key).Select(layer => layer.Key).FirstOrDefault();

	/// <summary>The nearest dry ground past the places of ways around a place.</summary>
	private int? Nearest(int x, int y) => Sides.Select(step => Past(x, y, step.X, step.Y)).Where(past => past.Layer is not null && !IsLiquid(past.Layer))
		.OrderBy(past => past.Steps).Select(past => past.Layer).FirstOrDefault();

	/// <summary>
	/// The liquid that a way several places broad crosses: the one on both sides of it, past the places of the way beside this
	/// one. Null when there is none, or dry ground touches a side of this place, which is then on land.
	/// </summary>
	private int? Crossed(int x, int y)
	{
		if (!_set.IsWay(_grid[x, y]) || Sides.Any(step => IsDry(_grid[x + step.X, y + step.Y]))) return null;
		return Sides.Take(_lattice.Sides / 2).Select(step => (Here: Past(x, y, step.X, step.Y), There: Past(x, y, -step.X, -step.Y)))
			.FirstOrDefault(past => IsLiquid(past.Here.Layer) && past.Here.Layer == past.There.Layer && past.Here.Steps + past.There.Steps <= Broadest + 1).Here.Layer;

		bool IsDry(int code) => code >= 0 && !_set.IsWay(code) && !IsLiquid(_set.GroundAt(code)?.Layer);
	}

	/// <summary>The layer of the first ground on from a place in one direction, over the places of ways, and how many steps away it is; null for none.</summary>
	private (int? Layer, int Steps) Past(int x, int y, int dx, int dy)
	{
		var steps = Enumerable.Range(1, Broadest).FirstOrDefault(step => !_set.IsWay(_grid[x + step * dx, y + step * dy]), Broadest);
		return (_set.GroundLayer(_grid[x + steps * dx, y + steps * dy]), steps);
	}

	// ---- where the grounds meet

	/// <summary>
	/// The layers of the places around a pixel, padding counted, and how much of it each has, all together 1; and how far
	/// across and down between their centres it is. Where the map ends, ground fills its places to their sides: a pixel nearest
	/// a place with nothing there is all empty, and on any other the places that are there have the empty ones' part as well.
	/// </summary>
	private protected (float Across, float Down) Shares(int px, int py, Span<int> kinds, Span<float> shares)
	{
		var (u, v) = _lattice.Place(_x0 + px + 0.5, _y0 + py + 0.5);
		var (i, j) = ((int)Math.Floor(u), (int)Math.Floor(v));
		var (fu, fv) = ((float)(u - i), (float)(v - j));
		Span<int> places = stackalloc int[kinds.Length];
		Surround((j - _placesBottom) * _placesAcross + i - _placesLeft, fu, fv, places, shares);
		for (var k = 0; k < kinds.Length; k++) kinds[k] = _places[places[k]];
		if (_diagonal) Run(i, j, kinds, shares);
		Span<int> heights = stackalloc int[_heights is null ? 0 : kinds.Length];
		for (var k = 0; k < heights.Length; k++) heights[k] = kinds[k] < 0 ? Nowhere : _heights![places[k]];
		End(kinds, shares);
		if (kinds[0] < 0) return (fu, fv);
		if (_heights is not null) _level = Terrace(px, py, kinds, shares, heights);
		if (_parts.Length > 0 && (kinds.Contains(_wall) || IsGap(i, j))) Narrow(u, v, kinds, shares);
		return (fu, fv);
	}

	/// <summary>The places around a point, by their numbers in <see cref="_places"/>, and how much of it each has: the corners of the square between four middles, or of the half of it between three on a hex map.</summary>
	/// <param name="at">The number of the place at the lower left of the point.</param>
	private void Surround(int at, float across, float down, Span<int> places, Span<float> shares)
	{
		var (right, up, far) = (at + 1, at + _placesAcross, at + _placesAcross + 1);
		if (!_lattice.Hex)
		{
			(places[0], places[1], places[2], places[3]) = (at, right, up, far);
			(shares[0], shares[1], shares[2], shares[3]) = ((1 - across) * (1 - down), across * (1 - down), (1 - across) * down, across * down);
			return;
		}

		var lower = across + down < 1;
		(places[0], places[1], places[2]) = (lower ? at : far, right, up);
		(shares[0], shares[1], shares[2]) = lower ? (1 - across - down, across, down) : (across + down - 1, 1 - down, 1 - across);
	}

	/// <summary>
	/// <see cref="Shares"/>, and beside worn ground those of a pixel a little to the side: every stone of the edge goes in or out
	/// by its own amount, a row of stones along an upright side and a stone's width along a level one.
	/// </summary>
	private protected (float Across, float Down) Edge(int px, int py, Span<int> kinds, Span<float> shares)
	{
		var at = Shares(px, py, kinds, shares);
		if (!_worn || !Mixed(kinds)) return at;
		var worn = false;
		foreach (var kind in kinds) worn |= kind >= 0 && _set.Layers[kind].Worn;
		if (!worn) return at;
		var (x, y, stone) = (_x0 + px, _y0 + py, _side / 2);
		var (row, column) = ((int)Math.Floor((double)y / stone), (int)Math.Floor((double)x / stone));
		at = Shares(px + Shift(row, (int)Math.Floor((double)x / _side), 0), py + Shift(column, (int)Math.Floor((double)y / _side), 1), kinds, shares);
		// Where the map ends, its edge stays straight.
		return kinds[0] < 0 ? Shares(px, py, kinds, shares) : at;

		int Shift(int along, int part, int way) => (int)Math.Round((TileNoise.Share(_seed, along, part, TileNoise.Worn + way) - 0.5) * WornStray * _side);
	}

	private static bool Mixed(ReadOnlySpan<int> kinds)
	{
		foreach (var kind in kinds)
			if (kind != kinds[0]) return true;
		return false;
	}

	/// <summary>
	/// Gives a liquid that is at two opposite corners, with land at the other two, more of the middle between them, so that its two
	/// places run together. Not where a way goes from one of the land's places to the other.
	/// </summary>
	private void Run(int i, int j, ReadOnlySpan<int> kinds, Span<float> shares)
	{
		var first = Runs(kinds[0]) && kinds[0] == kinds[3] ? 0 : Runs(kinds[1]) && kinds[1] == kinds[2] ? 1 : -1;
		if (first < 0) return;
		var (land, other) = (1 - first, 2 + first);
		if (kinds[land] < 0 || kinds[other] < 0 || _set.Layers[kinds[land]].Liquid || _set.Layers[kinds[other]].Liquid) return;
		if (_set.IsWay(_grid[i + land, j]) && _set.IsWay(_grid[i + first, j + 1])) return;
		var (dry, wet) = (shares[land] + shares[other], shares[first] + shares[3 - first]);
		// Nothing along the lines between the places, and most in the middle, so the pixels beside this square match.
		var more = 4 * shares[0] * shares[3];
		if (dry <= 0 || wet <= 0) return;
		foreach (var k in (ReadOnlySpan<int>)[land, other]) shares[k] *= (dry - more) / dry;
		foreach (var k in (ReadOnlySpan<int>)[first, 3 - first]) shares[k] *= (wet + more) / wet;

		bool Runs(int layer) => layer >= 0 && _set.Layers[layer].Diagonal;
	}

	/// <summary>
	/// Gives grounds that join each other, where some of them are around a pixel, the number of the highest: their outline
	/// against the rest is that of one ground. False when there are none.
	/// </summary>
	private protected bool Merge(ReadOnlySpan<int> kinds, Span<int> merged)
	{
		kinds.CopyTo(merged);
		if (!_joins) return false;
		var any = false;
		for (var again = true; again;)
		{
			again = false;
			for (var a = 0; a < kinds.Length; a++)
			{
				for (var b = 0; b < kinds.Length; b++)
				{
					if (merged[b] <= merged[a] || !_set.Joined(kinds[a], kinds[b])) continue;
					(merged[a], any, again) = (merged[b], true, true);
				}
			}
		}

		return any;
	}

	/// <summary>
	/// The lowest ground around a pixel that joins others; <see cref="int.MaxValue"/> for none. Such ground is laid over the rest:
	/// where it does not reach, <see cref="Bared"/> says how the rest meet, so a river runs on right up to a bridge.
	/// </summary>
	private protected int Laid(ReadOnlySpan<int> merged)
	{
		var lowest = int.MaxValue;
		if (!_joins) return lowest;
		foreach (var kind in merged)
			if (kind >= 0 && kind < lowest && _set.Layers[kind].Joins.Count > 0) lowest = kind;
		return lowest;
	}

	/// <summary>Leaves out the grounds from <paramref name="laid"/> up: the places of the rest have their part of the pixel too. False when no other ground is there.</summary>
	private protected static bool Bared(int laid, Span<int> kinds, Span<float> shares)
	{
		var (nearest, rest) = (-1, 0f);
		for (var k = 0; k < kinds.Length; k++)
		{
			if (kinds[k] >= laid) continue;
			rest += shares[k];
			if (nearest < 0 || shares[k] > shares[nearest]) nearest = k;
		}

		if (rest <= 0) return false;
		for (var k = 0; k < kinds.Length; k++) (kinds[k], shares[k]) = kinds[k] >= laid ? (kinds[nearest], 0) : (kinds[k], shares[k] / rest);
		return true;
	}

	/// <summary>Which of the grounds that <see cref="Merge"/> made one a pixel shows: that of the nearest place.</summary>
	private protected static int Nearest(int group, ReadOnlySpan<int> kinds, ReadOnlySpan<int> merged, ReadOnlySpan<float> shares)
	{
		var nearest = -1;
		for (var k = 0; k < kinds.Length; k++)
			if (merged[k] == group && (nearest < 0 || shares[k] > shares[nearest])) nearest = k;
		return nearest < 0 ? group : kinds[nearest];
	}

	private static void End(Span<int> kinds, Span<float> shares)
	{
		if (!kinds.Contains(-1)) return;
		var (nearest, ground) = (0, 0f);
		for (var k = 0; k < kinds.Length; k++)
		{
			if (shares[k] > shares[nearest]) nearest = k;
			if (kinds[k] >= 0) ground += shares[k];
		}

		if (kinds[nearest] < 0)
		{
			kinds.Fill(-1);
			return;
		}

		for (var k = 0; k < kinds.Length; k++) (kinds[k], shares[k]) = kinds[k] < 0 ? (kinds[nearest], 0) : (kinds[k], shares[k] / ground);
	}

	/// <summary>The part of a pixel that <paramref name="layer"/> and those above it have, and how many of the places around it that is.</summary>
	private protected (int Count, float Share) From(int layer, ReadOnlySpan<int> kinds, ReadOnlySpan<float> shares)
	{
		var (count, share) = (0, 0f);
		for (var k = 0; k < kinds.Length; k++)
		{
			if (kinds[k] < layer) continue;
			count++;
			share += shares[k];
		}

		// On hexagons the lone corner of a triangle bulges, so one place on its own is round rather than a small hexagon.
		if (_lattice.Hex && count is 1 or 2)
		{
			for (var k = 0; k < 3; k++)
			{
				if (kinds[k] >= layer != (count == 1)) continue;
				share += (count == 1 ? 1.24f : -1.24f) * shares[(k + 1) % 3] * shares[(k + 2) % 3];
			}
		}

		return (count, share);
	}

	/// <summary>The column of a strip that runs along an edge which faces <paramref name="across"/>, <paramref name="down"/>: across the map for a level edge, down it for an upright one.</summary>
	private protected int Along(float across, float down, int x, int y) => (MathF.Abs(across) > MathF.Abs(down) ? y : x) + _side / 2;

	// ---- which tile

	private protected int Floor(int pixels) => (int)Math.Floor((double)pixels / _side);

	/// <summary>
	/// How far inside a patch of its ground a pixel is, in noise, below 0 outside; none for a ground without patches. The noise is turned
	/// against the tiles, so that no side of a patch runs along them.
	/// </summary>
	private protected float? InPatch(int number, int x, int y)
	{
		if (_set.Layers[number].Patch is not { } patch) return null;
		var (across, down) = ((x * 0.8 - y * 0.6) / _side, (x * 0.6 + y * 0.8) / _side);
		return TileNoise.PatchDepth(_seed, across, down, patch.Size, patch.Chance, TileNoise.Patch + 1000 * (number + 1)) + 0.22f * Ragged(x, y);
	}

	/// <summary>The number of the tile a square of ground has.</summary>
	private protected int Pick(int number, int tx, int ty)
	{
		var layer = _set.Layers[number];
		if (layer.Texture) return Laid(layer.Tiles, layer.Frames, tx, ty);
		var chance = TileNoise.At(_seed, tx, ty, TileNoise.Tile);
		if (layer.Weights.Length == 0) return chance % layer.Variants;
		chance %= layer.Weights.Sum();
		for (var i = 0; i < layer.Weights.Length; i++)
			if ((chance -= layer.Weights[i]) < 0) return i;
		return 0;
	}

	/// <summary>The tile of a layer's patch a square inside it has.</summary>
	private protected int Patch(int number, int tx, int ty)
	{
		var layer = _set.Layers[number];
		var others = layer.PatchTiles!;
		return layer.Texture ? Laid(others, 1, tx, ty) : TileNoise.At(_seed, tx, ty, TileNoise.PatchTile) % (others.Width / _side);
	}

	/// <summary>
	/// How far inside one of the places an overlay covers a point of its ground is, in noise; below 0 outside. <paramref name="away"/>
	/// is how far the edge is, in pixels.
	/// </summary>
	private protected float Covered(int number, int overlay, int x, int y, float away)
	{
		var spec = _set.Layers[number].Overlays[overlay].Spec;
		if (spec.Chance <= 0) return -1;
		var share = spec.Edge <= 0 ? spec.Chance : spec.Chance * (1 - away / (spec.Edge * _side));
		if (share <= 0) return -1;
		return TileNoise.PatchDepth(_seed, (double)x / _side, (double)y / _side, spec.Size, share, TileNoise.Overlay + 1000 * (number + 1) + 100 * (overlay + 1)) + 0.22f * Ragged(x, y);
	}

	/// <summary>
	/// How far each pixel of a ground with an overlay along its edge is from other dry ground, in pixels: exact up to a tile, which is as far
	/// as an overlay reaches and less than the padding, so a picture agrees with the one beside it. Empty when no ground here has one.
	/// </summary>
	private protected float[] FromEdge()
	{
		var edged = _set.Layers.Select(layer => layer.Overlays.Any(overlay => overlay.Spec.Edge > 0)).ToArray();
		if (!Array.Exists(_places, layer => layer >= 0 && edged[layer])) return [];
		const float Straight = 1, Slant = 1.4142135f;
		var away = new float[_layer.Length];
		for (var at = 0; at < away.Length; at++)
			away[at] = _layer[at] is >= 0 and var layer && !_set.Layers[layer].Liquid && !edged[layer] ? 0 : float.PositiveInfinity;
		// Where two grounds that both have one meet, each is the edge of the other.
		for (var y = 1; y < _h - 1; y++)
			for (var x = 1; x < _w - 1; x++)
				if (Meets(y * _w + x)) away[y * _w + x] = Straight;
		for (var y = 1; y < _h; y++)
			for (var x = 1; x < _w - 1; x++)
				Near(y * _w + x, -1);
		for (var y = _h - 2; y >= 0; y--)
			for (var x = _w - 2; x > 0; x--)
				Near(y * _w + x, 1);
		return away;

		bool Meets(int at) => _layer[at] is >= 0 and var layer && edged[layer]
			&& (Other(at - 1, layer) || Other(at + 1, layer) || Other(at - _w, layer) || Other(at + _w, layer));

		bool Other(int at, int layer) => _layer[at] is >= 0 and var other && other != layer && !_set.Layers[other].Liquid;

		void Near(int at, int way)
		{
			var beside = Math.Min(away[at + way], away[at + way * _w]) + Straight;
			var slanting = Math.Min(away[at + way * _w - 1], away[at + way * _w + 1]) + Slant;
			away[at] = Math.Min(away[at], Math.Min(beside, slanting));
		}
	}

	/// <summary>The tile of a picture that repeats over the land.</summary>
	private int Laid(TileSet.Art art, int frames, int tx, int ty) =>
		TileNoise.Mod(ty, art.Height / _side / frames) * (art.Width / _side) + TileNoise.Mod(tx, art.Width / _side);

	/// <summary>The pixel of a picture of tiles at <paramref name="inX"/>, <paramref name="inY"/> of tile number <paramref name="tile"/>, in the frame that is <paramref name="frame"/> of <paramref name="frames"/>.</summary>
	private protected int Texel(TileSet.Art art, int tile, int inX, int inY, int frame = 0, int frames = 1)
	{
		var across = art.Width / _side;
		return art.At(tile % across * _side + inX, frame % frames * (art.Height / frames) + tile / across * _side + inY);
	}

	// ---- roads, paths and bridges

	/// <summary>The ways in and around the picture: how far each pixel near one is from its middle, and which it is.</summary>
	private protected sealed class Ways
	{
		private readonly TileDrawing _d;
		private readonly Dictionary<(int X, int Y), int> _drawn = [];

		/// <summary>The places drawn as ways, and which of them each pixel near one belongs to.</summary>
		private readonly List<(int X, int Y)> _owners = [];
		private readonly int[] _owner = [];

		/// <summary>The places that have a way with the step from each to a place it runs to.</summary>
		private readonly HashSet<(int X, int Y, int StepX, int StepY)> _leads = [];

		/// <summary>How far each pixel, padding included, is from the middle of a way; null when none is near.</summary>
		public float[]? Distance { get; }

		/// <summary>The way nearest each pixel.</summary>
		public short[] Way { get; } = [];

		/// <summary>How far along that way, and across it from its left side, the pixel is.</summary>
		public (float Along, float Across)[] Turned { get; } = [];

		public Ways(TileDrawing d)
		{
			_d = d;
			if (d._set.Ways.Count == 0) return;
			// Where a road climbs depends on the road a few places on.
			var beyond = (d._grid.Heights.Count > 0 ? 3 + MostPlaces : 2) * d._side;
			var (left, bottom, right, top) = d._lattice.Box(d._x0 - beyond, d._y0 - beyond, d._w + 2 * beyond, d._h + 2 * beyond);
			for (var y = bottom; y <= top; y++)
				for (var x = left; x <= right; x++)
					if (Which(x, y) is >= 0 and var way) _drawn[(x, y)] = way;
			if (_drawn.Count == 0) return;
			Distance = new float[d._w * d._h];
			Way = new short[Distance.Length];
			Turned = new (float, float)[Distance.Length];
			_owner = new int[Distance.Length];
			Array.Fill(Distance, float.MaxValue);
			// The widest first: a narrower way that comes to a wide one is then laid up to its edge.
			foreach (var ((x, y), way) in _drawn.OrderByDescending(place => d._set.Ways[place.Value].Spec.Width))
			{
				_owners.Add((x, y));
				Lay(x, y, way);
			}

			if (_drawn.Values.Any(way => d._set.Ways[way].Spec.Wide)) Widen();
		}

		/// <summary>
		/// Fills the middle of every block of places that a wide way has all of, and turns its tiles one way there. A single place with a
		/// picture that the way leads to, such as a shrine on a square, is filled with it when the way is as wide beside it.
		/// </summary>
		private void Widen()
		{
			var numbers = _owners.Select((place, at) => (place, at)).ToDictionary(entry => entry.place, entry => entry.at);
			var (broad, partly) = (new HashSet<int>(), new List<(int X, int Y, bool Lower, int[] Owners)>());
			var sides = new HashSet<(int, int)>();
			foreach (var (x, y) in _owners.SelectMany(place => ((int X, int Y)[])[place, (place.X - 1, place.Y), .. _d._spans.Count == 0 ? ((int X, int Y)[])[] : [(place.X, place.Y - 1), (place.X - 1, place.Y - 1)]]).Distinct())
			{
				foreach (var block in _d._lattice.Blocks)
				{
					var places = Array.ConvertAll(block, step => (X: x + step.X, Y: y + step.Y));
					var ways = Array.FindAll(places, place => _drawn.TryGetValue(place, out var way) && _d._set.Ways[way].Spec.Wide);
					var bridged = _d._spans.Count > 0 && places.Length == 4 && ways.Length == 2 && Meet(ways[0], ways[1])
						&& Array.TrueForAll(ways, place => Array.Exists(places, other => _d.Onto(place, (other.X - place.X, other.Y - place.Y)) is not null));
					if (!bridged && (ways.Length < places.Length - 1 || !Enumerable.Range(0, places.Length).All(at => Meet(places[at], places[(at + 1) % places.Length])))) continue;
					var owners = Array.ConvertAll(ways, place => numbers[place]);
					if (!bridged && ways.Length < places.Length)
					{
						partly.Add((x, y, block[0] == (0, 0), owners));
						continue;
					}

					broad.UnionWith(owners);
					foreach (var one in owners) sides.UnionWith(owners.Select(other => (one, other)));
					Fill(x, y, block[0] == (0, 0), owners);
				}
			}

			foreach (var (x, y, lower, owners) in partly)
				if (owners.Any(one => owners.Any(other => one != other && sides.Contains((one, other))))) Fill(x, y, lower, owners);

			var turned = broad.Where(owner => _d._set.Ways[_drawn[_owners[owner]]].Spec.Turn).ToDictionary(owner => owner, owner => Course(_owners[owner].X, _owners[owner].Y));
			if (turned.Count == 0) return;
			for (var at = 0; at < _owner.Length; at++)
			{
				if (Distance![at] == float.MaxValue || !turned.TryGetValue(_owner[at], out var course)) continue;
				var (px, py) = (_d._x0 + at % _d._w + 0.5f, _d._y0 + at / _d._w + 0.5f);
				Turned[at] = (px * course.X + py * course.Y, py * course.X - px * course.Y + _d._side / 2f);
			}
		}

		/// <summary>Whether two places beside each other are one stretch of way, or the way leads to the picture on the other.</summary>
		private bool Meet((int X, int Y) one, (int X, int Y) other) => (_drawn.TryGetValue(one, out var from), _drawn.TryGetValue(other, out var to)) switch
		{
			(true, true) => Joins(from, other.X, other.Y),
			(true, false) => Pictured(from, other),
			(false, true) => Pictured(to, one),
			_ => false,
		};

		/// <summary>Whether a way leads to a place that has a picture on ground of another kind.</summary>
		private bool Pictured(int way, (int X, int Y) place) => Joins(way, place.X, place.Y) && !_d._set.IsOwnGround(_d._grid[place.X, place.Y]);

		/// <summary>Makes every pixel between the middles of a block's places the middle of the way, each as that of the nearest of <paramref name="owners"/>.</summary>
		private void Fill(int x, int y, bool lower, int[] owners)
		{
			var centres = Array.ConvertAll(owners, owner => _d._lattice.Centre(_owners[owner].X, _owners[owner].Y));
			var corners = Array.ConvertAll<(int X, int Y), (int X, int Y)>([(0, 0), (1, 0), (1, 1), (0, 1)], step => _d._lattice.Centre(x + step.X, y + step.Y));
			var (left, right) = (Math.Max(0, corners.Min(centre => centre.X) - _d._x0), Math.Min(_d._w, corners.Max(centre => centre.X) + 1 - _d._x0));
			var (top, bottom) = (Math.Max(0, corners.Min(centre => centre.Y) - _d._y0), Math.Min(_d._h, corners.Max(centre => centre.Y) + 1 - _d._y0));
			for (var py = top; py < bottom; py++)
			{
				for (var px = left; px < right; px++)
				{
					var (atX, atY) = (_d._x0 + px + 0.5, _d._y0 + py + 0.5);
					var (u, v) = _d._lattice.Place(atX, atY);
					if ((int)Math.Floor(u) != x || (int)Math.Floor(v) != y || (_d._lattice.Hex && u - x + v - y < 1 != lower)) continue;
					var nearest = 0;
					for (var k = 1; k < centres.Length; k++) if (Away(centres[k]) < Away(centres[nearest])) nearest = k;
					var at = py * _d._w + px;
					(Distance![at], Way[at], _owner[at]) = (0, (short)_drawn[_owners[owners[nearest]]], owners[nearest]);

					double Away((int X, int Y) centre) => (atX - centre.X) * (atX - centre.X) + (atY - centre.Y) * (atY - centre.Y);
				}
			}
		}

		/// <summary>The direction a wide way runs in at a place: the one it goes on in for longest, as far as a broad bridge reaches.</summary>
		private (float X, float Y) Course(int x, int y)
		{
			var way = _drawn[(x, y)];
			var (dx, dy) = _d._lattice.Around.Take(_d._lattice.Sides / 2).MaxBy(step => Length(step.X, step.Y) + Length(-step.X, -step.Y));
			var (ax, ay) = _d._lattice.Centre(dx, dy);
			var length = MathF.Sqrt(ax * ax + ay * ay);
			return ax > 0 || (ax == 0 && ay > 0) ? (ax / length, ay / length) : (-ax / length, -ay / length);

			int Length(int stepX, int stepY)
			{
				var steps = 0;
				while (steps < Broadest - 1 && (X: x + (steps + 1) * stepX, Y: y + (steps + 1) * stepY) is var next && (_d._spans.ContainsKey(next) || _d._set.IsWay(_d._grid[next.X, next.Y]) && Joins(way, next.X, next.Y))) steps++;
				return steps;
			}
		}

		/// <summary>
		/// The strip along the edge of a way at a pixel on it, how many rows in it is, and which column: the one for the way it runs into there,
		/// else the one for <paramref name="ground"/>, the layer it lies on, else its ordinary one.
		/// </summary>
		/// <param name="inside">How far inside the way's edge the pixel is.</param>
		public (TileSet.Art? Strip, float Row, int Column) Rim(int at, float inside, int ground)
		{
			var way = _d._set.Ways[Way[at]];
			var (x, y) = (_d._x0 + at % _d._w, _d._y0 + at / _d._w);
			if (way.Ends.Count > 0 && End(at, way, x + 0.5f, y + 0.5f) is ({ } end, var row, var along)) return (end, row, along);
			if (Distance![at] <= 0) return default;
			if (!way.Edges.TryGetValue(_d._set.Whole(ground), out var edge)) return (way.Rim, inside, x + y);
			var (across, down) = (Of(at + 1) - Of(at - 1), Of(at + _d._w) - Of(at - _d._w));
			return (across + down > 0 ? edge.Shade : edge.Rim, inside, Along(across, down, x, y));

			float Of(int other) => (uint)other < (uint)Distance!.Length && Distance[other] < float.MaxValue ? Distance[other] : Distance[at];
		}

		/// <summary>The strip across a way where it runs into another that it has an edge for.</summary>
		private (TileSet.Art? Strip, float Row, int Column) End(int at, TileSet.Way way, float x, float y)
		{
			var (atX, atY) = _owners[_owner[at]];
			var (cx, cy) = _d._lattice.Centre(atX, atY);
			(TileSet.Art? Strip, float Row, int Column) nearest = (null, float.MaxValue, 0);
			for (var i = 0; i < _d._lattice.Sides; i++)
			{
				var (dx, dy) = _d._lattice.Around[i];
				if (!_drawn.TryGetValue((atX + dx, atY + dy), out var other) || !way.Ends.TryGetValue(other, out var edge) || !Joins(Way[at], atX + dx, atY + dy)) continue;
				var (tx, ty) = _d._lattice.Centre(dx, dy);
				var length = MathF.Sqrt(tx * tx + ty * ty);
				var row = length / 2 - ((x - cx) * tx + (y - cy) * ty) / length;
				var strip = tx + ty > 0 ? edge.Shade : edge.Rim;
				if (row >= 0 && row < strip.Height && row < nearest.Row) nearest = (strip, row, Along(tx, ty, (int)MathF.Floor(x), (int)MathF.Floor(y)));
			}

			return nearest;
		}

		/// <summary>The column of a strip that runs along an edge which faces <paramref name="across"/>, <paramref name="down"/>.</summary>
		private int Along(float across, float down, int x, int y) => _d.Along(across, down, x, y);

		/// <summary>Whether a pixel is on a way.</summary>
		public bool On(int at) => Distance is { } distance && distance[at] <= _d._set.Ways[Way[at]].Spec.Width / 2f;

		/// <summary>The ways that go from one height to another. None goes to land that is only drawn to cover what has not been explored.</summary>
		public IEnumerable<TileSlope> Slopes()
		{
			foreach (var (x, y, dx, dy) in _leads)
			{
				var (from, to) = ((x, y), (X: x + dx, Y: y + dy));
				var both = _drawn.ContainsKey(to) && !Up(from, (dx, dy));
				// A way between two places that have it is met from both.
				if (!Steps(from, (dx, dy)) || both && (dx < 0 || dx == 0 && dy < 0)) continue;
				var corner = !_d._lattice.Hex && dx != 0 && dy != 0;
				var reach = _d._lattice.Hex ? HexReach : corner ? CornerReach : SquareReach;
				var half = Math.Min(Width(from), both ? Width(to) : int.MaxValue) / 2f / _d._side;
				var climbs = Climbs(from, (dx, dy));
				yield return new(from, to, climbs.Start, climbs.Length, half, reach, GoesOn(true), GoesOn(false), _d._lattice.Hex);

				int Width((int X, int Y) place) => _d._set.Ways[_drawn[place]].Spec.Width;

				bool GoesOn(bool left) => _d._lattice.Hex ? Filled(from, (dx, dy), left)
					: left ? Lane((-dy, dx)) : Lane((dy, -dx));

				bool Lane((int X, int Y) side) => Broad(from, (dx, dy), side) && Climbs((x + side.X, y + side.Y), (dx, dy)) == climbs;
			}
		}

		/// <summary>Whether a way goes from a place to one a step away that has another height, and is met there when that is a way too.</summary>
		private bool Steps((int X, int Y) from, (int X, int Y) step)
		{
			var to = (X: from.X + step.X, Y: from.Y + step.Y);
			return _leads.Contains((from.X, from.Y, step.X, step.Y)) && (!_drawn.ContainsKey(to) || Up(from, step) || _leads.Contains((to.X, to.Y, -step.X, -step.Y)))
				&& _d._grid[to.X, to.Y] >= 0 && !_d._grid.Bare.Contains(from) && !_d._grid.Bare.Contains(to) && _d.HeightAt(from.X, from.Y) != Next(from, step);
		}

		/// <summary>Whether a way goes from a place onto a high bridge.</summary>
		private bool Up((int X, int Y) from, (int X, int Y) step) => _d.Onto(from, step) is not null;

		/// <summary>The height a way comes to a step from a place: that of the ground there, or of the bridge it goes onto.</summary>
		private int Next((int X, int Y) from, (int X, int Y) step) => _d.Onto(from, step)?.Deck ?? _d.HeightAt(from.X + step.X, from.Y + step.Y);

		/// <summary>
		/// Where the way between two places climbs or goes down (<see cref="TileSlope.Start"/>, <see cref="TileSlope.Length"/>): up to the edge of the
		/// higher ground, over the last places before it that the way goes straight through. After a bend or a crossing it climbs from one middle to the
		/// other. What a road leads to stays level, and so does a bridge, so the road climbs on its own side of those.
		/// </summary>
		private (float Start, float Length) Climbs((int X, int Y) from, (int X, int Y) step)
		{
			var (to, back) = ((X: from.X + step.X, Y: from.Y + step.Y), (-step.X, -step.Y));
			var first = First(from, step);
			var places = first ? Run(from, step) : Run(to, back);
			if (places > 0) return (first ? 0.5f - places : 0.5f, places);
			return Bridge(from) == Stays(from, step) ? (0, 1) : (first ? 0 : 0.5f, 0.5f);
		}

		/// <summary>Whether the way between two places climbs or goes down in the first of them: the lower one, unless that stays level.</summary>
		private bool First((int X, int Y) from, (int X, int Y) step)
		{
			var stays = Stays(from, step);
			return Bridge(from) == stays ? _d.HeightAt(from.X, from.Y) < Next(from, step) : stays;
		}

		/// <summary>Whether what a way comes to a step from a place is level: a bridge, or a place that is no way.</summary>
		private bool Stays((int X, int Y) from, (int X, int Y) step) => (X: from.X + step.X, Y: from.Y + step.Y) is var to && (!_drawn.ContainsKey(to) || Up(from, step) || Bridge(to));

		/// <summary>
		/// In how many places before a step the way climbs or goes down, as many as the difference in height asks for: those it goes straight through
		/// at one height. Where it comes to another such step at the other end of them, each has half. 0 where the way bends or meets others.
		/// </summary>
		private int Run((int X, int Y) place, (int X, int Y) step)
		{
			var tall = _d.HeightAt(place.X, place.Y);
			var wanted = Math.Clamp((Math.Abs(Next(place, step) - tall) + RiseInPlace - 1) / RiseInPlace, 1, MostPlaces);
			(int X, int Y) back = (-step.X, -step.Y);
			for (var straight = 0; straight < 2 * MostPlaces; straight++)
			{
				if (!_drawn.ContainsKey(place) || _d.HeightAt(place.X, place.Y) != tall || !Through(place, step)) return Math.Min(wanted, straight);
				if (Steps(place, back) && First(place, back)) return Math.Min(wanted, (straight + 1) / 2);
				if (!_leads.Contains((place.X, place.Y, back.X, back.Y))) return Math.Min(wanted, straight + 1);
				place = (place.X + back.X, place.Y + back.Y);
			}

			return wanted;
		}

		/// <summary>Whether a way goes straight through a place, or starts there, with no other beside it but its own other lanes.</summary>
		private bool Through((int X, int Y) place, (int X, int Y) step) => _d._lattice.Around.All(way => way == step || way == (-step.X, -step.Y)
			|| !_leads.Contains((place.X, place.Y, way.X, way.Y)) || Beside(place, step, way));

		/// <summary>Whether a wide way takes the same step one place to the <paramref name="side"/>, between places of the same heights.</summary>
		private bool Broad((int X, int Y) from, (int X, int Y) step, (int X, int Y) side) =>
			Beside(from, step, side) && (Up(from, step) ? Up((from.X + side.X, from.Y + side.Y), step) : Beside((from.X + step.X, from.Y + step.Y), step, side)) && Steps((from.X + side.X, from.Y + side.Y), step);

		/// <summary>Whether a wide way on a hex map has the place beside a step too, so that it covers the ground between the three. All three are drawn as ways, and none is a bridge.</summary>
		private bool Filled((int X, int Y) from, (int X, int Y) step, bool left)
		{
			(int X, int Y) side = left ? (-step.Y, step.X + step.Y) : (step.X + step.Y, -step.X);
			var (to, third) = ((X: from.X + step.X, Y: from.Y + step.Y), (X: from.X + side.X, Y: from.Y + side.Y));
			return Wide(from) && Wide(to) && Wide(third) && Meet(from, to) && Meet(to, third) && Meet(third, from);

			bool Wide((int X, int Y) at) => _drawn.TryGetValue(at, out var way) && _d._set.Ways[way].Spec.Wide && !Bridge(at) && !_d._grid.Bare.Contains(at);
		}

		/// <summary>Whether a place and the one to its <paramref name="side"/> are lanes of one wide way that runs along <paramref name="step"/>.</summary>
		private bool Beside((int X, int Y) place, (int X, int Y) step, (int X, int Y) side)
		{
			var beside = (X: place.X + side.X, Y: place.Y + side.Y);
			return !_d._lattice.Hex && step.X * side.X + step.Y * side.Y == 0 && Wide(place) && Wide(beside) && Bridge(place) == Bridge(beside)
				&& _leads.Contains((place.X, place.Y, side.X, side.Y)) && (_leads.Contains((beside.X, beside.Y, step.X, step.Y)) || _leads.Contains((beside.X, beside.Y, -step.X, -step.Y)))
				&& _d.HeightAt(place.X, place.Y) == _d.HeightAt(beside.X, beside.Y);

			bool Wide((int X, int Y) at) => _drawn.TryGetValue(at, out var way) && _d._set.Ways[way].Spec.Wide;
		}

		private bool Bridge((int X, int Y) place) => _drawn.ContainsKey(place) && _d.BaseLayer(place.X, place.Y) is >= 0 and var under && _d._set.Layers[under].Liquid;

		public bool At(int x, int y) => _drawn.ContainsKey((x, y)) || Which(x, y) >= 0;

		/// <summary>The way a place is drawn as: the one of its kind for the ground it crosses, else one for any; -1 when it is no way.</summary>
		private int Which(int x, int y)
		{
			if (_d._set.WaysAt(_d._grid[x, y]) is not { } kind) return -1;
			var under = _d.BaseLayer(x, y);
			var ways = kind.Select(way => (Number: way, Way: _d._set.Ways[way])).ToList();
			var here = ways.Where(way => way.Way.Over.Contains(under) || way.Way.On == under);
			return here.Concat(ways.Where(way => way.Way.Over.Count == 0)).Concat(ways).First().Number;
		}

		/// <summary>Whether a way at a place runs on to the one a step away.</summary>
		private bool Joins(int way, int x, int y)
		{
			var code = _d._grid[x, y];
			if (code < 0) return false;
			// A road goes through the gate of a wall, and past the wall itself.
			if (_d._set.WallOf(code) is { } wall) return wall.Part == TileWallPart.Gate;
			if (_d._set.GroundAt(code) is not null) return _d._set.Ways[way].Joins.Contains(code);
			// A road leads to whatever another set brings.
			return _d._set.WaysAt(code) is not { } others || others.Any(other => _d._set.IsOneRoad(way, other));
		}

		/// <summary>Whether a place is one of several of its ground that touch.</summary>
		private bool Widens(int x, int y, int code) =>
			_d._lattice.Around.Take(_d._lattice.Sides).Any(step => _d._grid[x + step.X, y + step.Y] == code);

		/// <summary>
		/// Whether a way goes by a place beside it that it could lead into: one of a row along the way, as houses by a street,
		/// and not straight ahead.
		/// </summary>
		private bool Passes(int way, int x, int y, int step)
		{
			var around = _d._lattice.Around;
			var (dx, dy) = around[step];
			var code = _d._grid[x + dx, y + dy];
			if (step >= _d._lattice.Sides || _d._set.IsWay(code) || Runs(way, x - dx, y - dy)) return false;
			for (var i = 0; i < _d._lattice.Sides; i++)
			{
				var (ox, oy) = around[i];
				// The place next along the row, with the way running on beside it.
				if (_d._grid[x + dx + ox, y + dy + oy] == code && Runs(way, x + ox, y + oy)) return true;
				// The corner of a square or a quarter, with the way running on both ahead and behind.
				if (Runs(way, x + ox, y + oy) && Runs(way, x - ox, y - oy) && Widens(x + dx, y + dy, code)) return true;
			}

			return false;
		}

		/// <summary>Whether the way goes on at a place: one of its own types is there.</summary>
		private bool Runs(int way, int x, int y) => At(x, y) && Joins(way, x, y);

		private void Lay(int x, int y, int way)
		{
			var (cx, cy) = _d._lattice.Centre(x, y);
			// A road that crosses paving, or goes on across a corner, does not turn off to the paving beside it.
			var under = _d.BaseLayer(x, y);
			var slants = _d._lattice.Around.Skip(_d._lattice.Sides).Any(step => _d._set.IsWay(_d._grid[x + step.X, y + step.Y]) && Joins(way, x + step.X, y + step.Y)
				&& !Turns(x + step.X, y) && !Turns(x, y + step.Y));
			var joined = 0;
			// Across a corner only where the two are not already joined around it.
			var steps = Enumerable.Range(0, _d._lattice.Around.Count).Where(i => _d._lattice.Around[i] is var (dx, dy) && Leads(dx, dy) && (_d.Onto((x, y), (dx, dy)) is not null || !Passes(way, x, y, i))
				&& (i < _d._lattice.Sides || !(Leads(dx, 0) || Leads(0, dy)))).Select(i => _d._lattice.Around[i]).ToList();
			// A narrower way comes all the way to this one, which makes no broad stub toward it unless that is the only way it goes.
			var narrower = steps.Where(step => Wider(way, step) < 0).ToList();
			var broad = narrower.Count < steps.Count ? steps.Except(narrower).ToList() : steps;
			// Where it ends at a narrower one that goes past, it ends straight, level with the far side of that.
			var end = broad.Count == 1 && broad.Count < steps.Count ? narrower.Max(step => _d._set.Ways[_drawn[(x + step.X, y + step.Y)]].Spec.Width) / 2f : (float?)null;
			foreach (var step in steps) _leads.Add((x, y, step.X, step.Y));
			foreach (var (dx, dy) in broad)
			{
				var (tx, ty) = _d._lattice.Centre(dx, dy);
				if (Wider(way, (dx, dy)) > 0)
				{
					Segment(cx, cy, tx, ty, 1, way, into: true);
					joined++;
					continue;
				}

				// Half way to another way, which comes the other half; nearly all the way into a place it leads to, and to its middle where it goes on behind it.
				var part = _d._set.IsWay(_d._grid[x + dx, y + dy]) || _d.Onto((x, y), (dx, dy)) is not null ? 0.5f : Passable(way, x, y, dx, dy) ? 1 : 0.8f;
				Segment(cx, cy, tx, ty, part, way, EndsAt(x + dx, y + dy), end: end);
				joined++;
			}

			if (joined == 0) Segment(cx, cy, 1, 0, 0, way);

			// Above 0 where the way a step away is another kind of way and wider than this one, below 0 where it is narrower.
			int Wider(int from, (int X, int Y) step) => _drawn.TryGetValue((x + step.X, y + step.Y), out var other) && Apart(from, other)
				? _d._set.Ways[other].Spec.Width.CompareTo(_d._set.Ways[from].Spec.Width) : 0;

			// Whether the way goes around a corner by this place: over it, or into what stands on it.
			bool Turns(int atX, int atY) => _d._set.IsWay(_d._grid[atX, atY]) || _d._set.GroundAt(_d._grid[atX, atY]) is { Spec.IsLand: false } && Joins(way, atX, atY);

			// Whether a way for some grounds only, such as a garden path, comes to the straight edge of another, such as the floor of a house.
			bool EndsAt(int atX, int atY) => _d._set.Ways[way].Over is { Count: > 0 } over
				&& _d._set.GroundAt(_d._grid[atX, atY]) is { Spec: { On: null, Straight: true } } ground && !over.Contains(ground.Layer);

			bool Leads(int dx, int dy) => _d.Onto((x, y), (dx, dy)) is not null || Joins(way, x + dx, y + dy) && !_d.Below((x, y), (dx, dy))
				&& !(_d._set.GroundAt(_d._grid[x + dx, y + dy]) is { Spec.IsLand: true } ground && (slants || ground.Layer == under));
		}

		/// <summary>Whether two ways are kinds of their own, as an alley and an avenue are, and not one kind on different ground.</summary>
		private bool Apart(int one, int other) => !_d._set.IsOneKind(one, other);

		/// <summary>Whether a pixel stays part of the wider way already there when a narrower one comes to it, <paramref name="distance"/> from its own middle.</summary>
		private bool Stays(int at, int way, float distance)
		{
			if (Distance![at] == float.MaxValue || Way[at] == way || !Apart(way, Way[at])) return false;
			var wide = _d._set.Ways[Way[at]];
			var half = wide.Spec.Width / 2f;
			if (wide.Spec.Width <= _d._set.Ways[way].Spec.Width) return false;
			// The narrower way opens the edge of the wider one and stops there.
			return Distance[at] < half - (wide.Rim?.Height ?? 0) || (Distance[at] <= half + _d._side / 8f && distance > _d._set.Ways[way].Spec.Width / 2f);
		}

		/// <summary>Whether a way goes straight on behind the picture a step away, as a road does under a gate: the way on the far side leads into the picture too, and does not go by it.</summary>
		private bool Passable(int way, int x, int y, int dx, int dy)
		{
			var (farX, farY) = (x + 2 * dx, y + 2 * dy);
			if (!Pictured(way, (x + dx, y + dy)) || !Runs(way, farX, farY)) return false;
			var (far, around) = (Which(farX, farY), _d._lattice.Around);
			return Pictured(far, (x + dx, y + dy)) && !Passes(far, farX, farY, Enumerable.Range(0, around.Count).First(step => around[step] == (-dx, -dy)));
		}

		/// <param name="cut">Whether it stops at the edge between the two places, square, and does not go into the second.</param>
		/// <param name="into">Whether it runs into a wider way, as far as the inner side of its edge.</param>
		/// <param name="end">How far past its first place it goes when it ends there straight; null for a round end.</param>
		private void Segment(int cx, int cy, int dx, int dy, float part, int way, bool cut = false, bool into = false, float? end = null)
		{
			var length = MathF.Sqrt(dx * dx + dy * dy);
			var (ux, uy) = (dx / length, dy / length);
			var reach = _d._side + _d.Scaled(4);
			var (left, top) = (Math.Min(cx, cx + dx) - reach - _d._x0, Math.Min(cy, cy + dy) - reach - _d._y0);
			var (right, bottom) = (Math.Max(cx, cx + dx) + reach - _d._x0, Math.Max(cy, cy + dy) + reach - _d._y0);
			// Measured the same way from both ends, so the two halves of a way line up.
			var (ax, ay) = ux > 0 || (ux == 0 && uy > 0) ? (ux, uy) : (-ux, -uy);
			for (var py = Math.Max(0, top); py < Math.Min(_d._h, bottom); py++)
			{
				for (var px = Math.Max(0, left); px < Math.Min(_d._w, right); px++)
				{
					var (x, y) = (_d._x0 + px + 0.5f, _d._y0 + py + 0.5f);
					var ahead = (x - cx) * ux + (y - cy) * uy;
					// The floor of a thin wall's opening starts further in than its place.
					if (cut && ahead > length / 2 + _d.Gained) continue;
					var along = Math.Clamp(ahead, 0, length * part);
					var (ox, oy) = (x - cx - along * ux, y - cy - along * uy);
					var distance = ahead < 0 && end is { } past
						? Math.Max(Math.Abs((y - cy) * ux - (x - cx) * uy), _d._set.Ways[way].Spec.Width / 2f - past - ahead)
						: MathF.Sqrt(ox * ox + oy * oy);
					var at = py * _d._w + px;
					if (distance >= Distance![at] || (into && Stays(at, way, distance))) continue;
					Distance[at] = distance;
					Way[at] = (short)way;
					_owner[at] = _owners.Count - 1;
					if (!_d._set.Ways[way].Spec.Turn) continue;
					Turned[at] = (x * ax + y * ay, (x - cx) * -ay + (y - cy) * ax + _d._side / 2f);
				}
			}
		}
	}

	// ---- what stands on the ground

	/// <summary>A picture standing on a place, its bottom middle at X, Y.</summary>
	/// <param name="Height">The height of the place it belongs to, from which it may stand a little to the side.</param>
	private protected readonly record struct Thing(TileSet.Cover Cover, int Variant, int X, int Y, int Phase, int Height)
	{
		/// <summary>
		/// How many pixels of its height are its length along the floor, as of a bed seen from above: what is in a room is no higher than the room's walls.
		/// </summary>
		public int Lying { get; init; }

		/// <summary>Whether it is on the face of a wall, as a door and a window are.</summary>
		public bool Hung { get; init; }

		/// <summary>Which of the pictures of one place is in front.</summary>
		public int Order { get; init; }
	}

	/// <summary>Everything standing in or near the picture, furthest back first.</summary>
	private protected List<Thing> Standing(Ways ways)
	{
		var things = new List<Thing>();
		if (!_set.Covers.Any()) return things;
		var (left, bottom, right, top) = _lattice.Box(_left - _set.Reach, _top - _set.Reach, _width + 2 * _set.Reach, _height + 2 * _set.Reach);
		for (var y = top; y >= bottom; y--)
			for (var x = left; x <= right; x++) things.AddRange(Stand(ways, x, y));
		things.Sort((a, b) => (a.Y, a.X, a.Order, a.Cover.Width).CompareTo((b.Y, b.X, b.Order, b.Cover.Width)));
		return things;
	}

	/// <summary>The slant of a shadow: how many pixels to the right and how many pixels back it moves for each pixel of height.</summary>
	private const float ShadowRight = 0.34f, ShadowBack = 0.28f;

	/// <summary>How much weaker the shadow of a floating object gets with each tile of height, and the lowest strength it can have.</summary>
	private const float ShadowFadePerTile = 0.12f, WeakestShadow = 0.5f;

	/// <summary>
	/// The strength of the shadow on each pixel, 0 to 1, for the picture and a margin of <paramref name="around"/> pixels on each side. The shadow of an
	/// object that stands on the ground has the object's shape and falls back and to the right from where it touches the ground.
	/// </summary>
	/// <param name="slanted">Whether this is ground for the 2.5D and 3D views, where the shadow of a floating object has its outline and falls to the side. On the flat map it is round and directly below.</param>
	private protected float[] Shaded(List<Thing> standing, bool slanted, int around = 0)
	{
		var (width, height) = (_width + 2 * around, _height + 2 * around);
		var shaded = new float[width * height];
		foreach (var thing in standing)
		{
			var cover = thing.Cover;
			var (footX, footY) = (thing.X - _left + around, thing.Y - _top + around);
			if (cover.Spec.Float > 0) Float(cover, footX, footY, thing.Variant);
			else if (cover.Spec.Casts) Cast(cover, footX, footY, thing.Variant);
		}

		ShadeUnder(shaded, slanted, around);
		if (_dusk.Length > 0)
			for (var at = 0; at < shaded.Length; at++) shaded[at] = Math.Max(shaded[at], _dusk[(at / width + _pad - around) * _w + at % width + _pad - around]);

		return shaded;

		void Cast(TileSet.Cover cover, int footX, int footY, int variant)
		{
			foreach (var (x, back, tall) in SolidPixels(cover, variant))
			{
				var right = (int)(tall * ShadowRight);
				// An object with a depth has walls down to the ground, so its shadow has no gap below.
				for (var i = cover.Back is null ? right : 0; i <= right; i++)
					Shade(footX - cover.Width / 2 + x + i, footY - 1 - back - (int)(right == 0 ? tall * ShadowBack : i * ShadowBack / ShadowRight), 1);
			}
		}

		void Float(TileSet.Cover cover, int footX, int footY, int variant)
		{
			var strength = Math.Max(WeakestShadow, 1 - ShadowFadePerTile * (float)cover.Spec.Float);
			if (!slanted)
			{
				var (first, last) = cover.Columns(variant);
				if (last < first) return;
				var (across, middle) = ((last - first + 1) / 2, footX - cover.Width / 2 + (first + last) / 2);
				var deep = Math.Max(1, across * 2 / 5);
				for (var dy = -deep; dy <= deep; dy++)
					for (var dx = -across; dx <= across; dx++)
						if ((double)dx * dx / ((across + 0.5) * (across + 0.5)) + (double)dy * dy / ((deep + 0.6) * (deep + 0.6)) < 1) Shade(middle + dx, footY - deep + dy, strength);
				return;
			}

			// Finds the pixels of the outline on the ground first, then blurs them. A higher object gets more blur.
			var soft = Math.Max(1, (int)(cover.Spec.Float * _side / 10));
			var points = SolidPixels(cover, variant).Select(point => (X: point.X + (int)(point.Tall * ShadowRight), Y: point.Back + (int)(point.Tall * ShadowBack))).ToHashSet();
			if (points.Count == 0) return;
			var (left, low) = (points.Min(point => point.X) - soft, points.Min(point => point.Y) - soft);
			var (wide, high) = (points.Max(point => point.X) + soft - left + 1, points.Max(point => point.Y) + soft - low + 1);
			// A summed-area table: the number of outline pixels in any box is then found from its four corners.
			var sums = new int[(wide + 1) * (high + 1)];
			for (var y = 0; y < high; y++)
				for (var x = 0; x < wide; x++)
					sums[(y + 1) * (wide + 1) + x + 1] = sums[y * (wide + 1) + x + 1] + sums[(y + 1) * (wide + 1) + x] - sums[y * (wide + 1) + x] + (points.Contains((left + x, low + y)) ? 1 : 0);
			for (var y = 0; y < high; y++)
			{
				var (y0, y1) = (Math.Max(0, y - soft), Math.Min(high, y + soft + 1));
				for (var x = 0; x < wide; x++)
				{
					var (x0, x1) = (Math.Max(0, x - soft), Math.Min(wide, x + soft + 1));
					var held = sums[y1 * (wide + 1) + x1] - sums[y0 * (wide + 1) + x1] - sums[y1 * (wide + 1) + x0] + sums[y0 * (wide + 1) + x0];
					Shade(footX - cover.Width / 2 + left + x, footY - 1 - low - y, strength * held / ((2f * soft + 1) * (2f * soft + 1)));
				}
			}
		}

		// Every pixel of a picture that is not empty: its column, its distance behind the front, and its height above the ground.
		IEnumerable<(int X, int Back, int Tall)> SolidPixels(TileSet.Cover cover, int variant)
		{
			var front = cover.Front;
			for (var y = 0; y < cover.Height; y++)
			{
				for (var x = 0; x < cover.Width; x++)
				{
					var at = y * cover.Picture.Width + variant * cover.Width + x;
					if (!_set.IsSolid(cover.Picture.Pixels[at])) continue;
					var back = cover.Back is null ? 0 : cover.Back.Pixels[at] - 1 - front;
					yield return (x, back, Math.Max(0, cover.Height - 1 - y - back));
				}
			}
		}

		void Shade(int x, int y, float dark)
		{
			if ((uint)x < (uint)width && (uint)y < (uint)height && !OnWall(x - around, y - around)) shaded[y * width + x] = Math.Max(shaded[y * width + x], dark);
		}
	}

	/// <summary>What stands on a place: the item the map puts there, else the part of a wall that it is, else what grows or is built on its ground.</summary>
	private IEnumerable<Thing> Stand(Ways ways, int x, int y) => Item(x, y) ?? WallPieces(x, y) ?? (IsKeptClear(ways, x, y) ? [] : Covers(x, y));

	private IEnumerable<Thing>? Item(int x, int y)
	{
		if (!_grid.Items.TryGetValue((x, y), out var item) || _grid[x, y] < 0 && !_grid.Open) return null;
		var ((cx, cy), (across, down)) = (_lattice.Centre(x, y), _grid.Off.GetValueOrDefault((x, y)));
		return [Placed(_set.Loans[item].Covers[0], 0, x, y, (x, y), cx + (int)Math.Round(across * _side), cy + Scaled(7) + (int)Math.Round(down * _side))];
	}

	private IEnumerable<Thing>? WallPieces(int x, int y) => Bare(x, y) >= 0 && _walls.At(x, y) is { } wall ? _walls.Pieces(wall, x, y) : null;

	/// <summary>Whether nothing stands on a place whatever its ground has: one drawn bare, a way, and the opening of a door in a wall that runs up the screen.</summary>
	private bool IsKeptClear(Ways ways, int x, int y) => Bare(x, y) < 0 || ways.At(x, y) || _half > 0 && IsDoor(x, y) && PartOf(x, y) >= Part.Along;

	/// <summary>The picture of its ground that a place has, and the one between it and the next where there is one.</summary>
	private IEnumerable<Thing> Covers(int x, int y)
	{
		var code = Bare(x, y);
		if (Chosen(code, x, y) is not var (number, first) || first != (x, y)) yield break;
		var (covers, (cx, cy)) = (_set.Standing(code), _lattice.Centre(x, y));
		var cover = covers[number];
		var (footX, footY) = cover.Spec.Group ? GroupBase(cx, cy) : (cx, cy + Scaled(7));
		yield return Placed(cover, number, x, y, (x, y), footX, footY);
		if (_lattice.Hex) yield break;
		if (!cover.Spec.Group)
		{
			if (cover.Spec.Between && Bare(x + 1, y) == code && Bare(x, y - 1) == code && Bare(x + 1, y - 1) == code) yield return Placed(cover, number, x, y, (x + 7919, y), cx + Scaled(8), cy + Scaled(15));
			yield break;
		}

		// The gap between two groups side by side takes one of the pictures that stand alone.
		var gap = Enumerable.Range(number + 1, covers.Count - number - 1).FirstOrDefault(other => covers[other].Spec.Between, -1);
		if (gap >= 0 && GroupOf(cover, number, code, x + 2, y) is not null) yield return Placed(covers[gap], gap, x, y, (x, y), cx + Scaled(24), cy - Scaled(8));
	}

	/// <summary>A picture whose foot is at <paramref name="footX"/>, <paramref name="footY"/>, in the look that chance gives it, and clear of the walls beside its place.</summary>
	/// <param name="chance">The place whose chances it has, which is another for a second picture on one place.</param>
	private Thing Placed(TileSet.Cover cover, int number, int x, int y, (int X, int Y) chance, int footX, int footY)
	{
		var variant = VariantOf(cover.Spec.Variants, cover.Spec.Kinds, cover.Spec.Clump, Bare(x, y), number, (footX, footY), TileNoise.At(_seed, chance.X, chance.Y, TileNoise.Variant + 100 * number));
		// Neighbours move one after another, as wind goes through them.
		var phase = TileNoise.Mod(x + TileNoise.At(_seed, chance.X, chance.Y, TileNoise.Phase) % 2, 4);
		return Beside(new(cover, variant, footX + Stray(cover, chance.X, chance.Y, 0), footY + Stray(cover, chance.X, chance.Y, 1), phase, HeightAt(x, y)), x, y);
	}

	/// <summary>Which picture of its ground a place has, the first whose chance came up there, and the first place it takes; null for none.</summary>
	private (int Number, (int X, int Y) First)? Chosen(int code, int x, int y)
	{
		var covers = _set.Standing(code);
		for (var number = 0; number < covers.Count; number++)
			if ((covers[number].Spec.Group ? GroupOf(covers[number], number, code, x, y) : Stands(covers[number], number, code, x, y) ? (x, y) : null) is { } first) return (number, first);
		return null;
	}

	/// <summary>What a place is, or -1 for one that an item stands on or that is drawn as ground alone.</summary>
	private int Bare(int x, int y) => Taken().Contains((x, y)) || _spans.ContainsKey((x, y)) ? -1 : _grid[x, y];

	private HashSet<(int X, int Y)>? _taken;

	/// <summary>The places where no tree, rock or other cover of the ground is drawn: those drawn bare, those with an item, and those beside a wide item that covers more than a little of them.</summary>
	private HashSet<(int X, int Y)> Taken()
	{
		if (_taken is not null) return _taken;
		_taken = [.. _grid.Items.Keys, .. _grid.Bare];
		foreach (var ((x, y), item) in _grid.Items)
		{
			var half = _set.Loans[item].Covers[0].Width / 2 - _side / 4;
			for (var dy = -2; dy <= 2; dy++)
			{
				for (var dx = -TileSet.LentAcross / 2; dx <= TileSet.LentAcross / 2; dx++)
				{
					var (across, down) = _lattice.Centre(dx, dy);
					if (Math.Abs(across) < half && Math.Abs(down) < _side * 5 / 8) _taken.Add((x + dx, y + dy));
				}
			}
		}

		return _taken;
	}

	private int Stray(TileSet.Cover cover, int x, int y, int way) =>
		cover.Spec.Stray == 0 ? 0 : (int)Math.Round((2 * TileNoise.Share(_seed, x, y, TileNoise.Stray + 100 * way) - 1) * cover.Spec.Stray);

	private bool Stands(TileSet.Cover cover, int number, int code, int x, int y) =>
		(cover.Spec.Chance >= 1 || TileNoise.Share(_seed, x, y, TileNoise.Cover + number) < cover.Spec.Chance)
			&& InClump(cover.Spec.Clump, code, number, _lattice.Centre(x, y)) && HasPlace(cover.Spec.Stands, code, x, y);

	/// <summary>Whether a place is one that a picture stands on: any, one at the back of a room with no way in beside it, or one apart from the others and from the wall.</summary>
	private bool HasPlace(TileStanding stands, int code, int x, int y)
	{
		return stands switch
		{
			TileStanding.Wall => _grid[x, y + 1] != code && !Sides.Any(side => _set.GroundAt(_grid[x + side.X, y + side.Y])?.Spec.Tags.Contains("entrance") == true),
			TileStanding.Apart => InRow(0, -1, y) && InRow(1, 0, x),
			_ => true,
		};

		// One step in from the edge of the room, then every other step up to the far edge; in a room one place deep, that place.
		bool InRow(int stepX, int stepY, int at)
		{
			if (!IsRoom(1)) return !IsRoom(-1);
			if (!IsRoom(2)) return true;
			// Every other step of the map, not of the room: a picture of a part of a long room does not know where the room starts.
			return IsRoom(3) && IsRoom(-1) && TileNoise.Mod(at, 2) == 0;

			bool IsRoom(int steps) => _grid[x - steps * stepX, y - steps * stepY] == code;
		}
	}

	/// <summary>The number that sets the clumps and kinds of one picture of a ground apart from those of every other. Small things are numbered after what stands.</summary>
	private static int Own(int code, int number) => 100 * code + 3 * number;

	/// <summary>The number of a ground's first small thing: past the most pictures that may stand on it.</summary>
	private const int FirstSmall = 16;

	private bool InClump(TileClumpSpec? clump, int code, int number, (int X, int Y) at) =>
		clump is null || TileNoise.PatchDepth(_seed, (double)at.X / _side, (double)at.Y / _side, clump.Size, clump.Chance, TileNoise.Clump + Own(code, number)) > 0;

	/// <summary>How far a kind goes on for a picture with no clumps, in tiles, and one place in how many has any of the kinds.</summary>
	private const int KindSize = 5, Strays = 8;

	/// <summary>How far around it a place may look for its kind, as a share of how far a kind goes on.</summary>
	private const double KindMix = 0.5;

	/// <summary>Which variant a place has: one of the kind that grows there, or now and then of any.</summary>
	/// <param name="chance">The place's own chance, from 0 to 65535.</param>
	/// <param name="alike">Whether it is always of the kind that grows there.</param>
	private int VariantOf(int variants, int kinds, TileClumpSpec? clump, int code, int number, (int X, int Y) at, int chance, bool alike = false)
	{
		if (kinds <= 1 || (!alike && chance / 8 % Strays == 0)) return chance % variants;
		var looks = variants / kinds;
		var size = clump?.Size ?? KindSize;
		// Each looks a little to one side for its kind, so that two kinds mix where they meet.
		var (x, y) = alike ? (0, 0) : (((chance >> 6 & 15) / 15.0 - 0.5) * size * KindMix, ((chance >> 10 & 15) / 15.0 - 0.5) * size * KindMix);
		return TileNoise.KindAt(_seed, (double)at.X / _side + x, (double)at.Y / _side + y, size, kinds, TileNoise.Kind + Own(code, number)) * looks + chance % looks;
	}

	// ---- what lies on the ground

	/// <summary>A small picture painted on the ground, its bottom middle at X, Y.</summary>
	private protected readonly record struct Small(TileSet.Scatter Scatter, int Variant, int X, int Y);

	/// <summary>The small things in or near the picture, furthest back first.</summary>
	private protected List<Small> Scattered(Ways ways)
	{
		var all = new List<Small>();
		if (!_set.Grounds.Any(ground => ground.Scatter.Count > 0)) return all;
		var (left, bottom, right, top) = _lattice.Box(_x0 - _side, _y0 - _side, _w + 2 * _side, _h + 2 * _side);
		for (var y = top; y >= bottom; y--)
		{
			for (var x = left; x <= right; x++)
			{
				var code = Bare(x, y);
				for (var i = 0; i < _set.GroundAt(code)?.Scatter.Count; i++) Scatter(all, ways, code, i, x, y);
			}
		}

		all.Sort((a, b) => (a.Y, a.X, a.Variant).CompareTo((b.Y, b.X, b.Variant)));
		return all;
	}

	private void Scatter(List<Small> all, Ways ways, int code, int number, int x, int y)
	{
		var (ground, scatter) = (_set.Grounds[code], _set.Grounds[code].Scatter[number]);
		var spec = scatter.Spec;
		var centre = _lattice.Centre(x, y);
		var purpose = TileNoise.Scatter + TileNoise.ScatterChances * number;
		if (TileNoise.Share(_seed, x, y, purpose) >= spec.Chance || !InClump(spec.Clump, code, number + FirstSmall, centre)) return;

		var least = (spec.Count + 1) / 2;
		var count = least + TileNoise.At(_seed, x, y, purpose + 1) % (spec.Count - least + 1);
		var reach = spec.Spread * _side / 200.0;
		// Those that stand close together do so somewhere on their place, not always in its middle.
		var (midX, midY) = (centre.X + Off(2) * (_side / 2.0 - reach), centre.Y + Off(3) * (_side / 2.0 - reach));
		for (var i = 0; i < count; i++)
		{
			var (offX, offY) = spec.Ring ? Round(i) : (Off(4 + 3 * i) * reach, Off(5 + 3 * i) * reach);
			var (footX, footY) = ((int)Math.Round(midX + offX), (int)Math.Round(midY + offY + scatter.Height / 2.0));
			if (!Open(footX, footY)) continue;
			all.Add(new(scatter, VariantOf(spec.Variants, spec.Kinds, spec.Clump, code, number + FirstSmall, centre, TileNoise.At(_seed, x, y, purpose + 6 + 3 * i), spec.Ring), footX, footY));
		}

		// From -1 to 1.
		double Off(int chance) => 2 * TileNoise.Share(_seed, x, y, purpose + chance) - 1;

		(double X, double Y) Round(int i)
		{
			var turn = 2 * Math.PI * (i + 0.25 * Off(4 + 3 * i)) / count;
			return (Math.Cos(turn) * reach, Math.Sin(turn) * reach * 0.75);
		}

		// Whether a picture that stands at a foot lies on this ground, from its foot to its top, clear of any road.
		bool Open(int footX, int footY)
		{
			var (px, foot, top, half) = (footX - _x0, footY - 1 - _y0, footY - scatter.Height - _y0, scatter.Width / 2);
			if (px - half < 0 || px + half >= _w || top < 0 || foot >= _h) return false;
			var step = Math.Max(1, Scaled(4));
			for (var y = foot; ; y = Math.Max(top, y - step))
			{
				for (var at = y * _w + px - half; at <= y * _w + px + half; at += Math.Max(1, half))
				{
					if (_layer[at] != ground.Layer || (_cliff.Length > 0 && _cliff[at] != 0)) return false;
					if (ways.Distance is { } distance && distance[at] < float.MaxValue && distance[at] <= _set.Ways[ways.Way[at]].Spec.Width / 2f + Scaled(2)) return false;
				}

				if (y == top) break;
			}

			return true;
		}
	}

	/// <summary>
	/// The first place of the group a place is in, when the picture stands on that group: all of it is this ground, and its
	/// chance came up. Groups are fixed on the map, so every place agrees which it is in.
	/// </summary>
	private (int X, int Y)? GroupOf(TileSet.Cover cover, int number, int code, int x, int y)
	{
		var group = _lattice.Group;
		var first = cover.Spec.Landmark
			? group.Select(step => ((int X, int Y)?)(x - step.X, y - step.Y)).FirstOrDefault(at => IsAlone(at!.Value))
			: _lattice.GroupOf(x, y) is var one && IsWhole(one) ? one : null;
		return first is { } found && Stands(cover, number, code, found.X, found.Y) ? found : null;

		// Whether every place of a group is this ground, at one height.
		bool IsWhole((int X, int Y) from) => group.All(at => Bare(from.X + at.X, from.Y + at.Y) == code && HeightAt(from.X + at.X, from.Y + at.Y) == HeightAt(from.X, from.Y));

		// Whether a group is this ground and no place that touches a side of it is.
		bool IsAlone((int X, int Y) from) => IsWhole(from) && group.All(at => Sides.All(side =>
			group.Contains((at.X + side.X, at.Y + side.Y)) || _grid[from.X + at.X + side.X, from.Y + at.Y + side.Y] != code));
	}

	/// <summary>The place that holds the picture standing on (<paramref name="x"/>, <paramref name="y"/>): the first of its group, or the place itself when its picture is not a group's.</summary>
	private (int X, int Y) FirstOfGroup(int x, int y) => Chosen(Bare(x, y), x, y)?.First ?? (x, y);

	/// <summary>Where a group's picture stands: under the middle of its places.</summary>
	private (int X, int Y) GroupBase(int cx, int cy) => _lattice.Hex
		? (cx + _lattice.Ax / 2, cy + (_lattice.Ay + _lattice.By) / 3 + Scaled(11))
		: (cx + Scaled(8), cy + Scaled(7));

	/// <summary>The light, 0 to 4, that reaches a pixel <paramref name="dx"/>, <paramref name="dy"/> from a lamp.</summary>
	internal static byte Shine(int reach, int dx, int dy, int x, int y)
	{
		var down = dy * 1.25;
		var near = 1 - Math.Sqrt(dx * dx + down * down) / reach;
		return near <= 0 ? (byte)0 : (byte)Math.Clamp(near * 4 + Dither[(y & 3) * 4 + (x & 3)] / 16.0, 0, 4);
	}
}
