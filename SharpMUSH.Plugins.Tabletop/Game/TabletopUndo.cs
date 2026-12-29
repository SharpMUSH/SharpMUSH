using System.Collections.Concurrent;
using System.Collections.Immutable;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// What the storytellers did lately, so that each can take their own last change on a stage back. It is kept in memory: a restart forgets it.
/// Taking a change back leaves alone what others did since, and what it can't leave alone it refuses.
/// </summary>
public sealed class TabletopUndo
{
	/// <summary>The most changes one tabletop remembers.</summary>
	public const int Most = 50;

	/// <summary>What one command changed, which may be many things.</summary>
	/// <param name="Doer">The objid of the storyteller.</param>
	/// <param name="Entry">What ran the command; null when that isn't known, and every change is a step of its own.</param>
	/// <param name="Secret">Whether only the storytellers could see that anything changed.</param>
	/// <param name="Changes">The tabletop before and after each change, the first one first.</param>
	public sealed record Step(string Doer, object? Entry, bool Secret, ImmutableArray<(TabletopGame Before, TabletopGame After)> Changes);

	private readonly ConcurrentDictionary<string, ImmutableList<Step>> _steps = new();

	/// <summary>Remembers a change, as a part of the last step when the same command made both.</summary>
	public void Add(string doer, object? entry, bool secret, TabletopGame before, TabletopGame after)
	{
		if (!after.Stages.Any(stage => Differs(before.Stage(stage.Id), stage))) return;
		_steps.AddOrUpdate(after.Id, _ => [new Step(doer, entry, secret, [(before, after)])], (_, known) =>
		{
			if (entry is not null && known[^1] is var last && last.Doer == doer && ReferenceEquals(last.Entry, entry))
				return known.SetItem(known.Count - 1, last with { Secret = last.Secret && secret, Changes = last.Changes.Add((before, after)) });
			var steps = known.Add(new Step(doer, entry, secret, [(before, after)]));
			return steps.Count > Most ? steps.RemoveAt(0) : steps;
		});
	}

	/// <summary>The last thing someone did on a stage; null when there is nothing left to take back.</summary>
	public Step? Last(string game, string stage, string doer) => (_steps.GetValueOrDefault(game) ?? [])
		.FindLast(step => step.Doer == doer && step.Changes.Any(change => Differs(change.Before.Stage(stage), change.After.Stage(stage))));

	public void Remove(string game, Step step)
	{
		if (!_steps.TryGetValue(game, out var known)) return;
		var left = known.Remove(step);
		if (left.IsEmpty) _steps.TryRemove(game, out _);
		else _steps[game] = left;
	}

	/// <summary>A tabletop is over.</summary>
	public void Drop(string game) => _steps.TryRemove(game, out _);

	/// <summary>The tabletop as it is <paramref name="now"/> without what a step did, or why that can't be.</summary>
	public static Result<TabletopGame> Without(Step step, TabletopGame now)
	{
		foreach (var (before, after) in step.Changes.Reverse())
		{
			foreach (var then in after.Stages)
			{
				if (before.Stage(then.Id) is not { } was || !Differs(was, then)) continue;
				if (now.Stage(then.Id) is not { } stage) return new Error<string>($"The stage {then.Name} is gone.");
				switch (Without(was, then, stage))
				{
					case Error<string> error: return error;
					case TabletopStage undone: now = now.With(undone); break;
				}
			}
		}
		return now;
	}

	/// <summary>Whether a stage's tokens, doors or turns are others: that is what can be taken back. A stage that is new or gone is not.</summary>
	private static bool Differs(TabletopStage? before, TabletopStage? after) => before is not null && after is not null
		&& ((before.Turn, before.Round) != (after.Turn, after.Round) || !before.Doors.SequenceEqual(after.Doors) || before.Tokens.Length != after.Tokens.Length
			|| after.Tokens.Any(token => before.Token(token.Id) is not { } was || !Same(was, token)));

	private static bool Same(TabletopToken one, TabletopToken other) => one == other
		|| (one with { Bars = other.Bars, Conditions = other.Conditions, Targets = other.Targets } == other
			&& one.Bars.SequenceEqual(other.Bars) && one.Conditions.SequenceEqual(other.Conditions) && one.Targets.SequenceEqual(other.Targets));

	private static Result<TabletopStage> Without(TabletopStage before, TabletopStage after, TabletopStage now)
	{
		var tokens = now.Tokens;
		foreach (var id in after.Tokens.Concat(before.Tokens).Select(token => token.Id).Distinct())
		{
			var there = now.Token(id);
			switch (before.Token(id), after.Token(id))
			{
				case (null, not null):
					tokens = tokens.RemoveAll(token => token.Id == id);
					break;
				case ({ } was, null) when there is null:
					if (was.Character is { } character && tokens.FirstOrDefault(token => token.Character == character) is { } other) return new Error<string>($"{other.Name} is on this stage already.");
					if (tokens.Length >= TabletopService.MostTokens) return new Error<string>($"A stage holds {TabletopService.MostTokens} tokens.");
					tokens = tokens.Add(was with { Name = TabletopService.Numbered(tokens, was.Name) });
					break;
				case ({ } was, { } then) when !Same(was, then):
					if (there is null) return new Error<string>($"{then.Name} is not on this stage any more.");
					switch (Without(was, then, there))
					{
						case Error<string> error: return error;
						case TabletopToken undone: tokens = tokens.Replace(there, undone); break;
					}
					break;
			}
		}

		var doors = now.Doors;
		foreach (var side in after.Doors.Concat(before.Doors).Select(Side).Distinct())
		{
			var (was, then, stands) = (Door(before, side), Door(after, side), Door(now, side));
			if (!Merge(was, then, stands, out var state)) return new Error<string>($"The door at {side.X},{side.Y} was changed since.");
			if (state == stands) continue;
			doors = doors.RemoveAll(door => Side(door) == side);
			if (state is { } again) doors = doors.Add(new TabletopDoor(side.X, side.Y, side.Dx, side.Dy, again));
		}

		if (!Merge((before.Turn, before.Round), (after.Turn, after.Round), (now.Turn, now.Round), out var turns)) return new Error<string>("The turn has moved on since.");
		if (turns.Turn is not null && tokens.All(token => token.Id != turns.Turn)) return new Error<string>("The token whose turn it was is gone.");
		// A token taken off while there were turns comes back to a stage without them.
		if (turns.Round == 0) tokens = [.. tokens.Select(token => token.Order is null && token.Moved == 0 ? token : token with { Order = null, Moved = 0 })];
		return now with { Tokens = [.. tokens.Select(token => token with { Targets = [.. token.Targets.Where(target => tokens.Any(each => each.Id == target))] })], Doors = doors, Turn = turns.Turn, Round = turns.Round };

		static (int X, int Y, int Dx, int Dy) Side(TabletopDoor door) => (door.X, door.Y, door.Dx, door.Dy);
		static TabletopDoorState? Door(TabletopStage stage, (int, int, int, int) side) => stage.Doors.FirstOrDefault(door => Side(door) == side)?.State;
	}

	private static Result<TabletopToken> Without(TabletopToken before, TabletopToken after, TabletopToken now)
	{
		if (!Merge((before.X, before.Y), (after.X, after.Y), (now.X, now.Y), out var place)) return new Error<string>($"{now.Name} has moved since.");
		if (!Merge(before.Name, after.Name, now.Name, out var name) || !Merge(before.Character, after.Character, now.Character, out var character) || !Merge(before.Picture, after.Picture, now.Picture, out var picture)
			|| !Merge(before.Cutout, after.Cutout, now.Cutout, out var cutout) || !Merge(before.Scale, after.Scale, now.Scale, out var scale) || !Merge(before.Tone, after.Tone, now.Tone, out var tone)
			|| !Merge(before.Size, after.Size, now.Size, out var size) || !Merge(before.Hidden, after.Hidden, now.Hidden, out var hidden) || !Merge(before.Order, after.Order, now.Order, out var order)
			|| !Merge(before.Speed, after.Speed, now.Speed, out var speed) || !Merge(before.Range, after.Range, now.Range, out var range)
			|| !Merge(before.Bars, after.Bars, now.Bars, bar => bar.Name, out var bars) || !Merge(before.Conditions, after.Conditions, now.Conditions, condition => condition.Name, out var conditions))
			return new Error<string>($"{now.Name} was changed since.");
		return now with
		{
			X = place.X,
			Y = place.Y,
			Name = name,
			Character = character,
			Picture = picture,
			Cutout = cutout,
			Scale = scale,
			Tone = tone,
			Size = size,
			Hidden = hidden,
			Order = order,
			Speed = speed,
			Range = range,
			Bars = bars,
			Conditions = conditions,
			Moved = Math.Max(0, now.Moved - (after.Moved - before.Moved)),
			Targets = after.Targets.SequenceEqual(now.Targets) ? before.Targets : now.Targets,
		};
	}

	/// <summary>What a value is without a change from <paramref name="before"/> to <paramref name="after"/>; false when it was changed again since, to something else.</summary>
	private static bool Merge<T>(T before, T after, T now, out T without)
	{
		var same = EqualityComparer<T>.Default;
		without = same.Equals(before, after) || !same.Equals(now, after) ? now : before;
		return same.Equals(before, after) || same.Equals(now, after) || same.Equals(now, before);
	}

	/// <summary>The same for a list whose items have names, each by itself. What comes back keeps the place it had.</summary>
	private static bool Merge<T>(ImmutableArray<T> before, ImmutableArray<T> after, ImmutableArray<T> now, Func<T, string> name, out ImmutableArray<T> without) where T : class
	{
		without = now;
		foreach (var each in after.Concat(before).Select(name).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (!Merge(Of(before), Of(after), Of(now), out var item)) return false;
			if (item == Of(now)) continue;
			without = item is null ? without.Remove(Of(without)!) : Of(without) is { } old ? without.Replace(old, item) : without.Insert(Math.Clamp(before.IndexOf(item), 0, without.Length), item);

			T? Of(ImmutableArray<T> items) => items.FirstOrDefault(item => name(item).Equals(each, StringComparison.OrdinalIgnoreCase));
		}
		return true;
	}
}
