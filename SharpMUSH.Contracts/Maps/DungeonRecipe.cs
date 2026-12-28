using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>The kinds of dungeon.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class DungeonKinds
{
	/// <summary>Rooms with straight walls, joined by passages, with doors between most of them.</summary>
	public const string Crypt = "crypt";

	/// <summary>Uneven chambers joined by winding tunnels, without doors.</summary>
	public const string Cave = "cave";

	/// <summary>Small rooms along straight tunnels, with a few doors.</summary>
	public const string Mine = "mine";

	public static IReadOnlyList<string> All { get; } = [Crypt, Cave, Mine];
}

/// <summary>What a square of a dungeon is, whatever the map's terrain types are called.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum DungeonPart
{
	/// <summary>The floor of a room.</summary>
	Floor,

	/// <summary>The floor of a passage.</summary>
	Passage,

	/// <summary>The way in, in the first room.</summary>
	Stairs,

	/// <summary>A throne or an altar in the largest room.</summary>
	Throne,

	Treasure,
	Tomb,
	Water,
	Mushrooms,
}

/// <summary>The settings for making a dungeon. The same settings always give the same dungeon.</summary>
/// <param name="Seed">The number that decides the details. Another seed gives another dungeon with the same settings.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record DungeonRecipe(int Seed)
{
	public const int LeastSide = 10, MostSide = 128, MostRooms = 40, MostSecrets = 10, MostWays = 100;

	/// <summary>One of <see cref="DungeonKinds"/>.</summary>
	public string Kind { get; init; } = DungeonKinds.Crypt;

	/// <summary>The size in squares, from <see cref="LeastSide"/> to <see cref="MostSide"/>.</summary>
	public int Width { get; init; } = 32;

	/// <inheritdoc cref="Width"/>
	public int Height { get; init; } = 20;

	/// <summary>The most rooms. There are fewer when no more fit.</summary>
	public int Rooms { get; init; } = 9;

	/// <summary>How many of the rooms close to each other get a second way between them, in percent. With 0 there is one way to each room.</summary>
	public int Ways { get; init; } = 35;

	/// <summary>The most secret doors. Most rooms can always be reached without finding one.</summary>
	public int Secrets { get; init; } = 1;

	/// <summary>Terrain types to use in place of the ones chosen for the map. An empty type leaves the part out.</summary>
	public IReadOnlyDictionary<DungeonPart, string> Types { get; init; } = new Dictionary<DungeonPart, string>();

	/// <summary>
	/// Reads settings such as <c>32x20,cave,rooms 9,seed 7</c>, in any order. Each may be left out.
	/// </summary>
	/// <param name="seed">The seed when the text has none.</param>
	public static Result<DungeonRecipe> Read(string text, int seed)
	{
		var recipe = new DungeonRecipe(seed);
		foreach (var setting in text.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			if (With(recipe, setting) is not { } next) return new Error<string>(Refusal(setting));
			recipe = next;
		}

		return recipe;
	}

	private static DungeonRecipe? With(DungeonRecipe recipe, string setting)
	{
		if (DungeonKinds.All.Contains(setting)) return recipe with { Kind = setting };
		if (setting.Split('x', StringSplitOptions.TrimEntries) is [var wide, var high] && Number(wide, LeastSide, MostSide) is { } width && Number(high, LeastSide, MostSide) is { } height)
			return recipe with { Width = width, Height = height };
		if (setting.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var name, var value]) return null;
		return name switch
		{
			"rooms" => Number(value, 1, MostRooms) is { } rooms ? recipe with { Rooms = rooms } : null,
			"ways" => Number(value, 0, MostWays) is { } ways ? recipe with { Ways = ways } : null,
			"secrets" => Number(value, 0, MostSecrets) is { } secrets ? recipe with { Secrets = secrets } : null,
			"seed" => Number(value, 0, LandRecipe.MostSeed) is { } seed ? recipe with { Seed = seed } : null,
			_ => Part(name) is { } part && LandTypes.IsType(value)
				? recipe with { Types = new Dictionary<DungeonPart, string>(recipe.Types) { [part] = value == None ? "" : value } }
				: null,
		};
	}

	/// <summary>Leaves a part out, in the settings as text.</summary>
	private const string None = "none";

	private static DungeonPart? Part(string name) => Enum.GetValues<DungeonPart>().Where(part => Name(part) == name).Select(part => (DungeonPart?)part).FirstOrDefault();

	private static int? Number(string text, int least, int most) =>
		int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most ? number : null;

	private static string Refusal(string setting) => setting.Split(' ')[0] switch
	{
		"rooms" => $"A dungeon has 1 to {MostRooms} rooms, such as: rooms 9",
		"ways" => $"Give the ways round in percent, 0 to {MostWays}, such as: ways 35",
		"secrets" => $"A dungeon has 0 to {MostSecrets} secret doors, such as: secrets 2",
		"seed" => "A seed is a whole number, such as: seed 7",
		var name when Part(name) is not null => $"Give the {name} a terrain type, or none, such as: {name} {name}",
		_ when setting.Contains('x') && setting.All(letter => char.IsAsciiDigit(letter) || letter is 'x' or ' ' or '-') => $"A dungeon is {LeastSide} to {MostSide} squares wide and high, such as: 32x20",
		_ => $"I don't understand '{setting}'. Give a size such as 32x20, {string.Join(", ", DungeonKinds.All.SkipLast(1))} or {DungeonKinds.All[^1]}, and rooms, ways, secrets or seed with a number.",
	};

	/// <summary>The settings as the text that <see cref="Read"/> takes.</summary>
	public string Write() => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height},{Kind},rooms {Rooms},ways {Ways},secrets {Secrets},seed {Seed}")
		+ string.Concat(Types.OrderBy(type => type.Key).Select(type => $",{Name(type.Key)} {(type.Value.Length == 0 ? None : type.Value)}"));

	/// <summary>The name of a part in the settings.</summary>
	public static string Name(DungeonPart part) => part.ToString().ToLowerInvariant();
}

/// <summary>The terrain type used for each part of a dungeon on one map. A part without a type is left out.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class DungeonTypes
{
	private readonly Dictionary<DungeonPart, string> _types = [];

	/// <summary>The names to look for, for each part, the preferred one first.</summary>
	private static string[] Names(string kind, DungeonPart part) => (part, kind) switch
	{
		(DungeonPart.Floor, DungeonKinds.Crypt) => ["floor", "room", "hall", "cave", "rock"],
		(DungeonPart.Floor, DungeonKinds.Cave) => ["cave", "cavern", "tunnel", "floor", "rock"],
		(DungeonPart.Floor, _) => ["mine", "cave", "tunnel", "floor", "rock"],
		(DungeonPart.Passage, DungeonKinds.Crypt) => ["corridor", "passage", "floor", "cave"],
		(DungeonPart.Passage, _) => ["tunnel", "cave", "passage", "corridor", "floor"],
		(DungeonPart.Stairs, _) => ["stairs", "entrance", "stairs-up"],
		(DungeonPart.Throne, DungeonKinds.Crypt) => ["throne", "altar"],
		(DungeonPart.Treasure, _) => ["treasure", "treasury", "vault", "hoard"],
		(DungeonPart.Tomb, DungeonKinds.Crypt) => ["tomb", "crypt", "grave"],
		(DungeonPart.Water, DungeonKinds.Cave) => ["water", "pool", "lake"],
		(DungeonPart.Mushrooms, DungeonKinds.Cave) => ["mushrooms", "mushroom", "fungus"],
		_ => [],
	};

	/// <param name="drawn">The terrain types the map's tile set has pictures for; null when that is not known, and any type can be used.</param>
	public DungeonTypes(DungeonRecipe recipe, IReadOnlySet<string>? drawn)
	{
		foreach (var part in Enum.GetValues<DungeonPart>())
		{
			var names = Names(recipe.Kind, part);
			if (names.Length == 0) continue;
			var type = recipe.Types.GetValueOrDefault(part)
				?? names.FirstOrDefault(name => drawn?.Contains(name) != false)
				?? "";
			if (type.Length > 0) _types[part] = type;
		}

		if (_types.TryGetValue(DungeonPart.Floor, out var floor)) _types.TryAdd(DungeonPart.Passage, floor);
	}

	/// <summary>The terrain type for <paramref name="part"/>; null when the map has none.</summary>
	public string? this[DungeonPart part] => _types.GetValueOrDefault(part);

	/// <summary>Whether the map has a terrain type for the floor, without which no dungeon can be made.</summary>
	public bool HasFloor => _types.ContainsKey(DungeonPart.Floor);

	/// <summary><paramref name="recipe"/> with these types written out, so that it gives the same dungeon wherever it is made.</summary>
	public DungeonRecipe In(DungeonRecipe recipe) => recipe with
	{
		Types = Enum.GetValues<DungeonPart>().Where(part => Names(recipe.Kind, part).Length > 0).ToDictionary(part => part, part => _types.GetValueOrDefault(part) ?? ""),
	};
}
