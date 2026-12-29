using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Common;

/// <summary><inheritdoc cref="IWorldGround"/></summary>
public sealed class WorldGroundReader(WorldStore store, IAttributeService attributes, IBooleanExpressionParser keys, ILockService locks) : IWorldGround
{
	public async ValueTask<WorldGround?> ReadAsync(AnySharpObject map, MapWindow window, string? reality = null, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfGreaterThan(window.Cells, WorldGround.MostPlaces, nameof(window));
		var (level, left, bottom, right, top) = window;
		var land = new WorldLand(map.Object().DBRef, reality);
		if (store.Map(land) is not { } record || record.Space == MapSpaces.Graph) return null;

		var legend = new WorldLegend(attributes, map, reality);
		var view = new WorldView(store, land, record, true, new WorldLevels(level, level), left, bottom, right, top, true);
		var places = new Dictionary<(int X, int Y), WorldGroundPlace>();
		var sight = new Dictionary<(int X, int Y), MapSightPlace>();
		for (var y = bottom; y <= top; y++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			for (var x = left; x <= right; x++)
			{
				var at = new WorldPosition(x, y, level);
				if (record.Type(view.Cell(at).Terrain) is not { } type) continue;
				var terrain = await legend.TerrainAsync(type);
				var seen = await legend.SightAsync(type);
				if (view.Detail(at).Level is { } height) seen = seen with { Height = height };
				sight[(x, y)] = seen;
				places[(x, y)] = new WorldGroundPlace(type, terrain.Label, terrain.Closed, seen.Height,
					WorldPlaceData.Hidden(WorldPlaceData.Parse(view.Place(at)?.Data)), terrain.Glyph);
			}
		}

		var rules = await legend.SightRulesAsync();
		var sides = new Dictionary<(int X, int Y, int Dx, int Dy), WorldGroundSide>();
		var between = new HashSet<(string From, string To)>();
		foreach (var ((x, y), place) in places)
		{
			foreach (var side in WorldGrid.Sides(record.Space).Where(side => side is not (WorldSide.Up or WorldSide.Down)))
			{
				var (dx, dy, _) = WorldGrid.Step(side);
				if (Side(view, new WorldPosition(x, y, level), side, rules) is var found && found != default) sides[(x, y, dx, dy)] = found;
				if (places.TryGetValue((x + dx, y + dy), out var next)) between.Add((place.Type, next.Type));
			}
		}

		var gates = new Dictionary<(string From, string To), WorldGroundLock>();
		foreach (var (from, to) in between)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (await legend.LockAsync(to, from) is { } gate) gates[(from, to)] = new WorldGroundLock(gate.Key, gate.Reason);
		}
		return new WorldGround(record.Space, places, sides, gates, sight);
	}

	private static WorldGroundSide Side(WorldView view, WorldPosition at, WorldSide side, (string? Wall, string? Lock) rules)
	{
		var (x, y, z, owned, flipped) = WorldGrid.Owner(at.X, at.Y, at.Z, side);
		var owner = new WorldPosition(x, y, z);
		var edge = WorldGrid.Edge(view.Cell(owner).Edges, owned);
		var letter = WorldGrid.Letter(owned);
		var kind = (flipped ? WorldGrid.Flip(edge) : edge) switch
		{
			WorldEdge.Wall or WorldEdge.OneWayIn => WorldGroundSideKind.Wall,
			WorldEdge.Lock => WorldGroundSideKind.Lock,
			_ => WorldGroundSideKind.Open,
		};
		var kept = view.Place(owner);
		return new WorldGroundSide(kind, kind == WorldGroundSideKind.Open ? null : kept?.Reasons?.GetValueOrDefault(letter),
			kind == WorldGroundSideKind.Lock ? kept?.Keys?.GetValueOrDefault(letter) ?? "" : null, view.Shut(at, side, rules))
		{ Secret = edge == WorldEdge.Wall && kept?.Secrets?.Contains(letter) == true };
	}

	public async ValueTask<bool> PassesAsync(AnySharpObject map, string key, AnySharpObject mover)
	{
		if (string.IsNullOrWhiteSpace(key)) return false;
		if (keys.IsBound(key)) return await locks.Evaluate(key, map, mover);
		return await keys.BindAsync(key, map) is string bound && await locks.Evaluate(bound, map, mover);
	}
}
