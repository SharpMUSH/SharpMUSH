using System.Text.Json;
using Mediator;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Authorization;

/// <summary>The staff roles the administrator chose in the setup wizard (expanded server data).</summary>
public sealed class StaffLevelChoice
{
	public string Set { get; set; } = StaffLevelSets.SharpMUSH;
}

/// <summary>Which set of staff roles (<see cref="StaffLevelSets"/>) a game uses.</summary>
public static class StaffLevels
{
	/// <summary>
	/// The set a game that has not chosen one uses: RhostMUSH's levels when it has any of them, which is what a RhostMUSH
	/// import leaves, else SharpMUSH's.
	/// </summary>
	public static string Infer(IReadOnlySet<string> roleSlugs)
		=> BuiltInRoles.RhostLevels.Any(level => roleSlugs.Contains(level.Slug)) ? StaffLevelSets.RhostMUSH : StaffLevelSets.SharpMUSH;

	/// <summary>The set the game chose, or the one <see cref="Infer"/> gives when it has not chosen.</summary>
	public static async Task<string> CurrentSetAsync(IMediator mediator, IRoleRegistryService roles, CancellationToken ct)
	{
		if (await mediator.Send(new ExpandedServerDataQuery(nameof(StaffLevelChoice)), ct) is { } stored
			&& JsonSerializer.Deserialize<StaffLevelChoice>(JsonSerializer.Serialize(stored)) is { } choice
			&& StaffLevelSets.IsKnown(choice.Set))
		{
			return choice.Set;
		}

		return Infer((await roles.GetRolesAsync(ct)).Select(role => role.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase));
	}
}
