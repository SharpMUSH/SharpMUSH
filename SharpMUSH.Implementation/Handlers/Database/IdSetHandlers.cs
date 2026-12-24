using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class ChangeIdSetCommandHandler(IIdSetStore store) : ICommandHandler<ChangeIdSetCommand, Result<IdSetChanged>>
{
	public ValueTask<Result<IdSetChanged>> Handle(ChangeIdSetCommand command, CancellationToken cancellationToken)
		=> store.ChangeIdSetAsync(command.Set, command.Ids, command.Change, cancellationToken);
}

public class RenameIdSetCommandHandler(IIdSetStore store) : ICommandHandler<RenameIdSetCommand>
{
	public async ValueTask<Unit> Handle(RenameIdSetCommand command, CancellationToken cancellationToken)
	{
		await store.RenameIdSetAsync(command.Set, command.Name, cancellationToken);
		return Unit.Value;
	}
}

public class ScanIdSetsQueryHandler(IIdSetStore store) : IQueryHandler<ScanIdSetsQuery, IdSetScanResult>
{
	public ValueTask<IdSetScanResult> Handle(ScanIdSetsQuery query, CancellationToken cancellationToken)
		=> store.ScanIdSetsAsync(query.Scan, cancellationToken);
}

public class GetIdSetsQueryHandler(IIdSetStore store) : IQueryHandler<GetIdSetsQuery, IReadOnlyList<IdSetSummary>>
{
	public ValueTask<IReadOnlyList<IdSetSummary>> Handle(GetIdSetsQuery query, CancellationToken cancellationToken)
		=> store.GetIdSetsAsync(query.Holder, cancellationToken);
}
