using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Play;

namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>What a press on the map does next, when it does something else than choose a token or a square to walk to.</summary>
public enum TabletopTool
{
	None,

	/// <summary>Points at the square.</summary>
	Ping,

	/// <summary>Measures from one square to another.</summary>
	Measure,

	/// <summary>Puts a new token on every square that is pressed.</summary>
	Add,

	/// <summary>Puts doors in walls, and changes what kind of door one is.</summary>
	Doors,
}

/// <summary>What a menu is about.</summary>
public enum TabletopMenuOf
{
	Token,
	Door,
	Ground,
}

/// <summary>An open menu.</summary>
/// <param name="Key">Which of the menus that were opened it is.</param>
/// <param name="Id">The token, or the place and the side of the door, <c>4,7,e</c>; null for the ground.</param>
/// <param name="X">The square it was asked for on.</param>
/// <param name="Wall">The wall right beside the pointer, which a door can be put in; null for none.</param>
/// <param name="Left">Where the pointer was, in the window.</param>
/// <param name="Sub">The menu that is open beside it; null for none.</param>
public sealed record TabletopMenu(int Key, TabletopMenuOf Of, string? Id, int X, int Y, WallView? Wall, double Left, double Top, string? Sub = null);

/// <summary>
/// The tabletop the reader plays at and the stage on show, as the overlay and its panel show them. It reads them from the server, and changes them
/// the way anyone does: with <c>+tabletop</c>, as the reader's character.
/// </summary>
public sealed partial class TabletopTable(IMapOverlayHost host)
{
	private const string Address = "api/tabletops";
	private int _asked;
	private int _choices;

	/// <summary>The stage of the link the page was opened with; null when it shows the reader's own.</summary>
	private string? _link;

	/// <summary>The tabletops the reader may look at; null until the server has said.</summary>
	public TabletopList? List { get; private set; }

	/// <summary>The tabletop the reader plays at, or the one of the stage they look at; null for none.</summary>
	public TabletopGameView? Game { get; private set; }

	/// <summary>The stage on show; null when the reader is on none.</summary>
	public StageView? View { get; private set; }

	/// <summary>What the chosen token can do; null when none is chosen, or the server has not said.</summary>
	public ChoiceView? Choice { get; private set; }

	/// <summary>The ids of the chosen tokens, the one chosen first in front.</summary>
	public IReadOnlyList<string> Picked { get; private set; } = [];

	/// <summary>Whether the token was chosen for the reader when they opened the stage, not by them. Its card then waits until there is something to do with it.</summary>
	public bool Handed { get; private set; }

	/// <summary>The chosen token's id; null while none or several are chosen.</summary>
	public string? Chosen => Picked is [var only] ? only : null;

	/// <summary>The chosen tokens.</summary>
	public IReadOnlyList<TokenView> PickedTokens => [.. Picked.Select(Token).OfType<TokenView>()];

	/// <summary>The token whose picture and ring are being set; null for none.</summary>
	public string? Dressed { get; set; }

	public TabletopMenu? Menu { get; set; }

	/// <summary>The objid of the person whose view the storyteller has on show; null for their own.</summary>
	public string? As { get; private set; }

	/// <summary>The last command the page ran, as someone would type it in the game; null before the first.</summary>
	public string? Typed { get; private set; }

	/// <summary>Where a measurement begins; null before the first square is pressed.</summary>
	public (int X, int Y)? MeasuredFrom { get; set; }

	/// <summary>Why the server did not run the last command; null when it did.</summary>
	public string? Refusal { get; private set; }

	/// <summary>What the last command answered.</summary>
	public IReadOnlyList<string> Said { get; private set; } = [];

	/// <summary>Whether the server can't be reached.</summary>
	public bool Lost { get; private set; }

	public TabletopTool Tool { get; private set; }

	/// <summary>Takes a tool, or lays it down when it is in use already.</summary>
	public void Take(TabletopTool tool) => (Tool, MeasuredFrom) = (Tool == tool ? TabletopTool.None : tool, null);

	/// <summary>Whether the reader is a storyteller of the tabletop, whoever's view is on show.</summary>
	public bool Runs => Game?.Runs == true;

	/// <summary>The token to put down with <see cref="TabletopTool.Add"/>.</summary>
	public string NewName { get; set; } = "";

	public bool NewHidden { get; set; }

	public TokenView? ChosenToken => Token(Chosen);

	public TokenView? Token(string? id) => View?.Tokens.FirstOrDefault(token => token.Id == id);

	/// <summary>Whether the page shows another stage than the one the reader is on.</summary>
	public bool Looking => _link is not null;

	/// <summary>Whether the map on show is the stage's.</summary>
	public bool OnMap => View is { } view && Page(view.Map) == Page(host.State.Map.Map.Id);

	/// <summary>The page of a map, from its dbref or objid.</summary>
	public static string Page(string map) => "map/" + map.TrimStart('#').Split(':')[0];

	/// <summary>Whether what is on show is the stage: its map, its level and its reality.</summary>
	public bool OnShow => OnMap && View!.Level == host.State.Level && Reality == host.State.Map.Reality;

	/// <summary>The reality of its map that the stage is drawn in: its own or, for one on the ordinary land, the map's first. Null on a map without realities.</summary>
	private string? Reality => host.State.Map.Realities is { Count: > 0 } realities
		? realities.FirstOrDefault(reality => reality.Layer == View?.Reality)?.Layer ?? realities[0].Layer
		: null;

	/// <summary>Brings the level and the reality of the stage to the front, when its map is open.</summary>
	public async Task ShowAsync()
	{
		if (!OnMap || OnShow) return;
		var (level, reality) = (View!.Level, Reality);
		// The reality first: the level may be one that only it has. The page then draws the overlay anew.
		if (reality is not null && reality != host.State.Map.Reality) await host.ChooseRealityAsync(reality);
		await host.ChooseLevelAsync(level);
	}

	public event Action? Changed;

	public void Tell() => Changed?.Invoke();

	/// <summary>Reads everything, and shows the stage of a link or, without one, the reader's own.</summary>
	/// <param name="link">The address of a stage, <c>5/2</c>, that the page was opened to look at.</param>
	public async Task OpenAsync(string? link)
	{
		_link = link;
		await ReadAsync();
		// Whoever opens a link to their own stage is on it, and goes where they are brought from there.
		if (_link is not null && _link == Game?.Stage) _link = null;
	}

	/// <summary>Reads everything again.</summary>
	public async Task ReadAsync()
	{
		var answer = await host.SendAsync("GET", $"{Address}?map={Uri.EscapeDataString(host.State.Map.Map.Id)}");
		Lost = answer.Status == 0;
		if (!answer.Succeeded) return;
		List = Read<TabletopList>(answer.Body);
		await ReadGameAsync();
	}

	/// <summary>Reads the tabletop and the stage on show again.</summary>
	public async Task ReadGameAsync()
	{
		if ((_link?.Split('/')[0] ?? List?.Playing) is not { } id)
		{
			(Game, View, Picked, Choice, Tool, As) = (null, null, [], null, TabletopTool.None, null);
			return;
		}
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(id)}");
		if (Unread(answer)) return;
		Game = answer.Succeeded ? Read<TabletopGameView>(answer.Body) : null;
		if (_link is not null && Game?.Stages.Any(stage => stage.Id == _link) != true)
		{
			// The stage of the link is gone, or was closed.
			_link = null;
			await ReadGameAsync();
			return;
		}
		await ReadStageAsync();
	}

	/// <summary>Reads the stage on show again.</summary>
	public async Task ReadStageAsync()
	{
		var turn = ++_asked;
		if ((_link ?? Game?.Stage)?.Split('/') is not [var game, var stage])
		{
			(View, Picked, Choice, Tool) = (null, [], null, TabletopTool.None);
			return;
		}
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(game)}/stages/{Uri.EscapeDataString(stage)}{(As is null ? null : "?as=" + Uri.EscapeDataString(As))}");
		if (turn != _asked) return;
		if (As is not null && answer.Status == 404)
		{
			// They may not open this stage, or not any more.
			As = null;
			await ReadStageAsync();
			return;
		}
		if (turn != _asked || Unread(answer)) return;
		var before = View;
		View = answer.Succeeded ? Read<StageView>(answer.Body) : null;
		if (View?.Id != before?.Id) (Tool, MeasuredFrom, Menu, Dressed) = (TabletopTool.None, null, null, null);
		if (View is not { Runs: true } && Tool is (TabletopTool.Doors or TabletopTool.Add)) Tool = TabletopTool.None;
		Picked = [.. Picked.Where(id => Token(id) is not null)];
		if (Token(Dressed) is null) Dressed = null;
		// Whoever plays one token here has it in hand.
		if (Picked.Count == 0 && View is { Runs: false } && As is null && View.Id != before?.Id && View.Tokens.Where(token => token.Yours).ToList() is [var only]) (Picked, Handed) = ([only.Id], true);
		await ChoiceAsync();
		if (before is not null && View?.Id == before.Id && View.Tokens.Select(token => (token.Id, Bar: token.Bars.FirstOrDefault(bar => Was(before, token.Id, bar.Name) is { } was && was != bar.Value))).Where(token => token.Bar is not null)
			.Select(token => (token.Id, token.Bar!.Tone)).ToList() is { Count: > 0 } changed) BarsChanged?.Invoke(changed);
	}

	/// <summary>Bars of tokens went up or down: which tokens, and the tone of the bar.</summary>
	public event Action<IReadOnlyList<(string Token, string? Tone)>>? BarsChanged;

	private static double? Was(StageView before, string token, string bar) => before.Tokens.FirstOrDefault(was => was.Id == token)?.Bars.FirstOrDefault(was => Same(was.Name, bar))?.Value;

	/// <summary>Shows the stage as someone else sees it, or as the storyteller does for null.</summary>
	public Task SeeAsAsync(string? person)
	{
		(As, Picked, Choice, Menu, Dressed) = (person, [], null, null, null);
		if (person is not null && Game?.People.FirstOrDefault(each => each.Id == person) is { } seen) Typed = $"+tabletop/as {seen.Name}";
		return ReadStageAsync();
	}

	private bool Unread(MapOverlayAnswer answer) => Lost = answer.Status == 0;

	/// <summary>Shows the reader's own stage from now on, not the one of a link.</summary>
	public Task FollowAsync()
	{
		_link = null;
		return ReadAsync();
	}

	/// <summary>Runs <c>+tabletop</c> as the reader's character, and shows the stage as it is afterwards.</summary>
	/// <param name="act">The switch and what it is given, <c>move 5/2/7=4,5</c>.</param>
	/// <param name="read">What reads again whatever it changes; null for the stage alone.</param>
	public Task DoAsync(string act, Func<Task>? read = null)
	{
		Typed = "+tabletop/" + PeopleIds().Replace(StageId().Replace(Names(act), found => Stage(found.Value)?.Name ?? found.Value), found => Person(found.Value)?.Name ?? found.Value);
		return RunAsync("+tabletop/quiet/" + act, read);
	}

	private StageEntry? Stage(string id) => Game?.Stages.FirstOrDefault(stage => stage.Id == id);

	private PersonView? Person(string id) => Game?.People.FirstOrDefault(person => person.Id == id);

	/// <summary>The stage that an act is about as a whole: <c>5/2</c> in <c>call 5/2=...</c>.</summary>
	[GeneratedRegex(@"(?<=^\S+ )\d+/\d+(?=$|=)")]
	private static partial Regex StageId();

	[GeneratedRegex(@"#\d+:\d+")]
	private static partial Regex PeopleIds();

	/// <summary>An act with the names of what it is about in place of their addresses, as someone on the stage would type it.</summary>
	private string Names(string act)
	{
		if (View is not { } view || act.IndexOf(view.Id + "/", StringComparison.Ordinal) is < 0 and var at) return View is { } on && !Looking && act.EndsWith(" " + on.Id, StringComparison.Ordinal) ? act[..^(on.Id.Length + 1)] : act;
		var place = Looking ? view.Name + "/" : "";
		// What is put on a square, a door or a pointed finger, names no token.
		if (act.StartsWith("add", StringComparison.Ordinal) || act.StartsWith("ping", StringComparison.Ordinal) || act.StartsWith("door", StringComparison.Ordinal)) return act.Replace(view.Id + "/", place);
		return TokenIds().Replace(act, found => found.Groups["stage"].Value != view.Id ? found.Value
			: place + string.Join(',', found.Groups["ids"].Value.Split(',').Select(id => Token(id)?.Name ?? id)));
	}

	[GeneratedRegex(@"(?<stage>\d+/\d+)/(?<ids>\d+(,\d+)*)")]
	private static partial Regex TokenIds();

	/// <summary>The address of tokens on the stage on show, <c>5/2/7,8</c>.</summary>
	private string Of(IEnumerable<string> tokens) => $"{View!.Id}/{string.Join(',', tokens)}";

	/// <summary>Moves tokens: the first goes to the square, and the others keep their places beside it.</summary>
	public Task MoveAsync(IReadOnlyList<string> tokens, int x, int y) => DoAsync($"move {Of(tokens)}={x},{y}");

	/// <summary>Changes a bar of tokens by an amount.</summary>
	public Task BarAsync(IReadOnlyList<string> tokens, string bar, double change)
	{
		var by = (change > 0 ? "+" : "") + TabletopShapes.Text(change);
		return EachAsync(tokens, token => token.Bars.FirstOrDefault(each => Same(each.Name, bar))?.Command?.Replace("<change>", by), some => $"bar {Of(some)}/{bar}={by}");
	}

	/// <summary>Gives tokens a bar as it is offered.</summary>
	public Task GiveBarAsync(IReadOnlyList<string> tokens, BarView bar) => DoAsync($"bar {Of(tokens)}/{bar.Name}={TabletopShapes.Text(bar.Value)}/{TabletopShapes.Text(bar.Max)}");

	public Task DropBarAsync(IReadOnlyList<string> tokens, string bar) => DoAsync($"bar {Of(tokens)}/{bar}=");

	public Task ConditionAsync(IReadOnlyList<string> tokens, string condition, bool has) => EachAsync(tokens,
		token => (token.Conditions.FirstOrDefault(each => Same(each.Name, condition)) ?? View!.Conditions.FirstOrDefault(each => Same(each.Name, condition)))?.Command?.Replace("<state>", has ? "1" : "0"),
		some => $"condition {Of(some)}/{condition}{(has ? null : "=off")}");

	public static bool Same(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

	/// <summary>Changes tokens with the command the rules have for it, token by token, and those they have none for with <c>+tabletop</c>, all at once.</summary>
	private async Task EachAsync(IReadOnlyList<string> tokens, Func<TokenView, string?> command, Func<IReadOnlyList<string>, string> own)
	{
		var each = tokens.Select(Token).OfType<TokenView>().Select(token => (token.Id, Command: command(token) is { } theirs ? Filled(theirs, token) : null)).ToList();
		foreach (var (_, theirs) in each)
		{
			if (theirs is null) continue;
			Typed = theirs;
			await RunAsync(theirs);
			if (Refusal is not null) return;
		}
		if (each.Where(token => token.Command is null).Select(token => token.Id).ToList() is { Count: > 0 } rest) await DoAsync(own(rest));
	}

	/// <summary>A command of the rules, for one token. What it stands for is filled in at once, so a name that holds one is left as it is.</summary>
	private string Filled(string command, TokenView token) => Placeholder().Replace(command, found => found.Value switch
	{
		"<token>" => TabletopNames.Typed(token.Name),
		"<stage>" => View!.Id,
		_ => $"{View!.Id}/{token.Id}",
	});

	[GeneratedRegex("<token>|<stage>|<address>")]
	private static partial Regex Placeholder();

	/// <summary>Sets something of tokens; an empty value takes it away again.</summary>
	public Task SetAsync(IReadOnlyList<string> tokens, string setting, string value) => DoAsync($"set {Of(tokens)}/{setting}={value}");

	public Task RemoveAsync(IReadOnlyList<string> tokens) => DoAsync($"remove {Of(tokens)}");

	public Task UndoAsync() => DoAsync($"undo {View!.Id}");

	/// <summary>Has a token aim at another, or no longer.</summary>
	public Task AimAsync(TokenView token, string other)
	{
		// Its card opens, with what it can do to a target.
		Handed = false;
		return DoAsync($"target {Of([token.Id])}="
			+ string.Join(',', (token.Targets.Contains(other) ? token.Targets.Where(each => each != other) : token.Targets.Append(other)).Select(each => $"{View!.Id}/{each}")));
	}

	public Task PingAsync(int x, int y) => DoAsync($"ping {View!.Id}/{x},{y}");

	/// <summary>Puts a new token on a square, with the name and the hiding that were last chosen.</summary>
	public Task AddAsync(int x, int y) => DoAsync($"add{(NewHidden ? "/hidden" : null)} {View!.Id}/{NewName.Trim()}={x},{y}");

	/// <summary>Opens a door that is shut, and shuts one that is open: with the chosen token or a player's nearest one, or as the storyteller.</summary>
	public Task SwingAsync(DoorView door)
	{
		var by = ChosenToken is { Yours: true } chosen ? chosen : View!.Runs ? null
			: View.Tokens.Where(token => token.Yours).MinBy(token => Math.Abs(token.X - door.X) + Math.Abs(token.Y - door.Y));
		var open = door.State == "open";
		return by is null ? DoorAsync(door, open ? "closed" : "open") : DoAsync($"{(open ? "close" : "open")} {Of([by.Id])}={door.X},{door.Y},{door.Side}");
	}

	/// <summary>Makes a door another kind of door, or takes it away with <c>none</c>.</summary>
	public Task DoorAsync(DoorView door, string state) => DoAsync($"door {View!.Id}/{door.X},{door.Y},{door.Side}={state}");

	public Task DoorAsync(WallView wall) => DoAsync($"door {View!.Id}/{wall.X},{wall.Y},{wall.Side}=closed");

	/// <summary>The bars that every one of these tokens has and that can be changed here, as the first of them has them.</summary>
	public static IReadOnlyList<BarView> Bars(IReadOnlyList<TokenView> tokens) => tokens.Count == 0 ? []
		: [.. tokens[0].Bars.Where(bar => tokens.All(token => token.Bars.Any(each => each.Changes && Same(each.Name, bar.Name))))];

	/// <summary>The names new tokens are offered: what stands on the stage, without its numbers, each once.</summary>
	public IReadOnlyList<string> Kinds => [.. (View?.Tokens ?? []).Where(token => token.Character is null).Select(token => Number().Replace(token.Name, "")).Distinct(StringComparer.OrdinalIgnoreCase).Take(6)];

	[GeneratedRegex(@"\s+\d+$")]
	private static partial Regex Number();

	/// <summary>Runs a command as the reader's character, and shows the stage as it is afterwards.</summary>
	public async Task RunAsync(string command, Func<Task>? read = null)
	{
		(Refusal, Said) = (null, []);
		var answer = await host.SendAsync("POST", "api/commands", JsonSerializer.Serialize(new PortalCommandRequest(command.ReplaceLineEndings(" ")), PlayPackage.ReadOptions));
		if (answer.Succeeded) Said = Read<PortalCommandResponse>(answer.Body)?.Output ?? [];
		else if (answer.Status != 0) Refusal = answer.Body is { Length: > 0 } body ? Reason(body) : answer.Status.ToString();
		await (read ?? ReadStageAsync)();
	}

	/// <summary>A refusal is text, or text as JSON, as the server's settings have it.</summary>
	private static string Reason(string body)
	{
		if (!body.StartsWith('"')) return body;
		using var document = JsonDocument.Parse(body);
		return document.RootElement.GetString() ?? body;
	}

	/// <summary>Chooses tokens, or none.</summary>
	public async Task ChooseAsync(params IReadOnlyList<string> tokens)
	{
		(Picked, Handed, Choice, Refusal, Said) = (tokens, false, null, null, []);
		if (Dressed is not null && !tokens.Contains(Dressed)) Dressed = null;
		await ChoiceAsync();
	}

	/// <summary>Chooses one more token, or one fewer.</summary>
	public Task ToggleAsync(string token) => ChooseAsync([.. Picked.Contains(token) ? Picked.Where(each => each != token) : Picked.Append(token)]);

	private async Task ChoiceAsync()
	{
		var turn = ++_choices;
		if (View is not { } view || view.Id.Split('/') is not [var game, var stage] || ChosenToken is not { Yours: true } token || As is not null)
		{
			Choice = null;
			return;
		}
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(game)}/stages/{Uri.EscapeDataString(stage)}/tokens/{Uri.EscapeDataString(token.Id)}");
		if (turn == _choices && Chosen == token.Id) Choice = answer.Succeeded ? Read<ChoiceView>(answer.Body) : null;
	}

	/// <summary>The squares on the way to one the chosen token can reach, its own first, and what the walk costs; null when it can't get there.</summary>
	public (IReadOnlyList<(int X, int Y)> Squares, double Cost)? Way(int x, int y)
	{
		if (Choice?.Reach is not { Count: > 0 } reach) return null;
		var at = reach.ToList().FindIndex(step => step[0] == x && step[1] == y);
		if (at < 0) return null;
		var cost = reach[at][2] / 100.0;
		var way = new List<(int, int)> { (x, y) };
		while (at != 0 && way.Count <= reach.Count)
		{
			at = reach[at][3];
			way.Add((reach[at][0], reach[at][1]));
		}
		way.Reverse();
		return (way, cost);
	}

	public static T? Read<T>(string json) where T : class
	{
		try
		{
			return JsonSerializer.Deserialize<T>(json, PlayPackage.ReadOptions);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
