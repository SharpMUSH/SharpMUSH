using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The discord, discord-channels and discord-scenes packages, driven the way a game drives them. The test host
/// runs no Discord plugin, so each is installed from its bundled manifest with the discord plugin left out of
/// <c>plugins:</c>: the softcode is what is tested here, and the plugin only posts what the feed and
/// <c>@discord/event</c> are handed. A line Discord members posted is sent onto the feed with its
/// <c>discord/&lt;message id&gt;</c> origin, as the plugin sends it, and <c>@discord</c> is a command added for the
/// test whose hook writes down every call. Not in parallel: the packages attach to the one event handler.
/// </summary>
[NotInParallel]
public class DiscordPackagesIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageRegistryService Registry => WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();

	private async Task<string> God(string command)
	{
		var said = (await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message?.ToPlainText()?.Trim() ?? string.Empty;
		await WebAppFactoryArg.QueueBarrierAsync();
		return said;
	}

	private const string NotAManager = "Permission denied. Only those who manage the game's Discord channels may do this.";

	private TestIsolationHelpers.TestPlayer _staff = null!;

	/// <summary>A wizard in a room of their own, who runs the test's commands.</summary>
	private async Task StaffAsync()
	{
		var god = (await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(new DBRef(1))))
			.Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new SharpMUSH.Library.Commands.Database.CreateRoomCommand(
			TestIsolationHelpers.GenerateUniqueName("DiscordRoom"), god));
		_staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "DiscordStaff", home);
		await God($"@set #{_staff.DbRef.Number}=WIZARD");
	}

	/// <summary>What the staff member was told while <paramref name="command"/> ran.</summary>
	private Task<string> AsStaff(string command) => As(_staff, command);

	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	private Task<string> Think(string expression) => God($"think {expression}");

	private async Task<string> PackageObjectAsync(string package, string reference) =>
		$"#{DBRef.Parse((await Registry.GetPackageObjectsAsync(package)).First(o => o.Ref == reference).Objid).Number}";

	/// <summary>Installs <paramref name="package"/> from its bundled manifest, without the discord plugin it names.</summary>
	private async Task ApplyAsync(string package)
	{
		var applied = await WebAppFactoryArg.Services.ApplyBundledWithoutPluginsAsync(package, "discord");
		await Assert.That(applied is PackageApplyResult).IsTrue()
			.Because($"{package} must install: {(applied is Error<string> error ? error.Value : string.Empty)}");
		// AINSTALL is queued after the apply.
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task UninstallAsync(params string[] packages)
	{
		foreach (var package in packages)
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync(package);
		}
	}

	/// <summary>A Discord channel id no other test uses: 18 digits.</summary>
	private static string DiscordChannelId() => $"14270{Random.Shared.NextInt64(1_000_000_000_000, 9_999_999_999_999)}";

	/// <summary>The lines the Discord plugin would have been handed for feed <paramref name="feed"/>.</summary>
	private List<FeedLine> Posted(string feed) =>
		WebAppFactoryArg.Services.GetRequiredService<RecordingFeedLineListener>().Lines
			.Where(line => line.Message.Feed == feed).ToList();

	/// <summary>
	/// Sends <paramref name="text"/> on <paramref name="feed"/> as a Discord member's post, from God or the character
	/// <paramref name="speaker"/>, with the member's Discord avatar <paramref name="picture"/>.
	/// </summary>
	private async Task PostFromDiscordAsync(string feed, string text, DBRef? speaker = null, string picture = "")
	{
		var feeds = WebAppFactoryArg.Services.GetRequiredService<IFeedService>();
		var kind = (await feeds.GetKindAsync("discord")).Expect<SharpFeedKind>();
		var god = (await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var from = speaker is { } dbref
			? (await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(dbref))).Expect<AnySharpObject>()
			: god;
		await feeds.SendAsync(Parser.FromState(ParserState.RootFor(new DBRef(1))),
			new FeedSend(kind, SharpFeed.New("discord", feed.Split('/')[1]), from, god, FeedStyles.Say, MarkupText.Plain(text), [],
				Origin: $"discord/{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}")
			{ Picture = picture });
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	/// <summary>The picture the game channel's line holding <paramref name="text"/> was sent with.</summary>
	private async Task<string> PictureOfLineAsync(string channel, string text)
	{
		var found = await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetChannelQuery(channel));
		var lines = await Mediator.CreateStream(new SharpMUSH.Library.Queries.GetChannelMessagesQuery(found!.Id ?? string.Empty, int.MaxValue))
			.ToListAsync();
		return lines.Single(line => line.Message.ToPlainText().Contains(text)).Picture;
	}

	/// <summary>
	/// A Discord member speaking as a character shows beside the game channel's line with the character's portrait
	/// (a visual IMAGE), and with their Discord avatar while the character has none.
	/// </summary>
	[Test]
	public async Task ALineFromDiscord_ShowsTheCharactersPortrait_ElseTheMembersDiscordAvatar()
	{
		var channel = $"Dp{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		const string avatar = "https://cdn.discordapp.com/avatars/1/a.png";
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await AsStaff($"@channel/add {channel}=player");
			await AsStaff($"@channel/on {channel}");
			await AsStaff($"+discord/channel {channel}={discord}");

			var bare = TestIsolationHelpers.GenerateUniqueName("DpBare");
			await PostFromDiscordAsync($"discord/{discord}", bare, _staff.DbRef, avatar);
			await Notifications.WaitForAsync(_staff.DbRef, bare);
			await Assert.That(await PictureOfLineAsync(channel, bare)).IsEqualTo(avatar);

			await God($"&IMAGE #{_staff.DbRef.Number}=/api/wiki-assets/a1/face.png");
			await God($"@set #{_staff.DbRef.Number}/IMAGE=visual");
			var portrait = TestIsolationHelpers.GenerateUniqueName("DpPortrait");
			await PostFromDiscordAsync($"discord/{discord}", portrait, _staff.DbRef, avatar);
			await Notifications.WaitForAsync(_staff.DbRef, portrait);
			await Assert.That(await PictureOfLineAsync(channel, portrait)).StartsWith($"#{_staff.DbRef.Number}:");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	[Test]
	public async Task AGameChannelIsLinkedListedJoinedBothWaysAndRemoved()
	{
		var channel = $"Dc{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await Assert.That(await AsStaff($"@channel/add {channel}=player")).Contains("Channel has been created.");
			await AsStaff($"@channel/on {channel}");

			await Assert.That(await AsStaff($"+discord/channel {channel}=12ab")).Contains("12ab is not a Discord channel id.");
			await Assert.That(await AsStaff($"+discord/channel NoSuch{channel}={discord}")).Contains($"There is no channel called NoSuch{channel}.");
			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}"))
				.Contains($"{channel} goes to Discord channel {discord}, and what is posted there comes back.");
			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}")).Contains($"{channel} already goes to Discord channel {discord}.");

			var listed = await AsStaff("+discord/channels");
			await Assert.That(listed).Contains("Discord Channels");
			await Assert.That(listed).Contains(channel);
			await Assert.That(listed).Contains(discord);

			// A game channel's lines go to its Discord feed: said, posed and emitted.
			var said = TestIsolationHelpers.GenerateUniqueName("DcSaid");
			await AsStaff($"@chat {channel}={said}");
			var posed = TestIsolationHelpers.GenerateUniqueName("DcPosed");
			await AsStaff($"@chat {channel}=:{posed}");
			var emitted = TestIsolationHelpers.GenerateUniqueName("DcEmitted");
			await AsStaff($"@cemit {channel}={emitted}");
			for (var tries = 0; tries < 50 && !Posted($"discord/{discord}").Any(l => l.Message.Text.ToPlainText().Contains(emitted)); tries++)
			{
				await Task.Delay(100);
				await WebAppFactoryArg.QueueBarrierAsync();
			}

			var lines = Posted($"discord/{discord}");
			await Assert.That(lines.Single(l => l.Message.Text.ToPlainText() == said).Message.Style).IsEqualTo("say");
			await Assert.That(lines.Single(l => l.Message.Text.ToPlainText() == posed).Message.Style).IsEqualTo("pose");
			await Assert.That(lines.Any(l => l.Message.Text.ToPlainText().Contains(emitted))).IsTrue()
				.Because(string.Join(" | ", lines.Select(l => $"{l.Message.Style}:{l.Message.DisplayName}:{l.Message.Text.ToPlainText()}")));

			// A line from Discord comes back onto the game channel, and does not go round again.
			var fromDiscord = TestIsolationHelpers.GenerateUniqueName("DcBack");
			var before = Posted($"discord/{discord}").Count;
			await PostFromDiscordAsync($"discord/{discord}", fromDiscord);
			await Notifications.WaitForAsync(_staff.DbRef, fromDiscord);
			await Assert.That(Notifications.For(_staff.DbRef).Any(l => l.Contains(fromDiscord) && l.Contains($"<{channel}> ") && l.Contains("says")))
				.IsTrue().Because("the channel's own prefix comes first");
			await Assert.That(Posted($"discord/{discord}").Count).IsEqualTo(before + 1).Because("only the Discord post itself");

			await Assert.That(await AsStaff($"+discord/channel/remove {channel}")).Contains($"{channel} no longer goes to Discord channel {discord}.");
			await Assert.That(await AsStaff($"+discord/channel/remove {channel}")).Contains($"{channel} does not go to Discord.");
			await Assert.That(await AsStaff("+discord/channels")).DoesNotContain(discord);
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// Joining a channel links its Discord channel for staff holding discord.admin, and +discord/channel/unrestricted
	/// opens it. @discord and discordlink() are stand-ins: a hooked command that logs its calls, and a global function
	/// answering what the test says the link is.
	/// </summary>
	[Test]
	public async Task JoiningLinksTheDiscordChannelAndUnrestrictedOpensIt()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordLinkHook");
		var channel = $"Du{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await StandInForDiscordAsync(hook);
			await Assert.That(await AsStaff($"@channel/add {channel}=player")).Contains("Channel has been created.");

			// A wizard who owns the game channel, without discord.admin, can't put it on Discord.
			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}")).Contains(NotAManager);
			await Assert.That(await AsStaff("+discord/channels")).DoesNotContain(discord);

			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}"))
				.Contains($"Linking Discord channel {discord} too.");
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/link {discord}");
			await Assert.That(await AsStaff($"+discord/channel/unrestricted {channel}"))
				.Contains($"The game has not linked Discord channel {discord} yet.");

			await God($"&STATE {hook}=restricted");
			await Assert.That(await AsStaff("+discord/channels")).Contains("linked members");
			await God($"&LOG {hook}");
			await Assert.That(await AsStaff($"+discord/channel/unrestricted {channel}")).Contains($"Opening {channel}'s Discord channel");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/unrestricted {discord}");
			await Assert.That(await AsStaff($"+discord/channel/restrict {channel}")).Contains($"Closing {channel}'s Discord channel");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/restrict {discord}");
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// Stands in for the plugin on <paramref name="hook"/>: @discord writes each call to its LOG, and discordlink() answers
	/// from STATE (access), STATE`NAME, STATE`CREATED, STATE`MEMBERS, STATE`LOCK and STATE`HOLDER, with no link while STATE is empty.
	/// </summary>
	private async Task StandInForDiscordAsync(DBRef hook)
	{
		await God($"&CALL {hook}=$^@discord(/\\S+)? (.*)$:&LOG {hook}=[v(LOG)]%r%1 %2");
		await God($"@set {hook}/CALL=regexp");
		await God($"@set {hook}=!no_command");
		await God("@command/add @discord");
		await God($"@hook/override @discord={hook},CALL");
		await God($"&LINKSTATE {hook}=if(strlen(v(STATE)),if(strlen(%1),v(STATE`%1),v(STATE)),#-1 NO SUCH LINK)");
		await God($"&STATE`LOCK {hook}=LOCK`READ/1");
		await God($"&STATE`HOLDER {hook}={await Think($"objid({await PackageObjectAsync("discord-channels", "links")})")}");
		await God($"@function discordlink={hook},LINKSTATE");
	}

	private async Task RemoveStandInAsync()
	{
		await WebAppFactoryArg.Services.GetRequiredService<IHookService>().ClearHookAsync("@DISCORD", "OVERRIDE");
		await God("@command/delete @discord");
		await God("@function/delete discordlink");
	}

	/// <summary>Whether <paramref name="text"/> reached <paramref name="feed"/> from the game channel, once everything queued has run.</summary>
	private async Task<bool> ReachesDiscordAsync(string channel, string feed)
	{
		var text = TestIsolationHelpers.GenerateUniqueName("DcLine");
		await AsStaff($"@chat {channel}={text}");
		await SettleAsync();
		return Posted(feed).Any(line => line.Message.Text.ToPlainText().Contains(text));
	}

	/// <summary>
	/// A game channel with a join lock hides its Discord channel behind LOCK`READ, which answers from the game channel's
	/// lock as it is at that moment. Nothing is sent until Discord has hidden it.
	/// </summary>
	[Test]
	public async Task AChannelNotEveryoneMayJoinHidesItsDiscordChannelFromTheOthers()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordHideHook");
		var channel = $"Dh{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await StandInForDiscordAsync(hook);
			var links = await PackageObjectAsync("discord-channels", "links");
			var other = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "DiscordOther");
			Task<string> MayRead(DBRef player) => Think($"u({links}/SOURCE`CHANNEL`MAYREAD,#{player.Number},{channel})");

			await AsStaff($"@channel/add {channel}=player");
			await AsStaff($"@channel/on {channel}");
			await Assert.That(await MayRead(other)).IsEqualTo("1");
			await AsStaff($"@clock/join {channel}==#{_staff.DbRef.Number}");

			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}")).Contains(NotAManager);
			await Assert.That(await AsStaff("+discord/channels")).DoesNotContain(discord);

			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await Assert.That(await AsStaff($"+discord/channel {channel}={discord}")).Contains($"Only players who may join {channel} will see its Discord channel.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/link {discord}=LOCK`READ/1");
			await Assert.That(await MayRead(other)).IsEqualTo("0");
			await Assert.That(await MayRead(_staff.DbRef)).IsEqualTo("1");
			await God($"@clock/join {channel}==#{_staff.DbRef.Number}|=#{other.Number}");
			await Assert.That(await MayRead(other)).IsEqualTo("1");
			// A lock that reads an attribute reads it from the channel's owner, as the channel does.
			await God($"&DCGATE #{_staff.DbRef.Number}=if(strmatch(%#,#{other.Number}),1,0)");
			await God($"@clock/join {channel}=!DCGATE/1");
			await Assert.That(await MayRead(other)).IsEqualTo("0");
			await God($"@clock/join {channel}==#{_staff.DbRef.Number}");

			await God($"&STATE {hook}=restricted");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsFalse().Because("Discord has not hidden the channel");
			await Assert.That(await AsStaff("+discord/channels")).Contains("not hidden yet");
			await God($"&STATE {hook}=locked");
			await God($"&STATE`LOCK {hook}=role^everyone");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsFalse().Because("the lock from before still decides who sees it");
			await Assert.That(await AsStaff("+discord/channels")).Contains("another lock");
			await God($"&STATE`LOCK {hook}=LOCK`READ/1");
			var holder = await Think($"get({hook}/STATE`HOLDER)");
			await God($"&STATE`HOLDER {hook}={await Think($"objid({hook})")}");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsFalse().Because("a lock of the same name on another object is not ours");
			await God($"&STATE`HOLDER {hook}={holder}");
			await God($"&STATE`MEMBERS {hook}=3");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsTrue();
			await Assert.That(await AsStaff("+discord/channels")).Contains("who may join (3 now)");

			await Assert.That(await AsStaff($"+discord/channel/unrestricted {channel}")).Contains($"+discord/channel/open {channel} shows it to every linked member.");
			await God($"&LOG {hook}");
			await Assert.That(await AsStaff($"+discord/channel/open {channel}")).Contains($"Every linked member will see {channel}'s Discord channel");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/restrict {discord}");
			await God($"&STATE {hook}=restricted");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsTrue().Because("staff opened it");

			await God($"&LOG {hook}");
			await AsStaff($"+discord/channel/follow {channel}");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/restrict {discord}=LOCK`READ/1");
			await Assert.That(await AsStaff($"+discord/channel/remove {channel}")).Contains("hidden from every player");
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// A line from Discord hides a Discord channel whose game channel got a lock too, and stays out of the game when its
	/// speaker may not join there.
	/// </summary>
	[Test]
	public async Task ALineFromDiscordHidesAChannelLockedAfterItWasLinked()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordBackHook");
		var channel = $"Db{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await StandInForDiscordAsync(hook);
			await God($"&STATE {hook}=restricted");
			var outsider = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "DiscordOutsider");
			await AsStaff($"@channel/add {channel}=player");
			await AsStaff($"@channel/on {channel}");
			await AsStaff($"+discord/channel {channel}={discord}");
			await SettleAsync();
			await Assert.That(await Think($"extract(u({await PackageObjectAsync("discord-channels", "links")}/FUN`DISPLAY`PLACE,{discord}),1,9)")).IsEqualTo(channel);

			var before = Notifications.For(_staff.DbRef).Count;
			await PostFromDiscordAsync($"discord/{discord}", $"Open{channel}", outsider);
			await SettleAsync();
			await AsStaff($"@clock/join {channel}==#{_staff.DbRef.Number}");
			await God($"&LOG {hook}");
			await PostFromDiscordAsync($"discord/{discord}", $"Shut{channel}", outsider);
			await PostFromDiscordAsync($"discord/{discord}", $"Staff{channel}", _staff.DbRef);
			await SettleAsync();
			var heard = string.Join("\n", Notifications.For(_staff.DbRef).Skip(before));
			await Assert.That(heard).Contains($"Open{channel}");
			await Assert.That(heard).DoesNotContain($"Shut{channel}");
			await Assert.That(heard).Contains($"Staff{channel}");
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/restrict {discord}=LOCK`READ/1");
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>A join lock set after the link hides the Discord channel before the next line is sent.</summary>
	[Test]
	public async Task AChannelLockedAfterItWasLinkedIsHiddenBeforeItsNextLine()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordLateHook");
		var channel = $"Dl{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await StandInForDiscordAsync(hook);
			await God($"&STATE {hook}=restricted");
			await AsStaff($"@channel/add {channel}=player");
			await AsStaff($"@channel/on {channel}");
			await AsStaff($"+discord/channel {channel}={discord}");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsTrue();

			await AsStaff($"@clock/join {channel}==#{_staff.DbRef.Number}");
			await God($"&LOG {hook}");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsFalse();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/restrict {discord}=LOCK`READ/1");
			await God($"&STATE {hook}=locked");
			await Assert.That(await ReachesDiscordAsync(channel, $"discord/{discord}")).IsTrue();
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {channel}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// +discord/channel with new asks for a Discord channel, records it when DISCORD`CREATED runs, and says why when
	/// there is none. +discord/channel/delete wants the Discord channel's name, and only for one the bot created.
	/// </summary>
	[Test]
	public async Task ADiscordChannelIsCreatedForAGameChannelAndDeletedByName()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordNewHook");
		var channel = $"Dn{Random.Shared.Next(100000, 999999)}";
		var raced = $"Dr{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await StandInForDiscordAsync(hook);
			var links = await PackageObjectAsync("discord-channels", "links");
			await AsStaff($"@channel/add {channel}=player");
			await Assert.That(await AsStaff($"+discord/channel {channel}=new")).Contains(NotAManager);
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");

			await Assert.That(await AsStaff($"+discord/channel {channel}=new")).Contains($"Asking Discord for a new channel for {channel}.");
			await Assert.That(await AsStaff($"+discord/channel {channel}=new")).Contains($"The bot is creating a Discord channel for {channel} already.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/create {channel}");
			await Assert.That(await AsStaff($"@trigger {links}/DISCORD`CREATED=#-1 DISCORD REFUSED. ASK DISCORD STAFF%, OR TYPE @DISCORD/CATEGORY,{channel}"))
				.Contains($"No Discord channel was made for {channel}. Discord refused. Ask Discord staff, or type @discord/category.");

			await AsStaff($"@clock/join {channel}==#{_staff.DbRef.Number}");
			await God($"&LOG {hook}");
			await AsStaff($"+discord/channel {channel}=new");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/create {channel}=LOCK`READ/1");
			await God($"&STATE {hook}=locked");
			await God($"&STATE`NAME {hook}={channel.ToLowerInvariant()}");
			var made = await AsStaff($"@trigger {links}/DISCORD`CREATED={discord},{channel}");
			await Assert.That(made).Contains($"{channel} goes to its new Discord channel, #{channel.ToLowerInvariant()} {discord},");
			await Assert.That(made).Contains($"Only players who may join {channel} see it.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/refresh {discord}");
			await Assert.That(await Think($"lattr({links}/DATA`CREATING`*)")).IsEqualTo("");

			// Linked by hand while the bot was still creating one: the channel keeps the link it got.
			var (linked, late) = (DiscordChannelId(), DiscordChannelId());
			await AsStaff($"@channel/add {raced}=player");
			await AsStaff($"+discord/channel {raced}=new");
			await AsStaff($"+discord/channel {raced}={linked}");
			var unused = await AsStaff($"@trigger {links}/DISCORD`CREATED={late},{raced}");
			await Assert.That(unused).Contains("so the new one is not used.");
			await Assert.That(unused).Contains($"@discord/delete {late}=");
			await Assert.That(await Think($"hasattr({links},DATA`LINK`{late})")).IsEqualTo("0");
			await AsStaff($"+discord/channel/remove {raced}");

			await Assert.That(await AsStaff($"+discord/channel/delete {channel}={channel}")).Contains($"The bot did not create {channel}'s Discord channel");
			await God($"&STATE`CREATED {hook}=1");
			await Assert.That(await AsStaff($"+discord/channel/delete {channel}=other")).Contains($"+discord/channel/delete {channel}={channel.ToLowerInvariant()}");
			await God($"&LOG {hook}");
			await Assert.That(await AsStaff($"+discord/channel/delete {channel}=#{channel}")).Contains($"Deleting #{channel.ToLowerInvariant()} on Discord.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/delete {discord}={channel.ToLowerInvariant()}");
			await Assert.That(await AsStaff("+discord/channels")).DoesNotContain(discord);
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {channel}");
			await God($"@channel/delete {raced}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// +config discord-channels/manage-lock decides who may change Discord channels. The default is discord.admin. Someone the
	/// lock lets in can change only the channels they own, and an unreadable lock is refused.
	/// </summary>
	[Test]
	public async Task ALockDecidesWhoMayChangeDiscordChannels()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordLockHook");
		var own = $"Do{Random.Shared.Next(100000, 999999)}";
		var theirs = $"Dt{Random.Shared.Next(100000, 999999)}";
		var (discord, second) = (DiscordChannelId(), DiscordChannelId());
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await ApplyAsync("plus-config");
			await ApplyAsync("discord-channels-config");
			await StandInForDiscordAsync(hook);
			var links = await PackageObjectAsync("discord-channels", "links");
			var adminPlayer = _staff;
			await StaffAsync();
			var admin = adminPlayer.DbRef;
			await God($"@set #{admin.Number}=!WIZARD");
			await God($"@role/assign #{admin.Number}=discord-admin");
			await AsStaff($"@channel/add {own}=player");
			await God($"@channel/add {theirs}=player");
			await God($"@set #{_staff.DbRef.Number}=!WIZARD");
			Task<string> MayManage(DBRef player) => Think($"u({links}/FUN`API`MAYMANAGE,#{player.Number})");

			// Owning the channel isn't enough, whatever the command.
			string[] commands =
			[
				$"+discord/channel {own}={discord}", $"+discord/channel {own}=new", $"+discord/channel/confirm {own}={discord}",
				$"+discord/channel/open {own}", $"+discord/channel/follow {own}", $"+discord/channel/restrict {own}",
				$"+discord/channel/unrestricted {own}", $"+discord/channel/remove {own}", $"+discord/channel/delete {own}=x",
			];
			foreach (var command in commands)
			{
				await Assert.That(await AsStaff(command)).Contains(NotAManager).Because(command);
			}
			await Assert.That(await MayManage(admin)).IsEqualTo("1");
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("0");

			// config.admin alone doesn't change the setting, so nobody lets themselves in with it.
			await God($"@permission/allow #{_staff.DbRef.Number}=config.admin");
			await Assert.That(await AsStaff("+config discord-channels/manage-lock=#true")).Contains("discord.admin");
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("0");

			await Assert.That(await As(adminPlayer, "+config discord-channels/manage-lock=(((")).Contains("Give a lock, such as role^staff");
			await Assert.That(await As(adminPlayer, "+config discord-channels/manage-lock=")).Contains("Give a lock, such as role^staff");
			var name = await Think($"name(#{_staff.DbRef.Number})");
			await As(adminPlayer, $"+config discord-channels/manage-lock=perm^discord.admin|=*{name}");
			await Assert.That(await Think($"get({links}/DATA`CONFIG`MANAGE-LOCK)")).Contains($"#{_staff.DbRef.Number}").And.DoesNotContain(name);
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("1");
			await Assert.That(await MayManage(admin)).IsEqualTo("1");

			// Those the lock lets in change their own channels, not everyone's.
			await Assert.That(await AsStaff($"+discord/channel {theirs}={discord}")).Contains($"Only whoever owns {theirs}, or staff who run it");
			await Assert.That(await AsStaff($"+discord/channel {own}={discord}")).Contains($"Linking Discord channel {discord} too.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/link {discord}");
			await God($"+discord/channel {theirs}={second}");
			await Assert.That(await AsStaff($"+discord/channel/open {theirs}")).Contains("may change its Discord channel.");
			await Assert.That(await AsStaff($"+discord/channel/remove {theirs}")).Contains("may change its Discord channel.");
			await Assert.That(await AsStaff("+discord/channels")).Contains(second);
			await Assert.That(await AsStaff($"+discord/channel/remove {own}")).Contains($"{own} no longer goes to Discord channel {discord}.");

			// Reset goes back to admins, and so does a setting that was emptied by hand.
			await As(adminPlayer, "+config/reset discord-channels/manage-lock");
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("0");
			await God($"&DATA`CONFIG`MANAGE-LOCK {links}");
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("0");
			await Assert.That(await MayManage(admin)).IsEqualTo("1");
			await God($"&DATA`CONFIG`MANAGE-LOCK {links}=(((");
			await Assert.That(await MayManage(_staff.DbRef)).IsEqualTo("0");
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"@channel/delete {own}");
			await God($"@channel/delete {theirs}");
			await UninstallAsync("discord-channels", "discord");
		}
	}

	/// <summary>
	/// +group/discordchannel makes a group's channel and a Discord channel only its members see, or uses those that exist,
	/// and shows it on the group's screen and to whoever joins.
	/// </summary>
	[Test]
	public async Task AGroupsChannelGoesToADiscordChannelOnlyItsMembersSee()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordGroupHook");
		var group = $"g{Guid.NewGuid().ToString("N")[..10]}";
		var (bridge, deck) = ($"Br{Random.Shared.Next(100000, 999999)}", $"De{Random.Shared.Next(100000, 999999)}");
		var spare = $"Sp{Random.Shared.Next(100000, 999999)}";
		var discord = DiscordChannelId();
		try
		{
			await StaffAsync();
			await God($"@set #{_staff.DbRef.Number}=!WIZARD");
			await ApplyAsync("discord");
			await ApplyAsync("discord-channels");
			await ApplyAsync("groups");
			await ApplyAsync("groups-discord");
			await StandInForDiscordAsync(hook);
			var links = await PackageObjectAsync("discord-channels", "links");
			var other = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services, Mediator, "DiscordJoiner");
			var joiner = await Think($"name(#{other.Number})");
			await God($"@role/assign #{_staff.DbRef.Number}=groups-admin");
			await AsStaff($"+group/create {group}={await Think($"name(#{_staff.DbRef.Number})")}");

			await Assert.That(await AsStaff($"+group/discordchannel {group}={bridge}")).Contains("Only those who manage the game's Discord channels may use +group/discordchannel.");
			await Assert.That(await AsStaff($"+group {group}")).DoesNotContain(bridge);

			// A leader who may make channels still needs the lock on Discord channels, and one who passes it needs the setting
			// that lets leaders make channels.
			await God($"@role/unassign #{_staff.DbRef.Number}=groups-admin");
			var groups = await PackageObjectAsync("groups", "groups");
			await God($"&DATA`CONFIG`LEADER-CHANNELS {groups}=1");
			await Assert.That(await AsStaff($"+group/discordchannel {group}={bridge}")).Contains("Only those who manage the game's Discord channels");
			await Assert.That(await AsStaff($"+group/nodiscord {group}")).Contains("Only those who manage the game's Discord channels");
			await Assert.That(await AsStaff($"+group {group}")).DoesNotContain(bridge);
			await God($"&DATA`CONFIG`MANAGE-LOCK {links}==#{_staff.DbRef.Number}");
			await Assert.That(await AsStaff($"+group/nodiscord {group}")).Contains($"{group} has nothing on Discord.");
			await God($"&DATA`CONFIG`LEADER-CHANNELS {groups}=0");
			await Assert.That(await AsStaff($"+group/discordchannel {group}={bridge}")).Contains("Permission denied.");
			await Assert.That(await AsStaff($"+group {group}")).DoesNotContain(bridge);
			await God($"&DATA`CONFIG`MANAGE-LOCK {links}=perm^discord.admin");
			await God($"@role/assign #{_staff.DbRef.Number}=discord-admin");
			await God($"@role/assign #{_staff.DbRef.Number}=groups-admin");
			await Assert.That(await AsStaff($"+group/discordchannel {group}")).Contains("+group/discordchannel <group>=<name>.");
			await Assert.That(await AsStaff($"+group/discordchannel {group}={bridge}/123")).Contains("123 is not a Discord channel id.");
			await Assert.That(await AsStaff($"+group/nodiscord {group}")).Contains($"{group} has nothing on Discord.");

			// One command makes the group's channel and links it to a Discord channel that exists.
			var made = await AsStaff($"+group/discordchannel {group}={bridge}/{discord}");
			await Assert.That(made).Contains($"{bridge} is a new channel, only for members of {group}.");
			await Assert.That(made).Contains($"{bridge} goes to Discord channel {discord}");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/link {discord}=LOCK`READ/1");
			await God($"&STATE {hook}=locked");
			await God($"&STATE`NAME {hook}=bridge");
			await Assert.That(await AsStaff($"+group {group}")).Contains($"#bridge ({bridge})");

			Task<string> MayRead() => Think($"u({links}/SOURCE`CHANNEL`MAYREAD,#{other.Number},{bridge})");
			await Assert.That(await MayRead()).IsEqualTo("0");
			await AsStaff($"+group/add {group}/{joiner}");
			await SettleAsync();
			await Assert.That(await MayRead()).IsEqualTo("1");
			await Assert.That(Notifications.For(other).Any(line => line.Contains($"On Discord, {group} has #bridge ({bridge}). You see it there once"))).IsTrue()
				.Because(string.Join("\n", Notifications.For(other)));
			await AsStaff($"+group/remove {group}/{joiner}");
			await SettleAsync();
			await Assert.That(await MayRead()).IsEqualTo("0");

			// Without an id, the bot is asked for a Discord channel. A channel the group has already is used as it is.
			await God($"&LOG {hook}");
			await Assert.That(await AsStaff($"+group/discordchannel {group}={deck}")).Contains($"{deck} is a new channel, only for members of {group}.");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/create {deck}=LOCK`READ/1");
			await God($"&LOG {hook}");
			await AsStaff($"+group/channel {group}={spare}");
			await Assert.That(await AsStaff($"+group/discordchannel {group}={spare}")).DoesNotContain("is a new channel");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).IsEqualTo($"/create {spare}=LOCK`READ/1");

			await Assert.That(await AsStaff($"+group/nodiscord {group}=Nowhere")).Contains($"{group} has nothing called 'Nowhere' on Discord. It has {bridge}.");
			await Assert.That(await AsStaff($"+group/nodiscord {group}")).Contains($"{bridge} no longer goes to Discord channel {discord}.");
			await Assert.That(await AsStaff($"+group {group}")).DoesNotContain("#bridge");
		}
		finally
		{
			await RemoveStandInAsync();
			await God($"+group/delete {group}=confirm");
			await God($"@channel/delete {bridge}");
			await God($"@channel/delete {deck}");
			await God($"@channel/delete {spare}");
			await UninstallAsync("groups", "discord-channels", "discord");
		}
	}

	/// <summary>
	/// Waits out a scene change's chain to @discord: the event handler's attribute, the publisher's @trigger and the
	/// hooked command are each a queue entry queued by the one before, which one barrier does not cover.
	/// </summary>
	private Task SettleAsync() =>
		WebAppFactoryArg.Services.GetRequiredService<ITaskScheduler>().SettleForTestsAsync(rounds: 5, timeout: TimeSpan.FromSeconds(60));

	/// <summary>
	/// What @discord/event is asked for as a scene moves through its life, and the event it is handed. @discord is a
	/// command the test adds, hooked to a $-command that writes each call onto the hook's object.
	/// </summary>
	[Test]
	public async Task AScheduledScenesDiscordEventFollowsTheScene()
	{
		var hook = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "DiscordHook");
		var title = TestIsolationHelpers.GenerateUniqueName("DcScene");
		try
		{
			await StaffAsync();
			await ApplyAsync("discord");
			await ApplyAsync("discord-scenes");
			var publisher = await PackageObjectAsync("discord-scenes", "publisher");
			await God($"&CALL {hook}=$^@discord(/\\S+)? (.*)$:&LOG {hook}=[v(LOG)]%r%1 %2");
			await God($"@set {hook}/CALL=regexp");
			await God($"@set {hook}=!no_command");
			await God("@command/add @discord");
			await God($"@hook/override @discord={hook},CALL");

			var at = DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeSeconds();
			var scheduled = await AsStaff($"+scene/schedule {at}/{title}=A pitch");
			var id = scheduled.Split("Scheduled scene ")[1].Split(' ')[0];

			await Assert.That(await Think($"u({publisher}/FUN`SCENE`READ,{id})%q<scene_status> %q<scene_waiting> %q<scene_listed>"))
				.IsEqualTo("scheduled 1 1");
			var json = await Think($"u({publisher}/FUN`SCENE`READ,{id})[u({publisher}/FUN`EVENT`JSON,{id})]");
			await Assert.That(json).Contains($"\"name\":\"{title}\"");
			await Assert.That(json).Contains($"\"start\":{at}");
			await Assert.That(json).Contains($"\"end\":{at + 10800}");
			await Assert.That(json).Contains($"\"location\":\"{await Think("mudname()")}: the game\"");

			// The game's web address joins /scenes/<id> with one slash, however mud_url is written.
			await Assert.That(await Think($"u({publisher}/FUN`EVENT`SITE,https://game.example/)")).IsEqualTo("https://game.example");
			await Assert.That(await Think($"u({publisher}/FUN`EVENT`SITE,https://game.example)")).IsEqualTo("https://game.example");

			var log = await Think($"get({hook}/LOG)");
			// The added command does not evaluate what it is handed, so the hook sees the call as written.
			await Assert.That(log).Contains($"/event scene-{id}=u(");

			await God($"&LOG {hook}");
			await AsStaff($"+scene/cancel {id}");
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/event/end scene-{id}");

			// A running scene made private while invite-only is hidden: its event comes down, though it is not waiting.
			var running = await AsStaff($"+scene/schedule {at}/{title}r=A pitch");
			var runningId = running.Split("Scheduled scene ")[1].Split(' ')[0];
			await AsStaff($"+scene/start {runningId}");
			await AsStaff($"+scene/policy {runningId}=invite-only");
			await SettleAsync();
			await God($"&LOG {hook}");
			await AsStaff($"+scene/private {runningId}");
			await SettleAsync();
			await Assert.That(await Think($"scene({runningId},status) [scene({runningId},hidden)]")).IsEqualTo("active 1");
			await Assert.That(await Think($"get({hook}/LOG)")).Contains($"/event/end scene-{runningId}");
			await AsStaff($"+scene/cancel {runningId}");

			// Publishing off: nothing goes up. Taking events down still runs.
			await God($"&DATA`CONFIG`PUBLISH {publisher}=0");
			await God($"&LOG {hook}");
			var second = await AsStaff($"+scene/schedule {at}/{title}x=A pitch");
			var secondId = second.Split("Scheduled scene ")[1].Split(' ')[0];
			await SettleAsync();
			await Assert.That(await Think($"get({hook}/LOG)")).DoesNotContain($"/event scene-{secondId}=");
			await AsStaff($"+scene/cancel {secondId}");
		}
		finally
		{
			await WebAppFactoryArg.Services.GetRequiredService<IHookService>().ClearHookAsync("@DISCORD", "OVERRIDE");
			await God("@command/delete @discord");
			await UninstallAsync("discord-scenes", "discord");
		}
	}
}
