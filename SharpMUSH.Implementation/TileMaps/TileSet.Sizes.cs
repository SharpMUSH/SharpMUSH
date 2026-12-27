namespace SharpMUSH.Implementation.TileMaps;

public sealed partial class TileSet
{
	/// <summary>
	/// The set at the smallest size whose tiles are at least <paramref name="detail"/> pixels: its own, or half that as often
	/// as it can be. A map seen from far off needs no more, and takes fewer pictures.
	/// </summary>
	public TileSet At(int detail) => Halves && Side / 2 >= detail ? _half.Value.At(detail) : this;

	/// <summary>Whether half this size keeps the middle of every place on a whole pixel.</summary>
	private bool Halves => CanHalve(Side);

	private static bool CanHalve(int side) => side % 16 == 0 && side / 2 >= LeastSide;

	/// <summary>The sizes of tile <see cref="At"/> gives, largest first.</summary>
	private IEnumerable<int> Sizes()
	{
		yield return Side;
		for (var side = Side; CanHalve(side);) yield return side /= 2;
	}

	/// <summary>How far outside a picture a place of <paramref name="set"/> may reach into it: its edges, and what stands on it.</summary>
	private static int ReachOf(TileSet set)
	{
		var reach = set.Side + set.Side / 4;
		foreach (var cover in set.Covers)
		{
			reach = Math.Max(reach, Math.Max(cover.Width / 2, cover.Height) + cover.Spec.Stray + set.Side);
			foreach (var light in cover.Spec.Light)
				reach = Math.Max(reach, Math.Max(Math.Abs(light.X), Math.Abs(light.Y)) + light.Reach + cover.Spec.Stray + set.Side);
		}

		return reach;
	}

	private TileSet Halved()
	{
		var half = new TileSet(Spec, $"{Version}/{Side / 2}", Side / 2) { Frames = Frames, Palettes = Palettes, WayKinds = WayKinds, Open = Open };
		foreach (var (type, code) in _codes) half._codes[type] = code;
		foreach (var (id, code) in _ids) half._ids[id] = code;
		Shade.CopyTo(half.Shade, 0);
		half.Layers = [.. Layers.Select(layer => new Layer
		{
			Tiles = Half(layer.Tiles, Side, Side),
			Variants = layer.Variants,
			Texture = layer.Texture,
			Frames = layer.Frames,
			Weights = layer.Weights,
			Liquid = layer.Liquid,
			Falls = layer.Falls,
			Straight = layer.Straight,
			Worn = layer.Worn,
			Diagonal = layer.Diagonal,
			Joins = layer.Joins,
			Edges = Edges(layer.Edges),
			Soft = layer.Soft,
			Bank = Strip(layer.Bank),
			Cliff = Strip(layer.Cliff),
			Rim = Strip(layer.Rim),
			RimShade = Strip(layer.RimShade),
			Foam = Strip(layer.Foam, layer.Frames),
			PatchTiles = layer.PatchTiles is { } patch ? Half(patch, Side, Side) : null,
			Patch = layer.Patch,
			Overlays = [.. layer.Overlays.Select(overlay => overlay with { Tiles = Half(overlay.Tiles, Side, Side) })],
			DeepOf = layer.DeepOf,
			Deep = layer.Deep,
		})];
		half.Grounds = [.. Grounds.Select(ground => ground with
		{
			Cover = [.. ground.Cover.Select(cover => new Cover(cover.Spec with
		{
			Stray = cover.Spec.Stray / 2,
			Light = [.. cover.Spec.Light.Select(light => new Library.Models.Packages.TileLight(light.X / 2, light.Y / 2, (light.Reach + 1) / 2))],
			Smoke = cover.Spec.Smoke is { } smoke ? smoke with { At = [.. smoke.At.Select(at => at is null ? null : new Library.Models.Packages.TilePoint(at.X / 2, at.Y / 2))] } : null,
		}, Half(cover.Picture, cover.Width, cover.Height)) { Back = cover.Back is { } back ? Half(back, cover.Width, cover.Height, four => Nearer(four, 0.5)) : null })],
			Scatter = [.. ground.Scatter.Select(scatter => new Scatter(scatter.Spec, Half(scatter.Picture, scatter.Width, scatter.Height)))],
		})];
		half.Ways = [.. Ways.Select(way => way with
		{
			Spec = way.Spec with { Width = (way.Spec.Width + 1) / 2 },
			Tile = Half(way.Tile, Side, Side),
			Rim = Strip(way.Rim),
			Edges = Edges(way.Edges),
			Ends = Edges(way.Ends),
		})];
		half.Sheet = new(half.Grounds.SelectMany(ground => ground.Cover), half.Side, half.Shaded, half.RoomWall, half.FaceOf, half.Roofs(), half.Hangs);
		half.Sky = [.. Sky.Select(cover => new Cover(cover.Spec, Half(cover.Picture, cover.Width, cover.Height)))];
		half.SkySheet = new(half.Sky, half.Side, half.Shaded);
		half.Reach = ReachOf(half);
		return half;

		Dictionary<int, Edge> Edges(IReadOnlyDictionary<int, Edge> edges) => edges.ToDictionary(edge => edge.Key, edge => new Edge(Strip(edge.Value.Rim)!, Strip(edge.Value.Shade)!));

		Art? Strip(Art? strip, int frames = 1) => strip is null ? null : Half(strip, strip.Width, strip.Height / frames);
	}

	/// <summary>A picture at half its size. Each of the pictures in it, <paramref name="width"/> by <paramref name="height"/>, is halved apart from the rest and keeps its bottom row.</summary>
	private Art Half(Art art, int width, int height, Func<ReadOnlySpan<int>, int>? of = null)
	{
		of ??= Smooth ? Mean : Commonest;
		var (columns, rows) = (art.Width / width, art.Height / height);
		var (halfWidth, halfHeight) = ((width + 1) / 2, (height + 1) / 2);
		var half = new Art(halfWidth * columns, halfHeight * rows, new int[halfWidth * columns * halfHeight * rows]);
		Span<int> four = stackalloc int[4];
		for (var y = 0; y < half.Height; y++)
		{
			for (var x = 0; x < half.Width; x++)
			{
				var (left, top) = (x % halfWidth * 2, y % halfHeight * 2 - height % 2);
				for (var i = 0; i < 4; i++)
				{
					var (inX, inY) = (left + i % 2, top + i / 2);
					four[i] = inX < width && inY >= 0 ? art.At(x / halfWidth * width + inX, y / halfHeight * height + inY) : 0;
				}

				half.Pixels[y * half.Width + x] = of(four);
			}
		}

		return half;
	}

	private static int Mean(ReadOnlySpan<int> pixels)
	{
		// An uploaded picture may put hundreds of thousands of pixels under one, more than an int adds up.
		var (alpha, red, green, blue) = (0L, 0L, 0L, 0L);
		foreach (var pixel in pixels)
		{
			var weight = pixel >>> 24;
			alpha += weight;
			red += (pixel >> 16 & 255) * weight;
			green += (pixel >> 8 & 255) * weight;
			blue += (pixel & 255) * weight;
		}

		return alpha < pixels.Length ? 0 : (int)(alpha / pixels.Length) << 24 | (int)(red / alpha) << 16 | (int)(green / alpha) << 8 | (int)(blue / alpha);
	}

	/// <summary>The depth of one pixel of a resized picture, made from several pixels of the original: the depth of the one nearest the front. See <see cref="Cover.Back"/>.</summary>
	private static int Nearer(ReadOnlySpan<int> pixels, double scale)
	{
		var least = 0;
		foreach (var pixel in pixels)
			if (pixel > 0 && (least == 0 || pixel < least)) least = pixel;
		return least == 0 ? 0 : (int)Math.Round((least - 1) * scale) + 1;
	}

	private static int Commonest(ReadOnlySpan<int> pixels)
	{
		var (most, best) = (0, pixels[0]);
		foreach (var pixel in pixels)
		{
			var count = pixels.Count(pixel);
			// Half a picture's edge pixel is enough to show, so thin things do not vanish.
			if (count > most || (count == most && best == 0)) (most, best) = (count, pixel);
		}

		return best;
	}
}
