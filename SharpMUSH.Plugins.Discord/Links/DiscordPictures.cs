using System.Globalization;
using System.Text.RegularExpressions;
using MarkupString;
using MarkupString.Ansi;

namespace SharpMUSH.Plugins.Discord.Links;

/// <summary>
/// The pictures a Discord message carries, as the game shows them, and as they read in Discord again: a server's
/// custom emoji, a sticker, an image attached to the message.
/// </summary>
public static partial class DiscordPictures
{
	/// <summary>How wide a custom emoji is drawn in a line of text, in pixels; Discord's own size.</summary>
	public const int EmojiWidth = 22;

	/// <summary>How wide a sticker is drawn, in pixels; Discord's own size.</summary>
	public const int StickerWidth = 160;

	/// <summary>A custom emoji: its picture, standing in <c>:name:</c> for a client that shows no pictures.</summary>
	public static MString Emoji(string name, ulong id, bool animated)
		=> MarkupText.Image(EmojiUrl(id, animated), $":{name}:", EmojiWidth);

	public static string EmojiUrl(ulong id, bool animated)
		=> $"https://cdn.discordapp.com/emojis/{id.ToString(CultureInfo.InvariantCulture)}.{(animated ? "gif" : "png")}";

	/// <summary>
	/// The picture as Discord writes a custom emoji, <c>&lt;:name:id&gt;</c> (<c>&lt;a:name:id&gt;</c> when it moves), or
	/// null when it is not one.
	/// </summary>
	public static string? EmojiMention(ImageMarkup image)
		=> EmojiSource().Match(image.Source) is { Success: true } source
			&& image.Description is { } description && EmojiName().Match(description) is { Success: true } name
				? $"<{(source.Groups["ext"].Value == "gif" ? "a" : "")}:{name.Groups["name"].Value}:{source.Groups["id"].Value}>"
				: null;

	/// <summary>
	/// A sticker: its picture, standing in <c>Sticker: name</c> for a client that shows no pictures; just those words
	/// when Discord draws it as an animation, which is no picture a client can show.
	/// </summary>
	public static MString Sticker(string name, string? imageUrl)
		=> imageUrl is { Length: > 0 } url ? MarkupText.Image(url, $"Sticker: {name}", StickerWidth) : MarkupText.Plain($"Sticker: {name}");

	/// <summary>
	/// A file attached to a message, as a link to it under its name; an image is that picture, its name standing in for a
	/// client that shows no pictures.
	/// </summary>
	public static MString Attachment(DiscordAttachment attachment)
		=> MarkupText.Wrap(AnsiMarkup.Create(linkUrl: attachment.Url, linkKind: LinkKind.Url),
			attachment.IsImage ? MarkupText.Image(attachment.Url, attachment.FileName) : MarkupText.Plain(attachment.FileName));

	[GeneratedRegex(@"^https://cdn\.discordapp\.com/emojis/(?<id>\d+)\.(?<ext>png|gif)$")]
	private static partial Regex EmojiSource();

	[GeneratedRegex(@"^:(?<name>\w+):$")]
	private static partial Regex EmojiName();
}
