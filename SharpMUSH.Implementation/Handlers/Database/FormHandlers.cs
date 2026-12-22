using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class GetFormQueryHandler(IFormStore store) : IQueryHandler<GetFormQuery, Found<SharpForm>>
{
	public ValueTask<Found<SharpForm>> Handle(GetFormQuery query, CancellationToken cancellationToken)
		=> store.GetFormAsync(query.Id, cancellationToken);
}

public class SaveFormCommandHandler(IFormStore store) : ICommandHandler<SaveFormCommand>
{
	public async ValueTask<Unit> Handle(SaveFormCommand command, CancellationToken cancellationToken)
	{
		await store.SaveFormAsync(command.Form, cancellationToken);
		return Unit.Value;
	}
}
