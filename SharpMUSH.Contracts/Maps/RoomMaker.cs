using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// Makes the rooms and exits of a town or a building in a rectangle of cells on a map of rooms. Rooms that are there already stay, and the new
/// ones are joined to those beside them.
/// </summary>
public sealed partial class RoomMaker
{
	/// <summary>The most cells the area can have.</summary>
	public const int MostCells = 256;

	/// <summary>The most cells the area can have in one direction.</summary>
	public const int MostSide = 32;

	/// <summary>The most rooms made at once.</summary>
	public const int MostRooms = 200;

	/// <summary>The fewest cells a town needs in each direction.</summary>
	public const int LeastTown = 3;

	/// <summary>The fewest cells a town with walls needs in each direction. The outermost row on each side is for the wall.</summary>
	public const int LeastWalled = 5;

	/// <summary>What a gate is on the map. A tile set draws a wall around a town with such a room.</summary>
	public const string GateType = "gatehouse";

	/// <summary>The fewest cells a town needs in each direction with these settings.</summary>
	public static int Least(RoomRecipe recipe) => recipe.Walls ? LeastWalled : LeastTown;

	/// <summary>The purposes of random numbers. Each purpose gives different numbers for the same cell.</summary>
	private const int Bend = 300, Lane = 301, Plot = 302, House = 303, Middle = 304, Notch = 320, Door = 321, Use = 322, Fill = 323, Large = 324;

	private static readonly (int X, int Y)[] Steps = [(0, -1), (1, 0), (-1, 0), (0, 1)];

	private readonly RoomRecipe _recipe;
	private readonly int _x, _y, _width, _height, _level;
	private readonly IReadOnlyDictionary<(int X, int Y, int Level), RoomThere> _there;

	private RoomMaker(RoomRecipe recipe, LandArea area, int level, IReadOnlyDictionary<(int X, int Y, int Level), RoomThere> there) =>
		(_recipe, _x, _y, _width, _height, _level, _there) = (recipe, area.X, area.Y, area.Width, area.Height, level, there);

	/// <summary>Why nothing can be made with these settings on <paramref name="area"/>; null when it can.</summary>
	public static RoomAreaProblem? Problem(RoomRecipe recipe, LandArea area)
	{
		if (area.Width < 1 || area.Height < 1 || area.Width > MostSide || area.Height > MostSide || area.Count > MostCells) return RoomAreaProblem.TooLarge;
		if (recipe.Kind == RoomKinds.Building) return area.Count * recipe.Levels > MostRooms ? RoomAreaProblem.TooManyRooms : null;
		return Math.Min(area.Width, area.Height) < Least(recipe) ? RoomAreaProblem.TooSmall : null;
	}

	/// <summary>Makes a town or a building on the free cells of <paramref name="area"/>.</summary>
	/// <param name="level">The level of the town, or of the ground floor of the building.</param>
	/// <param name="there">The rooms that are on the map already, by each cell they cover.</param>
	public static MadeRooms Make(RoomRecipe recipe, LandArea area, int level, IReadOnlyDictionary<(int X, int Y, int Level), RoomThere> there)
	{
		if (Problem(recipe, area) is not null) return MadeRooms.None;
		var maker = new RoomMaker(recipe, area, level, there);
		return recipe.Kind == RoomKinds.Building ? maker.Building() : maker.Town();
	}

	private double Chance(int x, int y, int purpose) => LandChance.Of(_recipe.Seed, x, y, purpose);

	private bool Inside((int X, int Y) at) => at.X >= _x && at.X < _x + _width && at.Y >= _y && at.Y < _y + _height;

	/// <summary>How many cells at each side of the area are for the wall of a town and its gates.</summary>
	private int Edge => _recipe.Walls ? 1 : 0;

	/// <summary>Whether a cell is for the streets and buildings of the town, and not for its wall.</summary>
	private bool Within((int X, int Y) at) => at.X >= _x + Edge && at.X < _x + _width - Edge && at.Y >= _y + Edge && at.Y < _y + _height - Edge;

	private bool Free((int X, int Y) at, int level) => Inside(at) && !_there.ContainsKey((at.X, at.Y, level));

	private static IEnumerable<(int X, int Y)> Beside((int X, int Y) at) => Steps.Select(step => (at.X + step.X, at.Y + step.Y));

	/// <summary>The cells of <paramref name="among"/> that can be reached from <paramref name="start"/>, each with the number of steps.</summary>
	private static Dictionary<(int X, int Y), int> Reach((int X, int Y) start, IReadOnlySet<(int X, int Y)> among)
	{
		var reached = new Dictionary<(int X, int Y), int> { [start] = 0 };
		var next = new Queue<(int X, int Y)>([start]);
		while (next.TryDequeue(out var at))
			foreach (var to in Beside(at).Where(among.Contains))
				if (reached.TryAdd(to, reached[at] + 1)) next.Enqueue(to);
		return reached;
	}

	/// <summary>
	/// The rooms in an order where each but the first is joined to one before it, starting from the first room that joins the map, or from
	/// <paramref name="start"/> when none does. Rooms that cannot be reached are left out.
	/// </summary>
	private static MadeRooms Order(IReadOnlyList<MadeRoom> rooms, IReadOnlyList<MadeWay> ways, IReadOnlyList<MadeJoin> joins, int start)
	{
		if (rooms.Count == 0) return MadeRooms.None;
		var beside = ways.SelectMany(way => new[] { (way.From, way.To), (From: way.To, To: way.From) }).ToLookup(way => way.From, way => way.To);
		var order = new List<int> { joins is [var first, ..] ? first.Room : start };
		var place = new Dictionary<int, int> { [order[0]] = 0 };
		for (var at = 0; at < order.Count; at++)
			foreach (var to in beside[order[at]])
				if (place.TryAdd(to, order.Count)) order.Add(to);
		return new([.. order.Select(at => rooms[at])],
			[.. ways.Where(way => place.ContainsKey(way.From)).Select(way => way with { From = place[way.From], To = place[way.To] })],
			[.. joins.Where(join => place.ContainsKey(join.Room)).Select(join => join with { Room = place[join.Room] })]);
	}
}

/// <summary>Why nothing can be made on an area.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum RoomAreaProblem
{
	/// <summary>It has more than <see cref="RoomMaker.MostCells"/> cells, or more than <see cref="RoomMaker.MostSide"/> in one direction.</summary>
	TooLarge,

	/// <summary>A town needs <see cref="RoomMaker.Least"/> cells in each direction.</summary>
	TooSmall,

	/// <summary>The floors of the building together could have more than <see cref="RoomMaker.MostRooms"/> rooms.</summary>
	TooManyRooms,
}
