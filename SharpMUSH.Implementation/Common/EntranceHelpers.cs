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
	/// to <paramref name="target"/> and the things and players whose home it is, by dbref. Someone who neither controls
	/// the target nor holds See_All or Search sees only the entrances they can examine (wiz.c:1769, 1845).
	/// </summary>
	public static async ValueTask<List<AnySharpObject>> VisibleEntrancesAsync(IMediator mediator,
		IPermissionService permissions, AnySharpObject executor, AnySharpObject target)
	{
		var prived = await permissions.Controls(executor, target)
			|| await executor.IsSee_All()
			|| await executor.HasPower("Search");

		var linked = await mediator.CreateStream(new GetHomedAtQuery(target.Object().DBRef))
			.Select(content => content.WithRoomOption())
			.ToListAsync();

		var visible = new List<AnySharpObject>(linked.Count);
		foreach (var entrance in linked.OrderBy(entrance => entrance.Object().DBRef.Number))
		{
			if (prived || await permissions.CanExamine(executor, entrance))
			{
				visible.Add(entrance);
			}
		}

		return visible;
	}
}
