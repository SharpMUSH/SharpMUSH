using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The page conversations archived out of Play's Pages list (<see cref="PlayPreferences.ArchivedPages"/>), kept with
/// Play's settings: on the account, so they stay archived after a reload and on another computer, or in this browser
/// without one. A conversation's key names everyone in it, the character included, so each character's are its own.
/// </summary>
/// <remarks>
/// A conversation is archived together with the time of its latest page. It stays out of the Pages list until a page
/// newer than that arrives; then it is listed again, as any conversation with something new in it. Its pages are kept
/// either way: archiving changes only where Play lists it.
/// </remarks>
public sealed class ConversationArchive(PlaySettings settings)
{
	/// <summary>
	/// The most conversations kept archived, so the list stays under <see cref="PlayPreferences.ArchivedPagesMaxLength"/>;
	/// past it, the ones archived longest ago are listed again.
	/// </summary>
	public const int MaxKept = 300;

	/// <summary>Whether <paramref name="conversation"/> is archived: archived, and no page has arrived in it since.</summary>
	public bool IsArchived(CommConversation conversation)
		=> Archived().TryGetValue(conversation.Key, out var at) && conversation.LastAt.ToUnixTimeMilliseconds() <= at;

	/// <summary>Keeps <paramref name="conversation"/> out of the Pages list until a newer page arrives. False when it was not kept.</summary>
	public Task<bool> ArchiveAsync(CommConversation conversation)
	{
		var archived = Archived();
		archived[conversation.Key] = conversation.LastAt.ToUnixTimeMilliseconds();
		return SaveAsync(archived.OrderByDescending(pair => pair.Value).Take(MaxKept).ToDictionary(StringComparer.Ordinal));
	}

	/// <summary>Lists <paramref name="conversation"/> in Pages again. False when that was not kept.</summary>
	public Task<bool> RestoreAsync(CommConversation conversation)
	{
		var archived = Archived();
		return archived.Remove(conversation.Key) ? SaveAsync(archived) : Task.FromResult(true);
	}

	/// <summary>
	/// Keeps <paramref name="archived"/>. A write the account refuses is undone here too, so the Pages list goes on
	/// showing what the account holds rather than a change that was not kept.
	/// </summary>
	private async Task<bool> SaveAsync(Dictionary<string, long> archived)
	{
		var before = Archived();
		if (await settings.SetAsync(PlayPreferences.ArchivedPages, archived)) return true;
		await settings.SetAsync(PlayPreferences.ArchivedPages, before);
		return false;
	}

	private Dictionary<string, long> Archived()
		=> new(settings.Get<Dictionary<string, long>>(PlayPreferences.ArchivedPages, []), StringComparer.Ordinal);
}
