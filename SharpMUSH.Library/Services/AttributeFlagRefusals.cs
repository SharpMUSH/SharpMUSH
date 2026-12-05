using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// The attribute flags only some may set (<c>string_to_atrflagsets</c>, <c>src/attrib.c:248-252</c>), and the refusal
/// each gives. PennMUSH calls such a flag unrecognized; SharpMUSH says who may set it.
/// </summary>
public static class AttributeFlagRefusals
{
	private static readonly string[] Restricted = ["mortal_dark", "wizard", "wizard_dark"];

	/// <summary>The refusal for <paramref name="flag"/>, or null when anyone who may write the attribute may set it.</summary>
	public static PermissionRefusal? For(string flag)
		=> flag.ToUpperInvariant() switch
		{
			"MORTAL_DARK" => FlagRestricted(flag, "wizard", "royalty"),
			"WIZARD" => FlagRestricted(flag, "wizard", "royalty", "see_all"),
			"WIZARD_DARK" => PermissionRefusal.GodOnly(),
			_ => null
		};

	/// <summary>The refusal whose <see cref="PermissionRefusal.ReturnText"/> is <paramref name="returned"/>, if it is one of these.</summary>
	public static PermissionRefusal? FromReturn(string returned)
		=> Restricted.Select(For).FirstOrDefault(refusal => refusal?.ReturnText == returned);

	private static PermissionRefusal FlagRestricted(string flag, params string[] principals)
		=> new(nameof(Definitions.ErrorMessages.Notifications.PermissionDeniedFlagRestricted),
			Definitions.ErrorMessages.Notifications.PermissionDeniedFlagRestricted, flag.ToLowerInvariant(), string.Join(", ", principals));
}
