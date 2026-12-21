
namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// The Play page's settings that follow the player, and how the portal shows a scene's story and a conversation: the
/// group <c>portal.play</c>, kept on the account
/// (<c>#acct:&lt;key&gt;</c>) as <c>PREF`PORTAL`PLAY`&lt;KEY&gt;</c>, so every computer and every character on it
/// shows the game the same way. What only suits one screen (the width, the input box's height, which panels are
/// open) stays in that browser.
/// </summary>
/// <remarks>
/// A Play feature that keeps a setting on the account adds its key here, with a default that matches Play without it.
/// A JSON key is stored with the version of its shape (<see cref="Preferences.Store"/>); a change to that shape
/// raises the key's version, and the feature's reader moves a value of an older version
/// (<c>PlaySettings.VersionOf</c>) to the new shape.
/// </remarks>
public static class PlayPreferences
{
	/// <summary>The group's name within the portal's package id, <c>portal</c>.</summary>
	public const string GroupName = "play";

	/// <summary>Whether the terminal shows the commands the player sends.</summary>
	public const string Echo = "echo";

	/// <summary>Whether pages stay in the Pages list, out of the main output.</summary>
	public const string HidePages = "hide_pages";

	/// <summary>Whether channel lines stay in their channel's view, out of the main output.</summary>
	public const string HideChannels = "hide_channels";

	/// <summary>Whether the empty input boxes show an example of what to type: commands in the main box, who a message goes to in a channel's or a conversation's.</summary>
	public const string InputExamples = "input_examples";

	/// <summary>
	/// The page conversations archived out of Play's Pages list: a JSON object of each one's key and the time, in
	/// milliseconds since 1970, of its latest page when it was archived. One is listed again once a later page arrives.
	/// A conversation's key names everyone in it, the character included, so each character's are its own.
	/// </summary>
	public const string ArchivedPages = "archived_pages";

	/// <summary>The longest the archived conversations may be when written out.</summary>
	public const int ArchivedPagesMaxLength = 32768;

	/// <summary>Whether a story shows each pose's portrait: in Play, and reading or watching a scene.</summary>
	public const string StoryPortraits = "story_portraits";

	/// <summary>Whether a story shows each pose's author's name beside it. A screen reader still hears the name.</summary>
	public const string StoryNames = "story_names";

	/// <summary>Whether a story shows the time of each pose.</summary>
	public const string StoryTimes = "story_times";

	/// <summary>
	/// How large a story writes its poses, as a percentage of the theme's text size: in Play's story, watching a scene
	/// live and reading one. The terminal, the menus and the rest of the page keep their size.
	/// </summary>
	public const string StoryTextSize = "story_text_size";

	/// <summary>The theme's own text size, which a story starts at.</summary>
	public const int StoryTextSizeDefault = 100;

	/// <summary>The sizes a reader picks from, smallest first; the account takes any whole percentage between the first and the last.</summary>
	public static IReadOnlyList<int> StoryTextSizes { get; } = [80, 90, 100, 110, 125, 150];

	/// <summary>Whether a channel's or a conversation's view shows the time of each line.</summary>
	public const string CommTimes = "comm_times";

	/// <summary>
	/// Whether a channel's or a conversation's view shows its lines as the terminal does, one line each with the name in
	/// it (<c>Name says, "text"</c>, <c>Name waves.</c>), rather than as a chat under the author's name and portrait.
	/// </summary>
	public const string CommClassic = "comm_classic";

	/// <summary>The player's alert rules: what to look for in the game's lines, and the colour, sound or notification a match gets.</summary>
	public const string Highlights = "highlights";

	/// <summary>
	/// The most characters the alert rules may take, written out. Under the attribute value limit of 64 KiB. The portal
	/// checks the length before it saves, since 50 long rules written with escaped characters can pass it.
	/// </summary>
	public const int HighlightsMaxLength = 64000;

	/// <summary>
	/// The account's channel groups: a JSON array of <c>{"name":…,"channels":[…]}</c>, each shown on the Play page
	/// as one view over its channels.
	/// </summary>
	public const string CommGroups = "commgroups";

	/// <summary>The input shortcuts' keys: a JSON list of <c>{"key":"F2","command":"look"}</c>.</summary>
	public const string Shortcuts = "shortcuts";

	/// <summary>The input shortcuts' channel leads: a JSON list of <c>{"lead":",","channel":"Public"}</c>.</summary>
	public const string ChannelLeads = "channel_leads";

	/// <summary>The input shortcuts' escape character, which sends a line as typed past the channel leads.</summary>
	public const string Escape = "escape";

	/// <summary>The longest the shortcut lists may be when written out.</summary>
	public const int ShortcutsMaxLength = 16384;

	/// <summary>Whether Play and the client play a sound when a new line arrives, as the <c>sound_</c> keys say.</summary>
	public const string Sounds = "sounds";

	/// <summary>The sound a new page plays.</summary>
	public const string SoundPages = "sound_pages";

	/// <summary>The sound a new channel line plays.</summary>
	public const string SoundChannels = "sound_channels";

	/// <summary>The sound any other new line plays: the room, emits, the game's replies.</summary>
	public const string SoundActivity = "sound_activity";

	/// <summary>
	/// How many seconds a kind of line (pages, channel lines, the rest) must have been quiet before its sound plays
	/// again, so a busy scene, a long listing or a replay after a reconnect plays one sound rather than one a line.
	/// </summary>
	public const string SoundQuiet = "sound_quiet";

	/// <summary>How loud the sounds play, alert rules' included, from 0 to 100.</summary>
	public const string SoundVolume = "sound_volume";

	/// <summary>Whether the sounds play only while the character is out of sight: the tab is not in front, or the client shows another character.</summary>
	public const string SoundBackground = "sound_background";

	/// <summary>The sounds the player starred in the sound picker: a JSON list of sound choices, kept first in it.</summary>
	public const string SoundFavorites = "sound_favorites";

	/// <summary>The sounds the player chose last in the sound picker: a JSON list of sound choices, newest first.</summary>
	public const string SoundRecent = "sound_recent";

	/// <summary>The most sounds the favourites keep.</summary>
	public const int SoundFavoritesMax = 40;

	/// <summary>The most sounds the recently chosen keep.</summary>
	public const int SoundRecentMax = 8;

	/// <summary>
	/// The portal's own sounds, <c>None</c> first. They are made in the browser, so they need no files. A kind of line
	/// can also play a sound from an installed sound pack, named <c>pack/sound</c> (<see cref="SoundMaxLength"/>).
	/// </summary>
	public static IReadOnlyList<string> SoundNames { get; } = ["None", "Chime", "Ping", "Knock", "Bell", "Pop", "Rise", "Chirp", "Tweet", "Warble"];

	/// <summary>The longest sound choice: a pack id, a slash and a sound id, each id at most 40 characters.</summary>
	public const int SoundMaxLength = 81;

	/// <summary>
	/// Whether the browser tab marks lines that arrived while it was out of sight: a dot on the tab's icon and the
	/// installed app's icon, and a mark in the tab's title, until the player comes back to the tab.
	/// </summary>
	public const string Badge = "badge";

	/// <summary>
	/// What the mark counts, one switch per source, as a JSON object of source to <c>true</c> or <c>false</c>:
	/// <c>pages</c>, <c>channels</c>, <c>mail</c>, and <c>app:&lt;slug&gt;</c> for each application that keeps an unread
	/// count. A source left out keeps its default; what the count leaves out only shows the dot.
	/// </summary>
	public const string BadgeSources = "badge_sources";

	/// <summary>The longest <see cref="BadgeSources"/> value.</summary>
	public const int BadgeSourcesMaxLength = 4096;

	/// <summary>The group's declaration.</summary>
	public static PackagePreferenceGroupSpec Group { get; } = new(
		GroupName,
		PreferenceScope.Account,
		"Play",
		"How the Play page, a scene's story and a conversation show the game, on every computer and every character of the account.",
		[
			Boolean(Echo, false, "Echo commands", "Show the commands you send in the output."),
			Boolean(HidePages, false, "Hide pages", "Keep pages in the Pages list, out of the main output."),
			Boolean(HideChannels, false, "Hide channel messages", "Keep channel lines in their channel's view, out of the main output."),
			Boolean(InputExamples, true, "Show input examples", "Show an example in an empty input box: commands to try in the main box, who the message goes to in a channel or conversation."),
			Boolean(StoryPortraits, true, "Story portraits", "Show each pose's portrait in a scene's story."),
			Boolean(StoryNames, true, "Story names", "Show each pose's author's name in a scene's story."),
			Boolean(StoryTimes, true, "Story times", "Show the time of each pose in a scene's story."),
			Integer(StoryTextSize, StoryTextSizeDefault, StoryTextSizes[0], StoryTextSizes[^1], "Scene text size",
				"How large a scene's story writes its poses, as a percentage of the theme's text size. The terminal keeps its own size."),
			Boolean(CommTimes, true, "Conversation times", "Show the time of each line in a channel or conversation."),
			Boolean(CommClassic, false, "Classic conversation lines", "Show a channel or conversation the way the terminal does: one line each, with the name in it."),
			Json(Highlights, "[]", HighlightsMaxLength, "Alerts",
				"Rules that colour, style, rewrite or hide a line or part of it, play a sound or raise a notification when a line from the game matches. Edited in Play's Alerts."),
			Json(ArchivedPages, "{}", ArchivedPagesMaxLength, "Archived conversations",
				"Page conversations kept out of Play's Pages list, each until a newer page arrives. Their pages are kept."),
			Json(CommGroups, "[]", 32768, "Channel groups", "Named sets of channels, each shown as one view with every line labelled with its channel."),
			Json(Shortcuts, "[]", ShortcutsMaxLength, "Input shortcut keys", "Function and number pad keys that run a command line on Play."),
			Json(ChannelLeads, "[]", ShortcutsMaxLength, "Channel leads", "Short leads that send the rest of a typed line to a channel."),
			Text(Escape, "/", 1, "Escape character", "A line that starts with it skips the channel leads and goes as typed."),
			Boolean(Sounds, false, "Notification sounds", "Play a sound when a new page, channel line or other line arrives in Play or the client."),
			Sound(SoundPages, "Chime", "Page sound", "The sound a new page plays: one of Play's own, or an installed sound pack's as pack/sound."),
			Sound(SoundChannels, "None", "Channel sound", "The sound a new channel line plays."),
			Sound(SoundActivity, "Ping", "Activity sound", "The sound any other new line plays: the room, emits, the game's replies."),
			Integer(SoundQuiet, 5, 1, 120, "Quiet time",
				"Seconds a kind of line must have been quiet before its sound plays again, so a burst of lines plays one sound."),
			Integer(SoundVolume, 60, 0, 100, "Sound volume", "How loud the sounds play, alert rules' included, from 0 to 100."),
			Boolean(SoundBackground, true, "Only while out of sight",
				"Play the sounds only while the character is out of sight: the tab is not in front, or the client shows another character."),
			Boolean(Badge, true, "Unread mark on the tab",
				"While the tab is out of sight, mark new lines with a dot on the tab's icon and a count in its title, until you come back to it."),
			Json(BadgeSources, "{}", BadgeSourcesMaxLength, "What the tab counts",
				"One switch per source the tab's count holds: pages, channel lines, mail and each application that keeps an unread count. Pages, mail and applications count unless turned off; channel lines only once turned on."),
			Json(SoundFavorites, "[]", (SoundMaxLength + 3) * SoundFavoritesMax + 2, "Favorite sounds",
				"Sounds starred in the sound picker, shown first there, as a list of sound names or pack/sound."),
			Json(SoundRecent, "[]", (SoundMaxLength + 3) * SoundRecentMax + 2, "Recently chosen sounds",
				"The sounds last chosen in the sound picker, newest first.")
		]);

	private static PackagePreferenceSpec Boolean(string key, bool fallback, string label, string description)
		=> new(key, PreferenceType.Boolean, fallback ? "1" : "0", [], null, null, Preferences.DefaultMaxLength, label, description);

	/// <summary>One of <see cref="SoundNames"/>, or an installed sound pack's sound as <c>pack/sound</c>; Play reads anything else as the default.</summary>
	private static PackagePreferenceSpec Sound(string key, string fallback, string label, string description)
		=> new(key, PreferenceType.Text, fallback, [], null, null, SoundMaxLength, label, description);

	/// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>.</summary>
	private static PackagePreferenceSpec Integer(string key, int fallback, int min, int max, string label, string description)
		=> new(key, PreferenceType.Integer, fallback.ToString(System.Globalization.CultureInfo.InvariantCulture), [], min, max,
			Preferences.DefaultMaxLength, label, description);

	/// <summary>A text preference holding at most <paramref name="maxLength"/> characters.</summary>
	private static PackagePreferenceSpec Text(string key, string fallback, int maxLength, string label, string description)
		=> new(key, PreferenceType.Text, fallback, [], null, null, maxLength, label, description);

	/// <summary>
	/// A JSON preference, such as a list of rules, holding at most <paramref name="maxLength"/> characters, its shape
	/// at <paramref name="version"/>.
	/// </summary>
	private static PackagePreferenceSpec Json(string key, string fallback, int maxLength, string label, string description,
		int version = 1)
		=> new(key, PreferenceType.Json, fallback, [], null, null, maxLength, label, description) { Version = version };
}
