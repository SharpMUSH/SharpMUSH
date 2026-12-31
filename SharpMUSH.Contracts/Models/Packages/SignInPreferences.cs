namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// Which character the account acts as when it signs in to the portal: the group <c>portal.signin</c>, kept on the
/// account (<c>#acct:&lt;key&gt;</c>). A tab that already acts as a character keeps it; this decides a fresh sign-in and
/// a remembered one in a new tab. It also holds which characters the portal leaves out of its character lists.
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

	/// <summary>
	/// The characters the player keeps out of the portal's character lists (the switcher, Play's and the client's), as
	/// objids with a space between; empty for none. The account page still lists every one.
	/// </summary>
	public const string Unlisted = "unlisted";

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Account,
		"Sign-in",
		"Which character the portal signs you in as, and which ones it leaves out of its lists.",
		[
			new(Character, PreferenceType.Text, "", [], null, null, 64, "Character at sign-in",
				"The starred character's objid, or empty for your first character."),
			new(Unlisted, PreferenceType.Text, "", [], null, null, 4000, "Unlisted characters",
				"The objids of the characters left out of the character lists, with a space between.")
		]);
}
