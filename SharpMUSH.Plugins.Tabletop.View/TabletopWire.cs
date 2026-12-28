namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>What the server tells the browser of a tabletop, as one reader may see it. Names are camel case on the wire.</summary>
/// <param name="Runs">Whether the reader runs it, and so sees and may do everything.</param>
/// <param name="Storyteller">Who runs it.</param>
/// <param name="Turn">The token whose turn it is; null when nobody takes turns, or the reader can't see whose it is.</param>
/// <param name="Space">The space the map's places are in.</param>
/// <param name="Diagonal">How corner steps are counted: <c>one</c>, <c>alternate</c> or <c>none</c>.</param>
/// <param name="Order">The ids of the tokens that take turns and that the reader sees, the first to move first.</param>
/// <param name="Seen">The squares the reader's tokens see, as runs of a row: <c>[row, first, last]</c>. Null when nothing is kept from them.</param>
/// <param name="Walls">The walls near the tokens, where the storyteller can put a door.</param>
/// <param name="Problems">What went wrong with the rules lately, for the storyteller.</param>
public sealed record TabletopView(string Id, string Name, string Map, int Level, bool Runs, string Storyteller, int Round, string? Turn,
	string Space, string Diagonal, bool Sight, IReadOnlyList<TokenView> Tokens, IReadOnlyList<string> Order, IReadOnlyList<DoorView> Doors,
	IReadOnlyList<int[]>? Seen, IReadOnlyList<WallView> Walls, IReadOnlyList<string> Problems);

/// <param name="Yours">Whether the reader moves it.</param>
/// <param name="Picture">Its own picture, else its character's portrait; null when it shows its first letters.</param>
/// <param name="Left">What it may still spend on moves this turn; null when nobody takes turns.</param>
public sealed record TokenView(string Id, string Name, int X, int Y, int Size, bool Yours, bool Hidden, string? Picture,
	string? Tone, double? Left, IReadOnlyList<BarView> Bars, IReadOnlyList<ConditionView> Conditions, IReadOnlyList<string> Targets);

public sealed record BarView(string Name, double Value, double Max, string? Tone);

public sealed record ConditionView(string Name, string? Icon, string? Tone);

/// <summary>A door on the side of the place at x, y that the step dx, dy goes through.</summary>
/// <param name="State"><c>closed</c>, <c>open</c>, <c>locked</c> or <c>secret</c>.</param>
/// <param name="Map">Whether the map has a locked way there, so the door can't be taken away.</param>
public sealed record DoorView(int X, int Y, int Dx, int Dy, string State, bool Map);

public sealed record WallView(int X, int Y, int Dx, int Dy);

/// <summary>What a chosen token can do.</summary>
/// <param name="Reach">
/// The squares it can walk to: <c>[x, y, cost × 100, index of the square before it]</c>, the first of them its own.
/// </param>
/// <param name="Others">How far away the other tokens are, and whether it sees them.</param>
public sealed record ChoiceView(string Token, IReadOnlyList<int[]> Reach, IReadOnlyList<OtherView> Others, IReadOnlyList<ActionView> Actions);

public sealed record OtherView(string Id, double Distance, bool Seen);

public sealed record ActionView(string Label, string Command, string? Icon, string? Tone, string? Hint, bool NeedsTarget);

/// <summary>A tabletop in the list of those on a map.</summary>
/// <param name="Yours">Whether the reader runs it or has a token on it.</param>
public sealed record TabletopEntry(string Id, string Name, int Level, bool Yours);

/// <summary>The tabletops on a map.</summary>
/// <param name="MayCreate">Whether the reader may start one there.</param>
public sealed record TabletopList(IReadOnlyList<TabletopEntry> Tabletops, bool MayCreate);

/// <summary>What a reader does. Which of these are needed depends on <paramref name="Verb"/>.</summary>
public sealed record TabletopAsk(string Verb, string? Token = null, int? X = null, int? Y = null, int? Dx = null, int? Dy = null,
	string? Value = null, string? Name = null);
