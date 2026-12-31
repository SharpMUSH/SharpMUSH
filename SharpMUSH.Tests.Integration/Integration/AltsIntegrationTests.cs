using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The bundled alts package, installed from the catalogue and driven with typed commands: +alts lists the
/// characters on your account, private until the account makes the list public, with any one kept off it, and
/// staff with players.view see every one. Each test installs the package and removes it again. Not in parallel:
/// +alts is global.
/// </summary>
[NotInParallel]
public class AltsIntegrationTests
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
	private string Alts { get; set; } = string.Empty;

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

	/// <summary>An account holding <paramref name="players"/>.</summary>
	private async Task<SharpAccount> Account(params TestIsolationHelpers.TestPlayer[] players)
	{
		var username = TestIsolationHelpers.GenerateUniqueName("alts").ToLowerInvariant();
		var account = (await Accounts.CreateAccountAsync(username, null, "correct horse battery")).Expect<SharpAccount>();
		foreach (var player in players)
			await Accounts.AttachCharacterAsync(account.Id!,
				(await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>().Expect<SharpPlayer>());
		return account;
	}

	private static string Key(SharpAccount account) => account.Id!.Replace('/', '_').ToUpperInvariant();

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
			new ApplyRequest(BundledPackages.RemoteName, "alts", null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because("alts must install from the catalogue");
		// AINSTALL is queued after the apply: it adds the command.
		await WebAppFactoryArg.QueueBarrierAsync();
		var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("alts");
		Store = objects.First(o => o.Ref == "store").Objid;
		Alts = objects.First(o => o.Ref == "alts").Objid;
	}

	/// <summary>Has public lists show every character, as a game with no approval would.</summary>
	private async Task ShowEveryoneAsync() => await God($"&DATA`CONFIG`SHOW-LOCK {Alts}=#true");

	private async Task UninstallAsync() => await WebAppFactoryArg.Services.UninstallWithBridgesAsync("alts");

	[Test]
	public async Task AListIsPrivateUntilTheAccountMakesItPublic()
	{
		try
		{
			await InstallAsync();
			await ShowEveryoneAsync();
			var ann = await Player("AlAnn");
			var annAlt = await Player("AlAnnAlt");
			var bo = await Player("AlBo");
			await Account(ann, annAlt);

			// Your own list is always yours, every character on it, and says it is private.
			var own = await As(ann, "+alts");
			await Assert.That(own).Contains("Your alts").And.Contains(ann.Name).And.Contains(annAlt.Name)
				.And.Contains("online").And.Contains("Your list is private");

			// Anyone else hears only that it is private, never how many there are.
			var refused = await As(bo, $"+alts {ann.Name}");
			await Assert.That(refused).Contains($"[ALTS] {ann.Name}'s alts are private.").And.DoesNotContain(annAlt.Name);

			// Made public from one character, it holds for the whole account.
			await Assert.That(await As(annAlt, "+alts/public on")).Contains("Your alts are public");
			await Assert.That(await As(ann, "+alts/public")).Contains("Your list is public.");
			var listed = await As(bo, $"+alts {ann.Name}");
			await Assert.That(listed).Contains($"Alts of {ann.Name}").And.Contains(annAlt.Name).And.Contains("online");
			await Assert.That(await As(bo, $"+alts {annAlt.Name}")).Contains(ann.Name);

			await Assert.That(await As(ann, "+alts/public off")).Contains("Your alts are private");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains($"{ann.Name}'s alts are private.").And.DoesNotContain(annAlt.Name);

			await Assert.That(await As(ann, "+alts/public maybe")).Contains("+alts/public on lets anyone list your alts");
			await Assert.That(await As(ann, "+alts/bogus")).Contains("+alts has no /bogus switch.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AHiddenAltIsLeftOffThePublicListAndAnsweredAsPrivate()
	{
		try
		{
			await InstallAsync();
			await ShowEveryoneAsync();
			var ann = await Player("HdAnn");
			var annAlt = await Player("HdAnnAlt");
			var annThird = await Player("HdAnnThird");
			var bo = await Player("HdBo");
			await Account(ann, annAlt, annThird);
			await As(ann, "+alts/public on");

			await Assert.That(await As(ann, $"+alts/hide {annAlt.Name}")).Contains($"{annAlt.Name} is off your public list.");
			await Assert.That(await As(ann, $"+alts/hide {annAlt.Name}")).Contains("is already off your public list.");
			await Assert.That(await As(ann, "+alts")).Contains(annAlt.Name).And.Contains("hidden");

			var listed = await As(bo, $"+alts {ann.Name}");
			await Assert.That(listed).Contains(annThird.Name).And.DoesNotContain(annAlt.Name);
			// Asked about the hidden one itself, the answer is the private one: it is never linked to the others.
			var hidden = await As(bo, $"+alts {annAlt.Name}");
			await Assert.That(hidden).Contains($"{annAlt.Name}'s alts are private.").And.DoesNotContain(ann.Name);

			// Only a character on your own account can be hidden.
			await Assert.That(await As(ann, $"+alts/hide {bo.Name}")).Contains($"{bo.Name} is not on your account.");

			await Assert.That(await As(ann, $"+alts/unhide {annAlt.Name}")).Contains($"{annAlt.Name} is back on your public list.");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(annAlt.Name);
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task StaffSeeEveryAltAndAnUnlistedPlayerIsRefused()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("StAnn");
			var annAlt = await Player("StAnnAlt");
			var staff = await Player("StStaff");
			var loner = await Player("StLoner");
			var bo = await Player("StBo");
			var account = await Account(ann, annAlt);
			await God($"@permission/allow #{staff.DbRef.Number}=players.view");
			await As(ann, $"+alts/hide {annAlt.Name}");

			// Private, and one hidden: staff still see both, the hidden one marked, and the account's name.
			var seen = await As(staff, $"+alts {ann.Name}");
			await Assert.That(seen).Contains(annAlt.Name).And.Contains("hidden").And.Contains(account.Username);
			await Assert.That(await As(staff, $"+alts {loner.Name}")).Contains($"{loner.Name} is on no account.");

			// A character on no account answers anyone else exactly as a private list does.
			await Assert.That(await As(bo, $"+alts {loner.Name}")).Contains($"{loner.Name}'s alts are private.");
			await Assert.That(await As(loner, "+alts")).Contains("This character is on no account");
			await Assert.That(await As(bo, "+alts nobody-by-that-name")).Contains("There is no player called 'nobody-by-that-name'.");
			// What a player types is evaluated as the player who typed it, as a built-in command's argument is.
			await Assert.That(await As(bo, "+alts [add(1,2)]")).Contains("There is no player called '3'.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task APublicListShowsOnlyTheCharactersTheGamesLockLetsThrough()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("LkAnn");
			var approved = await Player("LkApproved");
			var unapproved = await Player("LkUnapproved");
			var helper = await Player("LkHelper");
			var bo = await Player("LkBo");
			var staff = await Player("LkStaff");
			await Account(ann, approved, unapproved, helper);
			foreach (var character in new[] { ann, approved })
				await God($"@role/assign #{character.DbRef.Number}=approved");
			foreach (var character in new[] { helper, staff })
				await God($"@permission/allow #{character.DbRef.Number}=players.view");
			await As(ann, "+alts/public on");

			// Approved characters and staff by default; the other one is left out, and answers as a private list does.
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(approved.Name).And.Contains(helper.Name)
				.And.DoesNotContain(unapproved.Name);
			await Assert.That(await As(bo, $"+alts {unapproved.Name}")).Contains($"{unapproved.Name}'s alts are private.")
				.And.DoesNotContain(ann.Name);
			await Assert.That(await God($"think member(u({Alts}/API`TOGETHER,#{ann.DbRef.Number}),objid(#{unapproved.DbRef.Number}))")).IsEqualTo("0");

			// Its owner and staff still see it, marked.
			await Assert.That(await As(ann, "+alts")).Contains(unapproved.Name).And.Contains("not shown")
				.And.Contains("Not shown: only you and staff see it.");
			await Assert.That(await As(staff, $"+alts {ann.Name}")).Contains(unapproved.Name).And.Contains("not shown");

			// Approval puts it on the list.
			await God($"@role/assign #{unapproved.DbRef.Number}=approved");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(unapproved.Name);
			await Assert.That(await As(ann, "+alts")).DoesNotContain("ot shown");

			// Staff choose another lock with +config.
			await Assert.That(await God($"think comp(get({Alts}/DATA`CONFIG`SHOW-LOCK),get({Alts}/DATA`CONFIG`SHOW-LOCK`DEFAULT))")).IsEqualTo("0");
			await God("+config alts/show-lock=role^approved");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(approved.Name).And.DoesNotContain(helper.Name);
			await God("+config alts/show-lock=#true");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(helper.Name);

			// The lock never makes a private list public.
			await As(ann, "+alts/public off");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains($"{ann.Name}'s alts are private.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task GroupsAreListedApartAndNeverLinked()
	{
		try
		{
			await InstallAsync();
			await ShowEveryoneAsync();
			var ann = await Player("GrAnn");
			var brand = await Player("GrBrand");
			var cass = await Player("GrCass");
			var dov = await Player("GrDov");
			var bo = await Player("GrBo");
			var staff = await Player("GrStaff");
			var account = await Account(ann, brand, cass, dov);
			await God($"@permission/allow #{staff.DbRef.Number}=players.view");

			// Everyone starts in group 1, and no Group column shows until another is used.
			await Assert.That(await As(ann, "+alts")).DoesNotContain("Group");
			await Assert.That(await As(ann, $"+alts/group {cass.Name}")).Contains($"{cass.Name} is in group 1.");
			await Assert.That(await As(ann, $"+alts/group {cass.Name}=2")).Contains($"{cass.Name} is in group 2 now, alone.");
			await Assert.That(await As(ann, $"+alts/group {dov.Name}=2")).Contains($"{dov.Name} is in group 2 now, with {cass.Name}.");
			await Assert.That(await As(ann, $"+alts/group {dov.Name}=2")).Contains($"{dov.Name} is already in group 2.");
			await Assert.That(await As(ann, $"+alts/group {dov.Name}=0")).Contains("A group is a number from 1 to 999999.");
			await Assert.That(await As(ann, $"+alts/group {dov.Name}=x")).Contains("A group is a number from 1 to 999999.");
			await Assert.That(await As(ann, $"+alts/group {bo.Name}=2")).Contains($"{bo.Name} is not on your account.");
			await Assert.That(await As(ann, "+alts")).Contains("Group").And.Contains(dov.Name).And.Contains(brand.Name);
			await Assert.That(await As(ann, "+alts 2")).Contains("Your alts in group 2").And.Contains(cass.Name).And.DoesNotContain(brand.Name);
			await Assert.That(await As(brand, "+alts/group 3")).Contains($"{brand.Name} is in group 3 now, alone.");
			await Assert.That(await As(brand, "+alts/set 1")).Contains($"{brand.Name} is in group 1 now, with {ann.Name}.");
			await Assert.That(await As(ann, "+alts 7")).Contains("You have nobody in group 7.");

			// Others see the group of the one they ask about, and nothing that says there is another.
			await As(ann, "+alts/public on");
			await Assert.That(await As(bo, $"+alts {ann.Name}")).Contains(brand.Name)
				.And.DoesNotContain(cass.Name).And.DoesNotContain(dov.Name).And.DoesNotContain("roup");
			await Assert.That(await As(bo, $"+alts {cass.Name}")).Contains(dov.Name)
				.And.DoesNotContain(ann.Name).And.DoesNotContain(brand.Name).And.DoesNotContain("roup");
			await Assert.That(await As(staff, $"+alts {ann.Name}")).Contains(dov.Name).And.Contains("Group");

			// A whole group is hidden and shown by its number.
			await Assert.That(await As(ann, "+alts/hide 2")).Contains("Everyone in group 2 is off your public list:").And.Contains(cass.Name);
			await Assert.That(await As(bo, $"+alts {cass.Name}")).Contains($"{cass.Name}'s alts are private.");
			await Assert.That(await As(ann, "+alts/unhide 2")).Contains("Everyone in group 2 is on your public list:");
			await Assert.That(await As(bo, $"+alts {cass.Name}")).Contains(dov.Name);

			// Leaving the account forgets the group.
			await Accounts.UnlinkCharacterAsync(account.Id!, dov.DbRef);
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await God($"think words(lattr({Store}/ACCOUNT`{Key(account)}`GROUP`*))")).IsEqualTo("1");
			await As(ann, $"+alts/group {cass.Name}=1");
			await Assert.That(await God($"think words(lattr({Store}/ACCOUNT`{Key(account)}`GROUP`*))")).IsEqualTo("0");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AnAltThatLeavesTheAccountIsForgotten()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("UlAnn");
			var annAlt = await Player("UlAnnAlt");
			var account = await Account(ann, annAlt);
			var key = Key(account);
			var altKey = (await God($"think objid(#{annAlt.DbRef.Number})")).Replace("#", string.Empty).Replace(':', '_');

			await As(ann, $"+alts/hide {annAlt.Name}");
			await Assert.That(await God($"think hasattr({Store},ACCOUNT`{key}`HIDDEN`{altKey})")).IsEqualTo("1");

			await Accounts.UnlinkCharacterAsync(account.Id!, annAlt.DbRef);
			// PLAYER`UNLINK is queued, and its attribute on the event handler queues the Alts object's own.
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();

			await Assert.That(await God($"think hasattr({Store},ACCOUNT`{key}`HIDDEN`{altKey})")).IsEqualTo("0");
			// Nothing else was kept for the account, so its branch is gone too.
			await Assert.That(await God($"think hasattr({Store},ACCOUNT`{key})")).IsEqualTo("0");
			await Assert.That(await As(ann, "+alts")).DoesNotContain(annAlt.Name);
		}
		finally
		{
			await UninstallAsync();
		}
	}
}
