using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>The game's maps, as <c>mapdraw()</c>, <c>mapinfo()</c> and <c>mapimage()</c> ask for them. SharpMUSH.Maps reads and draws them.</summary>
public interface IGameMaps
{
	/// <summary>Map <paramref name="number"/> as <paramref name="viewer"/> may see it, without people or signs; NotFound when it is no map they may see.</summary>
	/// <param name="kind">Reads it as a map of this kind in place of its own.</param>
	/// <param name="unpublished">Also reads an object with no kind of its own, for a viewer who may examine it.</param>
	/// <param name="reality">The reality to read it in, when the viewer perceives the map there; else the one they last chose.</param>
	Task<Found<MapDto>> ReadAsync(AnySharpObject viewer, int number, string? reality, CancellationToken ct, string? kind = null, bool unpublished = false);

	/// <summary>The stored places of <paramref name="window"/>; NotFound when it is no map they may see, or its places are not stored.</summary>
	Task<Found<MapCellsDto>> CellsAsync(AnySharpObject viewer, int number, MapWindow window, string? reality, CancellationToken ct, bool unpublished = false);

	/// <summary>The place <paramref name="centre"/> names in a picture of <paramref name="map"/>; null when the map does not show it.</summary>
	(int X, int Y, int Z)? Centre(MapDto map, MapCentre centre);

	/// <summary>The address of one picture of part of the map, with what the viewer may see, or why there is none.</summary>
	Task<Result<string>> ImageAsync(AnySharpObject viewer, int number, MapImageSpec spec, string? reality, CancellationToken ct);
}

/// <summary>A picture of part of a map, described by the arguments of <c>mapimage()</c>.</summary>
/// <param name="Centre">The place in the middle.</param>
/// <param name="Width">The most pixels across. A smaller map gets a smaller picture.</param>
/// <param name="Height">The most pixels down.</param>
public sealed record MapImageSpec((int X, int Y, int Z) Centre, int Width, int Height)
{
	/// <summary>The least and the most pixels across or down.</summary>
	public const int Least = 32, Most = 1024;

	/// <summary>The smallest size of a place in pixels. A smooth set is drawn at the smallest of its sizes that is at least this large. A set without such a size is drawn at its own size, and so is every set when this is 0.</summary>
	public int Tile { get; init; }

	/// <summary>The id of the palette; null for the one the map has for the viewer.</summary>
	public string? Palette { get; init; }

	/// <summary>The picture that stands on the place in the middle, as <see cref="TilePictureName"/> writes it; null to draw what the place already has.</summary>
	public string? Mark { get; init; }

	/// <summary>Whether the picture is animated: water and other moving tiles move.</summary>
	public bool Moving { get; init; }

	/// <summary>Called for each place in the picture of a painted map. Takes the place as it is on the map and returns the place to draw, or null to leave it empty.</summary>
	public Func<MapCellDto, ValueTask<MapCellDto?>>? Change { get; init; }

	/// <summary>Called for each room in and near the picture of a map of rooms. Takes the room as it is on the map and returns the room to draw, or null to leave it out.</summary>
	public Func<MapRoomDto, ValueTask<MapRoomDto?>>? ChangeRoom { get; init; }
}
