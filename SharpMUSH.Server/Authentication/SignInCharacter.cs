using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Authentication;

/// <summary>
/// The character an account signs in as when the tab names none: the one it starred (<see cref="SignInPreferences"/>).
/// Without one, or for a character the account no longer owns, there is none and the caller falls back to the first it lists.
/// </summary>
public sealed class SignInCharacter(IPreferenceService preferences)
{
	private static readonly string GroupId = Preferences.GroupId(BuiltInPreferences.PackageId, SignInPreferences.GroupName);

	/// <summary>The character the account chose to sign in as, among <paramref name="characters"/>; null for none.</summary>
	public async ValueTask<SharpPlayer?> PreferredAsync(string accountId, IReadOnlyList<SharpPlayer> characters,
		CancellationToken cancellationToken = default)
	{
		if (await ReadAsync(accountId, cancellationToken) is not { } read) return null;
		var starred = read.GetValueOrDefault(SignInPreferences.Character, "").Trim();
		return DBRef.TryParse(starred, out var objid) && objid is { CreationMilliseconds: { } created } dbref
			? characters.FirstOrDefault(c => c.Object.Key == dbref.Number && c.Object.CreationTime == created)
			: null;
	}

	/// <summary>The characters the account keeps out of the portal's character lists (<see cref="SignInPreferences.Unlisted"/>).</summary>
	public async ValueTask<IReadOnlySet<DBRef>> UnlistedAsync(string accountId, CancellationToken cancellationToken = default)
		=> await ReadAsync(accountId, cancellationToken) is { } read
			? read.GetValueOrDefault(SignInPreferences.Unlisted, "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
				.Select(typed => DBRef.TryParse(typed, out var objid) ? objid : null).OfType<DBRef>().ToHashSet()
			: new HashSet<DBRef>();

	private async ValueTask<Dictionary<string, string>?> ReadAsync(string accountId, CancellationToken cancellationToken)
	{
		if (await HolderAsync(accountId, cancellationToken) is not ({ } group, { } holder)) return null;
		return (await preferences.ReadAsync(group, holder, cancellationToken))
			.ToDictionary(reading => reading.Spec.Key, reading => reading.Value, StringComparer.OrdinalIgnoreCase);
	}

	private async ValueTask<(PreferenceGroup Group, DBRef Holder)?> HolderAsync(string accountId, CancellationToken cancellationToken)
	{
		if (await preferences.FindGroupAsync(GroupId, cancellationToken) is not PreferenceGroup group) return null;
		return await preferences.HolderAsync(group, accountId, null, cancellationToken) is DBRef holder ? (group, holder) : null;
	}
}
