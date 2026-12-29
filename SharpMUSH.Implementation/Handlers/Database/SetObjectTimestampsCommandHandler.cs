using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class SetObjectTimestampsCommandHandler(IObjidListStore database, IMediator mediator) : ICommandHandler<SetObjectTimestampsCommand>
{
	public async ValueTask<Unit> Handle(SetObjectTimestampsCommand request, CancellationToken cancellationToken)
	{
		var lists = await database.SetObjectTimestampsInListsAsync(request.Target, request.CreationTime, request.ModifiedTime,
			cancellationToken);
		await mediator.AfterAsync(lists);
		return Unit.Value;
	}
}
