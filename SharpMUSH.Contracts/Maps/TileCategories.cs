using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The categories that pictures and grounds of tile sets are sorted into (<c>category:</c>, format 1.34). The list is the same
/// for every set, so a builder can look for the trees or the buildings of all of them at once.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TileCategories
{
	public const string Ground = "ground", Water = "water", Roads = "roads", Other = "other";

	/// <summary>The categories a package or a map may name, in the order they are listed.</summary>
	public static readonly IReadOnlyList<string> Named =
		[Ground, Water, Roads, "plants", "rocks", "homes", "buildings", "monuments", "furniture", "vehicles", "objects", "space"];

	/// <summary><see cref="Named"/>, and last the category of what names none.</summary>
	public static readonly IReadOnlyList<string> All = [.. Named, Other];

	/// <summary>Whether the category is for the land itself. What stands on such a ground does not take its category or tags.</summary>
	private static bool IsLand(string? category) => category is null or Ground or Water or Roads;

	/// <summary>Whether a ground of the category is a terrain. Any other is a landmark, something that stands on one.</summary>
	public static bool IsTerrain(string category) => category is Ground or Water or Roads or Other or "plants" or "rocks" or "space";

	/// <summary>The category of a ground: its own, or one that follows from its tiles.</summary>
	public static string Of(TileGroundSpec ground) => ground.Category ?? ground switch
	{
		{ Liquid: true } => Water,
		{ IsLand: true } => Ground,
		{ Wall: not null } => "buildings",
		_ => Other,
	};

	/// <summary>
	/// The category of a picture: the one it names on any of the grounds it stands on, or else that of the first of those grounds
	/// that is not only land.
	/// </summary>
	public static string Of(IReadOnlyList<(TileCoverSpec Cover, TileGroundSpec Ground)> uses) => Sorted(uses).Category;

	/// <summary>The category of a picture, and the tags that come with it.</summary>
	private static (string Category, IReadOnlyList<string> Tags) Sorted(IReadOnlyList<(TileCoverSpec Cover, TileGroundSpec Ground)> uses) =>
		uses.FirstOrDefault(use => use.Cover.Category is not null).Cover is { Category: { } own } ? (own, [])
		: uses.FirstOrDefault(use => !IsLand(use.Ground.Category)).Ground is { Category: { } its } ground ? (its, ground.Tags)
		: (Other, []);

	/// <summary>The tags of a ground, with those that follow from how it is drawn.</summary>
	/// <param name="under">The ground whose tiles it has; null when it has its own.</param>
	public static IReadOnlyList<string> TagsOf(TileGroundSpec ground, TileGroundSpec? under) =>
		[.. ground.Tags.Concat(Drawn(ground.Frames > 1 || under is { Frames: > 1 } || ground.Cover.Any(cover => cover.Frames > 1), ground.Light is not null || ground.Cover.Any(IsLit), false)).Distinct(StringComparer.Ordinal)];

	/// <summary>The tags of a picture: its own, those of the ground its category comes from, and those that follow from how it is drawn.</summary>
	/// <param name="across">How many tiles wide it is.</param>
	public static IReadOnlyList<string> TagsOf(IReadOnlyList<(TileCoverSpec Cover, TileGroundSpec Ground)> uses, double across) =>
		[.. uses.SelectMany(use => use.Cover.Tags)
			.Concat(Sorted(uses).Tags)
			.Concat(Drawn(uses.Any(use => use.Cover.Frames > 1), uses.Any(use => IsLit(use.Cover)), across >= LargeAcross))
			.Distinct(StringComparer.Ordinal)];

	/// <summary>The tags the game adds by itself, so that no package needs to: it moves, it has lamps or a flame, it is at least <see cref="LargeAcross"/> tiles wide.</summary>
	public const string Moving = "moving", Lit = "lit", Large = "large";

	private const double LargeAcross = 1.75;

	private static bool IsLit(TileCoverSpec cover) => cover.Light.Count > 0;

	private static IEnumerable<string> Drawn(bool moves, bool lit, bool large)
	{
		if (moves) yield return Moving;
		if (lit) yield return Lit;
		if (large) yield return Large;
	}

	/// <summary>The most tags one picture or ground may have, and the most letters in one.</summary>
	public const int MostTags = 12, TagLength = 24;

	/// <summary>Whether <paramref name="tag"/> is written as a tag is: lower-case letters, digits and single hyphens.</summary>
	public static bool IsTag(string tag) => tag.Length is > 0 and <= TagLength && tag.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter == '-')
		&& tag[0] != '-' && tag[^1] != '-' && !tag.Contains("--", StringComparison.Ordinal);
}
