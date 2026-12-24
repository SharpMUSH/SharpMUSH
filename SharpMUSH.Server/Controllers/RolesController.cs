using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Roles, account assignments and per-account overrides (Discord-style; see
/// <see cref="PermissionResolver"/>). Every change goes through <see cref="IRoleManagementService"/>,
/// the same rules <c>@role</c> applies in the game.
///
/// Routes (all but <c>effective</c> require the <see cref="PortalPermission.RolesAdmin"/> policy):
///   GET    /api/roles/effective                         — the caller's permissions and why
///   GET    /api/roles                                   — list roles (priority-desc)
///   POST   /api/roles                                   — create or update a role
///   DELETE /api/roles/{slug}                            — remove a role (non-system only)
///   GET    /api/roles/account?username={username}       — an account's assigned roles and overrides
///   POST   /api/roles/account/{key}/{slug}              — assign a role to an account
///   DELETE /api/roles/account/{key}/{slug}              — remove a role from an account
///   PUT    /api/roles/account/{key}/overrides           — set one per-account override
///   POST   /api/roles/object/{dbref}/{slug}?created=    — assign a role to one game object, such as a character
///   DELETE /api/roles/object/{dbref}/{slug}?created=    — remove a role from one game object
///   GET    /api/roles/permissions                       — the custom permissions the game defines
///   PUT    /api/roles/permissions                       — define one, or change its description
///   DELETE /api/roles/permissions/{scope}               — remove one and every setting of it
///   GET    /api/roles/categories                        — the categories of roles and permissions
///   POST   /api/roles/categories                        — create one
///   PUT    /api/roles/categories/{name}                 — change its description, or rename it
///   DELETE /api/roles/categories/{name}                 — delete one that holds nothing
/// </summary>
[ApiController]
[Route("api/roles")]
[Authorize]
public class RolesController(
	IRoleRegistryService roles,
	IAccountService accounts,
	IAdministrativeCapabilityService capabilities,
	IRoleManagementService management,
	IMediator mediator) : ControllerBase
{
	public record RoleDto(
		string Slug,
		string Name,
		string Category,
		string? Color,
		int Priority,
		bool IsSystem,
		Dictionary<string, string> Permissions,
		long CreatedAt,
		long UpdatedAt)
	{
		/// <summary>The input and output limits the role sets, by name, 0 for no limit; null in a save leaves them as they are.</summary>
		public Dictionary<string, uint>? Limits { get; init; }
	}

	/// <summary><see cref="AccountKey"/> is the account's id without its collection, the form the
	/// account routes take: an id's <c>/</c> never matches a route segment, escaped or not.</summary>
	public record AccountRolesDto(
		string AccountKey,
		string Username,
		string? Email,
		string Status,
		string[] RoleSlugs,
		Dictionary<string, string> Overrides,
		Dictionary<string, string> Reaches);

	/// <summary>One override to set. <see cref="Reach"/> names the role bounding the targets it applies to, or is null for every target.</summary>
	public record OverrideDto(string Scope, string State, string? Reach = null);

	public record CustomPermissionDto(string Scope, string Category, string Description);

	public record CategoryDto(string Name, string Description);

	[HttpGet("effective")]
	public async Task<IActionResult> Effective()
	{
		var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
		if (id is null) return Forbid();
		return Ok(await capabilities.ExplainAsync(new(id)));
	}

	[HttpGet]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<ActionResult<IReadOnlyList<RoleDto>>> List()
	{
		var all = await roles.GetRolesAsync();
		return Ok(all.Select(ToDto).ToList());
	}

	[HttpPost]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> Upsert([FromBody] RoleDto dto)
	{
		if (Actor() is not { } actor) return Forbid();
		if (dto.Permissions is null) return BadRequest(new { error = "Permissions are required." });
		var permissions = new Dictionary<string, PermissionState>();
		foreach (var (scope, value) in dto.Permissions)
		{
			if (!Enum.TryParse<PermissionState>(value, true, out var state) || !Enum.IsDefined(state))
				return BadRequest(new { error = $"Invalid permission state: {value}" });
			permissions[scope] = state;
		}

		var draft = new RoleDraft(dto.Slug ?? string.Empty, dto.Name ?? string.Empty, dto.Category ?? string.Empty, dto.Color, dto.Priority, permissions) { Limits = dto.Limits };
		return await management.SaveRoleAsync(actor, draft, HttpContext.RequestAborted) switch
		{
			SharpRole role => Ok(ToDto(role)),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	[HttpDelete("{slug}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> Delete(string slug)
	{
		if (Actor() is not { } actor) return Forbid();
		return await management.DeleteRoleAsync(actor, slug, HttpContext.RequestAborted) switch
		{
			Success => Ok(new { deleted = true }),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	[HttpGet("account")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<ActionResult<AccountRolesDto>> GetAccountRoles([FromQuery] string username)
	{
		var account = await accounts.GetByUsernameAsync(username);
		if (account?.Id is null)
		{
			return NotFound();
		}

		var assigned = await roles.GetRolesForAccountAsync(account.Id);
		var overrides = await roles.GetAccountOverridesAsync(account.Id);
		var reaches = await roles.GetAccountReachesAsync(account.Id);
		return Ok(new AccountRolesDto(
			KeyOf(account.Id),
			account.Username,
			account.Email,
			account.Status.ToString(),
			assigned.Select(r => r.Slug).ToArray(),
			overrides.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToString()),
			reaches.Where(kvp => overrides.ContainsKey(kvp.Key)).ToDictionary(kvp => kvp.Key, kvp => kvp.Value)));
	}

	[HttpPost("account/{key}/{slug}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	[SuppressMessage("Security", "cs/cleartext-storage-of-sensitive-information", Justification = "key is a public database identity used for account-role foreign keys, not a credential or token.")]
	public async Task<IActionResult> AssignRole(string key, string slug)
	{
		if (Actor() is not { } actor) return Forbid();
		return await management.AssignAsync(actor, FullId(key), slug, HttpContext.RequestAborted) switch
		{
			Success => Ok(),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	[HttpDelete("account/{key}/{slug}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	[SuppressMessage("Security", "cs/cleartext-storage-of-sensitive-information", Justification = "key is a public database identity used for account-role foreign keys, not a credential or token.")]
	public async Task<IActionResult> RemoveRole(string key, string slug)
	{
		if (Actor() is not { } actor) return Forbid();
		return await management.UnassignAsync(actor, FullId(key), slug, HttpContext.RequestAborted) switch
		{
			Success => Ok(),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	[HttpPut("account/{key}/overrides")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	[SuppressMessage("Security", "cs/cleartext-storage-of-sensitive-information", Justification = "key is a public database identity used for account-role foreign keys, not a credential or token.")]
	public async Task<IActionResult> SetOverride(string key, [FromBody] OverrideDto dto)
	{
		if (Actor() is not { } actor) return Forbid();
		if (!Enum.TryParse<PermissionState>(dto.State, true, out var state) || !Enum.IsDefined(state))
			return BadRequest(new { error = $"Invalid permission state: {dto.State}" });
		return await management.SetOverridesAsync(actor, FullId(key), [dto.Scope], state, dto.Reach, HttpContext.RequestAborted) switch
		{
			Success => Ok(),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	/// <summary>
	/// Assigns a role to the object <paramref name="dbref"/> alone, as <c>@role/assign</c> does: a character holds it
	/// without the rest of its account's characters. <paramref name="created"/>, the creation time the page showed,
	/// refuses a number reused since.
	/// </summary>
	[HttpPost("object/{dbref:int}/{slug}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> AssignObjectRole(int dbref, string slug, [FromQuery] long? created)
		=> await ChangeObjectRoleAsync(dbref, created, (actor, target, ct) => management.AssignToObjectAsync(actor, target, slug, ct));

	/// <summary>Removes a role the object <paramref name="dbref"/> holds itself; one it holds through its account stays.</summary>
	[HttpDelete("object/{dbref:int}/{slug}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> RemoveObjectRole(int dbref, string slug, [FromQuery] long? created)
		=> await ChangeObjectRoleAsync(dbref, created, (actor, target, ct) => management.UnassignFromObjectAsync(actor, target, slug, ct));

	private async Task<IActionResult> ChangeObjectRoleAsync(int dbref, long? created,
		Func<RoleActor, AnySharpObject, CancellationToken, Task<RoleOutcome<Success>>> change)
	{
		if (Actor() is not { } actor) return Forbid();
		var ct = HttpContext.RequestAborted;
		if (await mediator.Send(new GetObjectNodeQuery(new DBRef(dbref)), ct) is not AnySharpObject target)
			return NotFound(new { error = $"There is no #{dbref}." });
		if (created is { } stamp && target.Object().CreationTime != stamp)
			return Conflict(new { error = $"#{dbref} is now a different object. Reload and try again." });
		return await change(actor, target, ct) switch
		{
			Success => Ok(),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	/// <summary>
	/// The custom permissions, for the role editor and for the wiki requirement pickers: a wiki.admin holder
	/// who cannot manage roles still chooses among them.
	/// </summary>
	[HttpGet("permissions")]
	public async Task<ActionResult<IReadOnlyList<CustomPermission>>> ListPermissions()
	{
		var ct = HttpContext.RequestAborted;
		if (Actor() is not { } actor
			|| !(await capabilities.AuthorizeAsync(actor, PortalPermission.RolesAdmin, ct)
				|| await capabilities.AuthorizeAsync(actor, PortalPermission.WikiAdmin, ct)))
			return Forbid();
		return Ok(await roles.GetCustomPermissionsAsync(ct));
	}

	[HttpPut("permissions")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> DefinePermission([FromBody] CustomPermissionDto dto)
	{
		if (Actor() is not { } actor) return Forbid();
		return await management.DefinePermissionAsync(actor, dto.Scope ?? string.Empty, dto.Category ?? string.Empty, dto.Description ?? string.Empty, HttpContext.RequestAborted) switch
		{
			CustomPermission permission => Ok(permission),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	[HttpDelete("permissions/{scope}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> RemovePermission(string scope)
	{
		if (Actor() is not { } actor) return Forbid();
		return await management.RemovePermissionAsync(actor, scope, HttpContext.RequestAborted) switch
		{
			Success => Ok(new { deleted = true }),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	/// <summary>The category list <paramref name="kind"/> (<c>role</c> or <c>permission</c>).</summary>
	[HttpGet("categories/{kind}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<ActionResult<IReadOnlyList<RoleCategory>>> ListCategories(string kind)
		=> ParseKind(kind) is { } list
			? Ok(await roles.GetCategoriesAsync(list, HttpContext.RequestAborted))
			: NotFound();

	[HttpPost("categories/{kind}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> CreateCategory(string kind, [FromBody] CategoryDto dto)
	{
		if (Actor() is not { } actor) return Forbid();
		if (ParseKind(kind) is not { } list) return NotFound();
		return await management.CreateCategoryAsync(actor, list, dto.Name ?? string.Empty, dto.Description ?? string.Empty, HttpContext.RequestAborted) switch
		{
			RoleCategory category => Ok(category),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	/// <summary>Sets the description, then the name when <see cref="CategoryDto.Name"/> differs from the route's.</summary>
	[HttpPut("categories/{kind}/{name}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> UpdateCategory(string kind, string name, [FromBody] CategoryDto dto)
	{
		if (Actor() is not { } actor) return Forbid();
		if (ParseKind(kind) is not { } list) return NotFound();
		var ct = HttpContext.RequestAborted;
		if (await management.DescribeCategoryAsync(actor, list, name, dto.Description ?? string.Empty, ct) is RoleRefusal refusal)
			return Refused(refusal);
		var newName = dto.Name?.Trim() ?? string.Empty;
		if (newName.Length == 0 || newName == name.Trim()) return Ok();
		return await management.RenameCategoryAsync(actor, list, name, newName, ct) switch
		{
			RoleCategory category => Ok(category),
			RoleRefusal renameRefusal => Refused(renameRefusal)
		};
	}

	[HttpDelete("categories/{kind}/{name}")]
	[Authorize(Policy = PortalPermission.RolesAdmin)]
	public async Task<IActionResult> DeleteCategory(string kind, string name)
	{
		if (Actor() is not { } actor) return Forbid();
		if (ParseKind(kind) is not { } list) return NotFound();
		return await management.DeleteCategoryAsync(actor, list, name, HttpContext.RequestAborted) switch
		{
			Success => Ok(new { deleted = true }),
			RoleRefusal refusal => Refused(refusal)
		};
	}

	/// <summary>The category list a route names: <c>role</c> or <c>permission</c>.</summary>
	private static CategoryKind? ParseKind(string kind) => kind.ToLowerInvariant() switch
	{
		"role" => CategoryKind.Role,
		"permission" => CategoryKind.Permission,
		_ => null
	};

	private static string FullId(string key) => $"node_accounts/{key}";
	private static string KeyOf(string accountId) => accountId.Split('/')[^1];

	/// <summary>Portal role authority is account-wide, as in every other HTTP policy gate.</summary>
	private CapabilityActor? Actor()
		=> User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? new CapabilityActor(id) : null;

	private IActionResult Refused(RoleRefusal refusal) => refusal.Kind switch
	{
		RoleRefusalKind.NotFound => NotFound(new { error = refusal.Message }),
		RoleRefusalKind.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { error = refusal.Message }),
		_ => BadRequest(new { error = refusal.Message })
	};

	private static RoleDto ToDto(SharpRole role) => new(
		role.Slug,
		role.Name,
		role.Category,
		role.Color,
		role.Priority,
		role.IsSystem,
		role.Permissions.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToString()),
		role.CreatedAt,
		role.UpdatedAt)
	{
		Limits = new Dictionary<string, uint>(role.Limits)
	};
}
