using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>tile_maps:</c> block of a <c>kind: tile_map</c> package (format 1.33).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>kind: tile_map</c> and <c>tile_maps:</c>.</summary>
	public static PackageFormatVersion TileMapFormat { get; } = new(1, 33);

	/// <summary>The most tile sets one package may ship.</summary>
	public const int MaxPackageTileMaps = 10;

	/// <summary>The most grounds, and the most ways, one set may have.</summary>
	public const int MaxTileGrounds = 60;

	/// <summary>The most kinds of building a tile set has.</summary>
	public const int MaxTileBuildings = 12;

	/// <summary>The most kinds of picture that may stand on one ground.</summary>
	public const int MaxTileCover = 12;

	/// <summary>The most palettes one set may have, besides its own.</summary>
	public const int MaxTilePalettes = 12;

	/// <summary>The most edges one ground or way may have for its neighbours.</summary>
	public const int MaxTileEdges = 16;

	/// <summary>The most genres one set may name.</summary>
	public const int MaxTileMapGenres = 24;

	/// <summary>The most kinds of creature, leaf or snow one set may have.</summary>
	public const int MaxTileSky = 24;

	/// <summary>The most places across and down in a set's <c>sample</c>.</summary>
	public const int MaxTileSampleWidth = 24, MaxTileSampleHeight = 16;

	/// <summary>
	/// The key under which a set, and each of its grounds, ways and pictures, holds what other packages have to say about it: one entry per
	/// package id. The server keeps the entries with the set and gives them no meaning.
	/// </summary>
	private const string TileExtensions = "extensions";

	private static readonly IReadOnlySet<string> KnownTileMapKeys = Keys("id", "name", "scale", "genres", "sample", "size", "style", "ground", "ways", "palettes", "light", "beyond", "sky", "rooms", "solid", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTileGroundKeys = Keys("id", "types", "category", "tags", "on", "tiles", "texture", "frames", "weights", "liquid", "deep",
		"bank", "cliff", "rim", "rim_shade", "foam", "soft", "straight", "worn", "joins", "edges", "diagonal", "patch", "overlay", "scatter", "cover", "light", "wall", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTileWallKeys = Keys("file", "depth", "light", "looks", "tower", "gate", "hex", "pointy", "diagonal", "water", "joins", "of", "part");
	private static readonly IReadOnlySet<string> KnownTileWallPictureKeys = Keys("file", "depth", "light");
	private static readonly IReadOnlySet<string> KnownTileTowerKeys = Keys("file", "depth", "light", "every");
	private static readonly IReadOnlySet<string> KnownTileEdgeKeys = Keys("to", "rim", "rim_shade");
	private static readonly IReadOnlySet<string> KnownTileRoomsKeys = Keys("layout", "room", "exit", "around", "buildings", "land", "houses", "rows", "gardens", "corners", "afloat", "door", "side_door", "front_door", "windows", "stairs_up", "stairs_down", "merge", "building", "inside", "wall", "wall_width", "facing");
	private static readonly IReadOnlySet<string> KnownTileBuildingKeys = Keys("types", "front", "door", "window", "roof", "ridge", "chimney", "behind", "back", "flat");
	private static readonly IReadOnlySet<string> KnownTileFacingKeys = Keys("north", "east", "west");
	private static readonly IReadOnlySet<string> KnownTilePatchKeys = Keys("tiles", "size", "chance");
	private static readonly IReadOnlySet<string> KnownTileOverlayKeys = Keys("tiles", "size", "chance", "edge");
	private static readonly IReadOnlySet<string> KnownTileClumpKeys = Keys("size", "chance");
	private static readonly IReadOnlySet<string> KnownTileScatterKeys = Keys("file", "variants", "kinds", "count", "chance", "clump", "spread", "ring", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTileCoverKeys = Keys("file", "category", "tags", "variants", "kinds", "frames", "chance", "clump", "stands", "group", "landmark", "between", "stray", "soft", "shadow", "float", "depth", "solid", "roof", "light", "flame", "smoke", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTileSmokeKeys = Keys("at", "colour", "strength", "size", "rise");
	private static readonly IReadOnlySet<string> KnownTileGlowKeys = Keys("colour", "reach", "strength", "flicker");
	private static readonly IReadOnlySet<string> KnownTileFlameKeys = Keys("colour", "strength", "flicker");
	private static readonly IReadOnlySet<string> KnownTileSkyKeys = Keys("id", "name", "file", "variants", "frames", "motion", "speed", "height", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTileWayKeys = Keys("id", "types", "over", "on", "joins", "tiles", "width", "rim", "edges", "turn", "wide", TileExtensions);
	private static readonly IReadOnlySet<string> KnownTilePaletteKeys = Keys("id", "name", "colours", "night", "grade", "light");
	private static readonly IReadOnlySet<string> KnownTileLightKeys = Keys("glow", "clouds", "mist", "blur");

	private static readonly IReadOnlySet<string> KnownTileGradeKeys =
		Keys("brightness", "contrast", "saturation", "hue", "shadows", "highlights", "strength");

	/// <summary>The largest value of <c>float:</c>, in tiles.</summary>
	private const double MaxTileFloat = 4;

	/// <summary>The largest value of <c>roof:</c>, in tiles.</summary>
	private const double MaxTileWalls = 6;

	/// <summary>The largest value of <c>depth:</c>, in tiles.</summary>
	private const double MaxTileDepth = 3;

	/// <summary>The one value of <c>shadow:</c>, for a shadow in the shape of the picture.</summary>
	private const string CastShadow = "cast";

	private static readonly string[] TilePictureEndings = [".png", ".webp"];

	private static HashSet<string> Keys(params string[] keys) => new(keys, StringComparer.Ordinal);

	/// <summary>
	/// Reads <c>tile_maps:</c>: required for a tile map package, forbidden otherwise. Each set names its grounds, lowest
	/// first, its ways and its palettes. The pictures it names are read later (<see cref="PackageThemeFiles"/>), and what
	/// is in them is checked when the package is planned.
	/// </summary>
	private static IReadOnlyList<PackageTileMapSpec> ReadTileMaps(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("tile_maps", out var node) && node is not null;
		if (kind != PackageKind.TileMap)
		{
			if (present) issues.Add(PackageManifestIssue.Error("tile_maps", "'tile_maps' is only valid when 'kind: tile_map'."));
			return [];
		}

		if (format.Major == TileMapFormat.Major && format.Minor < TileMapFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error("kind",
				$"'kind: tile_map' needs format {TileMapFormat} or later; set format: \"{TileMapFormat}\"."));
		}

		foreach (var key in ThemeForbiddenKeys
			.Concat(["themes", "layout_styles", "sound_packs", "theme_styles", "preferences", "commands", "slots", "contributes"])
			.Where(doc.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error(key, $"A tile map package ships tile sets only. Remove '{key}'."));
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("tile_maps", "A tile map package requires a 'tile_maps' list."));
			return [];
		}

		if (node is not List<object> { Count: > 0 and <= MaxPackageTileMaps })
		{
			issues.Add(PackageManifestIssue.Error("tile_maps", $"'tile_maps' must be a list of 1 to {MaxPackageTileMaps} tile sets."));
			return [];
		}

		var sets = new List<PackageTileMapSpec>();
		foreach (var (entry, path) in Entries(doc, "tile_maps", "tile_maps", KnownTileMapKeys, issues))
		{
			var before = issues.Count(issue => issue.Severity == PackageManifestIssueSeverity.Error);
			var set = new TileMapReader(issues).Read(entry, path);
			if (sets.Any(s => s.Id == set.Id))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.id", $"Tile set '{set.Id}' is listed twice."));
			}
			else if (issues.Count(issue => issue.Severity == PackageManifestIssueSeverity.Error) == before)
			{
				sets.Add(set);
			}
		}

		return sets;
	}

	/// <summary>
	/// The set that <paramref name="source"/> describes (<see cref="PackageTileMapSpec.Source"/>), read as this server reads a manifest,
	/// or every mistake this server finds in it.
	/// </summary>
	[Experimental(PluginContractDiagnostics.Maps)]
	public static Result<PackageTileMapSpec> ReadTileMap(string source)
	{
		if (Read(JsonNode.Parse(source)) is not Dictionary<object, object> entry) return new Error<string>("It is not a tile set.");
		var issues = new List<PackageManifestIssue>();
		var set = new TileMapReader(issues).Read(Normalize(entry), "set");
		var errors = issues.Where(issue => issue.Severity == PackageManifestIssueSeverity.Error).Select(issue => $"{issue.Path}: {issue.Message}").ToList();
		return errors.Count > 0 ? new Error<string>(string.Join(' ', errors)) : set;

		// As the manifest's YAML is read: every value is text.
		static object? Read(JsonNode? node) => node switch
		{
			JsonObject map => map.ToDictionary(pair => (object)pair.Key, pair => Read(pair.Value)!),
			JsonArray list => list.Select(item => Read(item)!).ToList(),
			_ => node?.GetValue<string>(),
		};
	}

	/// <summary>A part of a manifest as JSON, for <see cref="ReadTileMap"/>.</summary>
	private static JsonNode Written(object? node) => node switch
	{
		Dictionary<string, object?> map => new JsonObject(map.Select(pair => KeyValuePair.Create(pair.Key, Item(pair.Value)))),
		Dictionary<object, object> map => new JsonObject(map.Select(pair => KeyValuePair.Create(pair.Key.ToString() ?? "", Item(pair.Value)))),
		List<object> list => new JsonArray([.. list.Select(Item)]),
		_ => JsonValue.Create(node?.ToString() ?? "")!,
	};

	private static JsonNode? Item(object? node) => node is null ? null : Written(node);

	/// <summary>Reads one tile set, noting each picture it names and every mistake.</summary>
	private sealed class TileMapReader(List<PackageManifestIssue> issues)
	{
		/// <summary>The side of the set's tiles, which every other size in it is measured against, and whether its pictures keep every colour.</summary>
		private int _size = 16;
		private bool _smooth;
		private bool _solid = true;

		private readonly List<string> _files = [];

		public PackageTileMapSpec Read(Dictionary<string, object?> entry, string path)
		{
			var id = Id(entry, path);
			var name = Name(entry, path);
			Extensions(entry, path);
			_size = Number(entry, "size", path, 16, 16, MaxTileSize);
			if (_size % 8 != 0) Error($"{path}.size", $"'size' is a multiple of 8, from 16 to {MaxTileSize}.");
			var style = Style(entry, path);
			_smooth = style == TileStyles.Smooth;
			_solid = Switch(entry, "solid", path);
			var grounds = new List<TileGroundSpec>();
			foreach (var (ground, at) in List(entry, "ground", $"{path}.ground", KnownTileGroundKeys, MaxTileGrounds, required: true))
			{
				grounds.Add(Ground(ground, at, grounds));
			}

			if (grounds.Count > 0 && grounds.All(ground => ground.Wall is not null)) Error($"{path}.ground", "A set needs a ground with 'tiles' for its walls to stand on.");

			var ways = List(entry, "ways", $"{path}.ways", KnownTileWayKeys, MaxTileGrounds).Select(way => Way(way.Entry, way.Path, grounds)).ToList();
			Meetings(grounds, ways, path);
			var palettes = List(entry, "palettes", $"{path}.palettes", KnownTilePaletteKeys, MaxTilePalettes)
				.Select(palette => Palette(palette.Entry, palette.Path)).ToList();

			var sky = List(entry, "sky", $"{path}.sky", KnownTileSkyKeys, MaxTileSky).Select(flying => Sky(flying.Entry, flying.Path)).ToList();

			Unique(sky.Select(flying => flying.Id), $"{path}.sky", "sky");
			Unique(grounds.Select(ground => ground.Id).Concat(ways.Select(way => way.Id)), $"{path}.ground", "ground or way");
			Unique(palettes.Select(palette => palette.Id).Prepend(TilePaletteIds.Own), $"{path}.palettes", "palette");
			foreach (var type in grounds.SelectMany(ground => ground.Types).Concat(ways.SelectMany(way => way.Types).Distinct())
				.GroupBy(type => type).Where(group => group.Count() > 1))
			{
				Error($"{path}.ground", $"The type '{type.Key}' is drawn as two things.");
			}

			var rooms = entry.GetValueOrDefault("rooms") is null ? null : Rooms(Map(entry, "rooms", $"{path}.rooms", KnownTileRoomsKeys), $"{path}.rooms", grounds, ways);
			var light = Light(entry, path);
			var known = _files.Distinct(StringComparer.Ordinal).ToList();
			return new PackageTileMapSpec(id, name, grounds)
			{
				Size = _size,
				Style = style,
				Scale = Scale(entry, path),
				Genres = Genres(entry, path),
				Sample = Sample(entry, path, [.. grounds.SelectMany(ground => ground.Types), .. ways.SelectMany(way => way.Types)]),
				Ways = ways,
				Palettes = palettes,
				Light = light,
				Beyond = Beyond(entry, path),
				Sky = sky,
				Rooms = rooms,
				Files = [.. known.Select(file => new PackageTileFile(file)), .. PicturesIn(entry).Distinct(StringComparer.Ordinal).Except(known).Select(file => new PackageTileFile(file) { Unknown = true })],
				Source = Written(entry).ToJsonString(),
			};
		}

		/// <summary>Every picture that anything in <paramref name="node"/> names, whether or not this server knows the setting.</summary>
		private static IEnumerable<string> PicturesIn(object? node) => node switch
		{
			Dictionary<string, object?> map => map.Values.SelectMany(PicturesIn),
			Dictionary<object, object> map => map.Values.SelectMany(PicturesIn),
			List<object> list => list.SelectMany(PicturesIn),
			string text when PictureFile(text) is { } file => [file],
			_ => [],
		};

		private string Scale(Dictionary<string, object?> entry, string path)
		{
			if (entry.ContainsKey("scale") && Text(entry, "scale") is { } scale && TileScales.All.Contains(scale)) return scale;
			Error($"{path}.scale", $"'scale' is required: how much ground one tile covers, one of {string.Join(", ", TileScales.All)}.");
			return "";
		}

		private int? Beyond(Dictionary<string, object?> entry, string path)
		{
			if (!entry.ContainsKey("beyond")) return null;
			var colour = TileColours.Read(Text(entry, "beyond") ?? "");
			if (colour is null) Error($"{path}.beyond", "'beyond' needs a colour such as \"#12101a\", in quotes.");
			return colour;
		}

		/// <summary>How maps of rooms are drawn. Every type, ground and picture it names must be one the set has.</summary>
		private TileRoomsSpec Rooms(Dictionary<string, object?> entry, string path, IReadOnlyList<TileGroundSpec> grounds, IReadOnlyList<TileWaySpec> ways)
		{
			var land = grounds.SelectMany(ground => ground.Types).ToHashSet(StringComparer.Ordinal);
			var drawn = land.Concat(ways.SelectMany(way => way.Types)).ToHashSet(StringComparer.Ordinal);
			var ids = grounds.Select(ground => ground.Id).ToHashSet(StringComparer.Ordinal);
			var pictures = grounds.SelectMany(ground => ground.Cover).Select(cover => Path.GetFileNameWithoutExtension(cover.File).ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
			var variants = grounds.SelectMany(ground => ground.Cover).ToLookup(cover => Path.GetFileNameWithoutExtension(cover.File).ToLowerInvariant(), cover => cover.Variants);
			var layout = Text(entry, "layout")?.ToLowerInvariant() ?? TileLayouts.Streets;
			if (!TileLayouts.All.Contains(layout)) Error($"{path}.layout", $"'{layout}' is not a layout: it is 'streets' or 'indoors'.");
			var around = Named("around", land, "a type of ground this set draws");
			if (around.Count is 0 or > 2) Error($"{path}.around", "'around' needs one or two terrain types.");
			return new(One("room", land), One("exit", drawn), around)
			{
				Layout = layout,
				Buildings = Named("buildings", ids, "a ground of this set"),
				Land = Named("land", ids, "a ground of this set"),
				Houses = Named("houses", pictures, "a picture that stands on one of the set's grounds"),
				Gardens = Named("gardens", pictures, "a picture that stands on one of the set's grounds"),
				Corners = Named("corners", pictures, "a picture that stands on one of the set's grounds"),
				Afloat = Named("afloat", pictures, "a picture that stands on one of the set's grounds"),
				Door = Picture("door"),
				WallWidth = Indoors("wall_width") ? Number(entry, "wall_width", path, 0, 0, _size) : 0,
				SideDoor = Picture("side_door"),
				FrontDoor = Picture("front_door"),
				Windows = Indoors("windows") ? Named("windows", pictures, "a picture that stands on one of the set's grounds") : [],
				StairsUp = Stairs("stairs_up"),
				StairsDown = Stairs("stairs_down"),
				Merge = Named("merge", land, "a type of ground this set draws"),
				Building = Streets("building") ? Buildings() : [],
				Inside = Inside(),
				Wall = Wall("wall"),
				Rows = Wall("rows"),
				Facing = Facing(),
			};

			// The other sides of buildings, by the picture of each from the front.
			Dictionary<string, TileFacingSpec> Facing()
			{
				var facing = new Dictionary<string, TileFacingSpec>(StringComparer.Ordinal);
				if (entry.GetValueOrDefault("facing") is null) return facing;
				if (layout == "indoors") Error($"{path}.facing", "'facing' is only for 'layout: streets'.");
				if (entry["facing"] is not Dictionary<object, object> buildings)
				{
					Error($"{path}.facing", "'facing' lists buildings by picture, each with the pictures of its other sides.");
					return facing;
				}

				foreach (var (name, given) in buildings)
				{
					var front = (name.ToString() ?? "").ToLowerInvariant();
					var at = $"{path}.facing.{front}";
					if (!pictures.Contains(front)) Error(at, $"'{front}' is not a picture that stands on one of the set's grounds.");
					if (given is not Dictionary<object, object>)
					{
						Error(at, "Name the pictures of the building's other sides: 'north', 'east' and 'west'.");
						continue;
					}

					var sides = Map(new() { ["sides"] = given }, "sides", at, KnownTileFacingKeys);
					facing[front] = new(Side("north"), Side("east"), Side("west"));

					string? Side(string key)
					{
						if (Text(sides, key)?.ToLowerInvariant() is not { } side) return null;
						if (!pictures.Contains(side)) Error($"{at}.{key}", $"'{side}' is not a picture that stands on one of the set's grounds.");
						return side;
					}
				}

				return facing;
			}

			string? Inside()
			{
				if (!Streets("inside")) return null;
				if (entry.GetValueOrDefault("building") is null) Error($"{path}.inside", "'inside' is for a set with a 'building'.");
				var name = Text(entry, "inside")?.ToLowerInvariant() ?? "";
				if (name.Split('/') is not { Length: 1 or 2 } parts || !parts.All(part => PackageSlugRegex().IsMatch(part))) Error($"{path}.inside", $"'{name}' is not a tile set: name one of this package, or 'package/set'.");
				return name;
			}

			List<TileBuildingSpec> Buildings()
			{
				List<TileBuildingSpec> kinds = [.. List(entry, "building", $"{path}.building", KnownTileBuildingKeys, MaxTileBuildings).Select(building => Building(building.Entry, building.Path))];

				// A picture is drawn with one roof, so it can't be part of a level one and a sloping one.
				var sloping = kinds.Where(kind => !kind.Flat).SelectMany(kind => kind.Pictures).ToHashSet(StringComparer.Ordinal);
				foreach (var name in kinds.Where(kind => kind.Flat).SelectMany(kind => kind.Pictures).Distinct().Where(sloping.Contains))
					Error($"{path}.building", $"'{name}' is used for a level roof and a sloping one. Give each its own picture.");
				return kinds;
			}

			TileBuildingSpec Building(Dictionary<string, object?> building, string at)
			{
				// A level roof is the same in every row but the last.
				var flat = Switch(building, "flat", at);
				var roof = Piece("roof")!;
				return new(Piece("front")!, roof, Row("ridge"), Row("behind"), Piece("back")!)
				{
					Flat = flat,
					Types = Types(building, "types", at),
					Door = Piece("door", false),
					Window = Piece("window", false),
					Chimney = Piece("chimney", false),
				};

				string Row(string key) => flat && building.GetValueOrDefault(key) is null ? roof : Piece(key)!;

				string? Piece(string key, bool needed = true)
				{
					if (!needed && building.GetValueOrDefault(key) is null) return null;
					var name = Text(building, key)?.ToLowerInvariant() ?? "";
					if (!pictures.Contains(name)) Error($"{at}.{key}", $"'{key}' needs a picture that stands on one of the set's grounds, not '{name}'.");
					else if (needed && grounds.SelectMany(ground => ground.Cover).First(cover => Path.GetFileNameWithoutExtension(cover.File).Equals(name, StringComparison.OrdinalIgnoreCase)).Variants < 3)
						Error($"{at}.{key}", $"'{name}' needs at least three variants: the left end, the right end, and one to go between.");
					return name;
				}
			}

			// Whether the key is there. Only a set drawn as streets has buildings seen from outside.
			bool Streets(string key)
			{
				if (entry.GetValueOrDefault(key) is null) return false;
				if (layout != "streets") Error($"{path}.{key}", $"'{key}' is only for 'layout: streets'.");
				return true;
			}

			string? Wall(string key)
			{
				if (Text(entry, key)?.ToLowerInvariant() is not { } id) return null;
				if (layout == "indoors") Error($"{path}.{key}", $"'{key}' is only for 'layout: streets'.");
				else if (grounds.FirstOrDefault(ground => ground.Id == id) is not { Wall.Of: null }) Error($"{path}.{key}", $"'{id}' is not a ground of this set with a 'wall' of its own.");
				else if (grounds.First(ground => ground.Id == id).Types.Count == 0) Error($"{path}.{key}", $"'{id}' needs 'types' to stand in a town.");
				return id;
			}

			string One(string key, HashSet<string> known)
			{
				var type = Text(entry, key)?.ToLowerInvariant() ?? "";
				if (!known.Contains(type)) Error($"{path}.{key}", $"'{key}' needs a terrain type this set draws, not '{type}'.");
				return type;
			}

			string? Picture(string key)
			{
				if (!Indoors(key)) return null;
				var name = Text(entry, key)?.ToLowerInvariant() ?? "";
				if (!pictures.Contains(name)) Error($"{path}.{key}", $"'{name}' is not a picture that stands on one of the set's grounds.");
				return name;
			}

			// A picture's name, or its name and one of its variants, such as steps:2.
			string? Stairs(string key)
			{
				if (entry.GetValueOrDefault(key) is null) return null;
				var name = Text(entry, key)?.ToLowerInvariant() ?? "";
				var parts = name.Split(':');
				if (!pictures.Contains(parts[0])) Error($"{path}.{key}", $"'{parts[0]}' is not a picture that stands on one of the set's grounds.");
				else if (parts.Length > 2 || parts.Length == 2 && !(int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var variant) && variant >= 1 && variant <= variants[parts[0]].Min()))
					Error($"{path}.{key}", $"'{name}' is not one of the variants of '{parts[0]}': it has {variants[parts[0]].Min()}, numbered from 1.");
				return name;
			}

			// Whether the key is there. Only a set that draws rooms with walls between them has doors and windows.
			bool Indoors(string key)
			{
				if (entry.GetValueOrDefault(key) is null) return false;
				if (layout != "indoors") Error($"{path}.{key}", $"'{key}' is only for 'layout: indoors'.");
				return true;
			}

			List<string> Named(string key, HashSet<string> known, string what)
			{
				var names = Types(entry, key, path);
				foreach (var name in names.Where(name => !known.Contains(name))) Error($"{path}.{key}", $"'{name}' is not {what}.");
				return names;
			}
		}

		private IReadOnlyList<string> Genres(Dictionary<string, object?> entry, string path)
		{
			var genres = Strings(entry, "genres").Select(genre => genre.Trim()).Where(genre => genre.Length > 0)
				.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			if (genres.Count > MaxTileMapGenres) Error($"{path}.genres", $"A tile set names at most {MaxTileMapGenres} genres.");
			return genres;
		}

		private IReadOnlyList<IReadOnlyList<string>> Sample(Dictionary<string, object?> entry, string path, HashSet<string> types)
		{
			IReadOnlyList<IReadOnlyList<string>> rows =
				[.. Strings(entry, "sample").Select(row => row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))];
			if (rows.Count > MaxTileSampleHeight || rows.Any(row => row.Count > MaxTileSampleWidth))
			{
				Error($"{path}.sample", $"A sample is at most {MaxTileSampleWidth} places wide and {MaxTileSampleHeight} high.");
			}
			else if (rows.Any(row => row.Count == 0 || row.Count != rows[0].Count))
			{
				Error($"{path}.sample", "Every row of a sample has as many terrain types as the first.");
			}

			foreach (var type in rows.SelectMany(row => row).Distinct().Where(type => !types.Contains(type)))
			{
				Error($"{path}.sample", $"'{type}' is not a type this set draws.");
			}

			return rows;
		}

		private TileGroundSpec Ground(Dictionary<string, object?> entry, string path, IReadOnlyList<TileGroundSpec> before)
		{
			var on = Text(entry, "on");
			if (on is not null)
			{
				if (before.FirstOrDefault(ground => ground.Id == on) is not { IsLand: true })
				{
					Error($"{path}.on", $"'{on}' is not a ground with tiles of its own, listed before this one.");
				}

				foreach (var key in new[] { "tiles", "texture", "frames", "weights", "liquid", "deep", "bank", "cliff", "rim", "rim_shade", "foam", "soft", "straight", "worn", "joins", "edges", "diagonal", "patch", "overlay" }
					.Where(entry.ContainsKey))
				{
					Error($"{path}.{key}", $"A ground that is 'on' another has that one's tiles and edges. Remove '{key}'.");
				}
			}

			var liquid = Switch(entry, "liquid", path);
			foreach (var key in liquid ? new[] { "bank", "cliff", "rim", "rim_shade", "straight", "worn", "joins", "edges", "overlay" } : ["deep", "foam", "diagonal"])
			{
				if (entry.ContainsKey(key)) Error($"{path}.{key}", $"'{key}' is for ground that {(liquid ? "is not" : "is")} 'liquid'.");
			}

			if (!_smooth && entry.ContainsKey("soft")) Error($"{path}.soft", "Only a set with 'style: smooth' blends its grounds. Remove 'soft'.");
			if (Switch(entry, "worn", path) && !Switch(entry, "straight", path)) Error($"{path}.worn", "Only ground with 'straight: true' can have a worn edge: every other ground already has an uneven one.");
			var texture = Switch(entry, "texture", path);
			if (texture && entry.ContainsKey("weights")) Error($"{path}.weights", "A texture's tiles lie in order, so none is picked. Remove 'weights'.");
			var tiles = Picture(entry, "tiles", path);
			var wall = entry.GetValueOrDefault("wall") is null ? null : Wall(Map(entry, "wall", $"{path}.wall", KnownTileWallKeys), $"{path}.wall", before);
			if (wall is null && tiles is null && on is null) Error($"{path}.tiles", "A ground needs 'tiles', or another ground it is 'on'.");
			foreach (var key in wall is null ? [] : new[] { "tiles", "cover", "liquid" }.Where(entry.ContainsKey)) Error($"{path}.{key}", $"A wall has only the pictures in 'wall'. Remove '{key}'.");
			var patch = entry.GetValueOrDefault("patch") is null ? null : Patch(Map(entry, "patch", $"{path}.patch", KnownTilePatchKeys), $"{path}.patch");
			var ground = new TileGroundSpec(Id(entry, path), Types(entry, "types", path))
			{
				Category = Category(entry, path),
				Tags = Tags(entry, path),
				On = on,
				Tiles = tiles,
				Texture = texture,
				Frames = Frames(entry, path),
				Weights = Strings(entry, "weights").Select(weight => Whole(weight, $"{path}.weights", 0, 1000)).ToList(),
				Liquid = liquid,
				Deep = Picture(entry, "deep", path),
				Bank = Picture(entry, "bank", path),
				Cliff = Picture(entry, "cliff", path),
				Rim = Picture(entry, "rim", path),
				RimShade = Picture(entry, "rim_shade", path),
				Foam = Picture(entry, "foam", path),
				Soft = Number(entry, "soft", path, TileGroundSpec.DefaultSoft, 0, 100),
				Straight = Switch(entry, "straight", path),
				Worn = Switch(entry, "worn", path),
				Joins = Types(entry, "joins", path),
				Edges = Edges(entry, path),
				Diagonal = Switch(entry, "diagonal", path),
				Patch = patch,
				Overlay = List(entry, "overlay", $"{path}.overlay", KnownTileOverlayKeys, TileOverlaySpec.Most).Select(overlay => Overlay(overlay.Entry, overlay.Path)).ToList(),
				Scatter = entry.ContainsKey("scatter") ? List(entry, "scatter", $"{path}.scatter", KnownTileScatterKeys, MaxTileCover).Select(scatter => Scatter(scatter.Entry, scatter.Path)).ToList() : null,
				Light = Glow(entry, "light", path, KnownTileGlowKeys),
				Cover = List(entry, "cover", $"{path}.cover", KnownTileCoverKeys, MaxTileCover).Select(cover => Cover(cover.Entry, cover.Path)).ToList(),
			};
			return wall is var (joined, pictures) ? ground with { Wall = joined, Cover = pictures } : ground;
		}

		/// <summary>A wall and its pictures, the wall itself first; or a part of the wall of a ground before this one, which has none.</summary>
		private (TileWallSpec Wall, List<TileCoverSpec> Pictures)? Wall(Dictionary<string, object?> entry, string path, IReadOnlyList<TileGroundSpec> before)
		{
			if (Text(entry, "of")?.ToLowerInvariant() is { } of)
			{
				if (before.FirstOrDefault(ground => ground.Id == of) is not { Wall: { Of: null } wall }) Error($"{path}.of", $"'{of}' is not a ground with a 'wall' of its own, listed before this one.");
				else if (Part() == TileWallPart.Gate && wall.Gate < 0) Error($"{path}.part", $"'{of}' has no 'gate'.");
				else if (Part() == TileWallPart.Tower && wall.Tower < 0) Error($"{path}.part", $"'{of}' has no 'tower'.");
				foreach (var key in entry.Keys.Except(["of", "part"])) Error($"{path}.{key}", $"A part of another wall has that one's pictures. Remove '{key}'.");
				return (new() { Of = of, Part = Part() }, []);
			}

			if (entry.ContainsKey("part")) Error($"{path}.part", "'part' is for a part of another wall, which 'of' names.");
			var pictures = new List<TileCoverSpec> { Piece(entry, path, TileWallSpec.Pieces) };
			pictures.AddRange(List(entry, "looks", $"{path}.looks", KnownTileWallPictureKeys, TileWallSpec.MostLooks).Select(look => Piece(look.Entry, look.Path, TileWallSpec.Pieces)));
			var looks = pictures.Count;
			var tower = Named("tower", KnownTileTowerKeys, TileWallSpec.Pieces);
			return (new()
			{
				Looks = looks,
				Tower = tower,
				Every = tower < 0 ? 0 : Number(Map(entry, "tower", $"{path}.tower", KnownTileTowerKeys), "every", $"{path}.tower", 0, 0, 32),
				Gate = Named("gate", KnownTileWallPictureKeys, TileWallSpec.GatePieces),
				Hex = Named("hex", KnownTileWallPictureKeys, TileWallSpec.HexPieces),
				Pointy = Named("pointy", KnownTileWallPictureKeys, TileWallSpec.HexPieces),
				Diagonal = Named("diagonal", KnownTileWallPictureKeys, TileWallSpec.DiagonalPieces),
				Water = Named("water", KnownTileWallPictureKeys, TileWallSpec.WaterPieces),
				Joins = Types(entry, "joins", path),
			}, pictures);

			TileWallPart Part()
			{
				switch (Text(entry, "part")?.ToLowerInvariant())
				{
					case "gate": return TileWallPart.Gate;
					case "tower": return TileWallPart.Tower;
					case var part:
						Error($"{path}.part", $"'{part}' is not a part of a wall: it is 'gate' or 'tower'.");
						return TileWallPart.Wall;
				}
			}

			int Named(string key, IReadOnlySet<string> known, int pieces)
			{
				if (entry.GetValueOrDefault(key) is null) return -1;
				pictures.Add(Piece(Map(entry, key, $"{path}.{key}", known), $"{path}.{key}", pieces));
				return pictures.Count - 1;
			}

			TileCoverSpec Piece(Dictionary<string, object?> of, string at, int pieces) => new(Required(Picture(of, "file", at), $"{at}.file"))
			{
				Variants = pieces,
				Casts = true,
				DepthFile = Picture(of, "depth", at),
				Light = Lights(of, at),
			};
		}

		private TileSkySpec Sky(Dictionary<string, object?> entry, string path)
		{
			var motion = Text(entry, "motion")?.ToLowerInvariant() ?? "fly";
			if (!TileSkySpec.Motions.Contains(motion)) Error($"{path}.motion", $"'{motion}' is not a motion: it is one of {string.Join(", ", TileSkySpec.Motions)}.");
			return new TileSkySpec(Id(entry, path), Name(entry, path), Required(Picture(entry, "file", path), $"{path}.file"))
			{
				Variants = Number(entry, "variants", path, 1, 1, 32),
				Frames = Frames(entry, path),
				Motion = motion,
				Speed = Amount(entry, "speed", path, 1.5, 0.1, 10),
				Height = Amount(entry, "height", path, 2, 0, 10),
			};
		}

		/// <summary>Light that the browser adds: of a ground's places, or of a picture's lamps, whose reach is their own.</summary>
		private TileGlowSpec? Glow(Dictionary<string, object?> entry, string key, string path, IReadOnlySet<string> known)
		{
			if (entry.GetValueOrDefault(key) is null) return null;
			(var glow, path) = (Map(entry, key, $"{path}.{key}", known), $"{path}.{key}");
			var colour = TileColours.Read(Text(glow, "colour") ?? MapDrawing.Glow.Field("colour")!.Default!.Value.Text);
			if (colour is null) Error($"{path}.colour", "'colour' needs a colour such as \"#ffb45a\", in quotes.");
			return new(colour ?? 0, Amount(glow, "reach", path, 2, 0.5, 20), Number(glow, "strength", path, 70, 0, 100),
				Number(glow, "flicker", path, 0, 0, 100));
		}

		private TilePatchSpec Patch(Dictionary<string, object?> entry, string path) =>
			new(Required(Picture(entry, "tiles", path), $"{path}.tiles"), Number(entry, "size", path, 4, 1, 32), Share(entry, path, 0.2));

		private TileOverlaySpec Overlay(Dictionary<string, object?> entry, string path) =>
			new(Required(Picture(entry, "tiles", path), $"{path}.tiles"), Number(entry, "size", path, 4, 1, 32), Share(entry, path, 0.2), Amount(entry, "edge", path, 0, 0, 1));

		private TileCoverSpec Cover(Dictionary<string, object?> entry, string path) => new(Required(Picture(entry, "file", path), $"{path}.file"))
		{
			Category = Category(entry, path),
			Tags = Tags(entry, path),
			Variants = Number(entry, "variants", path, 1, 1, 32),
			Kinds = Kinds(entry, path),
			Frames = Frames(entry, path),
			Chance = Share(entry, path, 1),
			Clump = Clump(entry, path),
			Stands = Stands(entry, path),
			Group = Switch(entry, "group", path) || Switch(entry, "landmark", path),
			Landmark = Switch(entry, "landmark", path),
			Between = Switch(entry, "between", path),
			Stray = Number(entry, "stray", path, 0, 0, _size / 2),
			Soft = Number(entry, "soft", path, 0, 0, 100),
			Casts = Casts(entry, path),
			Float = Amount(entry, "float", path, 0, 0, MaxTileFloat),
			Depth = Pictured(entry, "depth") ? 0 : Amount(entry, "depth", path, 0, 0, MaxTileDepth),
			DepthFile = Pictured(entry, "depth") ? Picture(entry, "depth", path) : null,
			Solid = Switch(entry, "solid", path, _solid),
			Roof = Roof(entry, path),
			Light = Lights(entry, path),
			Flame = Flame(entry, path),
			Smoke = Smoke(entry, path),
		};

		/// <summary>How high the walls of a building are. It has the shape of its roof, so no depth, and it stands on the ground.</summary>
		private double Roof(Dictionary<string, object?> entry, string path)
		{
			var walls = Amount(entry, "roof", path, 0, 0, MaxTileWalls);
			foreach (var other in (string[])["depth", "float"])
				if (walls > 0 && entry.GetValueOrDefault(other) is not null) Error($"{path}.{other}", $"A picture with a 'roof' has no '{other}'.");
			return walls;
		}

		private TileScatterSpec Scatter(Dictionary<string, object?> entry, string path) => new(Required(Picture(entry, "file", path), $"{path}.file"))
		{
			Variants = Number(entry, "variants", path, 1, 1, 32),
			Kinds = Kinds(entry, path),
			Count = Number(entry, "count", path, TileScatterSpec.DefaultCount, 1, TileScatterSpec.MaxCount),
			Chance = Share(entry, path, 1),
			Clump = Clump(entry, path),
			Spread = Number(entry, "spread", path, 100, 10, 100),
			Ring = Switch(entry, "ring", path),
		};

		private int Kinds(Dictionary<string, object?> entry, string path)
		{
			var (kinds, variants) = (Number(entry, "kinds", path, 1, 1, 32), Number(entry, "variants", path, 1, 1, 32));
			if (variants % kinds == 0) return kinds;
			Error($"{path}.kinds", $"{variants} variants cannot be shared equally between {kinds} kinds.");
			return 1;
		}

		private TileStanding Stands(Dictionary<string, object?> entry, string path)
		{
			var stands = Text(entry, "stands");
			if (stands is not null && (Switch(entry, "group", path) || Switch(entry, "landmark", path)))
				Error($"{path}.stands", "'stands' is for a picture on one place, not for one with 'group' or 'landmark'.");
			switch (stands)
			{
				case null: return TileStanding.Anywhere;
				case "wall": return TileStanding.Wall;
				case "apart": return TileStanding.Apart;
				default:
					Error($"{path}.stands", $"'stands' can be 'wall' or 'apart', not '{stands}'.");
					return TileStanding.Anywhere;
			}
		}

		private TileClumpSpec? Clump(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("clump") is null) return null;
			(var clump, path) = (Map(entry, "clump", $"{path}.clump", KnownTileClumpKeys), $"{path}.clump");
			return new(Number(clump, "size", path, 4, 1, 32), Share(clump, path, 0.3));
		}

		private string? Category(Dictionary<string, object?> entry, string path)
		{
			var category = Text(entry, "category")?.ToLowerInvariant();
			if (category is not null && !TileCategories.Named.Contains(category))
				Error($"{path}.category", $"'{category}' is not a category: it is one of {string.Join(", ", TileCategories.Named)}.");
			return category;
		}

		private IReadOnlyList<string> Tags(Dictionary<string, object?> entry, string path)
		{
			var tags = Strings(entry, "tags").Select(tag => tag.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
			foreach (var tag in tags.Where(tag => !TileCategories.IsTag(tag)))
				Error($"{path}.tags", $"'{tag}' is not a tag: letters, digits and hyphens, at most {TileCategories.TagLength} long.");
			if (tags.Count > TileCategories.MostTags) Error($"{path}.tags", $"At most {TileCategories.MostTags} tags.");
			return tags;
		}

		private bool Casts(Dictionary<string, object?> entry, string path)
		{
			if (Text(entry, "shadow") is not { } shadow) return false;
			if (entry.ContainsKey("float")) Error($"{path}.shadow", "'shadow' and 'float' can't be used together. A picture with 'float' always has a shadow.");
			else if (shadow != CastShadow) Error($"{path}.shadow", $"'shadow' can only be '{CastShadow}', not '{shadow}'. To draw the picture above the ground, use 'float' with a number of tiles, such as 1.25.");
			return true;
		}

		/// <summary>Whether the value of a key that takes a number or a picture is a picture.</summary>
		private static bool Pictured(Dictionary<string, object?> entry, string key) =>
			Text(entry, key) is { } text && text.Contains('.') && !double.TryParse(text, CultureInfo.InvariantCulture, out _);

		private TileGlowSpec? Flame(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("flame") is not null && entry.GetValueOrDefault("light") is null)
				Error($"{path}.flame", "A flame burns where the picture has a 'light'.");
			return Glow(entry, "flame", path, KnownTileFlameKeys);
		}

		private TileSmokeSpec? Smoke(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("smoke") is null) return null;
			(var smoke, path) = (Map(entry, "smoke", $"{path}.smoke", KnownTileSmokeKeys), $"{path}.smoke");
			var variants = Number(entry, "variants", path, 1, 1, 32);
			var at = (smoke.GetValueOrDefault("at") as List<object?> ?? []).Select(point => point switch
			{
				List<object?> { Count: 2 } given => new TilePoint(Whole(given[0]?.ToString(), $"{path}.at", -2 * _size, 2 * _size), Whole(given[1]?.ToString(), $"{path}.at", -4 * _size, 0)),
				null => null,
				_ => Astray(),
			}).ToList();
			if (at.All(point => point is null) || at.Count != 1 && at.Count != variants)
				Error($"{path}.at", $"'at' needs one point, or one for each of the {variants} variants with null for one without. A point is [across, down], in pixels from the picture's bottom middle.");

			TilePoint? Astray()
			{
				Error($"{path}.at", "A point is [across, down], in pixels from the picture's bottom middle, or null.");
				return null;
			}

			var plume = MapDrawing.Plume;
			var colour = TileColours.Read(Text(smoke, "colour") ?? plume.Field("colour")!.Default!.Value.Text);
			if (colour is null) Error($"{path}.colour", "'colour' needs a colour such as \"#c8c4c0\", in quotes.");
			double Of(string id) => plume.Field(id) is { } field ? Amount(smoke, id, path, field.Default!.Value.Number, field.Least, field.Most) : 0;
			return new(at, colour ?? 0, Number(smoke, "strength", path, 60, 0, 100), Of("size"), Of("rise"));
		}

		private List<TileLight> Lights(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("light") is not { } node) return [];
			var lights = new List<TileLight>();
			foreach (var item in node as List<object> ?? [node])
			{
				if (item is List<object> { Count: 3 } lamp)
				{
					lights.Add(new(Whole(lamp[0].ToString(), $"{path}.light", -2 * _size, 2 * _size), Whole(lamp[1].ToString(), $"{path}.light", -4 * _size, _size),
						Whole(lamp[2].ToString(), $"{path}.light", 1, 3 * _size)));
				}
				else
				{
					Error($"{path}.light", "Each light is [across, down, reach], in pixels from the picture's bottom middle.");
				}
			}

			return lights;
		}

		private TileWaySpec Way(Dictionary<string, object?> entry, string path, IReadOnlyList<TileGroundSpec> grounds)
		{
			var types = Types(entry, "types", path);
			if (types.Count == 0) Error($"{path}.types", "A way needs the terrain 'types' that are drawn as it.");
			var over = Types(entry, "over", path);
			foreach (var unknown in over.Where(id => grounds.All(ground => ground.Id != id || !ground.IsLand)))
			{
				Error($"{path}.over", $"'{unknown}' is not a ground of this set with tiles of its own.");
			}

			var on = Text(entry, "on");
			if (on is not null && grounds.All(ground => ground.Id != on || !ground.IsLand)) Error($"{path}.on", $"'{on}' is not a ground of this set with tiles of its own.");
			if (on is not null && over.Count > 0) Error($"{path}.over", "A way that is 'on' one ground is over no other. Remove 'over' or 'on'.");
			return new TileWaySpec(Id(entry, path), types, Required(Picture(entry, "tiles", path), $"{path}.tiles"))
			{
				Over = over,
				On = on,
				Joins = Types(entry, "joins", path),
				Edges = Edges(entry, path),
				Wide = Switch(entry, "wide", path),
				Width = Number(entry, "width", path, _size / 2, 2, _size),
				Rim = Picture(entry, "rim", path),
				Turn = Switch(entry, "turn", path),
			};
		}

		private List<TileEdgeSpec> Edges(Dictionary<string, object?> entry, string path) =>
			[.. List(entry, "edges", $"{path}.edges", KnownTileEdgeKeys, MaxTileEdges).Select(edge => Edge(edge.Entry, edge.Path))];

		private TileEdgeSpec Edge(Dictionary<string, object?> entry, string path)
		{
			var to = Types(entry, "to", path);
			if (to.Count == 0) Error($"{path}.to", "An edge needs 'to', the ids of what it is for.");
			return new(to, Required(Picture(entry, "rim", path), $"{path}.rim"), Picture(entry, "rim_shade", path));
		}

		/// <summary>Checks that what grounds and ways join and have edges to is in the set, each in one edge at most. Only now are all of them read.</summary>
		private void Meetings(IReadOnlyList<TileGroundSpec> grounds, IReadOnlyList<TileWaySpec> ways, string path)
		{
			var tiled = grounds.Where(ground => ground.IsLand).Select(ground => ground.Id).ToHashSet(StringComparer.Ordinal);
			var laid = ways.Select(way => way.Id).ToHashSet(StringComparer.Ordinal);
			var liquid = grounds.Where(ground => ground.Liquid).Select(ground => ground.Id).ToHashSet(StringComparer.Ordinal);
			for (var i = 0; i < grounds.Count; i++)
			{
				var at = $"{path}.ground[{i}]";
				foreach (var id in grounds[i].Joins.Where(id => !tiled.Contains(id) || liquid.Contains(id) || id == grounds[i].Id))
					Error($"{at}.joins", $"'{id}' is not another ground of this set with tiles of its own that is not 'liquid'.");
				foreach (var id in grounds[i].Wall?.Joins.Where(id => grounds.All(ground => ground.Id != id) || id == grounds[i].Id) ?? []) Error($"{at}.wall.joins", $"'{id}' is not another ground of this set.");
				Check(grounds[i].Edges, id => tiled.Contains(id) && id != grounds[i].Id, at, "another ground of this set with tiles of its own");
			}

			for (var i = 0; i < ways.Count; i++)
			{
				var at = $"{path}.ways[{i}]";
				foreach (var id in ways[i].Joins.Where(id => !laid.Contains(id) && grounds.All(ground => ground.Id != id))) Error($"{at}.joins", $"'{id}' is not a ground or way of this set.");
				Check(ways[i].Edges, id => tiled.Contains(id) || (laid.Contains(id) && id != ways[i].Id), at, "a ground with tiles of its own, or another way, of this set");
			}

			void Check(IReadOnlyList<TileEdgeSpec> edges, Func<string, bool> known, string at, string what)
			{
				foreach (var id in edges.SelectMany(edge => edge.To).Where(id => !known(id))) Error($"{at}.edges", $"'{id}' is not {what}.");
				foreach (var id in edges.SelectMany(edge => edge.To).CountBy(id => id).Where(count => count.Value > 1)) Error($"{at}.edges", $"'{id.Key}' has more than one edge.");
			}
		}

		private TilePaletteSpec Palette(Dictionary<string, object?> entry, string path)
		{
			var palette = new TilePaletteSpec(Id(entry, path), Name(entry, path))
			{
				Colours = Picture(entry, "colours", path),
				Night = Switch(entry, "night", path),
				Grade = Grade(entry, path),
				Light = Light(entry, path),
			};
			if (_smooth && entry.ContainsKey("colours")) Error($"{path}.colours", "A smooth set has too many colours to list. Use 'grade'.");
			else if (palette is { Colours: null, Night: false, Grade: null }) Error(path, "A palette needs 'colours', 'grade' or 'night: true'.");
			return palette;
		}

		/// <summary>Changes to every colour, read as a map's own palette is.</summary>
		private MapPaletteSpec? Grade(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("grade") is null) return null;
			var grade = Map(entry, "grade", $"{path}.grade", KnownTileGradeKeys);
			var json = new JsonObject(grade.Where(part => part.Value is not null).Select(part => KeyValuePair.Create(part.Key,
				(JsonNode?)(int.TryParse(part.Value!.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
					&& part.Key is not ("shadows" or "highlights") ? number : part.Value.ToString()))));
			var read = MapPaletteSpec.Read(json.ToJsonString());
			if (read is Error<string> error) Error($"{path}.grade", error.Value);
			return read is MapPaletteSpec spec ? spec : null;
		}

		/// <summary>Whether the set is smooth.</summary>
		private string Style(Dictionary<string, object?> entry, string path)
		{
			var style = Text(entry, "style")?.ToLowerInvariant() ?? TileStyles.Pixel;
			if (!TileStyles.All.Contains(style)) Error($"{path}.style", $"'{style}' is not a style: it is 'pixel' or 'smooth'.");
			return style;
		}

		private MapLightDto? Light(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault("light") is null) return null;
			var light = Map(entry, "light", $"{path}.light", KnownTileLightKeys);
			int Part(string key) => Number(light, key, $"{path}.light", 0, 0, 100);
			return new(Part("glow"), Part("clouds"), Part("mist"), Part("blur"));
		}

		private IEnumerable<(Dictionary<string, object?> Entry, string Path)> List(Dictionary<string, object?> entry, string key, string path,
			IReadOnlySet<string> known, int most, bool required = false)
		{
			var node = entry.GetValueOrDefault(key);
			if (node is List<object> list && list.Count <= most && (list.Count > 0 || !required)) return Entries(entry, key, path, known, issues).Select(found =>
			{
				if (known.Contains(TileExtensions)) Extensions(found.Entry, found.Path);
				return found;
			});
			if (node is not null || required) Error(path, $"'{key}' must be a list of {(required ? 1 : 0)} to {most}.");
			return [];
		}

		/// <summary>Checks that <see cref="TileExtensions"/> has a mapping for each package id. What is in one is that package's own.</summary>
		private void Extensions(Dictionary<string, object?> entry, string path)
		{
			if (entry.GetValueOrDefault(TileExtensions) is not { } node) return;
			var at = $"{path}.{TileExtensions}";
			if (node is not Dictionary<object, object> packages)
			{
				Error(at, $"'{TileExtensions}' is a mapping with an entry for each package, such as {{ tabletop: {{ cover: half }} }}.");
				return;
			}

			foreach (var (key, given) in packages)
			{
				var id = key.ToString() ?? "";
				if (!PackageSlugRegex().IsMatch(id)) Error($"{at}.{id}", $"'{id}' is not a package id: lower-case letters, digits and hyphens, starting with a letter.");
				else if (given is not Dictionary<object, object>) Error($"{at}.{id}", $"What '{id}' keeps here is a mapping, such as {{ cover: half }}.");
			}
		}

		private Dictionary<string, object?> Map(Dictionary<string, object?> entry, string key, string path, IReadOnlySet<string> known)
		{
			// Read through the list reader, so an unknown key is reported the same way.
			var list = new Dictionary<string, object?> { [key] = new List<object> { entry[key]! } };
			return Entries(list, key, path, known, issues).Select(found => found.Entry).FirstOrDefault() ?? [];
		}

		private string Id(Dictionary<string, object?> entry, string path)
		{
			var id = Text(entry, "id") ?? "";
			if (!IsSoundId(id))
			{
				Error($"{path}.id", $"'{id}' is not an id: lower-case letters, digits and hyphens, starting with a letter, at most {MaxThemeIdLength} long.");
			}

			return id;
		}

		private string Name(Dictionary<string, object?> entry, string path)
		{
			var name = Collapse(Text(entry, "name"));
			if (name.Length is 0 or > PortalThemeNameLimit) Error($"{path}.name", $"A name is 1 to {PortalThemeNameLimit} characters.");
			return name;
		}

		private string? Picture(Dictionary<string, object?> entry, string key, string path)
		{
			if (Text(entry, key) is not { } given) return null;
			if (PictureFile(given) is not { } file)
			{
				Error($"{path}.{key}", $"'{given}' is not a picture in the package: a relative path of {SafePathCharacters} ending in .png or .webp.");
				return null;
			}

			_files.Add(file);
			return file;
		}

		/// <summary><paramref name="given"/> as the path of a picture in the package; null when it cannot be one.</summary>
		private static string? PictureFile(string given) =>
			PackageFilePath.Normalize(given.Trim()) is { } file && TilePictureEndings.Any(ending => file.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
				&& PackageThemeFiles.SafePath().IsMatch(file) ? file : null;

		private string Required(string? file, string path)
		{
			if (file is null && issues.All(issue => issue.Path != path)) Error(path, "A picture is needed here.");
			return file ?? "";
		}

		private static string? Text(Dictionary<string, object?> entry, string key) =>
			entry.GetValueOrDefault(key)?.ToString()?.Trim() is { Length: > 0 } text ? text : null;

		private static IEnumerable<string> Strings(Dictionary<string, object?> entry, string key) => entry.GetValueOrDefault(key) switch
		{
			null => [],
			List<object> list => list.Select(item => item?.ToString()?.Trim() ?? ""),
			var one => [one.ToString()!.Trim()],
		};

		private List<string> Types(Dictionary<string, object?> entry, string key, string path)
		{
			var types = Strings(entry, key).Select(type => type.ToLowerInvariant()).ToList();
			if (types.Any(type => type.Length is 0 or > 64)) Error($"{path}.{key}", "Each is 1 to 64 characters.");
			return types;
		}

		private bool Switch(Dictionary<string, object?> entry, string key, string path, bool otherwise = false)
		{
			switch (Text(entry, key)?.ToLowerInvariant())
			{
				case null: return otherwise;
				case "false" or "no" or "off": return false;
				case "true" or "yes" or "on": return true;
				default:
					Error($"{path}.{key}", $"'{key}' is true or false.");
					return false;
			}
		}

		private int Number(Dictionary<string, object?> entry, string key, string path, int otherwise, int least, int most) =>
			Text(entry, key) is { } text ? Whole(text, $"{path}.{key}", least, most) : otherwise;

		private int Whole(string? text, string path, int least, int most)
		{
			if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most)
				return number;
			Error(path, $"'{text}' is not a whole number from {least} to {most}.");
			return least;
		}

		private int Frames(Dictionary<string, object?> entry, string path)
		{
			var frames = Number(entry, "frames", path, 1, 1, 4);
			if (frames == 3) Error($"{path}.frames", "'frames' is 1, 2 or 4.");
			return frames;
		}

		private double Amount(Dictionary<string, object?> entry, string key, string path, double otherwise, double least, double most)
		{
			if (Text(entry, key) is not { } text) return otherwise;
			if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount >= least && amount <= most) return amount;
			Error($"{path}.{key}", string.Create(CultureInfo.InvariantCulture, $"'{text}' is not a number from {least} to {most}."));
			return otherwise;
		}

		private double Share(Dictionary<string, object?> entry, string path, double otherwise)
		{
			if (Text(entry, "chance") is not { } text) return otherwise;
			if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var share) && share is >= 0 and <= 1) return share;
			Error($"{path}.chance", $"'{text}' is not a chance: a number from 0 to 1, such as 0.25.");
			return otherwise;
		}

		private void Unique(IEnumerable<string> ids, string path, string what)
		{
			foreach (var id in ids.GroupBy(id => id).Where(group => group.Key.Length > 0 && group.Count() > 1))
			{
				Error(path, $"Two entries have the {what} id '{id.Key}'.");
			}
		}

		private void Error(string path, string message) => issues.Add(PackageManifestIssue.Error(path, message));
	}

	/// <summary>The largest a set's tiles may be, in pixels.</summary>
	public const int MaxTileSize = 128;
}
