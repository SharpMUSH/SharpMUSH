using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Tests.DiscordPlugin;

public class DiscordInboundTests
{
	private const ulong Channel = 4242;
	private const ulong Ann = 1001;
	private static readonly DateTimeOffset Now = new(2026, 10, 15, 3, 0, 0, TimeSpan.Zero);
	private static readonly DiscordChannelLink Link = new(Channel, 900, 1, "general", "Guild", Now, "#1:1");

	private sealed class FakeGame : IDiscordFeedInput
	{
		public List<DiscordSpeech> Spoken { get; } = [];
		public List<long> Removed { get; } = [];
		public string? Refusal { get; set; }

		public Task<SpeechOutcome> SpeakAsync(DiscordSpeech speech, CancellationToken cancellationToken)
		{
			if (Refusal is { } reason)
			{
				return Task.FromResult<SpeechOutcome>(new Refused(reason));
			}

			Spoken.Add(speech);
			return Task.FromResult<SpeechOutcome>(new Spoken(Spoken.Count));
		}

		public Task<string?> NameAsync(string character, CancellationToken cancellationToken)
			=> Task.FromResult<string?>(character == "#5:1" ? "Annabel" : null);

		public Task<bool> RemoveLineAsync(long lineId, DiscordChannelLink link, ulong messageId, CancellationToken cancellationToken)
		{
			Removed.Add(lineId);
			return Task.FromResult(true);
		}
	}

	private sealed class FakeDiscord : IDiscordMessages
	{
		public List<ulong> Deleted { get; } = [];
		public List<(ulong User, string Text)> Told { get; } = [];

		public Task DeleteAsync(ulong channelId, ulong messageId, string reason, CancellationToken cancellationToken)
		{
			Deleted.Add(messageId);
			return Task.CompletedTask;
		}

		public Task DirectMessageAsync(ulong userId, string text, CancellationToken cancellationToken)
		{
			Told.Add((userId, text));
			return Task.CompletedTask;
		}
	}

	private sealed class Bridge
	{
		public IDiscordLinkStore Links { get; } = Substitute.For<IDiscordLinkStore>();
		public IDiscordAccountStore Accounts { get; } = Substitute.For<IDiscordAccountStore>();
		public MemorySpeakerStore Speakers { get; } = new();
		public MemoryMessagePairs Pairs { get; } = new();
		public FakeGame Game { get; } = new();
		public FakeDiscord Discord { get; } = new();
		public DiscordFilesBench Files { get; } = new();
		public DiscordInbound Inbound { get; }

		public Bridge()
		{
			Links.Get(Channel).Returns(Link);
			Inbound = new DiscordInbound(Links, Accounts, Speakers, Pairs, Game, Discord, Files.Files, NullLogger<DiscordInbound>.Instance);
		}

		public void Linked(ulong user)
			=> Accounts.Get(user).Returns(new DiscordAccountLink(user, "acct-1", "ann", Now));
	}

	private static DiscordIncoming Message(string content, ulong id = 777, ulong author = Ann, bool automated = false,
		ulong channel = Channel, DiscordAttachment[]? attachments = null, string? replyingTo = null, ulong? replyingToId = null,
		Dictionary<ulong, string>? users = null)
		=> new(id, channel, author, "ann", automated, content, attachments ?? [], replyingTo, replyingToId,
			users ?? new Dictionary<ulong, string>(), new Dictionary<ulong, string>(), new Dictionary<ulong, string>());

	[Test]
	public async Task UnrestrictedLinkedMemberWithoutSpeakerKeepsDiscordIdentity()
	{
		var bridge = new Bridge(); bridge.Linked(Ann);
		bridge.Links.Get(Channel).Returns(Link with { Unrestricted = true });
		await bridge.Inbound.ReceivedAsync(Message("Hello."), default);
		await Assert.That(bridge.Game.Spoken.Single().ExternalIdentity?.Provider).IsEqualTo("discord");
		await Assert.That(bridge.Game.Spoken.Single().ExternalIdentity?.Subject).IsEqualTo(Ann.ToString());
	}
	/// <summary>A member without a character keeps their Discord avatar, for the game to show beside the line.</summary>
	[Test]
	public async Task AMemberWithoutACharacter_KeepsTheirDiscordAvatar()
	{
		var bridge = new Bridge(); bridge.Links.Get(Channel).Returns(Link with { Unrestricted = true });
		await bridge.Inbound.ReceivedAsync(Message("Hello.") with { Picture = "https://cdn.discordapp.com/avatars/1/a.png" }, default);
		await Assert.That(bridge.Game.Spoken.Single().ExternalIdentity?.Picture)
			.IsEqualTo("https://cdn.discordapp.com/avatars/1/a.png");
	}

	/// <summary>A member speaking as a character brings their Discord avatar too, for when the character has no portrait.</summary>
	[Test]
	public async Task ALinkedMember_BringsTheirDiscordAvatar_ForACharacterWithoutAPortrait()
	{
		var bridge = new Bridge(); bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");
		await bridge.Inbound.ReceivedAsync(Message("Hello.") with { Picture = "https://cdn.discordapp.com/avatars/1/a.png" }, default);
		var speech = bridge.Game.Spoken.Single();
		await Assert.That(speech.Character).IsEqualTo("#5:1");
		await Assert.That(speech.ExternalIdentity).IsNull();
		await Assert.That(speech.Picture).IsEqualTo("https://cdn.discordapp.com/avatars/1/a.png");
	}

	[Test]
	public async Task ExternalNameNeverAddsTerminalControlCharacters()
	{
		var bridge = new Bridge(); bridge.Links.Get(Channel).Returns(Link with { Unrestricted = true });
		await bridge.Inbound.ReceivedAsync(Message("hello") with { AuthorName = "\u001b[31mGod\u202e" }, default);
		var identity = bridge.Game.Spoken.Single().ExternalIdentity!;
		await Assert.That(identity.Name.Contains('\u001b')).IsFalse();
		await Assert.That(identity.Name.Contains('\u202e')).IsFalse();
		await Assert.That(identity.DisplayName.StartsWith("[D] ")).IsTrue();
	}

	[Test]
	public async Task UnrestrictedMemberSpeaksWithAnExternalIdentity()
	{
		var bridge = new Bridge();
		var json = System.Text.Json.JsonSerializer.Serialize(Link);
		bridge.Links.Get(Channel).Returns(System.Text.Json.JsonSerializer.Deserialize<DiscordChannelLink>(json[..^1] + ",\"Unrestricted\":true}"));
		await bridge.Inbound.ReceivedAsync(Message("Hello, game."), CancellationToken.None);
		await Assert.That(bridge.Game.Spoken.Count).IsEqualTo(1);
		await Assert.That(bridge.Discord.Deleted).IsEmpty();
		await Assert.That(bridge.Game.Spoken.Single().Character).IsNullOrEmpty();
	}

	[Test]
	public async Task ALinkedMember_SpeaksAsTheirIdentity_WithTheMessageAsOrigin()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");

		await bridge.Inbound.ReceivedAsync(Message("Hello, game."), CancellationToken.None);

		var speech = bridge.Game.Spoken.Single();
		await Assert.That(speech.Character).IsEqualTo("#5:1");
		await Assert.That(speech.AccountId).IsEqualTo("acct-1");
		await Assert.That(speech.Style).IsEqualTo(FeedStyles.Say);
		await Assert.That(speech.Text.ToPlainText()).IsEqualTo("Hello, game.");
		await Assert.That(speech.Origin).IsEqualTo("discord/777");
		await Assert.That(bridge.Discord.Deleted).IsEmpty().Because("the original goes only once the game's version is posted");
	}

	[Test]
	[Arguments(":waves.", "pose", "waves.")]
	[Arguments(";'s here.", "semipose", "'s here.")]
	[Arguments(":", "say", ":")]
	public async Task ALeadingColon_Poses(string content, string style, string text)
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");

		await bridge.Inbound.ReceivedAsync(Message(content), CancellationToken.None);

		var speech = bridge.Game.Spoken.Single();
		await Assert.That(speech.Style).IsEqualTo(style);
		await Assert.That(speech.Text.ToPlainText()).IsEqualTo(text);
	}

	[Test]
	public async Task MentionsAndReplies_ReadAsSpeakingIdentities_OrDiscordNames()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");
		var users = new Dictionary<ulong, string> { [Ann] = "ann", [2002] = "Bob" };

		await bridge.Inbound.ReceivedAsync(Message("hi <@1001> and <@2002>", replyingTo: "ann", replyingToId: Ann, users: users,
			attachments: [new DiscordAttachment("map.png", "https://cdn.example/map.png")]), CancellationToken.None);

		await Assert.That(bridge.Game.Spoken.Single().Text.ToPlainText())
			.IsEqualTo("(replying to Annabel) hi @Annabel and @Bob map.png");
	}

	[Test]
	public async Task AStickerAlone_ReachesTheGame_AsItsPicture()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");

		await bridge.Inbound.ReceivedAsync(Message("") with
		{
			Stickers = [new DiscordSticker("Wave", "https://media.discordapp.net/stickers/55.png"), new DiscordSticker("Dance", null)],
		}, CancellationToken.None);

		var text = bridge.Game.Spoken.Single().Text;
		await Assert.That(text.ToPlainText()).IsEqualTo("Sticker: Wave Sticker: Dance");
		await Assert.That(text.Render(MarkupString.MarkupFormat.Html)).Contains("src=\"https://media.discordapp.net/stickers/55.png\"");
	}

	/// <summary>An attached image is shown as a picture, and its message stays in Discord, which deletes files with it.</summary>
	[Test]
	public async Task AnAttachedImage_IsAPicture_AndItsMessageStays()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");

		await bridge.Inbound.ReceivedAsync(Message("", id: 778,
			attachments: [new DiscordAttachment("map.png", "https://cdn.example/map.png", "image/png", 31)]), CancellationToken.None);
		await bridge.Inbound.ReceivedAsync(Message("plain", id: 779), CancellationToken.None);

		var spoken = bridge.Game.Spoken;
		await Assert.That(spoken[0].Text.Render(MarkupString.MarkupFormat.Html)).Contains("<img class=\"ms-image\" src=\"https://mush.example.com/api/discord/files/4242/778/31/");
		await Assert.That(spoken[0].Origin).IsEqualTo("discord/778/kept");
		await Assert.That(spoken[1].Origin).IsEqualTo("discord/779");
	}

	[Test]
	public async Task AnUnlinkedMember_IsRemoved_AndToldOnce()
	{
		var bridge = new Bridge();

		await bridge.Inbound.ReceivedAsync(Message("first", id: 1), CancellationToken.None);
		await bridge.Inbound.ReceivedAsync(Message("second", id: 2), CancellationToken.None);

		await Assert.That(bridge.Game.Spoken).IsEmpty();
		await Assert.That(bridge.Discord.Deleted).IsEquivalentTo(new ulong[] { 1, 2 });
		await Assert.That(bridge.Discord.Told.Single().Text).Contains("Type /link");
	}

	[Test]
	public async Task ALinkedMemberWithNoIdentity_IsToldOnce_AndTheirMessageStays()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);

		await bridge.Inbound.ReceivedAsync(Message("first", id: 1), CancellationToken.None);
		await bridge.Inbound.ReceivedAsync(Message("second", id: 2), CancellationToken.None);

		await Assert.That(bridge.Game.Spoken).IsEmpty();
		await Assert.That(bridge.Discord.Deleted).IsEmpty();
		await Assert.That(bridge.Discord.Told.Single().Text).Contains("@discord/speak 4242");
	}

	[Test]
	public async Task ARefusedLine_IsExplainedToItsAuthor()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");
		bridge.Game.Refusal = "Annabel is gagged.";

		await bridge.Inbound.ReceivedAsync(Message("hello"), CancellationToken.None);

		await Assert.That(bridge.Discord.Told.Single())
			.IsEqualTo((Ann, "Your message in #general did not reach the game: Annabel is gagged."));
		await Assert.That(bridge.Discord.Deleted).IsEmpty();
	}

	[Test]
	public async Task BotsWebhooksAndOtherChannels_AreIgnored()
	{
		var bridge = new Bridge();
		bridge.Linked(Ann);
		await bridge.Speakers.SetAsync(Ann, Channel, "#5:1");

		await bridge.Inbound.ReceivedAsync(Message("from a webhook", automated: true), CancellationToken.None);
		await bridge.Inbound.ReceivedAsync(Message("elsewhere", channel: 99), CancellationToken.None);

		await Assert.That(bridge.Game.Spoken).IsEmpty();
		await Assert.That(bridge.Discord.Told).IsEmpty();
	}

	[Test]
	public async Task DeletingAPostedMessage_TakesItsLinesOutOfRecall()
	{
		var bridge = new Bridge();
		await bridge.Pairs.SaveAsync(new DiscordMessagePair(500, Channel, [7, 8]));

		await bridge.Inbound.DeletedAsync(Channel, 501, CancellationToken.None);
		await bridge.Inbound.DeletedAsync(99, 500, CancellationToken.None);
		await Assert.That(bridge.Game.Removed).IsEmpty().Because("neither is the post");

		await bridge.Inbound.DeletedAsync(Channel, 500, CancellationToken.None);
		await Assert.That(bridge.Game.Removed).IsEquivalentTo(new long[] { 7, 8 });
		await Assert.That(bridge.Pairs.Get(500)).IsNull();
	}
}
