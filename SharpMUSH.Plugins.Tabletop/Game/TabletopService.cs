using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.Tabletop.View;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// Everything that can be done on a tabletop: what the ground and the rules say of it, and who hears of it. Who may do it is for whoever
/// asks to know: <c>@tabletop</c> is a wizard's command, and the softcode <c>+tabletop</c> checks before it uses that. The changes to one
/// tabletop go one after another.
/// </summary>
public sealed partial class TabletopService(TabletopStore store, TabletopRuleBook rules, TabletopGrounds grounds, TabletopSight sight, TabletopLive live, TabletopUndo undo,
	IWorldMaps maps, IPermissionService permissions, IPackageRegistryService packages) : ITabletops
{
	/// <summary>The bundled package that turns the tabletop on, and whose slots other packages bring their rules to.</summary>
	public const string PackageId = "tabletop";

	/// <summary>The most tokens one stage holds.</summary>
	public const int MostTokens = 200;

	/// <summary>The most stages one tabletop has.</summary>
	public const int MostStages = 100;

	/// <summary>The most characters a name has.</summary>
	public const int MostName = 60;

	private const string Gone = "That tabletop is over.";
	private const string NoStage = "There is no such stage any more.";
	private const string NoToken = "There is no such token on this stage.";

	/// <summary>Whether the game has the tabletop: its package is installed. The games in it are kept while it is not.</summary>
	public async ValueTask<bool> IsOnAsync() => await packages.GetInstalledPackageAsync(PackageId) is InstalledPackageRecord;

	public TabletopGame? Get(string id) => store.Get(id);

	public IReadOnlyList<TabletopGame> List() => [.. store.All()];

	/// <summary>The tabletop a stage belongs to, as it is now.</summary>
	private TabletopGame Of(TabletopStage stage) => store.Get(stage.Tabletop) ?? new TabletopGame(stage.Tabletop, "");

	/// <summary>What softcode says of a tabletop may have changed, the rules of its tokens or who is on which stage: it is asked again.</summary>
	public async ValueTask RefreshAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		rules.Forget(game.Id);
		await live.ChangedAsync(game.Id);
		foreach (var stage in game.Stages) await live.ChangedAsync(stage.Address);
	}

	/// <summary>
	/// What softcode says of a character may have changed: the rules are asked again about each of its tokens, and its own browsers ask which
	/// stage it is on.
	/// </summary>
	public async ValueTask RefreshAsync(DBRef character, CancellationToken cancellationToken = default)
	{
		var who = character.ToString();
		await live.PlaceAsync(character);
		foreach (var stage in store.All().SelectMany(game => game.Stages).Where(stage => stage.Tokens.Any(token => token.Character == who)).ToList())
		{
			foreach (var token in stage.Tokens.Where(token => token.Character == who)) rules.Forget(stage.Tabletop, token.Id);
			await live.ChangedAsync(stage.Address);
		}
	}

	/// <summary>
	/// Whether <paramref name="actor"/> runs the tabletop: a storyteller of it, and whoever controls one. One whose storytellers are all
	/// gone is a wizard's to run.
	/// </summary>
	public async ValueTask<bool> RunsAsync(AnySharpObject actor, TabletopGame game)
	{
		var who = actor.Object().DBRef.ToString();
		var storytellers = game.Storytellers.ToList();
		if (storytellers.Contains(who)) return true;
		foreach (var each in storytellers)
		{
			if (await rules.ObjectAsync(each) is { } storyteller && await permissions.Controls(actor, storyteller)) return true;
		}
		return storytellers.Count == 0 && (actor.IsGod() || await actor.IsWizard());
	}

	/// <summary><inheritdoc cref="RunsAsync(AnySharpObject, TabletopGame)"/></summary>
	public ValueTask<bool> RunsAsync(AnySharpObject actor, TabletopStage stage) => RunsAsync(actor, Of(stage));

	/// <summary>Whether a token is <paramref name="actor"/>'s to move: their character's, or that of one they control. A hidden token is the storytellers' alone.</summary>
	public async ValueTask<bool> PlaysAsync(AnySharpObject actor, TabletopToken token) =>
		!token.Hidden && token.Character is { } character && (character == actor.Object().DBRef.ToString()
			|| (await rules.ObjectAsync(character) is { } played && await permissions.Controls(actor, played)));

	/// <summary>Whether <paramref name="actor"/> may look at the tabletop: they belong to it or run it, or it is open to everyone.</summary>
	public async ValueTask<bool> MayLookAsync(AnySharpObject actor, TabletopGame game) =>
		game.Open || game.Part(actor.Object().DBRef.ToString()) is not null || await RunsAsync(actor, game);

	/// <summary>
	/// Whether <paramref name="actor"/> may open a stage: they run it, or may look at the tabletop and are a member of the stage, or have a
	/// token there that they see, or it is open.
	/// </summary>
	public async ValueTask<bool> MayLookAsync(AnySharpObject actor, TabletopStage stage)
	{
		var game = Of(stage);
		if (await RunsAsync(actor, game)) return true;
		var who = actor.Object().DBRef.ToString();
		if (!game.Open && game.Part(who) is null) return false;
		if (stage.Open || stage.Members.Contains(who)) return true;
		foreach (var token in stage.Tokens)
		{
			if (await PlaysAsync(actor, token)) return true;
		}
		return false;
	}

	private static readonly string BadTokenName = $"A name can't hold any of {string.Join(' ', TabletopNames.Without.ToCharArray())}.";

	/// <summary>A token's name as a button types it.</summary>
	public static string Typed(string name) => TabletopNames.Typed(name);

	private static string? Name(string? text) => text?.Trim() is { Length: > 0 } name ? name.Length <= MostName ? name : name[..MostName] : null;

	/// <summary>Why something can't be called <paramref name="name"/>; null when it can. A number names a token or a stage by its number, and <c>me</c> names one's own token.</summary>
	private static string? Unusable(string name) =>
		Typed(name) != name ? BadTokenName
		: name.All(char.IsAsciiDigit) ? "A name can't be a number: that is how the number of a token or a stage is written."
		: name.Equals("me", StringComparison.OrdinalIgnoreCase) ? "Nothing can be called me: that is how everyone writes their own token."
		: null;

	/// <summary>A change to a tabletop, or to one of its stages, as it is being made.</summary>
	private sealed class Change(TabletopService service, AnySharpObject actor, TabletopGame game, string? stage, bool runs)
	{
		private readonly List<Line> _lines = [];

		public AnySharpObject Actor => actor;
		public string Doer { get; } = actor.Object().DBRef.ToString();
		public bool Runs => runs;
		public TabletopGame Game { get; set; } = game;

		/// <summary>The stage it is about.</summary>
		public TabletopStage Stage
		{
			get => Game.Stage(stage)!;
			set => Game = Game.With(value);
		}

		/// <summary>The tabletop is gone with this change, and is not stored again.</summary>
		public bool Over { get; set; }

		/// <summary>What happened, for the rules to hear once it has.</summary>
		public List<TabletopAct> Happened { get; } = [];

		/// <summary>What this change takes back; null when it is one of its own.</summary>
		public TabletopUndo.Step? Undoes { get; set; }

		/// <summary>Only the storytellers can see that anything changed.</summary>
		public bool Secret { get; set; }

		public IReadOnlyList<Line> Lines => _lines;

		public Error<string> Refuse(string why) => new(why);

		/// <summary>The act the rules are asked about, and told of afterwards.</summary>
		public TabletopAct Act(string verb, TabletopToken? token, params (string Name, string Value)[] details) =>
			new(verb, Game, Game.Stage(stage), token, actor, [.. details.Select(detail => new TabletopDetail(detail.Name, detail.Value))]);

		/// <summary>Writes a line to one person.</summary>
		public void Tell(string who, string text, TabletopStage? about = null)
		{
			if (DBRef.TryParse(who, out var dbref)) _lines.Add(new Line(dbref!.Value, about?.Address, about is null ? null : TabletopNotice.Source(about), text, false));
		}

		private readonly Dictionary<string, IReadOnlyList<string>> _on = [];

		/// <summary>Those who are on a stage, asked for once.</summary>
		private async ValueTask<IReadOnlyList<string>> OnAsync(TabletopStage on) => _on.TryGetValue(on.Id, out var known) ? known : _on[on.Id] = await service.OnAsync(on);

		/// <summary>Writes a line to everyone on the stage and to whoever does it; about a token, only to those who see it.</summary>
		/// <param name="text">The line.</param>
		/// <param name="token">The token it is about.</param>
		/// <param name="drawn">Whether the browser shows the same, so whoever looks at the stage there needs no line.</param>
		/// <param name="also">Someone who hears of it wherever they are.</param>
		/// <param name="at">The stage, when it is another than the one the change is about.</param>
		public async ValueTask TellAsync(string text, TabletopToken? token = null, bool drawn = false, string? also = null, TabletopStage? at = null)
		{
			var on = at ?? Stage;
			foreach (var objid in (await OnAsync(on)).Append(Doer).Append(also).OfType<string>().Distinct())
			{
				if (!DBRef.TryParse(objid, out var who)) continue;
				// Whoever does it is answered by what they did it with.
				if (drawn && objid == Doer) continue;
				if (token is not null && !(runs && objid == Doer) && !(await service.Sees(Game, on, objid, token))) continue;
				_lines.Add(new Line(who!.Value, on.Address, TabletopNotice.Source(on), text, drawn));
			}
		}
	}

	/// <summary>A line someone is told.</summary>
	/// <param name="Who">Who reads it.</param>
	/// <param name="Stage">The address of the stage it is about; null for the tabletop.</param>
	/// <param name="Source">What the line begins with; null for the tabletop's own.</param>
	/// <param name="Text">What it says.</param>
	/// <param name="Drawn">Whether a browser that shows the stage shows the same.</param>
	private sealed record Line(DBRef Who, string? Stage, string? Source, string Text, bool Drawn);

	/// <summary>
	/// The people of a tabletop who are on one of its stages, by objid, as softcode says: the tabletop itself moves nobody. Whoever may not
	/// open the stage they are said to be on is on none.
	/// </summary>
	public async ValueTask<IReadOnlyDictionary<string, TabletopStage>> PlacesAsync(TabletopGame game, CancellationToken cancellationToken = default)
	{
		var places = new Dictionary<string, TabletopStage>();
		foreach (var (who, address) in await rules.PeopleAsync(game, cancellationToken))
		{
			if (game.Stages.FirstOrDefault(stage => stage.Address == address) is { } stage && await rules.ObjectAsync(who, cancellationToken) is { } person && await MayLookAsync(person, stage))
				places[who] = stage;
		}
		return places;
	}

	/// <summary>Those who are on a stage.</summary>
	public async ValueTask<IReadOnlyList<string>> OnAsync(TabletopStage stage, CancellationToken cancellationToken = default) =>
		[.. (await PlacesAsync(Of(stage), cancellationToken)).Where(place => place.Value.Id == stage.Id).Select(place => place.Key).Order()];

	/// <summary>The tabletop someone plays at and the stage they are on, as softcode says; null for each when there is none, or they may not look at it.</summary>
	public async ValueTask<(TabletopGame? Game, TabletopStage? Stage)> WhereAsync(AnySharpObject person, CancellationToken cancellationToken = default)
	{
		if (await rules.PlaceAsync(person, cancellationToken) is not { } address || store.Get(address.Split('/')[0]) is not { } game || !await MayLookAsync(person, game)) return (null, null);
		return (game, game.Stages.FirstOrDefault(stage => stage.Address == address) is { } stage && await MayLookAsync(person, stage) ? stage : null);
	}

	public async ValueTask<TabletopStage?> StageOfAsync(DBRef character, CancellationToken cancellationToken = default) =>
		await IsOnAsync() && await rules.ObjectAsync(character.ToString(), cancellationToken) is { } person ? (await WhereAsync(person, cancellationToken)).Stage : null;

	private async ValueTask<bool> Sees(TabletopGame game, TabletopStage stage, string who, TabletopToken token) =>
		game.Part(who) == TabletopPart.Storyteller
		|| (await rules.ObjectAsync(who) is { } reader && (await sight.SeenAsync(stage, reader.Object().DBRef, await RunsAsync(reader, game))).Tokens.Contains(token.Id));

	/// <summary>Makes one change, stores it, and tells everyone.</summary>
	private async ValueTask<Result<TabletopGame>> ChangeAsync(AnySharpObject actor, string id, string? stage, Func<Change, ValueTask<Error<string>?>> make)
	{
		if (store.Get(id) is not { } known) return new Error<string>(Gone);
		// "01" names tabletop 1 as well, and its changes wait for the same ones.
		id = known.Id;
		if (rules.IsAsked(id)) return new Error<string>("A rule can't change the tabletop while it is being asked. Do it when tabletop/event tells that it happened.");
		Change change;
		TabletopGame before;
		using (await store.HoldAsync(id))
		{
			if (store.Get(id) is not { } game) return new Error<string>(Gone);
			if (stage is not null && game.Stage(stage) is null) return new Error<string>(NoStage);
			before = game;
			change = new Change(this, actor, game, stage, await RunsAsync(actor, game));
			if (await make(change) is { } error) return error;
			if (change.Over)
			{
				rules.Drop(id);
				undo.Drop(id);
			}
			else if (change.Game != before)
			{
				await store.PutAsync(change.Game);
				if (change.Undoes is { } undone) undo.Remove(id, undone);
				else if (change.Runs) undo.Add(change.Doer, ExecutionBudget.Current, change.Secret, before, change.Game);
				// Rules asked about a new token while it was put down found none: token() reads what is stored.
				foreach (var each in change.Game.Stages)
				{
					foreach (var token in each.Tokens.Where(token => before.Stage(each.Id)?.Token(token.Id) is null)) rules.Forget(id, token.Id);
				}
			}
		}

		await ShowAsync(before, change);
		foreach (var line in change.Lines) await live.TellAsync(line.Stage ?? id, line.Who, line.Source, line.Text, line.Drawn);
		foreach (var act in change.Happened)
		{
			var there = change.Game.Stage(act.Stage?.Id) ?? act.Stage;
			await rules.HappenedAsync(act with { Game = change.Game, Stage = there, Token = there?.Token(act.Token?.Id) ?? act.Token });
		}
		return change.Game;
	}

	/// <summary>Tells the browsers which stages changed, and whether the tabletop itself did.</summary>
	private async ValueTask ShowAsync(TabletopGame before, Change change)
	{
		var after = change.Over ? change.Game with { Stages = [] } : change.Game;
		var only = change.Secret
			? after.Storytellers.Append(change.Doer).Select(who => DBRef.TryParse(who, out var dbref) ? dbref : null).OfType<DBRef>().ToHashSet()
			: null;
		foreach (var stage in after.Stages.Where(stage => before.Stage(stage.Id) != stage).Concat(before.Stages.Where(stage => after.Stage(stage.Id) is null)))
			await live.ChangedAsync(stage.Address, only);
		if (change.Over || before with { Stages = after.Stages } != after || !before.Stages.Select(Outline).SequenceEqual(after.Stages.Select(Outline))) await live.ChangedAsync(after.Id, only);

		// What the list of stages shows of one, and what lets someone open it.
		static string Outline(TabletopStage stage) => string.Join('\n', [stage.Id, stage.Name, stage.Storyteller, stage.Open.ToString(), .. stage.Members.Order(),
			.. stage.Tokens.Where(token => token.Character is not null && !token.Hidden).Select(token => token.Character!)]);
	}

	/// <summary>Makes one change to the tabletop itself.</summary>
	private ValueTask<Result<TabletopGame>> OnGameAsync(AnySharpObject actor, string id, Func<Change, ValueTask<Result<TabletopGame>>> make) =>
		ChangeAsync(actor, id, null, async change =>
		{
			switch (await make(change))
			{
				case Error<string> error: return error;
				case TabletopGame after: change.Game = after; break;
			}
			return null;
		});

	/// <summary>Makes one change to a stage, and answers with the stage as it is then.</summary>
	private async ValueTask<Result<TabletopStage>> OnStageAsync(AnySharpObject actor, TabletopStage at, Func<Change, ValueTask<Result<TabletopStage>>> make) =>
		await ChangeAsync(actor, at.Tabletop, at.Id, async change =>
		{
			switch (await make(change))
			{
				case Error<string> error: return error;
				case TabletopStage after: change.Stage = after; break;
			}
			return null;
		}) switch
		{
			Error<string> error => error,
			TabletopGame game when game.Stage(at.Id) is { } after => after,
			_ => new Error<string>(NoStage),
		};

	/// <summary>Makes one change with a token.</summary>
	/// <param name="actor">Who does it.</param>
	/// <param name="at">The stage.</param>
	/// <param name="token">The token's id.</param>
	/// <param name="onTurn">Whether it has to be the token's turn while tokens take turns.</param>
	/// <param name="make">Makes the change.</param>
	private ValueTask<Result<TabletopStage>> WithTokenAsync(AnySharpObject actor, TabletopStage at, string token, bool onTurn,
		Func<Change, TabletopToken, ValueTask<Result<TabletopStage>>> make) => OnStageAsync(actor, at, async change =>
	{
		if (change.Stage.Token(token) is not { } found) return change.Refuse(NoToken);
		if (onTurn && change.Stage.InTurns && change.Stage.Turn != found.Id) return change.Refuse($"It isn't {found.Name}'s turn.");
		change.Secret = found.Hidden;
		return await make(change, found);
	});
}
