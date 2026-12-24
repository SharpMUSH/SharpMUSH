using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>What a layer over a map's tile pictures is.</summary>
public enum MapLayerKind
{
	/// <summary>Places that give off light.</summary>
	Light,

	/// <summary>Fog that lies on the ground.</summary>
	Fog,

	/// <summary>Darkness over a whole level, which light opens.</summary>
	Dark,

	/// <summary>Creatures, leaves or snow in the air over the ground.</summary>
	Sky,

	/// <summary>Rain, snow or another <see cref="MapEffect"/> over a level, or over some of its places.</summary>
	Weather,
}

/// <summary>
/// One layer a builder puts over a map's tile pictures (<c>MAP`LAYERS`&lt;NAME&gt;</c>, a JSON object): light, fog, darkness,
/// weather, or something in the air. It lies on every level, or on those it names.
/// </summary>
public sealed record MapLayerSpec(MapLayerKind Kind)
{
	/// <summary>The most layers one map, with those around it, may have.</summary>
	public const int Most = 40;

	/// <summary>The most places <see cref="At"/> may list, and the most terrain types <see cref="On"/> may.</summary>
	public const int MostPlaces = 500, MostTypes = 40;

	/// <summary>The most fogs drawn on one level.</summary>
	public const int MostFogs = 4;

	/// <summary>The most weathers drawn on one level.</summary>
	public const int MostWeathers = 4;

	/// <summary>The longest <see cref="Name"/>.</summary>
	public const int LongestName = 60;

	/// <summary>The most creatures one layer has in view at once.</summary>
	public const int MostInView = 60;

	/// <summary>What the map settings list it as (<c>name</c>); null for its id.</summary>
	public string? Name { get; init; }

	/// <summary>The levels it is on (<c>levels</c>); null for every one.</summary>
	public MapLevels? Levels { get; init; }

	/// <summary>The terrain types whose places give the light, or that the fog lies on, in lower case (<c>on</c>).</summary>
	public IReadOnlyList<string> On { get; init; } = [];

	/// <summary>The places that give the light, or that the fog lies on (<c>at</c>).</summary>
	public IReadOnlyList<MapSpot> At { get; init; } = [];

	/// <summary>The box of places the fog lies on (<c>area</c>); null for none.</summary>
	public MapArea? Area { get; init; }

	/// <summary>Its colour (<c>colour</c>); null for <see cref="ColourOf"/>.</summary>
	public int? Colour { get; init; }

	/// <summary>How strong the light, how thick the fog or how deep the darkness is, 0 to 100 (<c>strength</c>).</summary>
	public int Strength { get; init; } = DefaultStrength;

	/// <summary>How far the light reaches, in places, 0.5 to 20 (<c>reach</c>).</summary>
	public double Reach { get; init; } = DefaultReach;

	/// <summary>How much the light wavers, as a flame does, 0 to 100 (<c>flicker</c>).</summary>
	public int Flicker { get; init; }

	/// <summary>How fast the fog moves, 0, which is not at all, to 100 (<c>drift</c>).</summary>
	public int Drift { get; init; } = DefaultDrift;

	/// <summary>What is in the air: the id of one of the tile set's <c>sky</c> pictures (<c>sprite</c>).</summary>
	public string? Sprite { get; init; }

	/// <summary>How many of it are in view at the most (<c>count</c>).</summary>
	public int Count { get; init; } = DefaultCount;

	/// <summary>The weather: the id of a <see cref="MapEffect"/> (<c>effect</c>).</summary>
	public string? Effect { get; init; }

	/// <summary>How hard the wind carries the weather, -100, which is westward, to 100, which is eastward (<c>wind</c>); null for as the effect has it.</summary>
	public int? Wind { get; init; }

	public const int DefaultStrength = 70, DefaultDrift = 30, DefaultCount = 3;
	public const double DefaultReach = 3;

	/// <summary>The colour of a layer that names none.</summary>
	public static int ColourOf(MapLayerKind kind) => kind switch
	{
		MapLayerKind.Light => 0xffb45a,
		MapLayerKind.Fog => 0xd4dde2,
		_ => 0x141830,
	};

	/// <summary>Its colour when it names none: its effect's, or its kind's.</summary>
	public int OwnColour => Kind is MapLayerKind.Weather && MapEffect.Find(Effect) is { } effect ? effect.Colour : ColourOf(Kind);

	/// <summary>What a map's layer holds to take away one of the same name on the map around it.</summary>
	public const string None = "none";

	/// <summary>Whether <paramref name="text"/> is a layer as written, rather than softcode that gives one.</summary>
	public static bool IsWritten(string text) => text.TrimStart().StartsWith('{') || string.Equals(text.Trim(), None, StringComparison.OrdinalIgnoreCase);

	/// <summary>The layer <paramref name="text"/> describes, or what is wrong with it.</summary>
	public static Result<MapLayerSpec> Read(string text) =>
		MapJsonReader.Parse(text, "A layer is a JSON object, such as {\"kind\":\"fog\",\"on\":\"marsh\"}.") switch
		{
			JsonObject given => new Reader().Read(given),
			Error<string> error => error,
		};

	/// <summary>The layer as <see cref="Read"/> takes it, on one line, naming only what is not as it would be anyway.</summary>
	public string Write()
	{
		var written = new JsonObject { ["kind"] = Kind.ToString().ToLowerInvariant() };
		void Put(string name, int value, int otherwise)
		{
			if (value != otherwise) written[name] = value;
		}

		if (!string.IsNullOrWhiteSpace(Name)) written["name"] = Name.Trim();
		if (Levels is { } levels) written["levels"] = levels.First == levels.Last ? levels.First : levels.ToString();
		if (Effect is not null) written["effect"] = Effect;
		if (Kind is MapLayerKind.Sky)
		{
			if (Sprite is not null) written["sprite"] = Sprite;
			Put("count", Count, DefaultCount);
			return written.ToJsonString(MapJsonReader.Plain);
		}

		if (On.Count > 0) written["on"] = On.Count == 1 ? On[0] : new JsonArray([.. On.Select(type => (JsonNode)type)]);
		if (At.Count > 0) written["at"] = new JsonArray([.. At.Select(spot => (JsonNode)new JsonArray(spot.X, spot.Y))]);
		if (Area is { } area) written["area"] = new JsonArray(area.Left, area.Bottom, area.Right, area.Top);
		if (Colour is { } colour && colour != OwnColour) written["colour"] = "#" + TileColours.Hex(colour);
		Put("strength", Strength, DefaultStrength);
		if (Kind is MapLayerKind.Light)
		{
			if (Reach != DefaultReach) written["reach"] = Reach;
			Put("flicker", Flicker, 0);
		}

		if (Kind is MapLayerKind.Fog) Put("drift", Drift, DefaultDrift);
		if (Wind is { } wind) Put("wind", wind, MapEffect.Find(Effect)?.Wind ?? 0);
		return written.ToJsonString(MapJsonReader.Plain);
	}

	/// <summary>Reads the fields one by one, keeping the first mistake.</summary>
	private sealed class Reader : MapJsonReader
	{
		private static readonly string[] Kinds = [.. Enum.GetNames<MapLayerKind>().Select(name => name.ToLowerInvariant())];

		private static string[] Fields(MapLayerKind kind) => kind switch
		{
			MapLayerKind.Light => ["kind", "name", "levels", "on", "at", "colour", "strength", "reach", "flicker"],
			MapLayerKind.Fog => ["kind", "name", "levels", "on", "at", "area", "colour", "strength", "drift"],
			MapLayerKind.Dark => ["kind", "name", "levels", "colour", "strength"],
			MapLayerKind.Weather => ["kind", "name", "levels", "effect", "on", "at", "area", "colour", "strength", "wind"],
			_ => ["kind", "name", "levels", "sprite", "count"],
		};

		public Result<MapLayerSpec> Read(JsonObject given)
		{
			var named = Text(given, "kind", LongestName)?.ToLowerInvariant();
			if (Array.IndexOf(Kinds, named) is var at && at < 0) return new Error<string>($"'kind' is one of {string.Join(", ", Kinds)}.");
			var kind = Enum.GetValues<MapLayerKind>()[at];
			Known(given, Fields(kind), $"a {named} layer");
			var read = new MapLayerSpec(kind)
			{
				Name = Text(given, "name", LongestName),
				Levels = OnLevels(given["levels"]),
				On = Types(given["on"]),
				At = Spots(given["at"]),
				Area = Box(given["area"]),
				Colour = Colour(given["colour"], "colour"),
				Strength = Number(given, "strength", 0, 100, DefaultStrength),
				Reach = Distance(given["reach"]),
				Flicker = Number(given, "flicker", 0, 100),
				Drift = Number(given, "drift", 0, 100, DefaultDrift),
				Sprite = Text(given, "sprite", 64)?.ToLowerInvariant(),
				Count = Number(given, "count", 1, MostInView, DefaultCount),
				Effect = Text(given, "effect", 64)?.ToLowerInvariant(),
				Wind = given["wind"] is null ? null : Number(given, "wind", -100, 100),
			};
			if (kind is MapLayerKind.Sky && read.Sprite is null) Wrong("A sky layer names one of the tile set's sky pictures as 'sprite'.");
			if (kind is MapLayerKind.Weather && MapEffect.Find(read.Effect) is null) Wrong($"'effect' is one of {string.Join(", ", MapEffect.All.Select(effect => effect.Id))}.");
			return Problem is { } problem ? new Error<string>(problem) : read;
		}

		private MapLevels? OnLevels(JsonNode? node)
		{
			if (node is null) return null;
			if (node is JsonValue value && (value.TryGetValue<int>(out var one) ? one.ToString(CultureInfo.InvariantCulture)
				: value.TryGetValue<string>(out var said) ? said : null) is { } text && MapLevels.Read(text) is { } levels) return levels;
			Wrong("'levels' is a level, such as -1, or a range, such as \"-3:-1\", \"0:\" or \":-1\".");
			return null;
		}

		private IReadOnlyList<string> Types(JsonNode? node)
		{
			if (node is null) return [];
			var types = (node is JsonArray list ? list : (IEnumerable<JsonNode?>)[node])
				.Select(type => type is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim().ToLowerInvariant() : "").ToList();
			if (types.Count <= MostTypes && types.All(type => type.Length is > 0 and <= 64)) return [.. types.Distinct()];
			Wrong($"'on' is a terrain type, or a list of at most {MostTypes}.");
			return [];
		}

		private IReadOnlyList<MapSpot> Spots(JsonNode? node)
		{
			if (node is null) return [];
			// One place may stand by itself.
			IEnumerable<JsonNode?>? list = node is JsonArray and [JsonValue, ..] ? new[] { node } : node as JsonArray;
			var spots = list?.Select(spot => Whole(spot, 2) is [var x, var y] ? new MapSpot(x, y) : (MapSpot?)null).ToList();
			if (spots is { Count: <= MostPlaces } && spots.All(spot => spot is not null)) return [.. spots.OfType<MapSpot>().Distinct()];
			Wrong($"'at' is a place, such as [4,7], or a list of at most {MostPlaces}.");
			return [];
		}

		private MapArea? Box(JsonNode? node)
		{
			if (node is null) return null;
			if (Whole(node, 4) is [var left, var bottom, var right, var top] && left <= right && bottom <= top) return new(left, bottom, right, top);
			Wrong("'area' is [left, bottom, right, top], the places at two corners, such as [0,0,12,8].");
			return null;
		}

		private double Distance(JsonNode? node)
		{
			if (node is null) return DefaultReach;
			if (node is JsonValue value && value.TryGetValue<double>(out var reach) && reach is >= 0.5 and <= 20) return Math.Round(reach, 1);
			Wrong("'reach' is a number of places from 0.5 to 20.");
			return DefaultReach;
		}

		private static int[]? Whole(JsonNode? node, int count)
		{
			if (node is not JsonArray list || list.Count != count) return null;
			var numbers = new int[count];
			for (var i = 0; i < count; i++)
			{
				if (list[i] is not JsonValue value || !value.TryGetValue(out numbers[i])) return null;
			}

			return numbers;
		}
	}
}

/// <summary>A place on a level.</summary>
public readonly record struct MapSpot(int X, int Y);

/// <summary>A box of places, its edges included.</summary>
public readonly record struct MapArea(int Left, int Bottom, int Right, int Top)
{
	public bool Holds(int x, int y) => x >= Left && x <= Right && y >= Bottom && y <= Top;

	/// <summary>The box between two opposite corners, as <c>0,0:9,4</c>, or a single place; null for anything else.</summary>
	public static MapArea? Read(string text)
	{
		var corners = text.Split(':').Select(corner => corner.Split(',')
			.Select(part => int.TryParse(part, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var number) ? number : (int?)null)
			.ToArray()).ToArray();
		return corners switch
		{
			[[{ } x, { } y]] => new(x, y, x, y),
			[[{ } x, { } y], [{ } x2, { } y2]] => new(Math.Min(x, x2), Math.Min(y, y2), Math.Max(x, x2), Math.Max(y, y2)),
			_ => null,
		};
	}
}

/// <summary>A run of levels, both ends included.</summary>
public readonly record struct MapLevels(int First, int Last)
{
	public bool Holds(int level) => level >= First && level <= Last;

	/// <summary>A level or a range, as <c>-1</c>, <c>-3:-1</c>, <c>0:</c> or <c>:-1</c>; null for anything else.</summary>
	public static MapLevels? Read(string text)
	{
		var ends = text.Split(':', StringSplitOptions.TrimEntries);
		return ends switch
		{
			[var only] when End(only, null) is { } level => new(level, level),
			[var from, var to] when (from.Length > 0 || to.Length > 0) && End(from, int.MinValue) is { } first && End(to, int.MaxValue) is { } last && first <= last => new(first, last),
			_ => null,
		};

		static int? End(string end, int? open) =>
			end.Length == 0 ? open : int.TryParse(end, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level) ? level : null;
	}

	/// <summary>The range as <see cref="Read"/> takes it.</summary>
	public override string ToString() => First == Last ? Said(First) : $"{(First == int.MinValue ? "" : Said(First))}:{(Last == int.MaxValue ? "" : Said(Last))}";

	private static string Said(int level) => level.ToString(CultureInfo.InvariantCulture);
}
