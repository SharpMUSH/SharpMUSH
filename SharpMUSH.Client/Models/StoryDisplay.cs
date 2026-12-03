using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Models;

/// <summary>
/// What a story shows beside each pose, as the reader chose in Game preferences or the story's Show menu
/// (<see cref="PlayPreferences.StoryPortraits"/>, <see cref="PlayPreferences.StoryNames"/>,
/// <see cref="PlayPreferences.StoryTimes"/>). It changes only how this reader sees a scene; the poses keep their
/// author and time. A story cascades it to its poses (<c>StoryPose</c>); without one, everything shows.
/// </summary>
public sealed record StoryDisplay(bool Portraits, bool Names, bool Times)
{
	/// <summary>Everything shown: the story as it reads without a choice.</summary>
	public static StoryDisplay All { get; } = new(true, true, true);

	/// <summary>The reader's choice, as <paramref name="settings"/> hold it now.</summary>
	public static StoryDisplay From(PlaySettings settings) => new(
		settings.Get(PlayPreferences.StoryPortraits, true),
		settings.Get(PlayPreferences.StoryNames, true),
		settings.Get(PlayPreferences.StoryTimes, true));
}
