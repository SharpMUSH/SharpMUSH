using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>
/// A package whose feeds (<c>help @feed</c>) are listed beside the channels and used as they are: a radio's
/// frequencies, say. It fills the <c>comm-feed/sources</c> slot.
/// </summary>
/// <param name="Kind">The feed kind, <c>radio</c>.</param>
/// <param name="Title">What the package calls its section: <c>Radio</c>.</param>
/// <param name="Icon">A Material icon's name for its rows (<see cref="AppIcons"/>), or null.</param>
public sealed record CommSource(string Kind, string Title, CommSourceCommands Commands, string? Icon = null);

/// <summary>
/// The game commands behind a source's controls. <c>{channel}</c> stands for the row's name and <c>{text}</c> for
/// what the player typed. A command left out is a control the portal does not offer.
/// </summary>
public sealed record CommSourceCommands(
	string? Send = null, string? Join = null, string? Leave = null, string? Gag = null, string? Ungag = null, string? Who = null)
{
	/// <summary><paramref name="command"/> for <paramref name="channel"/>, its name and the text each one literal argument.</summary>
	public static string Fill(string command, CommChannel channel, string text = "") =>
		string.Join(ChannelBrowserService.Argument(channel.Argument),
			command.Split("{channel}").Select(part => part.Replace("{text}", MushComposeEncoder.Encode(text), StringComparison.Ordinal)));
}

/// <summary>What the feed's keys are called on screen.</summary>
public static class CommFeedNames
{
	extension(ICommFeed feed)
	{
		/// <summary>The channel or listed feed <paramref name="key"/> names, or null.</summary>
		public CommChannel? Channel(string? key) =>
			feed.Channels.FirstOrDefault(channel => string.Equals(channel.Name, key, StringComparison.OrdinalIgnoreCase));

		/// <summary>
		/// The name to show for <paramref name="key"/>: <c>#Public</c> for a channel, a package's own name for one of its
		/// feeds, and the feed itself (<c>radio/3</c>) for one that is no longer listed.
		/// </summary>
		public string DisplayName(string key) =>
			feed.Channel(key)?.DisplayName
			?? (CommFeedKey.Read(key) is { } named ? $"{named.Kind}/{named.Key}" : $"#{key}");
	}
}
