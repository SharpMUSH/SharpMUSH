namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Paints a map in palette numbers, each pixel one flat colour. The highest ground with half the share of a pixel has it,
/// give or take some noise; banks, foam, rims and shadows follow the line that makes. Ways, and pictures standing on
/// places, go on top.
/// </summary>
internal sealed class PixelDrawing(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	: TileDrawing(set, lattice, grid, seed, left, top, width, height)
{
	private protected override TilePicture Run(bool apart)
	{
		Settle();
		var ways = new Ways(this);
		Raise(ways);
		var frames = new ushort[_set.Frames][];
		var standing = Standing(ways);
		var scattered = Scattered(ways);
		var light = new byte[_width * _height];
		Light(standing, light);
		var shaded = Shaded(standing, apart);
		var edges = new Edges(this);
		var bridges = Bridges();
		var moves = Moves(apart ? [] : standing);
		for (var frame = 0; frame < frames.Length; frame++)
		{
			if (frame > 0 && !moves)
			{
				frames[frame] = frames[0];
				continue;
			}

			var ground = Ground(frame, edges);
			Draw(ways, ground);
			var picture = new ushort[_width * _height];
			for (var y = 0; y < _height; y++) Array.Copy(ground, (y + _pad) * _w + _pad, picture, y * _width, _width);
			Lay(scattered, picture);
			for (var at = 0; at < picture.Length; at++)
				if (shaded[at] * 16 > Dither[((_top + at / _width) & 3) * 4 + ((_left + at % _width) & 3)]) picture[at] = _set.Shade[picture[at]];
			for (var at = 0; at < bridges.Length; at++) if (bridges[at] != 0) picture[at] = (ushort)bridges[at];
			if (!apart) Stand(standing, picture, frame);
			frames[frame] = picture;
		}

		return Sheet(frames, light, _width, _height);
	}

	/// <summary>Frames of palette numbers, and the light they share, as one picture.</summary>
	private static TilePicture Sheet(ushort[][] frames, byte[] light, int width, int height)
	{
		var across = Math.Min(2, frames.Length);
		var sheet = new TilePicture(width * across, height * ((frames.Length + across - 1) / across), new byte[width * height * frames.Length * 4]);
		for (var frame = 0; frame < frames.Length; frame++)
		{
			for (var y = 0; y < height; y++)
			{
				var at = ((frame / across * height + y) * sheet.Width + frame % across * width) * 4;
				for (var x = 0; x < width; x++, at += 4)
				{
					var number = frames[frame][y * width + x];
					sheet.Pixels[at] = (byte)number;
					sheet.Pixels[at + 1] = light[y * width + x];
					sheet.Pixels[at + 2] = (byte)(number >> 8);
					sheet.Pixels[at + 3] = 255;
				}
			}
		}

		return sheet;
	}

	// ---- where the grounds meet

	/// <summary>Works out which layer each pixel shows.</summary>
	private protected override void Settle()
	{
		var straight = _set.Layers.Select(layer => layer.Straight).ToArray();
		Span<int> kinds = stackalloc int[_corners];
		Span<int> merged = stackalloc int[_corners];
		Span<float> shares = stackalloc float[_corners];
		for (var py = 0; py < _h; py++)
		{
			for (var px = 0; px < _w; px++)
			{
				var (fu, fv) = Edge(px, py, kinds, shares);
				if (_tall is not null) _tall[py * _w + px] = _level;
				var lowest = kinds[0];
				var same = true;
				for (var k = 1; k < kinds.Length; k++)
				{
					same &= kinds[k] == lowest;
					lowest = Math.Min(lowest, kinds[k]);
				}

				if (same)
				{
					_layer[py * _w + px] = (short)lowest;
					continue;
				}

				// Beside straight ground an edge runs straight too, so the two meet.
				var built = false;
				foreach (var kind in kinds) built |= kind >= 0 && straight[kind];
				var joined = Merge(kinds, merged);
				if (joined) lowest = Math.Min(Math.Min(merged[0], merged[1]), Math.Min(merged[2], merged[^1]));
				var ragged = built ? 0 : Ragged(_x0 + px, _y0 + py);
				var shown = Between(merged, shares, lowest, fu, fv, ragged, straight);
				var laid = Laid(merged);
				if (shown >= laid && joined) shown = Nearest(shown, kinds, merged, shares);
				else if (shown < laid && laid < int.MaxValue && Bared(laid, merged, shares)) shown = Between(merged, shares, lowest, fu, fv, ragged, straight);
				_layer[py * _w + px] = (short)shown;
			}
		}
	}

	/// <summary>The layer at a pixel between places that differ: each above the lowest, in turn, takes it when enough of the share is its or higher.</summary>
	private int Between(ReadOnlySpan<int> kinds, ReadOnlySpan<float> shares, int lowest, float fu, float fv, float ragged, bool[] straight)
	{
		var nearest = 0;
		for (var k = 0; k < kinds.Length; k++)
			if (shares[k] > shares[nearest]) nearest = k;

		var shown = lowest;
		while (true)
		{
			var next = int.MaxValue;
			foreach (var kind in kinds)
				if (kind > lowest && kind < next) next = kind;
			if (next == int.MaxValue) return shown;
			lowest = next;
			if (Takes(kinds, shares, next, nearest, fu, fv, ragged * (_set.Layers[next].Liquid ? LiquidStray : LandStray), straight)) shown = next;
		}
	}

	private bool Takes(ReadOnlySpan<int> kinds, ReadOnlySpan<float> shares, int layer, int nearest, float fu, float fv, float stray, bool[] straight)
	{
		var (count, share) = From(layer, kinds, shares);
		if (straight[layer])
		{
			// Straight ground fills its places to their sides, with a lone corner taken off.
			return kinds[nearest] == layer && (_lattice.Hex || count != 1 || Math.Abs(fu - 0.5f) + Math.Abs(fv - 0.5f) >= 0.2f);
		}

		return share - 0.5f + stray > 0;
	}

	// ---- the ground

	/// <summary>
	/// The lines the grounds meet along, which every frame shares: banks and cliffs as palette numbers, how far each
	/// liquid pixel is from land, and how far in from its edge each land pixel is.
	/// </summary>
	private sealed class Edges
	{
		/// <summary>A bank or cliff's palette number; 0 where there is none.</summary>
		public readonly int[] Face;

		/// <summary>Steps from land, on liquid, up to the deepest foam; 0 for further.</summary>
		public readonly byte[] Shore;

		/// <summary>The rim's palette number; 0 where there is none.</summary>
		public readonly int[] Rim;

		/// <summary>A deep pixel that shows the shallow tile, so the two blend.</summary>
		public readonly bool[] Shallow;

		/// <summary>The palette number of what lies over the tiles; 0 where nothing does. Empty when nothing lies anywhere.</summary>
		public readonly int[] Over;

		/// <summary>A pixel in the shadow of straight ground above it.</summary>
		public readonly bool[] Shadow;

		public Edges(PixelDrawing d)
		{
			var (w, h, layers) = (d._w, d._h, d._set.Layers);
			var count = w * h;
			Over = d.Overlays();
			(Face, Shore, Rim, Shallow, Shadow) = (new int[count], new byte[count], new int[count], new bool[count], new bool[count]);
			var depth = new byte[count];
			// The strip each pixel's rim comes from, and the column of it for a strip of one meeting; -1 for an ordinary rim.
			var strips = new TileSet.Art?[count];
			var columns = new int[count];
			var deepest = layers.Where(layer => layer.Foam is not null).Select(layer => layer.Foam!.Height / layer.Frames).DefaultIfEmpty(0).Max();
			var rims = layers.SelectMany(layer => (int[])[layer.Rim?.Height ?? 0, layer.RimShade?.Height ?? 0, .. layer.Edges.Values.Select(edge => Math.Max(edge.Rim.Height, edge.Shade.Height))]).DefaultIfEmpty(0).Max();
			bool[] rimmed = [.. layers.Select(layer => layer.Rim is not null || layer.Edges.Count > 0)];
			bool Wet(int at) => d._layer[at] >= 0 && layers[d._layer[at]].Liquid;

			for (var y = d._side; y < h; y++)
			{
				for (var x = 0; x < w; x++)
				{
					var at = y * w + x;
					var layer = d._layer[at];
					if (layer < 0 && !d._grid.Open) continue;
					if (d._cliff.Length > 0 && d._cliff[at] != 0)
					{
						Face[at] = d._cliff[at];
						continue;
					}

					var wet = layer >= 0 && layers[layer].Liquid;
					for (var down = 1; down <= d._side; down++)
					{
						var above = d._layer[at - down * w];
						if (above <= layer || layers[above].Liquid) continue;
						if (d._set.Joined(layer, above) || !d.Level(at, at - down * w)) break;
						var strip = wet ? layers[above].Bank ?? layers[above].Cliff : layers[above].Cliff;
						if (strip is not null && down <= strip.Height)
							Face[at] = strip.At(TileNoise.Mod(d._x0 + x, strip.Width), down - 1);
						break;
					}

					Shadow[at] = !wet && Face[at] == 0 && d._layer[at - w] > layer && layers[d._layer[at - w]].Straight && !d._set.Joined(layer, d._layer[at - w]) && d.Level(at, at - w);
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

					if (!rimmed[layer]) continue;
					_ = Meets(at - 1, false, true) || Meets(at - w, false, false) || Meets(at + 1, true, true) || Meets(at + w, true, false);

					bool Meets(int other, bool shaded, bool upright)
					{
						if (d._layer[other] == layer || (d._layer[other] < 0 ? d._grid.Open ? d._set.RimOf(layer) : null : d._set.RimOf(layer, d._layer[other])) is not { } edge) return false;
						(depth[at], strips[at]) = (1, shaded ? edge.Shade : edge.Rim);
						columns[at] = strips[at] == layers[layer].Rim || strips[at] == layers[layer].RimShade ? -1 : upright ? 1 : 0;
						return true;
					}
				}
			}

			for (var step = 2; step <= rims; step++)
			{
				for (var y = 1; y < h - 1; y++)
				{
					for (var x = 1; x < w - 1; x++)
					{
						var at = y * w + x;
						if (depth[at] != 0 || d._layer[at] < 0 || !rimmed[d._layer[at]]) continue;
						foreach (var other in (ReadOnlySpan<int>)[at - 1, at - w, at + 1, at + w])
						{
							if (depth[other] != step - 1 || d._layer[other] != d._layer[at]) continue;
							(depth[at], strips[at], columns[at]) = ((byte)step, strips[other], columns[other]);
							break;
						}
					}
				}
			}

			for (var at = 0; at < count; at++)
			{
				if (depth[at] == 0) continue;
				if (strips[at] is not { } strip || depth[at] > strip.Height) continue;
				var (x, y) = (d._x0 + at % w, d._y0 + at / w);
				Rim[at] = strip.At(TileNoise.Mod(columns[at] < 0 ? x + 3 * y : d.Along(columns[at], 1 - columns[at], x, y), strip.Width), depth[at] - 1);
			}
		}
	}

	/// <summary>What lies over the tiles of each pixel, as palette numbers. The edge of a place it covers is speckled.</summary>
	private int[] Overlays()
	{
		if (!Array.Exists(_layer, layer => layer >= 0 && _set.Layers[layer].Overlays.Count > 0)) return [];
		var over = new int[_layer.Length];
		var away = FromEdge();
		var tiles = new Dictionary<(int, int, int), int>();
		for (var at = 0; at < over.Length; at++)
		{
			if (_layer[at] < 0 || _set.Layers[_layer[at]].Overlays is not { Count: > 0 } overlays) continue;
			var (number, x, y) = (_layer[at], _x0 + at % _w + _side / 2, _y0 + at / _w + _side / 2);
			var (tx, ty) = (Floor(x), Floor(y));
			if (!tiles.TryGetValue((number, tx, ty), out var tile)) tiles[(number, tx, ty)] = tile = Pick(number, tx, ty);
			var speckle = (Dither[(y & 3) * 4 + (x & 3)] - 7.5f) / 16 * SpeckleBand;
			for (var i = overlays.Count - 1; i >= 0 && over[at] == 0; i--)
			{
				var drawn = Texel(overlays[i].Tiles, tile, TileNoise.Mod(x, _side), TileNoise.Mod(y, _side));
				if (drawn != 0 && Covered(number, i, x, y, away.Length == 0 ? 0 : away[at]) > speckle) over[at] = drawn;
			}
		}

		return over;
	}

	/// <summary>How wide the speckled edge of an overlay is, in noise.</summary>
	private const float SpeckleBand = 0.06f;

	private ushort[] Ground(int frame, Edges edges)
	{
		var picture = new ushort[_w * _h];
		var tiles = new Dictionary<(int, int, int), int>();
		for (var py = 0; py < _h; py++)
		{
			var y = _y0 + py + _side / 2;
			var (ty, inY) = (Floor(y), TileNoise.Mod(y, _side));
			for (var px = 0; px < _w; px++)
			{
				var at = py * _w + px;
				if (_layer[at] < 0 && edges.Face[at] == 0) continue;
				if (edges.Face[at] != 0)
				{
					picture[at] = (byte)(Fall(at, frame) is not 0 and var water ? water : edges.Face[at]);
					continue;
				}

				if (edges.Rim[at] != 0)
				{
					picture[at] = edges.Shadow[at] ? _set.Shade[edges.Rim[at]] : (byte)edges.Rim[at];
					continue;
				}

				var number = edges.Shallow[at] ? _set.Layers[_layer[at]].DeepOf : _layer[at];
				var layer = _set.Layers[number];
				var x = _x0 + px + _side / 2;
				if (edges.Shore[at] is > 0 and var step && (layer.DeepOf < 0 ? layer : _set.Layers[layer.DeepOf]).Foam is { } foam
					&& foam.Height / layer.Frames is var rows && step <= rows
					&& foam.At(TileNoise.Mod(x + 2 * y, foam.Width), frame % layer.Frames * rows + step - 1) is > 0 and var spray)
				{
					picture[at] = (byte)spray;
					continue;
				}

				var tx = Floor(x);
				var (patched, inX) = (Patched(number, x, y), TileNoise.Mod(x, _side));
				var key = (patched ? ~number : number, tx, ty);
				if (!tiles.TryGetValue(key, out var tile)) tiles[key] = tile = patched ? Patch(number, tx, ty) : Pick(number, tx, ty);
				picture[at] = (byte)(patched ? Texel(layer.PatchTiles!, tile, inX, inY) : Texel(layer.Tiles, tile, inX, inY, frame, layer.Frames));
				if (edges.Over.Length > 0 && edges.Over[at] is > 0 and var over) picture[at] = (byte)over;
				if (edges.Shadow[at]) picture[at] = _set.Shade[picture[at]];
			}
		}

		return picture;
	}

	/// <summary>How far to either side of a patch's edge its dots go, in noise.</summary>
	private const float PatchDots = 0.012f;

	/// <summary>Whether a pixel is in a patch of its ground. A patch ends in a ragged line, a few dots of it beyond.</summary>
	private bool Patched(int number, int x, int y)
	{
		if (InPatch(number, x, y) is not { } depth || depth <= -PatchDots) return false;
		return depth >= PatchDots || (depth + PatchDots) / (2 * PatchDots) * 16 > Dither[(y & 3) * 4 + (x & 3)] + 0.5f;
	}

	// ---- roads, paths and bridges

	private void Draw(Ways ways, ushort[] ground)
	{
		if (ways.Distance is not { } distance) return;
		var layers = _set.Layers;
		for (var at = 0; at < distance.Length; at++)
		{
			var way = _set.Ways[ways.Way[at]];
			var half = way.Spec.Width / 2f;
			if (distance[at] > half + 1 || _layer[at] < 0) continue;
			var (px, py) = (at % _w, at / _w);
			var (x, y) = (_x0 + px, _y0 + py);
			var layer = layers[_layer[at]];
			// A trodden way's edge is as ragged as the ground it crosses; a laid one's, or a bridge's, is clean.
			var edge = half + (layer.Straight || way.Spec.Turn ? 0 : Ragged(x, y) * Scaled(16) / 10f);
			if (distance[at] > edge)
			{
				// A bridge throws a shadow on the water below it.
				if (layer.Liquid && py > 1 && (Inside(at - _w) || Inside(at - 2 * _w))) ground[at] = _set.Shade[ground[at]];
				continue;
			}

			ground[at] = (byte)(ways.Rim(at, edge - distance[at], _layer[at]) is ({ } rim, var row, var column) && row < rim.Height && rim.At(TileNoise.Mod(column, rim.Width), (int)row) is > 0 and var side
				? side
				: way.Spec.Turn ? Turned(way, at)
				: way.Tile.At(TileNoise.Mod(x + _side / 2, _side), TileNoise.Mod(y + _side / 2, _side)));
		}

		int Turned(TileSet.Way way, int at) => way.Tile.At(TileNoise.Mod((int)MathF.Floor(ways.Turned[at].Along), _side), TileNoise.Mod((int)MathF.Floor(ways.Turned[at].Across), _side));
		bool Inside(int at) => distance[at] <= _set.Ways[ways.Way[at]].Spec.Width / 2f;
	}

	// ---- what stands on the ground

	private void Lay(List<Small> scattered, ushort[] picture)
	{
		foreach (var (scatter, variant, footX, footY) in scattered)
		{
			var (left, top) = (footX - scatter.Width / 2 - _left, footY - scatter.Height - _top);
			for (var y = Math.Max(0, -top); y < Math.Min(scatter.Height, _height - top); y++)
				for (var x = Math.Max(0, -left); x < Math.Min(scatter.Width, _width - left); x++)
					if (scatter.Picture.At(variant * scatter.Width + x, y) is > 0 and var number) picture[(top + y) * _width + left + x] = (ushort)number;
		}
	}

	private void Stand(List<Thing> standing, ushort[] picture, int frame)
	{
		foreach (var thing in standing)
		{
			var cover = thing.Cover;
			var (left, top) = (thing.X - cover.Width / 2 - _left, thing.Y - cover.Height - _top);
			var (atX, atY) = (thing.Variant * cover.Width, (frame + thing.Phase) % cover.Spec.Frames * cover.Height);
			for (var y = Math.Max(0, -top); y < Math.Min(cover.Height, _height - top); y++)
			{
				for (var x = Math.Max(0, -left); x < Math.Min(cover.Width, _width - left); x++)
				{
					if (cover.Picture.At(atX + x, atY + y) is > 0 and var number) picture[(top + y) * _width + left + x] = (ushort)number;
				}
			}
		}
	}

	/// <summary>How much lamp light reaches each pixel, from 0 to 4, in speckled steps.</summary>
	private void Light(List<Thing> standing, byte[] light)
	{
		foreach (var thing in standing)
		{
			foreach (var lamp in thing.Cover.Spec.Painted)
			{
				var (cx, cy) = (thing.X + lamp.X - _left, thing.Y + lamp.Y - _top);
				for (var y = Math.Max(0, cy - lamp.Reach); y < Math.Min(_height, cy + lamp.Reach); y++)
				{
					for (var x = Math.Max(0, cx - lamp.Reach); x < Math.Min(_width, cx + lamp.Reach); x++)
					{
						var step = Shine(lamp.Reach, x - cx, y - cy, _left + x, _top + y);
						if (step > light[y * _width + x]) light[y * _width + x] = step;
					}
				}
			}
		}
	}
}
