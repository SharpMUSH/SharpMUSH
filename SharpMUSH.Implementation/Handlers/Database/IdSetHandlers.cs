using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class ChangeIdSetCommandHandler(IIdSetStore store) : ICommandHandler<ChangeIdSetCommand, Result<IdSetChanged>>
{
	public ValueTask<Result<IdSetChanged>> Handle(ChangeIdSetCommand command, CancellationToken cancellationToken)
		=> store.ChangeIdSetAsync(command.Set, command.Ids, command.Change, cancellationToken);
}

public class DefineIdSetCommandHandler(IIdSetStore store) : ICommandHandler<DefineIdSetCommand, Result<Success>>
{
	public ValueTask<Result<Success>> Handle(DefineIdSetCommand command, CancellationToken cancellationToken)
		=> store.DefineIdSetAsync(command.Name, command.Owner, cancellationToken);
}

public class UndefineIdSetCommandHandler(IIdSetStore store) : ICommandHandler<UndefineIdSetCommand, bool>
{
	public ValueTask<bool> Handle(UndefineIdSetCommand command, CancellationToken cancellationToken)
		=> store.UndefineIdSetAsync(command.Name, cancellationToken);
}

public class GetIdSetDefinitionQueryHandler(IIdSetStore store) : IQueryHandler<GetIdSetDefinitionQuery, Found<IdSetDefinition>>
{
	public ValueTask<Found<IdSetDefinition>> Handle(GetIdSetDefinitionQuery query, CancellationToken cancellationToken)
		=> store.GetIdSetDefinitionAsync(query.Name, cancellationToken);
}

public class GetIdSetDefinitionsQueryHandler(IIdSetStore store) : IQueryHandler<GetIdSetDefinitionsQuery, IReadOnlyList<IdSetDefinition>>
{
	public ValueTask<IReadOnlyList<IdSetDefinition>> Handle(GetIdSetDefinitionsQuery query, CancellationToken cancellationToken)
		=> store.GetIdSetDefinitionsAsync(cancellationToken);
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
