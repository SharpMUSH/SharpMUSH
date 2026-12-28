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

/// <summary>The open tabletop as the overlay and its panel show it: what the server said last, the chosen token, and what to ask next.</summary>
public sealed class TabletopTable(IMapOverlayHost host)
{
	private const string Address = "api/tabletop";
	private int _asked;
	private int _choices;

	/// <summary>The tabletop that is open, or is being opened.</summary>
	private string? _open;

	/// <summary>The tabletops on the map; null until the server has said.</summary>
	public TabletopList? List { get; private set; }

	/// <summary>The one that is open; null when the map has none for this reader.</summary>
	public TabletopView? View { get; private set; }

	/// <summary>What the chosen token can do; null when none is chosen, or the server has not said.</summary>
	public ChoiceView? Choice { get; private set; }

	/// <summary>The chosen token's id.</summary>
	public string? Chosen { get; private set; }

	/// <summary>Why the last thing asked for was refused; null when it wasn't.</summary>
	public string? Refusal { get; set; }

	/// <summary>What the last action said.</summary>
	public IReadOnlyList<string> Said { get; private set; } = [];

	/// <summary>Whether the server can't be reached.</summary>
	public bool Lost { get; private set; }

	public TabletopTool Tool { get; set; }

	/// <summary>The token to put down with <see cref="TabletopTool.Add"/>.</summary>
	public string NewName { get; set; } = "";

	public bool NewHidden { get; set; }

	public TokenView? ChosenToken => Token(Chosen);

	public TokenView? Token(string? id) => View?.Tokens.FirstOrDefault(token => token.Id == id);

	/// <summary>Whether the map shows the level the tabletop is on.</summary>
	public bool OnLevel => View?.Level == host.State.Level;

	public event Action? Changed;

	public void Tell() => Changed?.Invoke();

	/// <summary>The open map, and the reality it is shown in.</summary>
	private string Map => $"map={Uri.EscapeDataString(host.State.Map.Map.Id)}{(host.State.Map.Reality is { } layer ? $"&reality={Uri.EscapeDataString(layer)}" : "")}";

	/// <summary>Reads the map's tabletops, and opens the one that was open, else one the reader has a part in, else the first.</summary>
	public async Task OpenAsync()
	{
		var answer = await host.SendAsync("GET", $"{Address}?{Map}");
		Lost = answer.Status == 0;
		if (!answer.Succeeded) return;
		List = Read<TabletopList>(answer.Body);
		var open = List?.Tabletops.FirstOrDefault(each => each.Id == _open) ?? List?.Tabletops.FirstOrDefault(each => each.Yours && each.Level == host.State.Level)
			?? List?.Tabletops.FirstOrDefault(each => each.Yours) ?? List?.Tabletops.FirstOrDefault();
		if (open is null) (_open, View, Chosen, Choice, Tool) = (null, null, null, null, TabletopTool.None);
		else await ShowAsync(open.Id);
	}

	/// <summary>Reads one tabletop again.</summary>
	public async Task ShowAsync(string id)
	{
		_open = id;
		var turn = ++_asked;
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(id)}");
		if (turn != _asked) return;
		if (answer.Status == 0)
		{
			Lost = true;
			return;
		}
		if (answer.Status == 404)
		{
			(_open, View) = (null, null);
			await OpenAsync();
			return;
		}
		if (Read<TabletopView>(answer.Body) is { } view) await TakeAsync(view);
	}

	/// <summary>Asks for something to be done, and shows the tabletop as it is afterwards.</summary>
	public async Task<bool> AskAsync(TabletopAsk ask)
	{
		if (View is not { } view) return false;
		return await SendAsync($"{Address}/{Uri.EscapeDataString(view.Id)}", ask);
	}

	/// <summary>Starts a tabletop on the level that is on show.</summary>
	public async Task StartAsync(string name)
	{
		if (await SendAsync($"{Address}?{Map}&level={host.State.Level}", new TabletopAsk("start", Name: name))) await OpenAsync();
	}

	private async Task<bool> SendAsync(string address, TabletopAsk ask)
	{
		(Refusal, Said) = (null, []);
		var turn = ++_asked;
		var answer = await host.SendAsync("POST", address, JsonSerializer.Serialize(ask, PlayPackage.ReadOptions));
		Lost = answer.Status == 0;
		if (!answer.Succeeded)
		{
			Refusal = answer.Status == 409 ? Reason(answer.Body) : answer.Status.ToString();
			// What was asked may have been refused because the tabletop is not as it is shown.
			if (!Lost && View is { } old) await ShowAsync(old.Id);
			return false;
		}
		if (turn == _asked && Read<TabletopView>(answer.Body) is { } view) await TakeAsync(view);
		return true;
	}

	/// <summary>A refusal is text, or text as JSON, as the server's settings have it.</summary>
	private static string Reason(string body)
	{
		if (!body.StartsWith('"')) return body;
		using var document = JsonDocument.Parse(body);
		return document.RootElement.GetString() ?? body;
	}

	private async Task TakeAsync(TabletopView view)
	{
		(_open, View, Lost) = (view.Id, view, false);
		if (!view.Runs && Tool is (TabletopTool.Doors or TabletopTool.Add)) Tool = TabletopTool.None;
		if (Chosen is not null && ChosenToken is null) (Chosen, Choice) = (null, null);
		if (Chosen is not null) await ChoiceAsync();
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
		if (View is not { } view || ChosenToken is not { Yours: true } token)
		{
			Choice = null;
			return;
		}
		var answer = await host.SendAsync("GET", $"{Address}/{Uri.EscapeDataString(view.Id)}/tokens/{Uri.EscapeDataString(token.Id)}");
		if (turn == _choices && Chosen == token.Id) Choice = answer.Succeeded ? Read<ChoiceView>(answer.Body) : null;
	}

	/// <summary>Runs an action's command as the reader's character.</summary>
	public async Task RunAsync(ActionView action)
	{
		(Refusal, Said) = (null, []);
		var answer = await host.SendAsync("POST", "api/commands", JsonSerializer.Serialize(new PortalCommandRequest(action.Command), PlayPackage.ReadOptions));
		if (answer.Succeeded) Said = Read<PortalCommandResponse>(answer.Body)?.Output ?? [];
		else Refusal = answer.Body is { Length: > 0 } body ? Reason(body) : answer.Status.ToString();
		if (View is { } view) await ShowAsync(view.Id);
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
