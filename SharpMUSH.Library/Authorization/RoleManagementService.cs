using System.Text.RegularExpressions;
using Mediator;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Authorization;

/// <summary>Why a role change was refused, so each surface can answer in its own terms.</summary>
public enum RoleRefusalKind
{
	/// <summary>The request itself is malformed or asks for something no one may do.</summary>
	Invalid,

	/// <summary>The role or account does not exist.</summary>
	NotFound,

	/// <summary>The actor lacks the permission or the rank for it.</summary>
	Forbidden
}

/// <summary>A refused role change and the sentence explaining it.</summary>
public readonly record struct RoleRefusal(RoleRefusalKind Kind, string Message);

/// <summary>A role change's result, or why it was refused.</summary>
public union RoleOutcome<T>(T, RoleRefusal);

/// <summary>
/// Who is making a role change: a signed-in account (from the portal, or a character played through
/// one), or a game object acting as itself, which holds what its <see cref="ObjectGrants"/> say whether
/// or not it has an account.
/// </summary>
public union RoleActor(CapabilityActor, AnySharpObject);

/// <summary>The editable fields of a role, as a create or an edit proposes them.</summary>
public sealed record RoleDraft(
	string Slug,
	string Name,
	string Category,
	string? Color,
	int Priority,
	IReadOnlyDictionary<string, PermissionState> Permissions)
{
	/// <summary>
	/// The input and output limits the role sets, by <see cref="ThrottleLimits.NameOf"/> (0 for no limit), or null to
	/// leave the stored role's as they are.
	/// </summary>
	public IReadOnlyDictionary<string, uint>? Limits { get; init; }
}

/// <summary>
/// Every change to roles, assignments and overrides, from the portal and from the game (<c>@role</c>, <c>@permission</c>,
/// and <c>@set</c>/<c>@power</c> on WIZARD, ROYALTY and the powers), goes through here so all of them
/// apply the same rules (<see cref="RoleHierarchy"/>):
/// <list type="bullet">
/// <item>Every change needs <see cref="PortalPermission.RolesAdmin"/>.</item>
/// <item>Every role sits in a role category and every custom permission in a permission category
/// (<see cref="RoleCategory"/>, <see cref="CategoryKind"/>) that already exists; a category holding
/// anything cannot be deleted.</item>
/// <item>A role can be created, edited, deleted, assigned or removed only when it sits below the
/// actor's highest role, and only an account or object whose highest role is below the actor's can
/// have its roles or overrides changed.</item>
/// <item>A role or override can allow only scopes the actor holds; a holder of
/// <see cref="PortalPermission.GameWizard"/> may also allow any in-game scope, any custom permission, and on a role a
/// pattern of them (<see cref="CustomPermissions.IsValidPattern"/>).</item>
/// <item>Nobody but the owner changes their own roles or overrides, except that a holder of
/// <see cref="PortalPermission.GameWizard"/> may give itself, or its own account, any role below its
/// highest role and take one away, and set its own power overrides.</item>
/// <item>System roles keep their slug and priority and cannot be deleted. The implicit ones
/// (<c>everyone</c>, <c>player</c>, <c>god</c>) are never assigned.</item>
/// <item>An object may give a role it holds to a non-player object it owns, and take it back, without
/// <see cref="PortalPermission.RolesAdmin"/>: PennMUSH lets a wizard set WIZARD, and royalty set
/// ROYALTY, on their own things.</item>
/// </list>
/// The owner (player #1 and the account linked to it) is exempt from the hierarchy rules. Role order
/// decides only who may manage whom; it grants no control over objects.
/// </summary>
public interface IRoleManagementService
{
	/// <summary>Creates a role, or replaces an existing role's editable fields.</summary>
	Task<RoleOutcome<SharpRole>> SaveRoleAsync(RoleActor actor, RoleDraft draft, CancellationToken ct = default);

	/// <summary>Edits an existing role: <paramref name="change"/> turns the stored role into a draft.</summary>
	Task<RoleOutcome<SharpRole>> EditRoleAsync(RoleActor actor, string slug, Func<SharpRole, RoleDraft> change, CancellationToken ct = default);

	/// <summary>Deletes a role and every assignment of it.</summary>
	Task<RoleOutcome<Success>> DeleteRoleAsync(RoleActor actor, string slug, CancellationToken ct = default);

	/// <summary>Gives an account a role.</summary>
	Task<RoleOutcome<Success>> AssignAsync(RoleActor actor, string accountId, string slug, CancellationToken ct = default);

	/// <summary>Takes a role away from an account.</summary>
	Task<RoleOutcome<Success>> UnassignAsync(RoleActor actor, string accountId, string slug, CancellationToken ct = default);

	/// <summary>
	/// Sets per-account overrides, all or none: every scope is checked before any is written.
	/// <see cref="PermissionState.Inherit"/> clears them. <paramref name="reach"/> names the role bounding the targets
	/// they apply to (<see cref="OverrideReach"/>), or is null for every target.
	/// </summary>
	Task<RoleOutcome<Success>> SetOverridesAsync(RoleActor actor, string accountId, IReadOnlyCollection<string> scopes, PermissionState state,
		string? reach = null, CancellationToken ct = default);

	/// <summary>Gives a game object a role.</summary>
	Task<RoleOutcome<Success>> AssignToObjectAsync(RoleActor actor, AnySharpObject target, string slug, CancellationToken ct = default);

	/// <summary>Takes a role away from a game object.</summary>
	Task<RoleOutcome<Success>> UnassignFromObjectAsync(RoleActor actor, AnySharpObject target, string slug, CancellationToken ct = default);

	/// <summary>Sets overrides on a game object, all or none, as <see cref="SetOverridesAsync"/> does for accounts.</summary>
	Task<RoleOutcome<Success>> SetObjectOverridesAsync(RoleActor actor, AnySharpObject target, IReadOnlyCollection<string> scopes, PermissionState state,
		string? reach = null, CancellationToken ct = default);

	/// <summary>
	/// Defines a custom permission (<see cref="CustomPermission"/>), or changes its category and
	/// description. Needs <see cref="PortalPermission.RolesAdmin"/>; defining one grants it to nobody but
	/// the owner, <c>administrator</c> holders and holders of a role with a pattern that covers it.
	/// </summary>
	Task<RoleOutcome<CustomPermission>> DefinePermissionAsync(RoleActor actor, string scope, string category, string description, CancellationToken ct = default);

	/// <summary>
	/// Removes a custom permission and every setting of it on roles, accounts and objects. Needs
	/// <see cref="PortalPermission.RolesAdmin"/> and the right to grant it.
	/// </summary>
	Task<RoleOutcome<Success>> RemovePermissionAsync(RoleActor actor, string scope, CancellationToken ct = default);

	/// <summary>Creates a category with a description in the list <paramref name="kind"/>. Needs <see cref="PortalPermission.RolesAdmin"/>.</summary>
	Task<RoleOutcome<RoleCategory>> CreateCategoryAsync(RoleActor actor, CategoryKind kind, string name, string description, CancellationToken ct = default);

	/// <summary>Replaces a category's description.</summary>
	Task<RoleOutcome<RoleCategory>> DescribeCategoryAsync(RoleActor actor, CategoryKind kind, string name, string description, CancellationToken ct = default);

	/// <summary>Renames a category, moving every role (or custom permission) in it.</summary>
	Task<RoleOutcome<RoleCategory>> RenameCategoryAsync(RoleActor actor, CategoryKind kind, string name, string newName, CancellationToken ct = default);

	/// <summary>Deletes a category, which must hold no role (or no custom permission).</summary>
	Task<RoleOutcome<Success>> DeleteCategoryAsync(RoleActor actor, CategoryKind kind, string name, CancellationToken ct = default);
}

/// <inheritdoc />
public sealed partial class RoleManagementService(
	IRoleRegistryService registry,
	IAccountService accounts,
	IAdministrativeCapabilityService capabilities,
	IPermissionResolver resolver,
	IAccountClaimsInvalidator invalidator,
	IMediator mediator,
	Lazy<IEventService>? events) : IRoleManagementService
{
	/// <summary>Without the event service: no role change raises <c>ROLE`ASSIGN</c> or <c>ROLE`UNASSIGN</c>. Kept for plugins built against it.</summary>
	public RoleManagementService(IRoleRegistryService registry, IAccountService accounts, IAdministrativeCapabilityService capabilities,
		IPermissionResolver resolver, IAccountClaimsInvalidator invalidator, IMediator mediator)
		: this(registry, accounts, capabilities, resolver, invalidator, mediator, null)
	{
	}

	/// <summary>Validation and the write it guards run one at a time, so two changes cannot both pass a stale check.</summary>
	private readonly SemaphoreSlim _gate = new(1, 1);

	[GeneratedRegex("^#[0-9a-fA-F]{6}$")]
	private static partial Regex ColorPattern();

	/// <summary>The longest description a custom permission may carry.</summary>
	public const int MaxDescriptionLength = 200;

	public Task<RoleOutcome<SharpRole>> SaveRoleAsync(RoleActor actor, RoleDraft draft, CancellationToken ct = default)
		=> Gated(async () => await SaveCoreAsync(actor, draft, ct), ct);

	public Task<RoleOutcome<SharpRole>> EditRoleAsync(RoleActor actor, string slug, Func<SharpRole, RoleDraft> change, CancellationToken ct = default)
		=> Gated(async () => await registry.GetRoleAsync(slug, ct) switch
		{
			SharpRole role => await SaveCoreAsync(actor, change(role) with { Slug = role.Slug }, ct),
			_ => Refuse<SharpRole>(RoleRefusalKind.NotFound, $"No role named '{slug}'.")
		}, ct);

	public Task<RoleOutcome<Success>> DeleteRoleAsync(RoleActor actor, string slug, CancellationToken ct = default)
		=> Gated(async () =>
		{
			if (await registry.GetRoleAsync(slug, ct) is not SharpRole role)
				return Refuse<Success>(RoleRefusalKind.NotFound, $"No role named '{slug}'.");
			if (role.IsSystem)
				return Refuse<Success>(RoleRefusalKind.Invalid, $"{role.Name} is a system role and cannot be deleted.");
			var me = (await ActorGrantsAsync(actor, ct)).Context;
			if (Unauthorized(me) is { } refusal) return refusal;
			if (!RoleHierarchy.Outranks(me, role.Priority)) return NotBelow<Success>(role, me);
			if (PermissionResolver.StateOf(role.Permissions, PortalPermission.ProtectRole) == PermissionState.Allow
				&& !RoleHierarchy.CanGrant(HeldAmong(me, []), PortalPermission.ProtectRole))
				return Refuse<Success>(RoleRefusalKind.Forbidden, $"{role.Name} is guarded; only #1 can delete it.");

			var holders = await registry.GetAccountIdsForRoleAsync(role.Slug);
			foreach (var holder in holders)
				await registry.RemoveRoleFromAccountAsync(holder, role.Slug);
			foreach (var number in await registry.GetObjectsForRoleAsync(role.Slug, ct))
				await registry.RemoveRoleFromObjectAsync(number, role.Slug);
			await registry.RemoveRoleAsync(role.Slug);
			foreach (var holder in holders)
				await invalidator.InvalidateAsync(holder, ct);
			await mediator.Send(new InvalidateGrantsCommand(null), ct);
			return new Success();
		}, ct);

	public Task<RoleOutcome<CustomPermission>> DefinePermissionAsync(RoleActor actor, string scope, string category, string description, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var name = scope.Trim().ToLowerInvariant();
			if (!CustomPermissions.IsValidName(name))
				return Refuse<CustomPermission>(RoleRefusalKind.Invalid, PortalPermission.IsKnown(name)
					? $"{name} is a built-in permission."
					: $"A custom permission is two or more parts joined by '.', each of lowercase letters, digits or '_', such as scene.close; at most {CustomPermissions.MaxNameLength} characters, and not under {string.Join(", ", CustomPermissions.ReservedPrefixes)}.");
			var text = description.Trim();
			if (text.Length > MaxDescriptionLength)
				return Refuse<CustomPermission>(RoleRefusalKind.Invalid, $"A description is at most {MaxDescriptionLength} characters.");
			if (Unauthorized((await ActorGrantsAsync(actor, ct)).Context) is { } refusal) return refusal;
			if (await FindCategoryAsync(CategoryKind.Permission, category, ct) is not { } group) return MissingCategory(CategoryKind.Permission, category);

			var existing = (await registry.GetCustomPermissionsAsync(ct)).FirstOrDefault(p => p.Scope == name);
			var permission = new CustomPermission(name, group.Name, text, existing?.CreatedAt ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
			await registry.UpsertCustomPermissionAsync(permission);
			await mediator.Send(new InvalidateGrantsCommand(null), ct);
			return permission;
		}, ct);

	public Task<RoleOutcome<Success>> RemovePermissionAsync(RoleActor actor, string scope, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var name = scope.Trim().ToLowerInvariant();
			if ((await registry.GetCustomPermissionsAsync(ct)).All(p => p.Scope != name))
				return Refuse<Success>(RoleRefusalKind.NotFound, PortalPermission.IsKnown(name)
					? $"{name} is a built-in permission and cannot be removed."
					: $"No custom permission named '{name}'.");
			var me = (await ActorGrantsAsync(actor, ct)).Context;
			if (Unauthorized(me) is { } refusal) return refusal;
			if (!RoleHierarchy.CanGrant(HeldAmong(me, []), name))
				return Refuse<Success>(RoleRefusalKind.Forbidden, $"You cannot remove a permission you could not grant: {name}.");

			await registry.RemoveCustomPermissionAsync(name);
			await mediator.Send(new InvalidateGrantsCommand(null), ct);
			return new Success();
		}, ct);

	public Task<RoleOutcome<RoleCategory>> CreateCategoryAsync(RoleActor actor, CategoryKind kind, string name, string description, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var trimmed = name.Trim();
			if (!Categories.IsValidName(trimmed)) return Refuse<RoleCategory>(RoleRefusalKind.Invalid, Categories.NameRule);
			if (CategoryDescription(description) is not { } text) return DescriptionRefusal();
			if (Unauthorized((await ActorGrantsAsync(actor, ct)).Context) is { } refusal) return refusal;
			if (await FindCategoryAsync(kind, trimmed, ct) is { } taken)
				return Refuse<RoleCategory>(RoleRefusalKind.Invalid, $"There is already a {Categories.Noun(kind)} named {taken.Name}.");

			var category = new RoleCategory(trimmed, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
			await registry.UpsertCategoryAsync(kind, category);
			return category;
		}, ct);

	public Task<RoleOutcome<RoleCategory>> DescribeCategoryAsync(RoleActor actor, CategoryKind kind, string name, string description, CancellationToken ct = default)
		=> Gated(async () =>
		{
			if (CategoryDescription(description) is not { } text) return DescriptionRefusal();
			if (Unauthorized((await ActorGrantsAsync(actor, ct)).Context) is { } refusal) return refusal;
			if (await FindCategoryAsync(kind, name, ct) is not { } existing) return NoSuchCategory(kind, name);

			var category = existing with { Description = text };
			await registry.UpsertCategoryAsync(kind, category);
			return category;
		}, ct);

	public Task<RoleOutcome<RoleCategory>> RenameCategoryAsync(RoleActor actor, CategoryKind kind, string name, string newName, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var trimmed = newName.Trim();
			if (!Categories.IsValidName(trimmed)) return Refuse<RoleCategory>(RoleRefusalKind.Invalid, Categories.NameRule);
			if (Unauthorized((await ActorGrantsAsync(actor, ct)).Context) is { } refusal) return refusal;
			if (await FindCategoryAsync(kind, name, ct) is not { } existing) return NoSuchCategory(kind, name);
			if (await FindCategoryAsync(kind, trimmed, ct) is { } taken && !string.Equals(taken.Name, existing.Name, StringComparison.OrdinalIgnoreCase))
				return Refuse<RoleCategory>(RoleRefusalKind.Invalid, $"There is already a {Categories.Noun(kind)} named {taken.Name}.");

			var category = existing with { Name = trimmed };
			await registry.RenameCategoryAsync(kind, existing.Name, category);
			await mediator.Send(new InvalidateGrantsCommand(null), ct);
			return category;
		}, ct);

	public Task<RoleOutcome<Success>> DeleteCategoryAsync(RoleActor actor, CategoryKind kind, string name, CancellationToken ct = default)
		=> Gated<RoleOutcome<Success>>(async () =>
		{
			if (Unauthorized((await ActorGrantsAsync(actor, ct)).Context) is { } refusal) return refusal;
			if (await FindCategoryAsync(kind, name, ct) is not { } existing) return NoSuchCategory<Success>(kind, name);
			var members = kind == CategoryKind.Role
				? (await registry.GetRolesAsync(ct)).Where(role => InCategory(role.Category, existing)).Select(role => role.Slug).ToArray()
				: (await registry.GetCustomPermissionsAsync(ct)).Where(p => InCategory(p.Category, existing)).Select(p => p.Scope).ToArray();
			if (members.Length > 0)
				return Refuse<Success>(RoleRefusalKind.Invalid,
					$"{existing.Name} still holds {string.Join(", ", members)}. Move them to another category first.");

			await registry.RemoveCategoryAsync(kind, existing.Name);
			return new Success();
		}, ct);

	private static bool InCategory(string category, RoleCategory group)
		=> string.Equals(category, group.Name, StringComparison.OrdinalIgnoreCase);

	/// <summary>The stored category in the list <paramref name="kind"/> named <paramref name="name"/>, matched without case, or null.</summary>
	private async Task<RoleCategory?> FindCategoryAsync(CategoryKind kind, string name, CancellationToken ct)
		=> (await registry.GetCategoriesAsync(kind, ct)).FirstOrDefault(c => InCategory(name.Trim(), c));

	/// <summary>Why a role or permission cannot go in <paramref name="name"/>: there is no such category yet.</summary>
	private static RoleRefusal MissingCategory(CategoryKind kind, string name)
		=> new(RoleRefusalKind.Invalid, name.Trim().Length == 0
			? $"A {Categories.Noun(kind)} is required. See {(kind == CategoryKind.Role ? "@role" : "@permission")}/categories for the categories there are."
			: $"No {Categories.Noun(kind)} named '{name.Trim()}'. Create the category first: {(kind == CategoryKind.Role ? "@role" : "@permission")}/category/create {name.Trim()}=<description>, or the portal's Categories tab.");

	private static RoleOutcome<T> NoSuchCategory<T>(CategoryKind kind, string name)
		=> Refuse<T>(RoleRefusalKind.NotFound, $"No {Categories.Noun(kind)} named '{name.Trim()}'. See {(kind == CategoryKind.Role ? "@role" : "@permission")}/categories.");

	private static RoleOutcome<RoleCategory> NoSuchCategory(CategoryKind kind, string name) => NoSuchCategory<RoleCategory>(kind, name);

	/// <summary>A category's description trimmed, when it is present and short enough; otherwise null.</summary>
	private static string? CategoryDescription(string description)
	{
		var text = description.Trim();
		return text.Length is > 0 and <= Categories.MaxDescriptionLength && !text.Any(char.IsControl) ? text : null;
	}

	private static RoleOutcome<RoleCategory> DescriptionRefusal()
		=> Refuse<RoleCategory>(RoleRefusalKind.Invalid, $"A category needs a description of 1 to {Categories.MaxDescriptionLength} characters.");

	public Task<RoleOutcome<Success>> AssignAsync(RoleActor actor, string accountId, string slug, CancellationToken ct = default)
		=> ChangeAssignmentAsync(actor, accountId, slug, assign: true, ct);

	public Task<RoleOutcome<Success>> UnassignAsync(RoleActor actor, string accountId, string slug, CancellationToken ct = default)
		=> ChangeAssignmentAsync(actor, accountId, slug, assign: false, ct);

	public Task<RoleOutcome<Success>> SetOverridesAsync(RoleActor actor, string accountId, IReadOnlyCollection<string> scopes, PermissionState state,
		string? reach = null, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var custom = await CustomScopesAsync(ct);
			if (OverrideScopes(scopes, state, custom) is not List<string> canonical)
				return OverrideRefusal(scopes, state, custom);

			var me = (await ActorGrantsAsync(actor, ct)).Context;
			if (Unauthorized(me) is { } refusal) return refusal;
			if (await ReachAsync(reach, state, ct) is not SharpRole reached) return await ReachRefusalAsync(reach, ct);
			if (Unreachable(canonical, reached) is { } unreachable) return unreachable;
			if (await TargetAsync(actor, me, accountId, ct) is not string target)
				return await TargetRefusalAsync(actor, me, accountId, ct);
			if (state == PermissionState.Allow && Unheld(me, canonical, reached) is { } unheld) return unheld;

			foreach (var scope in canonical.Distinct())
				await registry.SetAccountOverrideAsync(target, scope, state, NoReach(reached));
			await invalidator.InvalidateAsync(target, ct);
			return new Success();
		}, ct);

	private Task<RoleOutcome<Success>> ChangeAssignmentAsync(RoleActor actor, string accountId, string slug, bool assign, CancellationToken ct)
		=> Gated(async () =>
		{
			if (await FindRoleAsync(slug, ct) is not SharpRole role)
				return Refuse<Success>(RoleRefusalKind.NotFound, $"No role named '{slug}'.");
			if (BuiltInRoles.IsImplicit(role.Slug))
				return ImplicitRole(role);
			var me = (await ActorGrantsAsync(actor, ct)).Context;
			if (Unauthorized(me) is { } refusal) return refusal;
			if (!RoleHierarchy.Outranks(me, role.Priority)) return NotBelow<Success>(role, me);
			if (assign && BeyondReach(me, role) is { } shield) return shield;
			if ((await WizardsOwnAccountAsync(actor, me, accountId, ct) ?? await TargetAsync(actor, me, accountId, ct)) is not string target)
				return await TargetRefusalAsync(actor, me, accountId, ct);
			var held = (await registry.GetRolesForAccountAsync(target, ct)).Any(r => r.Slug == role.Slug);
			if (assign) await registry.AssignRoleToAccountAsync(target, role.Slug);
			else await registry.RemoveRoleFromAccountAsync(target, role.Slug);
			await invalidator.InvalidateAsync(target, ct);
			if (held != assign) await RaiseAssignmentAsync(actor, assign, "", role.Slug, target);
			return new Success();
		}, ct);

	/// <summary>The role an assignment names: its short name or its display name, in any case.</summary>
	private async Task<Found<SharpRole>> FindRoleAsync(string name, CancellationToken ct)
	{
		var trimmed = name.Trim();
		if (await registry.GetRoleAsync(trimmed.ToLowerInvariant(), ct) is SharpRole bySlug) return bySlug;
		return (await registry.GetRolesAsync(ct)).Where(role => role.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)).ToList() switch
		{
			[var byName] => byName,
			_ => new NotFound()
		};
	}

	private static RoleOutcome<Success> ImplicitRole(SharpRole role)
		=> Refuse<Success>(RoleRefusalKind.Invalid, role.Slug switch
		{
			BuiltInRoles.EveryoneSlug => $"{role.Name} is held by everyone and is never assigned.",
			BuiltInRoles.PlayerSlug => $"{role.Name} is held by every player character that is not a guest and is never assigned.",
			_ => $"{role.Name} is held by player #1 alone and is never assigned."
		});

	public Task<RoleOutcome<Success>> AssignToObjectAsync(RoleActor actor, AnySharpObject target, string slug, CancellationToken ct = default)
		=> ChangeObjectAssignmentAsync(actor, target, slug, assign: true, ct);

	public Task<RoleOutcome<Success>> UnassignFromObjectAsync(RoleActor actor, AnySharpObject target, string slug, CancellationToken ct = default)
		=> ChangeObjectAssignmentAsync(actor, target, slug, assign: false, ct);

	private Task<RoleOutcome<Success>> ChangeObjectAssignmentAsync(RoleActor actor, AnySharpObject target, string slug, bool assign, CancellationToken ct)
		=> Gated(async () =>
		{
			if (await FindRoleAsync(slug, ct) is not SharpRole role)
				return Refuse<Success>(RoleRefusalKind.NotFound, $"No role named '{slug}'.");
			if (BuiltInRoles.IsImplicit(role.Slug))
				return ImplicitRole(role);
			var me = await ActorGrantsAsync(actor, ct);
			if (!await SharesWithOwnThingAsync(actor, me, target, role, ct))
			{
				if (Unauthorized(me.Context) is { } refusal) return refusal;
				if (!RoleHierarchy.Outranks(me.Context, role.Priority)) return NotBelow<Success>(role, me.Context);
				if (!IsWizardActingOnItself(actor, me.Context, target) && await ObjectTargetRefusalAsync(actor, me.Context, target, ct) is { } targetRefusal) return targetRefusal;
			}
			if (assign && BeyondReach(me.Context, role) is { } shield) return shield;

			var number = target.Object().Key;
			var held = (await registry.GetObjectRolesAsync(number, ct)).Contains(role.Slug);
			if (assign) await registry.AssignRoleToObjectAsync(number, role.Slug);
			else await registry.RemoveRoleFromObjectAsync(number, role.Slug);
			await ObjectChangedAsync(target, ct);
			if (held != assign) await RaiseAssignmentAsync(actor, assign, target.Object().DBRef.ToString(), role.Slug, "");
			return new Success();
		}, ct);

	public Task<RoleOutcome<Success>> SetObjectOverridesAsync(RoleActor actor, AnySharpObject target, IReadOnlyCollection<string> scopes, PermissionState state,
		string? reach = null, CancellationToken ct = default)
		=> Gated(async () =>
		{
			var custom = await CustomScopesAsync(ct);
			if (OverrideScopes(scopes, state, custom) is not List<string> canonical)
				return OverrideRefusal(scopes, state, custom);

			var me = (await ActorGrantsAsync(actor, ct)).Context;
			if (Unauthorized(me) is { } refusal) return refusal;
			if (await ReachAsync(reach, state, ct) is not SharpRole reached) return await ReachRefusalAsync(reach, ct);
			if (Unreachable(canonical, reached) is { } unreachable) return unreachable;
			var ownPowers = canonical.All(scope => GamePowers.ForScope(scope) is not null) && IsWizardActingOnItself(actor, me, target);
			if (!ownPowers && await ObjectTargetRefusalAsync(actor, me, target, ct) is { } targetRefusal) return targetRefusal;
			if (state == PermissionState.Allow && Unheld(me, canonical, reached) is { } unheld) return unheld;

			foreach (var scope in canonical.Distinct())
				await registry.SetObjectOverrideAsync(target.Object().Key, scope, state, NoReach(reached));
			await ObjectChangedAsync(target, ct);
			return new Success();
		}, ct);

	/// <summary>
	/// The role an override's reach names, or <see cref="NoReachRole"/> for no reach. NotFound when the reach names no
	/// role, or when it is given with <see cref="PermissionState.Inherit"/>, which clears the override and its reach.
	/// </summary>
	private async Task<Found<SharpRole>> ReachAsync(string? reach, PermissionState state, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(reach)) return NoReachRole;
		if (state == PermissionState.Inherit) return new NotFound();
		return await FindRoleAsync(reach, ct);
	}

	private async Task<RoleOutcome<Success>> ReachRefusalAsync(string? reach, CancellationToken ct)
		=> await FindRoleAsync(reach ?? "", ct) is SharpRole
			? Refuse<Success>(RoleRefusalKind.Invalid, "Clearing an override clears its reach too; give no reach.")
			: Refuse<Success>(RoleRefusalKind.NotFound, $"No role named '{reach?.Trim()}' to reach.");

	/// <summary>Stands for an override with no reach: it ranks above every role, so granting it needs the scope unbounded.</summary>
	private static readonly SharpRole NoReachRole = new() { Slug = "", Name = "", Priority = int.MaxValue, Permissions = new Dictionary<string, PermissionState>() };

	private static string? NoReach(SharpRole reached) => reached.Slug.Length == 0 ? null : reached.Slug;

	/// <summary>The refusal for a reach on a scope whose checks have no target to rank, or null.</summary>
	private static RoleOutcome<Success>? Unreachable(IEnumerable<string> scopes, SharpRole reached)
		=> reached.Slug.Length == 0 || scopes.All(PortalPermission.TakesReach)
			? null
			: Refuse<Success>(RoleRefusalKind.Invalid,
				$"Only {string.Join(", ", PortalPermission.ReachableScopes)} take a reach.");

	/// <summary>What the actor holds, read fresh: a game object's own grants, or the account's context.</summary>
	private async Task<ObjectGrants> ActorGrantsAsync(RoleActor actor, CancellationToken ct) => actor switch
	{
		AnySharpObject obj => await capabilities.GetObjectGrantsAsync(obj, ct),
		CapabilityActor account => ObjectGrants.FromContext(await capabilities.GetContextAsync(account, ct)),
	};

	/// <summary>The account acting, or the one the acting character is linked to.</summary>
	private async Task<string?> ActorAccountIdAsync(RoleActor actor, CancellationToken ct) => actor switch
	{
		CapabilityActor account => account.AccountId,
		AnySharpObject { IsPlayer: true } obj => (await accounts.GetAccountForCharacterAsync(obj.Object().DBRef, ct))?.Id,
		_ => null
	};

	/// <summary>The game object acting, when the actor is one or is playing one.</summary>
	private static DBRef? ActingObject(RoleActor actor) => actor switch
	{
		AnySharpObject obj => obj.Object().DBRef,
		CapabilityActor account => account.Executor,
	};

	/// <summary>
	/// PennMUSH's own-thing rule: an object may give a role it holds itself to, or take it from, a
	/// non-player object it owns.
	/// </summary>
	private static async Task<bool> SharesWithOwnThingAsync(RoleActor actor, ObjectGrants me, AnySharpObject target, SharpRole role, CancellationToken ct)
	{
		if (target.IsPlayer || ActingObject(actor) is not { } acting || !me.HoldsRole(role.Slug)) return false;
		var owner = await target.Object().Owner.WithCancellation(ct);
		return owner.Object.DBRef.Number == acting.Number;
	}

	/// <summary>
	/// A <see cref="PortalPermission.GameWizard"/> holder changing itself. As in PennMUSH a wizard may
	/// <c>@power</c> itself, so this lets it set its own power overrides, and give itself or take away
	/// any role below its highest one. Its own top role and the roles above it stay out of reach.
	/// </summary>
	private bool IsWizardActingOnItself(RoleActor actor, PermissionContext me, AnySharpObject target)
		=> ActingObject(actor) is { } acting && acting.Number == target.Object().Key && IsWizard(me);

	/// <summary>
	/// The actor's own account's canonical id when the actor holds <see cref="PortalPermission.GameWizard"/>
	/// and <paramref name="accountId"/> is that account, else null: a wizard may change its own account's
	/// roles as it may its own (<see cref="IsWizardActingOnItself"/>).
	/// </summary>
	private async Task<string?> WizardsOwnAccountAsync(RoleActor actor, PermissionContext me, string accountId, CancellationToken ct)
	{
		if (!IsWizard(me) || await accounts.GetByIdAsync(accountId, ct) is not { Id: { } id }) return null;
		return id == await ActorAccountIdAsync(actor, ct) ? id : null;
	}

	private bool IsWizard(PermissionContext me) => resolver.Resolve(me).Contains(PortalPermission.GameWizard);

	/// <summary>Why the actor may not change <paramref name="target"/>'s roles or overrides, or null when it may.</summary>
	private async Task<RoleOutcome<Success>?> ObjectTargetRefusalAsync(RoleActor actor, PermissionContext me, AnySharpObject target, CancellationToken ct)
	{
		if (me.IsOwner) return null;
		if (ActingObject(actor) is { } acting && acting.Number == target.Object().Key)
			return Refuse<Success>(RoleRefusalKind.Forbidden, "You cannot change your own roles or permissions.");
		var theirs = (await capabilities.GetObjectGrantsAsync(target, ct)).Context;
		return theirs.IsOwner || !RoleHierarchy.Outranks(me, theirs.TopPriority)
			? Refuse<Success>(RoleRefusalKind.Forbidden, $"{target.Object().Name}'s highest role is not below yours ({me.TopPriority}).")
			: null;
	}

	/// <summary>
	/// <c>ROLE`ASSIGN</c> / <c>ROLE`UNASSIGN</c>, raised only when the assignment changed, so assigning a role already held
	/// (or removing one not held) tells softcode nothing. One of <paramref name="objid"/> and <paramref name="accountId"/> is
	/// set: the object the role was given to or taken from, or the account, named by its <c>#acct:&lt;key&gt;</c>.
	/// </summary>
	private async Task RaiseAssignmentAsync(RoleActor actor, bool assign, string objid, string slug, string accountId)
	{
		if (events is not null)
			await events.Value.TriggerEventAsync(assign switch { true => SharpEvents.RoleAssign, false => SharpEvents.RoleUnassign },
				ActingObject(actor), objid, slug, AccountHolders.RefOf(accountId));
	}

	/// <summary>Expires the object's cached grants and, for a linked character, its account's portal claims.</summary>
	private async Task ObjectChangedAsync(AnySharpObject target, CancellationToken ct)
	{
		await mediator.Send(new InvalidateGrantsCommand(target.Object().Key), ct);
		if (target.IsPlayer && await accounts.GetAccountForCharacterAsync(target.Object().DBRef, ct) is { Id: { } accountId })
			await invalidator.InvalidateAsync(accountId, ct);
	}

	/// <summary>The custom permissions the world defines, by scope.</summary>
	private async Task<IReadOnlySet<string>> CustomScopesAsync(CancellationToken ct)
		=> (await registry.GetCustomPermissionsAsync(ct)).Select(p => p.Scope).ToHashSet(StringComparer.OrdinalIgnoreCase);

	/// <summary>The stored spelling of a built-in or custom permission, or null for neither.</summary>
	private static string? Canonical(string scope, IReadOnlySet<string> custom)
		=> PortalPermission.Canonical(scope) ?? (custom.Contains(scope) ? scope.ToLowerInvariant() : null);

	/// <summary>The stored spelling of a pattern of custom permissions, which only a role may set, or null for anything else.</summary>
	private static string? Pattern(string scope)
		=> scope.ToLowerInvariant() is var lower && CustomPermissions.IsValidPattern(lower) ? lower : null;

	/// <summary>The catalog spelling of each scope when every one may be overridden, else null.</summary>
	private static List<string>? OverrideScopes(IReadOnlyCollection<string> scopes, PermissionState state, IReadOnlySet<string> custom)
	{
		if (scopes.Count == 0 || !Enum.IsDefined(state)) return null;
		var canonical = new List<string>();
		foreach (var scope in scopes)
		{
			if (Canonical(scope, custom) is not { } known || known == PortalPermission.Administrator) return null;
			canonical.Add(known);
		}

		return canonical;
	}

	/// <summary>Why <see cref="OverrideScopes"/> refused.</summary>
	private static RoleOutcome<Success> OverrideRefusal(IReadOnlyCollection<string> scopes, PermissionState state, IReadOnlySet<string> custom)
	{
		if (scopes.Count == 0)
			return Refuse<Success>(RoleRefusalKind.Invalid, "Name at least one permission.");
		if (!Enum.IsDefined(state))
			return Refuse<Success>(RoleRefusalKind.Invalid, "Unknown permission state.");
		if (scopes.Select(Pattern).FirstOrDefault(found => found is not null) is { } pattern)
			return Refuse<Success>(RoleRefusalKind.Invalid, $"{pattern} is a pattern, which only a role can set. An override names one permission.");
		var bad = scopes.First(scope => Canonical(scope, custom) is not { } known || known == PortalPermission.Administrator);
		return Canonical(bad, custom) is null
			? Refuse<Success>(RoleRefusalKind.Invalid, $"Unknown permission '{bad}'.")
			: Refuse<Success>(RoleRefusalKind.Invalid, "administrator comes only from a role; it cannot be set as an override.");
	}

	/// <summary>
	/// What <paramref name="me"/> holds, with the guard passes among <paramref name="scopes"/> resolved too: a pass is
	/// held only when resolved for its role, and the role may not exist yet (a role created with its own pass). God's
	/// pass is resolved always: holding it is how <see cref="RoleHierarchy.CanGrant"/> knows the owner.
	/// </summary>
	/// <remarks>
	/// A scope that takes a reach is held only as far as the actor holds it against a target ranked
	/// <paramref name="rank"/>; by default above every role, so an Allow held up to one role does not count as held
	/// for a grant with no reach, through an override or a role.
	/// </remarks>
	private IReadOnlySet<string> HeldAmong(PermissionContext me, IEnumerable<string> scopes, int rank = int.MaxValue)
	{
		var held = resolver.Resolve(me with
		{
			ControlScopes = me.ControlScopes.Concat(scopes.Where(PortalPermission.IsControlRole))
				.Append(PortalPermission.ControlRole(BuiltInRoles.GodSlug)).ToHashSet(StringComparer.OrdinalIgnoreCase)
		});
		if (!me.HasReaches || me.IsOwner) return held;
		var ranked = new HashSet<string>(held, StringComparer.Ordinal);
		foreach (var scope in PortalPermission.ReachableScopes)
		{
			if (resolver.Allows(me, scope, rank)) ranked.Add(scope);
			else ranked.Remove(scope);
		}

		return ranked;
	}

	/// <summary>
	/// The refusal for giving a guarded role whose guard the actor does not pass, or null: its holder would be out of
	/// the actor's reach, so a wizard could shield itself or anyone else from its peers with a role only #1 made.
	/// </summary>
	private RoleOutcome<Success>? BeyondReach(PermissionContext me, SharpRole role)
	{
		if (PermissionResolver.StateOf(role.Permissions, PortalPermission.ProtectRole) != PermissionState.Allow) return null;
		var pass = PortalPermission.ControlRole(role.Slug);
		return RoleHierarchy.CanGrant(HeldAmong(me, [pass]), pass)
			? null
			: Refuse<Success>(RoleRefusalKind.Forbidden, $"{role.Name} guards its holders and you do not pass its guard, so you cannot give it.");
	}

	/// <summary>
	/// The refusal for allowing scopes the actor may not grant, or null when it may grant them all. The override reaches
	/// <paramref name="reached"/>: an actor whose own overrides have a reach must hold each scope at that rank, so an
	/// override held up to one role cannot grant one that reaches higher.
	/// </summary>
	private RoleOutcome<Success>? Unheld(PermissionContext me, IEnumerable<string> scopes, SharpRole reached)
	{
		var asked = scopes.ToArray();
		var held = HeldAmong(me, asked, reached.Priority);
		var unheld = asked.Where(scope => !RoleHierarchy.CanGrant(held, scope)).ToArray();
		return unheld.Length > 0
			? Refuse<Success>(RoleRefusalKind.Forbidden, $"You cannot grant what you do not hold: {string.Join(", ", unheld)}.")
			: null;
	}

	/// <summary>
	/// The refusal for moving a role from <paramref name="before"/> to a higher <paramref name="after"/> while an override's
	/// reach names it, unless the actor holds that permission at the new rank. A reach reads its role's priority when it
	/// is checked, so raising the role widens every such override as granting a wider one would; a role made again under
	/// a deleted one's slug raises it from nothing.
	/// </summary>
	private async Task<RoleOutcome<SharpRole>?> WidenedReachAsync(PermissionContext me, string slug, int before, int after,
		CancellationToken ct)
	{
		if (after <= before) return null;
		foreach (var scope in PortalPermission.ReachableScopes)
		{
			var holders = await registry.GetOverridesOfAsync(scope, ct);
			var named = holders.AccountReaches.Values.Concat(holders.ObjectReaches.Values)
				.Any(reach => string.Equals(reach, slug, StringComparison.OrdinalIgnoreCase));
			if (named && !RoleHierarchy.CanGrant(HeldAmong(me, [scope], after), scope))
				return Refuse<SharpRole>(RoleRefusalKind.Forbidden,
					$"Overrides of {scope} reach {slug}; raising it to priority {after} widens them past what you hold.");
		}

		return null;
	}

	private async Task<RoleOutcome<SharpRole>> SaveCoreAsync(RoleActor actor, RoleDraft draft, CancellationToken ct)
	{
		var slug = draft.Slug.Trim();
		if (!RoleNames.IsValidShortName(slug))
			return Refuse<SharpRole>(RoleRefusalKind.Invalid, RoleNames.ShortNameRule);
		var name = draft.Name.Trim();
		if (name.Length > 0 && !RoleNames.IsValidDisplayName(name))
			return Refuse<SharpRole>(RoleRefusalKind.Invalid, RoleNames.DisplayNameRule);
		if (await FindCategoryAsync(CategoryKind.Role, draft.Category, ct) is not { } category) return MissingCategory(CategoryKind.Role, draft.Category);
		var color = string.IsNullOrWhiteSpace(draft.Color) ? null : draft.Color.Trim();
		if (color is not null && !ColorPattern().IsMatch(color))
			return Refuse<SharpRole>(RoleRefusalKind.Invalid, "A role colour is a hex colour such as #5aa9ff.");
		var existing = await registry.GetRoleAsync(slug, ct) is SharpRole found ? found : null;
		var permissions = new Dictionary<string, PermissionState>();
		var custom = await CustomScopesAsync(ct);
		foreach (var (scope, state) in draft.Permissions)
		{
			// A permission the role already held that no longer exists is dropped, so the role stays editable.
			if ((Canonical(scope, custom) ?? Pattern(scope)) is not { } canonical)
			{
				if (existing?.Permissions.ContainsKey(scope) == true) continue;
				return Refuse<SharpRole>(RoleRefusalKind.Invalid, $"Unknown permission '{scope}'.");
			}
			if (!Enum.IsDefined(state))
				return Refuse<SharpRole>(RoleRefusalKind.Invalid, "Unknown permission state.");
			if (state != PermissionState.Inherit) permissions[canonical] = state;
		}

		if (draft.Limits is { } proposed && LimitRefusal(slug, proposed) is { } badLimit) return Refuse<SharpRole>(RoleRefusalKind.Invalid, badLimit);

		var me = (await ActorGrantsAsync(actor, ct)).Context;
		if (Unauthorized(me) is { } refusal) return refusal;
		if (existing is { IsSystem: true } && existing.Priority != draft.Priority)
			return Refuse<SharpRole>(RoleRefusalKind.Invalid, $"{existing.Name} is a system role and keeps priority {existing.Priority}.");
		if (existing is not null && !RoleHierarchy.Outranks(me, existing.Priority)) return NotBelow<SharpRole>(existing, me);
		if (!RoleHierarchy.Outranks(me, draft.Priority))
			return Refuse<SharpRole>(RoleRefusalKind.Forbidden,
				$"Priority {draft.Priority} is not below your highest role ({me.TopPriority}).");
		var unheld = RoleHierarchy.UnheldGrants(existing?.Permissions ?? new Dictionary<string, PermissionState>(), permissions,
			HeldAmong(me, permissions.Keys));
		if (unheld.FirstOrDefault(CustomPermissions.IsValidPattern) is { } pattern)
			return Refuse<SharpRole>(RoleRefusalKind.Forbidden, $"Only a wizard can allow {pattern}, because it covers permissions added later too.");
		if (unheld.Count > 0)
			return Refuse<SharpRole>(RoleRefusalKind.Forbidden, $"You cannot grant what you do not hold: {string.Join(", ", unheld)}.");
		if (await WidenedReachAsync(me, slug, existing?.Priority ?? int.MinValue, draft.Priority, ct) is { } widened) return widened;

		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		var role = new SharpRole
		{
			Id = existing?.Id,
			Slug = slug,
			Name = name.Length > 0 ? name : existing?.Name ?? slug,
			Category = category.Name,
			Color = color,
			Priority = draft.Priority,
			IsSystem = existing?.IsSystem ?? false,
			Permissions = permissions,
			Limits = new Dictionary<string, uint>(draft.Limits ?? existing?.Limits ?? [], StringComparer.OrdinalIgnoreCase),
			CreatedAt = existing?.CreatedAt ?? now,
			UpdatedAt = now
		};
		await registry.UpsertRoleAsync(role);
		foreach (var holder in await registry.GetAccountIdsForRoleAsync(role.Slug))
			await invalidator.InvalidateAsync(holder, ct);
		await mediator.Send(new InvalidateGrantsCommand(null), ct);
		return role;
	}

	/// <summary>
	/// Why a role may not carry <paramref name="limits"/>, or null when it may. The roles nobody is assigned take none:
	/// what they would set for everyone is the game's own <c>@config</c> options.
	/// </summary>
	private static string? LimitRefusal(string slug, IReadOnlyDictionary<string, uint> limits)
	{
		if (limits.Count > 0 && BuiltInRoles.IsImplicit(slug))
			return $"Everyone's limits are the game's options: see @config {ThrottleLimits.NameOf(ThrottleLimit.InputLimit)}. Set a limit on a role you assign.";
		foreach (var (name, value) in limits)
		{
			if (!ThrottleLimits.TryParseName(name, out var limit))
				return ThrottleLimits.UnknownName(name);
			if (!ThrottleLimits.IsValid(limit, value)) return ThrottleLimits.ValueRule(limit);
		}

		return null;
	}

	/// <summary>The target account's canonical id when the actor may change it, else null.</summary>
	private async Task<string?> TargetAsync(RoleActor actor, PermissionContext me, string accountId, CancellationToken ct)
	{
		var account = await accounts.GetByIdAsync(accountId, ct);
		if (account?.Id is null) return null;
		if (me.IsOwner) return account.Id;
		if (account.Id == await ActorAccountIdAsync(actor, ct)) return null;
		var target = await capabilities.GetContextAsync(new CapabilityActor(account.Id), ct);
		return target.IsOwner || !RoleHierarchy.Outranks(me, target.TopPriority) ? null : account.Id;
	}

	private async Task<RoleOutcome<Success>> TargetRefusalAsync(RoleActor actor, PermissionContext me, string accountId, CancellationToken ct)
	{
		var account = await accounts.GetByIdAsync(accountId, ct);
		if (account?.Id is null) return Refuse<Success>(RoleRefusalKind.NotFound, "No such account.");
		if (account.Id == await ActorAccountIdAsync(actor, ct)) return Refuse<Success>(RoleRefusalKind.Forbidden, "You cannot change your own roles or permissions.");
		return Refuse<Success>(RoleRefusalKind.Forbidden,
			$"{account.Username}'s highest role is not below yours ({me.TopPriority}).");
	}

	private RoleRefusal? Unauthorized(PermissionContext me)
		=> resolver.Resolve(me).Contains(PortalPermission.RolesAdmin)
			? null
			: new RoleRefusal(RoleRefusalKind.Forbidden, $"Changing roles needs the {PortalPermission.RolesAdmin} permission.");

	private static RoleOutcome<T> NotBelow<T>(SharpRole role, PermissionContext me)
		=> new RoleRefusal(RoleRefusalKind.Forbidden,
			$"{role.Name} (priority {role.Priority}) is not below your highest role ({me.TopPriority}).");

	private static RoleOutcome<T> Refuse<T>(RoleRefusalKind kind, string message) => new RoleRefusal(kind, message);

	private async Task<T> Gated<T>(Func<Task<T>> work, CancellationToken ct)
	{
		await _gate.WaitAsync(ct);
		try { return await work(); }
		finally { _gate.Release(); }
	}
}
