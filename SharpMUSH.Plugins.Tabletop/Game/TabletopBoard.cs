using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>How a corner step on a square map is paid for.</summary>
public enum TabletopDiagonal
{
	/// <summary>Like any other step.</summary>
	One,

	/// <summary>Every second one of a walk costs two.</summary>
	Alternate,

	/// <summary>There are none: a walk turns at right angles.</summary>
	None,
}

/// <summary>A square a token can walk to: what the way there costs, and the square before it on that way.</summary>
public readonly record struct TabletopStep(double Cost, (int X, int Y) From);

/// <summary>
/// The ground a tabletop's tokens walk on and see across: the map's own places and sides, with the tabletop's doors over them.
/// </summary>
/// <param name="ground">The map's ground.</param>
/// <param name="doors">The tabletop's doors.</param>
/// <param name="cost">How many squares a place of a kind of land counts as.</param>
/// <param name="diagonal">How corner steps are paid for.</param>
public sealed class TabletopBoard(WorldGround ground, IEnumerable<TabletopDoor> doors, IReadOnlyDictionary<string, double> cost, TabletopDiagonal diagonal)
{
	/// <summary>The most a walk is followed for, in squares.</summary>
	public const double FurthestWalk = 40;

	/// <summary>The furthest a token sees.</summary>
	public const int FurthestSight = 40;

	private static readonly (int Dx, int Dy)[] SquareSides = [(0, 1), (1, 0), (0, -1), (-1, 0)];
	private static readonly (int Dx, int Dy)[] SquareCorners = [(1, 1), (1, -1), (-1, -1), (-1, 1)];
	private static readonly (int Dx, int Dy)[] HexSides = [(0, 1), (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1)];

	private readonly Dictionary<(int X, int Y, int Dx, int Dy), TabletopDoorState> _doors =
		doors.ToDictionary(door => (door.X, door.Y, door.Dx, door.Dy), door => door.State);
	private MapSight? _sight;

	public WorldGround Ground => ground;
	private bool Hex => MapSpaces.IsHex(ground.Space);

	/// <summary>The steps through a place's sides, in the map's coordinates.</summary>
	public static IReadOnlyList<(int Dx, int Dy)> Sides(string space) => MapSpaces.IsHex(space) ? HexSides : SquareSides;

	/// <summary>
	/// How the door on a side stands; null when there is none. A side the map locks is a locked door until somebody opens it, or a closed one when its key
	/// lets everyone through. A secret door of the map is one here too.
	/// </summary>
	public TabletopDoorState? Door(int x, int y, int dx, int dy) =>
		_doors.TryGetValue(TabletopDoor.Key(x, y, dx, dy), out var state) ? state
			: ground.Side(x, y, dx, dy) switch
			{
				{ Kind: WorldGroundSideKind.Lock, Key: WorldGround.AnyoneKey } => TabletopDoorState.Closed,
				{ Kind: WorldGroundSideKind.Lock } => TabletopDoorState.Locked,
				{ Secret: true } => TabletopDoorState.Secret,
				_ => null,
			};

	/// <summary>What can be seen: a shut door hides what is behind it, and an open one does not.</summary>
	public MapSight Sight => _sight ??= ground.Sight((x, y, dx, dy) => Door(x, y, dx, dy) switch
	{
		TabletopDoorState.Open => false,
		TabletopDoorState.Closed or TabletopDoorState.Secret => true,
		// A side the map locks hides the view or doesn't, as the map says; a door the storyteller locked is a door.
		TabletopDoorState.Locked => ground.Side(x, y, dx, dy).Kind == WorldGroundSideKind.Lock ? null : true,
		_ => null,
	});

	/// <summary>What a place costs to enter; 1 for one the rules say nothing of.</summary>
	public double Cost(int x, int y) => ground.Place(x, y) is { } place ? cost.GetValueOrDefault(place.Type, 1) : 1;

	/// <summary>Why nobody can stand at (x, y); null when somebody can.</summary>
	/// <param name="told">Whether they may know of places the map hides.</param>
	public string? Refuses(int x, int y, bool told) => ground.Place(x, y) switch
	{
		null => "There is nothing there to stand on.",
		{ Hidden: true } when !told => "There is nothing there to stand on.",
		{ Closed: { } closed } => closed,
		_ => null,
	};

	/// <summary>Why a mover of one square cannot take the step (dx, dy) through one side; null when they can.</summary>
	/// <param name="passes">Whether they pass a lock between two kinds of land, by its key.</param>
	private string? Blocked(int x, int y, int dx, int dy, bool told, Func<string, bool> passes)
	{
		if (Refuses(x + dx, y + dy, told) is { } refusal) return refusal;
		var side = ground.Side(x, y, dx, dy);
		switch (Door(x, y, dx, dy))
		{
			case TabletopDoorState.Closed: return "The door is closed.";
			case TabletopDoorState.Locked: return side.Reason ?? "The door is locked.";
			case TabletopDoorState.Secret: return side.Reason ?? "There is a wall in the way.";
			case null when side.Kind == WorldGroundSideKind.Wall: return side.Reason ?? "There is a wall in the way.";
		}
		return ground.Place(x, y) is { } from && ground.Place(x + dx, y + dy) is { } to && ground.Lock(from.Type, to.Type) is { } gate && !passes(gate.Key)
			? gate.Reason ?? $"You can't go into {to.Label} from there."
			: null;
	}

	/// <summary>
	/// Why a mover cannot take the step (dx, dy); null when they can. A corner step goes round the corner one way or the other, and a
	/// mover of several squares goes that way whole.
	/// </summary>
	public string? Blocked(int x, int y, int dx, int dy, int size, bool told, Func<string, bool> passes)
	{
		if (Hex || dx == 0 || dy == 0) return Straight(x, y, dx, dy);
		return (Straight(x, y, dx, 0) ?? Straight(x + dx, y, 0, dy)) is { } why && (Straight(x, y, 0, dy) ?? Straight(x, y + dy, dx, 0)) is not null ? why : null;

		string? Straight(int fromX, int fromY, int stepX, int stepY)
		{
			for (var right = 0; right < size; right++)
				for (var up = 0; up < size; up++)
					if (Blocked(fromX + right, fromY + up, stepX, stepY, told, passes) is { } refusal) return refusal;
			return Split(fromX + stepX, fromY + stepY, size) ? "There is no room for it there." : null;
		}
	}

	/// <summary>Whether a wall or a shut door would run through a mover of several squares at (x, y).</summary>
	private bool Split(int x, int y, int size)
	{
		if (size == 1) return false;
		for (var right = 0; right < size; right++)
		{
			for (var up = 0; up < size; up++)
			{
				foreach (var (dx, dy) in Sides(ground.Space))
				{
					if (right + dx < 0 || right + dx >= size || up + dy < 0 || up + dy >= size) continue;
					if (Door(x + right, y + up, dx, dy) switch
					{
						TabletopDoorState.Open => false,
						null => ground.Side(x + right, y + up, dx, dy).Kind == WorldGroundSideKind.Wall,
						_ => true,
					}) return true;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Every square a mover at (x, y) can walk to for at most <paramref name="budget"/>, each with the cheapest way there. The square
	/// they stand on is among them, at no cost.
	/// </summary>
	public IReadOnlyDictionary<(int X, int Y), TabletopStep> Reach(int x, int y, int size, double budget, bool told, Func<string, bool> passes)
	{
		budget = Math.Min(budget, FurthestWalk);
		var found = new Dictionary<(int X, int Y), TabletopStep> { [(x, y)] = new(0, (x, y)) };
		// With every second corner step dearer, a square reached after an odd number of them is another state than after an even one.
		var best = new Dictionary<(int X, int Y, bool Odd), double> { [(x, y, false)] = 0 };
		var queue = new PriorityQueue<(int X, int Y, bool Odd), double>();
		queue.Enqueue((x, y, false), 0);
		while (queue.TryDequeue(out var at, out var spent))
		{
			if (spent > best[at]) continue;
			foreach (var (dx, dy) in Steps())
			{
				var corner = !Hex && dx != 0 && dy != 0;
				if (Blocked(at.X, at.Y, dx, dy, size, told, passes) is not null) continue;
				var step = StepCost(at.X + dx, at.Y + dy, size) * (corner && at.Odd ? 2 : 1);
				var next = (X: at.X + dx, Y: at.Y + dy, Odd: at.Odd ^ (corner && diagonal == TabletopDiagonal.Alternate));
				var total = spent + step;
				if (total > budget || TooFar(next.X - x, next.Y - y) || (best.TryGetValue(next, out var known) && known <= total)) continue;
				best[next] = total;
				if (!found.TryGetValue((next.X, next.Y), out var old) || total < old.Cost) found[(next.X, next.Y)] = new(total, (at.X, at.Y));
				queue.Enqueue(next, total);
			}
		}
		return found;
	}

	/// <summary>Whether a place is further off than any walk leads, however little its ground costs: the ground is read that far and no further.</summary>
	public static bool TooFar(int dx, int dy) => Math.Max(Math.Abs(dx), Math.Abs(dy)) > FurthestWalk;

	private IEnumerable<(int Dx, int Dy)> Steps() => Hex ? HexSides : diagonal == TabletopDiagonal.None ? SquareSides : SquareSides.Concat(SquareCorners);

	private double StepCost(int x, int y, int size)
	{
		var most = 0d;
		for (var right = 0; right < size; right++)
			for (var up = 0; up < size; up++) most = Math.Max(most, Cost(x + right, y + up));
		return most;
	}

	/// <summary>How far apart two squares are, as the rules count corner steps, whatever stands between.</summary>
	public static double Distance(string space, TabletopDiagonal diagonal, int dx, int dy)
	{
		if (MapSpaces.IsHex(space)) return MapSight.Distance(space, dx, dy);
		var (across, along) = (Math.Abs(dx), Math.Abs(dy));
		return diagonal switch
		{
			TabletopDiagonal.None => across + along,
			TabletopDiagonal.Alternate => Math.Max(across, along) + Math.Floor(Math.Min(across, along) / 2d),
			_ => Math.Max(across, along),
		};
	}

	/// <summary>How far apart two tokens are: between the nearest of their squares.</summary>
	public static double Distance(string space, TabletopDiagonal diagonal, TabletopToken one, TabletopToken other) =>
		one.Squares().Min(from => other.Squares().Min(to => Distance(space, diagonal, to.X - from.X, to.Y - from.Y)));

	/// <summary>The squares a token sees.</summary>
	public HashSet<(int X, int Y)> Seen(TabletopToken token, int range)
	{
		var seen = new HashSet<(int X, int Y)>();
		foreach (var (x, y) in token.Squares()) seen.UnionWith(Sight.From(x, y, Math.Clamp(range, 0, FurthestSight)));
		// Off the edge of the map there is nothing to see.
		seen.RemoveWhere(at => Ground.Place(at.X, at.Y) is null);
		seen.UnionWith(token.Squares());
		return seen;
	}

	/// <summary>A number as everyone reads it: <c>1.5</c>, <c>6</c>.</summary>
	public static string Text(double number) => number.ToString("0.##", CultureInfo.InvariantCulture);
}
