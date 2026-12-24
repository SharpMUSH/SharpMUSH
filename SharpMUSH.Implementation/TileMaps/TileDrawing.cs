namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Draws a rectangle of a map with a tile set. Every pixel is worked out from the places near it alone, so two pictures
/// that meet always match, and a picture may be drawn again at any time and come out the same.
/// </summary>
/// <remarks>
/// The ground at a pixel is shared between the places whose centres surround it (four on a square map, three on a hex
/// one), and the highest ground with half the share wins, give or take some noise. Banks, foam, rims and shadows then
/// follow the line that makes. Ways, and pictures standing on places, go on top.
/// </remarks>
public sealed class TileDrawing
{
	/// <summary>How far outside the picture the ground is worked out, for the edges that reach in.</summary>
	private const int Pad = TileSet.MaxStrip + 2;

	/// <summary>How far ragged edges stray, on land and on liquid.</summary>
	private const float LandStray = 0.16f, LiquidStray = 0.10f;

	private static readonly byte[] Dither = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

	private readonly TileSet _set;
	private readonly TileLattice _lattice;
	private readonly TileGrid _grid;
	private readonly int _seed, _left, _top, _width, _height;

	/// <summary>The width and height of the ground worked out, padding included, and its left and top.</summary>
	private readonly int _w, _h, _x0, _y0;

	/// <summary>The layer at each pixel, padding included; -1 where there is none.</summary>
	private readonly short[] _layer;

	private TileDrawing(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		(_set, _lattice, _grid, _seed, _left, _top, _width, _height) = (set, lattice, grid, seed, left, top, width, height);
		(_w, _h, _x0, _y0) = (width + 2 * Pad, height + 2 * Pad, left - Pad, top - Pad);
		_layer = new short[_w * _h];
	}

	/// <summary>
	/// The picture of a rectangle: red is each pixel's palette number, green how much lamp light reaches it from 0 to 4,
	/// and the frames are laid out two to a row.
	/// </summary>
	public static TilePicture Draw(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	{
		var drawing = new TileDrawing(set, lattice, grid, seed, left, top, width, height);
		var (frames, light) = drawing.Run();
		var across = Math.Min(2, frames.Length);
		var sheet = new TilePicture(width * across, height * ((frames.Length + across - 1) / across), new byte[width * height * frames.Length * 4]);
		for (var frame = 0; frame < frames.Length; frame++)
		{
			for (var y = 0; y < height; y++)
			{
				var at = ((frame / across * height + y) * sheet.Width + frame % across * width) * 4;
				for (var x = 0; x < width; x++, at += 4)
				{
					sheet.Pixels[at] = frames[frame][y * width + x];
					sheet.Pixels[at + 1] = light[y * width + x];
					sheet.Pixels[at + 3] = 255;
				}
			}
		}

		return sheet;
	}

	/// <summary>One frame of a picture made by <see cref="Draw"/>, in the colours of a palette.</summary>
	public static TilePicture Colour(TilePicture sheet, int frames, TilePalette palette)
	{
		var across = Math.Min(2, frames);
		var (width, height) = (sheet.Width / across, sheet.Height / ((frames + across - 1) / across));
		var pixels = new byte[width * height * 4];
		for (var i = 0; i < width * height; i++)
		{
			var from = (i / width * sheet.Width + i % width) * 4;
			if (sheet.Pixels[from] is 0) continue;
			var (dark, lit) = (palette.Colours[sheet.Pixels[from]], palette.Lit?[sheet.Pixels[from]] ?? 0);
			var light = palette.Lit is null ? 0 : sheet.Pixels[from + 1];
			for (var channel = 0; channel < 3; channel++)
			{
				var shift = 16 - 8 * channel;
				pixels[i * 4 + channel] = (byte)(((dark >> shift & 255) * (4 - light) + (lit >> shift & 255) * light) / 4);
			}

			pixels[i * 4 + 3] = 255;
		}

		return new(width, height, pixels);
	}

	private (byte[][] Frames, byte[] Light) Run()
	{
		Settle();
		var frames = new byte[_set.Frames][];
		var ways = new Ways(this);
		var standing = Standing(ways);
		var light = new byte[_width * _height];
		Light(standing, light);
		var edges = new Edges(this);
		for (var frame = 0; frame < frames.Length; frame++)
		{
			if (frame > 0 && !Moves(standing))
			{
				frames[frame] = frames[0];
				continue;
			}

			var ground = Ground(frame, edges);
			ways.Draw(ground);
			var picture = new byte[_width * _height];
			for (var y = 0; y < _height; y++) Array.Copy(ground, (y + Pad) * _w + Pad, picture, y * _width, _width);
			Stand(standing, picture, frame);
			frames[frame] = picture;
		}

		return (frames, light);
	}

	private bool Moves(List<Thing> standing) =>
		_set.Frames > 1 && (standing.Any(thing => thing.Cover.Spec.Frames > 1) || _layer.Any(layer => layer >= 0 && _set.Layers[layer].Frames > 1));

	// ---- what each place is

	/// <summary>The layer a place's ground is, its liquid's deep middle where everything around it is that liquid; -1 for none.</summary>
	private int LayerAt(int x, int y)
	{
		var layer = BaseLayer(x, y);
		if (layer < 0 || _set.Layers[layer].Deep is var deep && deep < 0) return layer;
		foreach (var (dx, dy) in _lattice.Around)
			if (BaseLayer(x + dx, y + dy) != layer) return layer;
		return deep;
	}

	private int BaseLayer(int x, int y)
	{
		var code = _grid[x, y];
		return code < 0 ? -1 : code < _set.Grounds.Count ? _set.Grounds[code].Layer : UnderWay(x, y);
	}

	/// <summary>
	/// The ground a way crosses: a liquid with some on both sides of it, else the ground most of its neighbours have, else
	/// the set's first dry ground.
	/// </summary>
	private int UnderWay(int x, int y)
	{
		int Beside((int X, int Y) step) => _grid[x + step.X, y + step.Y] is var code && code >= 0 && code < _set.Grounds.Count ? _set.Grounds[code].Layer : -1;
		var sides = _lattice.Sides;
		Span<int> counts = stackalloc int[_set.Layers.Count];
		for (var i = 0; i < _lattice.Around.Count; i++)
		{
			var (dx, dy) = _lattice.Around[i];
			var layer = Beside((dx, dy));
			if (layer < 0) continue;
			if (i < sides && _set.Layers[layer].Liquid && Beside((-dx, -dy)) == layer) return layer;
			// Across a side counts for more than across a corner.
			counts[layer] += _set.Layers[layer].Liquid ? 0 : i < sides ? 3 : 1;
		}

		var most = -1;
		for (var layer = 0; layer < counts.Length; layer++)
			if (counts[layer] > 0 && (most < 0 || counts[layer] > counts[most])) most = layer;
		if (most >= 0) return most;
		for (var layer = 0; layer < _set.Layers.Count; layer++)
			if (!_set.Layers[layer].Liquid) return layer;
		return 0;
	}

	// ---- where the grounds meet

	/// <summary>Works out which layer each pixel shows.</summary>
	private void Settle()
	{
		var (left, bottom, right, top) = _lattice.Box(_x0, _y0, _w, _h);
		(left, bottom, right, top) = (left - 1, bottom - 1, right + 1, top + 1);
		var across = right - left + 1;
		var places = new int[across * (top - bottom + 1)];
		for (var y = bottom; y <= top; y++)
			for (var x = left; x <= right; x++) places[(y - bottom) * across + x - left] = LayerAt(x, y);

		var straight = _set.Layers.Select(layer => layer.Straight).ToArray();
		Span<int> kinds = stackalloc int[4];
		Span<float> shares = stackalloc float[4];
		var corners = _lattice.Hex ? 3 : 4;
		for (var py = 0; py < _h; py++)
		{
			for (var px = 0; px < _w; px++)
			{
				var (u, v) = _lattice.Place(_x0 + px + 0.5, _y0 + py + 0.5);
				var (i, j) = ((int)Math.Floor(u), (int)Math.Floor(v));
				var (fu, fv) = ((float)(u - i), (float)(v - j));
				var at = (j - bottom) * across + i - left;
				if (_lattice.Hex)
				{
					var near = fu + fv < 1;
					kinds[0] = near ? places[at] : places[at + across + 1];
					kinds[1] = places[at + 1];
					kinds[2] = places[at + across];
					shares[0] = near ? 1 - fu - fv : fu + fv - 1;
					shares[1] = near ? fu : 1 - fv;
					shares[2] = near ? fv : 1 - fu;
				}
				else
				{
					(kinds[0], kinds[1], kinds[2], kinds[3]) = (places[at], places[at + 1], places[at + across], places[at + across + 1]);
					(shares[0], shares[1], shares[2], shares[3]) = ((1 - fu) * (1 - fv), fu * (1 - fv), (1 - fu) * fv, fu * fv);
				}

				var lowest = kinds[0];
				var same = true;
				for (var k = 1; k < corners; k++)
				{
					same &= kinds[k] == lowest;
					lowest = Math.Min(lowest, kinds[k]);
				}

				_layer[py * _w + px] = (short)(same ? lowest : Between(kinds[..corners], shares[..corners], lowest, fu, fv, px, py, straight));
			}
		}
	}

	/// <summary>The layer at a pixel between places that differ: each above the lowest, in turn, takes it when enough of the share is its or higher.</summary>
	private int Between(ReadOnlySpan<int> kinds, ReadOnlySpan<float> shares, int lowest, float fu, float fv, int px, int py, bool[] straight)
	{
		var (nearest, built) = (0, false);
		for (var k = 0; k < kinds.Length; k++)
		{
			if (shares[k] > shares[nearest]) nearest = k;
			built |= kinds[k] >= 0 && straight[kinds[k]];
		}

		// Beside straight ground an edge runs straight too, so the two meet.
		var ragged = built ? 0 : TileNoise.Ragged(_seed, _x0 + px, _y0 + py);
		var shown = lowest;
		while (true)
		{
			var next = int.MaxValue;
			foreach (var kind in kinds)
				if (kind > lowest && kind < next) next = kind;
			if (next == int.MaxValue) return shown;
			lowest = next;
			if (Takes(kinds, shares, next, nearest, fu, fv, ragged, straight)) shown = next;
		}
	}

	private bool Takes(ReadOnlySpan<int> kinds, ReadOnlySpan<float> shares, int layer, int nearest, float fu, float fv, float ragged, bool[] straight)
	{
		var (count, share) = (0, 0f);
		for (var k = 0; k < kinds.Length; k++)
		{
			if (kinds[k] < layer) continue;
			count++;
			share += shares[k];
		}

		if (straight[layer])
		{
			// Straight ground fills its places to their sides, with a lone corner taken off.
			return kinds[nearest] == layer && (_lattice.Hex || count != 1 || Math.Abs(fu - 0.5f) + Math.Abs(fv - 0.5f) >= 0.2f);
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

		return share - 0.5f + ragged * (_set.Layers[layer].Liquid ? LiquidStray : LandStray) > 0;
	}

	// ---- the ground

	/// <summary>
	/// The lines the grounds meet along, which every frame shares: banks and cliffs as palette numbers, how far each
	/// liquid pixel is from land, and how far in from its edge each land pixel is.
	/// </summary>
	private sealed class Edges
	{
		/// <summary>A bank or cliff's palette number; 0 where there is none.</summary>
		public readonly byte[] Face;

		/// <summary>Steps from land, on liquid, up to the deepest foam; 0 for further.</summary>
		public readonly byte[] Shore;

		/// <summary>The rim's palette number; 0 where there is none.</summary>
		public readonly byte[] Rim;

		/// <summary>A deep pixel that shows the shallow tile, so the two blend.</summary>
		public readonly bool[] Shallow;

		/// <summary>A pixel in the shadow of straight ground above it.</summary>
		public readonly bool[] Shadow;

		public Edges(TileDrawing d)
		{
			var (w, h, layers) = (d._w, d._h, d._set.Layers);
			var count = w * h;
			(Face, Shore, Rim, Shallow, Shadow) = (new byte[count], new byte[count], new byte[count], new bool[count], new bool[count]);
			var depth = new byte[count];
			var shaded = new bool[count];
			var deepest = layers.Where(layer => layer.Foam is not null).Select(layer => layer.Foam!.Height / layer.Frames).DefaultIfEmpty(0).Max();
			var rims = layers.Select(layer => Math.Max(layer.Rim?.Height ?? 0, layer.RimShade?.Height ?? 0)).DefaultIfEmpty(0).Max();
			bool Wet(int at) => d._layer[at] >= 0 && layers[d._layer[at]].Liquid;

			for (var y = TileSet.MaxStrip; y < h; y++)
			{
				for (var x = 0; x < w; x++)
				{
					var at = y * w + x;
					var layer = d._layer[at];
					if (layer < 0) continue;
					var wet = layers[layer].Liquid;
					for (var down = 1; down <= TileSet.MaxStrip; down++)
					{
						var above = d._layer[at - down * w];
						if (above <= layer || layers[above].Liquid) continue;
						var strip = wet ? layers[above].Bank ?? layers[above].Cliff : layers[above].Cliff;
						if (strip is not null && down <= strip.Height)
							Face[at] = strip.At(TileNoise.Mod(d._x0 + x, strip.Width), down - 1);
						break;
					}

					Shadow[at] = !wet && Face[at] == 0 && d._layer[at - w] > layer && layers[d._layer[at - w]].Straight;
				}
			}

			for (var step = 1; step <= deepest; step++)
			{
				for (var y = 1; y < h - 1; y++)
				{
					for (var x = 1; x < w - 1; x++)
					{
						var at = y * w + x;
						if (Shore[at] != 0 || !Wet(at) || Face[at] != 0) continue;
						if (Reached(at - 1) || Reached(at + 1) || Reached(at - w) || Reached(at + w)) Shore[at] = (byte)step;
					}
				}

				bool Reached(int at) => step == 1 ? d._layer[at] >= 0 && (!Wet(at) || Face[at] != 0) : Shore[at] == step - 1;
			}

			for (var y = 1; y < h - 1; y++)
			{
				for (var x = 1; x < w - 1; x++)
				{
					var at = y * w + x;
					var layer = d._layer[at];
					if (layer < 0) continue;
					if (layers[layer].DeepOf >= 0)
					{
						var shallow = layers[layer].DeepOf;
						var beside = d._layer[at - 1] == shallow || d._layer[at + 1] == shallow || d._layer[at - w] == shallow || d._layer[at + w] == shallow;
						Shallow[at] = beside && ((d._x0 + x + d._y0 + y) & 1) == 0;
						continue;
					}

					if (layers[layer].Rim is null) continue;
					bool Lower(int other) => d._layer[other] is >= 0 and var o && o < layer;
					if (Lower(at - 1) || Lower(at - w)) depth[at] = 1;
					else if (Lower(at + 1) || Lower(at + w)) (depth[at], shaded[at]) = (1, true);
				}
			}

			for (var step = 2; step <= rims; step++)
			{
				for (var y = 1; y < h - 1; y++)
				{
					for (var x = 1; x < w - 1; x++)
					{
						var at = y * w + x;
						if (depth[at] != 0 || d._layer[at] < 0 || layers[d._layer[at]].Rim is null) continue;
						foreach (var other in (ReadOnlySpan<int>)[at - 1, at - w, at + 1, at + w])
						{
							if (depth[other] != step - 1 || d._layer[other] != d._layer[at]) continue;
							(depth[at], shaded[at]) = ((byte)step, shaded[other]);
							break;
						}
					}
				}
			}

			for (var at = 0; at < count; at++)
			{
				if (depth[at] == 0) continue;
				var strip = shaded[at] ? layers[d._layer[at]].RimShade! : layers[d._layer[at]].Rim!;
				if (depth[at] > strip.Height) continue;
				var (x, y) = (d._x0 + at % w, d._y0 + at / w);
				Rim[at] = strip.At(TileNoise.Mod(x + 3 * y, strip.Width), depth[at] - 1);
			}
		}
	}

	private byte[] Ground(int frame, Edges edges)
	{
		var picture = new byte[_w * _h];
		var tiles = new Dictionary<(int, int, int), int>();
		for (var py = 0; py < _h; py++)
		{
			var y = _y0 + py + TileSet.Side / 2;
			var (ty, inY) = (Floor(y), TileNoise.Mod(y, TileSet.Side));
			for (var px = 0; px < _w; px++)
			{
				var at = py * _w + px;
				if (_layer[at] < 0) continue;
				if (edges.Face[at] != 0)
				{
					picture[at] = edges.Face[at];
					continue;
				}

				if (edges.Rim[at] != 0)
				{
					picture[at] = edges.Shadow[at] ? _set.Shade[edges.Rim[at]] : edges.Rim[at];
					continue;
				}

				var number = edges.Shallow[at] ? _set.Layers[_layer[at]].DeepOf : _layer[at];
				var layer = _set.Layers[number];
				var x = _x0 + px + TileSet.Side / 2;
				if (edges.Shore[at] is > 0 and var step && (layer.DeepOf < 0 ? layer : _set.Layers[layer.DeepOf]).Foam is { } foam
					&& foam.Height / layer.Frames is var rows && step <= rows
					&& foam.At(TileNoise.Mod(x + 2 * y, foam.Width), frame % layer.Frames * rows + step - 1) is > 0 and var spray)
				{
					picture[at] = spray;
					continue;
				}

				var tx = Floor(x);
				if (!tiles.TryGetValue((number, tx, ty), out var tile)) tiles[(number, tx, ty)] = tile = Pick(number, tx, ty);
				var art = tile < 0 ? layer.PatchTiles! : layer.Tiles;
				var column = (tile < 0 ? ~tile : tile) * TileSet.Side + TileNoise.Mod(x, TileSet.Side);
				picture[at] = art.At(column, (tile < 0 ? 0 : frame % layer.Frames * TileSet.Side) + inY);
				if (edges.Shadow[at]) picture[at] = _set.Shade[picture[at]];
			}
		}

		return picture;
	}

	private static int Floor(int pixels) => (int)Math.Floor((double)pixels / TileSet.Side);

	/// <summary>The tile a square of ground has: its place in the row, or that of a patch's tile, as its complement.</summary>
	private int Pick(int number, int tx, int ty)
	{
		var layer = _set.Layers[number];
		if (layer is { Patch: { } patch, PatchTiles: { } others }
			&& TileNoise.InPatch(_seed, tx, ty, patch.Size, patch.Chance, TileNoise.Patch + 1000 * (number + 1)))
			return ~(TileNoise.At(_seed, tx, ty, TileNoise.PatchTile) % (others.Width / TileSet.Side));
		var chance = TileNoise.At(_seed, tx, ty, TileNoise.Tile);
		if (layer.Weights.Length == 0) return chance % layer.Variants;
		chance %= layer.Weights.Sum();
		for (var i = 0; i < layer.Weights.Length; i++)
			if ((chance -= layer.Weights[i]) < 0) return i;
		return 0;
	}

	// ---- roads, paths and bridges

	/// <summary>The ways in and around the picture: how far each pixel near one is from its middle, and which it is.</summary>
	private sealed class Ways
	{
		private readonly TileDrawing _d;
		private readonly Dictionary<(int X, int Y), int> _drawn = [];
		private readonly float[]? _distance;
		private readonly short[] _way = [];
		private readonly byte[] _turned = [];

		public Ways(TileDrawing d)
		{
			_d = d;
			if (d._set.Ways.Count == 0) return;
			var (left, bottom, right, top) = d._lattice.Box(d._x0 - 2 * TileSet.Side, d._y0 - 2 * TileSet.Side, d._w + 4 * TileSet.Side, d._h + 4 * TileSet.Side);
			for (var y = bottom; y <= top; y++)
				for (var x = left; x <= right; x++)
					if (Which(x, y) is >= 0 and var way) _drawn[(x, y)] = way;
			if (_drawn.Count == 0) return;
			_distance = new float[d._w * d._h];
			_way = new short[_distance.Length];
			_turned = new byte[_distance.Length];
			Array.Fill(_distance, float.MaxValue);
			foreach (var ((x, y), way) in _drawn) Lay(x, y, way);
		}

		public bool At(int x, int y) => _drawn.ContainsKey((x, y)) || Which(x, y) >= 0;

		/// <summary>The way a place is drawn as: the one of its kind for the ground it crosses, else one for any; -1 when it is no way.</summary>
		private int Which(int x, int y)
		{
			var kind = _d._grid[x, y] - _d._set.Grounds.Count;
			if (kind < 0 || kind >= _d._set.WayKinds.Count) return -1;
			var under = _d.BaseLayer(x, y);
			var any = -1;
			foreach (var way in _d._set.WayKinds[kind])
			{
				if (_d._set.Ways[way].Over.Contains(under)) return way;
				if (any < 0 && _d._set.Ways[way].Over.Count == 0) any = way;
			}

			return any >= 0 ? any : _d._set.WayKinds[kind][0];
		}

		/// <summary>Whether a way at a place runs on to the one a step away.</summary>
		private bool Joins(int way, int x, int y)
		{
			var code = _d._grid[x, y];
			if (code < 0) return false;
			if (code < _d._set.Grounds.Count) return _d._set.Ways[way].Joins.Contains(code);
			return _d._set.WayKinds[code - _d._set.Grounds.Count].Any(other => _d._set.Ways[other].Spec.Types.Intersect(_d._set.Ways[way].Spec.Types).Any());
		}

		private void Lay(int x, int y, int way)
		{
			var (cx, cy) = _d._lattice.Centre(x, y);
			var joined = 0;
			for (var i = 0; i < _d._lattice.Around.Count; i++)
			{
				var (dx, dy) = _d._lattice.Around[i];
				if (!Joins(way, x + dx, y + dy)) continue;
				// Across a corner only where the two are not already joined around it.
				if (i >= _d._lattice.Sides && (Joins(way, x + dx, y) || Joins(way, x, y + dy))) continue;
				var (tx, ty) = _d._lattice.Centre(dx, dy);
				// Half way to another way, which comes the other half; nearly all the way into a place it leads to.
				var part = _d._grid[x + dx, y + dy] < _d._set.Grounds.Count ? 0.8f : 0.5f;
				Segment(cx, cy, tx, ty, part, way);
				joined++;
			}

			if (joined == 0) Segment(cx, cy, 1, 0, 0, way);
		}

		private void Segment(int cx, int cy, int dx, int dy, float part, int way)
		{
			var length = MathF.Sqrt(dx * dx + dy * dy);
			var (ux, uy) = (dx / length, dy / length);
			const int reach = TileSet.Side + 4;
			var (left, top) = (Math.Min(cx, cx + dx) - reach - _d._x0, Math.Min(cy, cy + dy) - reach - _d._y0);
			var (right, bottom) = (Math.Max(cx, cx + dx) + reach - _d._x0, Math.Max(cy, cy + dy) + reach - _d._y0);
			var tile = _d._set.Ways[way].Tile;
			// Measured the same way from both ends, so the two halves of a way line up.
			var (ax, ay) = ux > 0 || (ux == 0 && uy > 0) ? (ux, uy) : (-ux, -uy);
			for (var py = Math.Max(0, top); py < Math.Min(_d._h, bottom); py++)
			{
				for (var px = Math.Max(0, left); px < Math.Min(_d._w, right); px++)
				{
					var (x, y) = (_d._x0 + px + 0.5f, _d._y0 + py + 0.5f);
					var along = Math.Clamp((x - cx) * ux + (y - cy) * uy, 0, length * part);
					var (ox, oy) = (x - cx - along * ux, y - cy - along * uy);
					var distance = MathF.Sqrt(ox * ox + oy * oy);
					var at = py * _d._w + px;
					if (distance >= _distance![at]) continue;
					_distance[at] = distance;
					_way[at] = (short)way;
					if (!_d._set.Ways[way].Spec.Turn) continue;
					var across = (int)MathF.Floor((x - cx) * -ay + (y - cy) * ax) + TileSet.Side / 2;
					_turned[at] = tile.At(TileNoise.Mod((int)MathF.Floor(x * ax + y * ay), TileSet.Side), TileNoise.Mod(across, TileSet.Side));
				}
			}
		}

		public void Draw(byte[] ground)
		{
			if (_distance is null) return;
			var layers = _d._set.Layers;
			for (var at = 0; at < _distance.Length; at++)
			{
				var way = _d._set.Ways[_way[at]];
				var half = way.Spec.Width / 2f;
				if (_distance[at] > half + 1 || _d._layer[at] < 0) continue;
				var (px, py) = (at % _d._w, at / _d._w);
				var (x, y) = (_d._x0 + px, _d._y0 + py);
				var layer = layers[_d._layer[at]];
				// A trodden way's edge is as ragged as the ground it crosses; a laid one's, or a bridge's, is clean.
				var edge = half + (layer.Straight || way.Spec.Turn ? 0 : TileNoise.Ragged(_d._seed, x, y) * 1.6f);
				if (_distance[at] > edge)
				{
					// A bridge throws a shadow on the water below it.
					if (layer.Liquid && py > 1 && (Inside(at - _d._w) || Inside(at - 2 * _d._w))) ground[at] = _d._set.Shade[ground[at]];
					continue;
				}

				ground[at] = way.Rim is { } rim && _distance[at] > edge - 1 && rim.At(TileNoise.Mod(x + y, rim.Width), 0) is > 0 and var side
					? side
					: way.Spec.Turn ? _turned[at]
					: way.Tile.At(TileNoise.Mod(x + TileSet.Side / 2, TileSet.Side), TileNoise.Mod(y + TileSet.Side / 2, TileSet.Side));
			}

			bool Inside(int at) => _distance[at] <= _d._set.Ways[_way[at]].Spec.Width / 2f;
		}
	}

	// ---- what stands on the ground

	/// <summary>A picture standing on a place, its bottom middle at X, Y.</summary>
	private readonly record struct Thing(TileSet.Cover Cover, int Variant, int X, int Y, int Phase);

	/// <summary>Everything standing in or near the picture, furthest back first.</summary>
	private List<Thing> Standing(Ways ways)
	{
		var things = new List<Thing>();
		if (_set.Grounds.All(ground => ground.Cover.Count == 0)) return things;
		var (left, bottom, right, top) = _lattice.Box(_left - _set.Reach, _top - _set.Reach, _width + 2 * _set.Reach, _height + 2 * _set.Reach);
		for (var y = top; y >= bottom; y--)
			for (var x = left; x <= right; x++) Stand(things, ways, x, y);
		things.Sort((a, b) => (a.Y, a.X, a.Cover.Width).CompareTo((b.Y, b.X, b.Cover.Width)));
		return things;
	}

	private void Stand(List<Thing> things, Ways ways, int x, int y)
	{
		var code = _grid[x, y];
		if (code < 0 || code >= _set.Grounds.Count || ways.At(x, y)) return;
		var cover = _set.Grounds[code].Cover;
		var (cx, cy) = _lattice.Centre(x, y);
		for (var i = 0; i < cover.Count; i++)
		{
			if (cover[i].Spec.Group)
			{
				if (GroupOf(cover[i], i, code, x, y) is not var (gx, gy)) continue;
				if ((gx, gy) == (x, y))
				{
					var (bx, by) = GroupBase(cx, cy);
					Add(cover[i], i, x, y, bx, by);
				}

				// The gap between two groups side by side takes one of the pictures that stand alone.
				if (!_lattice.Hex && (gx, gy) == (x, y) && GroupOf(cover[i], i, code, x + 2, y) == (x + 2, y)
					&& cover.Skip(i + 1).Select((other, at) => (other, at: at + i + 1)).FirstOrDefault(entry => entry.other.Spec.Between) is ({ } gap, var number))
					Add(gap, number, x, y, cx + 24, cy - 8);
				return;
			}

			if (!Stands(cover[i], i, x, y)) continue;
			Add(cover[i], i, x, y, cx, cy + 7);
			if (!_lattice.Hex && cover[i].Spec.Between && Same(x + 1, y) && Same(x, y - 1) && Same(x + 1, y - 1)) Add(cover[i], i, x + 7919, y, cx + 8, cy + 15);
			return;
		}

		bool Same(int ox, int oy) => _grid[ox, oy] == code;

		void Add(TileSet.Cover what, int number, int ox, int oy, int bx, int by) =>
			things.Add(new(what, TileNoise.At(_seed, ox, oy, TileNoise.Variant + 100 * number) % what.Spec.Variants, bx, by,
				// Neighbours move one after another, as wind goes through them.
				TileNoise.Mod(x + TileNoise.At(_seed, ox, oy, TileNoise.Phase) % 2, 4)));
	}

	private static readonly (int X, int Y)[] HexGroup = [(0, 0), (1, 0), (0, 1)], SquareGroup = [(0, 0), (1, 0), (0, 1), (1, 1)];

	private bool Stands(TileSet.Cover cover, int number, int x, int y) =>
		cover.Spec.Chance >= 1 || TileNoise.Share(_seed, x, y, TileNoise.Cover + number) < cover.Spec.Chance;

	/// <summary>
	/// The first place of the group a place is in, when the picture stands on that group: all of it is this ground, and its
	/// chance came up. Groups are fixed on the map, so every place agrees which it is in.
	/// </summary>
	private (int X, int Y)? GroupOf(TileSet.Cover cover, int number, int code, int x, int y)
	{
		(int X, int Y) first;
		if (_lattice.Hex)
		{
			first = TileNoise.Mod(x - y, 3) switch
			{
				0 => (x, y),
				1 => (x - 1, y),
				_ => (x, y - 1),
			};
		}
		else
		{
			// Two rows at a time, some pairs of rows set over by one, so groups do not line up in columns.
			var bottom = (int)Math.Floor(y / 2.0) * 2;
			var over = TileNoise.At(_seed, 0, bottom, TileNoise.Rows) & 1;
			first = ((int)Math.Floor((x + over) / 2.0) * 2 - over, bottom);
		}

		foreach (var (dx, dy) in _lattice.Hex ? HexGroup : SquareGroup)
			if (_grid[first.X + dx, first.Y + dy] != code) return null;
		return Stands(cover, number, first.X, first.Y) ? first : null;
	}

	/// <summary>Where a group's picture stands: under the middle of its places.</summary>
	private (int X, int Y) GroupBase(int cx, int cy) => _lattice.Hex
		? (cx + _lattice.Ax / 2, cy + (_lattice.Ay + _lattice.By) / 3 + 11)
		: (cx + 8, cy + 7);

	private void Stand(List<Thing> standing, byte[] picture, int frame)
	{
		foreach (var thing in standing)
		{
			if (thing.Cover.Spec.Shadow is not (> 0 and var reach)) continue;
			for (var dy = -2; dy <= 2; dy++)
			{
				for (var dx = -reach; dx <= reach; dx++)
				{
					var (u, v) = (dx / (reach + 0.5), dy / 2.6);
					if (u * u + v * v >= 1) continue;
					var (x, y) = (thing.X + 2 + dx - _left, thing.Y - 1 + dy - _top);
					if ((uint)x < (uint)_width && (uint)y < (uint)_height) picture[y * _width + x] = _set.Shade[picture[y * _width + x]];
				}
			}
		}

		foreach (var thing in standing)
		{
			var cover = thing.Cover;
			var (left, top) = (thing.X - cover.Width / 2 - _left, thing.Y - cover.Height - _top);
			var (atX, atY) = (thing.Variant * cover.Width, (frame + thing.Phase) % cover.Spec.Frames * cover.Height);
			for (var y = Math.Max(0, -top); y < Math.Min(cover.Height, _height - top); y++)
			{
				for (var x = Math.Max(0, -left); x < Math.Min(cover.Width, _width - left); x++)
				{
					if (cover.Picture.At(atX + x, atY + y) is > 0 and var number) picture[(top + y) * _width + left + x] = number;
				}
			}
		}
	}

	/// <summary>How much lamp light reaches each pixel, from 0 to 4, in speckled steps.</summary>
	private void Light(List<Thing> standing, byte[] light)
	{
		foreach (var thing in standing)
		{
			foreach (var lamp in thing.Cover.Spec.Light)
			{
				var (cx, cy) = (thing.X + lamp.X - _left, thing.Y + lamp.Y - _top);
				for (var y = Math.Max(0, cy - lamp.Reach); y < Math.Min(_height, cy + lamp.Reach); y++)
				{
					for (var x = Math.Max(0, cx - lamp.Reach); x < Math.Min(_width, cx + lamp.Reach); x++)
					{
						var (dx, dy) = (x - cx, (y - cy) * 1.25);
						var near = 1 - Math.Sqrt(dx * dx + dy * dy) / lamp.Reach;
						if (near <= 0) continue;
						var step = (byte)Math.Clamp(near * 4 + Dither[((_top + y) & 3) * 4 + ((_left + x) & 3)] / 16.0, 0, 4);
						if (step > light[y * _width + x]) light[y * _width + x] = step;
					}
				}
			}
		}
	}
}
