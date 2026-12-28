using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.World;

/// <summary>
/// The ground of a stored map, for a plugin that moves things on it: what each place is, what stands between it and the next, and
/// what can be seen from it. Added in World abstractions 1.1.0.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IWorldGround
{
	/// <summary>The ground of <paramref name="map"/> in <paramref name="window"/>, whoever asks: hidden places are marked, not left out.</summary>
	/// <param name="map">The stored map.</param>
	/// <param name="window">The level and the box to read.</param>
	/// <param name="reality">The reality whose land it is; null for the ordinary land.</param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <returns>Null when the map is not a stored map, or its places have no sides (a graph map).</returns>
	/// <exception cref="ArgumentOutOfRangeException">The window holds more than <see cref="WorldGround.MostPlaces"/> places.</exception>
	ValueTask<WorldGround?> ReadAsync(AnySharpObject map, MapWindow window, string? reality = null, CancellationToken cancellationToken = default);

	/// <summary>
	/// Whether <paramref name="mover"/> passes the lock <paramref name="key"/> of a side or of a kind of land, with
	/// <paramref name="map"/> as the locked object. An empty key lets nobody through.
	/// </summary>
	ValueTask<bool> PassesAsync(AnySharpObject map, string key, AnySharpObject mover);
}

/// <summary>One place of the ground.</summary>
/// <param name="Type">Its terrain type.</param>
/// <param name="Label">What the map's legend calls the type.</param>
/// <param name="Closed">Why it cannot be entered; null when it can.</param>
/// <param name="Height">How high it is.</param>
/// <param name="Hidden">Whether the place is kept from those who may not examine the map.</param>
/// <param name="Glyph">The character a text drawing shows for it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record WorldGroundPlace(string Type, string Label, string? Closed, int Height, bool Hidden, string Glyph);

/// <summary>What stands on a side of a place, for someone going out through it.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public enum WorldGroundSideKind
{
	/// <summary>Nothing.</summary>
	Open,

	/// <summary>Only whoever passes its lock goes through.</summary>
	Lock,

	/// <summary>Nobody goes through this way: a wall, or a one-way side from its far end.</summary>
	Wall,
}

/// <summary>A side of a place, as whoever goes out through it finds it.</summary>
/// <param name="Kind">What stands there.</param>
/// <param name="Reason">What a refused mover is told, when the map says.</param>
/// <param name="Key">The lock's key; null when there is no lock, empty when it has none yet and lets nobody through.</param>
/// <param name="HidesView">Whether nobody can see through it.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public readonly record struct WorldGroundSide(WorldGroundSideKind Kind, string? Reason, string? Key, bool HidesView)
{
	/// <summary>Whether this wall is a secret door.</summary>
	public bool Secret { get; init; }
}

/// <summary>A lock on going from one kind of land into another.</summary>
/// <param name="Key">The lock's key, as typed into the map's legend.</param>
/// <param name="Reason">What a refused mover is told, when the map says.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record WorldGroundLock(string Key, string? Reason);

/// <summary>
/// A box of one level of a stored map, read once: it does not change when the map does. A step (dx, dy) goes to one of the places
/// beside a place, in the coordinates the map's <see cref="Space"/> uses.
/// </summary>
/// <param name="space">One of <see cref="Library.API.MapSpaces"/>, but not a graph.</param>
/// <param name="places">What is painted in the box.</param>
/// <param name="sides">Every side of those places that is not open, by the place it is a side of and the step through it.</param>
/// <param name="locks">The locks between kinds of land that lie side by side in the box, by the kind left and the kind entered.</param>
/// <param name="sight">How each place affects the view.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class WorldGround(string space, IReadOnlyDictionary<(int X, int Y), WorldGroundPlace> places,
	IReadOnlyDictionary<(int X, int Y, int Dx, int Dy), WorldGroundSide> sides,
	IReadOnlyDictionary<(string From, string To), WorldGroundLock> locks, IReadOnlyDictionary<(int X, int Y), MapSightPlace> sight)
{
	/// <summary>The most places one box holds.</summary>
	public const int MostPlaces = 128 * 128;

	/// <summary>The key of a side that anyone may go through: a door that is not locked.</summary>
	public const string AnyoneKey = "#TRUE";

	/// <summary>The space the places are in, one of <see cref="Library.API.MapSpaces"/>.</summary>
	public string Space => space;

	/// <summary>What is painted in the box.</summary>
	public IReadOnlyDictionary<(int X, int Y), WorldGroundPlace> Places => places;

	/// <summary>The place at (x, y); null when nothing is painted there, or it is outside the box.</summary>
	public WorldGroundPlace? Place(int x, int y) => places.GetValueOrDefault((x, y));

	/// <summary>Every side in the box that is not open, by the place it is a side of and the step through it.</summary>
	public IReadOnlyDictionary<(int X, int Y, int Dx, int Dy), WorldGroundSide> Sides => sides;

	/// <summary>The side of the place at (x, y) that the step (dx, dy) goes through.</summary>
	public WorldGroundSide Side(int x, int y, int dx, int dy) => sides.GetValueOrDefault((x, y, dx, dy));

	/// <summary>Every lock between kinds of land that lie side by side in the box, by the kind left and the kind entered.</summary>
	public IReadOnlyDictionary<(string From, string To), WorldGroundLock> Locks => locks;

	/// <summary>The lock on going from one kind of land into another; null when there is none.</summary>
	public WorldGroundLock? Lock(string from, string to) => locks.GetValueOrDefault((from, to));

	/// <summary>
	/// What can be seen in the box. A plugin with doors of its own says for a side whether it hides the view now: true, false, or null
	/// to go by the map.
	/// </summary>
	public MapSight Sight(Func<int, int, int, int, bool?>? hides = null) => new(space, (x, y) => sight.GetValueOrDefault((x, y)),
		(x, y, dx, dy) => hides?.Invoke(x, y, dx, dy) ?? Side(x, y, dx, dy).HidesView);
}
