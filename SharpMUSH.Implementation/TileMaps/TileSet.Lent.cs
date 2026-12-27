using System.Numerics;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// Pictures of one set on a map drawn with another. They are taken over at the size of the map's tiles. In a pixel set they
/// keep numbers of their own, a page of them for each set they come from, so a palette can give them its colours as well.
/// </summary>
public sealed partial class TileSet
{
	/// <summary>How many numbers a page has. A set's own pictures use page 0.</summary>
	public const int PageSize = 256;

	/// <summary>The most tiles a picture from another set covers, across and up.</summary>
	public const int LentAcross = 6, LentUp = 5;

	/// <summary>The furthest any of them reaches into the places around it, in tiles.</summary>
	public const int LentReach = LentUp + 2;

	/// <summary>How much wider than a tile a picture is that takes four places, or three that meet on a hex map.</summary>
	private const double Wide = 1.4;

	private readonly Lazy<int[]> _page;
	private readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> _nearest = [];

	/// <summary>What places borrow from other sets, each numbered in <see cref="Code"/>'s way past the grounds and the kinds of way.</summary>
	internal IReadOnlyList<TileLoan> Loans { get; private init; } = [];

	/// <summary>The number of the first of <see cref="Loans"/>.</summary>
	internal int FirstLoan => Grounds.Count + WayKinds.Count;

	/// <summary>Whether a number is a kind of way's.</summary>
	internal bool IsWay(int code) => code >= Grounds.Count && code < FirstLoan;

	/// <summary>Whether two kinds of way are one road where they meet.</summary>
	internal bool RunsInto(int code, int other) => code == other || WayKinds[code - Grounds.Count].Any(one => WayKinds[other - Grounds.Count]
		.Any(way => Ways[one].RunsOn.Contains(way) || Ways[one].Spec.Types.Intersect(Ways[way].Spec.Types).Any()));

	/// <summary>The first ground with tiles of its own that is a layer, and the one that <see cref="Open"/> is.</summary>
	internal int GroundOf(int layer) => Enumerable.Range(0, Grounds.Count).FirstOrDefault(code => IsOwnGround(code) && Grounds[code].Layer == layer);

	internal int OpenGround => GroundOf(Open);

	private readonly System.Collections.Concurrent.ConcurrentDictionary<((int, int), int, int, int), Art> _decks = [];

	private readonly System.Collections.Concurrent.ConcurrentDictionary<((int, int), int, int, int), SpanCovers> _spanCovers = [];

	/// <summary>The pictures of a high bridge on one place, for a view that raises the ground.</summary>
	internal SpanCovers SpanOf(TileLattice lattice, TileSpan span) => _spanCovers.GetOrAdd((lattice.Slant, span.Code, span.Leads, span.Lanes), _ => SpanCovers.Of(this, lattice, span));

	/// <summary>The road of a high bridge on one place, seen from above (<see cref="TileDrawing.Deck"/>).</summary>
	internal Art Deck(TileLattice lattice, TileSpan span) => _decks.GetOrAdd((lattice.Slant, span.Code, span.Leads, span.Lanes), _ => TileDrawing.Deck(this, lattice, span));

	/// <summary>
	/// What a road is drawn as on a high bridge, and the ground it is drawn over: what it is over a liquid, or else a way of the set that is always on one.
	/// A set with neither draws the road itself, and the ground is then -1.
	/// </summary>
	internal (int Code, int Over) DeckOf(int code)
	{
		foreach (var way in WayKinds[code - Grounds.Count])
			if (Ways[way].Over.Append(Ways[way].On).FirstOrDefault(Wet, -1) is >= 0 and var layer) return (code, GroundOf(layer));
		for (var kind = 0; kind < WayKinds.Count; kind++)
			if (WayKinds[kind].Select(way => Ways[way].On).FirstOrDefault(Wet, -1) is >= 0 and var layer) return (Grounds.Count + kind, GroundOf(layer));
		return (code, -1);

		bool Wet(int layer) => layer >= 0 && Layers[layer].Liquid;
	}

	/// <summary>Whether a number is that of a ground with tiles of its own.</summary>
	internal bool IsOwnGround(int code) => code >= 0 && code < Grounds.Count && Spec.Grounds[code].IsLand;

	/// <summary>The layer a deep middle belongs to, or the layer itself.</summary>
	internal int Whole(int layer) => layer >= 0 && Layers[layer].DeepOf is >= 0 and var whole ? whole : layer;

	/// <summary>Whether two layers meet along a straight line with no rim.</summary>
	internal bool Joined(int layer, int other) => layer >= 0 && Layers[layer].Joins.Contains(other);

	/// <summary>
	/// The rim a layer has along its edge with another; null for none. Each edge has one rim at most: the one the upper layer
	/// names for it, else the one the lower names, else the upper's ordinary one.
	/// </summary>
	internal Edge? RimOf(int layer, int other)
	{
		other = Whole(other);
		if (layer < 0 || other < 0 || layer == other || Joined(layer, other)) return null;
		var own = Layers[layer].Edges.GetValueOrDefault(other);
		if (own is not null && other < layer) return own;
		if (Layers[other].Edges.ContainsKey(layer)) return null;
		return own ?? (other < layer && Layers[layer] is { Rim: { } rim, RimShade: { } shade } ? new(rim, shade) : null);
	}

	/// <summary>The ordinary rim of a layer; null for none.</summary>
	internal Edge? RimOf(int layer) => Layers[layer] is { Rim: { } rim, RimShade: { } shade } ? new(rim, shade) : null;

	/// <summary>What may stand on a place drawn as <paramref name="code"/>.</summary>
	internal IReadOnlyList<Cover> Standing(int code) => code < 0 || IsWay(code) ? [] : code < Grounds.Count ? Grounds[code].Cover : Loans[code - FirstLoan].Covers;

	/// <summary>Every picture that may stand somewhere.</summary>
	internal IEnumerable<Cover> Covers => Grounds.SelectMany(ground => ground.Cover).Concat(Loans.SelectMany(loan => loan.Covers));

	/// <summary>The layer under a borrowed picture with nothing of the set's around it: open country, else the first dry ground.</summary>
	internal int Open { get; private set; }

	private static readonly string[] OpenTypes = ["plains", "grassland", "grass", "fields", "field", "land", "open", "desert", "floor", "street"];

	private int OpenLayer()
	{
		foreach (var type in OpenTypes)
			if (_codes.TryGetValue(type, out var code) && code < Grounds.Count && !Layers[Grounds[code].Layer].Liquid) return Grounds[code].Layer;
		for (var layer = 0; layer < Layers.Count; layer++)
			if (!Layers[layer].Liquid) return layer;
		return 0;
	}

	/// <summary>This set with pictures of others in it. Everything it draws itself stays as it is.</summary>
	internal TileSet With(IReadOnlyList<TileLoan> loans)
	{
		if (loans.Count == 0) return this;
		var set = new TileSet(Spec, Version, Side)
		{
			Palettes = Palettes,
			WayKinds = WayKinds,
			Layers = Layers,
			Grounds = Grounds,
			Ways = Ways,
			Sky = Sky,
			SkySheet = SkySheet,
			Open = Open,
			Loans = loans,
			Shade = Shade,
		};
		foreach (var (type, code) in _codes) set._codes[type] = code;
		foreach (var (id, code) in _ids) set._ids[id] = code;
		set.Frames = Math.Max(Frames, loans.SelectMany(loan => loan.Covers).Select(cover => cover.Spec.Frames).DefaultIfEmpty(1).Max());
		set.Sheet = new(set.Covers, Side, set.Shaded, set.RoomWall, set.FaceOf, set.Roofs(), set.Hangs);
		set.Reach = ReachOf(set);
		return set;
	}

	/// <summary>
	/// A picture of this set for a map drawn with <paramref name="to"/>; NotFound when it has none of that name.
	/// </summary>
	/// <param name="page">The page its numbers are on there.</param>
	/// <param name="size">How large it is drawn, 1 for as large as on its own set's maps.</param>
	/// <param name="item">Whether it stands on one place whatever is around it, rather than on every place of a terrain type.</param>
	internal Found<TileLoan> Lend(TilePictureName name, TileSet to, int page, double size, bool item)
	{
		var key = FormattableString.Invariant($"{Version}/{name}/{size}/{item}/{page}");
		var on = name.On is { } ground && to._ids.TryGetValue(ground, out var under) && under < to.Grounds.Count ? to.Grounds[under].Layer : -1;
		if (!item && name.Variant == 0 && _ids.TryGetValue(name.Picture, out var number) && number < Grounds.Count)
		{
			// A wall is as wide as its place, so that its pieces meet.
			if (WallOf(number) is { } wall)
			{
				Cover[] pieces = [.. wall.Ground.Cover.Select(cover => Taken(cover, to, page, 1))];
				return new TileLoan(key, pieces, page) { On = on, Shade = ShadeOnPage, Wall = wall with { Family = $"{Version}/{wall.Family}", Ground = wall.Ground with { Cover = pieces } } };
			}

			if (Grounds[number].Cover is { Count: > 0 } all) return new TileLoan(key, [.. all.Select(cover => Taken(cover, to, page, size))], page) { On = on, Shade = ShadeOnPage };
		}

		if (Covers.FirstOrDefault(cover => PictureOf(cover) == name.Picture) is not { } found || name.Variant > found.Spec.Variants) return new NotFound();

		var one = found with { Spec = found.Spec with { Chance = 1, Clump = null, Kinds = 1, Group = false, Landmark = false, Between = false, Stray = 0 } };
		if (name.Variant > 0) one = Only(one, name.Variant - 1);
		var whole = Taken(one, to, page, size);
		if (item || whole.Width <= Wide * to.Side) return new TileLoan(key, [whole], page) { On = on, Shade = ShadeOnPage };
		// A place with no room for it has it at a size that fits.
		return new TileLoan(key, [whole with { Spec = whole.Spec with { Group = true, Landmark = true } }, Taken(one, to, page, size * Wide * to.Side / whole.Width)], page) { On = on, Shade = ShadeOnPage };
	}

	/// <summary>Makes a set with one picture in it, for a picture that a map uploaded, so that the map can use it like a picture of another set.</summary>
	/// <param name="id">The name of the picture in the new set.</param>
	/// <param name="depth">Its depth picture; null for none.</param>
	internal static TileSet Of(string id, TilePicture picture, MapPictureSpec spec, TilePicture? depth = null)
	{
		var frames = picture.Height % spec.Frames == 0 ? spec.Frames : 1;
		var side = Math.Max(1, (int)Math.Round(picture.Width / spec.Tiles));
		var pixels = new int[picture.Width * picture.Height];
		for (var at = 0; at < pixels.Length; at++)
		{
			var pixel = picture.Pixels.AsSpan(at * 4, 4);
			if (pixel[3] > 0) pixels[at] = pixel[3] << 24 | pixel[0] << 16 | pixel[1] << 8 | pixel[2];
		}

		var art = new Art(picture.Width, picture.Height, pixels);
		// What is above the front wall of a house is its roof, which is as deep as it is high in the picture.
		var deep = spec.Roof > 0 ? art.Height / frames - (int)Math.Round(spec.Roof * side) : (int)Math.Round(spec.Depth * side);
		var cover = Raised(new(new(id) { Frames = frames, Casts = spec.Float <= 0, Float = spec.Float, Roof = spec.Roof, Solid = true }, art)
		{
			Back = deep <= 0 ? null : depth is null ? Walls(art, art.Width, art.Height / frames, deep) : Behind(art, depth, deep),
		}, side);
		return new(new(id, id, []) { Style = TileStyles.Smooth }, spec.Write(), side)
		{
			Grounds = [new(0, [cover], [])],
			Palettes = [new(TilePaletteIds.Own, "", Grid(colour => colour), null)],
		};
	}

	/// <summary>The depth of each pixel, taken from a depth picture of any size: black is the front, and white is <paramref name="deep"/> pixels behind it.</summary>
	private static Art Behind(Art art, TilePicture depth, int deep)
	{
		var back = new Art(art.Width, art.Height, new int[art.Pixels.Length]);
		for (var y = 0; y < art.Height; y++)
		{
			for (var x = 0; x < art.Width; x++)
			{
				if (art.At(x, y) == 0) continue;
				var grey = depth.Pixels[(y * depth.Height / art.Height * depth.Width + x * depth.Width / art.Width) * 4];
				back.Pixels[y * art.Width + x] = (int)Math.Round(grey / 255d * deep) + 1;
			}
		}

		return back;
	}

	/// <summary>What maps name the set that draws the inside of this one's buildings by; null when it names none. A name without a package is of the same one.</summary>
	/// <param name="key">What maps name this set by.</param>
	internal string? InsideOf(string key) => Spec.Rooms?.Inside is not { } named ? null : named.Contains('/') ? named : $"{key[..key.LastIndexOf('/')]}/{named}";

	/// <summary>Whether the pictures of <paramref name="inside"/> can lie over this set's own, as the rooms of its buildings.</summary>
	internal bool Suits(TileSet inside) => inside.Spec.Rooms is { Indoors: true } && inside.Smooth == Smooth && Sizes().All(inside.Sizes().Contains);

	/// <summary>
	/// The name of the largest picture that places of <paramref name="type"/>, a terrain type or the id of a ground, usually have standing on
	/// them; null when they have none. Something rarer, such as a lamp post in a street, does not count.
	/// </summary>
	public string? Landmark(string type) => Code(type, type) is >= 0 and var code && code < Grounds.Count
		&& Grounds[code].Cover.Where(cover => cover.Spec.Chance >= 0.4).MaxBy(cover => cover.Width * cover.Height) is { } largest ? PictureOf(largest) : null;

	/// <summary>What a picture is called: its file's name without the folder and ending.</summary>
	internal static string PictureOf(Cover cover) => Path.GetFileNameWithoutExtension(cover.Spec.File).ToLowerInvariant();

	private static Cover Only(Cover cover, int variant)
	{
		return new(cover.Spec with { Variants = 1, Smoke = cover.Spec.Smoke is { } smoke ? smoke with { At = [smoke.Of(variant)] } : null }, Cut(cover.Picture))
		{
			Back = cover.Back is { } back ? Cut(back) : null,
		};

		Art Cut(Art art)
		{
			var pixels = new int[cover.Width * art.Height];
			for (var y = 0; y < art.Height; y++)
				Array.Copy(art.Pixels, y * art.Width + variant * cover.Width, pixels, y * cover.Width, cover.Width);
			return new(cover.Width, art.Height, pixels);
		}
	}

	/// <summary>A picture in the size and the kind of pixels another set has.</summary>
	private Cover Taken(Cover cover, TileSet to, int page, double size)
	{
		var scale = Math.Min(size * to.Side / Side, Math.Min((double)LentAcross * to.Side / cover.Width, (double)LentUp * to.Side / cover.Height));
		int Scaled(int pixels) => (int)Math.Round(pixels * scale);
		var spec = cover.Spec with
		{
			Stray = Scaled(cover.Spec.Stray),
			Float = cover.Spec.Float * scale * Side / to.Side,
			Roof = cover.Spec.Roof * scale * Side / to.Side,
			Light = [.. cover.Spec.Light.Select(light => new TileLight(Scaled(light.X), Scaled(light.Y), Math.Clamp(Scaled(light.Reach), 1, to.Side * 4)))],
			Smoke = cover.Spec.Smoke is { } smoke
				? smoke with { At = [.. smoke.At.Select(at => at is null ? null : new TilePoint(Scaled(at.X), Scaled(at.Y)))], Size = smoke.Size * size, Rise = smoke.Rise * size }
				: null,
		};
		return new(spec, Resized(cover.Picture, cover.Width, cover.Height, scale, pixels => pixels switch
		{
			[var one] => one,
			_ => Smooth ? Mean(pixels) : Commonest(pixels),
		}, pixel => Taken(pixel, to.Smooth, page)))
		{
			Back = cover.Back is { } back ? Resized(back, cover.Width, cover.Height, scale, pixels => Nearer(pixels, scale), pixel => pixel) : null,
		};
	}

	private int Taken(int pixel, bool smooth, int page) => (Smooth, smooth) switch
	{
		(true, true) => pixel,
		(false, false) => page * PageSize + pixel,
		(false, true) => 0xff << 24 | Palettes[0].Colours[pixel],
		(true, false) => pixel >>> 24 < 128 ? 0 : page * PageSize + Nearest(pixel & 0xffffff),
	};

	/// <summary>A picture at another size, each of those in it apart from the rest.</summary>
	private Art Resized(Art art, int width, int height, double scale, Func<ReadOnlySpan<int>, int> of, Func<int, int> taken)
	{
		var (columns, rows) = (art.Width / width, art.Height / height);
		var (newWidth, newHeight) = (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
		var sized = new Art(newWidth * columns, newHeight * rows, new int[newWidth * columns * newHeight * rows]);
		var under = new List<int>();
		for (var y = 0; y < sized.Height; y++)
		{
			var (fromY, toY) = Part(y % newHeight, newHeight, height);
			for (var x = 0; x < sized.Width; x++)
			{
				var (fromX, toX) = Part(x % newWidth, newWidth, width);
				under.Clear();
				for (var inY = fromY; inY < toY; inY++)
					for (var inX = fromX; inX < toX; inX++) under.Add(art.At(x / newWidth * width + inX, y / newHeight * height + inY));
				var pixel = of(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(under));
				sized.Pixels[y * sized.Width + x] = pixel == 0 ? 0 : taken(pixel);
			}
		}

		return sized;

		// The pixels a new one covers, or the one its middle is in when they grow.
		static (int From, int To) Part(int at, int size, int was)
		{
			if (size >= was) return ((int)((at + 0.5) * was / size), (int)((at + 0.5) * was / size) + 1);
			var from = (int)Math.Round((double)at * was / size);
			return (from, Math.Max(from + 1, (int)Math.Round((at + 1.0) * was / size)));
		}
	}

	/// <summary>The colours of this set's pictures by number, as another set's map numbers them on their page.</summary>
	private int[] PageColours() => Smooth
		? [0, .. TileReduction.Reduce(Covers.SelectMany(cover => cover.Picture.Pixels).Where(pixel => pixel >>> 24 >= 128).Select(pixel => pixel & 0xffffff), PageSize - 1)]
		: Palettes[0].Colours;

	/// <summary>Takes the number of a colour in this set's palette and gives the number of the darker colour used in shadow.</summary>
	private int ShadeOnPage(int number) => Smooth ? Nearest(TileColours.Shaded(_page.Value[number])) : Shade[number];

	private int Nearest(int colour) => _nearest.GetOrAdd(colour, given =>
	{
		var (best, least) = (1, int.MaxValue);
		for (var number = 1; number < _page.Value.Length; number++)
		{
			var other = _page.Value[number];
			var (red, green, blue) = ((other >> 16) - (given >> 16), (other >> 8 & 255) - (given >> 8 & 255), (other & 255) - (given & 255));
			var far = 2 * red * red + 4 * green * green + 3 * blue * blue;
			if (far < least) (best, least) = (number, far);
		}

		return best;
	});

	/// <summary>
	/// The colours of this set's pictures in <paramref name="palette"/>, one of the palettes of <paramref name="to"/>: as this
	/// set's palette of the same id has them, else changed as that palette changes a colour.
	/// </summary>
	internal (int[] Colours, int[]? Lit) PageIn(TileSet to, TilePalette palette)
	{
		var own = _page.Value;
		if (palette.Id == TilePaletteIds.Own) return (own, null);
		if (Palettes.FirstOrDefault(other => other.Id == palette.Id) is { } same)
			return (Of(same.Colours), palette.Lit is null ? null : Of(same.Lit ?? same.Colours));
		var spec = to.Spec.Palettes.FirstOrDefault(other => other.Id == palette.Id);
		int Graded(int colour) => spec?.Grade?.Grade(colour) ?? colour;
		return palette.Lit is null
			? (Each(Graded), null)
			: (Each(colour => Graded(TileColours.Dark(colour))), Each(colour => Graded(TileColours.Lamplit(colour))));

		int[] Each(Func<int, int> change) => [.. own.Select((colour, number) => number == 0 ? 0 : change(colour))];
		int[] Of(int[] colours) => !Smooth ? colours : Each(colour =>
		{
			var graded = Vector3.Clamp(SmoothDrawing.Graded(colours, [(byte)(colour >> 16), (byte)(colour >> 8), (byte)colour]), Vector3.Zero, new(255));
			return (int)graded.X << 16 | (int)graded.Y << 8 | (int)graded.Z;
		});
	}
}

/// <summary>What some places of a map have from another set.</summary>
/// <param name="Key">Names it, its size and its numbers: two that share it are drawn alike.</param>
/// <param name="Covers">What may stand there, as on a set's own ground.</param>
/// <param name="Page">The page its numbers are on.</param>
internal sealed record TileLoan(string Key, IReadOnlyList<TileSet.Cover> Covers, int Page)
{
	/// <summary>The layer of the map's set it stands on; -1 for what is around it.</summary>
	public int On { get; init; } = -1;

	/// <summary>The wall it is a part of; null when it is none.</summary>
	public TileSet.WallPiece? Wall { get; init; }

	/// <summary>Takes the number of a colour in the borrowed palette and gives the number of the darker colour used in shadow.</summary>
	public Func<int, int> Shade { get; init; } = number => number;
}
