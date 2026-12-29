using System.Collections.Concurrent;
using System.Globalization;
using Discord.Net;
using MarkupString;
using MarkupString.Ansi;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Plugins.Discord.Links;

/// <summary>A file attached to a Discord message.</summary>
/// <param name="ContentType">Its media type, as Discord gives it, or null when Discord gives none.</param>
/// <param name="Id">Its Discord id.</param>
public sealed record DiscordAttachment(string FileName, string Url, string? ContentType = null, ulong Id = 0)
{
	/// <summary>A picture, which the game shows as one.</summary>
	public bool IsImage => ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>A sticker sent with a Discord message.</summary>
/// <param name="ImageUrl">Its picture, or null for a sticker Discord draws as an animation.</param>
public sealed record DiscordSticker(string Name, string? ImageUrl);

/// <summary>A message posted in a Discord channel, as the bridge needs it.</summary>
/// <param name="Automated">Posted by a bot or a webhook, the bot's own among them; never relayed, so nothing loops.</param>
/// <param name="ReplyingTo">The author of the message it replies to, by the name Discord shows, or null.</param>
/// <param name="ReplyingToId">That author's Discord id, so a linked author reads as their speaking identity.</param>
/// <param name="Users">The display name of each user it mentions.</param>
/// <param name="Picture">The author's avatar as Discord shows it in the server, as an image URL.</param>
/// <param name="Stickers">The stickers sent with it; null for none.</param>
public sealed record DiscordIncoming(
	ulong MessageId,
	ulong ChannelId,
	ulong AuthorId,
	string AuthorName,
	bool Automated,
	string Content,
	IReadOnlyList<DiscordAttachment> Attachments,
	string? ReplyingTo,
	ulong? ReplyingToId,
	IReadOnlyDictionary<ulong, string> Users,
	IReadOnlyDictionary<ulong, string> Channels,
	IReadOnlyDictionary<ulong, string> Roles,
	string Picture = "",
	IReadOnlyList<DiscordSticker>? Stickers = null);

/// <summary>A line to speak into a linked channel's feed, as a member's speaking identity.</summary>
/// <param name="AccountId">The game account the Discord author is linked to.</param>
/// <param name="Character">The speaking identity, by objid.</param>
/// <param name="Origin"><c>discord/&lt;message id&gt;</c>, so the line's way back out replaces the message; or
/// <c>discord/&lt;message id&gt;/kept</c> for a message with files attached, which stays, since Discord deletes a
/// message's files with it.</param>
/// <param name="Picture">The author's Discord avatar, as an image URL, for the game to show when the character has no
/// picture of its own; empty for none.</param>
public sealed record DiscordSpeech(DiscordChannelLink Link, string AccountId, string Character, string Style, MString Text,
	string Origin, ExternalFeedIdentity? ExternalIdentity = null, ulong AuthorId = 0, string Picture = "");

public readonly record struct Spoken(long LineId);

/// <param name="Reason">Why, said to the Discord author.</param>
public readonly record struct Refused(string Reason);

public union SpeechOutcome(Spoken, Refused);

/// <summary>The game's side of a Discord message: speaking it into a feed, and taking a line back out.</summary>
public interface IDiscordFeedInput
{
	/// <summary>
	/// Sends the line on the link's feed, from the character, once the character is still on the account, the account
	/// active, the character not gagged, and the feed's send lock passed.
	/// </summary>
	Task<SpeechOutcome> SpeakAsync(DiscordSpeech speech, CancellationToken cancellationToken);

	/// <summary>The character's name now, or null when it is gone.</summary>
	Task<string?> NameAsync(string character, CancellationToken cancellationToken);

	/// <summary>Takes a line out of its feed's recall, recording why in the audit log.</summary>
	/// <returns>Whether there was such a line.</returns>
	Task<bool> RemoveLineAsync(long lineId, DiscordChannelLink link, ulong messageId, CancellationToken cancellationToken);
}

/// <summary>
/// Brings members' messages in linked Discord channels into the game, each as a line on the channel's feed spoken by
/// the author's speaking identity there, and takes a line back out of recall when a moderator deletes its message.
/// </summary>
/// <remarks>
/// A message from an unlinked member is deleted, as the Linked role would have stopped it, and the member is told once
/// how to link. A linked member with no identity in the channel is told once how to choose one, and their message
/// stays. Nothing of the message is evaluated.
/// </remarks>
public sealed class DiscordInbound(
	IDiscordLinkStore links,
	IDiscordAccountStore accounts,
	IDiscordSpeakerStore speakers,
	IDiscordMessagePairs pairs,
	IDiscordFeedInput game,
	IDiscordMessages discord,
	DiscordFiles files,
	ILogger<DiscordInbound> logger)
{
	/// <summary>What each member has been told already this run, so a busy channel does not fill their DMs.</summary>
	private readonly ConcurrentDictionary<(ulong User, string About), bool> _told = new();

	public async Task ReceivedAsync(DiscordIncoming message, CancellationToken cancellationToken)
	{
		if (message.Automated || links.Get(message.ChannelId) is not { } link)
		{
			return;
		}

		var account = accounts.Get(message.AuthorId);
		if (!link.Unrestricted && account is not { Linked: true })
		{
			await RemoveUnlinkedAsync(message, link, cancellationToken);
			return;
		}

		var character = account is { Linked: true } ? speakers.Character(message.AuthorId, message.ChannelId) : null;
		if (!link.Unrestricted && character is null)
		{
			await TellOnceAsync(message.AuthorId, $"speak:{link.ChannelId}",
				$"Your message in #{link.ChannelName} did not reach the game: you have no character to speak as there. "
				+ $"In the game, as the character, type: @discord/speak {link.FeedKey}", cancellationToken);
			return;
		}

		var (style, content) = Styled(message.Content);
		var text = await TextAsync(message with { Content = content }, link, cancellationToken);
		if (text.ToPlainText().Trim().Length == 0)
		{
			return;
		}

		var speech = new DiscordSpeech(link, account?.AccountId ?? "", character ?? "", style, text, Origin(message),
			character is null ? new ExternalFeedIdentity("discord", message.AuthorId.ToString(CultureInfo.InvariantCulture), SafeName(message.AuthorName), message.Picture) : null, message.AuthorId,
			character is null ? "" : message.Picture);
		if (await game.SpeakAsync(speech, cancellationToken) is Refused refused)
		{
			await TellAsync(message.AuthorId, $"Your message in #{link.ChannelName} did not reach the game: {refused.Reason}",
				cancellationToken);
		}
	}

	/// <summary>Where a line came from: the member's message, and whether it stays (<see cref="DiscordSpeech.Origin"/>).</summary>
	public static string Origin(DiscordIncoming message)
		=> $"{DiscordChannelLink.FeedKind}/{message.MessageId.ToString(CultureInfo.InvariantCulture)}"
			+ (message.Attachments.Count > 0 ? KeptSuffix : "");

	/// <summary>Ends the origin of a line whose member's message stays in Discord.</summary>
	public const string KeptSuffix = "/kept";

	public static string SafeName(string name)
	{
		var safe = new string(name.Where(c => !char.IsControl(c) && c is not '\u202a' and not '\u202b' and not '\u202c' and not '\u202d' and not '\u202e' and not '\u2066' and not '\u2067' and not '\u2068' and not '\u2069').Take(80).ToArray()).Trim();
		return safe.Length == 0 ? "member" : safe;
	}

	/// <summary>A message the bot posted was deleted: the lines it carried leave the game's recall.</summary>
	public async Task DeletedAsync(ulong channelId, ulong messageId, CancellationToken cancellationToken)
	{
		if (pairs.Get(messageId) is not { } pair || pair.ChannelId != channelId || links.Get(channelId) is not { } link)
		{
			return;
		}

		foreach (var lineId in pair.LineIds)
		{
			await game.RemoveLineAsync(lineId, link, messageId, cancellationToken);
		}

		// Last, so a removal that fails part way leaves the pair for the lines still in recall.
		await pairs.RemoveAsync(messageId, cancellationToken);
	}

	/// <summary>
	/// A leading <c>:</c> poses and <c>;</c> semiposes, as with <c>@feed/send</c>; anything else is said.
	/// </summary>
	public static (string Style, string Content) Styled(string content) => content switch
	{
		[':', _, ..] => (FeedStyles.Pose, content[1..]),
		[';', _, ..] => (FeedStyles.SemiPose, content[1..]),
		_ => (FeedStyles.Say, content),
	};

	private async Task<MString> TextAsync(DiscordIncoming message, DiscordChannelLink link, CancellationToken cancellationToken)
	{
		var users = new Dictionary<ulong, string>();
		foreach (var (id, displayName) in message.Users)
		{
			users[id] = await SpeakerNameAsync(id, link, cancellationToken) ?? displayName;
		}

		List<MString> pieces = [];
		if (message.ReplyingTo is { } replyingTo)
		{
			var name = message.ReplyingToId is { } replyId ? await SpeakerNameAsync(replyId, link, cancellationToken) : null;
			pieces.Add(MarkupText.Plain($"(replying to {name ?? replyingTo}) "));
		}

		if (message.Content.Trim().Length > 0)
		{
			pieces.Add(DiscordInboundText.Parse(message.Content.Trim(), new DiscordMentionNames(users, message.Channels, message.Roles)));
		}

		foreach (var sticker in message.Stickers ?? [])
		{
			pieces.Add(MarkupText.Plain(pieces.Count == 0 ? "" : " "));
			pieces.Add(DiscordPictures.Sticker(sticker.Name, sticker.ImageUrl));
		}

		foreach (var attachment in message.Attachments)
		{
			pieces.Add(MarkupText.Plain(pieces.Count == 0 ? "" : " "));
			var address = await files.AddressAsync(new DiscordFileId(message.ChannelId, message.MessageId, attachment.Id),
				attachment.FileName, attachment.Url, cancellationToken);
			pieces.Add(DiscordPictures.Attachment(attachment with { Url = address }));
		}

		return MarkupText.Concat(pieces.ToArray());
	}

	/// <summary>The user's speaking identity on the link, by its name now; never one of their other characters.</summary>
	private async Task<string?> SpeakerNameAsync(ulong userId, DiscordChannelLink link, CancellationToken cancellationToken)
		=> speakers.Character(userId, link.ChannelId) is { } character ? await game.NameAsync(character, cancellationToken) : null;

	private async Task RemoveUnlinkedAsync(DiscordIncoming message, DiscordChannelLink link, CancellationToken cancellationToken)
	{
		try
		{
			await discord.DeleteAsync(message.ChannelId, message.MessageId, "Not linked to a game account", cancellationToken);
		}
		catch (Exception exception) when (exception is HttpException or HttpRequestException or TimeoutException)
		{
			logger.LogWarning("[Discord] Could not remove an unlinked member's message in #{Channel}: {Reason}",
				link.ChannelName, exception.Message);
		}

		await TellOnceAsync(message.AuthorId, "link",
			$"Only members linked to a game account may post in #{link.ChannelName}, so your message was removed. "
			+ "Type /link to link yours.", cancellationToken);
	}

	private async Task TellOnceAsync(ulong userId, string about, string text, CancellationToken cancellationToken)
	{
		if (_told.TryAdd((userId, about), true))
		{
			await TellAsync(userId, text, cancellationToken);
		}
	}

	/// <summary>A member who takes no DMs from the server's members is not told; that is theirs to choose.</summary>
	private async Task TellAsync(ulong userId, string text, CancellationToken cancellationToken)
	{
		try
		{
			await discord.DirectMessageAsync(userId, text, cancellationToken);
		}
		catch (Exception exception) when (exception is HttpException or HttpRequestException or TimeoutException)
		{
			logger.LogDebug("[Discord] Could not send a DM: {Reason}", exception.Message);
		}
	}
}
