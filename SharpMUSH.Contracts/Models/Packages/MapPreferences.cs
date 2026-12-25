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

	/// <summary>The picture that marks the character's own room, for the character alone: a tile set's, as <c>package/set/picture</c>, or an image's address. Empty for the turning crystal.</summary>
	public const string Marker = "marker";

	/// <summary>The attribute <see cref="Marker"/> is kept in.</summary>
	public const string MarkerAttribute = "PREF`PORTAL`MAP`MARKER";

	/// <summary>How large the marker is drawn: 1 for its ordinary size.</summary>
	public const string MarkerSize = "marker_size";

	/// <summary>The attribute <see cref="MarkerSize"/> is kept in.</summary>
	public const string MarkerSizeAttribute = "PREF`PORTAL`MAP`MARKER_SIZE";

	/// <summary>The smallest and the largest <see cref="MarkerSize"/>.</summary>
	public const double LeastMarkerSize = 0.5, MostMarkerSize = 3;

	/// <summary>The most characters <see cref="Marker"/> may have.</summary>
	public const int MarkerLength = 400;

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Character,
		"World map",
		"What the character looks at on the World map.",
		[
			new(Reality, PreferenceType.Text, "", [], null, null, 32, "Reality",
				"The layer of the reality drawn where a map has several, or empty for the first the character perceives."),
			new(Marker, PreferenceType.Text, "", [], null, null, MarkerLength, "Marker",
				"The picture that marks the character's own room: a tile set's picture (package/set/picture) or an image's address, or empty for the turning crystal."),
			new(MarkerSize, PreferenceType.Number, "1", [], (decimal)LeastMarkerSize, (decimal)MostMarkerSize, 0, "Marker size",
				"How large the marker is drawn: 1 for its ordinary size, 2 for twice that."),
		]);
}
