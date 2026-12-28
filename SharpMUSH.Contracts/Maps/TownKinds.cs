using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>When a kind of town is set, which decides what its streets are called.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum TownAge
{
	Older,
	Modern,
	Future,
}

/// <summary>A kind of town the room maker has settings for, such as a farming village or a space colony.</summary>
/// <param name="Shape">One of <see cref="TownShapes"/>.</param>
/// <param name="Buildings">Its special buildings, the most important first. A name that is listed twice is built twice.</param>
/// <param name="Homes">The share of the free space beside the streets that gets homes, in percent.</param>
/// <param name="Genres">The genres of the tile sets it fits, as MSSP names them.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record TownKind(string Id, string Shape, IReadOnlyList<string> Buildings, int Shops, int Homes, IReadOnlyList<string> Genres)
{
	public TownAge Age { get; init; }

	/// <summary>What people live in: <c>home</c>, or <c>apartments</c> for tall buildings.</summary>
	public string Dwelling { get; init; } = "home";

	/// <summary>Whether it has a wall around it.</summary>
	public bool Walls { get; init; }

	/// <summary>Whether its main streets are avenues.</summary>
	public bool Avenues { get; init; }

	/// <summary>Whether its side streets are alleys.</summary>
	public bool Alleys { get; init; }

	/// <summary><paramref name="recipe"/> with the settings of this kind of town.</summary>
	public RoomRecipe Set(RoomRecipe recipe) => recipe with { Kind = RoomKinds.Town, Shape = Shape, Buildings = Buildings, Shops = Shops, Homes = Homes, Dwelling = Dwelling, Walls = Walls, Avenues = Avenues, Alleys = Alleys };
}

[Experimental(PluginContractDiagnostics.Maps)]
public static class TownKinds
{
	/// <summary>The kinds of town, in the order the portal lists them. The first is for any tile set that fits none of the others.</summary>
	public static IReadOnlyList<TownKind> All { get; } =
	[
		Kind("market", TownShapes.Crossroads, "hall inn temple smithy stable", 2, 30, "Fantasy") with { Alleys = true },
		Kind("farming", TownShapes.Winding, "mill inn temple stable", 1, 25),
		Kind("port", TownShapes.Winding, "harbour inn warehouse hall inn tower", 2, 35) with { Alleys = true },
		Kind("mining", TownShapes.Winding, "hall warehouse inn smithy healer", 1, 30),
		Kind("garrison", TownShapes.Ring, "castle barracks smithy stable inn prison", 1, 30) with { Walls = true, Alleys = true },
		Kind("university", TownShapes.Crossroads, "school library theatre inn museum temple", 3, 35) with { Alleys = true },
		Kind("haunted", TownShapes.Winding, "temple graveyard inn healer prison", 1, 15, "Gothic") with { Alleys = true },
		Kind("modern", TownShapes.Grid, "hall school hospital police fire-station restaurant station", 3, 40, "Modern") with { Age = TownAge.Modern, Avenues = true },
		Kind("downtown", TownShapes.Grid, "office office inn restaurant nightclub theatre museum police station office", 4, 45) with { Age = TownAge.Modern, Dwelling = "apartments", Avenues = true, Alleys = true },
		Kind("industry", TownShapes.Grid, "factory factory warehouse warehouse station office garage fire-station", 1, 25, "Steampunk") with { Age = TownAge.Modern },
		Kind("military", TownShapes.Grid, "barracks office barracks hospital garage warehouse bunker antenna airport", 0, 0, "World War II") with { Age = TownAge.Modern, Walls = true },
		Kind("camp", TownShapes.Crossroads, "camp camp camp laboratory warehouse antenna outpost", 0, 0, "Pulp") with { Age = TownAge.Modern },
		Kind("wasteland", TownShapes.Winding, "scrapyard inn garage bunker antenna healer", 2, 20, "Post-Apocalyptic") with { Age = TownAge.Future, Walls = true },
		Kind("neon", TownShapes.Grid, "office nightclub nightclub restaurant laboratory garage police office", 4, 45, "Cyberpunk") with { Age = TownAge.Future, Dwelling = "apartments", Avenues = true, Alleys = true },
		Kind("colony", TownShapes.Ring, "office spaceport laboratory hospital greenhouse barracks antenna warehouse", 2, 30, "Star Wars", "Science Fiction") with { Age = TownAge.Future, Avenues = true },
	];

	/// <summary>The genres that decide, from the narrowest: a set for Cyberpunk is also one for Science Fiction.</summary>
	private static readonly string[] Deciding = ["Star Wars", "Steampunk", "World War II", "Gothic", "Fantasy", "Pulp", "Post-Apocalyptic", "Cyberpunk", "Modern", "Science Fiction"];

	/// <summary>The kind of town that fits a tile set for <paramref name="genres"/>.</summary>
	public static TownKind For(IReadOnlyList<string> genres) =>
		Deciding.Where(genres.Contains).Select(genre => All.First(kind => kind.Genres.Contains(genre))).FirstOrDefault(All[0]);

	private static TownKind Kind(string id, string shape, string buildings, int shops, int homes, params string[] genres) =>
		new(id, shape, buildings.Split(' '), shops, homes, genres);
}
