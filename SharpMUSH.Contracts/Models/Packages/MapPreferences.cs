namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// What a character looks at on the World map: the group <c>portal.map</c>, kept on the character. The map's own switch
/// writes it, and softcode that draws a map without naming a reality draws the same one.
/// </summary>
public static class MapPreferences
{
	/// <summary>The group's name within the portal's package id, <c>portal</c>.</summary>
	public const string GroupName = "map";

	/// <summary>The group's id.</summary>
	public const string GroupId = "portal." + GroupName;

	/// <summary>The layer of the reality last chosen, or empty for the first the character perceives. One the character does not perceive on a map is passed over there.</summary>
	public const string Reality = "reality";

	/// <summary>The attribute <see cref="Reality"/> is kept in.</summary>
	public const string RealityAttribute = "PREF`PORTAL`MAP`REALITY";

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Character,
		"World map",
		"What the character looks at on the World map.",
		[
			new(Reality, PreferenceType.Text, "", [], null, null, 32, "Reality",
				"The layer of the reality drawn where a map has several, or empty for the first the character perceives.")
		]);
}
