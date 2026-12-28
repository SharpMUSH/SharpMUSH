using System.Collections.Concurrent;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Rules;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// Reads the ground round a square, large enough for a token there to walk and look as far as any does. Squares near each other share
/// one read, which is kept for a few seconds: a map painted during a game shows soon, and a turn does not read it ten times.
/// </summary>
public sealed class TabletopGrounds(IWorldGround world, TabletopRuleBook rules, TimeProvider clock)
{
	private const int Block = 32;
	private const int Reach = 46;
	private const int MostKept = 64;
	private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);

	private readonly ConcurrentDictionary<(string Map, int Level, string? Reality, int X, int Y), (DateTimeOffset Until, WorldGround? Ground)> _read = new();

	/// <summary>The ground round (x, y) with the tabletop's doors on it; null when the map is no stored map any more.</summary>
	public async ValueTask<TabletopBoard?> AroundAsync(TabletopStage stage, int x, int y, CancellationToken cancellationToken = default)
	{
		if (await GroundAsync(stage, x, y, cancellationToken) is not { } ground) return null;
		var costs = await rules.CostsAsync(stage, ground.Places.Values.Select(place => place.Type).Distinct(), cancellationToken);
		return new TabletopBoard(ground, stage.Doors, costs, await rules.DiagonalAsync(stage, cancellationToken));
	}

	private async ValueTask<WorldGround?> GroundAsync(TabletopStage stage, int x, int y, CancellationToken cancellationToken)
	{
		var (left, bottom) = ((int)Math.Floor(x / (double)Block) * Block, (int)Math.Floor(y / (double)Block) * Block);
		var key = (stage.Map, stage.Level, stage.Reality, left, bottom);
		var now = clock.GetUtcNow();
		if (_read.TryGetValue(key, out var kept) && kept.Until > now) return kept.Ground;
		var ground = await rules.ObjectAsync(stage.Map, cancellationToken) is { } map
			? await world.ReadAsync(map, new MapWindow(stage.Level, left - Reach, bottom - Reach, left + Block + Reach - 1, bottom + Block + Reach - 1), stage.Reality, cancellationToken)
			: null;
		if (_read.Count >= MostKept)
			foreach (var old in _read.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key)) _read.TryRemove(old, out _);
		_read[key] = (now + Fresh, ground);
		return ground;
	}

	/// <summary>
	/// The locks between kinds of land near (x, y) that <paramref name="mover"/> passes. A token nobody but the storyteller plays
	/// passes none.
	/// </summary>
	public async ValueTask<Func<string, bool>> PassesAsync(TabletopStage stage, TabletopBoard board, AnySharpObject? mover, CancellationToken cancellationToken = default)
	{
		var passed = new HashSet<string>();
		if (mover is not null && board.Ground.Locks.Count > 0 && await rules.ObjectAsync(stage.Map, cancellationToken) is { } map)
		{
			foreach (var key in board.Ground.Locks.Values.Select(gate => gate.Key).Distinct())
			{
				if (await world.PassesAsync(map, key, mover)) passed.Add(key);
			}
		}
		return passed.Contains;
	}

	/// <summary>
	/// Whether <paramref name="opener"/> passes the map's own lock on a side. A key that lets everyone through is no lock: when such a door is locked,
	/// the storyteller locked it.
	/// </summary>
	public async ValueTask<bool> UnlocksAsync(TabletopStage stage, WorldGroundSide side, AnySharpObject opener) =>
		side.Key is { } key and not WorldGround.AnyoneKey && await rules.ObjectAsync(stage.Map) is { } map && await world.PassesAsync(map, key, opener);
}
