using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// Everything that can be done on a tabletop, for the commands and the browser alike: who may do it, what the ground and the rules say,
/// and who hears of it. The changes to one tabletop go one after another.
/// </summary>
public sealed partial class TabletopService(TabletopStore store, TabletopRuleBook rules, TabletopGrounds grounds, TabletopSight sight, TabletopLive live,
	IWorldMaps maps, IPermissionService permissions, ILockService locks, IPackageRegistryService packages) : ITabletops
{
	/// <summary>The lock on a map that says who else may run a tabletop there: <c>@lock/user:TABLETOP &lt;map&gt;=&lt;key&gt;</c>.</summary>
	public const string StartLock = "TABLETOP";

	/// <summary>The bundled package that turns the tabletop on, and whose slots other packages bring their rules to.</summary>
	public const string PackageId = "tabletop";

	/// <summary>The most tokens one tabletop holds.</summary>
	public const int MostTokens = 200;

	/// <summary>The most characters a name has.</summary>
	public const int MostName = 60;

	private const string NotYours = "Only the storyteller can do that.";
	private const string Gone = "That tabletop is over.";

	private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

	/// <summary>
	/// The tabletop whose rules are being asked by the softcode that runs now. A rule that changed the tabletop it is asked about
	/// would wait for itself for ever, so it is refused instead.
	/// </summary>
	private static readonly AsyncLocal<string?> Asking = new();

	/// <summary>Whether the game has the tabletop: its package is installed. The games in it are kept while it is not.</summary>
	public async ValueTask<bool> IsOnAsync() => await packages.GetInstalledPackageAsync(PackageId) is InstalledPackageRecord;

	public TabletopGame? Get(string id) => store.Get(id);

	public IReadOnlyList<TabletopGame> List(DBRef? map = null) => [.. store.All().Where(game => map is null || game.Map == map.ToString())];

	/// <summary>What the rules say of every token of a tabletop may have changed: they are asked again.</summary>
	public async ValueTask RefreshAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		rules.Forget(game.Id);
		await live.ChangedAsync(game.Id);
	}

	/// <summary>What the rules say of a character may have changed: they are asked again about each of its tokens.</summary>
	public async ValueTask RefreshAsync(DBRef character, CancellationToken cancellationToken = default)
	{
		var who = character.ToString();
		foreach (var game in store.All().Where(game => game.Tokens.Any(token => token.Character == who)).ToList())
		{
			foreach (var token in game.Tokens.Where(token => token.Character == who)) rules.Forget(game.Id, token.Id);
			await live.ChangedAsync(game.Id);
		}
	}

	/// <summary>Whether <paramref name="actor"/> runs the tabletop: its storyteller, whoever controls them, and whoever controls the map.</summary>
	public async ValueTask<bool> RunsAsync(AnySharpObject actor, TabletopGame game) =>
		actor.Object().DBRef.ToString() == game.Storyteller
		|| (await rules.ObjectAsync(game.Storyteller) is { } storyteller && await permissions.Controls(actor, storyteller))
		|| (await rules.ObjectAsync(game.Map) is { } map && await permissions.Controls(actor, map));

	/// <summary>Whether a token is <paramref name="actor"/>'s to move: their character's, or that of one they control. A hidden token is the storyteller's alone.</summary>
	public async ValueTask<bool> PlaysAsync(AnySharpObject actor, TabletopToken token) =>
		!token.Hidden && token.Character is { } character && (character == actor.Object().DBRef.ToString()
			|| (await rules.ObjectAsync(character) is { } played && await permissions.Controls(actor, played)));

	/// <summary>Whether <paramref name="actor"/> may start a tabletop on a map: they control it, or pass its <see cref="StartLock"/>.</summary>
	public async ValueTask<bool> MayStartAsync(AnySharpObject actor, AnySharpObject map) =>
		await permissions.Controls(actor, map)
		|| (await locks.LookupAsync(map, StartLock) is ResolvedLock && await locks.EvaluateType(StartLock, map, actor));

	/// <summary>Starts a tabletop on a level of a stored map, run by <paramref name="actor"/>.</summary>
	public async ValueTask<Result<TabletopGame>> StartAsync(AnySharpObject actor, AnySharpObject map, int level, string? reality, string name)
	{
		if (!await MayStartAsync(actor, map)) return new Error<string>("You can't run a tabletop on that map. Its builder lets you with @lock/user:TABLETOP.");
		if (maps.Map(map.Object().DBRef) is not { } record || record.Space == Library.API.MapSpaces.Graph)
			return new Error<string>("A tabletop needs a map painted on a grid, and that one isn't.");
		if (!record.Levels.Contains(level) && record.Realities?.Any(own => own.Layer == reality && own.Levels.Contains(level)) != true)
			return new Error<string>($"Nothing is painted on level {level} of that map.");
		var game = new TabletopGame(store.NewId(), map.Object().DBRef.ToString(), level, Name(name) ?? map.Object().Name, actor.Object().DBRef.ToString()) { Reality = reality };
		await store.PutAsync(game);
		return game;
	}

	/// <summary>Ends a tabletop: it and its tokens are gone.</summary>
	public async ValueTask<Result<TabletopGame>> EndAsync(AnySharpObject actor, string id) => await ChangeAsync(actor, id, async change =>
	{
		if (!change.Runs) return change.Refuse(NotYours);
		await store.RemoveAsync(id);
		change.Over = true;
		await change.TellAsync($"{change.Game.Name} is over.");
		return change.Game;
	});

	/// <summary>
	/// What a token's name can't hold. A button types the names of its token and targets into a command as the player who presses it,
	/// and someone else gave the token its name: none of these may run as softcode there, or end one part of the command.
	/// </summary>
	private const string NotInTokenNames = @"[]{}()%\;$,=/";

	private static readonly string BadTokenName = $"A token's name can't hold any of {string.Join(' ', NotInTokenNames.ToCharArray())}.";

	/// <summary>A token's name as a button types it.</summary>
	public static string Typed(string name) => string.Concat(name.Where(letter => !NotInTokenNames.Contains(letter) && !char.IsControl(letter)));

	private static string? Name(string? text) => text?.Trim() is { Length: > 0 } name ? name.Length <= MostName ? name : name[..MostName] : null;

	/// <summary>A change to a tabletop as it is being made.</summary>
	private sealed class Change(TabletopService service, AnySharpObject actor, TabletopGame game, bool runs)
	{
		private readonly List<(DBRef Who, string Text, bool Drawn)> _lines = [];

		public AnySharpObject Actor => actor;
		public bool Runs => runs;
		public TabletopGame Game { get; set; } = game;

		/// <summary>The tabletop is gone with this change, and is not stored again.</summary>
		public bool Over { get; set; }

		/// <summary>What happened, for the rules to hear once it has.</summary>
		public List<TabletopAct> Happened { get; } = [];

		/// <summary>Only the storyteller can see that anything changed.</summary>
		public bool Secret { get; set; }

		public IReadOnlyList<(DBRef Who, string Text, bool Drawn)> Lines => _lines;

		public Error<string> Refuse(string why) => new(why);

		/// <summary>The act the rules are asked about, and told of afterwards.</summary>
		public TabletopAct Act(string verb, TabletopToken? token, params string[] details) => new(verb, Game, token, actor, details);

		/// <summary>Why the rules don't let it happen; null when they do. Nobody asks when the storyteller does it.</summary>
		public async ValueTask<string?> RefusedAsync(TabletopAct act)
		{
			if (runs) return null;
			Asking.Value = act.Game.Id;
			try
			{
				return await service.RefusedAsync(act);
			}
			finally
			{
				Asking.Value = null;
			}
		}

		/// <summary>Writes a line to everyone in the game and to whoever does it; about a token, only to those who see it.</summary>
		/// <param name="text">The line.</param>
		/// <param name="token">The token it is about.</param>
		/// <param name="drawn">Whether the browser shows the same, so whoever looks at the tabletop there needs no line.</param>
		public async ValueTask TellAsync(string text, TabletopToken? token = null, bool drawn = false)
		{
			var doer = actor.Object().DBRef.ToString();
			foreach (var objid in Game.Tokens.Select(each => each.Character).Append(Game.Storyteller).Append(doer).OfType<string>().Distinct())
			{
				if (!DBRef.TryParse(objid, out var who)) continue;
				// Whoever does it is answered by what they did it with.
				if (drawn && objid == doer) continue;
				if (token is not null && objid != Game.Storyteller && !(runs && objid == doer) && !(await service.Sees(Game, who!.Value, token))) continue;
				_lines.Add((who!.Value, text, drawn));
			}
		}
	}

	private ValueTask<string?> RefusedAsync(TabletopAct act) => rules.RefusalAsync(act);

	private async ValueTask<bool> Sees(TabletopGame game, DBRef who, TabletopToken token) => (await sight.SeenAsync(game, who, false)).Tokens.Contains(token.Id);

	/// <summary>Makes one change, stores it, and tells everyone.</summary>
	private async ValueTask<Result<TabletopGame>> ChangeAsync(AnySharpObject actor, string id, Func<Change, ValueTask<Result<TabletopGame>>> make)
	{
		if (Asking.Value == id) return new Error<string>("A rule can't change the tabletop while it is being asked. Do it when tabletop/event tells that it happened.");
		var gate = _gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
		await gate.WaitAsync();
		Change change;
		TabletopGame before;
		try
		{
			if (store.Get(id) is not { } game) return new Error<string>(Gone);
			before = game;
			change = new Change(this, actor, game, await RunsAsync(actor, game));
			switch (await make(change))
			{
				case Error<string> error: return error;
				case TabletopGame after: change.Game = after; break;
			}
			if (change.Over) rules.Drop(id);
			else if (change.Game != before) await store.PutAsync(change.Game);
		}
		finally
		{
			gate.Release();
		}
		if (change.Over) _gates.TryRemove(id, out _);

		await live.ChangedAsync(id, change.Secret && DBRef.TryParse(change.Game.Storyteller, out var only) ? new HashSet<DBRef> { only!.Value } : null);
		foreach (var (who, text, drawn) in change.Lines) await live.TellAsync(id, who, text, drawn);
		foreach (var act in change.Happened) await rules.HappenedAsync(act with { Game = change.Game, Token = change.Game.Token(act.Token?.Id) ?? act.Token });
		return change.Game;
	}

	/// <summary>
	/// Makes one change with a token. A player uses their own, and while tokens take turns, only on its turn, unless
	/// <paramref name="anytime"/>.
	/// </summary>
	private ValueTask<Result<TabletopGame>> WithTokenAsync(AnySharpObject actor, string id, string token, bool anytime,
		Func<Change, TabletopToken, ValueTask<Result<TabletopGame>>> make) => ChangeAsync(actor, id, async change =>
	{
		if (change.Game.Token(token) is not { } found || (!change.Runs && !await PlaysAsync(actor, found) && !await Sees(change.Game, actor.Object().DBRef, found)))
			return change.Refuse("There is no such token on this tabletop.");
		if (!change.Runs && !await PlaysAsync(actor, found)) return change.Refuse($"{found.Name} isn't yours.");
		if (!change.Runs && !anytime && change.Game.InTurns && change.Game.Turn != found.Id) return change.Refuse($"It isn't {found.Name}'s turn.");
		change.Secret = found.Hidden;
		return await make(change, found);
	});
}
