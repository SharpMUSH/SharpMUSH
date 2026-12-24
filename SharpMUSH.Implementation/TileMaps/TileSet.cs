using System.Security.Cryptography;
using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>
/// A tile set ready to draw with: its pictures as grids of palette numbers, its grounds stacked lowest first, and the
/// colours of each palette. Number 0 is see-through.
/// </summary>
public sealed class TileSet
{
	/// <summary>The side of a tile, in pixels.</summary>
	public const int Side = 16;

	/// <summary>The most colours a set's pictures may have between them: each may need a shadowed one beside it, and a pixel's number is one byte.</summary>
	public const int MaxColours = 120;

	/// <summary>The deepest bank, cliff or foam strip.</summary>
	public const int MaxStrip = 16;

	/// <summary>The largest one picture of something standing on a place may be.</summary>
	public const int MaxCoverWidth = 48, MaxCoverHeight = 64;

	private readonly Dictionary<string, int> _codes = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);

	private TileSet(PackageTileMapSpec spec, string version) => (Spec, Version) = (spec, version);

	public PackageTileMapSpec Spec { get; }

	/// <summary>Changes whenever the set or one of its pictures does.</summary>
	public string Version { get; }

	/// <summary>How many frames a drawing has.</summary>
	public int Frames { get; private set; } = 1;

	/// <summary>How far outside a picture a place may reach into it, in pixels.</summary>
	public int Reach { get; private set; } = MaxStrip + 4;

	public IReadOnlyList<TilePalette> Palettes { get; private set; } = [];

	internal IReadOnlyList<Layer> Layers { get; private set; } = [];
	internal IReadOnlyList<Ground> Grounds { get; private set; } = [];
	internal IReadOnlyList<Way> Ways { get; private set; } = [];

	/// <summary>The ways a place of each kind of way may be drawn as, by kind.</summary>
	internal IReadOnlyList<int[]> WayKinds { get; private set; } = [];

	/// <summary>The number of each colour in shadow.</summary>
	internal byte[] Shade { get; } = new byte[256];

	/// <summary>
	/// What a place of terrain <paramref name="type"/> is drawn as: a ground's number, or past the last of them a kind of
	/// way; -1 when the set does not draw it. <paramref name="id"/>, when the map's legend names a ground or way, decides it instead.
	/// </summary>
	public int Code(string type, string? id = null) =>
		id is not null && _ids.TryGetValue(id, out var named) ? named : _codes.GetValueOrDefault(type, -1);

	/// <summary>The set <paramref name="spec"/> describes, or every mistake in its pictures.</summary>
	public static Result<TileSet> Compile(PackageTileMapSpec spec, ITilePictureCodec codec)
	{
		var build = new Builder(spec, codec);
		var set = build.Build();
		return build.Problems.Count > 0 ? new Error<string>(string.Join(" ", build.Problems.Distinct())) : set;
	}

	/// <summary>A grid of palette numbers.</summary>
	internal sealed record Art(int Width, int Height, byte[] Numbers)
	{
		public byte At(int x, int y) => Numbers[y * Width + x];
	}

	/// <summary>Ground that is drawn: one of the set's, or a liquid's deep middle just below it.</summary>
	internal sealed class Layer
	{
		public required Art Tiles { get; init; }
		public int Frames { get; init; } = 1;
		public int[] Weights { get; init; } = [];
		public bool Liquid { get; init; }
		public bool Straight { get; init; }
		public Art? Bank { get; init; }
		public Art? Cliff { get; init; }
		public Art? Rim { get; init; }
		public Art? RimShade { get; init; }
		public Art? Foam { get; init; }
		public Art? PatchTiles { get; init; }
		public TilePatchSpec? Patch { get; init; }

		/// <summary>The layer a deep middle belongs to; -1 for ground of its own.</summary>
		public int DeepOf { get; init; } = -1;

		/// <summary>The layer of this liquid's deep middle; -1 when it has none.</summary>
		public int Deep { get; set; } = -1;

		public int Variants => Tiles.Width / Side;
	}

	internal sealed record Ground(int Layer, IReadOnlyList<Cover> Cover);

	internal sealed record Cover(TileCoverSpec Spec, Art Picture)
	{
		public int Width { get; } = Picture.Width / Spec.Variants;
		public int Height { get; } = Picture.Height / Spec.Frames;
	}

	internal sealed record Way(TileWaySpec Spec, Art Tile, Art? Rim, IReadOnlySet<int> Over, IReadOnlySet<int> Joins);

	private sealed class Builder(PackageTileMapSpec spec, ITilePictureCodec codec)
	{
		private readonly Dictionary<string, TilePicture> _pictures = new(StringComparer.Ordinal);
		private readonly Dictionary<int, byte> _numbers = [];
		private readonly List<int> _colours = [0];

		public List<string> Problems { get; } = [];

		public TileSet Build()
		{
			foreach (var file in spec.Files)
			{
				if (file.Content is null) Problems.Add($"{file.File} has not been read.");
				else if (codec.Read(file.Content) is TilePicture picture) _pictures[file.File] = picture;
				else Problems.Add($"{file.File} is not a PNG picture that can be read.");
			}

			var set = new TileSet(spec, VersionOf(spec));
			var layers = new List<Layer>();
			var layerOf = new Dictionary<string, int>(StringComparer.Ordinal);
			foreach (var ground in spec.Grounds.Where(ground => ground.On is null))
			{
				var tiles = Tiles(ground.Tiles, ground.Frames);
				if (ground.Weights.Count > 0 && (ground.Weights.Count != tiles.Width / Side || ground.Weights.Sum() == 0))
					Problems.Add($"{ground.Id}: 'weights' needs one number for each of the {tiles.Width / Side} tiles, not all 0.");
				var deep = -1;
				if (ground.Deep is not null)
				{
					deep = layers.Count;
					layers.Add(new Layer { Tiles = Tiles(ground.Deep, ground.Frames), Frames = ground.Frames, Liquid = true, DeepOf = deep + 1 });
				}

				layerOf[ground.Id] = layers.Count;
				layers.Add(new Layer
				{
					Tiles = tiles,
					Frames = ground.Frames,
					Weights = [.. ground.Weights],
					Liquid = ground.Liquid,
					Straight = ground.Straight,
					Bank = Strip(ground.Bank),
					Cliff = Strip(ground.Cliff),
					Rim = Strip(ground.Rim),
					RimShade = Strip(ground.RimShade) ?? Strip(ground.Rim),
					Foam = Strip(ground.Foam, ground.Frames),
					Patch = ground.Patch,
					PatchTiles = ground.Patch is { } patch ? Tiles(patch.Tiles, 1) : null,
					Deep = deep,
				});
			}

			set.Layers = layers;
			set.Grounds = [.. spec.Grounds.Select(ground => new Ground(layerOf.GetValueOrDefault(ground.On ?? ground.Id), [.. ground.Cover.Select(Cover)]))];
			var groundIds = spec.Grounds.Select((ground, at) => (ground.Id, at)).GroupBy(ground => ground.Id).ToDictionary(group => group.Key, group => group.First().at);
			set.Ways = [.. spec.Ways.Select(way => new Way(way, Tiles(way.Tiles, 1, one: true), Strip(way.Rim),
				way.Over.Select(id => layerOf.GetValueOrDefault(id, -1)).ToHashSet(), way.Joins.Select(id => groundIds.GetValueOrDefault(id, -1)).ToHashSet()))];
			Name(set);

			var frames = spec.Grounds.SelectMany(ground => ground.Cover.Select(cover => cover.Frames).Append(ground.Frames)).DefaultIfEmpty(1).Max();
			set.Frames = frames;
			foreach (var cover in spec.Grounds.SelectMany(ground => ground.Cover))
			{
				var size = _pictures.GetValueOrDefault(cover.File);
				var reach = Math.Max((size?.Width ?? 0) / cover.Variants / 2 + Side, (size?.Height ?? 0) / cover.Frames + Side);
				foreach (var light in cover.Light) reach = Math.Max(reach, Math.Max(Math.Abs(light.X), Math.Abs(light.Y)) + light.Reach + Side);
				set.Reach = Math.Max(set.Reach, reach);
			}

			Colours(set);
			return set;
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
		}

		private Cover Cover(TileCoverSpec cover)
		{
			var art = Numbered(cover.File);
			if (art.Width % cover.Variants != 0 || art.Height % cover.Frames != 0)
				Problems.Add($"{cover.File} does not divide into {cover.Variants} across and {cover.Frames} down.");
			else if (art.Width / cover.Variants > MaxCoverWidth || art.Height / cover.Frames > MaxCoverHeight)
				Problems.Add($"{cover.File}: each picture may be at most {MaxCoverWidth} by {MaxCoverHeight} pixels.");
			return new(cover, art);
		}

		private Art Tiles(string? file, int frames, bool one = false)
		{
			var art = Numbered(file);
			if (file is null || art.Numbers.Length == 0) return new(Side, Side * frames, new byte[Side * Side * frames]);
			if (art.Height != Side * frames || art.Width % Side != 0 || (one && art.Width != Side))
			{
				Problems.Add(one
					? $"{file} is {art.Width} by {art.Height}; it needs one tile, {Side} by {Side}."
					: $"{file} is {art.Width} by {art.Height}; it needs a row of {Side} by {Side} tiles{(frames > 1 ? $" for each of {frames} frames" : "")}.");
				return new(Side, Side * frames, new byte[Side * Side * frames]);
			}

			if (art.Numbers.Contains((byte)0)) Problems.Add($"{file} has see-through pixels; ground has none.");
			return art;
		}

		private Art? Strip(string? file, int frames = 1)
		{
			if (file is null) return null;
			var art = Numbered(file);
			if (art.Width > MaxCoverHeight || art.Height > MaxStrip * frames || art.Height % frames != 0)
				Problems.Add($"{file} is {art.Width} by {art.Height}; a strip is at most {MaxCoverHeight} wide and {MaxStrip} high"
					+ $"{(frames > 1 ? $" for each of {frames} frames" : "")}.");
			return art;
		}

		private Art Numbered(string? file)
		{
			if (file is null || !_pictures.TryGetValue(file, out var picture)) return new(1, 1, [0]);
			var numbers = new byte[picture.Width * picture.Height];
			for (var i = 0; i < numbers.Length; i++)
			{
				var at = i * 4;
				if (picture.Pixels[at + 3] < 128) continue;
				numbers[i] = Number(picture.Pixels[at] << 16 | picture.Pixels[at + 1] << 8 | picture.Pixels[at + 2]);
			}

			return new(picture.Width, picture.Height, numbers);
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
			var drawn = _colours.Count;
			for (var i = 1; i < drawn; i++)
			{
				var shaded = Shaded(_colours[i]);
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
				for (var i = 1; i < drawn; i++) if (set.Shade[i] >= drawn) filled[set.Shade[i]] = Shaded(filled[i]);
				return filled;
			}

			var palettes = new List<TilePalette> { new(TilePaletteIds.Own, "", [.. _colours], null) };
			foreach (var palette in spec.Palettes)
			{
				var changes = Changes(palette);
				palettes.Add(palette.Night
					// Where a lamp shines, night shows what it changes, such as lit windows, and the set's own colours elsewhere.
					? new(palette.Id, palette.Name, Filled(colour => changes.TryGetValue(colour, out var lit) ? lit : Dark(colour)),
						Filled(colour => changes.TryGetValue(colour, out var lit) ? lit : Lamplit(colour)))
					: new(palette.Id, palette.Name, Filled(colour => changes.GetValueOrDefault(colour, colour)), null));
			}

			set.Palettes = palettes;
		}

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

		private static int Shaded(int colour) => Mix(colour, 0.68, 0, 0.70, 0, 0.80, 0);
		private static int Dark(int colour) => Mix(colour, 0.38, 6, 0.40, 12, 0.38, 28);
		private static int Lamplit(int colour) => Mix(colour, 0.98, 10, 0.86, 4, 0.62, 0);

		/// <summary>A colour made from another, rounded to the 32 steps a channel the pictures of the time had.</summary>
		private static int Mix(int colour, double r, int addR, double g, int addG, double b, int addB)
		{
			static int Step(double value)
			{
				var five = (int)Math.Clamp(value, 0, 255) >> 3;
				return five << 3 | five >> 2;
			}

			return Step((colour >> 16) * r + addR) << 16 | Step((colour >> 8 & 255) * g + addG) << 8 | Step((colour & 255) * b + addB);
		}

		private static string VersionOf(PackageTileMapSpec spec)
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
	}
}

/// <summary>A tile set's colours by number, as <c>0xrrggbb</c>; the first is see-through.</summary>
/// <param name="Lit">The colours where a lamp shines; null when this palette lights none.</param>
public sealed record TilePalette(string Id, string Name, int[] Colours, int[]? Lit);
