using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>
/// Rules a plugin written in C# adds to every tabletop. It registers its implementation as a singleton service; the Tabletop plugin
/// asks each, after the softcode of the map, of the tabletop's house rules and of the packages in its slots. It implements what it needs of
/// these: the rest has nothing to say.
/// </summary>
public interface ITabletopRules
{
	/// <summary>
	/// Whether something may happen: null when it may, or the reason it may not, which whoever tried is told. The first refusal is the
	/// last word. The rules are asked of <see cref="TabletopVerbs.Move"/> and <see cref="TabletopVerbs.Door"/> when a token walks or uses a
	/// door, and of <see cref="TabletopVerbs.Target"/> and <see cref="TabletopVerbs.EndTurn"/> unless a storyteller does it.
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
	/// <param name="stage">The stage.</param>
	/// <param name="token">The token it is about; null for a question about the stage.</param>
	/// <param name="detail">What else the question is about: the kind of land, for <see cref="TabletopQuestions.Cost"/>.</param>
	/// <param name="cancellationToken">Stops the question.</param>
	ValueTask<string?> AnswerAsync(string question, TabletopGame game, TabletopStage stage, TabletopToken? token, string? detail, CancellationToken cancellationToken) =>
		ValueTask.FromResult<string?>(null);

	/// <summary>The buttons a player's chosen token has.</summary>
	ValueTask<IReadOnlyList<TabletopAction>> ActionsAsync(TabletopStage stage, TabletopToken token, CancellationToken cancellationToken) =>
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

	/// <summary>A token's <c>bars</c>, <c>conditions</c>, <c>size</c>, <c>picture</c>, <c>cutout</c> and <c>scale</c>, as a JSON object.</summary>
	public const string Token = "token";

	/// <summary>
	/// The conditions tokens are offered: names with <c>|</c> between them, or a JSON list of objects with <c>name</c>, <c>icon</c>,
	/// <c>tone</c>, <c>hint</c> and <c>command</c>. Packages add to them in the slot <c>tabletop/conditions</c>.
	/// </summary>
	public const string Conditions = "conditions";

	/// <summary>
	/// The bars tokens are offered: a JSON list of objects with <c>name</c>, <c>max</c>, <c>value</c>, <c>tone</c>, <c>steps</c>,
	/// <c>command</c>, and <c>new</c>, 1 for one that every new token gets. Packages add to them in the slot <c>tabletop/bars</c>.
	/// </summary>
	public const string Bars = "bars";
}

/// <summary>Something someone does on a tabletop.</summary>
/// <param name="Verb">One of <see cref="TabletopVerbs"/>: <c>%&lt;act&gt;</c> in softcode.</param>
/// <param name="Game">The tabletop, as it is before the act when it is checked, and after it when it happened.</param>
/// <param name="Stage">The stage it happens on; null when it is about the whole tabletop.</param>
/// <param name="Token">The token that does it or that it is done to; null when it is about no token.</param>
/// <param name="Actor">Who does it: <c>%&lt;who&gt;</c>.</param>
/// <param name="Details">What else there is to say of it, by the names each verb has for it: <c>%&lt;to&gt;</c>.</param>
public sealed record TabletopAct(string Verb, TabletopGame Game, TabletopStage? Stage, TabletopToken? Token, AnySharpObject Actor, IReadOnlyList<TabletopDetail> Details)
{
	/// <summary>The detail with that name; empty when the act has none.</summary>
	public string this[string name] => Details.FirstOrDefault(detail => detail.Name == name).Value ?? "";
}

/// <summary>One thing there is to say of an act.</summary>
/// <param name="Name">Its name: <c>cost</c>.</param>
/// <param name="Value">What it is: <c>3</c>.</param>
public readonly record struct TabletopDetail(string Name, string Value);

/// <summary>What can be done on a tabletop, and the details each has. A square is written as <c>x,y</c>.</summary>
public static class TabletopVerbs
{
	/// <summary>A token walks: <c>from</c> and <c>to</c>, the squares; <c>cost</c>, what the way costs; and <c>land</c>, the kind it ends on.</summary>
	public const string Move = "move";

	/// <summary>A token is put somewhere, whatever the rules say: <c>from</c> and <c>to</c>, the squares, and <c>left</c>, the address of the stage it came from when that is another. It only happens.</summary>
	public const string Place = "place";

	/// <summary>A token is added: <c>to</c>, its square. It only happens.</summary>
	public const string Add = "add";

	/// <summary>A token is taken away. It only happens.</summary>
	public const string Remove = "remove";

	/// <summary>A token opens or closes a door: <c>state</c>, <c>open</c> or <c>closed</c>; <c>at</c>, its square; and <c>side</c>, the letters of the side.</summary>
	public const string Door = "door";

	/// <summary>A token takes targets: <c>targets</c>, their full addresses with spaces between.</summary>
	public const string Target = "target";

	/// <summary>Turns begin: about no token. It only happens.</summary>
	public const string Start = "start";

	/// <summary>A token's turn begins: <c>round</c>. It only happens.</summary>
	public const string Turn = "turn";

	/// <summary>A token's turn ends: <c>round</c>.</summary>
	public const string EndTurn = "end-turn";

	/// <summary>Turns are over: about no token. It only happens.</summary>
	public const string Stop = "stop";

	/// <summary>
	/// Someone's part in the tabletop changes: <c>person</c>, their objid, and <c>part</c>, <c>storyteller</c>, <c>player</c>, <c>watcher</c> or
	/// <c>none</c>. About a stage, someone may open it from now on, <c>member</c>, or no longer, <c>none</c>. It only happens.
	/// </summary>
	public const string Member = "member";
}

/// <summary>A button of a chosen token.</summary>
/// <param name="Label">What it says.</param>
/// <param name="Command">
/// The command it types for the player. In it, <c>&lt;token&gt;</c> stands for the token's name, <c>&lt;targets&gt;</c> for its targets' names,
/// <c>&lt;address&gt;</c> for the full address of the token, and <c>&lt;stage&gt;</c> for that of its stage.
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
