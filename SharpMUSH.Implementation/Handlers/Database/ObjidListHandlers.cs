using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class SetAttributeObjidsCommandHandler(IObjidListStore store) : ICommandHandler<SetAttributeObjidsCommand, ObjidListOutcome>
{
	public ValueTask<ObjidListOutcome> Handle(SetAttributeObjidsCommand command, CancellationToken cancellationToken)
		=> store.SetAttributeObjidsAsync(command.Name, command.On, cancellationToken);
}

public class FindObjidListConflictsQueryHandler(IObjidListStore store) : IQueryHandler<FindObjidListConflictsQuery, ObjidListConflicts>
{
	public ValueTask<ObjidListConflicts> Handle(FindObjidListConflictsQuery query, CancellationToken cancellationToken)
		=> store.FindObjidListConflictsAsync(query.Name, cancellationToken);
}

/// <summary>The caches are dropped around this handler; it announces the watched lists.</summary>
public class ObjidListsChangedCommandHandler(IMediator mediator) : ICommandHandler<ObjidListsChangedCommand>
{
	public async ValueTask<Unit> Handle(ObjidListsChangedCommand command, CancellationToken cancellationToken)
	{
		var watched = await mediator.Send(new GetWatchedAttributesQuery(), cancellationToken);
		foreach (var change in command.Lists.Changes.Where(change => watched.Names.Contains(change.Name)))
		{
			await mediator.AnnounceAsync(
				new WatchedAttributesChanged([new WatchedAttributeChange(change.Name, change.OldValue, change.NewValue)]),
				watched, change.Holder, null, cancellationToken);
		}

		return Unit.Value;
	}
}

internal static class ObjidListsChanged
{
	/// <summary>Drops the caches of the lists a write changed and announces them; nothing when it changed none.</summary>
	/// <remarks>The write has happened, so a cancelled caller does not stop this.</remarks>
	public static async ValueTask AfterAsync(this IMediator mediator, ObjidListChanges lists)
	{
		if (lists.Changes.Count > 0)
		{
			await mediator.Send(new ObjidListsChangedCommand(lists), CancellationToken.None);
		}
	}
}
