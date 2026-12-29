using System.Buffers;
using System.Text.RegularExpressions;
using MarkupString;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Discord.Outbox;

namespace SharpMUSH.Plugins.Discord.Links;

/// <summary>How a feed line reads in Discord: posted under the speaker's name, its text as Markdown.</summary>
public static partial class DiscordLineText
{
	/// <summary>Discord takes a webhook name of 1 to 80 characters.</summary>
	public const int MaxSpeaker = 80;

	/// <summary>The name a line goes out under when its speaker's name leaves nothing Discord accepts.</summary>
	public const string FallbackSpeaker = "Game";

	/// <summary>
	/// A pose reads as the game shows it, in italics: <c>*Alice waves.*</c>. A line the system formatted once for
	/// everyone (a channel line after its mogrifier) goes out as delivered. A Discord member speaking without a
	/// character goes out under their own name, as Discord showed it, not the game's tagged one.
	/// </summary>
	public static OutboundLine From(SharpFeedMessage message)
	{
		var name = message.ExternalIdentity is { } external ? external.Name
			: string.IsNullOrWhiteSpace(message.DisplayName) ? message.SpeakerName : message.DisplayName;
		var text = message.Line is { } line
			? Markdown(line)
			: message.Style switch
			{
				FeedStyles.Pose => Italic(Markdown(MarkupText.Concat([MarkupText.Plain($"{name} "), message.Text]))),
				FeedStyles.SemiPose => Italic(Markdown(MarkupText.Concat([MarkupText.Plain(name), message.Text]))),
				_ => Markdown(message.Text),
			};
		return new OutboundLine(Speaker(name), null, text, message.At);
	}

	/// <summary>
	/// A webhook name Discord accepts: whitespace runs as one space, at most <see cref="MaxSpeaker"/> characters, and
	/// "discord" and "clyde", which Discord refuses in webhook names, broken by a zero-width space.
	/// </summary>
	public static string Speaker(string name)
	{
		var speaker = Whitespace().Replace(name, " ").Trim();
		speaker = Reserved().Replace(speaker, match => $"{match.Value[0]}​{match.Value[1..]}");
		if (speaker.Length > MaxSpeaker)
		{
			speaker = speaker[..MaxSpeaker].TrimEnd();
		}

		return speaker.Length == 0 ? FallbackSpeaker : speaker;
	}

	private static string Markdown(MarkupText text)
		=> Bounded(Unlinked(text.Render(MarkupFormat.Markdown, Registry()))).Trim();

	/// <summary>
	/// A linked picture as its bare address, followed by the link's own address when that is another one. Discord makes no
	/// link whose words are an address: it would show the brackets.
	/// </summary>
	private static string Unlinked(string markdown)
		=> LinkedPicture().Replace(markdown, match => SameAddress(match.Groups["link"].Value, match.Groups["picture"].Value)
			? match.Groups["address"].Value
			: $"{match.Groups["address"].Value} {AddressEdge}{match.Groups["link"].Value}{AddressEdge}");

	/// <summary>A Markdown link writes the brackets in its address percent-encoded; a picture's address keeps them.</summary>
	private static bool SameAddress(string link, string picture)
		=> Uri.UnescapeDataString(link) == Uri.UnescapeDataString(picture);

	/// <summary>
	/// Marks each side of a picture's address while it renders, since the emitter cannot see the text beside it. Where
	/// text touches the address, the mark becomes a space, so Discord reads the address alone; elsewhere it goes.
	/// </summary>
	private const char AddressEdge = '\uE000';

	private static string Bounded(string markdown)
		=> Boundary().Replace(markdown.Replace($"{AddressEdge}{AddressEdge}", " ", StringComparison.Ordinal), " ")
			.Replace(AddressEdge.ToString(), "", StringComparison.Ordinal);

	/// <summary>The registry the game renders with, and the one built from it for Discord.</summary>
	private sealed record Registries(MarkupRegistry Game, MarkupRegistry Discord);

	/// <summary>Swapped whole, so a reader on another thread sees one pair or the other.</summary>
	private static Registries? _registries;

	/// <summary>The game's own registry, with pictures written as Discord shows them (<see cref="DiscordPictureEmitter"/>).</summary>
	private static MarkupRegistry Registry()
	{
		var game = MarkupRegistry.Default;
		if (Volatile.Read(ref _registries) is { } built && ReferenceEquals(built.Game, game))
		{
			return built.Discord;
		}

		var discord = game.With(new DiscordPictureEmitter());
		Volatile.Write(ref _registries, new Registries(game, discord));
		return discord;
	}

	/// <summary>
	/// A picture as Discord shows one: a custom emoji as <c>&lt;:name:id&gt;</c>, anything else by its bare address,
	/// which Discord embeds; Discord draws no Markdown image. A picture with no web address keeps its words.
	/// </summary>
	private sealed class DiscordPictureEmitter : IMarkupEmitter
	{
		public Type MarkupType => typeof(ImageMarkup);

		public MarkupFormat Format => MarkupFormat.Markdown;

		public void Emit(IMarkup markup, ReadOnlySpan<char> body, in EmitContext context, IBufferWriter<char> output)
		{
			var image = (ImageMarkup)markup;
			var written = DiscordPictures.EmojiMention(image) ?? WebAddress(image.Source);
			if (written is null)
			{
				output.Write(body);
			}
			else if (image.StartsPicture(context))
			{
				if (written.StartsWith('<'))
				{
					output.Write(written);
				}
				else
				{
					output.Write([AddressEdge]);
					output.Write(written);
					output.Write([AddressEdge]);
				}
			}
		}

		private static string? WebAddress(string source)
			=> Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
				&& !source.Any(char.IsWhiteSpace)
					? source
					: null;
	}

	/// <summary>Markdown italics need no space just inside the asterisks, which <see cref="Markdown"/> has trimmed.</summary>
	private static string Italic(string text) => text.Length == 0 ? text : $"*{text}*";

	/// <summary>A Markdown link whose words are one picture's address.</summary>
	[GeneratedRegex(@"\[(?<address>\uE000(?<picture>[^\uE000]+)\uE000)\]\((?<link>[^()\s]+)\)")]
	private static partial Regex LinkedPicture();

	/// <summary>An address edge with text on both sides.</summary>
	[GeneratedRegex(@"(?<=\S)\uE000(?=\S)")]
	private static partial Regex Boundary();

	[GeneratedRegex(@"\s+")]
	private static partial Regex Whitespace();

	[GeneratedRegex("discord|clyde", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex Reserved();
}
