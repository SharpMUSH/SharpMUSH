using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class GetDropToSourcesQueryHandler(IDropToStore database)
	: IStreamQueryHandler<GetDropToSourcesQuery, SharpRoom>
{
	public IAsyncEnumerable<SharpRoom> Handle(GetDropToSourcesQuery request, CancellationToken cancellationToken)
		=> database.GetDropToSourcesAsync(request.Destination, cancellationToken);
}
