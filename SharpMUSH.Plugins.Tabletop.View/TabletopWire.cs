namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>The names of tokens, as a command the page types can hold them.</summary>
public static class TabletopNames
{
	/// <summary>
	/// What a token's name can't hold. A button types the names of its token and targets into a command as the player who presses it,
	/// and someone else gave the token its name: none of these may run as softcode there, or end one part of the command.
	/// </summary>
	public const string Without = @"[]{}()%\;$,=/";

	public static string Typed(string name) => string.Concat(name.Where(letter => !Without.Contains(letter) && !char.IsControl(letter)));
}

/// <summary>The tabletops a reader may look at. Names are camel case on the wire.</summary>
/// <param name="Tabletops">The tabletops, the newest first.</param>
/// <param name="Playing">The number of the one the reader plays at; null for none.</param>
/// <param name="MayUse">Whether the reader may set up the map that was asked about as a stage.</param>
/// <param name="MayUpload">Whether the reader may add pictures to the game's image library.</param>
public sealed record TabletopList(IReadOnlyList<TabletopEntry> Tabletops, string? Playing, bool MayUse, bool MayUpload = false);

/// <summary>A picture for tokens, on its way to the game's image library.</summary>
/// <param name="Name">What the file is called.</param>
/// <param name="Data">The file, in base 64.</param>
public sealed record PictureUpload(string Name, string Data);

/// <param name="Address">Where the picture is now, as <c>+tabletop/set &lt;token&gt;/picture</c> takes it.</param>
public sealed record PictureView(string Address);

/// <param name="Id">Its number.</param>
/// <param name="Runs">Whether the reader is a storyteller of it.</param>
public sealed record TabletopEntry(string Id, string Name, bool Runs);

/// <summary>A tabletop as one reader may see it: its people, and the stages they may open.</summary>
/// <param name="Stage">The address of the stage the reader is on, <c>5/2</c>; null for none.</param>
public sealed record TabletopGameView(string Id, string Name, bool Runs, string? Stage, IReadOnlyList<PersonView> People, IReadOnlyList<StageEntry> Stages);

/// <param name="Id">Their objid.</param>
/// <param name="Part"><c>storyteller</c>, <c>player</c>, <c>watcher</c>, or <c>none</c> for someone who only looks on.</param>
/// <param name="Stage">The address of the stage they are on; null for none, and for one the reader may not open.</param>
/// <param name="You">Whether that is the reader.</param>
public sealed record PersonView(string Id, string Name, string Part, string? Stage, string? Picture, bool You);

/// <summary>A stage in the bar of those that may be opened.</summary>
/// <param name="Id">Its full address, <c>5/2</c>.</param>
/// <param name="Map">The objid of its map.</param>
/// <param name="Reality">The reality whose land it is played on; null for the ordinary land.</param>
/// <param name="Round">The round, or 0 while nobody takes turns.</param>
public sealed record StageEntry(string Id, string Name, string Map, int Level, string? Reality, string Storyteller, int Round);

/// <summary>A stage as one reader may see it.</summary>
/// <param name="Id">Its full address, <c>5/2</c>.</param>
/// <param name="Runs">Whether the reader is a storyteller of the tabletop, and so sees and may do everything.</param>
/// <param name="Storyteller">Who runs it.</param>
/// <param name="People">The names of those who are on it.</param>
/// <param name="Turn">The token whose turn it is; null when nobody takes turns, or the reader can't see whose it is.</param>
/// <param name="Space">The space the map's places are in.</param>
/// <param name="Diagonal">How corner steps are counted: <c>one</c>, <c>alternate</c> or <c>none</c>.</param>
/// <param name="Order">The ids of the tokens that take turns and that the reader sees, the first to move first.</param>
/// <param name="Seen">The squares the reader's tokens see, as runs of a row: <c>[row, first, last]</c>. Null when nothing is kept from them.</param>
/// <param name="Walls">The walls near the tokens, where the storyteller can put a door.</param>
/// <param name="Problems">What went wrong with the rules lately, for the storyteller.</param>
/// <param name="Bars">The bars the reader is offered for the tokens that are theirs, as a token gets them; empty when none are.</param>
/// <param name="Conditions">The conditions the reader is offered for the tokens that are theirs; empty when none are.</param>
/// <param name="Undo">Whether the reader has done something here, as a storyteller, that can be taken back.</param>
public sealed record StageView(string Id, string Name, string Map, int Level, string? Reality, bool Runs, string Storyteller, IReadOnlyList<string> People, int Round, string? Turn,
	string Space, string Diagonal, bool Sight, bool Open, IReadOnlyList<TokenView> Tokens, IReadOnlyList<string> Order, IReadOnlyList<DoorView> Doors,
	IReadOnlyList<int[]>? Seen, IReadOnlyList<WallView> Walls, IReadOnlyList<string> Problems, IReadOnlyList<BarView> Bars, IReadOnlyList<ConditionView> Conditions, bool Undo);

/// <param name="Id">Its number, which no other token of the tabletop has.</param>
/// <param name="Yours">Whether the reader moves it.</param>
/// <param name="Picture">Its own picture, else its character's portrait; null when it shows its first letters.</param>
/// <param name="Cutout">Whether its picture stands out over the top of its ring.</param>
/// <param name="Scale">How large the picture is in the ring, in percent.</param>
/// <param name="Character">The objid of the character it stands for, for a storyteller; null for everyone else, and for one the storytellers play.</param>
/// <param name="Left">What it may still spend on moves this turn; null when nobody takes turns.</param>
public sealed record TokenView(string Id, string Name, int X, int Y, int Size, bool Yours, bool Hidden, string? Picture, bool Cutout, int Scale, string? Character,
	string? Tone, double? Left, IReadOnlyList<BarView> Bars, IReadOnlyList<ConditionView> Conditions, IReadOnlyList<string> Targets);

/// <param name="Own">Whether it was given to the token here, and is changed here; the others come from the rules.</param>
/// <param name="Steps">The amounts one press changes it by, the smallest first.</param>
/// <param name="Command">The command that changes it by <c>&lt;change&gt;</c>; null for the tabletop's own.</param>
public sealed record BarView(string Name, double Value, double Max, string? Tone, bool Own, IReadOnlyList<double> Steps, string? Command = null)
{
	/// <summary>Whether it can be changed here.</summary>
	public bool Changes => Own || Command is not null;
}

/// <param name="Own"><inheritdoc cref="BarView" path="/param[@name='Own']"/></param>
/// <param name="Hint">What it means.</param>
/// <param name="Command">The command that gives it, for a <c>&lt;state&gt;</c> of 1, or takes it away; null for the tabletop's own.</param>
public sealed record ConditionView(string Name, string? Icon, string? Tone, bool Own, string? Hint = null, string? Command = null)
{
	/// <inheritdoc cref="BarView.Changes"/>
	public bool Changes => Own || Command is not null;
}

/// <summary>A door on the side of the place at x, y that the step dx, dy goes through.</summary>
/// <param name="Side">The step's letters, <c>n</c>, as commands take them.</param>
/// <param name="State"><c>closed</c>, <c>open</c>, <c>locked</c> or <c>secret</c>.</param>
/// <param name="Map">Whether the map has a locked way there, so the door can't be taken away.</param>
public sealed record DoorView(int X, int Y, int Dx, int Dy, string Side, string State, bool Map);

/// <param name="Side">The letters of the step that the wall is in the way of.</param>
public sealed record WallView(int X, int Y, int Dx, int Dy, string Side);

/// <summary>What a chosen token can do.</summary>
/// <param name="Reach">
/// The squares it can walk to: <c>[x, y, cost × 100, index of the square before it]</c>, the first of them its own.
/// </param>
/// <param name="Others">How far away the other tokens are, and whether it sees them.</param>
public sealed record ChoiceView(string Token, IReadOnlyList<int[]> Reach, IReadOnlyList<OtherView> Others, IReadOnlyList<ActionView> Actions);

public sealed record OtherView(string Id, double Distance, bool Seen);

public sealed record ActionView(string Label, string Command, string? Icon, string? Tone, string? Hint, bool NeedsTarget);
