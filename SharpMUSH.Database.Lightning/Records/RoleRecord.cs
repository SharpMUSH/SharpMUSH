namespace SharpMUSH.Database.Lightning.Records;

/// <summary>
/// A stored RBAC role. <c>Permissions</c> is stored as a native map — the per-scope
/// <c>PermissionState</c> cast to <c>int</c> — since the JSON codec already gives every value its own
/// document.
/// </summary>
public sealed record RoleRecord
{
	public string Slug { get; init; } = "";
	public string Name { get; init; } = "";
	public string Category { get; init; } = "";
	public string? Color { get; init; }
	public int Priority { get; init; }
	public bool IsSystem { get; init; }
	public Dictionary<string, int> Permissions { get; init; } = new();
	/// <summary>The input and output limits the role sets, by name; null when it sets none.</summary>
	public Dictionary<string, uint>? Limits { get; init; }
	public long CreatedAt { get; init; }
	public long UpdatedAt { get; init; }
}
