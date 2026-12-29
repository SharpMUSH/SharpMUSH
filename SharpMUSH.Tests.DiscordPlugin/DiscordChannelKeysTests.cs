using Discord;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Members;
using SharpMUSH.Plugins.Discord.Outbox;

namespace SharpMUSH.Tests.DiscordPlugin;

/// <summary>A linked channel with a lock: who the bot lets see it on Discord, over a Discord held in memory.</summary>
public class DiscordChannelKeysTests
{
	private const ulong Channel = 42;
	private const ulong Ann = 101;
	private const ulong Bo = 102;
	private const string Lock = "role^group-navy";

	/// <summary>The accounts that pass the lock.</summary>
	private sealed class Game : IDiscordKeyCheck
	{
		public HashSet<string> Passing { get; } = [];

		public bool Broken { get; set; }

		public Task<string?> ProblemAsync(DiscordChannelKey key, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

		public Task<bool> PassesAsync(DiscordChannelLink link, AnySharpObject character, CancellationToken cancellationToken) => throw new NotSupportedException();

		public Task<bool> AccountPassesAsync(DiscordChannelLink link, string accountId, CancellationToken cancellationToken)
			=> Broken ? throw new InvalidOperationException("Softcode failed") : Task.FromResult(Passing.Contains(accountId));

		public Task<Found<string>> SetByAsync(DiscordChannelKey key, CancellationToken cancellationToken) => Task.FromResult<Found<string>>(new NotFound());
	}

	private sealed class Harness
	{
		public MemoryLinks Links { get; } = new();
		public FakeDiscordServer Discord { get; } = new();
		public Game Game { get; } = new();
		public Dictionary<ulong, DiscordAccountLink> Accounts { get; } = new()
		{
			[Ann] = new(Ann, "ann", "ann", DateTimeOffset.UnixEpoch),
			[Bo] = new(Bo, "bo", "bo", DateTimeOffset.UnixEpoch),
		};
		public DiscordChannelKeys Keys { get; }
		public DiscordChannelAccess Gate { get; }
		public DiscordLinkMutationGate Mutations { get; } = new();

		public Harness()
		{
			var accounts = Substitute.For<IDiscordAccountStore>();
			accounts.List().Returns(_ => [.. Accounts.Values]);
			accounts.Get(Arg.Any<ulong>()).Returns(call => Accounts.GetValueOrDefault(call.Arg<ulong>()));
			accounts.ForAccount(Arg.Any<string>()).Returns(call => Accounts.Values.FirstOrDefault(link => link.AccountId == call.Arg<string>()));
			Keys = new DiscordChannelKeys(Links, accounts, Discord, Game, Mutations, TimeProvider.System, NullLogger<DiscordChannelKeys>.Instance);
			var posting = Substitute.For<IDiscordPermissionChannel>();
			posting.EveryoneRoleId.Returns(1UL);
			posting.LinkedRoleId.Returns(2UL);
			posting.ReadAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(OverwritePermissions.InheritAll);
			var permissions = Substitute.For<IDiscordPermissionChannels>();
			permissions.OpenAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(posting));
			Gate = new DiscordChannelAccess(Links, permissions, Mutations, Keys);
			Links.SaveAsync(new DiscordChannelLink(Channel, 9, 8, "navy", "Guild", DateTimeOffset.UnixEpoch, "#1:1", PermissionHistoryKnown: true));
		}

		public DiscordChannelKey? Key => Links.Get(Channel)?.Key;

		public async Task LockedAsync(params string[] passing)
		{
			Game.Passing.UnionWith(passing);
			await Gate.KeyAsync(Channel, Lock, "#5:5", default);
			await Keys.PassAsync(Channel, default);
		}
	}

	[Test]
	public async Task OnlyMembersWhoPassTheLock_SeeTheChannel()
	{
		var harness = new Harness();

		await harness.LockedAsync("ann");

		await Assert.That(harness.Discord.Sees(Ann)).IsTrue();
		await Assert.That(harness.Discord.Sees(Bo)).IsFalse();
		await Assert.That(harness.Discord.Sees(999)).IsFalse().Because("a member with no game account passes no lock");
		await Assert.That(harness.Discord.BotLostIt).IsFalse();
		await Assert.That(harness.Key).IsNotNull();
		await Assert.That(harness.Key!.Applied).IsTrue();
		await Assert.That(harness.Key!.Granted).IsEquivalentTo(new[] { Ann });
	}

	[Test]
	public async Task WhenAMembersAccountChanges_TheChannelFollows()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");
		await harness.Keys.StartAsync(default);

		harness.Game.Passing.Clear();
		harness.Game.Passing.Add("bo");
		await harness.Keys.AccountChangedAsync("ann", default);
		await harness.Keys.AccountChangedAsync("bo", default);

		await UntilAsync(() => !harness.Discord.Sees(Ann) && harness.Discord.Sees(Bo));
		await UntilAsync(() => harness.Key!.Granted.SequenceEqual([Bo]));
		await harness.Keys.StopAsync(default);
	}

	[Test]
	public async Task UnlinkingTheDiscordAccount_TakesTheChannelAway()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");

		harness.Accounts[Ann] = harness.Accounts[Ann] with { UnlinkedAt = DateTimeOffset.UnixEpoch };
		await harness.Keys.PassAsync(Channel, default);

		await Assert.That(harness.Discord.Sees(Ann)).IsFalse();
	}

	[Test]
	public async Task AMemberShutOutByHandOnDiscord_StaysOut()
	{
		var harness = new Harness();
		harness.Discord.Members[Ann] = PermValue.Deny;

		await harness.LockedAsync("ann");

		await Assert.That(harness.Discord.Sees(Ann)).IsFalse();
		await Assert.That(harness.Key!.Granted).IsEmpty();
	}

	[Test]
	public async Task WhenDiscordRefusesToHideTheChannel_TheLockIsNotApplied()
	{
		var harness = new Harness();
		harness.Discord.Refuses = true;

		var problem = await harness.Gate.KeyAsync(Channel, Lock, "#5:5", default);

		await Assert.That(problem).Contains("Missing Permissions");
		await Assert.That(harness.Key!.Applied).IsFalse();
		await Assert.That(harness.Key!.Problem).Contains("Missing Permissions");
	}

	[Test]
	public async Task WhenAMemberCannotBeTakenOut_NothingMoreIsPosted()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");

		harness.Game.Passing.Clear();
		harness.Discord.Refuses = true;
		await harness.Keys.PassAsync(Channel, default);
		var applied = harness.Key!.Applied;
		harness.Discord.Refuses = false;
		await harness.Keys.PassAsync(Channel, default);

		await Assert.That(applied).IsFalse();
		await Assert.That(harness.Discord.Sees(Ann)).IsFalse();
		await Assert.That(harness.Key!.Applied).IsTrue();
		await Assert.That(harness.Key!.Problem).IsNull();
	}

	[Test]
	public async Task ALockThatCannotBeChecked_StopsPostingAndTakesNobodyOut()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");

		harness.Game.Broken = true;
		await harness.Keys.PassAsync(Channel, default);

		await Assert.That(harness.Key!.Applied).IsFalse();
		await Assert.That(harness.Discord.Sees(Ann)).IsTrue();
	}

	[Test]
	public async Task ANewLock_IsNotAppliedUntilTheOldMembersAreOut()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");
		harness.Game.Passing.Clear();
		harness.Game.Passing.Add("bo");

		await harness.Gate.KeyAsync(Channel, "role^group-army", "#5:5", default);
		var before = harness.Key!.Applied;
		await harness.Keys.PassAsync(Channel, default);

		await Assert.That(before).IsFalse();
		await Assert.That(harness.Key!.Applied).IsTrue();
		await Assert.That(harness.Discord.Sees(Ann)).IsFalse();
		await Assert.That(harness.Discord.Sees(Bo)).IsTrue();
	}

	[Test]
	[Arguments(PermValue.Inherit)]
	[Arguments(PermValue.Allow)]
	[Arguments(PermValue.Deny)]
	public async Task DroppingTheLock_PutsBackWhoSawTheChannel(PermValue before)
	{
		var harness = new Harness();
		harness.Discord.Everyone = before;
		await harness.LockedAsync("ann");

		await Assert.That(await harness.Gate.SetUnrestrictedAsync(Channel, false, default)).IsNull();

		await Assert.That(harness.Key).IsNull();
		await Assert.That(harness.Discord.Everyone).IsEqualTo(before);
		await Assert.That(harness.Discord.Members).IsEmpty();
	}

	[Test]
	public async Task RepairingAChannel_KeepsItsLock()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");
		harness.Discord.Everyone = PermValue.Allow;

		await Assert.That(await harness.Gate.GateAsync(Channel, default)).IsNull();

		await Assert.That(harness.Key!.Lock).IsEqualTo(Lock);
		await Assert.That(harness.Discord.Everyone).IsEqualTo(PermValue.Deny);
		await Assert.That(harness.Key!.Everyone).IsEqualTo(PermValue.Inherit).Because("what was there before the lock is what comes back");
	}

	private static DiscordRelay Relay(Harness harness, out List<string> posted, out IDiscordWebhooks webhooks)
	{
		var lines = posted = [];
		webhooks = Substitute.For<IDiscordWebhooks>();
		webhooks.CreateWebhookAsync(Channel, Arg.Any<CancellationToken>())
			.Returns(Task.FromResult<WebhookCreation>(new CreatedWebhook(8, "token", 9, "Guild", "navy")));
		var poster = Substitute.For<IDiscordLinkPoster>();
		poster.PostAsync(Arg.Any<DiscordPost>(), Arg.Any<CancellationToken>()).Returns(call =>
		{
			lock (lines) lines.Add(call.Arg<DiscordPost>().Content);
			return Task.FromResult(1UL);
		});
		return new DiscordRelay(harness.Links, new DiscordPluginHarness.MemorySecrets(), webhooks, new MemoryMessagePairs(),
			Substitute.For<IDiscordMessages>(), _ => poster, new DiscordOutboxOptions(), TimeProvider.System, NullLogger<DiscordRelay>.Instance,
			harness.Gate, harness.Mutations, channels: harness.Discord);
	}

	private static FeedLine Line(string text) => new(new SharpFeedMessage(1, "discord", "42", DateTimeOffset.UtcNow, new DBRef(1, 1), "Ann",
		new DBRef(1, 1), "Ann", null, "", "say", MarkupString.MarkupText.Plain(text), ""), [], true, "", []);

	[Test]
	public async Task NoLineIsPosted_UntilTheChannelIsHidden()
	{
		var harness = new Harness();
		harness.Discord.Refuses = true;
		await harness.Gate.KeyAsync(Channel, Lock, "#5:5", default);
		var relay = Relay(harness, out var posted, out _);
		await relay.StartAsync(default);

		await relay.LineSentAsync(Line("secret"), default);
		harness.Discord.Refuses = false;
		await harness.Keys.PassAsync(Channel, default);
		await relay.LineSentAsync(Line("after"), default);

		await UntilAsync(() => { lock (posted) return posted.Count > 0; });
		await relay.StopAsync(default);
		await Assert.That(posted.Single()).Contains("after");
	}

	[Test]
	public async Task ALineWaitingToGoOut_IsDropped_WhenTheChannelIsNoLongerHidden()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");
		var relay = Relay(harness, out var posted, out _);
		await relay.StartAsync(default);

		await relay.LineSentAsync(Line("secret"), default);
		harness.Discord.Refuses = true;
		await harness.Gate.KeyAsync(Channel, "role^group-army", "#5:5", default);
		var applied = harness.Key!.Applied;

		await UntilAsync(() => relay.Links().Single().Depth == 0);
		await relay.StopAsync(default);
		await Assert.That(applied).IsFalse();
		await Assert.That(posted).IsEmpty();
	}

	[Test]
	public async Task MakingAChannelWithALock_HidesItFromTheStart_AndItCanBeDeletedByName()
	{
		var harness = new Harness();
		await harness.Links.RemoveAsync(Channel);
		var relay = Relay(harness, out _, out _);

		var made = await relay.MakeAsync(500, "navy", "#1:1", new SecretAuthor("#1:1", "God"), new DiscordChannelKey(Lock, "#5:5"), default);
		var unnamed = await relay.DeleteAsync(Channel, "", default);
		var stays = harness.Links.Get(Channel);
		var deleted = await relay.DeleteAsync(Channel, "#navy", default);

		await Assert.That(made is DiscordChannelLink { Made: true, Key.Applied: false }).IsTrue();
		await Assert.That(harness.Discord.MadeHidden).IsTrue();
		await Assert.That(unnamed is Error<string>).IsTrue();
		await Assert.That(stays).IsNotNull();
		await Assert.That(deleted is DiscordChannelLink).IsTrue();
		await Assert.That(harness.Discord.Removed).IsEquivalentTo(new[] { Channel });
		await Assert.That(harness.Links.Get(Channel)).IsNull();
	}

	[Test]
	public async Task AChannelTheBotDidNotMake_IsNeverDeleted()
	{
		var harness = new Harness();
		var relay = Relay(harness, out _, out _);

		var answer = await relay.DeleteAsync(Channel, "navy", default);

		await Assert.That(answer is Error<string>).IsTrue();
		await Assert.That(harness.Discord.Removed).IsEmpty();
	}

	[Test]
	public async Task AMadeChannelThatCannotBeLinked_IsTakenAwayAgain()
	{
		var harness = new Harness();
		await harness.Links.RemoveAsync(Channel);
		var relay = Relay(harness, out _, out var webhooks);
		webhooks.CreateWebhookAsync(Channel, Arg.Any<CancellationToken>()).Returns(Task.FromResult<WebhookCreation>(new Error<string>("No webhooks left.")));

		var made = await relay.MakeAsync(500, "navy", "#1:1", new SecretAuthor("#1:1", "God"), null, default);

		await Assert.That(made is Error<string> { Value: "No webhooks left." }).IsTrue();
		await Assert.That(harness.Discord.Removed).IsEquivalentTo(new[] { Channel });
	}

	[Test]
	public async Task UnlinkingAChannelDeletedOnDiscord_ForgetsIt()
	{
		var harness = new Harness();
		await harness.LockedAsync("ann");
		harness.Discord.Refuses = true;
		harness.Discord.Deleted = true;
		var relay = Relay(harness, out _, out _);

		var answer = await relay.UnlinkAsync(Channel, default);

		await Assert.That(answer is DiscordChannelLink).IsTrue();
		await Assert.That(harness.Links.Get(Channel)).IsNull();
	}

	private static async Task UntilAsync(Func<bool> met)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		while (!met())
		{
			await Task.Delay(10, timeout.Token);
		}
	}
}
