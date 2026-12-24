namespace SharpMUSH.Client.Models.Roles;

/// <summary>
/// Client view of a portal role, deserialized from the <c>/api/roles</c> DTO. Permissions map a
/// scope string to a tri-state decision (<c>"Allow"</c> / <c>"Deny"</c> / <c>"Inherit"</c>);
/// scopes absent from the dictionary are treated as Inherit by the editor. <see cref="Category"/> groups
/// it in the role list.
/// </summary>
public sealed record PortalRoleModel(
	string Slug,
	string Name,
	string Category,
	string Color,
	int Priority,
	bool IsSystem,
	Dictionary<string, string> Permissions,
	long CreatedAt,
	long UpdatedAt)
{
	/// <summary>The input and output limits the role sets, by name, 0 for no limit; null in a save leaves them as they are.</summary>
	public Dictionary<string, uint>? Limits { get; init; }
}
