using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>
/// Rules a plugin written in C# adds to every tabletop. It registers its implementation as a singleton service; the Tabletop plugin
/// asks each, after the softcode of the map and of the packages in its slots. It implements what it needs of these: the rest
/// has nothing to say.
/// </summary>
public interface ITabletopRules
{
	/// <summary>
	/// Whether something may happen: null when it may, or the reason it may not, which whoever tried is told. The first refusal is
	/// the last word, and nobody asks when the storyteller does it.
	/// </summary>
	ValueTask<string?> CheckAsync(TabletopAct act, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);

	/// <summary>Something happened. It is over: nothing here can stop it.</summary>
	ValueTask HappenedAsync(TabletopAct act, CancellationToken cancellationToken) => ValueTask.CompletedTask;

	/// <summary>
	/// Answers a question of the game's rules, in the words softcode in <c>tabletop/system</c> answers it: null to leave it to the
	/// next.
	/// </summary>
	/// <param name="question">One of <see cref="TabletopQuestions"/>.</param>
	/// <param name="game">The tabletop.</param>
	/// <param name="token">The token it is about; null for a question about the tabletop.</param>
	/// <param name="detail">What else the question is about: the kind of land, for <see cref="TabletopQuestions.Cost"/>.</param>
	/// <param name="cancellationToken">Stops the question.</param>
	ValueTask<string?> AnswerAsync(string question, TabletopGame game, TabletopToken? token, string? detail, CancellationToken cancellationToken) =>
		ValueTask.FromResult<string?>(null);

	/// <summary>The buttons a player's chosen token has.</summary>
	ValueTask<IReadOnlyList<TabletopAction>> ActionsAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken) =>
		ValueTask.FromResult<IReadOnlyList<TabletopAction>>([]);
}

/// <summary>What a tabletop asks its rules.</summary>
public static class TabletopQuestions
{
	/// <summary>What a token may spend on moves in a turn, in squares: <c>6</c>.</summary>
	public const string Speed = "speed";

	/// <summary>How many squares a square of one kind of land counts as: <c>2</c>.</summary>
	public const string Cost = "cost";

	/// <summary>What a corner step on a square map costs: <c>one</c>, <c>alternate</c> (every second one costs two) or <c>none</c> (there are none).</summary>
	public const string Diagonal = "diagonal";

	/// <summary>A token's place in the turn order, rolled when turns begin: a number.</summary>
	public const string Order = "order";

	/// <summary>How many squares far a token sees.</summary>
	public const string Sight = "sight";

	/// <summary>A token's <c>bars</c>, <c>conditions</c>, <c>size</c> and <c>picture</c>, as a JSON object.</summary>
	public const string Token = "token";
}

/// <summary>Something someone does on a tabletop.</summary>
/// <param name="Verb">One of <see cref="TabletopVerbs"/>.</param>
/// <param name="Game">The tabletop, as it is before the act when it is checked, and after it when it happened.</param>
/// <param name="Token">The token that does it or that it is done to; null when it is about the tabletop.</param>
/// <param name="Actor">Who does it.</param>
/// <param name="Details">What else there is to say of it, as each verb has it.</param>
public sealed record TabletopAct(string Verb, TabletopGame Game, TabletopToken? Token, AnySharpObject Actor, IReadOnlyList<string> Details);

/// <summary>What can be done on a tabletop, and the details each has.</summary>
public static class TabletopVerbs
{
	/// <summary>A token walks: where it stands and where it goes, each as <c>x,y</c>, what the way costs, and the kind of land it ends on.</summary>
	public const string Move = "move";

	/// <summary>A token is added: its place.</summary>
	public const string Add = "add";

	/// <summary>A token leaves the tabletop.</summary>
	public const string Remove = "remove";

	/// <summary>A token opens or closes a door: <c>open</c> or <c>closed</c>, its place as <c>x,y</c>, and its side.</summary>
	public const string Door = "door";

	/// <summary>A token takes targets: their ids, with spaces between.</summary>
	public const string Target = "target";

	/// <summary>Turns begin: about no token.</summary>
	public const string Start = "start";

	/// <summary>A token's turn begins: the round. It only happens; nobody is asked.</summary>
	public const string Turn = "turn";

	/// <summary>A token ends its turn: the round.</summary>
	public const string EndTurn = "end-turn";

	/// <summary>Turns are over: about no token. It only happens; nobody is asked.</summary>
	public const string Stop = "stop";
}

/// <summary>A button of a chosen token.</summary>
/// <param name="Label">What it says.</param>
/// <param name="Command">
/// The command it types for the player. <c>&lt;token&gt;</c> and <c>&lt;targets&gt;</c> in it stand for the token's name and its targets' names.
/// </param>
public sealed record TabletopAction(string Label, string Command)
{
	/// <summary>The name of a map icon; null for none.</summary>
	public string? Icon { get; init; }

	/// <summary>The name of its colour; null for the portal's own choice.</summary>
	public string? Tone { get; init; }

	/// <summary>What it does, for whoever points at it.</summary>
	public string? Hint { get; init; }

	/// <summary>Whether it can be pressed only while the token has a target.</summary>
	public bool NeedsTarget { get; init; }
}
