using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The bundled watch package, installed from the catalogue with who-where and driven with typed commands: the
/// watch list fed by the master room's ACONNECT and ADISCONNECT. Each test installs watch and removes it again.
/// Nothing waits on the clock: a connect outside the quiet window is written onto the store. Not in parallel:
/// +watch and +who are global.
/// </summary>
[NotInParallel]
public class WatchIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

	private IAccountService Accounts => WebAppFactoryArg.Services.GetRequiredService<IAccountService>();

	private string Store { get; set; } = string.Empty;

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message.ToPlainText()?.Trim() ?? string.Empty;

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	/// <summary>The lines <paramref name="player"/> heard that contain <paramref name="text"/>.</summary>
	private List<string> Heard(TestIsolationHelpers.TestPlayer player, string text)
		=> Notifications.For(player.DbRef).Where(line => line.Contains(text, StringComparison.Ordinal)).ToList();

	/// <summary>A connected player in a room of its own, holding <paramref name="role"/> when one is named.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix, string? role = null)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
		if (role is not null) await God($"@role/assign #{player.DbRef.Number}={role}");
		return player;
	}

	/// <summary>Logs <paramref name="player"/> in on a new connection, as their first one, and runs the connect hooks.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Connect(TestIsolationHelpers.TestPlayer player)
	{
		var handle = await TestIsolationHelpers.ConnectTestHandleAsync(ConnectionService, player.DbRef);
		var playerObject = (await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>();
		await WebAppFactoryArg.Services.GetRequiredService<IConnectionAnnounceService>()
			.AnnounceConnectAsync(playerObject, connectionCount: 1, isHiddenConnection: false);
		await WebAppFactoryArg.QueueBarrierAsync();
		return player with { Handle = handle };
	}

	/// <summary>Closes <paramref name="player"/>'s connection, which runs the disconnect hooks.</summary>
	private async Task Disconnect(TestIsolationHelpers.TestPlayer player)
	{
		await ConnectionService.Disconnect(player.Handle);
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	/// <summary>
	/// A table's text with its spaces, borders and line breaks taken out, so a cell the column wrapped reads
	/// whole. The shared world's long player names leave the Status column narrow.
	/// </summary>
	private static string Unwrapped(string table)
		=> new(table.Where(c => !char.IsWhiteSpace(c) && c != '|').ToArray());

	/// <summary>The key a player's records are filed under on the store.</summary>
	private async Task<string> Key(TestIsolationHelpers.TestPlayer player)
		=> await God($"think edit(objid(#{player.DbRef.Number}),#,,:,_)");

	/// <summary>An account holding <paramref name="players"/>.</summary>
	private async Task<SharpAccount> Account(params TestIsolationHelpers.TestPlayer[] players)
	{
		var username = TestIsolationHelpers.GenerateUniqueName("watch").ToLowerInvariant();
		var account = (await Accounts.CreateAccountAsync(username, null, "correct horse battery")).Expect<SharpAccount>();
		foreach (var player in players)
			await Accounts.AttachCharacterAsync(account.Id!,
				(await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>().Expect<SharpPlayer>());
		return account;
	}

	/// <summary>Leaves and comes back past the quiet time: <paramref name="player"/>'s connect is announced again.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Reconnect(TestIsolationHelpers.TestPlayer player)
	{
		await Disconnect(player);
		await God($"&WATCH`{await Key(player)}`SAID {Store}=1");
		return await Connect(player);
	}

	/// <summary>Installs who-where and watch; each test removes both.</summary>
	private async Task InstallAsync()
	{
		await ApplyAsync("who-where");
		await ApplyAsync("watch");
		var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("watch");
		Store = objects.First(o => o.Ref == "store").Objid;
	}

	private async Task ApplyAsync(string package)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			Installer,
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Server.Services.PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Services.Interfaces.IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		// AINSTALL is queued after the apply: it adds the commands.
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task UninstallAsync()
	{
		await WebAppFactoryArg.Services.UninstallWithBridgesAsync("watch");
		await WebAppFactoryArg.Services.UninstallWithBridgesAsync("who-where");
	}

	[Test]
	public async Task SwitchesPagesAndHelpAreChecked()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("SwAnn");

			await Assert.That(await As(ann, "+watch/bogus")).Contains("+help watch lists them.");
			await Assert.That(await As(ann, "+watch/add/del x")).Contains("Use one switch at a time.");
			await Assert.That(await As(ann, "+watch/add/2 x")).Contains("+watch/add takes no page number.");
			await Assert.That(await As(ann, "+watch/list/0")).Contains("Pages start at 1");
			await Assert.That(await As(ann, "+watch something")).Contains("+watch/add <name> watches someone.");

			await Assert.That(await As(ann, "+help watch")).Contains("+watch/watchers");
			// The staff topic is locked to config.admin, which the settings it documents need.
			await Assert.That(await As(ann, "+help watch/staff")).DoesNotContain("+config watch");
			await God($"@permission/allow #{ann.DbRef.Number}=config.admin");
			await Assert.That(await As(ann, "+help watch/staff")).Contains("+config watch");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task WithoutTheHelpBridge_AMessageNamesNoHelpTopic()
	{
		// Recorded as the administrator's choice, as the packages page records it: another test's install puts back every
		// bridge whose halves are both here, and a declined one stays out.
		var features = WebAppFactoryArg.Services.GetRequiredService<GameFeatureService>();
		try
		{
			await InstallAsync();
			var ann = await Player("NoHelpAnn");
			await features.SetDeclinedAsync("watch-help", declined: true);
			(await Installer.UninstallAsync("watch-help", force: false, CancellationToken.None)).Expect<Success>();

			await Assert.That(await As(ann, "+watch/bogus")).Contains("+watch has no /bogus switch.").And.DoesNotContain("+help");
			await Assert.That(await As(ann, "+watch something")).Contains("+watch/add <name> watches someone.").And.DoesNotContain("+help");
		}
		finally
		{
			await features.SetDeclinedAsync("watch-help", declined: false);
			await UninstallAsync();
		}
	}

	[Test]
	public async Task APlayerWatchedByAsManyAsFitIsRefusedMore()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("FullAnn");
			var bo = await Player("FullBo");
			var limit = int.Parse(await God("think config(max_attribute_value_length)"));
			// A watcher list that fills the attribute but for five bytes, too few for one more objid.
			await God($"&WATCH`{await Key(bo)}`BY {Store}={new string('x', limit - 5)}");

			await Assert.That(await As(ann, $"+watch/add {bo.Name}")).Contains($"has as many watchers as fit in {limit} bytes.");
			await Assert.That(await God($"think strlen(get({Store}/WATCH`{await Key(ann)}`LIST))")).IsEqualTo("0")
				.Because("a refused watch is not added to the watcher's own list");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AWatchTheStoreHasNoRoomForIsRefused()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("RoomAnn");
			var bo = await Player("RoomBo");
			var held = int.Parse(await God($"think nattr({Store}/**)"));
			// One attribute short of the four a first watch writes.
			using var limit = TestOptionsOverride.Scope(options => options with
			{
				Limit = options.Limit with { MaxAttributesPerObj = (uint)held + 3 }
			});

			await Assert.That(await As(ann, $"+watch/add {bo.Name}")).Contains("There is no room to record that");
			await Assert.That(await God($"think nattr({Store}/**)")).IsEqualTo(held.ToString())
				.Because("a refused watch writes nothing");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task SettingsAreChangedThroughPlusConfig()
	{
		try
		{
			await InstallAsync();
			var staff = await Player("WsStaff");
			await God($"@permission/allow #{staff.DbRef.Number}=config.admin");
			var ann = await Player("WsAnn");
			var bo = await Player("WsBo");

			await Assert.That(await As(staff, "+config watch")).Contains("max").And.Contains("quiet");
			await Assert.That(await As(staff, "+config watch/quiet=10m")).Contains("watch/quiet is now 10m, was 5m.");
			await As(staff, "+config/reset watch/quiet");

			// The most a player may watch is read from the setting.
			await Assert.That(await As(staff, "+config watch/max=1")).Contains("watch/max is now 1, was 100.");
			try
			{
				await Assert.That(await As(staff, $"+watch/add {ann.Name}")).Contains($"You watch {ann.Name} now");
				await Assert.That(await As(staff, $"+watch/add {bo.Name}")).Contains("You watch 1 people");
			}
			finally
			{
				await As(staff, "+config/reset watch/max");
			}
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AWatchListHearsConnectsAndLeavesWithinWhatThePlayerAllows()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("WaAnn");
			var bo = await Player("WaBo");
			var cy = await Player("WaCy");

			await Assert.That(await As(bo, "+watch")).Contains("You watch nobody.");
			await Assert.That(await As(bo, $"+watch/add {bo.Name}")).Contains("You cannot watch yourself.");
			await Assert.That(await As(bo, $"+watch/add {ann.Name}")).Contains($"You watch {ann.Name} now");
			await Assert.That(await As(bo, $"+watch/add {ann.Name}")).Contains($"You already watch {ann.Name}.");
			// +friend is the same command, the way Volund's FRIEND global spells it.
			await Assert.That(await As(cy, $"+friend/add {ann.Name}")).Contains($"You watch {ann.Name} now");
			await Assert.That(await As(bo, "+watch")).Contains("Watched and on").And.Contains(ann.Name).And.Contains("WaAnnRoom");
			// Nobody has a +who status, so there is no Status column of dashes.
			await Assert.That(await As(bo, "+watch")).DoesNotContain("Status");

			// +watch shows the status +who shows, whichever package gives it.
			var whoWhere = (await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("who-where"))
				.First(o => o.Ref == "ww_functions").Objid;
			var status = TestIsolationHelpers.GenerateUniqueName("WaStatus");
			var marker = "t" + Guid.NewGuid().ToString("N")[..12];
			(await WebAppFactoryArg.Services.ContributeAsync(marker, "who-where/status", $"if(strmatch(%1,#{ann.DbRef.Number}),{status},%0)"))
				.Expect<PackageApplyResult>();
			try
			{
				await Assert.That(Unwrapped(await As(bo, "+watch"))).Contains(status).And.Contains("Status");
			}
			finally
			{
				(await WebAppFactoryArg.Services.UninstallWithBridgesAsync(marker)).Expect<Success>();
			}
			await Assert.That(await As(bo, "+watch/list")).Contains(ann.Name).And.Contains("on now");
			var watchers = await As(ann, "+watch/watchers");
			await Assert.That(watchers).Contains(bo.Name).And.Contains(cy.Name).And.Contains("2 watching");

			// Bo and Cy hear Ann leave only when her connect was announced; this one was not.
			var annKey = await Key(ann);
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).IsEmpty();
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).IsEquivalentTo(new[] { $"[WATCH] {ann.Name} has connected." });
			await Assert.That(Heard(cy, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(await As(bo, "+watch/list")).Contains("on now");
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).Count().IsEqualTo(1);
			await Assert.That(await As(bo, "+watch/list")).Contains("ago");

			// A connect within the quiet setting's seconds of the last one announced is not announced, nor its leaving.
			ann = await Connect(ann);
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).Count().IsEqualTo(1);

			// Muted, Bo hears of nobody; Cy still does.
			await Assert.That(await As(bo, "+watch/mute")).Contains("You no longer hear when the people you watch connect and leave.");
			await God($"&WATCH`{annKey}`SAID {Store}=1");
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(Heard(cy, $"{ann.Name} has connected.")).Count().IsEqualTo(2);
			await As(bo, "+watch/unmute");

			// Ann's page lock keeps Cy out.
			await As(ann, $"@lock/page me=!#{cy.DbRef.Number}");
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).Count().IsEqualTo(2);
			await Assert.That(Heard(cy, $"{ann.Name} has disconnected.")).Count().IsEqualTo(1);
			await God($"@unlock/page #{ann.DbRef.Number}");

			// Hidden from watchers, or DARK, Ann is not announced; nor is her leaving once she hides.
			await God($"&WATCH`{annKey}`SAID {Store}=1");
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(2);
			await Assert.That(await As(ann, "+watch/hide")).Contains("Nobody can watch you now, or hear when you connect or leave.");
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).Count().IsEqualTo(2);
			await God($"&WATCH`{annKey}`SAID {Store}=1");
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(2);
			await Assert.That(await As(bo, "+watch")).Contains("Nobody you watch is on.");
			await As(ann, "+watch/unhide");
			await Disconnect(ann);
			await God($"@set #{ann.DbRef.Number}=DARK");
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(2);
			await God($"@set #{ann.DbRef.Number}=!DARK");

			// At login, a player hears who of those they watch is on.
			await Disconnect(bo);
			bo = await Connect(bo);
			await Assert.That(Heard(bo, "On now of those you watch:")).IsEquivalentTo(new[] { $"[WATCH] On now of those you watch: {ann.Name}." });

			await Assert.That(await As(cy, $"+friend/delete {ann.Name}")).Contains($"You no longer watch {ann.Name}.");
			await Assert.That(await As(cy, $"+watch/del {ann.Name}")).Contains($"You do not watch {ann.Name}.");
			await Assert.That(await As(ann, "+watch/watchers")).Contains("1 watching").And.DoesNotContain(cy.Name);

			// A connect nobody hears does not count: the leaving after it is not announced, and the next connect is.
			await Disconnect(ann);
			await As(bo, "+watch/mute");
			await God($"&WATCH`{annKey}`SAID {Store}=1");
			ann = await Connect(ann);
			await As(bo, "+watch/unmute");
			await Disconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has disconnected.")).Count().IsEqualTo(2);
			ann = await Connect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(3);
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AnAccountsListIsEveryCharactersAndNamesOnlyTheOneWhoAdded()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("AcAnn");
			var bo = await Player("AcBo");
			var boAlt = await Player("AcAltOfBo");
			var loner = await Player("AcLoner");
			var account = await Account(bo, boAlt);

			await Assert.That(await As(loner, $"+watch/accadd {ann.Name}")).Contains("This character is on no account");
			await Assert.That(await As(bo, $"+watch/accadd {boAlt.Name}")).Contains($"{boAlt.Name} is on your own account.");

			// A watch of Bo's own moves to the account's list.
			await As(bo, $"+watch/add {ann.Name}");
			await Assert.That(await As(bo, $"+watch/accadd {ann.Name}"))
				.Contains($"Every character on your account watches {ann.Name} now. Their +watch/watchers names only {bo.Name}.");
			await Assert.That(await As(boAlt, "+watch/list")).Contains(ann.Name).And.Contains("your account");
			await Assert.That(await As(boAlt, "+watch")).Contains(ann.Name);
			await Assert.That(await As(boAlt, $"+watch/add {ann.Name}")).Contains($"Your account already watches {ann.Name}");
			await Assert.That(await As(boAlt, $"+watch/accadd {ann.Name}")).Contains($"Your account already watches {ann.Name}.");
			await Assert.That(await As(boAlt, $"+watch/del {ann.Name}")).Contains($"+watch/accdel {ann.Name} takes them off it.");

			// Both hear, once each; Ann is told of Bo alone.
			ann = await Reconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(Heard(boAlt, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(await As(ann, "+watch/watchers")).Contains($"{bo.Name} (account)").And.Contains("1 watching")
				.And.DoesNotContain(boAlt.Name);
			boAlt = await Reconnect(boAlt);
			await Assert.That(Heard(boAlt, "On now of those you watch:")).Count().IsEqualTo(1);

			// A page lock against the character Ann knows of keeps out the rest of the account, whom she is not told of.
			await As(ann, $"@lock/page me=!#{bo.DbRef.Number}");
			ann = await Reconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(Heard(boAlt, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await God($"@unlock/page #{ann.DbRef.Number}");

			// Muting is each character's own.
			await As(bo, "+watch/mute");
			ann = await Reconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(Heard(boAlt, $"{ann.Name} has connected.")).Count().IsEqualTo(2);

			// When the character who added her leaves the account, the entry goes: Ann is never shown a different one.
			await Accounts.UnlinkCharacterAsync(account.Id!, bo.DbRef);
			await Assert.That(await As(boAlt, "+watch")).Contains("You watch nobody.");
			await Assert.That(await As(ann, "+watch/watchers")).Contains("Nobody watches you.");

			await As(boAlt, $"+watch/accadd {ann.Name}");
			await Assert.That(await As(ann, "+watch/watchers")).Contains(boAlt.Name).And.DoesNotContain(bo.Name);
			await Assert.That(await As(boAlt, $"+watch/accdel {ann.Name}")).Contains($"Your account no longer watches {ann.Name}.");
			await Assert.That(await As(boAlt, $"+watch/accdel {ann.Name}")).Contains($"Your account does not watch {ann.Name}.");

			// Someone destroyed takes no place on a full list.
			var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("watch");
			await God($"&DATA`CONFIG`MAX {objects.First(o => o.Ref == "watch").Objid}=1");
			await As(boAlt, $"+watch/accadd {loner.Name}");
			await Assert.That(await As(boAlt, $"+watch/accadd {ann.Name}")).Contains("Your account watches 1 people, as many as it can.");
			await Disconnect(loner);
			await God($"@nuke #{loner.DbRef.Number}");
			await God($"@nuke #{loner.DbRef.Number}");
			await Assert.That(await As(boAlt, $"+watch/accadd {ann.Name}")).Contains($"Every character on your account watches {ann.Name} now.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task APlayerOptsOutOrInAndTheGameChoosesTheDefault()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("OoAnn");
			var annAlt = await Player("OoAltOfAnn");
			var bo = await Player("OoBo");
			var staff = await Player("OoStaff");
			await God($"@permission/allow #{staff.DbRef.Number}=config.admin");
			await Account(ann, annAlt);
			await As(bo, $"+watch/add {ann.Name}");
			await Assert.That(await As(ann, "+help watch")).Contains("On this game people can watch you until you opt out.");

			// Opted out: nobody hears, sees when they were on, or adds them.
			await Assert.That(await As(ann, "+watch/optin")).Contains("People can already watch you.");
			await Assert.That(await As(ann, "+watch/optout")).Contains("Nobody can watch you now");
			await Assert.That(await As(ann, "+watch/hide")).Contains("You already opted out of being watched.");
			ann = await Reconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).IsEmpty();
			await Assert.That(await As(bo, "+watch")).Contains("Nobody you watch is on.");
			await Assert.That(await As(bo, "+watch/list")).Contains("not shown").And.DoesNotContain("on now");
			await Disconnect(ann);
			await Assert.That(await As(bo, "+watch/list")).Contains("not shown").And.DoesNotContain("ago");
			ann = await Connect(ann);
			await Assert.That(await As(staff, $"+watch/add {ann.Name}")).Contains($"{ann.Name} does not allow being watched.");
			await Assert.That(await As(staff, $"+watch/add {annAlt.Name}")).Contains($"You watch {annAlt.Name} now");
			await As(staff, $"+watch/del {annAlt.Name}");

			// The whole account, which one character cannot undo for itself.
			await Assert.That(await As(annAlt, "+watch/accoptout")).Contains("Nobody can watch any character on your account now");
			await Assert.That(await As(staff, $"+watch/add {annAlt.Name}")).Contains($"{annAlt.Name} does not allow being watched.");
			await Assert.That(await As(ann, "+watch/optin")).Contains("Your whole account opted out");
			await Assert.That(await As(ann, "+watch/accoptin")).Contains("People can watch the characters on your account now");
			ann = await Reconnect(ann);
			await Assert.That(Heard(bo, $"{ann.Name} has connected.")).Count().IsEqualTo(1).Because("Bo's watch was kept");

			// A game where players opt in: whoever has not is not watched.
			await Assert.That(await As(staff, "+config watch/optin=yes")).Contains("watch/optin is now yes");
			try
			{
				await Assert.That(await As(bo, "+help watch")).Contains("On this game nobody can watch you until you opt in.");
				await Assert.That(await As(ann, $"+watch/add {bo.Name}")).Contains($"{bo.Name} does not allow being watched.");
				await Assert.That(await As(bo, "+watch/optin")).Contains("People can watch you now");
				await Assert.That(await As(ann, $"+watch/add {bo.Name}")).Contains($"You watch {bo.Name} now");
			}
			finally
			{
				await As(staff, "+config/reset watch/optin");
			}
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task WatchingPublicAltsFollowsTheListAndNeverAHiddenOne()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("PaAnn");
			var brand = await Player("PaBrand");
			var cass = await Player("PaCass");
			var bo = await Player("PaBo");
			var loner = await Player("PaLoner");
			await Account(ann, brand, cass);
			// Public lists show approved characters unless the game says otherwise.
			foreach (var character in new[] { ann, brand, cass })
				await God($"@role/assign #{character.DbRef.Number}=approved");

			await Assert.That(await As(bo, $"+watch/alts {ann.Name}")).Contains("+watch has no /alts switch.");
			await ApplyAsync("alts");
			await Assert.That(await As(bo, "+help watch/alts")).Contains("every alt on their public list");

			// A private list and a player with no alts get the same answer, and nobody else is followed.
			var privately = await As(bo, $"+watch/alts {ann.Name}");
			await Assert.That(privately).Contains("You can follow none at the moment.").And.DoesNotContain(brand.Name);
			var none = await As(bo, $"+watch/alts {loner.Name}");
			await Assert.That(none.Replace(loner.Name, "X")).IsEqualTo(privately.Replace(ann.Name, "X"));
			await As(bo, $"+watch/del {loner.Name}");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).IsEmpty();

			// Made public, with one kept off it: the listed one is followed, the hidden one never named.
			await As(ann, $"+alts/hide {cass.Name}");
			await As(ann, "+alts/public on");
			brand = await Reconnect(brand);
			cass = await Reconnect(cass);
			await Assert.That(Heard(bo, brand.Name)).IsEquivalentTo(new[] { $"[WATCH] {brand.Name} has connected. They are an alt of {ann.Name}." });
			await Assert.That(await As(bo, "+watch")).Contains($"{brand.Name} (alt of {ann.Name})");
			await Assert.That(await As(bo, "+watch/list")).Contains("with alts").And.Contains($"alt of {ann.Name}");
			await Assert.That(string.Join("\n", Notifications.For(bo.DbRef))).DoesNotContain(cass.Name);
			await Assert.That(await As(brand, "+watch/watchers")).Contains($"{bo.Name} through {ann.Name}");
			await Assert.That(await As(cass, "+watch/watchers")).Contains("Nobody watches you.");
			await Assert.That(await As(bo, $"+watch/alts {ann.Name}")).Contains($"You already watch {ann.Name} and their alts.");

			// The hint when adding someone names no alt, and is there only when the list is public.
			await Assert.That(await As(loner, $"+watch/add {ann.Name}")).Contains($"+watch/alts {ann.Name} watches their public alts too.");
			await Assert.That(await As(loner, $"+watch/add {cass.Name}")).DoesNotContain("+watch/alts");

			// Opting out as Ann stops her alts being followed through her.
			await As(ann, "+watch/optout");
			await As(loner, $"+watch/del {ann.Name}");
			await Assert.That(await As(loner, $"+watch/alts {ann.Name}")).Contains($"{ann.Name} does not allow being watched.").And.DoesNotContain("You watch");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).Count().IsEqualTo(1);
			await As(ann, "+watch/optin");

			// A page lock on either of them keeps the watcher out.
			await As(ann, $"@lock/page me=!#{bo.DbRef.Number}");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).Count().IsEqualTo(1);
			await God($"@unlock/page #{ann.DbRef.Number}");

			// Watched directly as well, Brand is announced once, plainly.
			await As(bo, $"+watch/add {brand.Name}");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.").Last()).IsEqualTo($"[WATCH] {brand.Name} has connected.");
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).Count().IsEqualTo(2);
			await As(bo, $"+watch/del {brand.Name}");

			// On an account's list, Brand's lock against the character who added Ann keeps out the whole account.
			var dee = await Player("PaDee");
			var deeAlt = await Player("PaAltOfDee");
			await Account(dee, deeAlt);
			await As(dee, $"+watch/accadd {ann.Name}");
			await As(dee, $"+watch/alts {ann.Name}");
			brand = await Reconnect(brand);
			await Assert.That(Heard(deeAlt, $"{brand.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(await As(deeAlt, "+watch")).Contains(brand.Name);
			await As(brand, $"@lock/page me=!#{dee.DbRef.Number}");
			brand = await Reconnect(brand);
			await Assert.That(Heard(deeAlt, $"{brand.Name} has connected.")).Count().IsEqualTo(1);
			await Assert.That(await As(deeAlt, "+watch")).Contains(ann.Name).And.DoesNotContain(brand.Name);
			await God($"@unlock/page #{brand.DbRef.Number}");

			// In a group of her own, she is not followed through Ann.
			await As(ann, $"+alts/group {brand.Name}=2");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).Count().IsEqualTo(4);
			await As(ann, $"+alts/group {brand.Name}=1");

			// Private again, she is on her own again; and off, only she is watched.
			await As(ann, "+alts/public off");
			brand = await Reconnect(brand);
			await Assert.That(Heard(bo, $"{brand.Name} has connected.")).Count().IsEqualTo(4);
			await Assert.That(await As(bo, "+watch")).DoesNotContain(brand.Name);
			await As(ann, "+alts/public on");
			await Assert.That(await As(bo, $"+watch/alts {ann.Name}=off")).Contains($"You watch only {ann.Name} now");
			await Assert.That(await As(bo, "+watch")).Contains(ann.Name).And.DoesNotContain(brand.Name);
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("alts");
			await UninstallAsync();
		}
	}

	/// <summary>Large data: a player with two hundred watchers. The list pages, and a connect reaches every watcher once.</summary>
	[Test]
	public async Task ManyWatchersPageAndAnnounce()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("StAnn");
			var players = new List<TestIsolationHelpers.TestPlayer>();
			for (var count = 0; count < 200; count++)
			{
				players.Add(await Player("StW"));
			}
			// Two hundred watchers, written onto the store as +watch/add would.
			var annKey = await Key(ann);
			var objids = new List<string>();
			foreach (var watcher in players) objids.Add(await God($"think objid(#{watcher.DbRef.Number})"));
			await God($"&WATCH`{annKey} {Store}=objid(#{ann.DbRef.Number})");
			await God($"&WATCH`{annKey}`BY {Store}={string.Join(' ', objids)}");
			var watching = await As(ann, "+watch/watchers");
			await Assert.That(watching).Contains("page 1 of 4").Because("three names to a row, 18 rows to a page");
			await Assert.That(await As(ann, "+watch/watchers/4")).Contains("page 4 of 4");

			ann = await Connect(ann);
			foreach (var watcher in players)
			{
				await Assert.That(Heard(watcher, $"{ann.Name} has connected.")).Count().IsEqualTo(1);
			}
		}
		finally
		{
			await UninstallAsync();
		}
	}
}
