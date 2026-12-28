using System.Text.Json;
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

	/// <summary>Puts a new token there.</summary>
	Add,

	/// <summary>Puts doors in walls, and changes what kind of door one is.</summary>
	Doors,
}

/// <summary>
/// The tabletop the reader plays at and the stage on show, as the overlay and its panel show them. It reads them from the server, and changes them
/// the way anyone does: with <c>+tabletop</c>, as the reader's character.
/// </summary>
public sealed class TabletopTable(IMapOverlayHost host)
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

	/// <summary>The chosen token's id.</summary>
	public string? Chosen { get; private set; }

	/// <summary>Why the server did not run the last command; null when it did.</summary>
	public string? Refusal { get; private set; }

	/// <summary>What the last command answered.</summary>
	public IReadOnlyList<string> Said { get; private set; } = [];

	/// <summary>Whether the server can't be reached.</summary>
	public bool Lost { get; private set; }

	public TabletopTool Tool { get; set; }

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
			(Game, View, Chosen, Choice, Tool) = (null, null, null, null, TabletopTool.None);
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
			(View, Chosen, Choice, Tool) = (null, null, null, TabletopTool.None);
			return;
		}
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(game)}/stages/{Uri.EscapeDataString(stage)}");
		if (turn != _asked || Unread(answer)) return;
		var before = View?.Id;
		View = answer.Succeeded ? Read<StageView>(answer.Body) : null;
		if (View?.Id != before) Tool = TabletopTool.None;
		if (View is not { Runs: true } && Tool is (TabletopTool.Doors or TabletopTool.Add)) Tool = TabletopTool.None;
		if (Chosen is not null && ChosenToken is null) (Chosen, Choice) = (null, null);
		if (Chosen is not null) await ChoiceAsync();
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
	public Task DoAsync(string act, Func<Task>? read = null) => RunAsync("+tabletop/quiet/" + act, read);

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

	/// <summary>Chooses a token, or none.</summary>
	public async Task ChooseAsync(string? token)
	{
		(Chosen, Choice, Refusal, Said) = (token, null, null, []);
		if (Tool != TabletopTool.Doors) Tool = TabletopTool.None;
		if (token is not null) await ChoiceAsync();
	}

	private async Task ChoiceAsync()
	{
		var turn = ++_choices;
		if (View is not { } view || view.Id.Split('/') is not [var game, var stage] || ChosenToken is not { Yours: true } token)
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
