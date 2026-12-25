namespace SharpMUSH.Library.Maps;

/// <summary>What a <see cref="StandardType"/> is for, in the order Edit map lists them.</summary>
public enum StandardTypeGroup
{
	Ground,
	Town,
	Indoors,
}

/// <summary>A terrain type every tile set can draw.</summary>
/// <param name="Name">The type itself.</param>
/// <param name="Others">Other words for it. A room or place may have any of them.</param>
/// <param name="Instead">The types to draw it as when a tile set has neither its name nor one of the other words, the nearest first.</param>
public sealed record StandardType(string Name, StandardTypeGroup Group, IReadOnlyList<string> Others, IReadOnlyList<string> Instead)
{
	/// <summary>Its name and the other words for it.</summary>
	public IEnumerable<string> Words => Others.Prepend(Name);

	/// <summary>Whether it is something that stands on a room's terrain, such as an inn, or what a room indoors is for, such as a kitchen. Otherwise it is a terrain.</summary>
	public bool Landmark => Group != StandardTypeGroup.Ground && Name is not ("city" or "town" or "inside" or "corridor");
}

/// <summary>
/// The terrain types every tile set can draw, whichever words the set lists itself. They are the words the MUD client MudForge
/// draws, and six for places it has no word for: <c>farmland</c>, <c>castle</c>, <c>tower</c>, <c>harbour</c>,
/// <c>corridor</c> and <c>prison</c>.
/// </summary>
public static class StandardTypes
{
	public static IReadOnlyList<StandardType> All { get; } =
	[
		Ground("field", "grass plains plain meadow grassland pasture", "desert rock"),
		Ground("farmland", "farm crops wheat", "field"),
		Ground("forest", "woods wood lightforest darkforest thickforest taiga", "field"),
		Ground("jungle", "rainforest", "forest"),
		Ground("swamp", "marsh mire bog fen", "water"),
		Ground("hills", "hill plateau highland", "field"),
		Ground("mountain", "mountains peak", "rock"),
		Ground("rock", "stone cliff cliffs", "mountain"),
		Ground("beach", "sand shore coast", "desert"),
		Ground("desert", "dunes sandy", "beach wasteland rock"),
		Ground("wasteland", "badlands barren waste", "desert"),
		Ground("tundra", "snow", "ice rock"),
		Ground("ice", "", "tundra"),
		Ground("lava", "magma volcano", "rock"),
		Ground("water", "river stream lake sea ocean pond swim noswim underwater", "air"),
		Ground("cave", "cavern tunnel mine", "underground rock"),
		Ground("underground", "catacomb crypt tomb sewer dungeon shadow", "cave"),
		Ground("crystal", "crystals", "rock"),
		Ground("ruins", "ruin rubble", "rock"),
		Ground("air", "sky cloud clouds void space", "water"),

		Town("city", "street square plaza paving", "town inside"),
		Town("town", "village settlement hamlet", "city"),
		Town("home", "house houses cottage residential apartments", "building"),
		Town("building", "", "town"),
		Town("shop", "store market shops", "building"),
		Town("inn", "tavern bar pub hotel", "shop"),
		Town("smithy", "forge blacksmith workshop", "shop"),
		Town("temple", "church shrine chapel", "hall"),
		Town("library", "archive study", "hall"),
		Town("hall", "palace manor government", "building"),
		Town("castle", "fort fortress keep stronghold base", "hall"),
		Town("barracks", "guard garrison", "castle"),
		Town("tower", "spire lighthouse", "castle"),
		Town("stable", "stables", "home"),
		Town("harbour", "harbor port dock docks pier", "water"),

		Indoors("inside", "indoors room floor metal", "city"),
		Indoors("corridor", "passage hallway", "inside"),
		Indoors("kitchen", "scullery", "inside"),
		Indoors("bedroom", "quarters", "inside"),
		Indoors("bath", "bathroom", "inside"),
		Indoors("cellar", "vault", "inside"),
		Indoors("prison", "jail cell brig", "inside"),
	];

	private static readonly Dictionary<string, StandardType> ByWord = All
		.SelectMany(type => type.Words.Select(word => (Word: word, Type: type)))
		.ToDictionary(entry => entry.Word, entry => entry.Type, StringComparer.OrdinalIgnoreCase);

	/// <summary>The standard type <paramref name="word"/> is the name of, or another word for; null for a word of the game's own.</summary>
	public static StandardType? Of(string word) => ByWord.GetValueOrDefault(word);

	/// <summary>Whether <paramref name="word"/> is a word for a standard type that is a landmark.</summary>
	public static bool IsLandmark(string word) => Of(word) is { Landmark: true };

	/// <summary>
	/// The word to draw <paramref name="type"/> as in a tile set that has pictures for the words <paramref name="has"/> says yes to:
	/// itself when the set has it, else another word for the same type, else the nearest type the set has. Null when
	/// <paramref name="type"/> is no standard type, or the set has nothing near it.
	/// </summary>
	public static string? DrawnAs(string type, Func<string, bool> has)
	{
		if (has(type)) return type;
		var tried = new HashSet<StandardType>();
		return Of(type) is { } standard ? Nearest(standard) : null;

		string? Nearest(StandardType standard) => !tried.Add(standard) ? null
			: standard.Words.FirstOrDefault(has) ?? standard.Instead.Select(name => Nearest(ByWord[name])).FirstOrDefault(found => found is not null);
	}

	/// <summary>
	/// The word to draw <paramref name="type"/> as in a tile set that has grounds and ways, such as roads and rivers: a ground near it
	/// comes before a way, which is only a strip.
	/// </summary>
	public static string? DrawnAs(string type, Func<string, bool> ground, Func<string, bool> way) =>
		ground(type) || way(type) ? type : DrawnAs(type, ground) ?? DrawnAs(type, way);

	private static StandardType Ground(string name, string others, string instead) => Read(name, StandardTypeGroup.Ground, others, instead);

	private static StandardType Town(string name, string others, string instead) => Read(name, StandardTypeGroup.Town, others, instead);

	private static StandardType Indoors(string name, string others, string instead) => Read(name, StandardTypeGroup.Indoors, others, instead);

	private static StandardType Read(string name, StandardTypeGroup group, string others, string instead) =>
		new(name, group, others.Split(' ', StringSplitOptions.RemoveEmptyEntries), instead.Split(' '));
}
