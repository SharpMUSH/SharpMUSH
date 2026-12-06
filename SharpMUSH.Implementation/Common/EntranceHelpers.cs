using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

internal static class EntranceHelpers
{
	/// <summary>
	/// PennMUSH's <c>find_linked</c> for <c>@entrances</c> and <c>entrances()</c> (src/wiz.c:1613): the exits that lead
	/// to <paramref name="target"/>, the things and players whose home it is and the rooms whose drop-to it is, by dbref. Someone who neither oversees
	/// the target nor holds See_All or Search sees only the entrances they can examine (wiz.c:1769, 1845).
	/// </summary>
	public static async ValueTask<List<AnySharpObject>> VisibleEntrancesAsync(IMediator mediator,
		IPermissionService permissions, AnySharpObject executor, AnySharpObject target)
	{
		var prived = await permissions.Oversees(executor, target)
			|| await executor.IsSee_All()
			|| await executor.HasPower("Search");

		var place = target.Object().DBRef;
		return await mediator.CreateStream(new GetHomedAtQuery(place))
			.Select(content => content.WithRoomOption())
			.Concat(mediator.CreateStream(new GetDropToSourcesQuery(place)).Select(room => (AnySharpObject)room))
			.Where(async (entrance, _) => prived || await permissions.CanExamine(executor, entrance))
			.OrderBy(entrance => entrance.Object().DBRef.Number)
			.ToListAsync();
	}
}
