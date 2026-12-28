using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Maps;

/// <summary>The land the land maker made.</summary>
/// <param name="Places">Every place of the area, with its new terrain type.</param>
/// <param name="Towns">The middle place of each new village.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MadeLand(IReadOnlyDictionary<(int X, int Y), string> Places, IReadOnlyList<(int X, int Y)> Towns);

/// <summary>
/// Makes land on a whole map or on an area of it. Around an area, the new land matches the painted land: coasts, woods and hills continue
/// across the edge, and rivers and roads that enter the area are connected again. Places outside the area are not changed.
/// </summary>
public sealed partial class LandMaker
{
	/// <summary>The largest number of places land can be made on at once.</summary>
	public const int MostPlaces = MapCellsDto.MaxCells;

	/// <summary>How many places outside the area are looked at, so that the new land matches them.</summary>
	public const int Rim = 3;

	/// <summary>The purposes of random numbers. Each purpose gives different numbers for the same place.</summary>
	private const int Height = 200, Ridge = 204, Bend = 210, Isle = 222, Damp = 280, Shore = 230, Course = 240, Site = 241, House = 242, Way = 243, Side = 244, Hollow = 250, Grown = 260, Kind = 270;

	/// <summary>How many places from the edge of the area the land outside still influences the new land.</summary>
	private const int Blend = 5;

	private readonly LandRecipe _recipe;
	private readonly LandTypes _types;
	private readonly LandGround _ground;

	/// <summary>
	/// The part each place has in the land: for the area, as made so far; outside it, as painted. Null for an empty place or a terrain type with no
	/// part in a land.
	/// </summary>
	private readonly LandRole?[] _role;

	/// <summary>The parts the places of the area had before.</summary>
	private readonly LandRole?[] _was;

	/// <summary>Whether each place outside the area has terrain painted on it.</summary>
	private readonly bool[] _painted;

	/// <summary>The typical width of a sea, a wood or a mountain range, in places.</summary>
	private readonly double _period;

	private readonly List<int> _towns = [];

	private LandMaker(LandRecipe recipe, LandTypes types, string space, IReadOnlyCollection<(int X, int Y)> area, IReadOnlyDictionary<(int X, int Y), string> stored)
	{
		(_recipe, _types, _ground) = (recipe, types, new(space, area));
		_role = new LandRole?[_ground.Count];
		_was = new LandRole?[_ground.Count];
		_painted = new bool[_ground.Count];
		foreach (var ((x, y), type) in stored)
		{
			if (!_ground.Holds(x, y)) continue;
			var at = _ground.At(x, y);
			if (_ground.Inside[at]) _was[at] = types.RoleOf(type);
			else (_role[at], _painted[at]) = (types.RoleOf(type), true);
		}

		_period = Math.Clamp(Math.Sqrt(area.Count) * (0.10 + recipe.Scale / (double)LandRecipe.Full * 0.30), 3, 40);
	}

	/// <summary>Makes land on the places in <paramref name="area"/>. <paramref name="space"/> is a square or hex kind from <see cref="MapSpaces"/>.</summary>
	/// <param name="stored">The terrain painted now, in the area and around it. Rivers and roads are connected better when more of the land around them is included.</param>
	public static MadeLand Make(LandRecipe recipe, LandTypes types, string space, IReadOnlyCollection<(int X, int Y)> area, IReadOnlyDictionary<(int X, int Y), string> stored)
	{
		if (area.Count == 0 || types.Missing.Count > 0) return new(new Dictionary<(int X, int Y), string>(), []);
		var maker = new LandMaker(recipe, types, space, area, stored);
		if (recipe.Kind == LandKinds.Cave) maker.Hollows();
		else maker.Land();
		return new(maker._ground.Area.ToDictionary(maker._ground.Place, at => maker.TypeAt(at)), [.. maker._towns.Select(maker._ground.Place)]);
	}

	/// <summary>
	/// The places of a rectangle that starts at (x, y) and is <paramref name="width"/> wide and <paramref name="height"/> high. On a hex map its
	/// rows or columns zigzag.
	/// </summary>
	public static IEnumerable<(int X, int Y)> Box(string space, int x, int y, int width, int height)
	{
		for (var up = 0; up < height; up++)
			for (var across = 0; across < width; across++)
				yield return space switch
				{
					MapSpaces.Hex => (x + across, y + up - (int)Math.Floor((x + across) / 2d) + (int)Math.Floor(x / 2d)),
					MapSpaces.PointyHex => (x + across - (int)Math.Floor((y + up) / 2d) + (int)Math.Floor(y / 2d), y + up),
					_ => (x + across, y + up),
				};
	}

	/// <summary>The terrain type to paint on a place. When the map has no type for a part, a similar part is used, such as hills for mountains.</summary>
	private string TypeAt(int at)
	{
		for (var role = _role[at] ?? (_recipe.Kind == LandKinds.Cave ? LandRole.Floor : LandRole.Grass); ;)
		{
			if (_types[role] is { } type) return type;
			role = role switch
			{
				LandRole.River or LandRole.Marsh => LandRole.Water,
				LandRole.Town => LandRole.Village,
				LandRole.Mountain => LandRole.Hills,
				LandRole.Pool or LandRole.Growth or LandRole.Crystal or LandRole.Rubble => LandRole.Floor,
				_ => LandRole.Grass,
			};
		}
	}

	private double Chance(int at, int purpose)
	{
		var (x, y) = _ground.Place(at);
		return LandChance.Of(_recipe.Seed, x, y, purpose);
	}

	/// <summary>Smooth noise with shapes about <paramref name="period"/> places wide.</summary>
	private double Soft(int at, double period, int purpose)
	{
		var (x, y) = _ground.Middle(at);
		return LandChance.Soft(_recipe.Seed, x / period, y / period, purpose);
	}

	private bool Is(int at, LandRole role) => _role[at] == role;

	private bool Wet(int at) => _role[at] is LandRole.Water or LandRole.River;

	/// <summary>Replaces the values of <paramref name="places"/> with their rank, from 0 up to 1. "The lowest 30%" is then every place below 0.3.</summary>
	private static void Rank(double[] values, IReadOnlyList<int> places)
	{
		var order = places.OrderBy(at => values[at]).ThenBy(at => at).ToArray();
		for (var i = 0; i < order.Length; i++) values[order[i]] = (double)i / order.Length;
	}

	/// <summary>
	/// Carries values from the painted land outside into the area. For each place it gives the average value of the nearest painted places, and its
	/// weight: 1 at the edge, falling to 0 at <see cref="Blend"/> places from the edge.
	/// </summary>
	private (double[] Said, double[] Left) From(Func<int, double?> outside)
	{
		var (said, left) = (new double[_ground.Count], new double[_ground.Count]);
		var ring = _ground.Area.Where(at => _ground.Around(at).Any(beside => _painted[beside] && outside(beside) is not null)).ToList();
		if (ring.Count == 0) return (said, left);
		var steps = _ground.Steps(ring);
		foreach (var at in _ground.Area.Where(at => steps[at] <= Blend).OrderBy(at => steps[at]).ThenBy(at => at))
		{
			var near = steps[at] == 0
				? _ground.Around(at).Where(beside => _painted[beside]).Select(outside).OfType<double>().ToArray()
				: [.. _ground.Around(at).Where(beside => _ground.Inside[beside] && steps[beside] == steps[at] - 1).Select(beside => said[beside])];
			(said[at], left[at]) = (near.Average(), 1 - LandChance.Ease(steps[at] / (double)Blend));
		}

		return (said, left);
	}
}
