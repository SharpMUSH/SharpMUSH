using System.Security.Cryptography;
using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// A tile set ready to draw with: its pictures as grids of palette numbers, or of colours when the set is smooth, its
/// grounds stacked lowest first, and the colours of each palette. Number 0 is see-through.
/// </summary>
public sealed partial class TileSet
{
	/// <summary>The side of a tile in the smallest set, and how much finer than that the shapes of a place are measured.</summary>
	public const int LeastSide = 16;

	/// <summary>The most colours a set's pictures may have between them: each may need a shadowed one beside it, and a pixel's number is one byte.</summary>
	public const int MaxColours = 127;

	/// <summary>How many steps of red, of green and of blue a smooth set's palettes give the colours for; a browser blends those between.</summary>
	public const int GradeSteps = 9;

	private readonly Dictionary<string, int> _codes = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);

	private readonly Lazy<TileSet> _half;

	private TileSet(PackageTileMapSpec spec, string version, int side)
	{
		(Spec, Version, Side) = (spec, version, side);
		_half = new(Halved);
		_page = new(PageColours);
	}

	public PackageTileMapSpec Spec { get; }

	/// <summary>Changes whenever the set or one of its pictures does.</summary>
	public string Version { get; }

	/// <summary>The side of a tile, in pixels.</summary>
	public int Side { get; }

	/// <summary>Whether its pictures keep every colour and its grounds blend into each other, instead of meeting along a line of pixels.</summary>
	public bool Smooth => Spec.Smooth;

	/// <summary>How many frames a drawing has.</summary>
	public int Frames { get; private set; } = 1;

	/// <summary>How far outside a picture a place may reach into it, in pixels.</summary>
	public int Reach { get; private set; }

	/// <summary>The height of the tallest picture that stands on a place, in pixels.</summary>
	public int Tallest => Covers.Select(cover => cover.Height + cover.Spec.Stray).DefaultIfEmpty(0).Max();

	public IReadOnlyList<TilePalette> Palettes { get; private set; } = [];

	/// <summary>What stands on places, on one sheet.</summary>
	public TileSheet Sheet { get; private set; } = new([], LeastSide, pixel => pixel);

	/// <summary>What flies or falls over the land, on one sheet in the order the set lists it.</summary>
	public TileSheet SkySheet { get; private set; } = new([], LeastSide, pixel => pixel);

	internal IReadOnlyList<Cover> Sky { get; private set; } = [];
	internal IReadOnlyList<Layer> Layers { get; private set; } = [];
	internal IReadOnlyList<Ground> Grounds { get; private set; } = [];
	internal IReadOnlyList<Way> Ways { get; private set; } = [];

	/// <summary>The ways a place of each kind of way may be drawn as, by kind.</summary>
	internal IReadOnlyList<int[]> WayKinds { get; private set; } = [];

	/// <summary>The number of each colour in shadow.</summary>
	internal byte[] Shade { get; private init; } = new byte[PageSize];

	/// <summary>Takes a pixel of an object's picture, from this set or a borrowed one, and gives the darker pixel used in shadow.</summary>
	internal int Shaded(int pixel) => Smooth ? pixel & 0xff << 24 | TileColours.Shaded(pixel & 0xffffff)
		: pixel < PageSize ? Shade[pixel]
		: Loans.FirstOrDefault(loan => loan.Page == pixel / PageSize) is { } loan ? pixel / PageSize * PageSize + loan.Shade(pixel % PageSize)
		: pixel;

	/// <summary>How high a strip must be to be drawn as the cliff between places of different heights, in tiles.</summary>
	private const double LeastFace = 0.25;

	/// <summary>How much of that strip must be solid.</summary>
	private const double SolidFace = 0.85;

	private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Art> _faces = [];

	/// <summary>
	/// The strip drawn as a cliff under ground of a layer that is higher than the ground beside it: its own cliff, or the wall of a quay for paving that
	/// has one, or the first cliff the set has. In a set with none of them it is the ground itself in shadow.
	/// </summary>
	internal Art FaceOf(int layer) => _faces.GetOrAdd(layer, of =>
	{
		bool Stands(Art? strip) => strip is not null && strip.Height >= Side * LeastFace && strip.Pixels.Count(IsSolid) >= strip.Pixels.Length * SolidFace;
		return new[] { Layers[of].Cliff, Layers[of].Straight ? Layers[of].Bank : null }.Concat(Layers.Select(other => other.Cliff)).FirstOrDefault(Stands)
			?? Dark(Layers[of].Tiles);

		Art Dark(Art tiles) => new(Side, Side, [.. Enumerable.Range(0, Side * Side).Select(at => Shaded(Shaded(tiles.At(at % Side, at / Side))))]);
	});

	private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TileFall> _falling = [];

	/// <summary>What a liquid looks like where it falls down a cliff.</summary>
	internal TileFall FallOf(int layer) => _falling.GetOrAdd(layer, of => TileFall.Of(this, Layers[of]));

	private TileSheet? _cliffSheet;
	private readonly System.Collections.Concurrent.ConcurrentDictionary<Art, Cover> _strips = [];
	private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Cover> _fallStrips = [];

	/// <summary>The strips of <see cref="FaceOf"/> on one sheet, for a view that raises the ground.</summary>
	public TileSheet CliffSheet => _cliffSheet ??= SheetOf([]);

	/// <summary>The number on <see cref="CliffSheet"/>, and on any <see cref="SheetOf"/>, of the strip under a place, by its <see cref="Code"/>.</summary>
	public int CliffUnder(int code) => CliffSheet.Number(Strip(GroundAt(code)?.Layer ?? Open));

	/// <summary>A sheet with the strips under the set's grounds, and more pictures after them.</summary>
	internal TileSheet SheetOf(IEnumerable<Cover> more) => new(Enumerable.Range(0, Layers.Count).Select(Strip).Concat(more), Side, Shaded);

	private Cover Strip(int layer) => _strips.GetOrAdd(FaceOf(layer), strip => new(new("cliff"), strip));

	/// <summary>The strip of a liquid that falls down a cliff.</summary>
	internal Cover FallStrip(int layer) => _fallStrips.GetOrAdd(layer, of => FallOf(of).Strip());

	/// <summary>
	/// What a place of terrain <paramref name="type"/> is drawn as: a ground's number, or past the last of them a kind of
	/// way; -1 when the set does not draw it. A standard type the set does not list is drawn as the nearest one it does (<see cref="StandardTypes"/>). <paramref name="id"/>, when the map's legend names a ground or way, decides it instead.
	/// </summary>
	public int Code(string type, string? id = null) =>
		id is not null && _ids.TryGetValue(id, out var named) ? named : _codes.GetValueOrDefault(type, -1);

	/// <summary>
	/// The numbers of the colours a ground or way, by its <see cref="Code"/>, is drawn with, what stands on it included,
	/// most used first. A smooth set has none to number.
	/// </summary>
	public IEnumerable<int> ColoursOf(int code)
	{
		if (Smooth) return [];
		var arts = GroundAt(code) is { } drawn ? OfGround(drawn with { Cover = (WallOf(code)?.Ground ?? drawn).Cover }) : WaysAt(code)!.Select(way => Ways[way]).SelectMany(OfWay);
		return arts.OfType<Art>().SelectMany(art => art.Pixels).Where(number => number != 0).CountBy(number => number)
			.OrderByDescending(count => count.Value).ThenBy(count => count.Key).Select(count => count.Key);

		static IEnumerable<Art?> OfWay(Way way) => [way.Tile, way.Rim, .. way.Edges.Values.Concat(way.Ends.Values).Select(edge => edge.Rim)];

		IEnumerable<Art?> OfGround(Ground ground)
		{
			var layer = Layers[ground.Layer];
			var deep = layer.Deep < 0 ? null : Layers[layer.Deep].Tiles;
			return [layer.Tiles, deep, layer.PatchTiles, layer.Bank, layer.Cliff, layer.Rim, layer.RimShade, layer.Foam, .. layer.Edges.Values.SelectMany(edge => (Art?[])[edge.Rim, edge.Shade]), .. layer.Overlays.Select(overlay => overlay.Tiles), .. ground.Cover.Select(cover => cover.Picture), .. ground.Scatter.Select(scatter => scatter.Picture)];
		}
	}

	/// <summary>The set <paramref name="spec"/> describes, or every mistake in its pictures.</summary>
	public static Result<TileSet> Compile(PackageTileMapSpec spec, ITilePictureCodec codec)
	{
		var build = new Builder(spec, codec);
		var set = build.Build();
		return build.Problems.Count > 0 ? new Error<string>(string.Join(" ", build.Problems.Distinct())) : set;
	}

	/// <summary>A picture of the set: palette numbers, or in a smooth set colours as <c>0xaarrggbb</c>; 0 is see-through.</summary>
	internal sealed record Art(int Width, int Height, int[] Pixels)
	{
		public int At(int x, int y) => Pixels[y * Width + x];
	}

	/// <summary>Ground that is drawn: one of the set's, or a liquid's deep middle just below it.</summary>
	internal sealed class Layer
	{
		public required Art Tiles { get; init; }
		public int Frames { get; init; } = 1;
		public int[] Weights { get; init; } = [];
		public bool Liquid { get; init; }

		/// <summary>Whether it runs down a cliff as a waterfall.</summary>
		public bool Falls { get; init; }

		/// <summary>Whether a liquid that falls down a cliff has this at its foot, and not dry ground.</summary>
		public bool Catches => Liquid || Falls;

		public bool Straight { get; init; }
		public bool Worn { get; init; }
		public Art? Bank { get; init; }
		public Art? Cliff { get; init; }
		public Art? Rim { get; init; }
		public Art? RimShade { get; init; }
		public Art? Foam { get; init; }

		/// <summary>The rims where it meets some layers, by the number of each.</summary>
		public IReadOnlyDictionary<int, Edge> Edges { get; set; } = new Dictionary<int, Edge>();

		/// <summary>The layers it meets along a straight line with no rim; each has this one too.</summary>
		public IReadOnlySet<int> Joins { get; set; } = new HashSet<int>();

		/// <summary>Whether places of it that touch only at a corner run together (<c>diagonal:</c>).</summary>
		public bool Diagonal { get; init; }

		public Art? PatchTiles { get; init; }
		public TilePatchSpec? Patch { get; init; }

		/// <summary>What lies over its tiles in places, lowest first.</summary>
		public IReadOnlyList<Overlay> Overlays { get; init; } = [];

		/// <summary>The layer a deep middle belongs to; -1 for ground of its own.</summary>
		public int DeepOf { get; init; } = -1;

		/// <summary>The layer of this liquid's deep middle; -1 when it has none.</summary>
		public int Deep { get; set; } = -1;

		/// <summary>How far its edge blends into the ground below it, in tiles, in a smooth set.</summary>
		public float Soft { get; init; }

		/// <summary>Whether its tiles are one picture, laid side by side in order, instead of picked by chance (<c>texture:</c>).</summary>
		public bool Texture { get; init; }

		/// <summary>How many tiles there are in each frame.</summary>
		public int Variants { get; init; } = 1;
	}

	/// <summary>A rim for one meeting, and the one for its right and lower sides.</summary>
	internal sealed record Edge(Art Rim, Art Shade);

	/// <summary>A picture laid over a layer's tiles in places, as large as one frame of them.</summary>
	internal sealed record Overlay(TileOverlaySpec Spec, Art Tiles);

	/// <summary>One of the set's grounds: the layer it is drawn as, what stands on it, and the small things that lie on it.</summary>
	internal sealed record Ground(TileGroundSpec Spec, int Layer, IReadOnlyList<Cover> Cover, IReadOnlyList<Scatter> Scatter)
	{
		/// <summary>Whether it has the ground around it under it, as a wall may.</summary>
		public bool Anywhere { get; init; }
	}

	internal sealed record Scatter(TileScatterSpec Spec, Art Picture)
	{
		public int Width { get; } = Picture.Width / Spec.Variants;
		public int Height => Picture.Height;
	}

	internal sealed record Cover(TileCoverSpec Spec, Art Picture)
	{
		/// <summary>The depth of each pixel: its distance behind the front in pixels, plus 1. 0 for an empty pixel. Null for a flat picture.</summary>
		public Art? Back { get; init; }

		/// <summary>
		/// For a floating object, the depth of the lowest pixel in the first picture. The object is placed so that this pixel is directly above its place on the
		/// map, and the rest is in front of it or behind it. 0 for an object that stands on the ground, whose front is at its place.
		/// </summary>
		public int Front => Spec.Float > 0 && Back is { } back
			? Enumerable.Range(0, Width * Height).Select(at => (Row: at / Width, Far: back.At(at % Width, at / Width) - 1)).Where(point => point.Far >= 0)
				.OrderByDescending(point => point.Row).ThenBy(point => point.Far).Select(point => point.Far).FirstOrDefault()
			: 0;

		/// <summary>The first and last column that are not empty in some frame of a variant, counted from that variant's left side. (0, -1) when all of it is empty.</summary>
		public (int First, int Last) Columns(int variant)
		{
			int[] columns = [.. Enumerable.Range(0, Width).Where(x => Enumerable.Range(0, Picture.Height).Any(y => Picture.At(variant * Width + x, y) != 0))];
			return columns.Length > 0 ? (columns[0], columns[^1]) : (0, -1);
		}

		/// <summary>
		/// The columns and rows that are not empty in some frame of a variant, counted from that variant's top left corner. The last column is before the
		/// first when all of it is empty.
		/// </summary>
		public (int Left, int Right, int Top, int Bottom) Solid(int variant)
		{
			var (left, right) = Columns(variant);
			int[] rows = [.. Enumerable.Range(0, Height).Where(y => Enumerable.Range(left, Math.Max(0, right - left + 1)).Any(x => Enumerable.Range(0, Spec.Frames).Any(frame => Picture.At(variant * Width + x, frame * Height + y) != 0)))];
			return rows.Length > 0 ? (left, right, rows[0], rows[^1]) : (0, -1, 0, -1);
		}

		/// <summary>How far behind its front the back of a variant is in any of its frames, in pixels; 0 for a flat picture.</summary>
		public int Deep(int variant) => Back is not { } back ? 0
			: Math.Max(0, Enumerable.Range(0, back.Height * Width).Max(at => back.At(variant * Width + at % Width, at / Width)) - 1);

		public int Width { get; } = Picture.Width / Spec.Variants;
		public int Height { get; } = Picture.Height / Spec.Frames;
	}

	internal sealed record Way(TileWaySpec Spec, Art Tile, Art? Rim, IReadOnlySet<int> Over, IReadOnlySet<int> Joins)
	{
		/// <summary>The layer always under it; null for that of the ground around it.</summary>
		public int? On { get; init; }

		/// <summary>The other ways it runs on as; each has this one too.</summary>
		public IReadOnlySet<int> RunsOn { get; init; } = new HashSet<int>();

		/// <summary>The rims it has on some layers, and those across it where it runs into some ways, by the number of each.</summary>
		public IReadOnlyDictionary<int, Edge> Edges { get; init; } = new Dictionary<int, Edge>();
		public IReadOnlyDictionary<int, Edge> Ends { get; init; } = new Dictionary<int, Edge>();
	}

	/// <summary>What <paramref name="change"/> makes of evenly spread colours: <see cref="GradeSteps"/> of blue for each of green for each of red, from number 1.</summary>
	private static int[] Grid(Func<int, int> change)
	{
		static int Channel(int step) => step * 255 / (GradeSteps - 1);
		return [0, .. from red in Enumerable.Range(0, GradeSteps)
			from green in Enumerable.Range(0, GradeSteps)
			from blue in Enumerable.Range(0, GradeSteps)
			select change(Channel(red) << 16 | Channel(green) << 8 | Channel(blue))];
	}

	/// <summary>The <see cref="Version"/> of the set <paramref name="spec"/> describes, found without reading its pictures as pictures.</summary>
	public static string VersionOf(PackageTileMapSpec spec)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		hash.AppendData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(spec with { Files = [] }));
		foreach (var file in spec.Files)
		{
			hash.AppendData(Encoding.UTF8.GetBytes($"\n{file.File}\n{file.Content?.Length}\n"));
			hash.AppendData(file.Content ?? []);
		}

		return Convert.ToHexStringLower(hash.GetHashAndReset());
	}

	private sealed class Builder(PackageTileMapSpec spec, ITilePictureCodec codec)
	{
		/// <summary>The most of a picture's width that melts away from each side, at its foot.</summary>
		private const float MaxSoft = 0.45f;

		private readonly int _side = spec.Size;
		private readonly Dictionary<string, TilePicture> _pictures = new(StringComparer.Ordinal);
		private readonly Dictionary<int, byte> _numbers = [];
		private readonly List<int> _colours = [0];

		public List<string> Problems { get; } = [];

		public TileSet Build()
		{
			foreach (var file in spec.Files.Where(file => !file.Unknown))
			{
				if (file.Content is null) Problems.Add($"{file.File} has not been read.");
				else if (codec.Read(file.Content) is TilePicture picture) _pictures[file.File] = picture;
				else Problems.Add($"{file.File} is not a picture that can be read.");
			}

			var set = new TileSet(spec with { Files = [] }, VersionOf(spec), _side);
			var layers = new List<Layer>();
			var layerOf = new Dictionary<string, int>(StringComparer.Ordinal);
			foreach (var ground in spec.Grounds.Where(ground => ground.IsLand))
			{
				var tiles = Tiles(ground.Tiles, ground.Frames, ground.Texture);
				if (ground.Weights.Count > 0 && (ground.Weights.Count != tiles.Width / _side || ground.Weights.Sum() == 0))
					Problems.Add($"{ground.Id}: 'weights' needs one number for each of the {tiles.Width / _side} tiles, not all 0.");
				var deep = -1;
				if (ground.Deep is not null)
				{
					deep = layers.Count;
					var middle = Tiles(ground.Deep, ground.Frames, ground.Texture);
					layers.Add(new Layer { Tiles = middle, Variants = Count(middle, ground.Frames), Texture = ground.Texture, Frames = ground.Frames, Liquid = true, Falls = Falls(ground), DeepOf = deep + 1 });
				}

				layerOf[ground.Id] = layers.Count;
				layers.Add(new Layer
				{
					Tiles = tiles,
					Variants = Count(tiles, ground.Frames),
					Texture = ground.Texture,
					Soft = ground.Soft / 100f,
					Frames = ground.Frames,
					Weights = [.. ground.Weights],
					Liquid = ground.Liquid,
					Falls = Falls(ground),
					Straight = ground.Straight,
					Worn = ground.Straight && ground.Worn,
					Diagonal = ground.Diagonal,
					Bank = Strip(ground.Bank),
					Cliff = Strip(ground.Cliff),
					Rim = Strip(ground.Rim),
					RimShade = Strip(ground.RimShade) ?? Strip(ground.Rim),
					Foam = Strip(ground.Foam, ground.Frames),
					Patch = ground.Patch,
					PatchTiles = ground.Patch is { } patch ? Tiles(patch.Tiles, 1, ground.Texture) : null,
					Overlays = [.. ground.Overlay.Select(overlay => new Overlay(overlay, Over(overlay.Tiles, tiles, ground.Frames)))],
					Deep = deep,
				});
			}

			var joined = spec.Grounds.SelectMany(ground => ground.Joins.Select(id => (From: layerOf.GetValueOrDefault(ground.Id, -1), To: layerOf.GetValueOrDefault(id, -1)))).ToList();
			foreach (var ground in spec.Grounds.Where(ground => ground.IsLand))
			{
				var at = layerOf[ground.Id];
				layers[at].Joins = Both(joined, at);
				layers[at].Edges = Edges(ground.Edges, layerOf);
			}

			set.Layers = layers;
			set.Grounds = [.. spec.Grounds.Select(ground => new Ground(ground, layerOf.GetValueOrDefault(ground.On ?? ground.Id), [.. ground.Cover.Select(Cover)],
				[.. (ground.Scatter ?? spec.Grounds.FirstOrDefault(under => under.Id == ground.On)?.Scatter ?? []).Select(Scatter)]) { Anywhere = ground is { On: null, Wall: not null } })];
			set.Sky = [.. spec.Sky.Select(sky => Cover(new(sky.File) { Variants = sky.Variants, Frames = sky.Frames }))];
			var groundIds = spec.Grounds.Select((ground, at) => (ground.Id, at)).GroupBy(ground => ground.Id).ToDictionary(group => group.Key, group => group.First().at);
			var wayIds = spec.Ways.Select((way, at) => (way.Id, at)).GroupBy(way => way.Id).ToDictionary(group => group.Key, group => group.First().at);
			var run = spec.Ways.SelectMany((way, at) => way.Joins.Where(wayIds.ContainsKey).Select(id => (From: at, To: wayIds[id]))).ToList();
			set.Ways = [.. spec.Ways.Select((way, at) => new Way(way, Tiles(way.Tiles, 1, one: true), Strip(way.Rim),
				way.Over.Select(id => layerOf.GetValueOrDefault(id, -1)).ToHashSet(), way.Joins.Where(groundIds.ContainsKey).Select(id => groundIds[id]).ToHashSet())
			{
				On = way.On is { } on && layerOf.TryGetValue(on, out var under) ? under : null,
				RunsOn = Both(run, at),
				Edges = Edges(way.Edges, layerOf),
				Ends = Edges(way.Edges, wayIds),
			})];
			Name(set);
			var pieces = (spec.Rooms?.Building ?? []).SelectMany(kind => kind.Pictures).ToHashSet(StringComparer.Ordinal);
			foreach (var cover in set.Covers.Where(cover => cover.Width != _side && pieces.Contains(PictureOf(cover))))
				Problems.Add($"{cover.Spec.File}: each picture of a piece of a building is {_side} pixels wide, as a tile is.");

			set.Frames = spec.Grounds.SelectMany(ground => ground.Cover.Select(cover => cover.Frames).Append(ground.Frames)).DefaultIfEmpty(1).Max();
			set.Reach = ReachOf(set);
			set.Open = set.OpenLayer();
			set.Grounds = [.. set.Grounds.Select(ground => ground.Anywhere ? ground with { Layer = set.Open } : ground)];
			Colours(set);
			set.Sheet = new(set.Grounds.SelectMany(ground => ground.Cover), _side, set.Shaded, set.RoomWall, set.FaceOf, set.Roofs(), set.Hangs);
			set.SkySheet = new(set.Sky, _side, set.Shaded);
			return set;
		}

		/// <summary>What <paramref name="at"/> is paired with, whichever of the two names the other.</summary>
		private static HashSet<int> Both(List<(int From, int To)> pairs, int at) =>
			[.. pairs.Where(pair => pair.From == at).Select(pair => pair.To), .. pairs.Where(pair => pair.To == at).Select(pair => pair.From)];

		/// <summary>The rims for those of <paramref name="numbers"/> that some of <paramref name="edges"/> are for, by number.</summary>
		private Dictionary<int, Edge> Edges(IReadOnlyList<TileEdgeSpec> edges, Dictionary<string, int> numbers)
		{
			var rims = new Dictionary<int, Edge>();
			foreach (var edge in edges)
			{
				var rim = Strip(edge.Rim)!;
				var both = new Edge(rim, Strip(edge.RimShade) ?? rim);
				foreach (var id in edge.To.Where(numbers.ContainsKey)) rims.TryAdd(numbers[id], both);
			}

			return rims;
		}

		private void Name(TileSet set)
		{
			for (var i = 0; i < spec.Grounds.Count; i++)
			{
				set._ids.TryAdd(spec.Grounds[i].Id, i);
				foreach (var type in spec.Grounds[i].Types) set._codes.TryAdd(type, i);
			}

			var kinds = new List<int[]>();
			foreach (var type in spec.Ways.SelectMany(way => way.Types).Distinct(StringComparer.Ordinal))
			{
				int[] ways = [.. spec.Ways.Select((way, at) => (way, at)).Where(entry => entry.way.Types.Contains(type)).Select(entry => entry.at)];
				set._codes.TryAdd(type, spec.Grounds.Count + kinds.Count);
				foreach (var way in ways) set._ids.TryAdd(spec.Ways[way].Id, spec.Grounds.Count + kinds.Count);
				kinds.Add(ways);
			}

			set.WayKinds = kinds;

			// The standard types this set does not list are drawn as the nearest one it does.
			var own = new Dictionary<string, int>(set._codes, StringComparer.Ordinal);
			foreach (var word in StandardTypes.All.SelectMany(type => type.Words).Where(word => !own.ContainsKey(word)))
				if (StandardTypes.DrawnAs(word, near => set.GroundAt(own.GetValueOrDefault(near, -1)) is not null, own.ContainsKey) is { } drawn) set._codes[word] = own[drawn];
		}

		/// <summary>The most tiles a picture may be wide and high. A landmark stands alone, so it may be a mountain or a tower that rises over the places behind it.</summary>
		private static (int Wide, int High) Largest(TileCoverSpec cover) => cover.Landmark ? (10, 18) : (4, 5);

		private Cover Cover(TileCoverSpec cover)
		{
			var art = Drawn(cover.File);
			if (art.Width % cover.Variants != 0 || art.Height % cover.Frames != 0)
				Problems.Add($"{cover.File} does not divide into {cover.Variants} across and {cover.Frames} down.");
			else if (Largest(cover) is var (wide, high) && (art.Width / cover.Variants > wide * _side || art.Height / cover.Frames > high * _side))
				Problems.Add($"{cover.File}: each picture may be at most {wide * _side} by {high * _side} pixels.");
			if (Problems.Count > 0) return new(cover, art);
			return Raised(new(cover, cover.Soft > 0 ? Softened(art, cover) : art) { Back = Back(art, cover) is { } back ? Grounded(back, cover, art.Height / cover.Frames) : null }, _side);
		}

		private Scatter Scatter(TileScatterSpec scatter)
		{
			var art = Drawn(scatter.File);
			if (art.Width % scatter.Variants != 0) Problems.Add($"{scatter.File} does not divide into {scatter.Variants} across.");
			else if (art.Width / scatter.Variants > _side || art.Height > _side) Problems.Add($"{scatter.File}: each picture may be at most one tile, {_side} by {_side} pixels.");
			return new(scatter, art);
		}

		/// <summary>The depth of each pixel, taken from the depth picture, or worked out from the depth in tiles as a front wall with a flat roof.</summary>
		private Art? Back(Art art, TileCoverSpec cover)
		{
			if (cover.DepthFile is { } file)
			{
				if (!_pictures.TryGetValue(file, out var picture)) return null;
				if ((picture.Width, picture.Height) != (art.Width, art.Height))
				{
					Problems.Add($"{file} is {picture.Width} by {picture.Height} pixels, but {cover.File} is {art.Width} by {art.Height}. A depth picture must be the same size as its picture.");
					return null;
				}

				var back = new Art(art.Width, art.Height, new int[art.Pixels.Length]);
				for (var at = 0; at < art.Pixels.Length; at++) back.Pixels[at] = art.Pixels[at] == 0 ? 0 : picture.Pixels[at * 4] + 1;
				return back;
			}

			// What is above the walls of a building is its roof, which is as deep as it is high in the picture.
			var deep = (int)Math.Round((cover.Roof > 0 ? (double)art.Height / cover.Frames / _side - cover.Roof : cover.Depth) * _side);
			return deep <= 0 ? null : Walls(art, art.Width / cover.Variants, art.Height / cover.Frames, deep);
		}

		/// <summary>
		/// The picture with its sides melting away, further in the nearer they are to its foot: see-through in a smooth set,
		/// and in a pixel set fewer and fewer pixels.
		/// </summary>
		private Art Softened(Art art, TileCoverSpec cover)
		{
			var (width, height) = (art.Width / cover.Variants, art.Height / cover.Frames);
			var pixels = new int[art.Pixels.Length];
			for (var top = 0; top < art.Height; top += height)
			{
				for (var left = 0; left < art.Width; left += width)
				{
					var deep = Depth(left, top);
					var peak = Enumerable.Range(0, height).FirstOrDefault(y => Enumerable.Range(0, width).Any(x => art.At(left + x, top + y) != 0));
					for (var y = peak; y < height; y++)
					{
						var down = (y - peak + 1f) / (height - peak);
						var band = cover.Soft / 100f * MaxSoft * width * down * MathF.Sqrt(down);
						for (var x = 0; x < width; x++)
						{
							if (art.At(left + x, top + y) is not (not 0 and var pixel)) continue;
							var part = band < 1 ? 1 : Math.Clamp(deep[y * width + x] / band + 0.5f * TileNoise.Ragged(0, x * 3 * TileSet.LeastSide / _side, y * 2 * TileSet.LeastSide / _side), 0, 1);
							part *= part * (3 - 2 * part);
							pixels[(top + y) * art.Width + left + x] = spec.Smooth ? (int)((pixel >>> 24) * part + 0.5f) << 24 | (pixel & 0xffffff)
								: part * 16 > TileDrawing.Dither[(y & 3) * 4 + (x & 3)] + 0.5f ? pixel : 0;
						}
					}
				}
			}

			return new(art.Width, art.Height, pixels);

			// How far each pixel is from the nearest outside the picture's outline, to its sides, above and at its foot.
			float[] Depth(int left, int top)
			{
				var far = new float[width * height];
				for (var y = 0; y < height; y++)
					for (var x = 0; x < width; x++)
						far[y * width + x] = art.At(left + x, top + y) == 0 ? 0 : Math.Min(Math.Min(From(x - 1, y, 1), From(x, y - 1, 1)), Math.Min(From(x - 1, y - 1, 1.414f), From(x + 1, y - 1, 1.414f)));
				for (var y = height - 1; y >= 0; y--)
				{
					for (var x = width - 1; x >= 0; x--)
					{
						var at = y * width + x;
						far[at] = Math.Min(far[at], From(x + 1, y, 1));
						// Its foot melts too, half as far up.
						far[at] = Math.Min(far[at], 2 * (height - y) - 1);
						if (y < height - 1) far[at] = Math.Min(far[at], Math.Min(From(x, y + 1, 1), Math.Min(From(x - 1, y + 1, 1.414f), From(x + 1, y + 1, 1.414f))));
					}
				}

				return far;

				float From(int x, int y, float step) => x < 0 || x >= width || y < 0 ? step : far[y * width + x] + step;
			}
		}

		private Art Tiles(string? file, int frames, bool texture = false, bool one = false)
		{
			var art = Drawn(file);
			var none = new Art(_side, _side * frames, new int[_side * _side * frames]);
			if (file is null || !_pictures.ContainsKey(file)) return none;
			if ((texture ? art.Height % (_side * frames) != 0 : art.Height != _side * frames) || art.Width % _side != 0 || (one && art.Width != _side))
			{
				Problems.Add(one
					? $"{file} is {art.Width} by {art.Height}; it needs one tile, {_side} by {_side}."
					: texture ? $"{file} is {art.Width} by {art.Height}; a texture is a whole number of {_side} by {_side} tiles each way{(frames > 1 ? $", for each of {frames} frames" : "")}."
					: $"{file} is {art.Width} by {art.Height}; it needs a row of {_side} by {_side} tiles{(frames > 1 ? $" for each of {frames} frames" : "")}.");
				return none;
			}

			if (art.Pixels.Any(pixel => spec.Smooth ? pixel >>> 24 < 255 : pixel == 0)) Problems.Add($"{file} has see-through pixels; ground has none.");
			return art;
		}

		/// <summary>An overlay's picture, which has a tile for each of the ground's.</summary>
		private Art Over(string file, Art tiles, int frames)
		{
			var art = Drawn(file);
			var (width, height) = (tiles.Width, tiles.Height / frames);
			if ((art.Width, art.Height) == (width, height)) return art;
			Problems.Add($"{file} is {art.Width} by {art.Height}; an overlay is as large as the ground's own tiles, {width} by {height}{(frames > 1 ? " for one frame" : "")}.");
			return new(width, height, new int[width * height]);
		}

		private int Count(Art tiles, int frames) => tiles.Width / _side * (tiles.Height / _side / frames);

		private Art? Strip(string? file, int frames = 1)
		{
			if (file is null) return null;
			var art = Drawn(file);
			if (art.Width > 4 * _side || art.Height > _side * frames || art.Height % frames != 0)
				Problems.Add($"{file} is {art.Width} by {art.Height}; a strip is at most {4 * _side} wide and {_side} high"
					+ $"{(frames > 1 ? $", with one under another for each of {frames} frames, all the same height" : "")}.");
			return art;
		}

		private Art Drawn(string? file)
		{
			if (file is null || !_pictures.TryGetValue(file, out var picture)) return new(1, 1, [0]);
			var pixels = new int[picture.Width * picture.Height];
			for (var i = 0; i < pixels.Length; i++)
			{
				var at = i * 4;
				var (alpha, colour) = (picture.Pixels[at + 3], picture.Pixels[at] << 16 | picture.Pixels[at + 1] << 8 | picture.Pixels[at + 2]);
				if (spec.Smooth) pixels[i] = alpha == 0 ? 0 : alpha << 24 | colour;
				else if (alpha >= 128) pixels[i] = Number(colour);
			}

			return new(picture.Width, picture.Height, pixels);
		}

		private byte Number(int colour)
		{
			if (_numbers.TryGetValue(colour, out var known)) return known;
			if (_colours.Count > MaxColours)
			{
				Problems.Add($"The set's pictures have more than {MaxColours} colours between them.");
				return 1;
			}

			_colours.Add(colour);
			return _numbers[colour] = (byte)(_colours.Count - 1);
		}

		/// <summary>Gives each colour its shadowed one, and works out every palette's colours by number.</summary>
		private void Colours(TileSet set)
		{
			if (spec.Smooth)
			{
				set.Palettes = [new(TilePaletteIds.Own, "", Grid(colour => colour), null, spec.Light), .. spec.Palettes.Select(palette => palette.Night
					? new TilePalette(palette.Id, palette.Name, Grid(colour => Graded(palette, TileColours.Dark(colour, even: true))),
						Grid(colour => Graded(palette, TileColours.Lamplit(colour, even: true))), palette.Light)
					: new(palette.Id, palette.Name, Grid(colour => Graded(palette, colour)), null, palette.Light))];
				return;
			}

			var drawn = _colours.Count;
			for (var i = 1; i < drawn; i++)
			{
				var shaded = TileColours.Shaded(_colours[i]);
				if (!_numbers.TryGetValue(shaded, out var number))
				{
					_colours.Add(shaded);
					number = _numbers[shaded] = (byte)(_colours.Count - 1);
				}

				set.Shade[i] = number;
			}

			for (var i = drawn; i < 256; i++) set.Shade[i] = (byte)i;

			int[] Filled(Func<int, int> colour)
			{
				var filled = new int[_colours.Count];
				for (var i = 1; i < drawn; i++) filled[i] = colour(_colours[i]);
				for (var i = 1; i < drawn; i++) if (set.Shade[i] >= drawn) filled[set.Shade[i]] = TileColours.Shaded(filled[i]);
				return filled;
			}

			var palettes = new List<TilePalette> { new(TilePaletteIds.Own, "", [.. _colours], null, spec.Light) };
			foreach (var palette in spec.Palettes)
			{
				var changes = Changes(palette);
				palettes.Add(palette.Night
					// Where a lamp shines, night shows what it changes, such as lit windows, and the set's own colours elsewhere.
					? new(palette.Id, palette.Name, Filled(colour => Graded(palette, changes.TryGetValue(colour, out var lit) ? lit : TileColours.Dark(colour))),
						Filled(colour => Graded(palette, changes.TryGetValue(colour, out var lit) ? lit : TileColours.Lamplit(colour))), palette.Light)
					: new(palette.Id, palette.Name, Filled(colour => Graded(palette, changes.GetValueOrDefault(colour, colour))), null, palette.Light));
			}

			set.Palettes = palettes;
		}

		private static int Graded(TilePaletteSpec palette, int colour) => palette.Grade?.Grade(colour) ?? colour;

		private Dictionary<int, int> Changes(TilePaletteSpec palette)
		{
			var changes = new Dictionary<int, int>();
			if (palette.Colours is not { } file || !_pictures.TryGetValue(file, out var picture)) return changes;
			if (picture.Height != 2)
			{
				Problems.Add($"{file} is {picture.Height} pixels high; a palette's colours are two rows, from and to.");
				return changes;
			}

			int Colour(int x, int y)
			{
				var at = (y * picture.Width + x) * 4;
				return picture.Pixels[at] << 16 | picture.Pixels[at + 1] << 8 | picture.Pixels[at + 2];
			}

			for (var x = 0; x < picture.Width; x++) changes[Colour(x, 0)] = Colour(x, 1);
			return changes;
		}
	}
}

/// <summary>
/// A tile set's colours by number, as <c>0xrrggbb</c>; the first is see-through. A smooth set's are what evenly spread
/// colours become, <see cref="TileSet.GradeSteps"/> of blue for each of green for each of red.
/// </summary>
/// <param name="Lit">The colours where a lamp shines; null when this palette lights none.</param>
/// <param name="Light">The light the browser adds over them; null for none.</param>
public sealed record TilePalette(string Id, string Name, int[] Colours, int[]? Lit, MapLightDto? Light = null);
