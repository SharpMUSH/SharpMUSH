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
/// The bundled groups package, and groups-bboards with it, installed from the catalogue and driven with typed commands:
/// joining and leaving, ranks and permissions, subgroups, channels and boards, and members made with <c>@role</c>. Each test
/// removes what it installed. Not in parallel: <c>+group</c> is global.
/// </summary>
[NotInParallel]
public class GroupsIntegrationTests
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
		if (role is not null) await God($"@role/assign #{player.DbRef.Number}={role}");
		return player;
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
		await SettleCommandsAsync();
	}

	private async Task UninstallAsync(params string[] packages)
	{
		foreach (var package in packages) await WebAppFactoryArg.Services.UninstallWithBridgesAsync(package);
	}

	private async Task<bool> Holds(TestIsolationHelpers.TestPlayer player, string role)
		=> await God($"think hasrole(#{player.DbRef.Number},{role})") == "1";

	/// <summary>Whether the character's record for the group says <paramref name="rank"/>.</summary>
	private async Task<bool> HasRank(TestIsolationHelpers.TestPlayer player, string group, int rank)
		=> await God($"think get(#{player.DbRef.Number}/GROUPS`MEMBER`{group}`RANK)") == $"{rank}";

	private async Task<bool> May(TestIsolationHelpers.TestPlayer player, string permission)
		=> await God($"think permission(#{player.DbRef.Number},{permission})") == "1";

	/// <summary>A new group led by <paramref name="leader"/>: its name, and the key its roles and permissions carry.</summary>
	private async Task<string> Group(TestIsolationHelpers.TestPlayer leader)
	{
		var key = $"g{Guid.NewGuid().ToString("N")[..10]}";
		await God($"+group/create {key}={leader.Name}");
		await Assert.That(await HasRank(leader, key, 1)).IsTrue()
			.Because("the leader is made rank 1");
		return key;
	}

	[Test]
	public async Task APlayerJoinsByInvitationOrApplicationAndLeaves()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var member = await Player("GrpMember");
			var applicant = await Player("GrpApply");
			var group = await Group(leader);
			groups.Add(group);

			await Assert.That(await As(member, "+group/create Nope")).Contains("Permission denied. Only group staff can start a group");
			await Assert.That(await As(member, $"+group/accept {group}")).Contains("You have no invitation");

			await As(leader, $"+group/invite {group}/{member.Name}");
			await Assert.That(await As(member, $"+group/accept {group}")).Contains($"You joined {group} as Member.");
			await Assert.That(await Holds(member, $"group-{group}")).IsTrue();
			await Assert.That(await HasRank(member, group, 4)).IsTrue();

			await Assert.That(await As(applicant, $"+group/apply {group}=Let me in")).Contains("takes no applications");
			await As(leader, $"+group/set {group}/open=yes");
			await As(applicant, $"+group/apply {group}=Let me in, please");
			await Assert.That(await As(member, $"+group/admit {group}/{applicant.Name}")).Contains("You need the invite permission");
			await Assert.That(await As(leader, $"+group/requests {group}")).Contains("Let me in, please");
			await As(leader, $"+group/admit {group}/{applicant.Name}");
			await Assert.That(await Holds(applicant, $"group-{group}")).IsTrue();

			await Assert.That(await As(leader, $"+group/leave {group}")).Contains("Give another member that rank first");
			await Assert.That(await As(member, $"+group/leave {group}")).Contains($"You left {group}.");
			await Assert.That(await Holds(member, $"group-{group}")).IsFalse();
			await Assert.That(await HasRank(member, group, 4)).IsFalse();
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	/// <summary>A wizard has every permission of every group, in or out of it, and as soon as they are no wizard only a member's.</summary>
	[Test]
	public async Task AWizardAlwaysHasEveryPermissionOfEveryGroup()
	{
		var groups = new List<string>();
		try
		{
			var early = await Player("GrpWizA", role: "wizard");
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var member = await Player("GrpWizB");
			var other = await Player("GrpOther");
			var group = await Group(leader);
			groups.Add(group);
			var (invite, moderate, vault) = ($"group.{group}.invite", $"group.{group}.moderate", $"group.{group}.vault");
			await As(leader, $"+group/addpermission {group}/vault=open the vault");
			await God($"+group/add {group}/{member.Name}");
			await As(leader, $"+group/grant {group}/{member.Name}=invite");
			await Assert.That(await May(early, vault)).IsTrue().Because("they were a wizard before the package was installed");
			await Assert.That(await Holds(early, $"group-{group}")).IsFalse().Because("a wizard is no member");
			await Assert.That(await May(member, vault)).IsFalse();

			await God($"@role/assign #{member.DbRef.Number}=wizard");
			foreach (var permission in new[] { invite, moderate, vault, "softcode.groups.admin" })
				await Assert.That(await May(member, permission)).IsTrue().Because(permission);
			await Assert.That(await God($"think testlock(perm^{vault},#{member.DbRef.Number})")).IsEqualTo("1");

			await As(leader, $"+group/revoke {group}/{member.Name}=invite");
			await As(leader, $"+group/grant {group}/{member.Name}=moderate");
			await Assert.That(await May(member, invite)).IsTrue().Because("nothing takes a permission from a wizard");
			await Assert.That(await As(leader, $"+group/revoke {group}/{member.Name}=moderate")).DoesNotContain("cannot");
			await As(leader, $"+group/grant {group}/{member.Name}=moderate");

			await God($"@role/unassign #{member.DbRef.Number}=wizard");
			await Assert.That(await May(member, moderate)).IsTrue().Because("it was given to them as a member");
			foreach (var permission in new[] { invite, vault, "softcode.groups.admin" })
				await Assert.That(await May(member, permission)).IsFalse().Because(permission);
			await Assert.That(await May(other, vault)).IsFalse();

			// A member who leaves while they are a wizard keeps nothing of it once they are one no longer.
			await God($"@set #{member.DbRef.Number}=WIZARD");
			await God($"+group/remove {group}/{member.Name}");
			await Assert.That(await May(member, moderate)).IsTrue();
			await God($"@set #{member.DbRef.Number}=!WIZARD");
			await Assert.That(await May(member, moderate)).IsFalse();
			await Assert.That(await God($"think hasattr(#{member.DbRef.Number},GROUPS`POSTPONED)")).IsEqualTo("0");

			// Both can be changed by name, like any other permission.
			await God($"@role/deny wizard={vault}");
			await Assert.That(await May(early, vault)).IsFalse();
			await Assert.That(await May(early, invite)).IsTrue();
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
		await Assert.That(await God("think strmatch(permission(#1,group.x.y),#-1*)")).IsEqualTo("1");
		await Assert.That(await God("@role wizard")).DoesNotContain("group.*").Because("the pattern goes with the package");
	}

	/// <summary>
	/// Before groups 1.8.0 wizards held a role of the package's, groups-wizards, which was allowed each group's permissions.
	/// The update removes it, wizards keep every permission, and one who held it but is no wizard has only a member's.
	/// </summary>
	[Test]
	public async Task AnUpdateRemovesTheRoleWizardsHeldBefore()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var wizard = await Player("GrpWiz", role: "wizard");
			var former = await Player("GrpFormer");
			var group = await Group(leader);
			groups.Add(group);
			var (invite, moderate) = ($"group.{group}.invite", $"group.{group}.moderate");
			await God($"+group/add {group}/{former.Name}");
			await As(leader, $"+group/grant {group}/{former.Name}=invite");

			await God("@role/create groups-wizards=Staff/Wizards in Groups");
			await God($"@role/allow groups-wizards=softcode.groups.admin {invite} {moderate}");
			foreach (var player in new[] { wizard, former }) await God($"@role/assign #{player.DbRef.Number}=groups-wizards");
			// The state an older version leaves behind for someone it skipped as a wizard: no override of their own.
			await God($"@permission/clear #{former.DbRef.Number}={invite}");
			await Assert.That(await May(former, moderate)).IsTrue();

			var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("groups");
			await God($"@trigger {objects.Single(o => o.Ref == "groups").Objid}/AUPDATE");

			await Assert.That(await God("think hasrole(#1,groups-wizards,1)")).StartsWith("#-1");
			await Assert.That(await May(wizard, moderate)).IsTrue();
			await Assert.That(await May(former, moderate)).IsFalse();
			await Assert.That(await May(former, "softcode.groups.admin")).IsFalse();
			await Assert.That(await May(former, invite)).IsTrue().Because("they were given it as a member");

			await God($"@role/unassign #{wizard.DbRef.Number}=wizard");
			await Assert.That(await May(wizard, moderate)).IsFalse();
		}
		finally
		{
			await God("@role/delete groups-wizards");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task PermissionsComeFromTheLeaderAndNotFromARank()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var officer = await Player("GrpOff");
			var member = await Player("GrpMember");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/add {group}/{officer.Name}=officer");
			await God($"+group/add {group}/{member.Name}");

			await Assert.That(await HasRank(officer, group, 3)).IsTrue();
			await Assert.That(await May(leader, $"group.{group}.invite")).IsTrue();
			await Assert.That(await May(officer, $"group.{group}.invite")).IsFalse().Because("only rank 1 has permissions of its own");
			await Assert.That(await As(leader, $"+group/grant {group}/officer=invite")).Contains("A rank doesn't hold permissions");

			await As(leader, $"+group/title {group}/{officer.Name}=Keeper%rof the Lamps");
			var roster = await As(officer, $"+group {group}");
			await Assert.That(roster).Matches("Name +Rank +Title +Idle");
			await Assert.That(roster).Matches($@"{officer.Name} +\S*Officer\S* +Keeper of the Lamps +\d+[smhd]");
			await Assert.That(await As(officer, $"+group/remove {group}/{member.Name}")).Contains("You need the members permission");
			await Assert.That(await As(officer, $"+group {group}")).DoesNotContain("Every permission");
			await As(leader, $"+group/grant {group}/{officer.Name}=members manage");
			await Assert.That(await May(officer, $"group.{group}.members")).IsTrue();
			var screen = await As(officer, $"+group {group}");
			await Assert.That(screen).Matches($@"Every permission: *{leader.Name}");
			await Assert.That(screen).Matches($@"members: *{officer.Name}");
			await Assert.That(await As(member, $"+group {group}")).DoesNotContain("Every permission")
				.Because("it is for those who moderate or manage the group");

			await Assert.That(await As(officer, $"+group/remove {group}/{leader.Name}")).Contains("only group staff can do that");
			await Assert.That(await As(officer, $"+group/rank {group}/{leader.Name}=2")).Contains("only group staff can change their rank");
			await Assert.That(await As(officer, $"+group/rank {group}/{member.Name}=1")).Contains("Only rank 1 and group staff can give rank 1");
			await Assert.That(await As(officer, $"+group/set {group}/start=1")).Contains("New members can't get rank 1");
			await Assert.That(await As(officer, $"+group/grant {group}/{member.Name}=invite")).Contains("You can give only permissions you have");
			await As(officer, $"+group/rank {group}/{member.Name}=2");
			await Assert.That(await HasRank(member, group, 2)).IsTrue()
				.Because("a rank gives nothing, so the members permission is enough to give any but rank 1");
			await As(leader, $"+group/rank {group}/{officer.Name}=4");
			await Assert.That(await May(officer, $"group.{group}.members")).IsTrue().Because("permissions don't change with the rank");

			var recruit = await Player("GrpRecruit");
			await Assert.That(await As(member, $"+group/invite {group}/{recruit.Name}")).Contains("You need the invite permission");
			await Assert.That(await As(officer, $"+group/grant {group}/members=manage")).Contains("Only rank 1 and group staff");
			await As(leader, $"+group/grant {group}/members=invite");
			await Assert.That(await As(leader, $"+group {group}")).Matches("invite: *every member");
			await As(member, $"+group/invite {group}/{recruit.Name}");
			await Assert.That(await As(recruit, $"+group/accept {group}")).Contains($"You joined {group}");
			await Assert.That(await May(recruit, $"group.{group}.invite")).IsTrue();
			await As(leader, $"+group/revoke {group}/members=invite");
			await Assert.That(await May(recruit, $"group.{group}.invite")).IsFalse();
			await As(officer, $"+group/remove {group}/{member.Name}=Gone quiet, sadly");
			await Assert.That(await Holds(member, $"group-{group}")).IsFalse();
			await Assert.That(string.Join("\n", Notifications.For(member.DbRef))).Contains("Gone quiet, sadly");

			await Assert.That(await As(leader, $"+group/addpermission {group}/vault=open the vault"))
				.Contains($"{group} has a new permission: vault (open the vault).");
			await As(leader, $"+group/grant {group}/{officer.Name}=vault");
			await Assert.That(await May(officer, $"group.{group}.vault")).IsTrue();
			await As(leader, $"+group/revoke {group}/{officer.Name}=vault");
			await Assert.That(await May(officer, $"group.{group}.vault")).IsFalse();
			await Assert.That(await May(leader, $"group.{group}.vault")).IsTrue();
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AnOocRoleGivesItsPermissionsWhateverTheRank()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpOLead");
			var member = await Player("GrpOMember");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/add {group}/{member.Name}");

			await Assert.That(await As(member, $"+group/assign {group}/{member.Name}=organizer")).Contains("You need the manage permission");

			// A screen names only the commands its reader may use.
			await Assert.That(await As(member, $"+group {group}")).Contains("+group/roles").And.DoesNotContain("+group/settings");
			await Assert.That(await As(member, $"+group/roles {group}")).Contains("Recruiter").And.DoesNotContain("+group/assign");
			await Assert.That(await As(member, $"+group/settings {group}")).Contains("The group's key is").And.DoesNotContain("+group/set ");
			await Assert.That(await As(leader, $"+group {group}")).Contains("+group/settings");
			await Assert.That(await As(leader, $"+group/roles {group}")).Contains("+group/assign");
			await Assert.That(await As(leader, $"+group/settings {group}")).Contains("+group/set ");

			await Assert.That(await As(leader, $"+group/assign {group}/{leader.Name}=organizer")).Contains("You are now Organizer")
				.Because("rank 1 can have an OOC role too");
			await Assert.That(await As(leader, $"+group/assign {group}/{member.Name}=recruiter"))
				.Contains($"{member.Name} is now Recruiter of {group}.");
			await Assert.That(await May(member, $"group.{group}.invite")).IsTrue();
			await Assert.That(await HasRank(member, group, 4)).IsTrue().Because("an OOC role leaves the rank alone");
			await Assert.That(await As(member, $"+group {group}")).Matches($"Recruiter: *{member.Name}");

			await As(leader, $"+group/grant {group}/{member.Name}=invite manage");
			await Assert.That(await As(member, $"+group/assign {group}/{leader.Name}=recruiter")).Contains("is rank 1 of");
			await As(leader, $"+group/unassign {group}/{member.Name}=recruiter");
			await Assert.That(await May(member, $"group.{group}.invite")).IsTrue().Because("they were given it by name as well");
			await As(leader, $"+group/revoke {group}/{member.Name}=invite manage");
			await Assert.That(await May(member, $"group.{group}.invite")).IsFalse();

			await As(leader, $"+group/addpermission {group}/vault=open the vault");
			await As(leader, $"+group/addrole {group}/Quartermaster=vault");
			await As(leader, $"+group/assign {group}/{member.Name}=quartermaster");
			await Assert.That(await May(member, $"group.{group}.vault")).IsTrue();
			await As(leader, $"+group/addrole {group}/Quartermaster=title");
			await Assert.That(await May(member, $"group.{group}.vault")).IsFalse();
			await Assert.That(await May(member, $"group.{group}.title")).IsTrue().Because("a changed role changes everyone who has it");
			await Assert.That(await As(leader, $"+group/delrole {group}/quartermaster")).Contains("1 member had it");
			await Assert.That(await May(member, $"group.{group}.title")).IsFalse();

			await As(leader, $"+group/assign {group}/{member.Name}=moderator");
			await As(leader, $"+group/rank {group}/{member.Name}=1");
			await Assert.That(await May(member, $"group.{group}.manage")).IsTrue();
			await As(member, $"+group/rank {group}/{member.Name}=2");
			await Assert.That(await May(member, $"group.{group}.manage")).IsFalse();
			await Assert.That(await May(member, $"group.{group}.moderate")).IsTrue()
				.Because("what the OOC role brings stays when the rank goes");
			await As(leader, $"+group/remove {group}/{member.Name}");
			await Assert.That(await May(member, $"group.{group}.moderate")).IsFalse();
			await Assert.That(await God($"think lattrp(#{member.DbRef.Number}/GROUPS`MEMBER`**)")).IsEmpty();
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task ALogoShowsOnlyWhereTheClientDrawsPictures()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLLead");
			var group = await Group(leader);
			groups.Add(group);

			await Assert.That(await As(leader, $"+group/set {group}/logo=navy.png")).Contains("A logo is the address of a picture");
			await Assert.That(await As(leader, $"+group/set {group}/logo=//example.com/navy.png")).Contains("A logo is the address of a picture");
			await Assert.That(await As(leader, $"+group/set {group}/logo=/assets/navy.png")).Contains("logo is /assets/navy.png now");
			await Assert.That(await As(leader, $"+group {group}")).Contains("No description.").And.DoesNotContain("The logo of");
			var portal = (await Parser.FunctionParse(MarkupText.Plain($"u({await GroupsObjectAsync()}/FUN`DISPLAY`GROUP,{group},#{leader.DbRef.Number})")))!.Message!;
			await Assert.That(portal.Render(MarkupFormat.Html)).Contains("/assets/navy.png").And.Contains($"The logo of {group}");
			await Assert.That(await As(leader, $"+group/set {group}/logo=")).Contains("logo is not set now");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AGroupsWikiPageShowsToThoseWhoCanReadIt()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpWLead");
			var outsider = await Player("GrpWOut");
			var group = await Group(leader);
			groups.Add(group);
			await SetDescriptionsAsync("group");
			var page = $"{group} Annals";
			await God($"@wiki/create {page}=Lamps and harbours.%r%r## Oaths%r%rNever leave a lamp dark.");

			await Assert.That(await As(leader, $"+group/set {group}/wiki=No Such Page")).Contains("There is no wiki page 'No Such Page'");
			await Assert.That(await As(leader, $"+group/set {group}/wiki={page}#Debts")).Contains("has no heading 'Debts'");
			await Assert.That(await As(leader, $"+group/set {group}/wiki={page}")).Contains($"wiki is {page} now");

			// No description of its own: what the page says is the description, without the header @wiki puts over a page.
			var shown = await As(outsider, $"+group {group}");
			await Assert.That(shown).Contains("Lamps and harbours.").And.Contains("Never leave a lamp dark.")
				.And.Contains("Wiki page").And.DoesNotContain("Categories:").And.DoesNotContain("No description.");

			await As(leader, $"+group/set {group}/wiki={page}#Oaths");
			await Assert.That(await As(outsider, $"+group {group}")).Contains("Never leave a lamp dark.").And.DoesNotContain("Lamps and harbours.");

			// Its own description comes first, with the link kept.
			await As(leader, $"+group/set {group}/description=We keep the lamps.");
			await Assert.That(await As(outsider, $"+group {group}")).Contains("We keep the lamps.").And.Contains($"{page}#Oaths")
				.And.DoesNotContain("Never leave a lamp dark.");
			await As(leader, $"+group/set {group}/description=");

			// A page the reader may not read adds nothing, not even its title.
			await God($"@wiki/member {page}=#{leader.DbRef.Number}/lead");
			await Assert.That(await As(leader, $"+group {group}")).Contains("Never leave a lamp dark.");
			await Assert.That(await As(outsider, $"+group {group}")).Contains("No description.").And.DoesNotContain("Annals");
			await God($"+group/add {group}={outsider.Name}");
			await Assert.That(await As(outsider, $"+group/settings {group}")).DoesNotContain("Annals");
			await Assert.That(await As(leader, $"+group/settings {group}")).Contains("Annals");

			await Assert.That(await As(leader, $"+group/set {group}/wiki=")).Contains("wiki is not set now");
		}
		finally
		{
			await SetDescriptionsAsync("wiki");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	private async Task SetDescriptionsAsync(string value) => await God($"&DATA`CONFIG`DESCRIPTIONS {await GroupsObjectAsync()}={value}");

	[Test]
	public async Task ADescriptionIsKeptOnTheGroupsWikiPage()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpDLead", "approved");
			var writer = await Player("GrpDWriter", "approved");
			var newcomer = await Player("GrpDNew");
			var group = await Group(leader);
			groups.Add(group);

			await Assert.That(await As(leader, $"+group/set {group}/description=We keep the lamps.%rAll of them."))
				.Contains($"is saved on the wiki page '{group}'");
			await Assert.That(await As(newcomer, $"@wiki/view/md {group}")).Contains("We keep the lamps.\\");
			await Assert.That(await As(newcomer, $"+group {group}")).Contains("We keep the lamps.").And.DoesNotContain("Categories:");

			// The manage permission in the group is what the page asks of its editors.
			await As(writer, $"@wiki/edit {group}=Vandals.");
			await Assert.That(await As(writer, $"@wiki/view/md {group}")).Contains("We keep the lamps.").And.DoesNotContain("Vandals.");
			await Assert.That(await As(leader, $"+group/set {group}/description=We keep every lamp.")).Contains("is saved on the wiki page");
			await Assert.That(await As(writer, $"@wiki/view/md {group}")).Contains("We keep every lamp.").And.DoesNotContain("All of them");
			await Assert.That(await As(leader, $"+group/set {group}/description=")).Contains($"The description is on the wiki page '{group}'");

			// Text that looks like softcode is kept as typed, whoever writes it.
			foreach (var typed in new[] { "One, two; {three} [add(1,1)] %# = 50% \\ (four)", "Five; six, [add(2,2)] {seven} %# = 60% \\ (eight)" })
			{
				var written = $"+group/set {group}/description={typed.Replace("\\", "\\\\").Replace("%", "\\%").Replace("[", "\\[").Replace("]", "\\]").Replace("{", "\\{").Replace("}", "\\}").Replace(";", "\\;")}";
				_ = typed.StartsWith("One") ? await As(leader, written) : await God(written);
				await Assert.That(await As(newcomer, $"@wiki/view/md {group}")).Contains(typed);
			}
			await As(leader, $"+group/set {group}/description=We keep every lamp.");

			// Text kept on the group before its page is not lost to a refused clear.
			await God($"&GROUP`{group.ToUpperInvariant()}`DESC [get({await GroupsObjectAsync()}/PM`REFS`STORE)]=Kept.");
			await As(leader, $"+group/set {group}/description=");
			await SetDescriptionsAsync("group");
			await Assert.That(await As(newcomer, $"+group {group}")).Contains("Kept.");
			await SetDescriptionsAsync("wiki");

			// A hidden group's page is its members' alone, until the group is shown again.
			await God($"+group/set {group}/hidden=yes");
			await Assert.That(await As(newcomer, $"@wiki {group}")).DoesNotContain("every lamp");
			await Assert.That(await As(leader, $"+group {group}")).Contains("We keep every lamp.");
			await God($"+group/set {group}/hidden=no");
			await Assert.That(await As(newcomer, $"@wiki {group}")).Contains("every lamp");

			// Hiding a group, or making its page, lets nobody read the page once they are neither staff nor members.
			var staff = await Player("GrpDStaff", "groups-admin");
			await As(staff, $"+group/set {group}/hidden=yes");
			await Assert.That(await As(staff, $"@wiki {group}")).DoesNotContain("every lamp");
			await Assert.That(await As(leader, $"@wiki {group}")).Contains("every lamp");
			var maker = await Player("GrpDMaker", "approved");
			var secret = await Group(maker);
			groups.Add(secret);
			await God($"+group/set {secret}/hidden=yes");
			await As(maker, $"+group/set {secret}/description=Tell nobody.");
			await Assert.That(await As(newcomer, $"@wiki {secret}")).DoesNotContain("Tell nobody.");
			await Assert.That(await As(maker, $"@wiki {secret}")).Contains("Tell nobody.");
			await God($"@role/unassign *{maker.Name}=group-{secret}");
			await Assert.That(await As(maker, $"@wiki {secret}")).DoesNotContain("Tell nobody.");

			// Someone who can't make wiki pages has it kept on the group.
			var second = await Group(newcomer);
			groups.Add(second);
			await Assert.That(await As(newcomer, $"+group/set {second}/description=New here.")).Contains("is saved on the group, because you can't make wiki pages");
			await Assert.That(await As(writer, $"+group {second}")).Contains("New here.").And.DoesNotContain("Wiki page");

			// A page that has the name already is not touched.
			var third = await Group(leader);
			groups.Add(third);
			await God($"@wiki/create {third}=Something else.");
			await Assert.That(await As(leader, $"+group/set {third}/description=Ours.")).Contains($"There is a wiki page called '{third}' already");
			await Assert.That(await As(writer, $"@wiki/view/md {third}")).Contains("Something else.");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task ASubgroupsMembersAreInTheGroupAboveIt()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var member = await Player("GrpMember");
			var group = await Group(leader);
			var below = $"{group}b";
			groups.Add(group);
			await As(leader, $"+group/subgroup {group}={below}");
			groups.Insert(0, below);

			await God($"+group/add {below}/{member.Name}=2");
			await Assert.That(await HasRank(member, below, 2)).IsTrue();
			await Assert.That(await HasRank(member, group, 4)).IsTrue()
				.Because("the rank given is for the subgroup; the group above gives its starting rank");
			await Assert.That(await HasRank(member, group, 2)).IsFalse();

			await As(leader, $"+group/remove {group}/{member.Name}");
			await Assert.That(await Holds(member, $"group-{below}")).IsFalse();
			await Assert.That(await HasRank(member, below, 2)).IsFalse();

			var captain = await Player("GrpCaptain");
			await God($"+group/add {below}/{captain.Name}=1");
			await As(leader, $"+group/rank {below}/{leader.Name}=2");
			await Assert.That(await As(captain, $"+group/leave {group}"))
				.Contains($"You are the only Leader of {below}. Give another member that rank first")
				.Because("leaving the group above leaves the subgroup too, and its other member would have no leader");
			await Assert.That(await Holds(captain, $"group-{group}")).IsTrue();

			var sailor = await Player("GrpSailor");
			await God($"+group/add {below}/{sailor.Name}");
			await God($"+group/set {below}/leave=no");
			await Assert.That(await As(sailor, $"+group/leave {group}")).Contains($"would take you out of {below} too");
			await Assert.That(await Holds(sailor, $"group-{below}")).IsTrue();
			await God($"+group/set {below}/leave=yes");
			await Assert.That(await As(sailor, $"+group/leave {group}")).Contains($"You left {group}, and with it {below}.");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AGroupsRoleGivenByHandMakesAMember()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var member = await Player("GrpMember");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/channel {group}={group}");

			await God($"@role/assign #{member.DbRef.Number}=group-{group}");
			await SettleCommandsAsync();
			await Assert.That(await HasRank(member, group, 4)).IsTrue();
			await Assert.That(await God($"think channels(#{member.DbRef.Number},on)")).Contains(group);

			await God($"@role/unassign #{member.DbRef.Number}=group-{group}");
			await SettleCommandsAsync();
			await Assert.That(await HasRank(member, group, 4)).IsFalse();
			await Assert.That(await God($"think channels(#{member.DbRef.Number},on)")).DoesNotContain(group);
		}
		finally
		{
			await God($"@channel/delete {groups.FirstOrDefault()}");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AGroupsBoardIsForItsMembersOnly()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			var leader = await Player("GrpLead");
			var member = await Player("GrpMember");
			var outsider = await Player("GrpOut");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/add {group}/{member.Name}");
			var board = $"{group} news";

			await Assert.That(await As(leader, $"+group/board {group}={board}")).Contains("Permission denied. +group/board is for group staff");
			await Assert.That(await God($"+group/board {group}={board}")).DoesNotContain("#-1");
			await Assert.That(await As(member, $"+group {group}")).Contains(board);
			await Assert.That(await As(member, $"+bbpost {board}/Drill=At noon.")).Contains("Posted");
			await Assert.That(await As(outsider, $"+bbread {board}")).Contains("There is no board");

			await God($"+group/noboard {group}={board}");
			await Assert.That(await As(member, $"+bbread {board}")).Contains("There is no board");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards");
		}
	}

	[Test]
	public async Task AGroupsBoardsAreListedUnderItsNameUnlessStaffChoseAHeading()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			var leader = await Player("GrpLead");
			var staff = await Player("GrpStaff", "bboard-admin");
			var group = await Group(leader);
			groups.Add(group);
			var (news, plans, sorted) = ($"{group} news", $"{group} plans", $"{group} sorted");
			var (heading, renamed) = ($"{group}s staff heading", $"{group} Fleet");
			await God($"+bbcategory/create {heading}");
			await God($"+bbnewgroup {sorted}");
			await God($"+bbcategory {sorted}={heading}");

			foreach (var board in (string[])[news, plans, sorted]) await God($"+group/board {group}={board}");
			await Assert.That(HeadingOf(await As(leader, "+bbread"), news)).IsEqualTo(group);
			await Assert.That(HeadingOf(await As(leader, "+bbread"), plans)).IsEqualTo(group);
			await Assert.That(HeadingOf(await As(leader, "+bbread"), sorted)).IsEqualTo(heading);

			await God($"+group/set {group}/name={renamed}");
			await Assert.That(HeadingOf(await As(leader, "+bbread"), news)).IsEqualTo(renamed);
			await God($"+group/set {renamed}/name={group}");

			var letters = string.Concat(group.Where(char.IsAsciiLetterOrDigit).Select(c => char.IsAsciiDigit(c) ? (char)('a' + c - '0') : c).TakeLast(5));
			await God($"+group/set {group}/abbreviation=[ansi(hr,Q{letters})]");
			await Assert.That(await As(leader, "+bbread")).Contains($"Q{letters}1").And.Contains($"Q{letters}2");
			var boards = (await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("bboards")).Single(o => o.Ref == "bboards").Objid;
			await Assert.That(await God($"think decompose(u({boards}/FUN`API`NUMBER,u({boards}/FUN`API`FIND,Q{letters}1)))")).Contains("ansi(")
				.Because("a group's boards take the colours of its abbreviation");
			await God($"+group/board {group}={group} notes");
			await Assert.That(await As(leader, $"+bbread q{letters}3")).Contains($"{group} notes");
			await God($"+group/set {group}/abbreviation=");
			await Assert.That(await As(leader, "+bbread")).DoesNotContain($"Q{letters}");

			await God($"+group/noboard {group}={news}");
			await Assert.That(HeadingOf(await As(staff, "+bbread"), news)).IsEqualTo("Other boards");
			await Assert.That(HeadingOf(await As(staff, "+bbread"), plans)).IsEqualTo(group);

			await DeleteAsync(groups);
			groups.Clear();
			await Assert.That(HeadingOf(await As(staff, "+bbread"), plans)).IsEqualTo("Other boards");
			await Assert.That(HeadingOf(await As(staff, "+bbread"), sorted)).IsEqualTo(heading);
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards");
		}
	}

	/// <summary>The heading over <paramref name="board"/> in what +bbread printed: a heading's line starts with # and ends
	/// with the names of the other columns.</summary>
	private static string HeadingOf(string listing, string board)
	{
		var heading = "";
		foreach (var line in listing.Split('\n').Select(line => line.Trim()))
		{
			if (line.StartsWith('#') && line.Contains("New")) heading = line[1..line.LastIndexOf("New", StringComparison.Ordinal)].Trim();
			else if (line.Contains(board)) return heading;
		}

		return "(not listed)";
	}

	[Test]
	public async Task WhoIsSecondIsAColumnOnlyWhenTheSettingIsOn()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			groups.Add(await Group(leader));

			await Assert.That(await As(leader, "+group")).Contains("Leader").And.DoesNotContain("Second");

			await SetShowSecondAsync("1");
			await Assert.That(await As(leader, "+group")).Contains("Leader").And.Contains("Second");
			await SetShowSecondAsync("0");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	/// <summary>Sets what <c>+config groups/show-second</c> does, without the config package.</summary>
	private async Task SetShowSecondAsync(string value)
	{
		await God($"&DATA`CONFIG`SHOW-SECOND {await GroupsObjectAsync()}={value}");
	}

	/// <summary>The object that holds the installed package's commands.</summary>
	private async Task<string> GroupsObjectAsync()
	{
		var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("groups");
		return objects.Single(o => o.Ref == "groups").Objid;
	}

	/// <summary>Deletes the groups made here, subgroups first: their roles and permissions are the game's, so an
	/// uninstall leaves them.</summary>
	private async Task DeleteAsync(IEnumerable<string> groups)
	{
		foreach (var group in groups) await God($"+group/delete {group}=confirm");
	}

	[Test]
	public async Task AModeratorLetsOnePlayerIntoAChannelAndABoardWithoutTheGroup()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		var board = $"Orders {Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			var leader = await Player("GrpALead");
			var officer = await Player("GrpAOfficer");
			var member = await Player("GrpAMember");
			var john = await Player("GrpAJohn");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/add {group}/{officer.Name}=Officer");
			await As(leader, $"+group/grant {group}/{officer.Name}=moderate");
			await God($"+group/add {group}/{member.Name}");
			await God($"+group/channel {group}={channel}");
			await God($"+group/board {group}={board}");

			await Assert.That(await As(member, $"+group/allow {group}/{john.Name}={channel}")).Contains("You need the moderate permission");
			await Assert.That(await As(john, $"@channel/on {channel}")).DoesNotContain("You have joined");
			await Assert.That(await As(officer, $"+group/allow {group}/{john.Name}=nowhere")).Contains("has nothing called 'nowhere'");
			await Assert.That(await As(officer, $"+group/allow {group}/{member.Name}={channel}")).Contains($"is in {group}");

			await Assert.That(await As(officer, $"+group/allow {group}/{john.Name}={channel}"))
				.Contains($"{john.Name} may use {channel} now, without being in {group}.");
			await As(officer, $"+group/allow {group}/{john.Name}={board}");
			await Assert.That(await Holds(john, $"group-{group}")).IsFalse();
			await Assert.That(await OnChannel(john, channel)).IsTrue().Because("he is put on it");
			await Assert.That(await As(john, $"+bbread {board}")).DoesNotContain("There is no board");
			await Assert.That(await As(officer, $"+group/allow {group}")).Contains(john.Name);

			await God($"+group/channel {group}={channel}");
			await Assert.That(await OnChannel(john, channel)).IsTrue().Because("claiming the channel again keeps who was let in");

			await Assert.That(await As(officer, $"+group/disallow {group}/{john.Name}={channel}")).Contains($"may no longer use {channel}");
			await Assert.That(await OnChannel(john, channel)).IsFalse();
			await Assert.That(await As(john, $"+bbread {board}")).DoesNotContain("There is no board")
				.Because("each place is allowed on its own");

			var hall = $"Hall {Guid.NewGuid().ToString("N")[..8]}";
			await God($"+bbnewgroup {hall}");
			await God($"+bbparent {board}={hall}");
			await God($"+bblock {hall}/read=role^wizard");
			await Assert.That(await As(officer, $"+group/disallow {group}/{john.Name}={board}")).Contains($"may no longer use {board}")
				.Because("access given before the board above was locked can still be taken away");
			await Assert.That(await As(officer, $"+group/allow {group}/{john.Name}={board}")).Contains("under a board that has a read lock");
			await Assert.That(await God($"think roles(#{john.DbRef.Number},Group access)")).IsEmpty();
			await God($"+bblock {hall}/read=");
			await Assert.That(await As(officer, $"+group/allow {group}/{john.Name}={board}")).Contains($"may use {board} now");

			await God($"+group/add {group}/{john.Name}");
			await God($"+group/remove {group}/{john.Name}");
			await Assert.That(await God($"think roles(#{john.DbRef.Number},Group access)")).IsEmpty()
				.Because("joining replaces the access given by name, so leaving ends it");

			await God($"+group/allow {group}/{john.Name}={channel}");
			await God($"+group/nochannel {group}={channel}");
			await God($"+group/delete {group}=confirm");
			groups.Clear();
			await Assert.That(await God($"think iter(lnum(1,5),strmatch(hasrole(me,access-{group}-%i0,1),#-1*))")).IsEqualTo("1 1 1 1 1")
				.Because("a place that is no longer the group's takes its access role with it");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards");
		}
	}

	[Test]
	public async Task TheListHasSubgroupsUnderTheirGroupInTheCategoriesOrder()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpTLead");
			var viewer = await Player("GrpTView");
			var staff = await Player("GrpTStaff", "groups-admin");
			var family = await Group(leader);
			var navy = await Group(leader);
			groups.Add(family);
			groups.Add(navy);
			await As(leader, $"+group/subgroup {navy}=sub{navy}");
			groups.Insert(0, $"sub{navy}");
			await Assert.That(await As(leader, $"+group/set {navy}/category=Military")).Contains("Permission denied");
			await God($"+group/set {navy}/category=Military");
			await God($"+group/set {family}/category=Families");
			await Assert.That(await As(leader, $"+group/set sub{navy}/category=Families")).Contains("is listed under");

			var list = await As(viewer, "+group");
			await Assert.That(list.IndexOf("Families", StringComparison.Ordinal)).IsLessThan(list.IndexOf("Military", StringComparison.Ordinal));
			await Assert.That(list.IndexOf($"sub{navy}", StringComparison.Ordinal)).IsGreaterThan(list.IndexOf(navy, StringComparison.Ordinal));
			await Assert.That(list).Contains("GrpTLead").And.Contains("Online");
			await God($"+group/set {navy}/private=yes");
			await God($"+group/set {navy}/name=Harbour Guard, Lamps & Co");
			await Assert.That(await As(viewer, "+group")).Contains("Harbour Guard, Lamps &").And.DoesNotMatch($"(?<!sub){navy}");
			await Assert.That(await As(staff, "+group")).Matches($"(?<!sub){navy}").Because("staff see a key its name no longer gives");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AnAbbreviationKeepsItsCapitalsAndIsShownAfterTheName()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpALead");
			var staff = await Player("GrpAStaff", "groups-admin");
			var navy = await Group(leader);
			var family = await Group(leader);
			groups.Add(navy);
			groups.Add(family);

			await Assert.That(await As(staff, $"+group/set {navy}/abbreviation=[ansi(green,GrpAbb)]")).Contains("GrpAbb");
			await Assert.That(await As(leader, "+group")).Contains("(GrpAbb)");
			await Assert.That(await As(leader, "+group grpabb")).Contains(navy);
			await Assert.That(await As(staff, $"+group/set {family}/abbreviation=GRPABB")).Contains("Another group has that abbreviation.");
			await Assert.That(await As(staff, $"+group/set {family}/abbreviation=GrpAbbr")).Contains("An abbreviation is 1 to 6 letters.");
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task GroupStaffSetRanksInEveryGroupAndMayLeaveOneWithoutALeader()
	{
		var groups = new List<string>();
		try
		{
			await ApplyAsync("groups");
			var staff = await Player("GrpSStaff", "groups-admin");
			var member = await Player("GrpSMember");
			var group = await Group(staff);
			groups.Add(group);
			await God($"+group/add {group}/{member.Name}");

			await Assert.That(await As(staff, $"+group/rank {group}/{member.Name}=2")).Contains($"{member.Name} is Second of {group} now.");
			await Assert.That(await HasRank(member, group, 2)).IsTrue();
			await God($"+group/rank {group}/{member.Name}=3");
			await Assert.That(await HasRank(member, group, 3)).IsTrue();

			await Assert.That(await As(staff, $"+group/leave {group}")).Contains($"You left {group}.");
			await Assert.That(await Holds(staff, $"group-{group}")).IsFalse();
		}
		finally
		{
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AHeadRunsEveryGroupBelowUntilTheyLoseThePermissionOrItIsIndependent()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			var admiral = await Player("GrpHAdmiral");
			var captain = await Player("GrpHCaptain");
			var engineer = await Player("GrpHEngineer");
			var fleet = await Group(admiral);
			var navy = await Group(captain);
			groups.Add(fleet);
			groups.Insert(0, navy);
			await As(captain, $"+group/subgroup {navy}=sub{navy}");
			var crew = $"sub{navy}";
			groups.Insert(0, crew);
			await God($"+group/add {crew}/{engineer.Name}");
			await God($"+group/channel {crew}={channel}");
			await God($"+group/board {crew}={crew} notes");

			await Assert.That(await As(admiral, $"+group/set {crew}/description=Ours")).Contains("Permission denied");
			await God($"+group/set {navy}/parent={fleet}");
			await Assert.That(await As(admiral, $"+group {crew}")).Contains($"{admiral.Name} ({fleet})");
			await Assert.That(await As(admiral, "+group")).Contains("head");
			await As(admiral, $"+group/rank {crew}/{engineer.Name}=2");
			await Assert.That(await HasRank(engineer, crew, 2)).IsTrue()
				.Because("a head two groups up does what rank 1 can");
			await As(admiral, $"@channel/on {channel}");
			await Assert.That(await OnChannel(admiral, channel)).IsTrue().Because("the group's channels are open to its heads");
			await Assert.That(await As(admiral, $"+bbread {crew} notes")).DoesNotContain("There is no board");

			await God($"+group/set {crew}/independent=yes");
			await Assert.That(await OnChannel(admiral, channel)).IsFalse();
			await Assert.That(await As(admiral, $"+bbread {crew} notes")).Contains("There is no board");
			await Assert.That(await As(admiral, $"+group/set {crew}/description=Ours")).Contains("Permission denied");
			await Assert.That(await As(captain, $"+group/set {crew}/independent=no")).Contains("Permission denied");

			await God($"+group/set {crew}/independent=no");
			var deputy = await Player("GrpHDeputy");
			await God($"+group/add {fleet}/{deputy.Name}=Member");
			await Assert.That(await As(deputy, $"+group/remove {crew}/{engineer.Name}")).Contains("Permission denied");
			await As(admiral, $"+group/grant {fleet}/{deputy.Name}=subgroups");
			await As(deputy, $"@channel/on {channel}");
			await Assert.That(await OnChannel(deputy, channel)).IsTrue();
			await As(admiral, $"+group/revoke {fleet}/{deputy.Name}=subgroups");
			await Assert.That(await OnChannel(deputy, channel)).IsFalse()
				.Because("someone who is no longer a head is taken off the channels below");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards");
		}
	}

	[Test]
	public async Task ARoleHeldThroughAnAccountMakesAMemberAndKeepsThemInTheGroupsAbove()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpALead");
			var member = await Player("GrpAMember");
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var account = (await accounts.CreateAccountAsync(member.Name, null, "Groups-Test-Password-83!")).Expect<SharpAccount>();
			await accounts.LinkCharacterAsync(account.Id!, member.DbRef);
			var group = await Group(leader);
			groups.Add(group);
			var crew = $"sub{group}";
			await As(leader, $"+group/subgroup {group}={crew}");
			groups.Insert(0, crew);
			await God($"+group/channel {crew}={channel}");

			await God($"@role/assign/account #{member.DbRef.Number}=group-{crew}");
			await Assert.That(await OnChannel(member, channel)).IsTrue();
			await Assert.That(await HasRank(member, crew, 4)).IsTrue();
			await Assert.That(await Holds(member, $"group-{group}")).IsTrue().Because("members of a subgroup are in the group above it");

			await Assert.That(await As(leader, $"+group/remove {group}/{member.Name}")).Contains($"still holds the role group-{crew}");
			await Assert.That(await Holds(member, $"group-{group}")).IsTrue();
			await God($"@role/unassign #{member.DbRef.Number}=group-{group}");
			await Assert.That(await Holds(member, $"group-{group}")).IsTrue()
				.Because("they are still in the subgroup, so they get the role of the group above it back");

			await God($"@role/unassign/account #{member.DbRef.Number}=group-{crew}");
			await Assert.That(await OnChannel(member, channel)).IsFalse();
			await Assert.That(await HasRank(member, crew, 4)).IsFalse();

			await Assert.That(await As(leader, $"+group/remove {group}/{member.Name}")).Contains("You removed");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task JoiningOrLeavingAnAccountJoinsOrLeavesItsGroups()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpNLead");
			var first = await Player("GrpNFirst");
			var alt = await Player("GrpNAlt");
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var account = (await accounts.CreateAccountAsync(first.Name, null, "Groups-Test-Password-83!")).Expect<SharpAccount>();
			await accounts.LinkCharacterAsync(account.Id!, first.DbRef);
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/channel {group}={channel}");
			await God($"@role/assign/account #{first.DbRef.Number}=group-{group}");

			await accounts.LinkCharacterAsync(account.Id!, alt.DbRef);
			// The event is queued, and its attribute on the event handler queues the Groups object's own.
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await HasRank(alt, group, 4)).IsTrue();
			await Assert.That(await OnChannel(alt, channel)).IsTrue();
			await As(leader, $"+group/grant {group}/{alt.Name}=invite");

			await accounts.UnlinkCharacterAsync(account.Id!, alt.DbRef);
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await OnChannel(alt, channel)).IsFalse();
			await Assert.That(await May(alt, $"group.{group}.invite")).IsFalse();
			await Assert.That(await God($"think lattrp(#{alt.DbRef.Number}/GROUPS`MEMBER`**)")).IsEmpty();
			await Assert.That(await OnChannel(first, channel)).IsTrue().Because("the character still on the account stays a member");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task ChangingAnOocRoleKeepsAHeadOnTheChannelsBelow()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpKLead");
			var head = await Player("GrpKHead");
			var group = await Group(leader);
			groups.Add(group);
			var crew = $"sub{group}";
			await As(leader, $"+group/subgroup {group}={crew}");
			groups.Insert(0, crew);
			await God($"+group/channel {crew}={channel}");
			await God($"+group/add {group}/{head.Name}");
			await As(leader, $"+group/assign {group}/{head.Name}=organizer");
			await As(head, $"@channel/on {channel}");
			await Assert.That(await OnChannel(head, channel)).IsTrue();

			await As(leader, $"+group/addrole {group}/Organizer=subgroups title");
			await Assert.That(await OnChannel(head, channel)).IsTrue();
			await Assert.That(await May(head, $"group.{group}.title")).IsTrue();
			await Assert.That(await May(head, $"group.{group}.manage")).IsFalse();

			await As(leader, $"+group/addrole {group}/Organizer=title");
			await Assert.That(await OnChannel(head, channel)).IsFalse().Because("the role no longer makes them a head");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task AccessHeldThroughAnAccountIsNotReportedAsTakenAway()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpHLead");
			var guest = await Player("GrpHGuest");
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var account = (await accounts.CreateAccountAsync(guest.Name, null, "Groups-Test-Password-83!")).Expect<SharpAccount>();
			await accounts.LinkCharacterAsync(account.Id!, guest.DbRef);
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/channel {group}={channel}");
			await As(leader, $"+group/allow {group}/{guest.Name}={channel}");
			await God($"@role/assign/account #{guest.DbRef.Number}=access-{group}-1");

			await Assert.That(await As(leader, $"+group/disallow {group}/{guest.Name}={channel}"))
				.Contains($"may still use {channel}").And.DoesNotContain("may no longer use");
			await God($"@role/unassign/account #{guest.DbRef.Number}=access-{group}-1");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups");
		}
	}

	[Test]
	public async Task APlaceIsTheGroupsOnlyWhenItsLockLetsTheGroupIn()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			var leader = await Player("GrpPLead");
			var outsider = await Player("GrpPOut");
			var staff = await Player("GrpPStaff", "groups-admin");
			await God($"@permission/allow #{staff.DbRef.Number}=softcode.bboards.admin");
			var group = await Group(leader);
			var other = await Group(leader);
			groups.Add(group);
			groups.Add(other);

			await God($"@channel/add {channel}=player");
			await God($"@clock/join {channel}=!role^group-{group}");
			await Assert.That(await As(leader, $"+group/allow {group}/{outsider.Name}={channel}")).Contains("has nothing called");

			await God($"@clock/join {channel}=role^wizard&role^group-{group}");
			await Assert.That(await As(leader, $"+group/allow {group}/{outsider.Name}={channel}")).Contains("has nothing called")
				.Because("the group's role alone doesn't pass this lock, so the group may not let others past it");
			await God($"@clock/join {channel}=role^wizard|role^group-{group}");
			await Assert.That(await As(leader, $"+group {group}")).Contains(channel);

			await God($"+group/channel {group}={channel}");
			await As(leader, $"+group/allow {group}/{outsider.Name}={channel}");
			await Assert.That(await Holds(outsider, $"access-{group}-1")).IsTrue();
			await God($"+group/channel {other}={channel}");
			await Assert.That(await God($"think hasrole(me,access-{group}-1,1)")).StartsWith("#-1")
				.Because("the access goes with the channel when another group gets it");

			await God("+bbnewgroup Crew1");
			await God($"+group/board {group}=Crew?");
			await Assert.That(await As(leader, $"+group {group}")).Contains("Crew?").And.DoesNotContain("Crew1");
			await God("+bbnewgroup Crew1/Orders");
			await God("+bblock Crew1/read=role^wizard");
			await Assert.That(await As(staff, $"+group/board {group}=Crew1/Orders")).Contains("which not everyone may read");

			await As(leader, $"+group/set {group}/open=yes");
			await As(outsider, $"+group/apply {group}");
			await God($"+group/set {group}/hidden=yes");
			foreach (var nobody in new[] { "", "#-1" })
				await Assert.That((await God($"think u({await GroupsObjectAsync()}/FUN`GROUP`VISIBLETO,{nobody})")).Split(' ')).Contains(other).And.DoesNotContain(group)
					.Because("a reader who isn't anybody sees no hidden group");
			await Assert.That(await As(outsider, $"+group/withdraw {group}")).Contains("You withdrew your application");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards");
		}
	}

	/// <summary>
	/// Nobody outside a hidden group finds out who is in it from its role, its permissions, a lock or what +group keeps on its
	/// members, while the group's channels, boards and guests work.
	/// </summary>
	[Test]
	public async Task AnOutsiderCannotFindOutWhoIsInAHiddenGroup()
	{
		var groups = new List<string>();
		var channel = $"Ch{Guid.NewGuid().ToString("N")[..8]}";
		var board = $"Orders {Guid.NewGuid().ToString("N")[..8]}";
		try
		{
			await ApplyAsync("bboards");
			await ApplyAsync("groups");
			await ApplyAsync("groups-bboards");
			await ApplyAsync("census");
			var leader = await Player("GrpHLead");
			var member = await Player("GrpHMember");
			var guest = await Player("GrpHGuest");
			var outsider = await Player("GrpHOut");
			var group = await Group(leader);
			groups.Add(group);
			await God($"+group/set {group}/hidden=yes");
			await God($"+group/add {group}/{member.Name}");
			await God($"@channel/add {channel}=player");
			await God($"+group/channel {group}={channel}");
			await Assert.That(await God($"think clock({channel}/JOIN)")).Contains($"ROLE^group-{group}").IgnoringCase();
			await God($"+group/board {group}={board}");
			await Assert.That(await As(leader, $"+group/allow {group}/{guest.Name}={channel}")).Contains($"may use {channel} now");
			var who = $"#{member.DbRef.Number}";

			foreach (var question in new[]
				{
					$"hasrole({who},group-{group})", $"roles({who})", $"roles(#{guest.DbRef.Number},Group access)", $"permission({who},group.{group}.invite)",
					$"testlock(role^group-{group},{who})", $"testlock(perm^group.{group}.invite,{who})"
				})
				await Assert.That(await As(outsider, $"think {question}")).StartsWith("#-1 PERMISSION DENIED").Because(question);
			await Assert.That(await As(outsider, $"think testlock(GROUPS`MEMBER`{group}`RANK:4,{who})")).IsEqualTo("0");
			await Assert.That(await As(outsider, $"think hasattr({who},GROUPS`MEMBER`{group})"))
				.IsEqualTo(await As(outsider, $"think hasattr({who},GROUPS`MEMBER`NOSUCHGROUP)"));
			foreach (var command in new[] { $"examine {who}", $"@role/player {who}", "+group", $"+group {group}", $"+census role=group-{group}" })
				await Assert.That((await As(outsider, command)).Replace($"group-{group}", "").Replace($"'{group}'", ""))
					.DoesNotContain(group).And.DoesNotContain(leader.Name).Because(command);
			await Assert.That(await As(outsider, $"+census role=group-{group}")).DoesNotContain(member.Name);

			await Assert.That(await As(member, $"think hasrole(me,group-{group})")).IsEqualTo("1");
			await Assert.That(await As(member, $"+group {group}")).Contains(leader.Name);
			await Assert.That(await God($"think hasrole({who},group-{group})")).IsEqualTo("1");
			foreach (var player in new[] { leader, member, guest })
				await Assert.That(await OnChannel(player, channel)).IsTrue().Because(player.Name);
			await Assert.That(await As(member, $"@chat {channel}=Hello")).Contains("Hello");
			await Assert.That(await As(member, $"+bbread {board}")).DoesNotContain("There is no board");
			await Assert.That(await As(outsider, $"@channel/on {channel}")).DoesNotContain("You have joined");
			await Assert.That(await As(outsider, $"+bbread {board}")).Contains("There is no board");
		}
		finally
		{
			await God($"@channel/delete {channel}");
			await DeleteAsync(groups);
			await UninstallAsync("groups", "bboards", "census");
		}
	}

	private async Task<bool> OnChannel(TestIsolationHelpers.TestPlayer player, string channel)
		=> await God($"think t(member(cwho({channel},all),#{player.DbRef.Number}))") == "1";

	[Test]
	public async Task DeletingAGroupLeavesNoRoleOrPermission()
	{
		try
		{
			await ApplyAsync("groups");
			var leader = await Player("GrpLead");
			var member = await Player("GrpMember");
			var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
			var account = (await accounts.CreateAccountAsync(member.Name, null, "Groups-Test-Password-83!")).Expect<SharpAccount>();
			await accounts.LinkCharacterAsync(account.Id!, member.DbRef);
			var group = await Group(leader);
			await God($"+group/add {group}/{member.Name}");
			await God($"@role/assign/account #{member.DbRef.Number}=group-{group}");
			await Assert.That(await God($"think lattrp(#{member.DbRef.Number}/GROUPS`MEMBER`**)")).IsNotEmpty();
			await God($"+group/delete {group}=confirm");
			await Assert.That(await God($"think roles(#{leader.DbRef.Number})")).DoesNotContain(group);
			await Assert.That(await God($"think hasrole(me,group-{group},1)")).StartsWith("#-1");
			await Assert.That(await God($"think permission(me,group.{group}.invite)")).StartsWith("#-1");
			await Assert.That(await God($"think lattrp(#{leader.DbRef.Number}/GROUPS`MEMBER`**)")).IsEmpty();
			await Assert.That(await God($"think lattrp(#{member.DbRef.Number}/GROUPS`MEMBER`**)")).IsEmpty()
				.Because("a member who holds the role through their account is out once the role is gone");
		}
		finally
		{
			await UninstallAsync("groups");
		}
	}
}
