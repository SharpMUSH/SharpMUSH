using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// One effect a builder puts over a map's tile pictures (<c>MAP`EFFECT`&lt;NAME&gt;</c>, a JSON object): its kind, where it lies
/// and what it sets of the kind's settings.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapEffectSpec(MapEffectKind Kind)
{
	/// <summary>The most effects one map, with those around it, may have.</summary>
	public const int Most = 40;

	/// <summary>The most places <see cref="At"/> may list, and the most terrain types <see cref="On"/> may.</summary>
	public const int MostPlaces = 500, MostTypes = 40;

	/// <summary>The most effects of one level that lie on some of its places, light aside.</summary>
	public const int MostCovers = 8;

	/// <summary>The longest <see cref="Name"/>.</summary>
	public const int LongestName = 60;

	/// <summary>What the map settings list it as (<c>name</c>); null for its id.</summary>
	public string? Name { get; init; }

	/// <summary>The levels it is on (<c>levels</c>); null for every one.</summary>
	public MapLevels? Levels { get; init; }

	/// <summary>The terrain types it lies on, in lower case (<c>on</c>).</summary>
	public IReadOnlyList<string> On { get; init; } = [];

	/// <summary>The places it lies on (<c>at</c>).</summary>
	public IReadOnlyList<MapSpot> At { get; init; } = [];

	/// <summary>The box of places it lies on (<c>area</c>); null for none.</summary>
	public MapArea? Area { get; init; }

	/// <summary>What it sets of its kind's <see cref="MapEffectKind.Fields"/>, by id.</summary>
	public IReadOnlyDictionary<string, MapSetting> Settings { get; init; } = new Dictionary<string, MapSetting>();

	/// <summary>Whether it names any place, by type, by itself or by area.</summary>
	public bool Placed => On.Count > 0 || At.Count > 0 || Area is not null;

	/// <summary>What a setting is: the effect's own, else as its kind has it; null when its kind has none of that name.</summary>
	public MapSetting? Value(string id) => Kind.Field(id) is not { } field ? null : Settings.TryGetValue(id, out var set) ? set : field.Default;

	/// <summary>The effect with one setting changed.</summary>
	public MapEffectSpec With(string id, MapSetting value) => this with { Settings = new Dictionary<string, MapSetting>(Settings) { [id] = value } };

	/// <summary>The effect as another kind: where it lies stays, where the kind has a use for it, and so does its strength.</summary>
	public MapEffectSpec As(MapEffectKind kind)
	{
		var turned = kind.Ground is MapEffectGround.Level ? this with { Kind = kind, On = [], At = [], Area = null } : this with { Kind = kind };
		return turned with
		{
			Settings = kind.Field(MapDrawing.Strength) is { } takes && Settings.TryGetValue(MapDrawing.Strength, out var strength) && takes.Read(strength.Write()) is MapSetting
				? new Dictionary<string, MapSetting> { [MapDrawing.Strength] = strength } : [],
		};
	}

	/// <summary>What a map's effect holds to take away one of the same name on the map around it.</summary>
	public const string None = "none";

	/// <summary>Whether <paramref name="text"/> is an effect as written, rather than softcode that gives one.</summary>
	public static bool IsWritten(string text) => text.TrimStart().StartsWith('{') || string.Equals(text.Trim(), None, StringComparison.OrdinalIgnoreCase);

	/// <summary>The effect <paramref name="text"/> describes, of one of <paramref name="kinds"/>, or what is wrong with it.</summary>
	public static Result<MapEffectSpec> Read(string text, MapEffectKinds kinds) =>
		MapJsonReader.Parse(text, "An effect is a JSON object, such as {\"kind\":\"fog\",\"on\":\"marsh\"}.") switch
		{
			JsonObject given => new Reader().Read(given, kinds),
			Error<string> error => error,
		};

	/// <summary>The effects <paramref name="text"/> describes: one, or a JSON list of them.</summary>
	public static Result<IReadOnlyList<MapEffectSpec>> ReadSome(string text, MapEffectKinds kinds)
	{
		if (!text.TrimStart().StartsWith('['))
		{
			return Read(text, kinds) switch
			{
				MapEffectSpec only => new Result<IReadOnlyList<MapEffectSpec>>([only]),
				Error<string> error => error,
			};
		}

		switch (MapJsonReader.Parse($"{{\"effects\":{text}}}", "Effects are a JSON list."))
		{
			case Error<string> error: return error;
			case JsonObject { Count: 1 } whole when whole["effects"] is JsonArray { Count: <= Most } list:
				var effects = new List<MapEffectSpec>();
				foreach (var node in list)
				{
					switch (node is JsonObject given ? new Reader().Read(given, kinds) : new Error<string>("An effect is a JSON object."))
					{
						case MapEffectSpec effect: effects.Add(effect); break;
						case Error<string> error: return error;
					}
				}

				return effects;
			default: return new Error<string>($"Effects are a JSON list of at most {Most}.");
		}
	}

	/// <summary>The effect as <see cref="Read"/> takes it, on one line, naming only what is not as it would be anyway.</summary>
	public string Write()
	{
		var written = new JsonObject { ["kind"] = Kind.Id };
		if (!string.IsNullOrWhiteSpace(Name)) written["name"] = Name.Trim();
		if (Levels is { } levels) written["levels"] = levels.First == levels.Last ? levels.First : levels.ToString();
		if (On.Count > 0) written["on"] = On.Count == 1 ? On[0] : new JsonArray([.. On.Select(type => (JsonNode)type)]);
		if (At.Count > 0) written["at"] = new JsonArray([.. At.Select(spot => (JsonNode)new JsonArray(spot.X, spot.Y))]);
		if (Area is { } area) written["area"] = new JsonArray(area.Left, area.Bottom, area.Right, area.Top);
		foreach (var field in Kind.Fields)
		{
			if (Settings.TryGetValue(field.Id, out var set) && !Equals(set.Value, field.Default?.Value)) written[field.Id] = set.Write();
		}

		return written.ToJsonString(MapJsonReader.Plain);
	}

	/// <summary>Reads the fields one by one, keeping the first mistake.</summary>
	private sealed class Reader : MapJsonReader
	{
		private static readonly string[] Common = ["kind", "name", "levels"], Placing = ["on", "at", "area"];

		public Result<MapEffectSpec> Read(JsonObject given, MapEffectKinds kinds)
		{
			var named = Text(given, "kind", 129)?.Trim();
			if (kinds.Find(named) is not { } kind) return new Error<string>(Unknown(named, kinds));
			Known(given, [.. Common, .. kind.Ground is MapEffectGround.Level ? [] : Placing, .. kind.Fields.Select(field => field.Id)], $"a '{kind.Id}' effect");
			var read = new MapEffectSpec(kind)
			{
				Name = Text(given, "name", LongestName),
				Levels = OnLevels(given["levels"]),
				On = Types(given["on"]),
				At = Spots(given["at"]),
				Area = Box(given["area"]),
				Settings = Set(given, kind),
			};
			return Problem is { } problem ? new Error<string>(problem) : read;
		}

		private static string Unknown(string? kind, MapEffectKinds kinds) => kind?.Split('/') is [{ Length: > 0 } package, { Length: > 0 }]
			? kinds.All.Any(known => known.Package == package) ? $"The package '{package}' has no kind '{kind}'." : $"The kind '{kind}' needs the package '{package}', which is not installed."
			: $"'kind' is one of {string.Join(", ", kinds.All.Select(known => known.Id))}.";

		private Dictionary<string, MapSetting> Set(JsonObject given, MapEffectKind kind)
		{
			var settings = new Dictionary<string, MapSetting>();
			foreach (var field in kind.Fields.Where(field => given.ContainsKey(field.Id) || field.Default is null))
			{
				switch (field.Read(given[field.Id]))
				{
					case MapSetting setting: settings[field.Id] = setting; break;
					case Error<string> error: Wrong(error.Value); break;
				}
			}

			return settings;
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
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct MapSpot(int X, int Y);

/// <summary>A box of places, its edges included.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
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
[Experimental(PluginContractDiagnostics.Maps)]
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
	public override string ToString() => First == Last ? Said(First) : $"{(First == int.MinValue ? "" : Said(First))}:{(Last == int.MaxValue && First != int.MinValue ? "" : Said(Last))}";

	private static string Said(int level) => level.ToString(CultureInfo.InvariantCulture);
}
