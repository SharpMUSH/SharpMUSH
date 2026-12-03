using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Authentication;

/// <summary>
/// The character an account signs in as when the tab names none, as the account chose (<see cref="SignInPreferences"/>):
/// a particular one, or the one played last, which this keeps up to date. Without a choice, or for a character the
/// account no longer owns, there is none and the caller falls back to the first.
/// </summary>
public sealed class SignInCharacter(IPreferenceService preferences)
{
	private static readonly string GroupId = Preferences.GroupId(BuiltInPreferences.PackageId, SignInPreferences.GroupName);

	/// <summary>The character the account chose to sign in as, among <paramref name="characters"/>; null for none.</summary>
	public async ValueTask<SharpPlayer?> PreferredAsync(string accountId, IReadOnlyList<SharpPlayer> characters,
		CancellationToken cancellationToken = default)
	{
		if (await ReadAsync(accountId, cancellationToken) is not { } read) return null;
		var choice = read.GetValueOrDefault(SignInPreferences.Character, "").Trim();
		var wanted = string.Equals(choice, SignInPreferences.Last, StringComparison.OrdinalIgnoreCase)
			? read.GetValueOrDefault(SignInPreferences.LastCharacter, "")
			: choice;
		return DBRef.TryParse(wanted, out var objid) && objid is { CreationMilliseconds: { } created } dbref
			? characters.FirstOrDefault(c => c.Object.Key == dbref.Number && c.Object.CreationTime == created)
			: null;
	}

	/// <summary>Notes <paramref name="character"/> as the one the account played last. Best-effort: signing in goes on without it.</summary>
	public async ValueTask RememberAsync(string accountId, SharpPlayer character, CancellationToken cancellationToken = default)
	{
		if (await HolderAsync(accountId, cancellationToken) is not ({ } group, { } holder)) return;
		await preferences.WriteAsync(group, holder,
			new Dictionary<string, string> { [SignInPreferences.LastCharacter] = $"#{character.Object.Key}:{character.Object.CreationTime}" },
			cancellationToken);
	}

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
