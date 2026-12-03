namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// Which character the account acts as when it signs in to the portal: the group <c>portal.signin</c>, kept on the
/// account (<c>#acct:&lt;key&gt;</c>). A tab that already acts as a character keeps it; this decides a fresh sign-in and
/// a remembered one in a new tab.
/// </summary>
public static class SignInPreferences
{
	/// <summary>The group's name within the portal's package id, <c>portal</c>.</summary>
	public const string GroupName = "signin";

	/// <summary>
	/// The character to sign in as, the one starred on the account page: its objid (<c>#24:1764…</c>), or empty for the
	/// account's first character. One the account no longer owns is passed over for the first.
	/// </summary>
	public const string Character = "character";

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Account,
		"Sign-in",
		"Which character the portal signs you in as.",
		[
			new(Character, PreferenceType.Text, "", [], null, null, 64, "Character at sign-in",
				"The starred character's objid, or empty for your first character.")
		]);
}
