using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.Tabletop.View;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>What the browser is sent: a tabletop, one of its stages, and what a chosen token can do, as one reader may see them.</summary>
public sealed partial class TabletopViews(TabletopService service, TabletopSight sight, TabletopGrounds grounds, TabletopRuleBook rules)
{
	/// <summary>How far round a token the storyteller is offered walls to put doors in.</summary>
	private const int WallsNear = 12;

	/// <summary>A tabletop: its people, and the stages the reader may open.</summary>
	public async ValueTask<TabletopGameView> GameAsync(TabletopGame game, TabletopReader reader, CancellationToken cancellationToken = default)
	{
		var stages = await reader.StagesAsync(game);
		var shown = new List<StageEntry>();
		foreach (var stage in stages) shown.Add(new StageEntry(stage.Address, stage.Name, stage.Map, stage.Level, stage.Reality, await NameAsync(stage.Storyteller), stage.Round));
		var people = new List<PersonView>();
		var me = reader.Who?.Object().DBRef.ToString();
		var places = await service.PlacesAsync(game, cancellationToken);
		// Someone who only looks on at an open tabletop is on a stage without a part.
		foreach (var who in game.Seats.Select(seat => seat.Character).Concat(places.Keys.Where(who => game.Part(who) is null).Order()))
		{
			if (await rules.ObjectAsync(who, cancellationToken) is not { } person) continue;
			people.Add(new PersonView(who, person.Object().Name, TabletopService.Word(game.Part(who)), stages.FirstOrDefault(stage => stage.Id == places.GetValueOrDefault(who)?.Id)?.Address,
				await rules.PortraitAsync(who, cancellationToken), who == me));
		}
		return new TabletopGameView(game.Id, game.Name, await reader.RunsAsync(game), people.FirstOrDefault(person => person.You)?.Stage, people, shown);
	}

	public async ValueTask<StageView> StageAsync(TabletopStage stage, TabletopReader reader, CancellationToken cancellationToken = default)
	{
		var runs = await reader.RunsAsync(stage);
		var seen = await reader.SeenAsync(stage, cancellationToken);
		var (bars, conditions) = (await rules.OfferedBarsAsync(stage, cancellationToken), await rules.OfferedAsync(stage, cancellationToken));
		var tokens = new List<TokenView>();
		foreach (var token in stage.Tokens.Where(token => seen.Tokens.Contains(token.Id))) tokens.Add(await TokenAsync(token));

		var doors = new Dictionary<(int X, int Y, int Dx, int Dy), DoorView>();
		var walls = new HashSet<WallView>();
		var boards = new HashSet<WorldGround>();
		var space = Library.API.MapSpaces.Square;
		foreach (var (x, y) in stage.Tokens.Where(token => seen.Tokens.Contains(token.Id)).Select(token => (token.X, token.Y)).DefaultIfEmpty((0, 0)))
		{
			if (await grounds.AroundAsync(stage, x, y, cancellationToken) is not { } board) continue;
			space = board.Ground.Space;
			if (runs) Walls(board, x, y);
			if (boards.Add(board.Ground)) Doors(board);
		}

		var people = new List<string>();
		foreach (var who in await service.OnAsync(stage, cancellationToken)) people.Add(await NameAsync(who));
		people.Sort(StringComparer.CurrentCultureIgnoreCase);
		return new StageView(stage.Address, stage.Name, stage.Map, stage.Level, stage.Reality, runs, await NameAsync(stage.Storyteller), people, stage.Round,
			seen.Tokens.Contains(stage.Turn ?? "") ? stage.Turn : null, space, (await rules.DiagonalAsync(stage, cancellationToken)).ToString().ToLowerInvariant(),
			stage.Sight, stage.Open, tokens, [.. stage.Order().Where(token => seen.Tokens.Contains(token.Id)).Select(token => token.Id)], [.. doors.Values],
			seen.Squares is { } squares ? Runs(squares) : null, [.. walls.Where(wall => !doors.ContainsKey((wall.X, wall.Y, wall.Dx, wall.Dy)))],
			runs ? rules.Problems(stage.Tabletop) : [], runs || tokens.Any(token => token.Yours) ? [.. bars.Select(offered => Bar(offered.Bar, true, true))] : [],
			runs || tokens.Any(token => token.Yours) ? [.. conditions.Select(condition => Condition(condition, true, true))] : [],
			runs && reader.Who is { } storyteller && service.Undoes(storyteller, stage));

		async ValueTask<TokenView> TokenAsync(TabletopToken token)
		{
			var sheet = await rules.SheetAsync(stage, token, cancellationToken);
			var sized = await service.SizedAsync(stage, token);
			var yours = runs || await reader.PlaysAsync(token);
			return new TokenView(token.Id, token.Name, token.X, token.Y, sized.Size ?? 1, yours, token.Hidden, token.Picture ?? sheet.Picture ?? await (token.Character is { } played ? rules.PortraitAsync(played, cancellationToken) : ValueTask.FromResult<string?>(null)),
				token.Cutout ?? sheet.Cutout ?? false, token.Scale ?? sheet.Scale ?? 100, runs ? token.Character : null, token.Tone,
				stage.InTurns && yours ? await service.LeftAsync(stage, token) : null,
				[.. (await rules.BarsAsync(stage, token, cancellationToken)).Select(bar => Bar(bar, token.Bars.Contains(bar), yours))],
				[.. (await rules.ConditionsAsync(stage, token, cancellationToken)).Select(condition => Condition(condition, token.Conditions.Contains(condition), yours))],
				[.. token.Targets.Where(seen.Tokens.Contains)]);
		}

		// How one is changed, and what it means, is said by the token's own, else by whoever offers one of that name.
		BarView Bar(TabletopBar bar, bool own, bool changes)
		{
			var offered = bars.FirstOrDefault(each => each.Bar.Name.Equals(bar.Name, StringComparison.OrdinalIgnoreCase))?.Bar;
			return new BarView(bar.Name, bar.Value, bar.Max, bar.Tone ?? offered?.Tone, own, Steps(bar.Steps ?? offered?.Steps), changes ? bar.Command ?? offered?.Command : null);
		}

		ConditionView Condition(TabletopCondition condition, bool own, bool changes)
		{
			var offered = conditions.FirstOrDefault(each => each.Name.Equals(condition.Name, StringComparison.OrdinalIgnoreCase));
			return new ConditionView(condition.Name, condition.Icon ?? offered?.Icon, condition.Tone ?? offered?.Tone, own, condition.Hint ?? offered?.Hint, changes ? condition.Command ?? offered?.Command : null);
		}

		void Doors(TabletopBoard board)
		{
			var sides = board.Ground.Sides.Where(side => side.Value.Kind == WorldGroundSideKind.Lock || side.Value.Secret).Select(side => side.Key)
				.Concat(stage.Doors.Select(door => (door.X, door.Y, door.Dx, door.Dy)));
			foreach (var (x, y, dx, dy) in sides.Select(side => TabletopDoor.Key(side.Item1, side.Item2, side.Item3, side.Item4)).Distinct())
			{
				if (board.Door(x, y, dx, dy) is not { } state || (!runs && state == TabletopDoorState.Secret)) continue;
				if (seen.Squares is { } squares && !squares.Contains((x, y)) && !squares.Contains((x + dx, y + dy))) continue;
				doors[(x, y, dx, dy)] = new DoorView(x, y, dx, dy, TabletopSides.Letter(board.Ground.Space, dx, dy), state.ToString().ToLowerInvariant(), board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Lock);
			}
		}

		void Walls(TabletopBoard board, int x, int y)
		{
			foreach (var ((atX, atY, dx, dy), side) in board.Ground.Sides)
			{
				if (side.Kind != WorldGroundSideKind.Wall || Math.Abs(atX - x) > WallsNear || Math.Abs(atY - y) > WallsNear) continue;
				var (keyX, keyY, keyDx, keyDy) = TabletopDoor.Key(atX, atY, dx, dy);
				if (board.Ground.Place(keyX, keyY) is not null && board.Ground.Place(keyX + keyDx, keyY + keyDy) is not null) walls.Add(new WallView(keyX, keyY, keyDx, keyDy, TabletopSides.Letter(board.Ground.Space, keyDx, keyDy)));
			}
		}
	}

	/// <summary>What a token can do from where it stands.</summary>
	public async ValueTask<ChoiceView?> ChoiceAsync(TabletopStage stage, TabletopToken token, TabletopReader reader, CancellationToken cancellationToken = default)
	{
		if (await grounds.AroundAsync(stage, token.X, token.Y, cancellationToken) is not { } board) return null;
		var runs = await reader.RunsAsync(stage);
		var sized = await service.SizedAsync(stage, token);
		var passes = await grounds.PassesAsync(stage, board, token.Character is { } character ? await rules.ObjectAsync(character, cancellationToken) : null, cancellationToken);
		var turn = runs || !stage.InTurns || stage.Turn == token.Id;
		var reach = turn ? board.Reach(token.X, token.Y, sized.Size ?? 1, stage.InTurns ? await service.LeftAsync(stage, token) : FreeReach, runs, passes) : new Dictionary<(int X, int Y), TabletopStep> { [(token.X, token.Y)] = new(0, (token.X, token.Y)) };
		var seen = await reader.SeenAsync(stage, cancellationToken);
		// A player is shown the walks they can see the whole of: the others would give away what is round the corner.
		var shown = new HashSet<(int X, int Y)>();
		foreach (var (at, step) in reach.OrderBy(step => step.Value.Cost))
		{
			if (at == (token.X, token.Y) || (shown.Contains(step.From) && seen.Squares?.Contains(at) != false)) shown.Add(at);
		}
		var squares = reach.Where(step => shown.Contains(step.Key)).OrderBy(step => step.Value.Cost).Select((step, at) => (step.Key, step.Value, at)).ToList();
		var index = squares.ToDictionary(step => step.Key, step => step.at);

		var from = await sight.FromAsync(stage, sized, cancellationToken);
		var diagonal = await rules.DiagonalAsync(stage, cancellationToken);
		var others = new List<OtherView>();
		foreach (var other in stage.Tokens.Where(each => each.Id != token.Id && seen.Tokens.Contains(each.Id)))
		{
			var there = await service.SizedAsync(stage, other);
			others.Add(new OtherView(other.Id, TabletopBoard.Distance(board.Ground.Space, diagonal, sized, there), !stage.Sight || there.Squares().Any(from.Contains)));
		}

		var targets = string.Join(", ", token.Targets.Select(stage.Token).OfType<TabletopToken>().Where(each => seen.Tokens.Contains(each.Id)).Select(each => TabletopService.Typed(each.Name)));
		var actions = (reader.Who is { } who ? await rules.ActionsAsync(stage, token, who, cancellationToken) : []).Select(action => new ActionView(action.Label,
			Placeholder().Replace(action.Command, found => found.Value switch
			{
				"<token>" => TabletopService.Typed(token.Name),
				"<targets>" => targets,
				"<stage>" => stage.Address,
				_ => stage.AddressOf(token),
			}), action.Icon, action.Tone, action.Hint, action.NeedsTarget));
		return new ChoiceView(token.Id, [.. squares.Select(step => (int[])[step.Key.X, step.Key.Y, (int)Math.Round(step.Value.Cost * 100), index[step.Value.From]])], others, [.. actions]);
	}

	/// <summary>The amounts one press changes a bar by, when whoever brings it names none.</summary>
	private static readonly double[] UsualSteps = [1, 5];

	private static double[] Steps(string? steps) => steps is null ? UsualSteps : [.. steps.Split(' ').Select(step => double.Parse(step, System.Globalization.CultureInfo.InvariantCulture))];

	/// <summary>What stands for names and addresses in a button's command. All are filled in at once, so a name that holds one is left as it is.</summary>
	[GeneratedRegex("<token>|<targets>|<stage>|<address>")]
	private static partial Regex Placeholder();

	/// <summary>How far a token's walks are drawn while nobody takes turns. It may go further, square by square.</summary>
	private const double FreeReach = 12;

	private async ValueTask<string> NameAsync(string objid) => (await rules.ObjectAsync(objid))?.Object().Name ?? "";

	private static List<int[]> Runs(IReadOnlySet<(int X, int Y)> squares)
	{
		var runs = new List<int[]>();
		foreach (var (x, y) in squares.OrderBy(at => at.Y).ThenBy(at => at.X))
		{
			if (runs.Count > 0 && runs[^1] is var last && last[0] == y && last[2] == x - 1) last[2] = x;
			else runs.Add([y, x, x]);
		}
		return runs;
	}
}
