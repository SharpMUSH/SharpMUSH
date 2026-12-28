using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>The part a place has in the land, such as woods or a river, whatever the map's terrain types are called.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum LandRole
{
	Water,
	River,
	Sand,
	Grass,
	Woods,
	Marsh,
	Farm,
	Hills,
	Mountain,
	Village,
	Town,
	Road,
	Floor,
	Rock,
	Pool,
	Growth,
	Crystal,
	Rubble,
}

/// <summary>The terrain type used for each part of the land on one map. A part without a type is left out.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class LandTypes
{
	private readonly Dictionary<LandRole, string> _types;
	private readonly Dictionary<string, LandRole> _roles = new(StringComparer.Ordinal);

	/// <summary>
	/// The names to look for, for each part, the preferred one first. When neither the map nor its tile set says which types exist, the first name
	/// is used. A part whose list starts with an empty name is left out in that case.
	/// </summary>
	private static readonly Dictionary<LandRole, string[]> Names = new()
	{
		[LandRole.Water] = ["water", "sea", "ocean", "lake"],
		[LandRole.River] = ["river", "stream"],
		[LandRole.Sand] = ["sand", "beach", "shore", "desert", "dunes"],
		[LandRole.Grass] = ["grass", "plains", "plain", "grassland", "meadow", "field"],
		[LandRole.Woods] = ["forest", "woods", "wood", "jungle"],
		[LandRole.Marsh] = ["", "swamp", "marsh", "bog"],
		[LandRole.Farm] = ["", "farm", "farmland"],
		[LandRole.Hills] = ["hills", "hill", "highland"],
		[LandRole.Mountain] = ["mountain", "mountains", "peak"],
		[LandRole.Village] = ["village", "settlement", "hamlet"],
		[LandRole.Town] = ["", "town", "city"],
		[LandRole.Road] = ["road", "path", "trail"],
		[LandRole.Floor] = ["cave", "floor", "cavern", "tunnel"],
		[LandRole.Rock] = ["rock", "wall", "stone"],
		[LandRole.Pool] = ["water", "pool", "lake"],
		[LandRole.Growth] = ["", "mushroom", "mushrooms", "fungus"],
		[LandRole.Crystal] = ["", "crystal", "crystals"],
		[LandRole.Rubble] = ["", "stalagmite", "stalagmites", "rubble"],
	};

	private static readonly LandRole[] CaveRoles = [LandRole.Floor, LandRole.Rock, LandRole.Pool, LandRole.Growth, LandRole.Crystal, LandRole.Rubble];

	/// <summary>The parts of each kind of land.</summary>
	public static IReadOnlyList<LandRole> Of(string kind) =>
		kind == LandKinds.Cave ? CaveRoles : [.. Enum.GetValues<LandRole>().Where(role => !CaveRoles.Contains(role))];

	/// <summary>The terrain types for the parts of the kind of land in <paramref name="recipe"/>.</summary>
	/// <param name="used">The terrain types already used on the map. These are preferred.</param>
	/// <param name="drawn">The terrain types the map's tile set has pictures for; null when the map has no tile set, and any type can be used.</param>
	public LandTypes(LandRecipe recipe, IReadOnlySet<string> used, IReadOnlySet<string>? drawn)
	{
		Kind = recipe.Kind;
		_types = [];
		foreach (var role in Of(recipe.Kind))
		{
			var names = Names[role].Where(name => name.Length > 0).ToArray();
			var type = recipe.Types.GetValueOrDefault(role)
				?? names.FirstOrDefault(name => used.Contains(name) && drawn?.Contains(name) != false)
				?? names.FirstOrDefault(name => drawn?.Contains(name) ?? false)
				?? (drawn is null && Names[role][0].Length > 0 ? names[0] : "");
			if (type.Length > 0) _types[role] = type;
			foreach (var name in names) _roles.TryAdd(name, role);
		}

		// The settings decide first, whatever a type's name usually means.
		foreach (var (role, type) in _types.OrderByDescending(type => type.Key)) _roles[type] = role;
	}

	public string Kind { get; }

	/// <summary>The terrain type for <paramref name="role"/>; null when the map has none.</summary>
	public string? this[LandRole role] => _types.GetValueOrDefault(role);

	/// <summary>The parts this kind of land needs but the map has no terrain type for.</summary>
	public IReadOnlyList<LandRole> Missing =>
		[.. (Kind == LandKinds.Cave ? (LandRole[])[LandRole.Floor, LandRole.Rock] : [LandRole.Water, LandRole.Grass]).Where(role => !_types.ContainsKey(role))];

	/// <summary>The part a stored terrain type has in a land; null for a type that is no part of one.</summary>
	public LandRole? RoleOf(string type) => _roles.TryGetValue(type, out var role) ? role : null;

	/// <summary>Whether <paramref name="text"/> is allowed as a terrain type, or is empty.</summary>
	public static bool IsType(string text) => text.Trim() is { Length: <= 32 } type && type.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-');
}
