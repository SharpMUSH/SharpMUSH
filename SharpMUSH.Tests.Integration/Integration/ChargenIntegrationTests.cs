using System.Text.Json;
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
/// The bundled chargen package, installed from the catalogue and driven the way applicants and reviewers drive
/// it: typed commands, its settings and hooks, and the routes the chargen-app portal page reads and posts to.
/// Each test installs the package and removes it again, so the queue starts empty. Not in parallel: the
/// commands it adds are global, and another test's install would replace the store.
/// </summary>
[NotInParallel]
public class ChargenIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	// Ordinary triggers may enqueue more triggers; command completion includes those descendants.
	private ValueTask SettleCommandsAsync() => WebAppFactoryArg.Services.GetRequiredService<ITaskScheduler>()
		.DrainImmediateQueueForTests(TimeSpan.FromSeconds(60));
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

	private async Task<string> God(string command)
	{
		var result = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		await SettleCommandsAsync();
		return result.Message.ToPlainText()?.Trim() ?? string.Empty;
	}

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		await SettleCommandsAsync();
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await SettleCommandsAsync();
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	/// <summary>A connected player in a room of its own, holding <paramref name="role"/> when one is named.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix, string? role = null)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
		if (role is not null)
		{
			await God($"@role/assign #{player.DbRef.Number}={role}");
		}

		return player;
	}

	private async Task<string> Objid(TestIsolationHelpers.TestPlayer player) => await God($"think [objid(#{player.DbRef.Number})]");

	/// <summary>The key a player's application is filed under: their objid without # and :.</summary>
	private async Task<string> Key(TestIsolationHelpers.TestPlayer player) =>
		(await Objid(player)).TrimStart('#').Replace(':', '_');

	/// <summary>The Chargen object's dbref: the newest, since an earlier test's may not be gone yet.</summary>
	private async Task<string> Chargen() =>
		await God("think [last(squish(iter(lsearch(all,type,thing,name,Chargen),if(cand(strmatch(name(%i0),Chargen),not(hasflag(%i0,GOING))),%i0))))]");

	/// <summary>A leaf of the Chargen Store, which holds the applications.</summary>
	private async Task<string> Stored(string leaf) =>
		await God($"think [get(last(squish(iter(lsearch(all,type,thing,name,Chargen Store),if(cand(strmatch(name(%i0),Chargen Store),not(hasflag(%i0,GOING))),%i0))))/{leaf})]");

	private async Task<bool> HasRole(TestIsolationHelpers.TestPlayer player, string role) =>
		await God($"think [hasrole(#{player.DbRef.Number},{role})]") == "1";

	private async Task InstallAsync(string package)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			Installer,
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Server.Services.PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Server.Services.PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Services.Interfaces.IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Services.Interfaces.IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		// AINSTALL is queued after the apply: it adds the commands.
		await SettleCommandsAsync();
	}

	private async Task UninstallAsync()
	{
		await Installer.UninstallAsync("chargen-app", force: true, CancellationToken.None);
		await WebAppFactoryArg.Services.UninstallWithBridgesAsync("chargen");
	}

	private async Task<JsonElement> Http(string method, string path, string body, TestIsolationHelpers.TestPlayer? viewer)
	{
		var dispatcher = WebAppFactoryArg.Services.GetRequiredService<IHttpHandlerCommandDispatcher>();
		DBRef? who = viewer is null ? null : DBRef.Parse(await Objid(viewer));
		var response = (await dispatcher.DispatchAsync(method, path, body, [], IHttpHandlerCommandDispatcher.UnknownAddress, who))
			.Expect<HttpHandlerResult>();
		await Assert.That(response.Status).IsEqualTo(200).Because(response.Body);
		await Assert.That(response.ContentType).StartsWith("application/json");
		return JsonDocument.Parse(response.Body).RootElement.Clone();
	}

	/// <summary>A datum's value from a data payload.</summary>
	private static JsonElement Datum(JsonElement data, string key) =>
		data.GetProperty("fields").GetProperty(key).GetProperty("value");

	/// <summary>Fills in the default form's required fields and submits, as <paramref name="player"/>.</summary>
	private async Task ApplyAsync(TestIsolationHelpers.TestPlayer player)
	{
		await As(player, "+app/set concept=A ferry pilot");
		await As(player, "+app/set archetype=rogue");
		await As(player, "+app/set background=Born on the barges.");
		await Assert.That(await As(player, "+app/submit")).Contains("Submitted.");
	}

	[Test]
	public async Task AnApplicationGoesBackAndForthUntilItIsApproved()
	{
		try
		{
			await InstallAsync("chargen");
			var applicant = await Player("CgApp");
			var reviewer = await Player("CgRev", "application-reviewer");
			var chargen = await Chargen();
			await God($"&ON`APPROVE {chargen}=&CHARGEN_HOOK %<character>=%<actor> said %<message>");

			await Assert.That(await As(applicant, "+app/set archetype=bard")).Contains("Archetype is one of: Fighter, Scholar, Rogue, Mystic.");
			await Assert.That(await As(applicant, "+app/set archetype=rogue")).Contains("Archetype saved.");
			await Assert.That(await God($"think [get(#{applicant.DbRef.Number}/ARCHETYPE)]")).IsEqualTo("Rogue")
				.Because("the answer is the character's own attribute, and a choice is kept as the form writes it");
			await Assert.That(await As(applicant, "&ARCHETYPE me=Fighter")).Contains("Permission denied. You cannot change the ARCHETYPE attribute")
				.Because("only +app changes an answer, so every change shows in the next round");
			await Assert.That(await As(applicant, "+app/set nosuch=x")).Contains("There is no field 'nosuch'.");
			await Assert.That(await As(applicant, "+app/submit")).Contains("Fill in concept and background first.");
			await Assert.That(await As(reviewer, $"+app {applicant.Name}")).Contains($"{applicant.Name} has not submitted an application yet.")
				.Because("staff see an application only once it has been submitted");
			await Assert.That(await As(reviewer, "+apps/all")).DoesNotContain(applicant.Name);

			await As(applicant, "+app/set concept=A ferry pilot, who never misses a tide");
			await As(applicant, "+app/set background=Born on the river barges.");
			await Assert.That(await As(applicant, "+app/submit")).Contains("Submitted. Number 1 of 1 in the queue.");
			await Assert.That(await As(applicant, "+app/set concept=Changed")).Contains("Staff have your application.")
				.Because("a submitted application is not changed until it is withdrawn");

			await Assert.That(await As(reviewer, "+apps")).Contains(applicant.Name).And.Contains("Applications waiting");
			await Assert.That(await As(applicant, "+apps")).Contains("Only application reviewers can do that.");

			var commented = await As(applicant, "+app/comment history=Ask me anything.");
			await Assert.That(commented).Contains("Comment added.");
			await As(reviewer, $"+app/comment {applicant.Name}/history=Which river?");
			await As(reviewer, $"+app/note {applicant.Name}/history=Looks thin.");
			var own = await As(applicant, "+app");
			await Assert.That(own).Contains("Which river?").And.DoesNotContain("Looks thin.")
				.Because("a staff note is for reviewers");
			await Assert.That(await As(reviewer, $"+app {applicant.Name}")).Contains("Looks thin.").And.Contains("staff only");

			await Assert.That(await As(applicant, $"+app/approve {applicant.Name}")).Contains("Only application reviewers can do that.");
			var returned = await As(reviewer, $"+app/return {applicant.Name}=Name the river.");
			await Assert.That(returned).Contains($"Returned to {applicant.Name} for changes.");
			await Assert.That(await As(applicant, "+app")).Contains("Needs changes").And.Contains("Name the river.");

			await As(applicant, "+app/set background=Born on the barges of the Sallow.");
			await Assert.That(await As(applicant, "+app/submit")).Contains("Submitted.");
			var diff = await As(reviewer, $"+app/diff {applicant.Name}");
			await Assert.That(diff).Contains("round 1 to").And.Contains("Born on the river barges.")
				.And.Contains("Born on the barges of the Sallow.").And.DoesNotContain("A ferry pilot")
				.Because("only what changed is shown");
			await Assert.That(await God($"think [get(#{applicant.DbRef.Number}/CHARGEN`ROUND`1`BACKGROUND`1)]")).IsEqualTo("Born on the river barges.")
				.Because("each round is kept on the character");
			await Assert.That(await As(applicant, "&CHARGEN`ROUND`1`BACKGROUND`1 me=Rewritten")).Contains("Permission denied. You cannot change the CHARGEN`ROUND`1`BACKGROUND`1 attribute")
				.Because("a character cannot rewrite what it submitted");

			await Assert.That(await As(reviewer, $"+app/approve {applicant.Name}=Welcome.")).Contains($"Approved {applicant.Name}.");
			await SettleCommandsAsync();
			await Assert.That(await HasRole(applicant, "approved")).IsTrue();
			await Assert.That(await God($"think [get(#{applicant.DbRef.Number}/CHARGEN_HOOK)]")).IsEqualTo($"{await Objid(reviewer)} said Welcome.")
				.Because("ON`APPROVE runs with the character, the reviewer and the message by name");
			await Assert.That(await As(reviewer, "+apps/decided")).Contains(applicant.Name);
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ACapKeepsAWaitlistThatFillsAsPlacesOpen()
	{
		try
		{
			await InstallAsync("chargen");
			var role = $"cgcap{Guid.NewGuid():N}"[..14];
			await God($"@role/create {role}=Staff");
			await God($"+config chargen/approved-role={role}");
			await God("+config chargen/cap=1");
			var reviewer = await Player("CgCapR", "application-reviewer");
			var first = await Player("CgCapA");
			var second = await Player("CgCapB");
			var third = await Player("CgCapC");
			await ApplyAsync(first);
			await ApplyAsync(second);
			await ApplyAsync(third);

			await As(reviewer, $"+app/approve {first.Name}");
			await Assert.That(await HasRole(first, role)).IsTrue();
			var waits = await As(reviewer, $"+app/approve {second.Name}");
			await Assert.That(waits).Contains("Every place is taken").And.Contains("Number 1 on the waitlist.");
			await Assert.That(await HasRole(second, role)).IsFalse();
			await As(reviewer, $"+app/approve {third.Name}");
			await Assert.That(await As(reviewer, "+apps/waitlist")).Contains(second.Name).And.Contains(third.Name);
			await Assert.That(await As(third, "+app")).Contains("Number 2 on the waitlist.");

			await God("+config chargen/cap=2");
			await Assert.That(await HasRole(second, role)).IsTrue().Because("a higher cap admits the first waiting");
			await Assert.That(await HasRole(third, role)).IsFalse();

			await Assert.That(await As(reviewer, $"+app/retire {first.Name}")).Contains($"Retired {first.Name}.");
			await Assert.That(await HasRole(first, role)).IsFalse();
			await Assert.That(await HasRole(third, role)).IsTrue().Because("a retired character's place goes to the next waiting");
			await Assert.That(await As(reviewer, $"+app/retire {first.Name}")).Contains("Only an approved application can be retired.");

			await Assert.That(await As(first, "+app/submit")).Contains("Submitted.")
				.Because("a retired character may apply again");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task StaffApproveACharacterWithNoApplicationAndTakeItBack()
	{
		try
		{
			await InstallAsync("chargen");
			var player = await Player("CgDirect");
			var wizard = await Player("CgDirWiz", "wizard");
			var reviewer = await Player("CgDirRev", "application-reviewer");
			var chargen = await Chargen();
			await God($"&ON`UNAPPROVE {chargen}=&CHARGEN_HOOK %<character>=%<actor> said %<message>");

			await Assert.That(await As(player, $"+approve {reviewer.Name}")).Contains("Only application reviewers can do that.");
			await Assert.That(await As(player, $"+unapprove {reviewer.Name}")).Contains("Only application reviewers can do that.");
			await Assert.That(await As(reviewer, "+approve")).Contains("Name the character to approve.");
			await Assert.That(await As(reviewer, "+app/approve")).Contains("Name the character to approve.");
			await Assert.That(await As(reviewer, "+app/unapprove")).Contains("Name the character whose approval you take back.");
			await Assert.That(await As(reviewer, "+approve Nobody_At_All")).Contains("There is no player called 'Nobody_At_All'.");
			await Assert.That(await As(reviewer, $"+approve {reviewer.Name}")).Contains("Someone else has to approve your character.");
			await Assert.That(await As(reviewer, $"+unapprove {player.Name}")).Contains($"{player.Name} is not approved.");
			await Assert.That(await As(reviewer, $"+approve/now {player.Name}")).Contains("+app has no /approve/now switch.");

			// A draft nobody sent stays private.
			await As(player, "+app/set concept=A secret prince");
			await SettleCommandsAsync();
			var toldPlayer = Notifications.CountFor(player.DbRef);
			var toldReviewer = Notifications.CountFor(reviewer.DbRef);
			await Assert.That(await As(wizard, $"+app/approve {player.Name}=Welcome, and have fun.")).Contains($"Approved {player.Name}.")
				.Because("the wizard role has the permission");
			await Assert.That(await HasRole(player, "approved")).IsTrue();
			await Assert.That(string.Join("\n", Notifications.For(player.DbRef).Skip(toldPlayer)))
				.Contains($"You are approved. {wizard.Name} said: Welcome, and have fun.");
			await Assert.That(string.Join("\n", Notifications.For(reviewer.DbRef).Skip(toldReviewer)))
				.Contains($"{wizard.Name} approved {player.Name}.");
			var key = await Key(player);
			await Assert.That(await Stored($"APP`{key}`BY")).IsEqualTo(await Objid(wizard));
			await Assert.That(long.Parse(await Stored($"APP`{key}`DECIDED"))).IsGreaterThan(0);
			await Assert.That(await As(reviewer, $"+approve {player.Name}")).Contains($"{player.Name} was already approved by {wizard.Name}");
			await Assert.That(await As(reviewer, "+apps/decided")).Contains(player.Name).And.Contains(wizard.Name);
			await Assert.That(await As(reviewer, $"+app {player.Name}")).Contains("Welcome, and have fun.")
				.And.Contains("has not submitted an application").And.DoesNotContain("secret prince");
			var page = await Http("GET", $"/chargen/schema?at={key}", "", reviewer);
			await Assert.That(page.GetRawText()).Contains("Take approval back").And.DoesNotContain("secret prince");
			await Assert.That((await Http("GET", "/chargen/data?at=" + key, "", reviewer)).GetRawText()).DoesNotContain("secret prince");

			toldPlayer = Notifications.CountFor(player.DbRef);
			await Assert.That(await As(reviewer, $"+app/unapprove {player.Name}=Tell us about the river, please."))
				.Contains($"{player.Name} is not approved any more.");
			await Assert.That(await HasRole(player, "approved")).IsFalse();
			await Assert.That(string.Join("\n", Notifications.For(player.DbRef).Skip(toldPlayer)))
				.Contains($"{reviewer.Name} took your approval back. They said: Tell us about the river, please.");
			await Assert.That(await God($"think [get(#{player.DbRef.Number}/CHARGEN_HOOK)]"))
				.IsEqualTo($"{await Objid(reviewer)} said Tell us about the river, please.");
			await Assert.That(await As(player, "+app")).Contains("Not approved").And.Contains("Tell us about the river, please.");

			// They fill in the application, and +approve decides it.
			await ApplyAsync(player);
			await Assert.That(await As(reviewer, $"+approve {player.Name}")).Contains($"Approved {player.Name}.");
			await Assert.That(await As(reviewer, "+apps")).Contains("No applications are waiting.");

			// A role given by hand counts, and so does taking it away.
			await As(reviewer, $"+unapprove {player.Name}");
			await God($"@role/assign #{player.DbRef.Number}=approved");
			await Assert.That(await As(reviewer, $"+approve {player.Name}")).Contains($"{player.Name} is already approved.");
			await Assert.That(await As(reviewer, $"+unapprove {player.Name}")).Contains($"{player.Name} is not approved any more.");
			await Assert.That(await HasRole(player, "approved")).IsFalse();

			// The game refuses to change a wizard's roles for the Chargen object, and nothing is recorded.
			var refused = await As(reviewer, $"+approve {wizard.Name}");
			await Assert.That(refused).Contains("The game refused to give").And.DoesNotContain($"Approved {wizard.Name}.");
			await Assert.That(await Stored($"APP`{await Key(wizard)}")).IsEmpty();
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task CharactersWhoAlreadyHoldTheApprovedRoleAreRecorded()
	{
		try
		{
			var before = await Player("CgHeldB");
			await God($"@role/assign #{before.DbRef.Number}=approved");
			await InstallAsync("chargen");
			await SettleCommandsAsync();
			await Assert.That(await Stored($"APP`{await Key(before)}`STATE")).IsEqualTo("approved")
				.Because("installing records who is approved");
			await Assert.That(await Stored($"APP`{await Key(before)}`DECIDED")).IsEmpty();

			var reviewer = await Player("CgHeldR", "application-reviewer");
			var after = await Player("CgHeldA");
			await God($"@role/assign #{after.DbRef.Number}=approved");
			await Assert.That((await Http("GET", "/chargen/data?at=decided", "", reviewer)).GetRawText())
				.Contains(before.Name).And.Contains(after.Name);
			await Assert.That(await As(reviewer, $"+app {before.Name}")).Contains("Approved");
			await Assert.That(await As(reviewer, $"+approve {before.Name}")).Contains($"{before.Name} is already approved.");

			// The character's own page says so too, and a role given back by hand is not credited to the last reviewer.
			var own = await Player("CgHeldO");
			await As(reviewer, $"+approve {own.Name}");
			await As(reviewer, $"+unapprove {own.Name}");
			await God($"@role/assign #{own.DbRef.Number}=approved");
			await As(own, "+app");
			await Assert.That(await Stored($"APP`{await Key(own)}`STATE")).IsEqualTo("approved");
			await Assert.That(await Stored($"APP`{await Key(own)}`BY")).IsEmpty();

			// They can be unapproved and retired like anyone else.
			await Assert.That(await As(reviewer, $"+unapprove {before.Name}")).Contains($"{before.Name} is not approved any more.");
			await Assert.That(await HasRole(before, "approved")).IsFalse();
			await As(reviewer, $"+app/retire {after.Name}");
			await Assert.That(await Stored($"APP`{await Key(after)}`STATE")).IsEqualTo("retired");

			// Another approved role brings its own holders.
			var role = $"cgheld{Guid.NewGuid():N}"[..14];
			await God($"@role/create {role}=Staff");
			var other = await Player("CgHeldC", role);
			await God($"+config chargen/approved-role={role}");
			await SettleCommandsAsync();
			await Assert.That(await Stored($"APP`{await Key(other)}`STATE")).IsEqualTo("approved");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AnAccountHasNoMoreApprovedCharactersThanItsCap()
	{
		try
		{
			await InstallAsync("chargen");
			var reviewer = await Player("CgAccR", "application-reviewer");
			var first = await Player("CgAccA");
			var second = await Player("CgAccB");
			var alone = await Player("CgAccC");
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var name = TestIsolationHelpers.GenerateUniqueName("CgAcc");
			var account = (await accounts.CreateAccountAsync(name, $"{name}@example.com", "password-123")).Expect<SharpAccount>();
			foreach (var character in new[] { first, second })
			{
				await accounts.LinkCharacterAsync(account.Id!, character.DbRef);
			}

			await As(reviewer, $"+approve {first.Name}");
			await God("+config chargen/account-cap=1");
			await SettleCommandsAsync();
			await Assert.That(await As(reviewer, $"+app/approve {second.Name}"))
				.Contains($"{second.Name}'s account already has 1 other approved character, and this game allows 1 per account.")
				.And.DoesNotContain(first.Name).Because("a reviewer is not told which characters share an account");
			await Assert.That(await HasRole(second, "approved")).IsFalse();
			var portal = await Http("POST", "/chargen/act", $$"""{"op":"admit","character":"{{second.Name}}"}""", reviewer);
			await Assert.That(portal.ToString()).Contains("this game allows 1 per account");

			await As(second, "+app/set concept=A ferry pilot");
			await Assert.That(await As(second, "+app/submit")).Contains("Your account already has 1 other approved character");
			await Assert.That(await As(second, "+app")).Contains("Your account already has 1");
			await Assert.That(await As(reviewer, $"+approve {alone.Name}")).Contains($"Approved {alone.Name}.")
				.Because("a character on no account is not counted");

			await As(reviewer, $"+unapprove {first.Name}");
			await Assert.That(await As(reviewer, $"+approve {second.Name}")).Contains($"Approved {second.Name}.");
			await Assert.That(await As(reviewer, $"+approve {first.Name}")).Contains("this game allows 1 per account");
			await God("+config chargen/account-cap=0");
			await SettleCommandsAsync();
			await Assert.That(await As(reviewer, $"+approve {first.Name}")).Contains($"Approved {first.Name}.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ARefusedApprovalSaysWhy()
	{
		try
		{
			await InstallAsync("chargen");
			var chargen = await Chargen();
			var reviewer = await Player("CgWhyR", "application-reviewer");
			var wizard = await Player("CgWhyW", "wizard");
			var player = await Player("CgWhyP");

			await Assert.That(await As(player, $"+app/approve {reviewer.Name}")).Contains("You need the softcode.chargen.review permission.");
			var ranks = $"{wizard.Name}'s highest role is not below the Chargen object's. Someone who ranks above {wizard.Name} has to do it.";
			await Assert.That(await As(reviewer, $"+app/approve {wizard.Name}"))
				.Contains($"The game refused to give {wizard.Name} the approved role, so they are not approved.").And.Contains(ranks);
			var portal = await Http("POST", "/chargen/act", $$"""{"op":"admit","character":"{{wizard.Name}}"}""", reviewer);
			await Assert.That(portal.GetProperty("errors").GetProperty("_global").GetString()).Contains(ranks);

			await God($"@permission/deny {chargen}=roles.admin");
			await Assert.That(await As(reviewer, $"+app/approve {player.Name}"))
				.Contains("The Chargen object needs the roles.admin permission to change roles.");
			await Assert.That(await HasRole(player, "approved")).IsFalse();
			await Assert.That(await Stored($"APP`{await Key(player)}")).IsEmpty().Because("nothing is recorded");
			await God($"@permission/clear {chargen}=roles.admin");

			await God("+config chargen/approved-role=wizard");
			await Assert.That(await As(reviewer, $"+app/approve {player.Name}")).Contains("The wizard role is not below the Chargen object's highest role.");
			await God("+config chargen/approved-role=approved");

			// Taking back a role the character's account holds.
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var name = TestIsolationHelpers.GenerateUniqueName("CgWhy");
			var account = (await accounts.CreateAccountAsync(name, $"{name}@example.com", "password-123")).Expect<SharpAccount>();
			await accounts.LinkCharacterAsync(account.Id!, player.DbRef);
			await God($"@role/assign/account *{player.Name}=approved");
			var held = await As(reviewer, $"+app/unapprove {player.Name}");
			await Assert.That(held).Contains("so they are still approved. Their account holds it")
				.And.Contains($"@role/unassign/account *{player.Name}=approved takes it from the account.");
			await God($"@role/unassign/account *{player.Name}=approved");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AWaitlistedCharacterTheGameRefusesStaysOnTheWaitlist()
	{
		try
		{
			await InstallAsync("chargen");
			var role = $"cgwref{Guid.NewGuid():N}"[..14];
			await God($"@role/create {role}=Staff");
			await God($"+config chargen/approved-role={role}");
			await God("+config chargen/cap=1");
			var reviewer = await Player("CgWRefR", "application-reviewer");
			var first = await Player("CgWRefA");
			var second = await Player("CgWRefB");
			await As(reviewer, $"+approve {first.Name}");
			await As(reviewer, $"+approve {second.Name}");
			await God($"@role/assign #{second.DbRef.Number}=wizard");

			await SettleCommandsAsync();
			var told = Notifications.CountFor(reviewer.DbRef);
			await God("+config chargen/cap=2");
			await SettleCommandsAsync();
			await Assert.That(string.Join("\n", Notifications.For(reviewer.DbRef).Skip(told)))
				.Contains($"A place is open for {second.Name}.").And.Contains($"{second.Name}'s highest role is not below the Chargen object's.");
			await Assert.That(await HasRole(second, role)).IsFalse();
			await Assert.That(await As(reviewer, "+apps/waitlist")).Contains(second.Name);

			await God($"@role/unassign #{second.DbRef.Number}=wizard");
			await God("+config chargen/cap=3");
			await Assert.That(await HasRole(second, role)).IsTrue();
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ADirectApprovalKeepsToTheCap()
	{
		try
		{
			await InstallAsync("chargen");
			var role = $"cgdcap{Guid.NewGuid():N}"[..14];
			await God($"@role/create {role}=Staff");
			await God($"+config chargen/approved-role={role}");
			await God("+config chargen/cap=1");
			var reviewer = await Player("CgDCapR", "application-reviewer");
			var first = await Player("CgDCapA");
			var second = await Player("CgDCapB");
			var third = await Player("CgDCapC");

			await As(reviewer, $"+approve {first.Name}");
			await Assert.That(await As(reviewer, $"+approve {second.Name}")).Contains("Every place is taken").And.Contains("Number 1 on the waitlist.");
			await As(reviewer, $"+approve {third.Name}");
			await Assert.That(await HasRole(second, role)).IsFalse();
			await Assert.That(await As(reviewer, $"+approve {second.Name}")).Contains($"{second.Name} is approved and waits for a place.");

			await Assert.That(await As(reviewer, $"+unapprove {first.Name}")).Contains($"{second.Name} gets the place from the waitlist.");
			await Assert.That(await HasRole(first, role)).IsFalse();
			await Assert.That(await HasRole(second, role)).IsTrue();

			await Assert.That(await As(reviewer, $"+unapprove {third.Name}")).Contains($"{third.Name} is not approved any more.")
				.And.DoesNotContain("from the waitlist");
			await Assert.That(await As(reviewer, "+apps/waitlist")).Contains("Nobody is on the waitlist.");
			await Assert.That(await As(reviewer, $"+app/retire {second.Name}")).Contains($"Retired {second.Name}.")
				.Because("a character approved without an application can be retired too");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ReviewersApproveACharacterByNameInThePortal()
	{
		try
		{
			await InstallAsync("chargen");
			var reviewer = await Player("CgPortR", "application-reviewer");
			var player = await Player("CgPortP");
			var key = await Key(player);

			await Assert.That((await Http("GET", "/chargen/nav", "", reviewer)).GetRawText()).Contains("/apps/chargen/approve");
			await Assert.That((await Http("GET", "/chargen/nav", "", player)).GetRawText()).DoesNotContain("/apps/chargen/approve");
			await Assert.That((await Http("GET", "/chargen/schema?at=approve", "", player)).GetRawText())
				.Contains("Only application reviewers can approve characters.");
			await Assert.That((await Http("GET", "/chargen/schema?at=approve", "", reviewer)).GetRawText()).Contains("Approve a character");

			var denied = await Http("POST", "/chargen/act", $$"""{"op":"admit","character":"{{reviewer.Name}}"}""", player);
			await Assert.That(denied.GetProperty("ok").GetBoolean()).IsFalse();
			var missing = await Http("POST", "/chargen/act", """{"op":"admit","character":"Nobody_At_All"}""", reviewer);
			await Assert.That(missing.GetProperty("errors").GetProperty("character").GetString()).IsEqualTo("There is no player called 'Nobody_At_All'.");

			var approved = await Http("POST", "/chargen/act", $$"""{"op":"admit","character":"{{player.Name}}","message":"Hello, you."}""", reviewer);
			await Assert.That(approved.GetProperty("message").GetString()).IsEqualTo($"Approved {player.Name}.");
			await Assert.That(await HasRole(player, "approved")).IsTrue();

			var taken = await Http("POST", "/chargen/act", $$"""{"op":"unapprove","key":"{{key}}","message":"Not yet."}""", reviewer);
			await Assert.That(taken.GetProperty("ok").GetBoolean()).IsTrue();
			await Assert.That(taken.GetRawText()).Contains("Not yet.").And.Contains("Approval taken back");
			await Assert.That(await HasRole(player, "approved")).IsFalse();

			var again = await Http("POST", "/chargen/act", $$"""{"op":"admit","key":"{{key}}"}""", reviewer);
			await Assert.That(again.GetProperty("ok").GetBoolean()).IsTrue();
			await Assert.That(await HasRole(player, "approved")).IsTrue();
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task TheFormIsTheGamesToChange()
	{
		try
		{
			await InstallAsync("chargen");
			var player = await Player("CgForm");
			await Assert.That(await As(player, "+apps/section skills=Skills")).Contains("Only staff who change the game's configuration");

			await God("+apps/section skills=Skills");
			await God("+apps/field trade=skills/Trade");
			await God("+apps/field/type trade=choice");
			await God("+apps/field/choices trade=Smith | Sailor");
			await God("+apps/field/required trade=yes");
			await Assert.That(await Stored("FIELD`TRADE`CHOICES")).IsEqualTo("Smith|Sailor");
			await Assert.That(await Stored("FIELD`TRADE`SECTION")).IsEqualTo("SKILLS");

			var fields = await As(player, "+apps/fields");
			await Assert.That(fields).Contains("Skills").And.Contains("Trade").And.Contains("Smith / Sailor");
			await Assert.That(await As(player, "+app/set trade=farmer")).Contains("Trade is one of: Smith, Sailor.");
			await As(player, "+app/set concept=A smith");
			await As(player, "+app/set archetype=fighter");
			await As(player, "+app/set background=Grew up at the forge.");
			await Assert.That(await As(player, "+app/submit")).Contains("Fill in trade first.");
			await God("+apps/field/attribute trade=skill:trade");
			await Assert.That(await Stored("FIELD`TRADE`ATTRIBUTE")).IsEqualTo(string.Empty).Because("an attribute name has no colon");
			await God("+apps/field/attribute trade=skill`trade");
			await Assert.That(await Stored("FIELD`TRADE`ATTRIBUTE")).IsEqualTo("SKILL`TRADE");
			await As(player, "+app/set trade=smith");
			await Assert.That(await God($"think [get(#{player.DbRef.Number}/SKILL`TRADE)]")).IsEqualTo("Smith");

			await God("+apps/section/remove skills");
			await Assert.That(await Stored("SECTION`SKILLS")).IsEqualTo("Skills").Because("a section with fields is not removed");
			await God("+apps/field/remove trade");
			await God("+apps/section/remove skills");
			await Assert.That(await Stored("SECTION`SKILLS")).IsEqualTo(string.Empty);
			await Assert.That(await As(player, "+app/submit")).Contains("Submitted.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AFieldWithAnAttributePatternComesInChapters()
	{
		try
		{
			await InstallAsync("chargen");
			var player = await Player("CgChap");
			var reviewer = await Player("CgChapR", "application-reviewer");
			var admin = await Player("CgChapA");
			await God($"@permission/allow #{admin.DbRef.Number}=config.admin");

			await God("+apps/field/attribute hooks=*HOOK");
			await God("+apps/field/attribute hooks=HOOK*S*");
			await Assert.That(await Stored("FIELD`HOOKS`ATTRIBUTE")).IsEqualTo(string.Empty)
				.Because("a pattern has one *, and not first");
			await God("+apps/field/attribute background=bg*");
			await God("+apps/field/chapters background=2");
			await Assert.That(await Stored("FIELD`BACKGROUND`ATTRIBUTE")).IsEqualTo("BG*");

			await God($"&BG2 #{player.DbRef.Number}=Then the war came.");
			await As(player, "+app/set concept=A ferry pilot");
			await As(player, "+app/set archetype=rogue");
			await Assert.That(await As(player, "+app/set background=Born on the barges.")).Contains("Background chapter 1 saved.")
				.Because("a field in chapters named alone is its chapter 1");
			await Assert.That(await God($"think [get(#{player.DbRef.Number}/BG1)]")).IsEqualTo("Born on the barges.");
			await Assert.That(await As(player, "+app/set background/3=More.")).Contains("Background has room for 2 chapters.");
			await Assert.That(await As(player, "+app/set concept/2=More.")).Contains("Concept has no chapters.");
			await Assert.That(await As(player, "+app/set background/two words=More.")).Contains("A chapter is one word");

			var own = await As(player, "+app");
			await Assert.That(own).Contains("Chapter 1").And.Contains("Born on the barges.").And.Contains("Chapter 2")
				.And.Contains("Then the war came.").Because("an attribute the pattern matches is a chapter, whoever set it");
			await Assert.That(await As(player, "+app/submit")).Contains("Submitted.");
			await Assert.That(await God($"think [get(#{player.DbRef.Number}/CHARGEN`ROUND`1`BACKGROUND`2)]")).IsEqualTo("Then the war came.")
				.Because("a round keeps each chapter");

			await As(reviewer, $"+app/return {player.Name}=Less war.");
			await Assert.That(await As(player, "+app/set background/2=Peace, for a while.")).Contains("Background chapter 2 saved.");
			await As(player, "+app/submit");
			var diff = await As(reviewer, $"+app/diff {player.Name}");
			await Assert.That(diff).Contains("Background chapter 2").And.Contains("Then the war came.").And.Contains("Peace, for a while.")
				.And.DoesNotContain("Born on the barges.").Because("a field in chapters shows only the chapters that changed");

			await Assert.That(await As(player, "+apps/fields")).Contains("BG* · 2 chapters");
			var shown = await As(player, "+apps/field background");
			await Assert.That(shown).Contains("Field: Background").And.Contains("in each chapter").And.Contains("up to 2")
				.And.Contains("BG*").And.Contains("CHARGEN`ROUND`<n>`BACKGROUND`<chapter>").And.DoesNotContain("FIELD`BACKGROUND`TYPE")
				.Because("only staff who change the form see the store's attributes");
			var staffView = await As(admin, "+apps/field background");
			await Assert.That(staffView).Contains("FIELD`BACKGROUND`ATTRIBUTE").And.Contains("FIELD`BACKGROUND`CHAPTERS");
			await Assert.That(await As(admin, "+apps/field nosuch")).Contains("There is no field 'nosuch'.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ThePortalShowsABoxForEachChapter()
	{
		try
		{
			await InstallAsync("chargen");
			var applicant = await Player("CgWebChap");

			var empty = (await Http("GET", "/chargen/schema?at=", "", applicant)).ToString();
			await Assert.That(empty).Contains("field_background.1").And.DoesNotContain("field_background.2");

			var saved = await Http("POST", "/chargen/act",
				"""{"op":"save","field_concept":"A pilot","field_archetype":"Rogue","field_background.1":"Born on the barges."}""", applicant);
			await Assert.That(saved.GetProperty("ok").GetBoolean()).IsTrue().Because(saved.ToString());
			await Assert.That(saved.GetProperty("fields").GetProperty("field_background.1").GetString()).IsEqualTo("Born on the barges.");
			await Assert.That(saved.GetProperty("fields").GetProperty("field_background.2").GetString()).IsEqualTo(string.Empty)
				.Because("the next chapter gets an empty box");
			await Assert.That(await God($"think [get(#{applicant.DbRef.Number}/BG1)]")).IsEqualTo("Born on the barges.");

			// A long field holds as much as an attribute does.
			var limit = int.Parse(await God("think config(max_attribute_value_length)"));
			var tooLong = await Http("POST", "/chargen/act",
				$$"""{"op":"save","field_background.1":"Born on the barges.","field_background.2":"{{new string('x', limit + 1)}}"}""", applicant);
			await Assert.That(tooLong.GetProperty("errors").GetProperty("field_background.2").GetString()).IsEqualTo($"Keep background to {limit} characters.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ThePortalRoutesFillCommentReturnAndApprove()
	{
		try
		{
			await InstallAsync("chargen");
			await InstallAsync("chargen-app");
			var applicant = await Player("CgWeb");
			var reviewer = await Player("CgWebR", "application-reviewer");
			var key = await Key(applicant);
			var app = (await WebAppFactoryArg.Services.GetRequiredService<IApplicationRegistryService>().GetApplicationAsync("chargen"))
				.Expect<SharpMUSH.Library.Models.Portal.Applications.RegisteredApplication>();
			await Assert.That(app.SchemaUrl).IsEqualTo("http/chargen/schema?at={path}");
			await Assert.That(app.NavUrl).IsEqualTo("http/chargen/nav");

			var anonymous = await Http("GET", "/chargen/schema?at=", "", null);
			await Assert.That(anonymous.ToString()).Contains("Sign in with a character to apply.");

			var form = await Http("GET", "/chargen/schema?at=", "", applicant);
			await Assert.That(form.GetProperty("kind").GetString()).IsEqualTo("form");
			await Assert.That(form.GetProperty("actions").TryGetProperty("submit", out _)).IsTrue()
				.Because("the portal's own Submit button checks the required fields first");

			var saved = await Http("POST", "/chargen/act",
				"""{"op":"save","field_concept":"A pilot, {who} never misses a tide","field_archetype":"rogue","field_background.1":""}""", applicant);
			await Assert.That(saved.GetProperty("ok").GetBoolean()).IsTrue().Because(saved.ToString());
			await Assert.That(saved.GetProperty("fields").GetProperty("field_concept").GetString()).IsEqualTo("A pilot, {who} never misses a tide")
				.Because("a value reaches the character whole, commas and braces too");
			await Assert.That(saved.GetProperty("fields").GetProperty("field_archetype").GetString()).IsEqualTo("Rogue");
			await Assert.That((await Http("GET", $"/chargen/schema?at={key}", "", reviewer)).ToString())
				.Contains("There is no such application.").Because("staff see an application only once it has been submitted");
			var tooLong = await Http("POST", "/chargen/act", $$"""{"op":"save","field_concept":"{{new string('x', 121)}}"}""", applicant);
			await Assert.That(tooLong.GetProperty("errors").GetProperty("field_concept").GetString()).IsEqualTo("Keep concept to 120 characters.");
			var missing = await Http("POST", "/chargen/act",
				"""{"op":"submit","field_concept":"A pilot","field_archetype":"Rogue","field_background.1":""}""", applicant);
			await Assert.That(missing.GetProperty("errors").GetProperty("field_background.1").GetString()).IsEqualTo("Fill this in before you submit.");
			var submitted = await Http("POST", "/chargen/act",
				"""{"field_concept":"A pilot","field_archetype":"Rogue","field_background.1":"Born on the barges."}""", applicant);
			await Assert.That(submitted.GetProperty("message").GetString()).StartsWith("Submitted. Number 1 of 1 in the queue.")
				.Because("the portal's own Submit button posts no op");

			var publicQueue = await Http("GET", "/chargen/data?at=queue", "", applicant);
			await Assert.That(Datum(publicQueue, "Waiting").GetString()).IsEqualTo("1 application");
			await Assert.That((await Http("GET", $"/chargen/schema?at={key}", "", await Player("CgWebX"))).ToString())
				.Contains("Only application reviewers can read other applications.");
			var reviewed = await Http("GET", $"/chargen/schema?at={key}", "", reviewer);
			await Assert.That(reviewed.GetProperty("title").GetString()).IsEqualTo($"Application: {applicant.Name}")
				.Because("a reviewer opens a submitted application from the queue");
			var queue = await Http("GET", "/chargen/data?at=queue", "", reviewer);
			await Assert.That(Datum(queue, "rows")[0].GetProperty("name").GetString()).IsEqualTo(applicant.Name);
			await Assert.That(Datum(queue, "rows")[0].GetProperty("key").GetString()).IsEqualTo(key);

			var hijack = await Http("POST", "/chargen/act",
				$$"""{"op":"save","key":"{{key}}","field_concept":"Not theirs"}""", reviewer);
			await Assert.That(hijack.ToString()).Contains("Only the applicant can do that.");
			var withdrawn = await Http("POST", "/chargen/act", $$"""{"op":"withdraw","key":"{{key}}"}""", reviewer);
			await Assert.That(withdrawn.ToString()).Contains("Only the applicant can do that.");

			var note = await Http("POST", "/chargen/act",
				$$"""{"op":"comment","key":"{{key}}","comment_history":"Which river?","comment_all":"Thin.","private_all":true}""", reviewer);
			await Assert.That(note.GetProperty("message").GetString()).IsEqualTo("Comment added.");
			var seen = await Http("GET", "/chargen/data?at=", "", applicant);
			await Assert.That(Datum(seen, "comments_history")[0].GetProperty("body").GetString()).IsEqualTo("Which river?");
			await Assert.That(Datum(seen, "comments_all").GetArrayLength()).IsEqualTo(0).Because("a Staff only comment is for reviewers");
			await Assert.That(Datum(await Http("GET", $"/chargen/data?at={key}", "", reviewer), "comments_all")[0].GetProperty("tag").GetString())
				.IsEqualTo("Staff only");

			var noMessage = await Http("POST", "/chargen/act", $$"""{"op":"return","key":"{{key}}","message":""}""", reviewer);
			await Assert.That(noMessage.GetProperty("errors").GetProperty("message").GetString()).IsEqualTo("Say what to change.");
			var returned = await Http("POST", "/chargen/act", $$"""{"op":"return","key":"{{key}}","message":"Name the river."}""", reviewer);
			await Assert.That(returned.GetProperty("message").GetString()).IsEqualTo($"Returned to {applicant.Name} for changes.");

			await Http("POST", "/chargen/act",
				"""{"op":"submit","field_concept":"A pilot","field_archetype":"Rogue","field_background.1":"Born on the Sallow."}""", applicant);
			var diff = Datum(await Http("GET", $"/chargen/data?at={key}", "", reviewer), "diff_history");
			await Assert.That(diff[0].GetProperty("before").GetString()).IsEqualTo("Born on the barges.");
			await Assert.That(diff[0].GetProperty("after").GetString()).IsEqualTo("Born on the Sallow.");
			await Assert.That((await Http("GET", $"/chargen/schema?at={key}", "", reviewer)).GetProperty("title").GetString())
				.IsEqualTo($"Application: {applicant.Name}").Because("round 2 shows what changed and the comments");

			await Http("POST", "/chargen/act",
				"""{"op":"submit","field_concept":"A reviewer","field_archetype":"Scholar","field_background.1":"Reads."}""", reviewer);
			var self = await Http("POST", "/chargen/act", $$"""{"op":"approve","key":"{{await Key(reviewer)}}"}""", reviewer);
			await Assert.That(self.GetProperty("errors").GetProperty("_global").GetString()).IsEqualTo("Someone else decides your own application.");
			var refused = await Http("POST", "/chargen/act", $$"""{"op":"approve","key":"{{key}}"}""", applicant);
			await Assert.That(refused.GetProperty("errors").GetProperty("_global").GetString())
				.IsEqualTo("Only application reviewers can do that. You need the softcode.chargen.review permission.");

			var approved = await Http("POST", "/chargen/act", $$"""{"op":"approve","key":"{{key}}","message":"Welcome."}""", reviewer);
			await Assert.That(approved.GetProperty("message").GetString()).IsEqualTo($"Approved {applicant.Name}.");
			await Assert.That(await HasRole(applicant, "approved")).IsTrue();
			await Assert.That((await Http("GET", $"/chargen/schema?at={key}", "", reviewer)).GetProperty("title").GetString())
				.IsEqualTo($"Application: {applicant.Name}").Because("an approved application still opens");

			var applicantNav = (await Http("GET", "/chargen/nav", "", applicant)).GetProperty("groups");
			await Assert.That(applicantNav.GetArrayLength()).IsEqualTo(1);
			var reviewerNav = (await Http("GET", "/chargen/nav", "", reviewer)).GetProperty("groups");
			await Assert.That(reviewerNav[1].GetProperty("items")[0].GetProperty("count").GetInt32()).IsEqualTo(1)
				.Because("the reviewer's own application waits");
			await Assert.That((await Http("GET", "/chargen/nav", "", null)).GetProperty("groups").GetArrayLength()).IsEqualTo(0);
		}
		finally
		{
			await UninstallAsync();
		}
	}

	/// <summary>Installs chargen-config unless installing chargen already brought it, as a bridge.</summary>
	private async Task BridgeConfigAsync()
	{
		if (await God($"think [hasattr({await Chargen()},CONFIG`STORE)]") != "1")
		{
			await InstallAsync("chargen-config");
		}
	}

	[Test]
	public async Task StaffChangeTheSettingsInThePortal()
	{
		try
		{
			await InstallAsync("chargen");
			await InstallAsync("chargen-app");
			await BridgeConfigAsync();
			var player = await Player("CgSet");
			var admin = await Player("CgSetA");
			await God($"@permission/allow #{admin.DbRef.Number}=config.admin");

			await Assert.That((await Http("GET", "/chargen/schema?at=settings", "", player)).ToString())
				.Contains("Only staff who change the game's configuration can change these settings.");
			await Assert.That((await Http("GET", "/chargen/data?at=settings", "", player)).GetProperty("fields").EnumerateObject().Any()).IsFalse();
			var refused = await Http("POST", "/chargen/act", """{"op":"settings","cap":"5"}""", player);
			await Assert.That(refused.GetProperty("errors").GetProperty("_global").GetString())
				.IsEqualTo("Only staff who change the game's configuration can do that.");
			await Assert.That((await Http("GET", "/chargen/nav", "", player)).GetProperty("groups").GetArrayLength()).IsEqualTo(1);
			var adminNav = (await Http("GET", "/chargen/nav", "", admin)).GetProperty("groups");
			await Assert.That(adminNav[adminNav.GetArrayLength() - 1].GetProperty("items")[0].GetProperty("path").GetString())
				.IsEqualTo("/apps/chargen/settings");

			var page = await Http("GET", "/chargen/schema?at=settings", "", admin);
			var inputs = page.GetProperty("pages")[0].GetProperty("sections")[1].GetProperty("elements").EnumerateArray().ToList();
			var cap = inputs.Single(input => input.GetProperty("key").GetString() == "cap");
			await Assert.That(cap.GetProperty("type").GetString()).IsEqualTo("number");
			await Assert.That(cap.GetProperty("placeholder").GetString()).IsEqualTo("40");
			await Assert.That(cap.GetProperty("label").GetString()).IsEqualTo("Cap on characters");
			await Assert.That(inputs.Single(input => input.GetProperty("key").GetString() == "show-queue").GetProperty("type").GetString())
				.IsEqualTo("boolean");
			await God($"&DATA`CONFIG`CAP`PERMISSION {await Chargen()}=game.boot");
			var guarded = await Http("POST", "/chargen/act", """{"op":"settings","cap":7}""", admin);
			await Assert.That(guarded.GetProperty("errors").GetProperty("cap").GetString()).IsEqualTo("Changing this needs the game.boot permission.");
			await God($"&DATA`CONFIG`CAP`PERMISSION {await Chargen()}=");
			var data = await Http("GET", "/chargen/data?at=settings", "", admin);
			await Assert.That(Datum(data, "cap").GetInt32()).IsEqualTo(0);
			await Assert.That(Datum(data, "show-queue").GetBoolean()).IsTrue();
			await Assert.That(Datum(data, "approved-role").GetString()).IsEqualTo("approved");

			var wrong = await Http("POST", "/chargen/act", """{"op":"settings","cap":-1,"wait-sample":500,"approved-role":"two words"}""", admin);
			var errors = wrong.GetProperty("errors");
			await Assert.That(errors.GetProperty("cap").GetString()).IsNotEmpty();
			await Assert.That(errors.GetProperty("wait-sample").GetString()).IsNotEmpty();
			await Assert.That(errors.GetProperty("approved-role").GetString()).Contains("There is no role 'two words'.");
			await Assert.That(await God($"think [get({await Chargen()}/DATA`CONFIG`CAP)]")).IsEqualTo("0")
				.Because("nothing is stored while any setting is wrong");

			var saved = await Http("POST", "/chargen/act",
				"""{"op":"settings","cap":3,"show-queue":false,"wait-sample":"","approved-role":"approved","mail-offline":true,"comment-length":2000}""", admin);
			await Assert.That(saved.GetProperty("message").GetString()).IsEqualTo("Saved.").Because(saved.ToString());
			await Assert.That(saved.GetProperty("fields").GetProperty("cap").GetInt32()).IsEqualTo(3);
			await Assert.That(saved.GetProperty("fields").GetProperty("show-queue").GetBoolean()).IsFalse();
			await Assert.That(saved.GetProperty("fields").GetProperty("wait-sample").GetInt32()).IsEqualTo(20)
				.Because("an empty box goes back to the default");
			await Assert.That(await God($"think [get({await Chargen()}/DATA`CONFIG`SHOW-QUEUE)]")).IsEqualTo("0");
			await Assert.That(await God($"think [get({await Chargen()}/DATA`CONFIG`COMMENT-LENGTH)]")).IsEqualTo("2000");
			var again = await Http("POST", "/chargen/act",
				"""{"op":"settings","cap":3,"show-queue":false,"wait-sample":20,"approved-role":"approved","mail-offline":true,"comment-length":2000}""", admin);
			await Assert.That(again.GetProperty("message").GetString()).IsEqualTo("Nothing changed.");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task StaffChangeTheFormInThePortal()
	{
		try
		{
			await InstallAsync("chargen");
			await InstallAsync("chargen-app");
			var player = await Player("CgForm");
			var admin = await Player("CgFormA");
			await God($"@permission/allow #{admin.DbRef.Number}=config.admin");

			await Assert.That((await Http("GET", "/chargen/schema?at=form", "", player)).ToString())
				.Contains("Only staff who change the game's configuration can change the form.");
			var refused = await Http("POST", "/chargen/act", """{"op":"form","sections":[],"form_fields":[]}""", player);
			await Assert.That(refused.GetProperty("errors").GetProperty("_global").GetString())
				.IsEqualTo("Only staff who change the game's configuration can do that.");
			await Assert.That(await Stored("SECTION`CONCEPT")).IsEqualTo("Concept").Because("a refused save removes nothing");
			var empty = await Http("POST", "/chargen/act", """{"op":"form"}""", admin);
			await Assert.That(empty.GetProperty("errors").GetProperty("_global").GetString()).IsEqualTo("Send the sections and the fields: nothing was saved.");
			var none = await Http("POST", "/chargen/act", """{"op":"form","sections":[],"form_fields":[]}""", admin);
			await Assert.That(none.GetProperty("errors").GetProperty("sections").GetString()).IsEqualTo("Keep at least one section.");
			await Assert.That(await Stored("FIELD`CONCEPT")).IsEqualTo("Concept").Because("an empty post never empties the form");

			var page = await Http("GET", "/chargen/schema?at=form", "", admin);
			var sections = page.GetProperty("pages")[0].GetProperty("sections");
			var fieldRows = sections[2].GetProperty("elements")[0];
			await Assert.That(fieldRows.GetProperty("type").GetString()).IsEqualTo("rows");
			var sectionChoices = fieldRows.GetProperty("item_fields")[2].GetProperty("options").EnumerateArray()
				.Select(option => option.GetProperty("value").GetString() ?? string.Empty).ToList();
			await Assert.That(sectionChoices).IsEquivalentTo(["concept", "history", "personality"]);

			var data = await Http("GET", "/chargen/data?at=form", "", admin);
			var rows = Datum(data, "form_fields");
			var concept = rows.EnumerateArray().Single(row => row.GetProperty("key").GetString() == "concept");
			await Assert.That(concept.GetProperty("section").GetString()).IsEqualTo("concept");
			await Assert.That(concept.GetProperty("required").GetBoolean()).IsTrue();
			await Assert.That(concept.GetProperty("max").GetInt32()).IsEqualTo(120);
			await Assert.That(Datum(data, "sections")[0].GetProperty("title").GetString()).IsEqualTo("Concept");

			var wrong = await Http("POST", "/chargen/act",
				"""{"op":"form","sections":[{"key":"concept","title":"Concept"},{"key":"concept","title":"Again"}],"form_fields":[{"key":"concept","label":"","section":"concept","type":"text"},{"key":"bad key","label":"X","section":"concept"},{"key":"origin","label":"Origin","section":"nowhere"}]}""", admin);
			await Assert.That(wrong.GetProperty("errors").GetProperty("sections").GetString()).Contains("Row 2: Two sections are called concept.");
			var fieldProblems = wrong.GetProperty("errors").GetProperty("form_fields").GetString();
			await Assert.That(fieldProblems).Contains("Row 1: A label is 1 to 60 characters.").And.Contains("Row 2: A key is one word")
				.And.Contains("Row 3: Choose one of the sections.");
			await Assert.That(await Stored("SECTION`HISTORY")).IsEqualTo("History").Because("nothing changes while a row is wrong");

			var saved = await Http("POST", "/chargen/act",
				"""{"op":"form","sections":[{"key":"history","title":"Past"},{"key":"concept","title":"Concept"},{"key":"origins","title":"Origins"}],"form_fields":[{"key":"background","label":"Background","section":"history","type":"long","required":true,"max":null,"attribute":"BG*","chapters":3},{"key":"concept","label":"Concept","section":"concept","type":"text","required":false,"max":80,"help":"In a line."},{"key":"archetype","label":"Archetype","section":"concept","type":"choice","required":true,"choices":"Fighter | Sailor"},{"key":"motto","label":"Motto","section":"history","type":"text","choices":"ignored"}]}""", admin);
			await Assert.That(saved.GetProperty("message").GetString()).IsEqualTo("Saved the form.").Because(saved.ToString());
			await Assert.That(await Stored("SECTION`HISTORY")).IsEqualTo("Past");
			await Assert.That(await Stored("SECTION`HISTORY`ORDER")).IsEqualTo("1");
			await Assert.That(await Stored("SECTION`ORIGINS`ORDER")).IsEqualTo("3");
			await Assert.That(await Stored("SECTION`PERSONALITY")).IsEqualTo(string.Empty).Because("a section left out is removed");
			await Assert.That(await Stored("FIELD`CONCEPT`REQUIRED")).IsEqualTo("0");
			await Assert.That(await Stored("FIELD`CONCEPT`MAX")).IsEqualTo("80");
			await Assert.That(await Stored("FIELD`ARCHETYPE`ORDER")).IsEqualTo("2").Because("the order is the place in the section");
			await Assert.That(await Stored("FIELD`ARCHETYPE`CHOICES")).IsEqualTo("Fighter|Sailor");
			await Assert.That(await Stored("FIELD`MOTTO`CHOICES")).IsEqualTo(string.Empty).Because("only a choice keeps choices");
			await Assert.That(await Stored("FIELD`MOTTO`ORDER")).IsEqualTo("2");
			await Assert.That(await Stored("FIELD`BACKGROUND`ATTRIBUTE")).IsEqualTo("BG*");
			await Assert.That(await Stored("FIELD`BACKGROUND`MAX")).IsEqualTo(string.Empty).Because("an empty option is the default");
			await Assert.That(await As(admin, "+apps/fields")).Contains("Motto").And.Contains("Past")
				.And.DoesNotContain("Personality").Because("+apps/fields reads the same form");
			await Assert.That(saved.GetProperty("fields").GetProperty("form_fields").GetArrayLength()).IsEqualTo(4);
		}
		finally
		{
			await UninstallAsync();
		}
	}

	/// <summary>
	/// Entry <paramref name="entry"/> on job <paramref name="job"/>, by default the newest reply or note (the log lines
	/// are entries too), read from the job store as God.
	/// </summary>
	private async Task<string> LastEntry(string jobs, string job, int? entry = null) =>
		await God($"think [setq(0,u({jobs}/FUN`JOB`FIND,{job}))][get(%q0/JOB`ENTRY`{entry?.ToString() ?? "[last(squish(iter(lnum(1,get(%q0/JOB`ENTRIES)),if(match(reply note,get(%q0/JOB`ENTRY`%i0`KIND)),%i0))))]"}`TEXT)]");

	/// <summary>What <paramref name="listener"/> is told while <paramref name="action"/> runs.</summary>
	private async Task<string> ToldAsync(TestIsolationHelpers.TestPlayer listener, Func<Task> action)
	{
		await SettleCommandsAsync();
		var told = Notifications.CountFor(listener.DbRef);
		await action();
		await SettleCommandsAsync();
		return string.Join("\n", Notifications.For(listener.DbRef).Skip(told));
	}

	[Test]
	public async Task AJobFollowsEachApplication()
	{
		try
		{
			await InstallAsync("chargen");
			await InstallAsync("jobs");
			await InstallAsync("chargen-jobs");
			var jobs = (await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("jobs"))
				.First(o => o.Ref == "jobs").Objid;
			var applicant = await Player("CgJobApp");
			var reviewer = await Player("CgJobRev", "application-reviewer");

			await ApplyAsync(applicant);
			var job = await God("think [first(jobs(Applications,all))]");
			await Assert.That(job).IsNotEmpty().Because("the first submission files a job");
			await Assert.That(await God($"think [job({job},title)]|[job({job},filer)]|[job({job},state)]"))
				.IsEqualTo($"Application: {applicant.Name}|{await Objid(applicant)}|new")
				.Because("the job is filed in the applicant's name");
			await Assert.That(await LastEntry(jobs, job, 1)).Contains($"/apps/chargen/{await Key(applicant)}");

			await Assert.That(await As(applicant, "+app/withdraw")).DoesNotContain("your job")
				.Because("chargen tells the applicant itself, so the job's entries reach only staff");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo($"{applicant.Name} took the application back to change it.");
			await Assert.That(await God($"think [job({job},state)]")).IsEqualTo("player");

			await Assert.That(await As(applicant, "+app/submit")).Contains("Submitted.");
			await Assert.That(await God($"think [words(jobs(Applications,all))] [job({job},state)]")).IsEqualTo("1 staff")
				.Because("submitting again writes on the same job, and hands it back to staff");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo("Submitted again, round 2. `+app/diff " + applicant.Name + "` shows what changed.");

			await SettleCommandsAsync();
			var told = Notifications.CountFor(applicant.DbRef);
			await As(reviewer, $"+app/return {applicant.Name}=Name the river, please.");
			await Assert.That(string.Join("\n", Notifications.For(applicant.DbRef).Skip(told))).Contains("asked for changes").And.DoesNotContain("your job");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo($"{reviewer.Name} asked for changes: Name the river, please.");
			await Assert.That(await God($"think [job({job},state)]")).IsEqualTo("player");

			await As(applicant, "+app/submit");
			await Assert.That(await As(reviewer, $"+app/approve {applicant.Name}=Welcome.")).Contains($"Approved {applicant.Name}.");
			await Assert.That(await God($"think [job({job},state)] [job({job},outcome)]")).IsEqualTo("closed approved")
				.Because("approving the application closes its job");

			await As(reviewer, $"+app/retire {applicant.Name}");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo($"{reviewer.Name} retired {applicant.Name}.");
			await Assert.That(await God($"think [job({job},state)]")).IsEqualTo("closed");

			await As(reviewer, $"+approve {applicant.Name}");
			await As(reviewer, $"+unapprove {applicant.Name}=Too soon.");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo($"{reviewer.Name} took the approval back. {reviewer.Name} said: Too soon.");

			// An applicant who also works the Applications bucket still hands the job to staff.
			await God($"@role/assign #{applicant.DbRef.Number}=job-admin-applications");
			await Assert.That(await As(applicant, "+app/submit")).Contains("Submitted.");
			await Assert.That(await God($"think [words(jobs(Applications,all))] [job({job},state)]")).IsEqualTo("1 staff")
				.Because("applying again opens the same job again");

			// With one place, taken by the applicant, a second approval waits for it. Places are counted by the
			// approved role, so it is one of this test's own: other tests' players hold "approved".
			var role = $"cgjob{Guid.NewGuid():N}"[..14];
			await God($"@role/create {role}=Staff");
			await God($"&DATA`CONFIG`APPROVED-ROLE {await Chargen()}={role}");
			await God($"&DATA`CONFIG`CAP {await Chargen()}=1");
			await As(reviewer, $"+app/approve {applicant.Name}");
			var second = await Player("CgJobTwo");
			await ApplyAsync(second);
			var secondJob = await God("think [first(jobs(Applications,all))]");
			await Assert.That(secondJob).IsNotEqualTo(job);
			await Assert.That(await As(reviewer, $"+app/approve {second.Name}")).Contains("Every place is taken");
			await Assert.That(await LastEntry(jobs, secondJob)).IsEqualTo($"{reviewer.Name} approved it. Every place is taken, so it waits for one.");
			await Assert.That(await God($"think [job({secondJob},state)]")).IsEqualTo("new")
				.Because("a waitlisted application leaves the applicant nothing to do, so the job stays with staff");

			await As(reviewer, $"+app/retire {applicant.Name}");
			await Assert.That(await God($"think [job({secondJob},state)] [job({secondJob},outcome)]")).IsEqualTo("closed approved");
			await Assert.That(await LastEntry(jobs, secondJob)).IsEqualTo("A place opened: the application is approved.");

			// The others who work the bucket are told who decided. A reviewer who doesn't work it writes through the
			// package's own object, and the job's turn moves the same way for both.
			await God($"&DATA`CONFIG`CAP {await Chargen()}=0");
			var worker = await Player("CgJobWork", "job-admin-applications");
			var outsideCase = await Player("CgJobOut");
			await ApplyAsync(outsideCase);
			var outsideJob = await God("think [first(jobs(Applications,all))]");
			await Assert.That(await ToldAsync(worker, () => As(reviewer, $"+app/approve {outsideCase.Name}")))
				.Contains($"Application Jobs approved job {outsideJob}");

			await God($"@role/assign #{reviewer.DbRef.Number}=job-admin-applications");
			var insideCase = await Player("CgJobIn");
			await ApplyAsync(insideCase);
			var insideJob = await God("think [first(jobs(Applications,all))]");
			await Assert.That(await ToldAsync(worker, () => As(reviewer, $"+app/return {insideCase.Name}=Name the river, please.")))
				.Contains($"{reviewer.Name} replied").And.DoesNotContain("Someone");
			await Assert.That(await God($"think [job({insideJob},state)]")).IsEqualTo("player");
			await As(insideCase, "+app/submit");
			await Assert.That(await ToldAsync(worker, () => As(reviewer, $"+app/approve {insideCase.Name}")))
				.Contains($"{reviewer.Name} approved job {insideJob}");
			await Assert.That(await LastEntry(jobs, insideJob)).IsEqualTo($"{reviewer.Name} approved it.");

			// A job staff closed themselves keeps its outcome, and the approval is a staff note on it.
			await Assert.That(await As(applicant, "+app/submit")).Contains("Submitted.");
			await God($"@trigger/inline/nobreak/args {jobs}/INC`API`CLOSE=job,{job},actor,#1,outcome,canceled,text,Closed by hand.");
			await As(reviewer, $"+app/approve {applicant.Name}");
			await Assert.That(await God($"think [job({job},state)] [job({job},outcome)]")).IsEqualTo("closed canceled");
			await Assert.That(await LastEntry(jobs, job)).IsEqualTo($"{reviewer.Name} approved it.");
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("chargen-jobs");
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("jobs");
			await UninstallAsync();
		}
	}
}
