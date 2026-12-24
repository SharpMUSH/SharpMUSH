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
		var frames = new byte[_set.Frames][];
		var ways = new Ways(this);
		var standing = Standing(ways);
		var light = new byte[_width * _height];
		Light(standing, light);
		var edges = new Edges(this);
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
			var picture = new byte[_width * _height];
			for (var y = 0; y < _height; y++) Array.Copy(ground, (y + _pad) * _w + _pad, picture, y * _width, _width);
			Shadows(standing, picture);
			if (!apart) Stand(standing, picture, frame);
			frames[frame] = picture;
		}

		return Sheet(frames, light, _width, _height);
	}

	/// <summary>Frames of palette numbers, and the light they share, as one picture.</summary>
	private static TilePicture Sheet(byte[][] frames, byte[] light, int width, int height)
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
					sheet.Pixels[at] = frames[frame][y * width + x];
					sheet.Pixels[at + 1] = light[y * width + x];
					sheet.Pixels[at + 3] = 255;
				}
			}
		}

		return sheet;
	}

	// ---- where the grounds meet

	/// <summary>Works out which layer each pixel shows.</summary>
	private void Settle()
	{
		var straight = _set.Layers.Select(layer => layer.Straight).ToArray();
		Span<int> kinds = stackalloc int[_corners];
		Span<float> shares = stackalloc float[_corners];
		for (var py = 0; py < _h; py++)
		{
			for (var px = 0; px < _w; px++)
			{
				var (fu, fv) = Shares(px, py, kinds, shares);
				var lowest = kinds[0];
				var same = true;
				for (var k = 1; k < kinds.Length; k++)
				{
					same &= kinds[k] == lowest;
					lowest = Math.Min(lowest, kinds[k]);
				}

				_layer[py * _w + px] = (short)(same ? lowest : Between(kinds, shares, lowest, fu, fv, px, py, straight));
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
		var ragged = built ? 0 : Ragged(_x0 + px, _y0 + py);
		// Water strays so little that past the end of the map it would leave single pixels.
		var liquid = lowest < 0 ? 0 : LiquidStray;
		var shown = lowest;
		while (true)
		{
			var next = int.MaxValue;
			foreach (var kind in kinds)
				if (kind > lowest && kind < next) next = kind;
			if (next == int.MaxValue) return shown;
			lowest = next;
			if (Takes(kinds, shares, next, nearest, fu, fv, ragged * (_set.Layers[next].Liquid ? liquid : LandStray), straight)) shown = next;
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

		/// <summary>A pixel in the shadow of straight ground above it.</summary>
		public readonly bool[] Shadow;

		public Edges(PixelDrawing d)
		{
			var (w, h, layers) = (d._w, d._h, d._set.Layers);
			var count = w * h;
			(Face, Shore, Rim, Shallow, Shadow) = (new int[count], new byte[count], new int[count], new bool[count], new bool[count]);
			var depth = new byte[count];
			var shaded = new bool[count];
			var deepest = layers.Where(layer => layer.Foam is not null).Select(layer => layer.Foam!.Height / layer.Frames).DefaultIfEmpty(0).Max();
			var rims = layers.Select(layer => Math.Max(layer.Rim?.Height ?? 0, layer.RimShade?.Height ?? 0)).DefaultIfEmpty(0).Max();
			bool Wet(int at) => d._layer[at] >= 0 && layers[d._layer[at]].Liquid;

			for (var y = d._side; y < h; y++)
			{
				for (var x = 0; x < w; x++)
				{
					var at = y * w + x;
					var layer = d._layer[at];
					if (layer < 0) continue;
					var wet = layers[layer].Liquid;
					for (var down = 1; down <= d._side; down++)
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
			var y = _y0 + py + _side / 2;
			var (ty, inY) = (Floor(y), TileNoise.Mod(y, _side));
			for (var px = 0; px < _w; px++)
			{
				var at = py * _w + px;
				if (_layer[at] < 0) continue;
				if (edges.Face[at] != 0)
				{
					picture[at] = (byte)edges.Face[at];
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
				if (!tiles.TryGetValue((number, tx, ty), out var tile)) tiles[(number, tx, ty)] = tile = Pick(number, tx, ty);
				var art = tile < 0 ? layer.PatchTiles! : layer.Tiles;
				var (at0, inX) = (tile < 0 ? ~tile : tile, TileNoise.Mod(x, _side));
				picture[at] = (byte)(tile < 0 ? Texel(art, at0, inX, inY) : Texel(art, at0, inX, inY, frame, layer.Frames));
				if (edges.Shadow[at]) picture[at] = _set.Shade[picture[at]];
			}
		}

		return picture;
	}

	// ---- roads, paths and bridges

	private void Draw(Ways ways, byte[] ground)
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

			ground[at] = (byte)(way.Rim is { } rim && distance[at] > edge - 1 && rim.At(TileNoise.Mod(x + y, rim.Width), 0) is > 0 and var side
				? side
				: way.Spec.Turn ? Turned(way, at)
				: way.Tile.At(TileNoise.Mod(x + _side / 2, _side), TileNoise.Mod(y + _side / 2, _side)));
		}

		int Turned(TileSet.Way way, int at) => way.Tile.At(TileNoise.Mod((int)MathF.Floor(ways.Turned[at].Along), _side), TileNoise.Mod((int)MathF.Floor(ways.Turned[at].Across), _side));
		bool Inside(int at) => distance[at] <= _set.Ways[ways.Way[at]].Spec.Width / 2f;
	}

	// ---- what stands on the ground

	private void Shadows(List<Thing> standing, byte[] picture)
	{
		var deep = Scaled(2);
		foreach (var thing in standing)
		{
			if (thing.Cover.Spec.Shadow is not (> 0 and var reach)) continue;
			for (var dy = -deep; dy <= deep; dy++)
			{
				for (var dx = -reach; dx <= reach; dx++)
				{
					var (u, v) = (dx / (reach + 0.5), dy / (deep + 0.6));
					if (u * u + v * v >= 1) continue;
					var (x, y) = (thing.X + Scaled(2) + dx - _left, thing.Y - 1 + dy - _top);
					if ((uint)x < (uint)_width && (uint)y < (uint)_height) picture[y * _width + x] = _set.Shade[picture[y * _width + x]];
				}
			}
		}
	}

	private void Stand(List<Thing> standing, byte[] picture, int frame)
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
					if (cover.Picture.At(atX + x, atY + y) is > 0 and var number) picture[(top + y) * _width + left + x] = (byte)number;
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
