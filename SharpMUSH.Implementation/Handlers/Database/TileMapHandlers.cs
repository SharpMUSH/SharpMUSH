using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.Handlers.Database;

/// <summary>
/// The game's installed tile sets, without their pictures. Read for every picture of a map, so cached until a package
/// changes them. The sets made ready to draw with are kept by the cached records.
/// </summary>
public record GetTileSetsQuery : IQuery<IReadOnlyList<StoredTileSet>>, ICacheable
{
	public const string Key = "tile-sets";

	public string CacheKey => Key;
	public string[] CacheTags => [];
}

/// <summary>The bytes of tile set pictures, by hash. Not cached: a set's pictures are read once, when it is made ready to draw with.</summary>
public record GetTilePicturesQuery(IReadOnlyCollection<string> Hashes) : IQuery<IReadOnlyDictionary<string, byte[]>>;

/// <summary>Replaces the sets a package installed. See <see cref="ITileSetStore.ReplaceTileSetsAsync"/>.</summary>
public record ReplaceTileSetsCommand(string Package, IReadOnlyList<StoredTileSet> Sets, IReadOnlyDictionary<string, byte[]> Pictures) : ICommand, ICacheInvalidating
{
	public string[] CacheKeys => [GetTileSetsQuery.Key];
	public string[] CacheTags => [];
}

public class GetTileSetsQueryHandler(ITileSetStore store) : IQueryHandler<GetTileSetsQuery, IReadOnlyList<StoredTileSet>>
{
	public ValueTask<IReadOnlyList<StoredTileSet>> Handle(GetTileSetsQuery query, CancellationToken cancellationToken)
		=> store.GetTileSetsAsync(cancellationToken);
}

public class GetTilePicturesQueryHandler(ITileSetStore store) : IQueryHandler<GetTilePicturesQuery, IReadOnlyDictionary<string, byte[]>>
{
	public ValueTask<IReadOnlyDictionary<string, byte[]>> Handle(GetTilePicturesQuery query, CancellationToken cancellationToken)
		=> store.GetTilePicturesAsync(query.Hashes, cancellationToken);
}

public class ReplaceTileSetsCommandHandler(ITileSetStore store) : ICommandHandler<ReplaceTileSetsCommand>
{
	public async ValueTask<Unit> Handle(ReplaceTileSetsCommand command, CancellationToken cancellationToken)
	{
		await store.ReplaceTileSetsAsync(command.Package, command.Sets, command.Pictures, cancellationToken);
		return Unit.Value;
	}
}
