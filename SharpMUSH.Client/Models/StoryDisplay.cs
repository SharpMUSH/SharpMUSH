using System.Globalization;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Models;

/// <summary>
/// What a story shows beside each pose, as the reader chose in Game preferences or the story's Show menu
/// (<see cref="PlayPreferences.StoryPortraits"/>, <see cref="PlayPreferences.StoryNames"/>,
/// <see cref="PlayPreferences.StoryTimes"/>), and how large it writes the poses (<see cref="PlayPreferences.StoryTextSize"/>).
/// It changes only how this reader sees a scene; the poses keep their author and time. A story cascades it to its poses
/// (<c>StoryPose</c>); without one, everything shows at the theme's size.
/// </summary>
public sealed record StoryDisplay(bool Portraits, bool Names, bool Times)
{
	/// <summary>Everything shown, at the theme's size: the story as it reads without a choice.</summary>
	public static StoryDisplay All { get; } = new(true, true, true);

	/// <summary>
	/// How large the poses are written, as a percentage of the theme's text size, kept within
	/// <see cref="PlayPreferences.StoryTextSizes"/>' range.
	/// </summary>
	public int TextSize { get; init => field = ClampTextSize(value); } = PlayPreferences.StoryTextSizeDefault;

	/// <summary>
	/// The custom property a pose carries for its text size, <c>--story-text-scale</c>; null at the theme's size, so
	/// a pose that keeps it carries nothing.
	/// </summary>
	public string? TextScaleStyle => TextSize == PlayPreferences.StoryTextSizeDefault
		? null
		: string.Create(CultureInfo.InvariantCulture, $"--story-text-scale: {TextSize / 100m};");

	/// <summary>The reader's choice, as <paramref name="settings"/> hold it now.</summary>
	public static StoryDisplay From(PlaySettings settings) => new(
		settings.Get(PlayPreferences.StoryPortraits, true),
		settings.Get(PlayPreferences.StoryNames, true),
		settings.Get(PlayPreferences.StoryTimes, true))
	{
		TextSize = settings.Get(PlayPreferences.StoryTextSize, PlayPreferences.StoryTextSizeDefault)
	};

	/// <summary>
	/// The sizes to offer a reader whose size is <paramref name="current"/>: <see cref="PlayPreferences.StoryTextSizes"/>,
	/// with the current one in its place when it is not among them (set as a raw value in Game preferences).
	/// </summary>
	public static IReadOnlyList<int> TextSizeChoices(int current)
		=> PlayPreferences.StoryTextSizes.Contains(current)
			? PlayPreferences.StoryTextSizes
			: [.. PlayPreferences.StoryTextSizes.Append(current).Order()];

	/// <summary>The next of <see cref="PlayPreferences.StoryTextSizes"/> below <paramref name="current"/>; the smallest stays.</summary>
	public static int SmallerTextSize(int current)
		=> PlayPreferences.StoryTextSizes.LastOrDefault(size => size < current, ClampTextSize(current));

	/// <summary>The next of <see cref="PlayPreferences.StoryTextSizes"/> above <paramref name="current"/>; the largest stays.</summary>
	public static int LargerTextSize(int current)
		=> PlayPreferences.StoryTextSizes.FirstOrDefault(size => size > current, ClampTextSize(current));

	/// <summary><paramref name="size"/> within the range a reader may pick from.</summary>
	public static int ClampTextSize(int size)
		=> Math.Clamp(size, PlayPreferences.StoryTextSizes[0], PlayPreferences.StoryTextSizes[^1]);
}
