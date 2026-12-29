using Mediator;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Handlers.Database;

public class DeleteObjectCommandHandler(IObjidListStore database, IMediator mediator, IUserDefinedFunctionService? functions = null)
	: ICommandHandler<DeleteObjectCommand, bool>
{
	public async ValueTask<bool> Handle(DeleteObjectCommand request, CancellationToken cancellationToken)
	{
		if (await database.DeleteObjectFromListsAsync(request.Target, cancellationToken) is not ObjidListChanges lists)
		{
			return false;
		}

		functions?.InvalidateLocalDefinitions(request.Target);
		await mediator.AfterAsync(lists);
		return true;
	}
}
