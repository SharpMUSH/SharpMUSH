namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// How the portal's pop-up notices behave: the group <c>portal.notices</c>, kept on the account
/// (<c>#acct:&lt;key&gt;</c>) as <c>PREF`PORTAL`NOTICES`&lt;KEY&gt;</c>, so every computer and every character on it
/// gets the same ones.
/// </summary>
public static class NoticePreferences
{
	/// <summary>The group's name within the portal's package id, <c>portal</c>.</summary>
	public const string GroupName = "notices";

	/// <summary>
	/// Whether a new-mail pop-up closes by itself after <see cref="MailFadeAfter"/> (the default), rather than staying until
	/// closed.
	/// </summary>
	public const string MailFades = "mail_fades";

	/// <summary>How long a new-mail pop-up stays when <see cref="MailFades"/> is on. The pointer resting on it holds it open.</summary>
	public static readonly TimeSpan MailFadeAfter = TimeSpan.FromSeconds(10);

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Account,
		"Notices",
		"How the portal's pop-up notices behave, on every computer and every character of the account.",
		[
			new(MailFades, PreferenceType.Boolean, "1", [], null, null, Preferences.DefaultMaxLength,
				"New mail pop-ups close by themselves",
				"On, a new-mail pop-up closes after 10 seconds; off, it stays until you close it. The unread count on the Mail icon stays either way.")
		]);
}
