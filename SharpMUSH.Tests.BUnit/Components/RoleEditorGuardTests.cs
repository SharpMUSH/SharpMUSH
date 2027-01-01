using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using SharpMUSH.Client.Models.Roles;
using SharpMUSH.Client.Pages.Admin.Roles;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using RoleDraft = SharpMUSH.Client.Pages.Admin.Roles.RoleDraft;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// The role editor offers a row for passing each guarded role's guard (<c>control.role.&lt;slug&gt;</c>): one per role that
/// allows <c>protect.role</c>, the role being edited counted as it is drafted.
/// </summary>
public class RoleEditorGuardTests : TrackingBunitContext
{
	private static PortalRoleModel Role(string slug, int priority, bool guarded) => new(slug, slug, "Staff", "#ffffff", priority, false,
		guarded ? new Dictionary<string, string> { [PortalPermission.ProtectRole] = "Allow" } : [], 0, 0);

	private IRenderedComponent<RoleEditor> Render(PortalRoleModel editing, RoleDraft draft, params PortalRoleModel[] roles)
	{
		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
		return Render<RoleEditor>(parameters => parameters
			.Add(p => p.Role, editing)
			.Add(p => p.Draft, draft)
			.Add(p => p.Roles, roles));
	}

	private static IReadOnlyList<string> Scopes(IRenderedComponent<RoleEditor> editor)
		=> [.. editor.FindAll(".ra-perm-scope").Select(code => code.TextContent)];

	[Test]
	public async Task EachGuardedRoleHasARowForPassingItsGuard()
	{
		var curator = Role("curator", 18, guarded: false);
		var draft = new RoleDraft();
		draft.Load(curator);

		var editor = Render(curator, draft, Role(BuiltInRoles.WizardSlug, 30, true), Role(BuiltInRoles.RoyaltySlug, 20, true),
			Role(BuiltInRoles.BuilderSlug, 15, false), curator);

		await Assert.That(Scopes(editor)).Contains(PortalPermission.ControlRole(BuiltInRoles.WizardSlug))
			.And.Contains(PortalPermission.ControlRole(BuiltInRoles.RoyaltySlug));
		await Assert.That(Scopes(editor)).DoesNotContain(PortalPermission.ControlRole(BuiltInRoles.BuilderSlug))
			.And.DoesNotContain(PortalPermission.ControlRole("curator"));
	}

	[Test]
	public async Task GuardingTheRoleBeingEditedAddsItsOwnRow()
	{
		var curator = Role("curator", 18, guarded: false);
		var draft = new RoleDraft();
		draft.Load(curator);
		var editor = Render(curator, draft, curator);

		draft.SetState(PortalPermission.ProtectRole, "Allow");
		editor.Render();

		await Assert.That(Scopes(editor)).Contains(PortalPermission.ControlRole("curator"));
	}

	[Test]
	public async Task ARoleThatIsAssignedTakesLimits_AndASavedDraftKeepsThem()
	{
		var newcomer = Role("newcomer", 5, guarded: false) with { Limits = new Dictionary<string, uint> { ["input_rate"] = 60, ["output_rate"] = 0 } };
		var draft = new RoleDraft();
		draft.Load(newcomer);
		var editor = Render(newcomer, draft, newcomer);

		await Assert.That(editor.Find("input[name=throttle-input_rate]").GetAttribute("value")).IsEqualTo("60");
		await Assert.That(editor.Find("input[name=throttle-output_rate]").GetAttribute("value")).IsEqualTo("none");
		await editor.Find("input[name=throttle-input_rate]").InputAsync("");

		await Assert.That(draft.Limits.Set()).IsEquivalentTo(new Dictionary<string, uint> { ["output_rate"] = 0 });
	}

	[Test]
	public async Task ARoleNobodyIsAssignedPointsToTheGamesOptions()
	{
		var everyone = Role(BuiltInRoles.EveryoneSlug, 0, guarded: false);
		var draft = new RoleDraft();
		draft.Load(everyone);
		var editor = Render(everyone, draft, everyone);

		await Assert.That(editor.FindAll("input[name=throttle-input_rate]")).IsEmpty();
		await Assert.That(editor.Find("#role-limits a").GetAttribute("href")).IsEqualTo("/admin/config/limit");
	}

	[Test]
	public async Task APatternIsAddedAndShownOnThePermissionsItDecides()
	{
		var heads = Role("heads", 5, guarded: false);
		var draft = new RoleDraft();
		draft.Load(heads);
		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
		CustomPermission[] custom = [new("group.ravens.invite", "Groups", "", 1), new("group.ravens.manage", "Groups", "", 2), new("scene.close", "Groups", "", 3)];
		var editor = Render<RoleEditor>(parameters => parameters
			.Add(p => p.Role, heads)
			.Add(p => p.Draft, draft)
			.Add(p => p.Roles, [heads])
			.Add(p => p.CustomCategories, [.. custom.GroupBy(permission => permission.Category)]));
		await Assert.That(editor.Find("#role-patterns button[type=submit]").HasAttribute("disabled")).IsTrue();

		await editor.Find("input[name=role-pattern]").InputAsync("wiki.*");
		await editor.Find("#role-patterns form").SubmitAsync();
		await Assert.That(editor.FindAll("#role-pattern-problem")).HasSingleItem();
		await Assert.That(draft.Patterns).IsEmpty();

		await editor.Find("input[name=role-pattern]").InputAsync(" Group.* ");
		await Assert.That(editor.FindAll("#role-pattern-problem")).IsEmpty();
		await editor.Find("#role-patterns form").SubmitAsync();
		await Assert.That(draft.Permissions["group.*"]).IsEqualTo("Allow");
		await Assert.That(draft.Pattern).IsEmpty();

		draft.SetState("group.ravens.*", "Deny");
		draft.Pattern = "group.ravens.*";
		await Assert.That(draft.AddPattern()).IsTrue();
		await Assert.That(draft.StateFor("group.ravens.*")).IsEqualTo("Deny").Because("adding one the role sets leaves it as it is");
		draft.SetState("group.ravens.*", "Inherit");

		draft.SetState("group.ravens.manage", "Deny");
		editor.Render();
		await Assert.That(draft.DecidedBy("group.ravens.invite")).IsEqualTo(("group.*", true));
		await Assert.That(draft.DecidedBy("scene.close")).IsNull();
		await Assert.That(editor.FindAll(".ra-perm-scope").Count(hint => hint.TextContent.Contains("RolPatternAllows"))).IsEqualTo(1)
			.Because("the one permission left to the pattern says so; the denied one and the one outside it do not");
	}
}
