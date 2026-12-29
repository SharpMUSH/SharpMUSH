using MarkupString;
using MarkupString.Ansi;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Discord.Links;

namespace SharpMUSH.Tests.DiscordPlugin;

public class DiscordLineTextTests
{
	private static readonly DateTimeOffset Now = new(2026, 10, 15, 3, 0, 0, TimeSpan.Zero);

	private static SharpFeedMessage Message(string style, string text, string name = "Alice", string display = "",
		MString? line = null)
		=> Message(style, MString.Plain(text), name, display, line);

	private static SharpFeedMessage Message(string style, MString text, string name = "Alice", string display = "",
		MString? line = null)
		=> new(1, "discord", "123", Now, new DBRef(5), name, new DBRef(5), name, null, "", style, text, display, line);

	[Test]
	[Arguments("say", "Hello there.", "Hello there.")]
	[Arguments("pose", "waves.", "*Alice waves.*")]
	[Arguments("semipose", "'s here.", "*Alice's here.*")]
	[Arguments("emit", "The lights flicker.", "The lights flicker.")]
	public async Task EachStyle_ReadsAsTheGameShowsIt(string style, string text, string expected)
	{
		var line = DiscordLineText.From(Message(style, text));

		await Assert.That(line.Speaker).IsEqualTo("Alice");
		await Assert.That(line.Text).IsEqualTo(expected);
		await Assert.That(line.At).IsEqualTo(Now);
	}

	[Test]
	public async Task MarkdownInTheText_IsEscaped_SoItReadsAsTyped()
	{
		var line = DiscordLineText.From(Message("say", "a *b* c"));

		await Assert.That(line.Text).IsEqualTo(@"a \*b\* c");
	}

	[Test]
	public async Task Bold_BecomesDiscordBold_AndColourIsDropped()
	{
		var text = MarkupText.Concat(
			MarkupText.Concat(MarkupText.Wrap(AnsiMarkup.Create(bold: true), MarkupText.Plain("Loud")), MarkupText.Plain(" and ")),
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), MarkupText.Plain("red")));

		var line = DiscordLineText.From(Message("say", text));

		await Assert.That(line.Text).IsEqualTo("**Loud** and red");
	}

	[Test]
	public async Task TheChosenName_IsWhatTheLineGoesOutUnder()
	{
		var line = DiscordLineText.From(Message("pose", "salutes.", display: "Captain"));

		await Assert.That(line.Speaker).IsEqualTo("Captain");
		await Assert.That(line.Text).IsEqualTo("*Captain salutes.*");
	}

	[Test]
	public async Task AMemberWithoutACharacter_GoesOutUnderTheirDiscordName()
	{
		var identity = new ExternalFeedIdentity("discord", "251506208924499969", "Mercutio");
		var message = Message("pose", "waves.", name: identity.DisplayName, display: identity.DisplayName) with { ExternalIdentity = identity };

		var line = DiscordLineText.From(message);

		await Assert.That(line.Speaker).IsEqualTo("Mercutio");
		await Assert.That(line.Text).IsEqualTo("*Mercutio waves.*");
	}

	[Test]
	public async Task ALineTheSystemFormatted_GoesOutAsDelivered()
	{
		var line = DiscordLineText.From(Message("say", "hi", line: MString.Plain("[Public] Alice says, \"hi\"")));

		await Assert.That(line.Text).IsEqualTo("\\[Public\\] Alice says, \"hi\"");
	}

	[Test]
	[Arguments("Discord Fan", "D​iscord Fan")]
	[Arguments("clyde", "c​lyde")]
	[Arguments("  Two   words ", "Two words")]
	[Arguments("   ", DiscordLineText.FallbackSpeaker)]
	public async Task Speaker_IsANameDiscordTakes(string name, string expected)
		=> await Assert.That(DiscordLineText.Speaker(name)).IsEqualTo(expected);

	[Test]
	public async Task Speaker_IsCutTo80Characters()
		=> await Assert.That(DiscordLineText.Speaker(new string('a', 100)).Length).IsEqualTo(DiscordLineText.MaxSpeaker);

	/// <summary>A member's custom emoji comes back to Discord as the emoji, not its name.</summary>
	[Test]
	public async Task CustomEmojiFromDiscord_GoBackAsTheEmoji()
	{
		var text = DiscordInboundText.Parse("nice <:blobwave:123> <a:party:456>", DiscordMentionNames.None);

		var line = DiscordLineText.From(Message("say", text));

		await Assert.That(line.Text).IsEqualTo("nice <:blobwave:123> <a:party:456>");
	}

	/// <summary>Discord draws no Markdown image; a bare address it embeds.</summary>
	[Test]
	public async Task APicture_GoesOutAsItsAddress()
	{
		var text = MarkupText.Concat(MarkupText.Plain("look "), MarkupText.Image("https://i.imgur.com/s56FEDy.gif"));

		var line = DiscordLineText.From(Message("say", text));

		await Assert.That(line.Text).IsEqualTo("look https://i.imgur.com/s56FEDy.gif");
	}

	/// <summary>A semi-pose's name runs straight into its text, so a picture there would take the name into its address.</summary>
	[Test]
	public async Task ASemiPoseStartingWithAPicture_KeepsTheNameApart()
	{
		var line = DiscordLineText.From(Message("semipose", MarkupText.Image("https://example.org/map.png")));

		await Assert.That(line.Text).IsEqualTo("*Alice https://example.org/map.png*");
	}

	/// <summary>Text or another picture touching an address would become part of it.</summary>
	[Test]
	public async Task APictureTouchingText_IsSetApartFromIt()
	{
		var text = MarkupText.Concat([MarkupText.Plain("a"), MarkupText.Image("https://example.org/map.png"),
			MarkupText.Image("https://example.org/key.png"), MarkupText.Plain("next "),
			DiscordInboundText.Parse("<:blobwave:123>", DiscordMentionNames.None), MarkupText.Plain("!")]);

		var line = DiscordLineText.From(Message("say", text));

		await Assert.That(line.Text).IsEqualTo("a https://example.org/map.png https://example.org/key.png next <:blobwave:123>!");
	}

	/// <summary>
	/// An image a member attached is a link around its picture. Repeated in the game, it goes back to Discord as one address.
	/// </summary>
	[Test]
	[Arguments("https://mush.example.com/api/discord/files/1/2/3/sig/map.png")]
	[Arguments("https://mush.example.com/map(1).png")]
	public async Task AnAttachedImage_GoesBackAsItsAddress(string address)
	{
		var image = DiscordPictures.Attachment(new DiscordAttachment("map.png", address, "image/png"));

		var line = DiscordLineText.From(Message("say", MarkupText.Concat([MarkupText.Plain("see"), image, image, MarkupText.Plain("!")])));

		await Assert.That(line.Text).IsEqualTo($"see {address} {address} !");
	}

	[Test]
	public async Task APictureLinkedElsewhere_GoesOutAsBothAddresses()
	{
		var text = MarkupText.Wrap(AnsiMarkup.Create(linkUrl: "https://example.org/shop", linkKind: LinkKind.Url),
			MarkupText.Image("https://example.org/map.png"));

		var line = DiscordLineText.From(Message("say", text));

		await Assert.That(line.Text).IsEqualTo("https://example.org/map.png https://example.org/shop");
	}

	[Test]
	public async Task APictureWithNoWebAddress_GoesOutAsItsWords()
	{
		var line = DiscordLineText.From(Message("say", MarkupText.Image("logo.png", "the logo")));

		await Assert.That(line.Text).IsEqualTo("the logo");
	}
}
