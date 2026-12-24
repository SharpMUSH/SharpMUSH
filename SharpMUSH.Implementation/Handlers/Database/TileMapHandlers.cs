using Mediator;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;

namespace SharpMUSH.Implementation.Handlers.Database;

/// <summary>
/// The game's installed tile sets. Read for every picture of a map, and large with its own pictures in it, so cached until
/// a package changes them. The cached record is also what the sets made ready to draw with are kept by.
/// </summary>
public record GetTileMapsQuery : IQuery<TileMapsData>, ICacheable
{
	public const string Key = "tile-maps";

	public string CacheKey => Key;
	public string[] CacheTags => [];
}

/// <summary>Stores the game's installed tile sets over the ones it has.</summary>
public record SetTileMapsCommand(TileMapsData Data) : ICommand, ICacheInvalidating
{
	public string[] CacheKeys => [GetTileMapsQuery.Key];
	public string[] CacheTags => [];
}

public class GetTileMapsQueryHandler(IExpandedDataStore store) : IQueryHandler<GetTileMapsQuery, TileMapsData>
{
	public async ValueTask<TileMapsData> Handle(GetTileMapsQuery query, CancellationToken cancellationToken)
		=> await store.GetExpandedServerData<TileMapsData>(nameof(TileMapsData), cancellationToken) ?? new TileMapsData();
}

public class SetTileMapsCommandHandler(IExpandedDataStore store) : ICommandHandler<SetTileMapsCommand>
{
	public async ValueTask<Unit> Handle(SetTileMapsCommand command, CancellationToken cancellationToken)
	{
		await store.SetExpandedServerData(nameof(TileMapsData), command.Data, cancellationToken);
		return Unit.Value;
	}
}
