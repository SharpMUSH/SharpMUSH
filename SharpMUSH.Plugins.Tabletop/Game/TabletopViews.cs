using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.Tabletop.View;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>What the browser is sent: a tabletop, and what a chosen token can do, as one reader may see them.</summary>
public sealed class TabletopViews(TabletopService service, TabletopSight sight, TabletopGrounds grounds, TabletopRuleBook rules)
{
	/// <summary>How far round a token the storyteller is offered walls to put doors in.</summary>
	private const int WallsNear = 12;

	public async ValueTask<TabletopView> ViewAsync(TabletopGame game, AnySharpObject reader, CancellationToken cancellationToken = default)
	{
		var who = reader.Object().DBRef;
		var runs = await service.RunsAsync(reader, game);
		var seen = await sight.SeenAsync(game, who, runs, cancellationToken);
		var tokens = new List<TokenView>();
		foreach (var token in game.Tokens.Where(token => seen.Tokens.Contains(token.Id))) tokens.Add(await TokenAsync(token));

		var doors = new Dictionary<(int X, int Y, int Dx, int Dy), DoorView>();
		var walls = new HashSet<WallView>();
		var boards = new HashSet<WorldGround>();
		var space = Library.API.MapSpaces.Square;
		foreach (var (x, y) in game.Tokens.Where(token => seen.Tokens.Contains(token.Id)).Select(token => (token.X, token.Y)).DefaultIfEmpty((0, 0)))
		{
			if (await grounds.AroundAsync(game, x, y, cancellationToken) is not { } board) continue;
			space = board.Ground.Space;
			if (runs) Walls(board, x, y);
			if (boards.Add(board.Ground)) Doors(board);
		}

		return new TabletopView(game.Id, game.Name, game.Map, game.Level, runs, await NameAsync(game.Storyteller), game.Round,
			seen.Tokens.Contains(game.Turn ?? "") ? game.Turn : null, space, (await rules.DiagonalAsync(game, cancellationToken)).ToString().ToLowerInvariant(),
			game.Sight, tokens, [.. game.Order().Where(token => seen.Tokens.Contains(token.Id)).Select(token => token.Id)], [.. doors.Values],
			seen.Squares is { } squares ? Runs(squares) : null, [.. walls.Where(wall => !doors.ContainsKey((wall.X, wall.Y, wall.Dx, wall.Dy)))],
			runs ? rules.Problems(game.Id) : []);

		async ValueTask<TokenView> TokenAsync(TabletopToken token)
		{
			var sheet = await rules.SheetAsync(game, token, cancellationToken);
			var sized = await service.SizedAsync(game, token);
			var yours = runs || await service.PlaysAsync(reader, token);
			return new TokenView(token.Id, token.Name, token.X, token.Y, sized.Size, yours, token.Hidden, token.Picture ?? sheet.Picture ?? await rules.PortraitAsync(token, cancellationToken), token.Tone,
				game.InTurns && yours ? await service.LeftAsync(game, token) : null,
				[.. Merged(sheet.Bars, token.Bars, bar => bar.Name).Select(bar => new BarView(bar.Name, bar.Value, bar.Max, bar.Tone))],
				[.. Merged(sheet.Conditions, token.Conditions, condition => condition.Name).Select(condition => new ConditionView(condition.Name, condition.Icon, condition.Tone))],
				[.. token.Targets.Where(seen.Tokens.Contains)]);
		}

		void Doors(TabletopBoard board)
		{
			var sides = board.Ground.Sides.Where(side => side.Value.Kind == WorldGroundSideKind.Lock).Select(side => side.Key)
				.Concat(game.Doors.Select(door => (door.X, door.Y, door.Dx, door.Dy)));
			foreach (var (x, y, dx, dy) in sides.Select(side => TabletopDoor.Key(side.Item1, side.Item2, side.Item3, side.Item4)).Distinct())
			{
				if (board.Door(x, y, dx, dy) is not { } state || (!runs && state == TabletopDoorState.Secret)) continue;
				if (seen.Squares is { } squares && !squares.Contains((x, y)) && !squares.Contains((x + dx, y + dy))) continue;
				doors[(x, y, dx, dy)] = new DoorView(x, y, dx, dy, state.ToString().ToLowerInvariant(), board.Ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Lock);
			}
		}

		void Walls(TabletopBoard board, int x, int y)
		{
			foreach (var ((atX, atY, dx, dy), side) in board.Ground.Sides)
			{
				if (side.Kind != WorldGroundSideKind.Wall || Math.Abs(atX - x) > WallsNear || Math.Abs(atY - y) > WallsNear) continue;
				var (keyX, keyY, keyDx, keyDy) = TabletopDoor.Key(atX, atY, dx, dy);
				if (board.Ground.Place(keyX, keyY) is not null && board.Ground.Place(keyX + keyDx, keyY + keyDy) is not null) walls.Add(new WallView(keyX, keyY, keyDx, keyDy));
			}
		}
	}

	/// <summary>What a token can do from where it stands.</summary>
	public async ValueTask<ChoiceView?> ChoiceAsync(TabletopGame game, TabletopToken token, AnySharpObject reader, CancellationToken cancellationToken = default)
	{
		if (await grounds.AroundAsync(game, token.X, token.Y, cancellationToken) is not { } board) return null;
		var runs = await service.RunsAsync(reader, game);
		var sized = await service.SizedAsync(game, token);
		var passes = await grounds.PassesAsync(game, board, token.Character is { } character ? await rules.ObjectAsync(character, cancellationToken) : null, cancellationToken);
		var turn = runs || !game.InTurns || game.Turn == token.Id;
		var reach = turn ? board.Reach(token.X, token.Y, sized.Size, game.InTurns ? await service.LeftAsync(game, token) : FreeReach, runs, passes) : new Dictionary<(int X, int Y), TabletopStep> { [(token.X, token.Y)] = new(0, (token.X, token.Y)) };
		var seen = await sight.SeenAsync(game, reader.Object().DBRef, runs, cancellationToken);
		// A player is shown the walks they can see the whole of: the others would give away what is round the corner.
		var shown = new HashSet<(int X, int Y)>();
		foreach (var (at, step) in reach.OrderBy(step => step.Value.Cost))
		{
			if (at == (token.X, token.Y) || (shown.Contains(step.From) && seen.Squares?.Contains(at) != false)) shown.Add(at);
		}
		var squares = reach.Where(step => shown.Contains(step.Key)).OrderBy(step => step.Value.Cost).Select((step, at) => (step.Key, step.Value, at)).ToList();
		var index = squares.ToDictionary(step => step.Key, step => step.at);

		var from = await sight.FromAsync(game, sized, cancellationToken);
		var diagonal = await rules.DiagonalAsync(game, cancellationToken);
		var others = new List<OtherView>();
		foreach (var other in game.Tokens.Where(each => each.Id != token.Id && seen.Tokens.Contains(each.Id)))
		{
			var there = await service.SizedAsync(game, other);
			others.Add(new OtherView(other.Id, TabletopBoard.Distance(board.Ground.Space, diagonal, sized, there), !game.Sight || there.Squares().Any(from.Contains)));
		}

		var targets = string.Join(", ", token.Targets.Select(game.Token).OfType<TabletopToken>().Where(each => seen.Tokens.Contains(each.Id)).Select(each => TabletopService.Typed(each.Name)));
		var actions = (await rules.ActionsAsync(game, token, reader, cancellationToken)).Select(action => new ActionView(action.Label,
			action.Command.Replace("<token>", TabletopService.Typed(token.Name)).Replace("<targets>", targets), action.Icon, action.Tone, action.Hint, action.NeedsTarget));
		return new ChoiceView(token.Id, [.. squares.Select(step => (int[])[step.Key.X, step.Key.Y, (int)Math.Round(step.Value.Cost * 100), index[step.Value.From]])], others, [.. actions]);
	}

	/// <summary>How far a token's walks are drawn while nobody takes turns. It may go further, square by square.</summary>
	private const double FreeReach = 12;

	private async ValueTask<string> NameAsync(string objid) => (await rules.ObjectAsync(objid))?.Object().Name ?? "";

	/// <summary>What the rules say, with what the storyteller set in place of anything of the same name, and after it.</summary>
	private static IEnumerable<T> Merged<T>(IEnumerable<T> rules, IEnumerable<T> own, Func<T, string> name)
	{
		var set = own.ToDictionary(name, StringComparer.OrdinalIgnoreCase);
		foreach (var each in rules) yield return set.Remove(name(each), out var instead) ? instead : each;
		foreach (var each in set.Values) yield return each;
	}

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
