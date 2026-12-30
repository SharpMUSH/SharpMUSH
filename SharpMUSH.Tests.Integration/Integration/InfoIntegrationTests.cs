using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The bundled info package, installed from the catalogue and driven with typed commands: +info and +pinfo files
/// kept on the character, and +journal entries shared one at a time.
/// Each test installs the package and removes it again. Not in parallel: the commands are global.
/// </summary>
[NotInParallel]
public class InfoIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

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

	/// <summary>A connected player in a room of its own.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		return await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
	}

	private async Task InstallAsync()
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
			new ApplyRequest(BundledPackages.RemoteName, "info", null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because("info must install from the catalogue");
		// AINSTALL is queued after the apply: it adds the commands.
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task UninstallAsync() => await WebAppFactoryArg.Services.UninstallWithBridgesAsync("info");

	[Test]
	public async Task FilesArePublicOrPrivateAndStaffLockThem()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("InAnn");
			var bo = await Player("InBo");
			var staff = await Player("InStaff");
			await God($"@permission/allow #{staff.DbRef.Number}=softcode.info.staff");

			// What a player types is evaluated as that player; escaped brackets are kept.
			await Assert.That(await As(ann, "+info Background=Raised on the docks. \\[add(1,2)\\] 50%"))
				.Contains("Your info file Background is saved.");
			await Assert.That(await God($"think get(#{ann.DbRef.Number}/INFOFILE`1`TEXT)"))
				.IsEqualTo("Raised on the docks. [add(1,2)] 50%");
			await Assert.That(await As(ann, "+pinfo Secrets=Owes the harbourmaster.")).Contains("Your private file Secrets is saved.");

			// The tree is the package's: the player cannot write it with &.
			await As(ann, "&INFOFILE`1`TEXT me=Rewritten");
			await Assert.That(await God($"think get(#{ann.DbRef.Number}/INFOFILE`1`TEXT)")).StartsWith("Raised on the docks.");

			// Anyone reads +info, by a name's start; only the player and staff read +pinfo.
			await Assert.That(await As(bo, $"+info {ann.Name}/back")).Contains("Raised on the docks.");
			await Assert.That(await As(bo, $"+info {ann.Name}")).Contains("Background");
			await Assert.That(await As(bo, $"+pinfo {ann.Name}/Secrets"))
				.Contains($"Only {ann.Name} and staff read {ann.Name}'s private files.");
			await Assert.That(await As(staff, $"+pinfo {ann.Name}/Secrets")).Contains("Owes the harbourmaster.");
			await Assert.That(await As(ann, "+info me/Background")).Contains("Raised on the docks.");

			await Assert.That(await As(bo, $"+info {ann.Name}/Background=Mine now"))
				.Contains("Only staff change someone else's files.");
			await Assert.That(await As(bo, $"+info/lock {ann.Name}/Background")).Contains("Only staff lock files.");

			// A locked file is staff's; the player is told what staff did.
			await Assert.That(await As(staff, $"+info/lock {ann.Name}/Background"))
				.Contains($"{ann.Name}'s info file Background is locked: only staff change it now.");
			await Assert.That(string.Join("\n", Notifications.For(ann.DbRef))).Contains($"{staff.Name} locked your info file Background.");
			await Assert.That(await As(ann, "+info Background=Changed")).Contains("Staff locked Background, so only staff change it.");
			await Assert.That(await As(ann, "+info/delete Background")).Contains("Staff locked Background, so only staff change it.");
			await Assert.That(await As(staff, $"+info/unlock {ann.Name}/Background")).Contains("is unlocked.");
			await Assert.That(await As(ann, "+info/rename Background=History")).Contains("Your info file Background is called History now.");
			var copied = await As(ann, "+info/get History");
			await Assert.That(copied).Contains(@"+info History=Raised on the docks. \[add\(1\,2\)\] 50\%")
				.Because("the copied command is typed back, and typed text is evaluated");
			await Assert.That(await As(ann, copied.Trim())).Contains("Your info file History is updated.");
			await Assert.That(await God($"think get(#{ann.DbRef.Number}/INFOFILE`1`TEXT)"))
				.IsEqualTo("Raised on the docks. [add(1,2)] 50%");
			await Assert.That(await As(ann, "+info/delete History|Nothing"))
				.Contains("Your info file History is deleted.").And.Contains("There is no info file called 'Nothing'.");

			// Names keep to the characters the commands can parse.
			await Assert.That(await As(ann, "+info a,b=x")).Contains("A file's name cannot hold");
			await Assert.That(await As(ann, "+info/bogus")).Contains("+info has no /bogus switch.");
			await Assert.That(await As(ann, "+info/rename/2 x=y")).Contains("+info/rename takes no page number.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ApprovalLeavesFilesToStaff()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("ApAnn");
			await Assert.That(await As(ann, "+info Look=Tall.")).Contains("is saved.");
			await God($"@role/assign #{ann.DbRef.Number}=approved");

			// Off by default: an approved character still writes their own.
			await Assert.That(await As(ann, "+info Look=Taller.")).Contains("is updated.");
			await Assert.That(await As(ann, "+info")).Contains("sets one");
			await God("+config info/approval-lock=1");
			try
			{
				await Assert.That(await As(ann, "+info Look=Tallest.")).Contains("Staff keep your files now you are approved.");
				await Assert.That(await As(ann, "+info New=x")).Contains("Staff keep your files now you are approved.");
				await Assert.That(await As(ann, "+info")).Contains("reads one").And.DoesNotContain("sets one");
			}
			finally
			{
				await God("+config/reset info/approval-lock");
			}
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task SummariesAndOrderShowInTheList()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("SmAnn");
			await As(ann, "+info Apples=Kept in the cellar.");
			await As(ann, "+info Boat=Leaks.");
			await As(ann, "+info Cellar=Damp.");
			await Assert.That(await As(ann, "+info/summary Boat=A skiff \\[add(1,2)\\] paces long."))
				.Contains("The summary of your info file Boat is saved.");

			var list = await As(ann, "+info");
			await Assert.That(list).Contains("Summary").And.Contains("A skiff [add(1,2)] paces long.");
			await Assert.That(list.IndexOf("Apples", StringComparison.Ordinal)).IsLessThan(list.IndexOf("Boat", StringComparison.Ordinal));
			await Assert.That(await As(ann, "+info/get Boat")).Contains(@"+info/summary Boat=A skiff \[add\(1\,2\)\] paces long.");

			await Assert.That(await As(ann, "+info/order Cellar=1")).Contains("Your info file Cellar has place 1 in the list now.");
			await Assert.That(await As(ann, "+info/order Boat=1")).Contains("Cellar has place 1 already.");
			await Assert.That(await As(ann, "+info/order Boat=first")).Contains("A place in the list is a number from 0 to 9999.");
			await Assert.That(await As(ann, "+info 1")).Contains("Damp.");
			list = await As(ann, "+info");
			await Assert.That(list.IndexOf("Cellar", StringComparison.Ordinal)).IsLessThan(list.IndexOf("Apples", StringComparison.Ordinal));

			await Assert.That(await As(ann, "+info/reorder Boat|Apples"))
				.Contains("Your files are listed in this order now: Boat and Apples.");
			await Assert.That(await As(ann, "+info/reorder Boat|Boat")).Contains("Name each file once.");
			await Assert.That(await As(ann, "+info/order Boat=")).Contains("Your info file Boat is listed by its name now.");
			await Assert.That(await As(ann, "+info/all")).Contains("Kept in the cellar.").And.Contains("Leaks.").And.Contains("Damp.");
			await Assert.That(await As(ann, "+info/summary Boat=")).Contains("The summary of your info file Boat is gone.");
			await Assert.That(await As(ann, "+info")).DoesNotContain("Summary");
			await Assert.That(await As(ann, "+info/value Boat=2")).Contains("+info has no /value switch.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task StaffAddAKindOfFileWithConfig()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("KdAnn");
			var staff = await Player("KdStaff");
			await God($"@permission/allow #{staff.DbRef.Number}=softcode.info.staff");

			await God("+config/add info/kinds/spell=Spells");
			await God("+config info/kinds/spell/noun=spell");
			await God("+config info/kinds/spell/value=Rank");
			await God("+config info/kinds/spell/approval=lock");
			await God("+config info/kinds/spell/aliases=spells magic");
			await WebAppFactoryArg.QueueBarrierAsync();

			await Assert.That(await As(ann, "+spell Spark=Lights a candle.")).Contains("Your spell Spark is saved.");
			await Assert.That(await As(ann, "+magic")).Contains("Spells").And.Contains("Spark").And.DoesNotContain("Rank");
			await Assert.That(await As(ann, "+info")).DoesNotContain("Spark");
			await Assert.That(await As(ann, "+spell/value Spark=2")).Contains("Only staff set the rank of a spell.");
			await Assert.That(await As(staff, $"+spells/value {ann.Name}/Spark=2")).Contains("Spark has rank +2 now.");
			await Assert.That(await As(ann, "+spell")).Contains("Rank").And.Contains("+2");
			await Assert.That(await As(staff, $"+spell/lockall {ann.Name}")).Contains($"1 of {ann.Name}'s Spells is locked: only staff change it now.");
			await Assert.That(await As(ann, "+spell Spark=x")).Contains("Staff locked Spark, so only staff change it.");
			await Assert.That(await As(staff, $"+spell/unlockall {ann.Name}")).Contains($"1 of {ann.Name}'s Spells is unlocked.");

			await God($"@role/assign #{ann.DbRef.Number}=approved");
			await Assert.That(await As(ann, "+spell Spark=x")).Contains("Staff keep your Spells now you are approved.");
			await Assert.That(await As(ann, "+info Look=Tall.")).Contains("is saved.");

			await God($"@permission/allow #{staff.DbRef.Number}=config.admin");
			var taken = TestIsolationHelpers.GenerateUniqueName("tk").Replace("_", string.Empty).ToLowerInvariant()[..12];
			var other = await God("think create(Other Commands)");
			await God($"&CMD`TAKEN {other}=$+{taken} *:think Hello.");
			await God($"@set {other}=!no_command");
			await God($"@tel {other}=#2");
			await Assert.That(await As(staff, $"+config/add info/kinds/{taken}=Taken")).Contains($"The game has a command called +{taken} already.");
			await Assert.That(await As(staff, "+config/add info/kinds/info=Mine")).Contains("The game has a command called +info already.");
			await God($"+config/remove info/kinds/{taken}");
			await God("+config/remove info/kinds/info");
			await God($"@recycle/override {other}");

			await God("+config/remove info/kinds/spell");
			await Assert.That(await As(ann, "+spell")).DoesNotContain("Spark");
			await God("+config/add info/kinds/spell=Spells");
			// The command is written by ACONFIG, which is queued.
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await As(ann, "+spell")).Contains("Spark").Because("taking a kind away leaves its files on the characters");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	/// <summary>The package in the README's example, and a kind whose files a room holds.</summary>
	[Test]
	public async Task APackageAddsKindsOfFile()
	{
		var readme = await File.ReadAllTextAsync(Path.Join(TestPaths.RepositoryRoot, "examples", "packages", "info", "README.md"));
		var yaml = readme.Split("```yaml\n")[1].Split("```")[0];
		var manifest = WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>().ParseManifest(yaml)
			.Expect<ParsedPackageManifest>().Manifest;
		try
		{
			await InstallAsync();
			(await Installer.ApplyAsync(manifest, new PackageApplyRequest(
				new PackageApplySource("https://example.com/tests", "spells/", "test", "main"), new Dictionary<string, string>(), [])))
				.Expect<PackageApplyResult>();
			await WebAppFactoryArg.QueueBarrierAsync();
			var ann = await Player("PkAnn");
			var bo = await Player("PkBo");
			await Assert.That(await As(ann, "+spell Spark=Lights a candle.")).Contains("Your spell Spark is saved.");
			await Assert.That(await As(bo, $"+spell {ann.Name}/Spark")).Contains("Lights a candle.");
			var info = await God("think namegrab(lcon(#2),Info Files)");
			await Assert.That(await God($"think u({info}/API`KINDS)")).IsEqualTo("spell");
			await Assert.That(await God($"think u({info}/API`LEAF,spell,#{ann.DbRef.Number},u({info}/API`FIND,spell,#{ann.DbRef.Number},spa),TEXT)"))
				.IsEqualTo("Lights a candle.");
			await Assert.That(await God($"think u({info}/API`FILES,pinfo,#{ann.DbRef.Number})")).IsEmpty();

			// Files a room holds: whoever controls the room writes them.
			foreach (var (leaf, value) in new (string, string)[]
			{
				("", "Room notes"), ("`NOUN", "note"), ("`ON", "room"),
				("`ON`FIND", "if(cor(not(strlen(%0)),strmatch(%0,here)),objid(loc(%1))/NOTES`KEPT)"),
				("`ON`NAME", "name(before(%0,/))"), ("`ON`MAY", "controls(%1,before(%0,/))")
			})
				await God($"&KIND`TEST`NOTE{leaf} {info}={value}");
			await God($"&CMD`NOTE {info}=$+note *:@include/args %!/API`COMMAND=word,note,switches,,argument,%0");
			await God($"@chown loc(#{ann.DbRef.Number})=#{ann.DbRef.Number}");
			await Assert.That(await As(ann, "+note Door=Sticks.")).Contains("note Door is saved.");
			await Assert.That(await God($"think get([loc(#{ann.DbRef.Number})]/NOTES`KEPT`1`TEXT)")).IsEqualTo("Sticks.");
			await Assert.That(await As(ann, "+note here/Door")).Contains("Sticks.");
			await Assert.That(await As(ann, "+note cellar/Door")).Contains("There is no room called 'cellar'.");
			await Assert.That(await God($"think u({info}/API`FILES,note,#{ann.DbRef.Number})")).IsEmpty().Because("a character holds no room notes");
			await God($"@tel #{bo.DbRef.Number}=loc(#{ann.DbRef.Number})");
			await Assert.That(await As(bo, "+note Door")).Contains("Sticks.");
			await Assert.That(await As(bo, "+note Door=Open.")).Contains("You may not change the files of");
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("spells");
			await UninstallAsync();
		}
	}

	[Test]
	public async Task JournalEntriesAreReadOnlyWhereShared()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("JnAnn");
			var bo = await Player("JnBo");
			var cy = await Player("JnCy");

			await Assert.That(await As(ann, "+journal The night market=Nobody followed.")).Contains("Journal entry 1, The night market, is written.");
			await Assert.That(await As(ann, "+journal Second=Still nobody.")).Contains("Journal entry 2, Second, is written.");
			await Assert.That(await As(bo, $"+journal {ann.Name}")).Contains($"Nothing in {ann.Name}'s journal is shared with you.");
			await Assert.That(await As(bo, $"+journal {ann.Name}/1")).Contains("that you can read.");

			// Shared with one player: they are told, read it, and see only "you" as its readers.
			await Assert.That(await As(ann, $"+journal/share 1={bo.Name}")).Contains($"{bo.Name} reads journal entry 1, The night market, now.");
			await Assert.That(string.Join("\n", Notifications.For(bo.DbRef))).Contains($"{ann.Name} shared a journal entry");
			var seen = await As(bo, $"+journal {ann.Name}");
			await Assert.That(seen).Contains("The night market").And.DoesNotContain("Second");
			await Assert.That(await As(bo, $"+journal {ann.Name}/1")).Contains("Nobody followed.");
			await Assert.That(await As(cy, $"+journal {ann.Name}/1")).Contains("that you can read.");

			await Assert.That(await As(ann, "+journal/share 2=all")).Contains("Everyone reads journal entry 2, Second, now.");
			await Assert.That(await As(cy, $"+journal {ann.Name}/2")).Contains("Still nobody.");
			await Assert.That(await As(ann, "+journal/unshare 1")).Contains("Only you and staff read journal entry 1");
			await Assert.That(await As(bo, $"+journal {ann.Name}/1")).Contains("that you can read.");

			await Assert.That(await As(ann, "+journal/edit 1=Somebody followed.")).Contains("is updated.");
			await Assert.That(await As(ann, "+journal/get 1")).Contains("+journal/edit 1=Somebody followed.");
			await Assert.That(await As(ann, "+journal/share 1=nobody-by-that-name")).Contains("There is no player called 'nobody-by-that-name'.");
			await Assert.That(await As(ann, "+journal/delete 1")).Contains("Journal entry 1, The night market, is deleted.");
			await Assert.That(await As(ann, "+journal 2")).Contains("Still nobody.");
		}
		finally
		{
			await UninstallAsync();
		}
	}
}
