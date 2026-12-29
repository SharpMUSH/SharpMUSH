using System.Collections.Immutable;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop.Game;

public sealed partial class TabletopService
{
	/// <summary>The most things that taking a change back names one by one.</summary>
	private const int MostNamed = 6;

	/// <summary>Whether someone has done anything on a stage that can be taken back.</summary>
	public bool Undoes(AnySharpObject actor, TabletopStage stage) => undo.Last(stage.Tabletop, stage.Id, actor.Object().DBRef.ToString()) is not null;

	/// <summary>
	/// Takes back the last thing a storyteller did with the tokens, the doors or the turns of a stage. What others did since stays, and when it
	/// doesn't go together the change is refused.
	/// </summary>
	/// <returns>What it is like again.</returns>
	public async ValueTask<Result<string>> UndoAsync(AnySharpObject actor, TabletopStage at)
	{
		var said = new List<string>();
		return await ChangeAsync(actor, at.Tabletop, at.Id, async change =>
		{
			if (undo.Last(at.Tabletop, at.Id, change.Doer) is not { } step) return change.Refuse("There is nothing of yours to take back on this stage.");
			var before = change.Game;
			switch (TabletopUndo.Without(step, before))
			{
				case Error<string> error: return change.Refuse($"That can't be taken back. {error.Value}");
				case TabletopGame undone:
					(change.Undoes, change.Secret, change.Game) = (step, step.Secret, undone);
					foreach (var stage in undone.Stages) await RestoredAsync(change, before.Stage(stage.Id)!, stage, said);
					break;
			}
			return null;
		}) switch
		{
			Error<string> error => error,
			_ => string.Join(' ', said.Count > MostNamed ? said.Take(MostNamed).Append($"So are {said.Count - MostNamed} more.") : said.DefaultIfEmpty("It is as it was.")),
		};
	}

	/// <summary>Tells everyone who sees it, and the rules, what is as it was on one stage.</summary>
	private static async ValueTask RestoredAsync(Change change, TabletopStage before, TabletopStage stage, List<string> said)
	{
		foreach (var token in before.Tokens.Where(token => stage.Token(token.Id) is null))
		{
			change.Happened.Add(new TabletopAct(TabletopVerbs.Remove, change.Game, stage, token, change.Actor, []));
			await SayAsync($"{token.Name} is gone.", token);
		}
		foreach (var token in stage.Tokens)
		{
			var was = before.Token(token.Id);
			if (was is null)
			{
				change.Happened.Add(new TabletopAct(TabletopVerbs.Add, change.Game, stage, token, change.Actor, [new("to", Text(token.X, token.Y))]));
				await SayAsync($"{token.Name} is at {Text(token.X, token.Y)} again.", token);
			}
			else if ((was.X, was.Y) != (token.X, token.Y))
			{
				change.Happened.Add(new TabletopAct(TabletopVerbs.Place, change.Game, stage, token, change.Actor, [new("from", Text(was.X, was.Y)), new("to", Text(token.X, token.Y)), new("left", "")]));
				await SayAsync($"{token.Name} is at {Text(token.X, token.Y)} again.", token);
			}
			else if (!was.Bars.SequenceEqual(token.Bars) || !was.Conditions.SequenceEqual(token.Conditions) || was with { Bars = token.Bars, Conditions = token.Conditions, Moved = token.Moved, Targets = token.Targets } != token)
				said.Add($"{token.Name} is as before.");
		}
		if (!before.Doors.SequenceEqual(stage.Doors)) said.Add("The doors are as before.");
		if ((before.Turn, before.Round) == (stage.Turn, stage.Round)) return;
		if (stage.Token(stage.Turn) is not { } turn)
		{
			said.Add("Nobody takes turns.");
			await change.TellAsync("Turns are over. Everyone moves freely.", at: stage);
			return;
		}
		change.Happened.Add(new TabletopAct(TabletopVerbs.Turn, change.Game, stage, turn, change.Actor, [new("round", stage.Round.ToString())]));
		said.Add($"It is {turn.Name}'s turn again.");
		await change.TellAsync($"Round {stage.Round}. It is {turn.Name}'s turn again.", turn, drawn: true, also: turn.Character, at: stage);

		async ValueTask SayAsync(string text, TabletopToken token)
		{
			said.Add(text);
			await change.TellAsync(text, token, drawn: true, at: stage);
		}
	}
}
