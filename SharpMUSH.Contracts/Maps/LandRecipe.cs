using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>The kinds of land.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class LandKinds
{
	/// <summary>Sea, rivers, woods and mountains, with villages and the roads between them.</summary>
	public const string Land = "land";

	/// <summary>Chambers in solid rock, all connected by tunnels.</summary>
	public const string Cave = "cave";

	public static IReadOnlyList<string> All { get; } = [Land, Cave];
}

/// <summary>Where the sea is. This only affects edges of the area that have no painted land outside.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class LandShapes
{
	/// <summary>One island with sea at every edge.</summary>
	public const string Island = "island";

	/// <summary>Several islands with sea at every edge.</summary>
	public const string Islands = "islands";

	/// <summary>Sea on one side. The seed decides which.</summary>
	public const string Coast = "coast";

	/// <summary>No sea at the edges. Water is in lakes.</summary>
	public const string Inland = "inland";

	public static IReadOnlyList<string> All { get; } = [Island, Islands, Coast, Inland];
}

/// <summary>The settings for making land. The same settings on the same area, with the same land around it, always give the same land.</summary>
/// <param name="Seed">The number that decides the details. Another seed gives different land with the same settings.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record LandRecipe(int Seed)
{
	/// <summary>The highest value of the settings that go from 0 to 100.</summary>
	public const int Full = 100;

	public const int MostTowns = 24, MostSeed = 999_999_999;

	/// <summary>One of <see cref="LandKinds"/>.</summary>
	public string Kind { get; init; } = LandKinds.Land;

	/// <summary>One of <see cref="LandShapes"/>; a cave has none.</summary>
	public string Shape { get; init; } = LandShapes.Island;

	/// <summary>The share of the area that is sea and lakes, or pools in a cave, in percent.</summary>
	public int Water { get; init; } = 38;

	/// <summary>The share of the area that is mountains, or solid rock in a cave, in percent.</summary>
	public int High { get; init; } = 12;

	/// <summary>The share of the lower land that is woods, or of a cave's floor that has mushrooms and crystals, in percent.</summary>
	public int Woods { get; init; } = 40;

	/// <summary>The share of the lower land that is sand, in percent.</summary>
	public int Dry { get; init; } = 5;

	/// <summary>The amount of rivers, from 0 for none to 100.</summary>
	public int Rivers { get; init; } = 45;

	/// <summary>The size of seas, woods and mountains, from 0 for many small ones to 100 for a few large ones.</summary>
	public int Scale { get; init; } = 50;

	/// <summary>The number of villages.</summary>
	public int Towns { get; init; } = 4;

	/// <summary>Whether roads connect the villages, including villages already beside the area.</summary>
	public bool Roads { get; init; } = true;

	/// <summary>Terrain types to use for some parts of the land in place of the ones chosen for the map. An empty type leaves the part out.</summary>
	public IReadOnlyDictionary<LandRole, string> Types { get; init; } = new Dictionary<LandRole, string>();

	/// <summary>Reads settings from the text that <see cref="Write"/> gives.</summary>
	public static Result<LandRecipe> Read(string text) =>
		MapJsonReader.Parse(text.Trim(), "Settings for making land are a JSON object, such as {\"seed\":41}.") switch
		{
			JsonObject given => new Reader().Read(given),
			Error<string> error => error,
		};

	/// <summary>The settings as one line of JSON. Settings with their default value are left out.</summary>
	public string Write()
	{
		var plain = new LandRecipe(Seed);
		var written = new JsonObject { ["seed"] = Seed };
		if (Kind != plain.Kind) written["kind"] = Kind;
		if (Shape != plain.Shape) written["shape"] = Shape;
		foreach (var (name, value, otherwise) in ((string, int, int)[])[("water", Water, plain.Water), ("high", High, plain.High), ("woods", Woods, plain.Woods),
			("dry", Dry, plain.Dry), ("rivers", Rivers, plain.Rivers), ("scale", Scale, plain.Scale), ("towns", Towns, plain.Towns)])
			if (value != otherwise) written[name] = value;
		if (!Roads) written["roads"] = false;
		if (Types.Count > 0)
			written["types"] = new JsonObject(Types.OrderBy(type => type.Key).Select(type => KeyValuePair.Create(Name(type.Key), (JsonNode?)type.Value)));
		return written.ToJsonString(MapJsonReader.Plain);
	}

	/// <summary>The name of a part of the land in the settings.</summary>
	public static string Name(LandRole role) => role.ToString().ToLowerInvariant();

	private sealed class Reader : MapJsonReader
	{
		private static readonly string[] Fields = ["seed", "kind", "shape", "water", "high", "woods", "dry", "rivers", "scale", "towns", "roads", "types"];

		public Result<LandRecipe> Read(JsonObject given)
		{
			Known(given, Fields, "the settings for making land");
			var plain = new LandRecipe(0);
			var made = new LandRecipe(Number(given, "seed", 0, MostSeed))
			{
				Kind = OneOf(given, "kind", LandKinds.All, plain.Kind),
				Shape = OneOf(given, "shape", LandShapes.All, plain.Shape),
				Water = Number(given, "water", 0, Full, plain.Water),
				High = Number(given, "high", 0, Full, plain.High),
				Woods = Number(given, "woods", 0, Full, plain.Woods),
				Dry = Number(given, "dry", 0, Full, plain.Dry),
				Rivers = Number(given, "rivers", 0, Full, plain.Rivers),
				Scale = Number(given, "scale", 0, Full, plain.Scale),
				Towns = Number(given, "towns", 0, MostTowns, plain.Towns),
				Roads = given["roads"] is not { } roads || Flag(roads),
				Types = TypesOf(given["types"]),
			};
			return Problem is { } problem ? new Error<string>(problem) : made;
		}

		private bool Flag(JsonNode node)
		{
			if (node is JsonValue value && value.TryGetValue<bool>(out var flag)) return flag;
			Wrong("'roads' is true or false.");
			return true;
		}

		private string OneOf(JsonObject given, string name, IReadOnlyList<string> choices, string otherwise)
		{
			if (given[name] is not { } node) return otherwise;
			if (node is JsonValue value && value.TryGetValue<string>(out var text) && choices.Contains(text.Trim().ToLowerInvariant())) return text.Trim().ToLowerInvariant();
			Wrong($"'{name}' is one of {string.Join(", ", choices)}.");
			return otherwise;
		}

		private Dictionary<LandRole, string> TypesOf(JsonNode? node)
		{
			var types = new Dictionary<LandRole, string>();
			if (node is null) return types;
			if (node is not JsonObject given)
			{
				Wrong("'types' is an object, such as {\"woods\":\"jungle\"}.");
				return types;
			}

			foreach (var (name, type) in given)
			{
				if (!Enum.GetValues<LandRole>().Any(role => Name(role) == name)) Wrong($"'{name}' in 'types' is not a part of the land.");
				else if (type is JsonValue value && value.TryGetValue<string>(out var text) && LandTypes.IsType(text)) types[Enum.Parse<LandRole>(name, ignoreCase: true)] = text.Trim().ToLowerInvariant();
				else Wrong($"'{name}' in 'types' is a terrain type: letters, digits, _ and -.");
			}

			return types;
		}
	}
}
