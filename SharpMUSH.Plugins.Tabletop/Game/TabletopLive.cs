using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// Tells people what happens on a tabletop as it happens. A browser that shows a stage hears only that it changed, and asks for what its
/// reader may see; everyone else in the game reads a line. What a browser shows is named by its address: a stage, <c>5/2</c>, or a
/// tabletop with its people and the list of its stages, <c>5</c>.
/// </summary>
public sealed class TabletopLive(IConnectionService connections, IMessageBus bus, INotifyService notify, TimeProvider clock, ILogger<TabletopLive> logger)
{
	/// <summary>The browser package that says a tabletop, or a stage of one, changed: <c>{"id": "5/2"}</c>.</summary>
	public const string ChangedPackage = "tabletop.changed";

	/// <summary>The browser package that says its reader was brought to a stage: <c>{"id": "5/2", "map": "#50:1", "level": 0}</c>.</summary>
	public const string CalledPackage = "tabletop.called";

	/// <summary>The browser package of a ping: <c>{"id": "5/2", "x": 4, "y": 7, "name": "Mira", "tone": "ok"}</c>.</summary>
	public const string PingPackage = "tabletop.ping";

	/// <summary>How long after a browser last asked for a tabletop its reader counts as looking at it.</summary>
	private static readonly TimeSpan Looking = TimeSpan.FromSeconds(75);

	private const string Browser = "websocket";

	private readonly ConcurrentDictionary<(string Game, DBRef Who), DateTimeOffset> _watching = new();

	/// <summary>A browser of <paramref name="who"/> shows the tabletop.</summary>
	public void Watches(string game, DBRef who)
	{
		var now = clock.GetUtcNow();
		_watching[(game, who)] = now;
		foreach (var old in _watching.Where(entry => entry.Value + Looking < now).Select(entry => entry.Key).ToList()) _watching.TryRemove(old, out _);
	}

	private bool IsWatching(string game, DBRef who) => _watching.TryGetValue((game, who), out var since) && since + Looking >= clock.GetUtcNow();

	/// <summary>Who counts as looking at the tabletop in a browser.</summary>
	public IReadOnlySet<DBRef> Watching(string game) => _watching.Keys.Where(entry => entry.Game == game && IsWatching(game, entry.Who)).Select(entry => entry.Who).ToHashSet();

	/// <summary>Tells every browser that shows the tabletop to ask for it again; <paramref name="only"/> these people's when that is given.</summary>
	public Task ChangedAsync(string game, IReadOnlySet<DBRef>? only = null) =>
		SendAsync(game, ChangedPackage, new { id = game }, only);

	/// <summary>Points at a square, for the browsers of <paramref name="looking"/> that show the tabletop.</summary>
	public Task PingAsync(string game, int x, int y, string name, string? tone, IReadOnlySet<DBRef> looking) => SendAsync(game, PingPackage, new { id = game, x, y, name, tone }, looking);

	private async Task SendAsync(string game, string package, object data, IReadOnlySet<DBRef>? only)
	{
		await SendAsync(Watching(game).Where(who => only?.Contains(who) ?? true).ToList(), package, data);
	}

	/// <summary>Tells the browsers of <paramref name="who"/> that they are on another stage, whatever they show.</summary>
	public Task CalledAsync(DBRef who, TabletopStage stage) => SendAsync([who], CalledPackage, new { id = stage.Address, map = stage.Map, level = stage.Level });

	private async Task SendAsync(IReadOnlyCollection<DBRef> people, string package, object data)
	{
		if (people.Count == 0) return;
		var frame = WebSocketOobEnvelope.Build(package, JsonSerializer.Serialize(data));
		try
		{
			foreach (var who in people)
			{
				await foreach (var connection in connections.Get(who))
				{
					if (connection.ConnectionType == Browser) await bus.Publish(new WebSocketOutputMessage(connection.Handle, frame));
				}
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			// What happened is stored: the browsers ask again on their own.
			logger.LogWarning(exception, "{Package} was not sent to the browsers that show a tabletop", package);
		}
	}

	/// <summary>Writes a line to someone in the game.</summary>
	/// <param name="game">The address of the stage or tabletop it is about.</param>
	/// <param name="who">Who reads it.</param>
	/// <param name="source">What it begins with; null for the tabletop's own.</param>
	/// <param name="text">What it says.</param>
	/// <param name="drawn">Whether a browser that shows the tabletop shows this too, so whoever looks at one needs no line.</param>
	public async ValueTask TellAsync(string game, DBRef who, string? source, string text, bool drawn)
	{
		if (!drawn || !IsWatching(game, who) || !await HearsAsync(who)) await notify.Notify(who, TabletopNotice.Of(text, source: source));
	}

	/// <summary>Whether a browser of theirs is connected, and so shows at once what happens. One that isn't still reads the tabletop now and then.</summary>
	private async ValueTask<bool> HearsAsync(DBRef who)
	{
		await foreach (var connection in connections.Get(who))
		{
			if (connection.ConnectionType == Browser && !connection.IsDetached) return true;
		}
		return false;
	}
}
