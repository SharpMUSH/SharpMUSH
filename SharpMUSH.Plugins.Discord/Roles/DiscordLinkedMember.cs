using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Plugins.Discord.Roles;

/// <summary>
/// Linking or unlinking a member changes the Linked role, and with it every mapped role: a member who links gets the
/// roles their account holds, and one who unlinks loses them. The channels their characters may see follow as well.
/// </summary>
public sealed class DiscordLinkedMember(IDiscordLinkedRole linked, params IReadOnlyList<IDiscordMemberSync> syncs) : IDiscordLinkedRole
{
	public async Task GiveAsync(ulong userId, CancellationToken cancellationToken)
	{
		Changed(userId);
		await linked.GiveAsync(userId, cancellationToken);
	}

	public async Task TakeAsync(ulong userId, CancellationToken cancellationToken)
	{
		Changed(userId);
		await linked.TakeAsync(userId, cancellationToken);
	}

	private void Changed(ulong userId)
	{
		foreach (var sync in syncs)
		{
			sync.UserChanged(userId);
		}
	}
}
