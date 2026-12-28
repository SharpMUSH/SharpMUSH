using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Stores a map's places apart from rooms, for the World map. A plugin registers one through
/// <c>IServiceRegistrar</c>; the World map asks each in turn whether it holds a map, and draws that map's places from
/// the one that does. Every read here is side-effect free: it never lends a room, assigns anything, or runs softcode
/// that could change the world.
/// </summary>
public interface IWorldMapSource
{
	/// <summary>The space <paramref name="map"/>'s places are stored in and how far they reach; not found when this source does not hold it.</summary>
	ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, CancellationToken ct);

	/// <summary>
	/// The places of <paramref name="window"/> on <paramref name="map"/>, as <paramref name="viewer"/> may see them. A source
	/// returns at most <see cref="MapWindow.MaxCells"/> cells and sets <see cref="MapCellsDto.Truncated"/> past that.
	/// </summary>
	ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, CancellationToken ct);

	/// <summary>
	/// Whether the place <paramref name="x"/>, <paramref name="y"/> on level <paramref name="level"/> of <paramref name="map"/>
	/// is hidden from <paramref name="viewer"/>, so a room standing there is left off the map as the place is.
	/// </summary>
	ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, CancellationToken ct);
}

/// <summary>
/// A source that also keeps what a map's places are in one reality alone, where that differs from its ordinary land. The
/// realities are layers of <c>@reality</c>; the World map names only those the viewer perceives the map in, and null for the
/// ordinary land.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IWorldMapRealitySource : IWorldMapSource
{
	/// <summary><see cref="IWorldMapSource.SpaceAsync"/>, reaching over what <paramref name="reality"/> adds.</summary>
	ValueTask<Found<MapSpaceDto>> SpaceAsync(AnySharpObject map, string? reality, CancellationToken ct);

	/// <summary>
	/// <see cref="IWorldMapSource.CellsAsync"/> as the land is in <paramref name="reality"/>, naming in
	/// <see cref="MapCellsDto.Elsewhere"/> the places that are otherwise in one of <paramref name="others"/>.
	/// </summary>
	ValueTask<MapCellsDto> CellsAsync(AnySharpObject viewer, AnySharpObject map, MapWindow window, string? reality,
		IReadOnlyList<string> others, CancellationToken ct);

	/// <summary><see cref="IWorldMapSource.HiddenAsync"/> as the place is in <paramref name="reality"/>.</summary>
	ValueTask<bool> HiddenAsync(AnySharpObject viewer, AnySharpObject map, int x, int y, int level, string? reality, CancellationToken ct);

	/// <summary>
	/// What the room lent to a place is called in <paramref name="reality"/>, where the room itself keeps the ordinary name;
	/// NotFound when the room there is not lent, and so has a name of its own.
	/// </summary>
	ValueTask<Found<string>> LentNameAsync(AnySharpObject map, int x, int y, int level, string? reality, CancellationToken ct);

	/// <summary>
	/// Those of <paramref name="places"/> that <paramref name="viewer"/> has seen in <paramref name="reality"/> (null for the ordinary land), on a map that shows them
	/// only what they have seen. NotFound when the map shows them everything.
	/// </summary>
	ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> SeenAsync(AnySharpObject viewer, AnySharpObject map, string? reality,
		IReadOnlyCollection<(int X, int Y, int Level)> places, CancellationToken ct);

	/// <summary>
	/// The places <paramref name="viewer"/> sees now, in any of <paramref name="realities"/> (none for the ordinary land), on a map that shows them only what they
	/// have seen: people on other places are not shown to them. NotFound when the map shows them everything.
	/// </summary>
	ValueTask<Found<IReadOnlySet<(int X, int Y, int Level)>>> InSightAsync(AnySharpObject viewer, AnySharpObject map,
		IReadOnlyList<string> realities, CancellationToken ct);

	/// <summary>
	/// The places of <paramref name="window"/> marked as seen in <paramref name="reality"/> by <paramref name="character"/>, or for everyone when that is
	/// null. A character's marks do not include those for everyone.
	/// </summary>
	ValueTask<MapMarksDto> MarksAsync(AnySharpObject map, AnySharpObject? character, string? reality, MapWindow window, CancellationToken ct);
}

/// <summary>A rectangle of one level of a map, edges included.</summary>
public readonly record struct MapWindow(int Level, int Left, int Bottom, int Right, int Top)
{
	/// <summary>The most cells one window may cover, and one read return.</summary>
	public const int MaxCells = MapCellsDto.MaxCells;

	public long Width => (long)Right - Left + 1;
	public long Height => (long)Top - Bottom + 1;

	/// <summary>How many cells the window covers; past <see cref="MaxCells"/> on either side, more than any window may hold.</summary>
	public long Cells => Width > MaxCells || Height > MaxCells ? long.MaxValue : Width * Height;
}
