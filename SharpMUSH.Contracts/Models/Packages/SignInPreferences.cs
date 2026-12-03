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
	/// The character to sign in as: empty for the account's first character, <see cref="Last"/> for the one played last,
	/// or a character's objid (<c>#24:1764…</c>). One the account no longer owns is passed over for the first.
	/// </summary>
	public const string Character = "character";

	/// <summary><see cref="Character"/>'s value for the character played last.</summary>
	public const string Last = "last";

	/// <summary>The objid of the character the account played last, kept by the portal at each sign-in and switch.</summary>
	public const string LastCharacter = "last_character";

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Account,
		"Sign-in",
		"Which character the portal signs you in as.",
		[
			new(Character, PreferenceType.Text, "", [], null, null, 64, "Character at sign-in",
				"Empty for your first character, last for the one you played last, or a character's objid."),
			new(LastCharacter, PreferenceType.Text, "", [], null, null, 64, "Last character played",
				"Kept by the portal each time you sign in or switch characters.")
		]);
}
