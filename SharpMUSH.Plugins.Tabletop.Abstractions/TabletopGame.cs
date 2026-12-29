using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>What someone is on a tabletop.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TabletopPart>))]
public enum TabletopPart
{
	/// <summary>Runs its stages.</summary>
	Storyteller,

	/// <summary>Plays a character.</summary>
	Player,

	/// <summary>Looks on.</summary>
	Watcher,
}

/// <summary>Someone who belongs to a tabletop.</summary>
/// <param name="Character">Their objid.</param>
/// <param name="Part">What they are there.</param>
public sealed record TabletopSeat(string Character, TabletopPart Part);

/// <summary>A group that plays together. What they play on are its <see cref="Stages"/>.</summary>
/// <param name="Id">Its number, as commands and functions take it: <c>5</c>.</param>
/// <param name="Name">What its people know it by.</param>
public sealed record TabletopGame(string Id, string Name)
{
	/// <summary>Its people, in the order they came.</summary>
	public ImmutableArray<TabletopSeat> Seats { get; init; } = [];

	/// <summary>The package whose rules it is played with, of those that fill <c>tabletop/system</c>; null for the first of them.</summary>
	public string? System { get; init; }

	/// <summary>The objid of the object whose attributes hold its house rules; null for none.</summary>
	public string? Rules { get; init; }

	/// <summary>Whether anyone may look at it, and not only its people.</summary>
	public bool Open { get; init; }

	/// <summary>The number the last stage was given.</summary>
	public int Staged { get; init; }

	/// <summary>The number the last token was given, on whichever stage.</summary>
	public int Numbered { get; init; }

	/// <summary>The maps it has set up for play, in the order they were made.</summary>
	[JsonIgnore]
	public ImmutableArray<TabletopStage> Stages { get; init; } = [];

	/// <summary>The stage with that number; null when there is none.</summary>
	public TabletopStage? Stage(string? id) => id is null ? null : Stages.FirstOrDefault(stage => stage.Id == id);

	/// <summary>What someone is here; null when they don't belong to it.</summary>
	public TabletopPart? Part(string character) => Seats.FirstOrDefault(seat => seat.Character == character)?.Part;

	/// <summary>The objids of those who run it.</summary>
	[JsonIgnore]
	public IEnumerable<string> Storytellers => Seats.Where(seat => seat.Part == TabletopPart.Storyteller).Select(seat => seat.Character);

	/// <summary>The same tabletop with <paramref name="stage"/> in place of the one with its number.</summary>
	public TabletopGame With(TabletopStage stage) => this with { Stages = [.. Stages.Select(each => each.Id == stage.Id ? stage : each)] };
}

/// <summary>One level of a stored map, set up for play. The same map can be used by several stages.</summary>
/// <param name="Tabletop">The number of the tabletop it belongs to.</param>
/// <param name="Id">Its number there.</param>
/// <param name="Name">Its short name, which no other stage of the tabletop has.</param>
/// <param name="Map">The map's objid.</param>
/// <param name="Level">The level of the map the tokens stand on.</param>
/// <param name="Storyteller">The objid of the storyteller who runs it.</param>
public sealed record TabletopStage(string Tabletop, string Id, string Name, string Map, int Level, string Storyteller)
{
	/// <summary>The reality whose land it is played on; null for the ordinary land.</summary>
	public string? Reality { get; init; }

	/// <summary>The turn order's round, from 1; 0 while nobody takes turns and every token moves freely.</summary>
	public int Round { get; init; }

	/// <summary>The id of the token whose turn it is; null while nobody takes turns.</summary>
	public string? Turn { get; init; }

	/// <summary>Whether players see only what a player's token sees.</summary>
	public bool Sight { get; init; } = true;

	/// <summary>How many squares far a token sees when the rules don't say.</summary>
	public int Range { get; init; } = 20;

	/// <summary>Whether everyone at the tabletop may open it, and not only its members and those with a token on it.</summary>
	public bool Open { get; init; }

	/// <summary>The number of the scene that is played on it; null for none.</summary>
	public string? Scene { get; init; }

	/// <summary>The objids of those who may open it without a token on it.</summary>
	public ImmutableHashSet<string> Members { get; init; } = [];

	/// <summary>The tokens, in the order they were added.</summary>
	public ImmutableArray<TabletopToken> Tokens { get; init; } = [];

	/// <summary>The doors that are not as the map has them, and those the map knows nothing of.</summary>
	public ImmutableArray<TabletopDoor> Doors { get; init; } = [];

	/// <summary>Its full address, in numbers: <c>5/2</c>.</summary>
	[JsonIgnore]
	public string Address => $"{Tabletop}/{Id}";

	/// <summary>Whether tokens take turns.</summary>
	[JsonIgnore]
	public bool InTurns => Round > 0;

	/// <summary>The token with that id; null when there is none.</summary>
	public TabletopToken? Token(string? id) => id is null ? null : Tokens.FirstOrDefault(token => token.Id == id);

	/// <summary>The full address of a token on it: <c>5/2/7</c>.</summary>
	public string AddressOf(TabletopToken token) => $"{Address}/{token.Id}";

	/// <summary>The tokens that have a place in the turn order, the first to move first.</summary>
	public IEnumerable<TabletopToken> Order() =>
		Tokens.Where(token => token.Order is not null).OrderByDescending(token => token.Order).ThenBy(token => int.Parse(token.Id));

	/// <summary>The same stage with <paramref name="token"/> in place of the one with its id.</summary>
	public TabletopStage With(TabletopToken token) => this with { Tokens = [.. Tokens.Select(each => each.Id == token.Id ? token : each)] };
}

/// <summary>A token: a character, a foe or a thing on the map.</summary>
/// <param name="Id">Its number, which no other token of the tabletop has and which it keeps on another stage.</param>
/// <param name="Name">What it is called.</param>
/// <param name="X">The column of its place; for one of several squares, the one furthest west and south.</param>
/// <param name="Y">The row of its place.</param>
public sealed record TabletopToken(string Id, string Name, int X, int Y)
{
	/// <summary>The objid of the character it stands for; null when the storyteller plays it.</summary>
	public string? Character { get; init; }

	/// <summary>The address of its picture; null for the character's own, or its letters.</summary>
	public string? Picture { get; init; }

	/// <summary>Whether the picture has a see-through ground and stands out over the top of the token's ring; null to go by the rules, or no.</summary>
	public bool? Cutout { get; init; }

	/// <summary>How large the picture is in its ring, in percent; null to go by the rules, or 100.</summary>
	public int? Scale { get; init; }

	/// <summary>The name of its colour, as <c>tone()</c> takes it.</summary>
	public string? Tone { get; init; }

	/// <summary>How many squares it is wide and deep, when the storyteller set it; null to go by the rules, or 1.</summary>
	public int? Size { get; init; }

	/// <summary>Whether only the storyteller sees it.</summary>
	public bool Hidden { get; init; }

	/// <summary>What its moves have cost this turn.</summary>
	public double Moved { get; init; }

	/// <summary>Its place in the turn order: the highest moves first. Null when it takes no turns.</summary>
	public double? Order { get; init; }

	/// <summary>What it may spend on moves in a turn, when the storyteller set it; null to go by the rules.</summary>
	public double? Speed { get; init; }

	/// <summary>How many squares far it sees, when the storyteller set it; null to go by the rules.</summary>
	public int? Range { get; init; }

	/// <summary>The bars the storyteller gave it, such as its health.</summary>
	public ImmutableArray<TabletopBar> Bars { get; init; } = [];

	/// <summary>The conditions the storyteller gave it, such as <c>prone</c>.</summary>
	public ImmutableArray<TabletopCondition> Conditions { get; init; } = [];

	/// <summary>The ids of the tokens it has as targets.</summary>
	public ImmutableArray<string> Targets { get; init; } = [];

	/// <summary>The squares it stands on.</summary>
	public IEnumerable<(int X, int Y)> Squares() => Squares(X, Y);

	/// <summary>The squares it would stand on at (x, y).</summary>
	public IEnumerable<(int X, int Y)> Squares(int x, int y) =>
		from down in Enumerable.Range(0, Size ?? 1) from right in Enumerable.Range(0, Size ?? 1) select (x + right, y + down);
}

/// <summary>A measured amount on a token.</summary>
/// <param name="Name">What it measures: <c>HP</c>.</param>
/// <param name="Value">How much there is.</param>
/// <param name="Max">How much there can be.</param>
/// <param name="Tone">The name of its colour; null for the portal's own choice.</param>
public sealed record TabletopBar(string Name, double Value, double Max, string? Tone = null)
{
	/// <summary>The amounts one press changes it by, with spaces between: <c>1 5 10</c>. Null for the portal's own choice.</summary>
	public string? Steps { get; init; }

	/// <summary>
	/// The command that changes it, when that isn't <c>+tabletop/bar</c>: <c>+heal &lt;token&gt;=&lt;change&gt;</c>, with the names a button's
	/// command has and <c>&lt;change&gt;</c>, a number with its sign. A bar of the rules that has none is only shown.
	/// </summary>
	public string? Command { get; init; }
}

/// <summary>Something that holds for a token until it is taken away.</summary>
/// <param name="Name">What it is: <c>prone</c>.</param>
/// <param name="Icon">The name of a map icon, or the address of a picture; null to show its first letters.</param>
/// <param name="Tone">The name of its colour; null for the portal's own choice.</param>
public sealed record TabletopCondition(string Name, string? Icon = null, string? Tone = null)
{
	/// <summary>What it means, for whoever points at it.</summary>
	public string? Hint { get; init; }

	/// <summary>
	/// The command that gives it and takes it away, when that isn't <c>+tabletop/condition</c>: <c>+afflict &lt;token&gt;=&lt;condition&gt;,&lt;state&gt;</c>,
	/// with the names a button's command has, and <c>&lt;state&gt;</c>, 1 to give it. One of the rules that has none is only shown.
	/// </summary>
	public string? Command { get; init; }
}

/// <summary>How a door stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TabletopDoorState>))]
public enum TabletopDoorState
{
	/// <summary>Shut, and anybody beside it can open it.</summary>
	Closed,

	/// <summary>Open: nothing is in the way there.</summary>
	Open,

	/// <summary>Shut, and only the storyteller opens it, or a character who passes the map's lock there.</summary>
	Locked,

	/// <summary>Shut, and players see a wall. Only the storyteller opens it.</summary>
	Secret,
}

/// <summary>
/// A door between two places: on the side of the place at (<paramref name="X"/>, <paramref name="Y"/>) that the step
/// (<paramref name="Dx"/>, <paramref name="Dy"/>) goes through.
/// </summary>
/// <param name="X">The column of the place it is a side of.</param>
/// <param name="Y">The row of that place.</param>
/// <param name="Dx">The step east through it.</param>
/// <param name="Dy">The step north through it.</param>
/// <param name="State">How it stands.</param>
public sealed record TabletopDoor(int X, int Y, int Dx, int Dy, TabletopDoorState State)
{
	/// <summary>The one way of the two to name a side that doors are kept by, whichever of its places it was named from.</summary>
	public static (int X, int Y, int Dx, int Dy) Key(int x, int y, int dx, int dy) =>
		dx > 0 || (dx == 0 && dy > 0) ? (x, y, dx, dy) : (x + dx, y + dy, -dx, -dy);
}
