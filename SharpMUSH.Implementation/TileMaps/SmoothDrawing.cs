using System.Numerics;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Paints a map in full colour. Where two grounds meet, the higher blends into the lower over a band as wide as the set
/// asks for, following the light and dark of its own picture; banks, foam, rims and ways have soft edges.
/// </summary>
internal sealed class SmoothDrawing(TileSet set, TileLattice lattice, TileGrid grid, int seed, int left, int top, int width, int height)
	: TileDrawing(set, lattice, grid, seed, left, top, width, height)
{
	/// <summary>The alpha of a pixel no lamp reaches, and how much less it is where one shines in full. What is left is never close to none.</summary>
	public const int Unlit = 255, LightSteps = 100;

	/// <summary>Half the band a sharp edge is smoothed over, in pixels.</summary>
	private const float Sharp = 0.7f;

	private static readonly Vector3 Shade = new(0.10f, 0.11f, 0.16f);

	/// <summary>How far inside the line of its layer each pixel is, in tiles; 1 where no other is near.</summary>
	private float[] _inside = [];

	/// <summary>How far each pixel is from the line of the next layer above its own, in tiles; 1 where none is near.</summary>
	private float[] _outside = [];

	/// <summary>How far each pixel is from the edge that overlays lie along (<see cref="TileDrawing.FromEdge"/>).</summary>
	private float[] _away = [];

	/// <summary>The bank or cliff over each pixel, and how much of it shows.</summary>
	private Vector4[] _faces = [];

	private protected override TilePicture Run(bool apart)
	{
		Settle();
		var ways = new Ways(this);
		Raise(ways);
		_away = FromEdge();
		Face();
		var standing = Standing(ways);
		var scattered = Scattered(ways);
		var light = Light(standing);
		var shadows = Shadows(standing, apart);
		var frames = new Vector4[Moves(apart ? [] : standing) ? _set.Frames : 1][];
		var moving = new bool[_width * _height];
		var ground = new Vector4[0];
		var bridges = Bridges();
		for (var frame = 0; frame < frames.Length; frame++)
		{
			ground = Ground(frame, ways, moving, ground);
			var picture = frames[frame] = [.. ground];
			Lay(scattered, picture);
			for (var at = 0; at < picture.Length; at++)
				if (shadows[at] > 0) picture[at] = Over(picture[at], new(Shade, shadows[at]));
			for (var at = 0; at < bridges.Length; at++) if (bridges[at] != 0) picture[at] = Colour(bridges[at]);
			if (!apart) Stand(standing, picture, frame);
		}

		return Sheet(frames, light);
	}

	private TilePicture Sheet(Vector4[][] frames, float[] light)
	{
		var across = Across(frames.Length);
		var sheet = new TilePicture(_width * across, _height * ((frames.Length + across - 1) / across), new byte[_width * _height * frames.Length * 4]);
		for (var frame = 0; frame < frames.Length; frame++)
		{
			for (var i = 0; i < _width * _height; i++)
			{
				var pixel = frames[frame][i];
				if (pixel.W < 0.5f) continue;
				var at = ((frame / across * _height + i / _width) * sheet.Width + frame % across * _width + i % _width) * 4;
				for (var channel = 0; channel < 3; channel++) sheet.Pixels[at + channel] = (byte)Math.Clamp(pixel[channel] * 255 + 0.5f, 0, 255);
				sheet.Pixels[at + 3] = (byte)(Unlit - (int)(light[i] * LightSteps + 0.5f));
			}
		}

		return sheet;
	}

	// ---- where the grounds meet

	/// <summary>
	/// The layers that reach a pixel, lowest first, and how far inside its line each but the first is, in tiles. Gives how many there are.
	/// Of layers that join, only the one of the nearest place is among them.
	/// </summary>
	private int Meet(int px, int py, Span<int> layers, Span<float> inside)
	{
		Span<int> around = stackalloc int[_corners];
		Span<int> kinds = stackalloc int[_corners];
		Span<float> shares = stackalloc float[_corners];
		Edge(px, py, around, shares);
		var joined = Merge(around, kinds);
		var count = 0;
		var straight = false;
		foreach (var kind in around) straight |= kind >= 0 && _set.Layers[kind].Straight;
		foreach (var kind in kinds)
		{
			var at = 0;
			while (at < count && layers[at] < kind) at++;
			if (at < count && layers[at] == kind) continue;
			for (var next = count++; next > at; next--) layers[next] = layers[next - 1];
			layers[at] = kind;
		}

		inside[0] = 1;
		if (count == 1)
		{
			if (joined) layers[0] = Nearest(layers[0], around, kinds, shares);
			return 1;
		}

		// Beside straight ground an edge runs straight too, so the two meet.
		var bend = straight ? 0 : Ragged(_x0 + px, _y0 + py) + 0.3f * Ragged(3 * (_x0 + px) + 977, 3 * (_y0 + py));
		// The grounds below one that joins others are measured last, as they are without it.
		var laid = Laid(kinds);
		for (var i = count - 1; i > 0; i--)
		{
			if (layers[i] < laid && laid < int.MaxValue)
			{
				if (joined) for (var above = i + 1; above < count; above++) layers[above] = Nearest(layers[above], around, kinds, shares);
				(joined, laid) = (false, int.MaxValue);
				if (!Bared(layers[i] + 1, kinds, shares))
				{
					inside[1..(i + 1)].Fill(-0.5f);
					break;
				}
			}

			if (straight)
			{
				var (most, other) = (0f, 0f);
				for (var k = 0; k < kinds.Length; k++)
					if (kinds[k] >= layers[i]) most = Math.Max(most, shares[k]);
					else other = Math.Max(other, shares[k]);
				inside[i] = (most - other) / 2;
				continue;
			}

			inside[i] = From(layers[i], kinds, shares).Share - 0.5f + bend * Stray(layers[i], layers[i - 1]);
		}

		if (joined) for (var i = 0; i < count; i++) layers[i] = Nearest(layers[i], around, kinds, shares);
		return count;
	}

	/// <summary>Whether a layer is the shallows over a liquid's deep middle.</summary>
	private bool Under(int layer, int below) => _set.Layers[below].DeepOf == layer;

	/// <summary>How far a layer's edge strays: a deep middle's not at all.</summary>
	private float Stray(int layer, int below) => !_set.Layers[layer].Liquid ? LandStray : Under(layer, below) ? 0 : LiquidStray;

	/// <summary>Half the band a layer's edge blends over, in tiles.</summary>
	private float Band(int layer, int below)
	{
		if (Under(layer, below)) return 0.5f;
		var upper = _set.Layers[layer];
		var sharp = upper.Straight || upper.Cliff is not null || (upper.Bank is not null && _set.Layers[below].Liquid);
		return Math.Max(Sharp / _side, sharp ? 0 : upper.Soft / 2);
	}

	private protected override void Settle()
	{
		(_inside, _outside) = (new float[_layer.Length], new float[_layer.Length]);
		Span<int> layers = stackalloc int[4];
		Span<float> inside = stackalloc float[4];
		for (var at = 0; at < _layer.Length; at++)
		{
			var count = Meet(at % _w, at / _w, layers, inside);
			if (_tall is not null) _tall[at] = _level;
			var shown = 0;
			for (var i = 1; i < count; i++) if (inside[i] > 0) shown = i;
			(_layer[at], _inside[at], _outside[at]) = ((short)layers[shown], inside[shown], shown + 1 < count ? -inside[shown + 1] : 1);
		}
	}

	/// <summary>Works out the banks and cliffs that hang from higher ground over what is below it on the screen.</summary>
	private void Face()
	{
		var faces = new Vector4[_layer.Length];
		var layers = _set.Layers;
		var last = new int[layers.Count];
		for (var x = 0; x < _w; x++)
		{
			Array.Fill(last, int.MinValue / 2);
			for (var y = 0; y < _h; y++)
			{
				var at = y * _w + x;
				var layer = _layer[at];
				if (layer < 0) continue;
				last[layer] = y;
				if (_cliff.Length > 0 && _cliff[at] != 0)
				{
					faces[at] = Colour(_cliff[at]);
					continue;
				}

				var nearest = -1;
				for (var above = layer + 1; above < last.Length; above++)
					if (!layers[above].Liquid && (nearest < 0 || last[above] > last[nearest])) nearest = above;
				if (nearest < 0 || _set.Joined(layer, nearest)) continue;
				var down = y - last[nearest];
				if (down > _side || !Level(at, at - down * _w)) continue;
				var strip = layers[layer].Liquid ? layers[nearest].Bank ?? layers[nearest].Cliff : layers[nearest].Cliff;
				if (strip is not null && down <= strip.Height) faces[at] = Colour(strip.At(TileNoise.Mod(_x0 + x, strip.Width), down - 1));
				else if (layers[nearest].Straight && !layers[layer].Liquid && down * 8 <= _side)
					faces[at] = new(Shade, 0.45f * (1 - (down - 1) * 8f / _side));
			}
		}

		// Where a cliff starts and ends across the screen its sides are smoothed.
		_faces = new Vector4[faces.Length];
		for (var y = 0; y < _h; y++)
		{
			for (var x = 1; x < _w - 1; x++)
			{
				var at = y * _w + x;
				var (before, here, after) = (faces[at - 1], faces[at], faces[at + 1]);
				var alpha = (before.W + 2 * here.W + after.W) / 4;
				if (alpha <= 0) continue;
				var colour = here.W > 0 ? here : before.W > 0 ? before : after;
				_faces[at] = colour with { W = alpha };
			}
		}
	}

	// ---- the ground

	/// <summary>A frame of the ground. The first notes which pixels have a part that <paramref name="moving"/> frames draw anew; the rest are kept from <paramref name="before"/>.</summary>
	private Vector4[] Ground(int frame, Ways ways, bool[] moving, Vector4[] before)
	{
		Vector4[] picture = frame == 0 ? new Vector4[_width * _height] : [.. before];
		var tiles = new Dictionary<(int, int, int), int>();
		Span<int> layers = stackalloc int[4];
		Span<float> inside = stackalloc float[4];
		for (var y = 0; y < _height; y++)
		{
			for (var x = 0; x < _width; x++)
			{
				if (frame > 0 && !moving[y * _width + x]) continue;
				var (px, py) = (x + _pad, y + _pad);
				var at = py * _w + px;
				var count = Meet(px, py, layers, inside);
				for (var i = 0; i < count; i++) moving[y * _width + x] |= layers[i] >= 0 && _set.Layers[layers[i]].Frames > 1;
				moving[y * _width + x] |= Fall(at, 0) != 0;
				var land = float.NegativeInfinity;
				for (var i = 1; i < count; i++) if (!_set.Layers[layers[i]].Liquid) land = Math.Max(land, inside[i]);

				var shown = Vector4.Zero;
				var face = _faces[at];
				if (Fall(at, frame) is not 0 and var water) face = Colour(water) with { W = face.W };
				var faced = face.W <= 0;
				for (var i = 0; i < count; i++)
				{
					if (layers[i] < 0) continue;
					if (!faced && layers[i] > _layer[at]) (shown, faced) = (Over(shown, face), true);
					var colour = Ground(layers[i], at, frame, tiles);
					if (i == 0) shown = colour;
					else
					{
						var band = Band(layers[i], layers[i - 1]);
						// Light parts of the upper ground reach further, so blades and stones poke through the lower.
						var over = inside[i] + (band * _side > 2 * Sharp ? (Vector4.Dot(colour, new(0.299f, 0.587f, 0.114f, 0)) - 0.45f) * band * 0.8f : 0);
						shown = Over(shown, colour with { W = Step(-band, band, over) });
					}

					if (_set.Layers[layers[i]].Liquid && land > float.NegativeInfinity) shown = Over(shown, Foam(layers[i], -land * _side, _left + x, _top + y, frame));
				}

				if (!faced) shown = Over(shown, face);
				if (count > 1) shown = Over(shown, Rim(at, px, py, layers[..count], inside));
				picture[y * _width + x] = Way(ways, at, shown);
			}
		}

		return picture;
	}

	/// <summary>A layer's own picture at a pixel of the map, its patches on it.</summary>
	private Vector4 Ground(int number, int at, int frame, Dictionary<(int, int, int), int> tiles)
	{
		var layer = _set.Layers[number];
		var (x, y) = (_x0 + at % _w + _side / 2, _y0 + at / _w + _side / 2);
		var (tx, ty, inX, inY) = (Floor(x), Floor(y), TileNoise.Mod(x, _side), TileNoise.Mod(y, _side));
		if (!tiles.TryGetValue((number, tx, ty), out var tile)) tiles[(number, tx, ty)] = tile = Pick(number, tx, ty);
		var colour = Colour(Texel(layer.Tiles, tile, inX, inY, frame, layer.Frames));
		colour = Patched(number, colour, x, y, tiles);
		for (var i = 0; i < layer.Overlays.Count; i++)
		{
			var over = Colour(Texel(layer.Overlays[i].Tiles, tile, inX, inY));
			if (over.W > 0) colour = Over(colour, over with { W = over.W * Step(-PatchBand, PatchBand, Covered(number, i, x, y, _away.Length == 0 ? 0 : _away[at])) });
		}

		return colour;
	}

	/// <summary><paramref name="colour"/> with the layer's patch on it.</summary>
	private Vector4 Patched(int number, Vector4 colour, int x, int y, Dictionary<(int, int, int), int> tiles)
	{
		if (_set.Layers[number].PatchTiles is not { } others || InPatch(number, x, y) is not { } depth || depth <= -PatchBand) return colour;
		var (tx, ty, inX, inY) = (Floor(x), Floor(y), TileNoise.Mod(x, _side), TileNoise.Mod(y, _side));
		if (!tiles.TryGetValue((~number, tx, ty), out var tile)) tiles[(~number, tx, ty)] = tile = Patch(number, tx, ty);
		var patched = Colour(Texel(others, tile, inX, inY));
		return Over(colour, patched with { W = patched.W * Step(-PatchBand, PatchBand, depth) });
	}

	/// <summary>How gradually a patch starts, in noise.</summary>
	private const float PatchBand = 0.05f;

	private Vector4 Foam(int number, float away, int x, int y, int frame)
	{
		var layer = _set.Layers[number];
		if ((layer.DeepOf < 0 ? layer : _set.Layers[layer.DeepOf]).Foam is not { } foam) return default;
		return Row(foam, x, away, frame, layer.Frames);
	}

	/// <summary>The strip inside a layer's edge: its shaded one where the ground falls away to the right or down the screen.</summary>
	/// <param name="layers">The layers that reach the pixel, lowest first.</param>
	/// <param name="inside">How far inside its line each of them is.</param>
	private Vector4 Rim(int at, int px, int py, ReadOnlySpan<int> layers, ReadOnlySpan<float> inside)
	{
		var own = layers.IndexOf(_layer[at]);
		if (_layer[at] < 0 || own < 0) return default;
		// What would show here without this layer.
		var under = own - 1;
		while (under > 0 && inside[under] <= 0) under--;
		var below = own > 0 ? _set.RimOf(_layer[at], layers[under]) : null;
		// A rim that the lower of two grounds has along its edge with the upper.
		var above = own + 1 < layers.Length ? _set.RimOf(_layer[at], layers[own + 1]) : null;
		if (above is not null && (below is null || _outside[at] < _inside[at])) below = null;
		else above = null;
		if ((above ?? below) is not ({ } rim, { } shade)) return default;
		var from = above is null ? _inside : _outside;
		var deep = from[at] * _side;
		if (deep >= Math.Max(rim.Height, shade.Height)) return default;
		float Inside(int other) => _layer[other] == _layer[at] ? from[other]
			: _set.Joined(_layer[at], _layer[other]) || _layer[other] < _layer[at] != (above is null) ? from[at] : -from[at];
		var (across, down) = (Inside(at + 1) - Inside(at - 1), Inside(at + _w) - Inside(at - _w));
		var length = MathF.Sqrt(across * across + down * down);
		var lit = length <= 0 ? 1 : Step(-0.5f, 0.5f, (across + down) / (length * MathF.Sqrt(2)));
		var x = rim == _set.Layers[_layer[at]].Rim ? _x0 + px + 3 * (_y0 + py) : Along(across, down, _x0 + px, _y0 + py);
		return Vector4.Lerp(Row(shade, x, deep), Row(rim, x, deep), lit);
	}

	/// <summary>The colour of a strip <paramref name="away"/> pixels from the edge it is drawn along, fading out past its last row.</summary>
	private static Vector4 Row(TileSet.Art strip, int x, float away, int frame = 0, int frames = 1)
	{
		var rows = strip.Height / frames;
		if (away < 0 || away >= rows) return default;
		var column = TileNoise.Mod(x, strip.Width);
		var (row, part) = ((int)away, away - (int)away);
		var (first, next) = (At(row), At(row + 1));
		// See-through pixels have no colour of their own to bring.
		if (first.W <= 0) first = next with { W = 0 };
		if (next.W <= 0) next = first with { W = 0 };
		return Vector4.Lerp(first, next, part);

		Vector4 At(int one) => one < rows ? Colour(strip.At(column, frame % frames * rows + one)) : default;
	}

	// ---- roads, paths and bridges

	private Vector4 Way(Ways ways, int at, Vector4 shown)
	{
		if (ways.Distance is not { } distance || _layer[at] < 0) return shown;
		var layer = _set.Layers[_layer[at]];
		if (layer.Liquid)
		{
			// A bridge throws a shadow on the water below it.
			for (var up = _side / 6; up > 0; up -= Math.Max(1, _side / 32))
			{
				if (distance[at - up * _w] > _set.Ways[ways.Way[at - up * _w]].Spec.Width / 2f) continue;
				shown = Over(shown, new(Shade, 0.4f * (1 - up * 5f / _side)));
				break;
			}
		}

		var way = _set.Ways[ways.Way[at]];
		var (x, y) = (_x0 + at % _w, _y0 + at / _w);
		// A trodden way fades into the ground it crosses; a laid one's edge, or a bridge's, is clean.
		var laid = layer.Straight || way.Spec.Turn;
		var edge = way.Spec.Width / 2f + (laid ? 0 : Ragged(x, y) * _side / 8f);
		var band = laid ? Sharp : _side / 12f;
		if (distance[at] >= edge + band) return shown;
		var colour = way.Spec.Turn
			? Between(way.Tile, ways.Turned[at].Along, ways.Turned[at].Across)
			: Colour(way.Tile.At(TileNoise.Mod(x + _side / 2, _side), TileNoise.Mod(y + _side / 2, _side)));
		if (ways.Rim(at, Math.Max(0, edge - distance[at]), _layer[at]) is ({ } rim, var row, var column)) colour = Over(colour, Row(rim, column, row));
		return Over(shown, colour with { W = 1 - Step(-band, band, distance[at] - edge) });
	}

	/// <summary>A tile's colour at a point between its pixels.</summary>
	private Vector4 Between(TileSet.Art tile, float x, float y)
	{
		(x, y) = (x - 0.5f, y - 0.5f);
		var (i, j) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
		return Vector4.Lerp(Vector4.Lerp(At(i, j), At(i + 1, j), x - i), Vector4.Lerp(At(i, j + 1), At(i + 1, j + 1), x - i), y - j);

		Vector4 At(int inX, int inY) => Colour(tile.At(TileNoise.Mod(inX, _side), TileNoise.Mod(inY, _side)));
	}

	// ---- what stands on the ground

	/// <summary>The strength of the shadow on each pixel, 0 to 1, with soft edges.</summary>
	private float[] Shadows(List<Thing> standing, bool apart)
	{
		var down = new float[_width * _height];
		// Drawn a little larger than the picture, so that a soft edge that crosses into the next picture matches on both sides.
		var soft = Math.Max(1, _side / 20);
		var (wide, high) = (_width + 2 * soft, _height + 2 * soft);
		var shaded = Shaded(standing, apart, soft);
		var part = 1f / (2f * soft + 1);
		var rows = new float[_width * high];
		for (var y = 0; y < high; y++)
		{
			var sum = 0d;
			for (var x = 0; x < wide; x++)
			{
				sum += shaded[y * wide + x];
				if (x > 2 * soft) sum -= shaded[y * wide + x - 2 * soft - 1];
				if (x >= 2 * soft) rows[y * _width + x - 2 * soft] = (float)sum * part;
			}
		}

		for (var x = 0; x < _width; x++)
		{
			for (var y = 0; y < _height; y++)
			{
				var sum = 0f;
				for (var i = 0; i <= 2 * soft; i++) sum += rows[(y + i) * _width + x];
				down[y * _width + x] = 0.4f * sum * part;
			}
		}

		return down;
	}

	private void Lay(List<Small> scattered, Vector4[] picture)
	{
		foreach (var (scatter, variant, footX, footY) in scattered)
		{
			var (left, top) = (footX - scatter.Width / 2 - _left, footY - scatter.Height - _top);
			for (var y = Math.Max(0, -top); y < Math.Min(scatter.Height, _height - top); y++)
				for (var x = Math.Max(0, -left); x < Math.Min(scatter.Width, _width - left); x++)
					if (scatter.Picture.At(variant * scatter.Width + x, y) is not 0 and var pixel)
						picture[(top + y) * _width + left + x] = Over(picture[(top + y) * _width + left + x], Colour(pixel));
		}
	}

	private void Stand(List<Thing> standing, Vector4[] picture, int frame)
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
					if (cover.Picture.At(atX + x, atY + y) is not 0 and var pixel)
						picture[(top + y) * _width + left + x] = Over(picture[(top + y) * _width + left + x], Colour(pixel));
				}
			}
		}
	}

	/// <summary>How much lamp light reaches each pixel, 0 to 1.</summary>
	private float[] Light(List<Thing> standing)
	{
		var light = new float[_width * _height];
		foreach (var thing in standing)
		{
			foreach (var lamp in thing.Cover.Spec.Painted)
			{
				var (cx, cy) = (thing.X + lamp.X - _left, thing.Y + lamp.Y - _top);
				for (var y = Math.Max(0, cy - lamp.Reach); y < Math.Min(_height, cy + lamp.Reach); y++)
					for (var x = Math.Max(0, cx - lamp.Reach); x < Math.Min(_width, cx + lamp.Reach); x++)
						light[y * _width + x] = Math.Max(light[y * _width + x], Shine(lamp.Reach, x - cx, y - cy));
			}
		}

		return light;
	}

	/// <summary>The light, 0 to 1, that reaches a pixel <paramref name="dx"/>, <paramref name="dy"/> from a lamp.</summary>
	internal static float Shine(int reach, int dx, int dy) => Step(0, 1, 1 - MathF.Sqrt(dx * dx + dy * dy * 1.5625f) / reach);

	// ---- colours

	/// <summary>A colour the set's pictures have, as parts of 1.</summary>
	private static Vector4 Colour(int pixel) => new Vector4(pixel >> 16 & 255, pixel >> 8 & 255, pixel & 255, pixel >>> 24) / 255;

	/// <summary>One colour laid over another; over nothing, it is itself.</summary>
	private static Vector4 Over(Vector4 below, Vector4 above)
	{
		if (above.W <= 0) return below;
		var alpha = above.W + below.W * (1 - above.W);
		return Vector4.Lerp(below, above, above.W / alpha) with { W = alpha };
	}

	private static float Step(float from, float to, float value)
	{
		var part = Math.Clamp((value - from) / (to - from), 0, 1);
		return part * part * (3 - 2 * part);
	}

	/// <summary>The red, green and blue of <c>0xrrggbb</c>, 0 to 255.</summary>
	internal static Vector3 Channels(int colour) => new(colour >> 16 & 255, colour >> 8 & 255, colour & 255);

	/// <summary>What a smooth set's palette makes of a colour, blended from the evenly spread ones around it.</summary>
	internal static Vector3 Graded(int[] colours, ReadOnlySpan<byte> pixel)
	{
		const int steps = TileSet.GradeSteps;
		Span<int> first = stackalloc int[3];
		Span<float> part = stackalloc float[3];
		for (var channel = 0; channel < 3; channel++)
		{
			var at = pixel[channel] * (steps - 1) / 255f;
			first[channel] = Math.Min((int)at, steps - 2);
			part[channel] = at - first[channel];
		}

		var sum = Vector3.Zero;
		for (var corner = 0; corner < 8; corner++)
		{
			var (weight, number) = (1f, 0);
			for (var channel = 0; channel < 3; channel++)
			{
				var next = corner >> channel & 1;
				weight *= next == 1 ? part[channel] : 1 - part[channel];
				number = number * steps + first[channel] + next;
			}

			sum += weight * Channels(colours[number + 1]);
		}

		return sum;
	}
}
