using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Maps.Tiles;

namespace SharpMUSH.Maps;

/// <summary>Gives the engine's map functions what they ask for, from <see cref="WorldMapReader"/> and <see cref="MapPictureService"/>.</summary>
public sealed class GameMaps(IServiceProvider services, MapPictureService pictures) : IGameMaps
{
	private WorldMapReader Reader => ActivatorUtilities.CreateInstance<WorldMapReader>(services);

	public Task<Found<MapDto>> ReadAsync(AnySharpObject viewer, int number, string? reality, CancellationToken ct, string? kind = null, bool unpublished = false) =>
		Reader.ReadAsync(viewer, number, ct, placesOnly: true, kind: kind, unpublished: unpublished, asked: reality);

	public Task<Found<MapCellsDto>> CellsAsync(AnySharpObject viewer, int number, MapWindow window, string? reality, CancellationToken ct, bool unpublished = false) =>
		Reader.CellsAsync(viewer, number, window, ct, unpublished: unpublished, asked: reality);

	public (int X, int Y, int Z)? Centre(MapDto map, MapCentre centre) => map.Space is null ? RoomPlan.Centre(map, centre) : PlaceDrawing.Centre(map, centre);

	public Task<Result<string>> ImageAsync(AnySharpObject viewer, int number, MapImageSpec spec, string? reality, CancellationToken ct) =>
		pictures.ImageAsync(Reader, viewer, number, spec, reality, ct);
}
