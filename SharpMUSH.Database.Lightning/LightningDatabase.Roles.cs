using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="Library.Services.Interfaces.IRoleRegistryService"/>: roles (Discord-style RBAC), their
/// assignments and overrides. Roles are keyed by <see cref="SharpRole.Slug"/> in <see cref="Tables.Role"/>;
/// an account assignment is a duplicate entry in <see cref="Tables.AccountRole"/> keyed by account id
/// with the role slug as the duplicate value — idempotent for free, since LMDB's dupsort tables collapse
/// an exact (key, value) pair written twice. An object assignment is the <see cref="Tables.ObjRole"/>
/// edge pair keyed by dbref, so the object-delete cascade removes it; an object's overrides are one
/// <see cref="Tables.ObjPermission"/> record, deleted with the object.
/// </summary>
public partial class LightningDatabase
{
	private static RoleRecord ToRoleRecord(SharpRole role) => new()
	{
		Slug = role.Slug,
		Name = role.Name,
		Category = role.Category,
		Color = role.Color,
		Priority = role.Priority,
		IsSystem = role.IsSystem,
		Permissions = role.Permissions.ToDictionary(kvp => kvp.Key, kvp => (int)kvp.Value),
		Limits = role.Limits.Count == 0 ? null : new Dictionary<string, uint>(role.Limits),
		CreatedAt = role.CreatedAt,
		UpdatedAt = role.UpdatedAt
	};

	private static SharpRole MapRole(RoleRecord r) => new()
	{
		Id = $"node_roles/{r.Slug}",
		Slug = r.Slug,
		Name = r.Name,
		Category = r.Category,
		Color = r.Color,
		Priority = r.Priority,
		IsSystem = r.IsSystem,
		Permissions = r.Permissions.ToDictionary(kvp => kvp.Key, kvp => (PermissionState)kvp.Value),
		Limits = new Dictionary<string, uint>(r.Limits ?? [], StringComparer.OrdinalIgnoreCase),
		CreatedAt = r.CreatedAt,
		UpdatedAt = r.UpdatedAt
	};

	private static SharpRole? ReadRoleBySlug(ITx tx, string slug)
		=> tx.TryGetRecord(Tables.Role, Keys.Str(slug), out var record) ? MapRole(record) : null;

	public async Task UpsertRoleAsync(SharpRole role)
		=> await Store.WriteAsync(tx => tx.PutRecord(Tables.Role, Keys.Str(role.Slug), ToRoleRecord(role)));

	public Task<Found<SharpRole>> GetRoleAsync(string slug)
		=> GetRoleAsync(slug, CancellationToken.None);

	public Task<Found<SharpRole>> GetRoleAsync(string slug, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var role = Store.Read(tx => tx.FindRecord(Tables.Role, Keys.Str(slug)).Select(MapRole));
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(role);
	}

	public Task<IReadOnlyList<SharpRole>> GetRolesAsync(CancellationToken cancellationToken = default)
	{
		var roles = Store.Read(tx => tx.Records(Tables.Role, [])
			.Select(MapRole)
			.OrderByDescending(r => r.Priority)
			.ThenBy(r => r.Slug, StringComparer.Ordinal)
			.ToList());
		return Task.FromResult<IReadOnlyList<SharpRole>>(roles);
	}

	public async Task RemoveRoleAsync(string slug)
		=> await Store.WriteAsync(tx => tx.Delete(Tables.Role, Keys.Str(slug)));

	public async Task AssignRoleToAccountAsync(string accountId, string roleSlug)
	{
		var key = ParseAccountId(accountId);
		await Store.WriteAsync(tx => tx.Put(Tables.AccountRole, Keys.Str(key), Keys.Str(roleSlug)));
	}

	public async Task RemoveRoleFromAccountAsync(string accountId, string roleSlug)
	{
		var key = ParseAccountId(accountId);
		await Store.WriteAsync(tx => tx.Delete(Tables.AccountRole, Keys.Str(key), Keys.Str(roleSlug)));
	}

	public Task<IReadOnlyList<SharpRole>> GetRolesForAccountAsync(string accountId, CancellationToken cancellationToken = default)
	{
		var key = ParseAccountId(accountId);
		var roles = Store.Read(tx => tx.Dups(Tables.AccountRole, Keys.Str(key))
			.Select(v => Keys.ReadStr(v))
			.Select(slug => ReadRoleBySlug(tx, slug))
			.Where(role => role is not null)
			.Select(role => role!)
			.OrderByDescending(r => r.Priority)
			.ThenBy(r => r.Slug, StringComparer.Ordinal)
			.ToList());
		return Task.FromResult<IReadOnlyList<SharpRole>>(roles);
	}

	public Task<IReadOnlyList<string>> GetAccountIdsForRoleAsync(string roleSlug)
	{
		var slug = Keys.Str(roleSlug);
		var accountIds = Store.Read(tx => tx.Range(Tables.AccountRole, [])
			.Where(e => e.Value.AsSpan().SequenceEqual(slug))
			.Select(e => $"node_accounts/{Keys.ReadStr(e.Key)}")
			.ToList());
		return Task.FromResult<IReadOnlyList<string>>(accountIds);
	}

	public Task<IReadOnlyDictionary<string, PermissionState>> GetAccountOverridesAsync(string accountId, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var key = ParseAccountId(accountId);
		var overrides = Store.Read(tx => ReadOverrides(tx, key));
		return Task.FromResult<IReadOnlyDictionary<string, PermissionState>>(
			overrides.ToDictionary(kvp => kvp.Key, kvp => (PermissionState)kvp.Value, StringComparer.OrdinalIgnoreCase));
	}

	public async Task SetAccountOverrideAsync(string accountId, string scope, PermissionState state, string? reach = null)
	{
		var key = ParseAccountId(accountId);
		await Store.WriteAsync(tx =>
		{
			var overrides = ReadOverrides(tx, key);
			if (state == PermissionState.Inherit) overrides.Remove(scope);
			else overrides[scope] = (int)state;
			if (overrides.Count == 0) tx.Delete(Tables.AccountPermission, Keys.Str(key));
			else tx.PutRecord(Tables.AccountPermission, Keys.Str(key), overrides);
			WriteReach(tx, Tables.AccountPermissionReach, Keys.Str(key), scope, state == PermissionState.Inherit ? null : reach);
		});
	}

	public Task<IReadOnlyDictionary<string, string>> GetAccountReachesAsync(string accountId, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var key = Keys.Str(ParseAccountId(accountId));
		return ReadTask<IReadOnlyDictionary<string, string>>(tx => ReadReaches(tx, Tables.AccountPermissionReach, key));
	}

	/// <summary>Sets or clears the reach of one override in the reach record under <paramref name="key"/>.</summary>
	internal static void WriteReach(ITx tx, RecordTable<Dictionary<string, string>> table, byte[] key, string scope, string? reach)
	{
		var reaches = ReadReaches(tx, table, key);
		if (reach is null) reaches.Remove(scope);
		else reaches[scope] = reach.ToLowerInvariant();
		if (reaches.Count == 0) tx.Delete(table, key);
		else tx.PutRecord(table, key, reaches);
	}

	internal static Dictionary<string, string> ReadReaches(ITx tx, RecordTable<Dictionary<string, string>> table, byte[] key)
		=> tx.TryGetRecord(table, key, out var record)
			? new Dictionary<string, string>(record, StringComparer.OrdinalIgnoreCase)
			: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static Dictionary<string, int> ReadOverrides(ITx tx, string accountKey)
		=> tx.TryGetRecord(Tables.AccountPermission, Keys.Str(accountKey), out var record)
			? new Dictionary<string, int>(record, StringComparer.OrdinalIgnoreCase)
			: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	public Task<IReadOnlyList<string>> GetObjectRolesAsync(int number, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ReadTask<IReadOnlyList<string>>(tx => ReadObjectRoles(tx, number));
	}

	internal static List<string> ReadObjectRoles(ITx tx, long number)
		=> tx.Dups(Tables.ObjRole.Forward, Keys.Dbref(number)).Select(v => Keys.ReadStr(v)).ToList();

	public async Task AssignRoleToObjectAsync(int number, string roleSlug)
		=> await Store.WriteAsync(tx => PutObjectRole(tx, number, roleSlug));

	internal static void PutObjectRole(ITx tx, long number, string roleSlug)
	{
		var slug = Keys.Str(roleSlug.ToLowerInvariant());
		tx.Put(Tables.ObjRole.Forward, Keys.Dbref(number), slug);
		tx.Put(Tables.ObjRole.Reverse, slug, Keys.Dbref(number));
	}

	public async Task RemoveRoleFromObjectAsync(int number, string roleSlug)
		=> await Store.WriteAsync(tx => DeleteObjectRole(tx, number, roleSlug));

	internal static void DeleteObjectRole(ITx tx, long number, string roleSlug)
	{
		var slug = Keys.Str(roleSlug.ToLowerInvariant());
		tx.Delete(Tables.ObjRole.Forward, Keys.Dbref(number), slug);
		tx.Delete(Tables.ObjRole.Reverse, slug, Keys.Dbref(number));
	}

	public Task<IReadOnlyList<int>> GetObjectsForRoleAsync(string roleSlug, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var slug = Keys.Str(roleSlug.ToLowerInvariant());
		var numbers = Store.Read(tx => tx.Dups(Tables.ObjRole.Reverse, slug).Select(v => (int)Keys.ReadDbref(v)).ToList());
		return Task.FromResult<IReadOnlyList<int>>(numbers);
	}

	public Task<IReadOnlyDictionary<string, PermissionState>> GetObjectOverridesAsync(int number, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var overrides = Store.Read(tx => ReadObjectOverrides(tx, number));
		return Task.FromResult<IReadOnlyDictionary<string, PermissionState>>(
			overrides.ToDictionary(kvp => kvp.Key, kvp => (PermissionState)kvp.Value, StringComparer.OrdinalIgnoreCase));
	}

	public async Task SetObjectOverrideAsync(int number, string scope, PermissionState state, string? reach = null)
		=> await Store.WriteAsync(tx => WriteObjectOverride(tx, number, scope, state, reach));

	internal static void WriteObjectOverride(ITx tx, long number, string scope, PermissionState state, string? reach = null)
	{
		var overrides = ReadObjectOverrides(tx, number);
		if (state == PermissionState.Inherit) overrides.Remove(scope);
		else overrides[scope] = (int)state;
		if (overrides.Count == 0) tx.Delete(Tables.ObjPermission, Keys.Dbref(number));
		else tx.PutRecord(Tables.ObjPermission, Keys.Dbref(number), overrides);
		WriteReach(tx, Tables.ObjPermissionReach, Keys.Dbref(number), scope, state == PermissionState.Inherit ? null : reach);
	}

	public Task<IReadOnlyDictionary<string, string>> GetObjectReachesAsync(int number, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult<IReadOnlyDictionary<string, string>>(
			Store.Read(tx => ReadReaches(tx, Tables.ObjPermissionReach, Keys.Dbref(number))));
	}

	internal static Dictionary<string, int> ReadObjectOverrides(ITx tx, long number)
		=> tx.TryGetRecord(Tables.ObjPermission, Keys.Dbref(number), out var record)
			? new Dictionary<string, int>(record, StringComparer.OrdinalIgnoreCase)
			: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	public Task<IReadOnlyList<CustomPermission>> GetCustomPermissionsAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var permissions = Store.Read(tx => tx.Records(Tables.CustomPermission, [])
			.Select(r => new CustomPermission(r.Scope, r.Category, r.Description, r.CreatedAt))
			.OrderBy(p => p.Scope, StringComparer.Ordinal)
			.ToList());
		return Task.FromResult<IReadOnlyList<CustomPermission>>(permissions);
	}

	public async Task UpsertCustomPermissionAsync(CustomPermission permission)
		=> await Store.WriteAsync(tx => tx.PutRecord(Tables.CustomPermission, Keys.Str(permission.Scope), new CustomPermissionRecord
		{
			Scope = permission.Scope,
			Category = permission.Category,
			Description = permission.Description,
			CreatedAt = permission.CreatedAt
		}));

	public Task<IReadOnlyList<RoleCategory>> GetCategoriesAsync(CategoryKind kind, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var categories = Store.Read(tx => tx.Records<RoleCategoryRecord>(CategoryTable(kind), [])
			.Select(MapCategory)
			.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
			.ToList());
		return Task.FromResult<IReadOnlyList<RoleCategory>>(categories);
	}

	public async Task UpsertCategoryAsync(CategoryKind kind, RoleCategory category)
		=> await Store.WriteAsync(tx => PutCategory(tx, kind, category));

	public async Task RenameCategoryAsync(CategoryKind kind, string name, RoleCategory renamed)
		=> await Store.WriteAsync(tx =>
		{
			tx.Delete(CategoryTable(kind), CategoryKey(name));
			PutCategory(tx, kind, renamed);

			if (kind == CategoryKind.Role)
				foreach (var (key, role) in tx.Range(Tables.Role, []).ToList().AsRecords(Tables.Role))
				{
					if (string.Equals(role.Category, name, StringComparison.OrdinalIgnoreCase))
						tx.PutRecord(Tables.Role, key, role with { Category = renamed.Name });
				}
			else
				foreach (var (key, permission) in tx.Range(Tables.CustomPermission, []).ToList().AsRecords(Tables.CustomPermission))
				{
					if (string.Equals(permission.Category, name, StringComparison.OrdinalIgnoreCase))
						tx.PutRecord(Tables.CustomPermission, key, permission with { Category = renamed.Name });
				}
		});

	public async Task RemoveCategoryAsync(CategoryKind kind, string name)
		=> await Store.WriteAsync(tx => tx.Delete(CategoryTable(kind), CategoryKey(name)));

	internal static RecordTable<RoleCategoryRecord> CategoryTable(CategoryKind kind)
		=> kind == CategoryKind.Role ? Tables.RoleCategory : Tables.PermissionCategory;

	internal static byte[] CategoryKey(string name) => Keys.Str(name.ToLowerInvariant());

	internal static void PutCategory(ITx tx, CategoryKind kind, RoleCategory category)
		=> tx.PutRecord(CategoryTable(kind), CategoryKey(category.Name), new RoleCategoryRecord
		{
			Name = category.Name,
			Description = category.Description,
			CreatedAt = category.CreatedAt
		});

	private static RoleCategory MapCategory(RoleCategoryRecord r) => new(r.Name, r.Description, r.CreatedAt);

	public Task<PermissionOverrideHolders> GetOverridesOfAsync(string scope, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ReadTask(tx =>
		{
			var accounts = new Dictionary<string, PermissionState>(StringComparer.Ordinal);
			foreach (var (key, value) in tx.Range(Tables.AccountPermission, []))
			{
				if (StateOf(value, scope) is { } state) accounts[$"node_accounts/{Keys.ReadStr(key)}"] = state;
			}

			var objects = new Dictionary<int, PermissionState>();
			foreach (var (key, value) in tx.Range(Tables.ObjPermission, []))
			{
				if (StateOf(value, scope) is { } state) objects[(int)Keys.ReadDbref(key)] = state;
			}

			var accountReaches = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var (key, _) in tx.Range(Tables.AccountPermissionReach, []))
			{
				var id = $"node_accounts/{Keys.ReadStr(key)}";
				if (accounts.ContainsKey(id) && ReadReaches(tx, Tables.AccountPermissionReach, key).TryGetValue(scope, out var reach))
					accountReaches[id] = reach;
			}

			var objectReaches = new Dictionary<int, string>();
			foreach (var (key, _) in tx.Range(Tables.ObjPermissionReach, []))
			{
				var number = (int)Keys.ReadDbref(key);
				if (objects.ContainsKey(number) && ReadReaches(tx, Tables.ObjPermissionReach, key).TryGetValue(scope, out var reach))
					objectReaches[number] = reach;
			}

			return new PermissionOverrideHolders(accounts, objects) { AccountReaches = accountReaches, ObjectReaches = objectReaches };
		});
	}

	private static PermissionState? StateOf(byte[] overrides, string scope)
		=> new Dictionary<string, int>(Codec.Deserialize<Dictionary<string, int>>(overrides), StringComparer.OrdinalIgnoreCase)
			.TryGetValue(scope, out var state) ? (PermissionState)state : null;

	public async Task RemoveCustomPermissionAsync(string scope)
		=> await Store.WriteAsync(tx =>
		{
			tx.Delete(Tables.CustomPermission, Keys.Str(scope));

			foreach (var (key, role) in tx.Range(Tables.Role, []).ToList().AsRecords(Tables.Role))
			{
				var kept = role.Permissions.Where(p => !string.Equals(p.Key, scope, StringComparison.OrdinalIgnoreCase))
					.ToDictionary(p => p.Key, p => p.Value);
				if (kept.Count != role.Permissions.Count) tx.PutRecord(Tables.Role, key, role with { Permissions = kept });
			}

			foreach (var table in new[] { Tables.AccountPermission, Tables.ObjPermission })
				foreach (var (key, value) in tx.Range(table, []).ToList())
				{
					var overrides = new Dictionary<string, int>(Codec.Deserialize<Dictionary<string, int>>(value), StringComparer.OrdinalIgnoreCase);
					if (!overrides.Remove(scope)) continue;
					if (overrides.Count == 0) tx.Delete(table, key);
					else tx.PutRecord(table, key, overrides);
				}

			foreach (var table in new[] { Tables.AccountPermissionReach, Tables.ObjPermissionReach })
				foreach (var (key, _) in tx.Range(table, []).ToList())
					WriteReach(tx, table, key, scope, null);
		});
}
