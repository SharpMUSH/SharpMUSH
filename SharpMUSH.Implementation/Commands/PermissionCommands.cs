using SharpMUSH.Library.Markup;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	private static readonly string[] PermissionOperations =
		["LIST", "INFO", "DEFINE", "UNDEFINE", "CATEGORY", "CATEGORIES", "CREATE", "DESCRIBE", "RENAME", "DELETE", "ALLOW", "DENY", "CLEAR"];

	/// <summary>
	/// <c>@permission</c>: list the permissions, define the game's own, keep their categories, and set
	/// overrides on an object or an account. What a role allows is <c>@role/allow</c>. Every change goes
	/// through <see cref="IRoleManagementService"/>, with the executor as the actor.
	/// </summary>
	[SharpCommand(Name = "@PERMISSION", Switches = ["LIST", "INFO", "DEFINE", "UNDEFINE", "CATEGORY", "CATEGORIES", "CREATE", "DESCRIBE", "RENAME", "DELETE", "ALLOW", "DENY", "CLEAR", "ACCOUNT"],
		Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 0, MaxArgs = 2,
		ParameterNames = ["permission or object", "value"])]
	public async ValueTask<Option<CallState>> Permission(IMUSHCodeParser parser, SharpCommandAttribute _)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var allSwitches = parser.CurrentState.Switches.ToArray();
		var switches = CategorySwitches(allSwitches.Where(PermissionOperations.Contains).ToArray());
		var args = parser.CurrentState.ArgumentList;
		var left = (args.GetValueOrDefault("0")?.Message.ToPlainText() ?? "").Trim();
		var right = (args.GetValueOrDefault("1")?.Message.ToPlainText() ?? "").Trim();
		var hasRight = args.ContainsKey("1");

		MString output;
		if (switches.Length > 1 || switches.FirstOrDefault() is "CREATE" or "DESCRIBE" or "RENAME" or "DELETE")
			output = MarkupText.Plain("Choose one @permission operation. A category is changed with @permission/category/<create|describe|rename|delete>.");
		else
		{
			var operation = switches.FirstOrDefault() ?? (left.Length == 0 ? "LIST" : "INFO");
			output = operation switch
			{
				"LIST" => await PermissionListAsync(parser),
				"INFO" => await PermissionInfoAsync(parser, left),
				"CATEGORIES" => await CategoriesAsync(parser, CategoryKind.Permission),
				_ when operation.StartsWith("CATEGORY/") => MarkupText.Plain(await CategoryChangeAsync(parser, executor, CategoryKind.Permission, operation, left, right, hasRight)),
				_ => MarkupText.Plain(await PermissionChangeAsync(parser, executor, operation, allSwitches.Contains("ACCOUNT"), left, right, hasRight))
			};
		}

		if (output.Length > 0) await NotifyService.Notify(executor, output);
		return new CallState(output);
	}

	/// <summary><c>@permission</c>: every permission, with the narrower ones each umbrella covers, then the game's own by category.</summary>
	private static async ValueTask<MString> PermissionListAsync(IMUSHCodeParser parser)
	{
		var builtIn = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Permission")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Also covers")) { Min = 10 },
			],
			PortalPermission.AllScopes.Select(scope => new[] { scope, string.Join(", ", PortalPermission.ImpliedScopes(scope)) }));

		var custom = await RoleRegistry(parser).GetCustomPermissionsAsync(ExecutionBudget.CurrentToken);
		Block defined = custom.Count == 0
			? new TextBlock(MarkupText.Plain("None. Add one with @permission/define."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Category")) { Wrap = false, Priority = 2 },
					new TableColumn(MarkupText.Plain("Permission")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Description")) { Min = 10 },
				],
				custom.OrderBy(p => p.Category, StringComparer.OrdinalIgnoreCase)
					.Select(permission => new[] { permission.Category, permission.Scope, permission.Description }));

		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Permissions"),
			builtIn, new Rule(MarkupText.Plain("Custom permissions")), defined), 78, parser.HouseLook());
	}

	/// <summary><c>@permission &lt;permission&gt;</c>: what it is, and which roles allow or deny it.</summary>
	private static async ValueTask<MString> PermissionInfoAsync(IMUSHCodeParser parser, string name)
	{
		var ct = ExecutionBudget.CurrentToken;
		var registry = RoleRegistry(parser);
		var scope = name.ToLowerInvariant();
		var defined = await registry.GetCustomPermissionsAsync(ct);
		var custom = defined.FirstOrDefault(p => p.Scope == scope);
		var pattern = IsPattern(scope);
		if (custom is null && !pattern && !PortalPermission.IsKnown(scope))
			return MarkupText.Plain($"No permission named '{scope}'. See @permission.");

		var implied = PortalPermission.ImpliedScopes(scope);
		var roles = await registry.GetRolesAsync(ct);
		(string, MString)[] fields =
		[
			pattern
				? ("Pattern", MarkupText.Plain($"Every custom permission that starts with {scope[..^1]}"))
				: ("Category", MarkupText.Plain(custom is null ? "Built in" : custom.Category)),
			.. custom is not { Description.Length: > 0 } ? [] : new[] { ("Description", MarkupText.Plain(custom.Description)) },
			.. !pattern ? [] : new[] { ("Covers", MarkupText.Plain($"{Counted(defined.Count(p => CustomPermissions.Covers(scope, p.Scope)), "permission")} now, and any defined later")) },
			.. implied.Count == 0 ? [] : new[] { ("Covers", MarkupText.Plain(Joined(implied))) },
			("Allowed by", MarkupText.Plain(RolesSetting(roles, scope, PermissionState.Allow))),
			("Denied by", MarkupText.Plain(RolesSetting(roles, scope, PermissionState.Deny))),
		];
		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain($"Permission: {scope}"), ServerLayout.KeyValues(fields)), 78, parser.HouseLook());
	}

	/// <summary>The roles that set <paramref name="scope"/> to <paramref name="state"/>, by name or through a pattern, which is shown after the role.</summary>
	private static string RolesSetting(IEnumerable<SharpRole> roles, string scope, PermissionState state)
	{
		var setting = roles.Select(role => role.Permissions.GetValueOrDefault(scope) switch
			{
				PermissionState.Inherit when CustomPermissions.PatternDeciding(role.Permissions, scope) is { } pattern
					=> role.Permissions[pattern] == state ? $"{role.Slug} (by {pattern})" : null,
				var named => named == state ? role.Slug : null
			})
			.OfType<string>().Order(StringComparer.Ordinal).ToArray();
		return setting.Length == 0 ? "none" : string.Join(", ", setting);
	}

	private async ValueTask<string> PermissionChangeAsync(IMUSHCodeParser parser, AnySharpObject executor, string operation,
		bool onAccount, string left, string right, bool hasRight)
	{
		var ct = ExecutionBudget.CurrentToken;
		if (left.Length == 0 || (operation != "UNDEFINE" && !hasRight))
			return $"Usage: @permission/{operation.ToLowerInvariant()} {PermissionUsage(operation)}. See help @permission.";
		var management = parser.ServiceProvider.GetRequiredService<IRoleManagementService>();
		RoleActor actor = executor;

		switch (operation)
		{
			case "DEFINE":
				var (group, description) = CategoryAndRest(right);
				return await management.DefinePermissionAsync(actor, left, group, description, ct) switch
				{
					CustomPermission permission => $"Permission {permission.Scope} defined in {permission.Category}. Allow it on a role with @role/allow <role>={permission.Scope}.",
					RoleRefusal refusal => refusal.Message
				};
			case "UNDEFINE":
				return Done(await management.RemovePermissionAsync(actor, left, ct),
					_ => $"Permission {left.ToLowerInvariant()} removed, with every role and override that set it.");
			case "CATEGORY":
				var scope = left.ToLowerInvariant();
				if ((await RoleRegistry(parser).GetCustomPermissionsAsync(ct)).FirstOrDefault(p => p.Scope == scope) is not { } defined)
					return PortalPermission.IsKnown(scope)
						? $"{scope} is a built-in permission; its group is fixed."
						: $"No custom permission named '{scope}'. See @permission.";
				return await management.DefinePermissionAsync(actor, scope, right, defined.Description, ct) switch
				{
					CustomPermission permission => $"Permission {permission.Scope} is now in {permission.Category}.",
					RoleRefusal refusal => refusal.Message
				};
			default:
				var (named, reach) = ScopesAndReach(right);
				if (await ScopesAsync(parser, named) is not string[] scopes) return await UnknownScopeAsync(parser, named);
				var state = StateOf(operation);
				var changed = $"{StateWord(state)} {string.Join(", ", scopes)}{(reach is null ? "" : $", reaching {reach.ToLowerInvariant()}")}";
				if (onAccount)
					return await RoleAccountAsync(parser, executor, left) switch
					{
						(SharpPlayer player, SharpAccount account) => Done(await management.SetOverridesAsync(actor, account.Id!, scopes, state, reach, ct),
							_ => $"{player.Object.Name} (account {account.Username}): {changed}."),
						_ => $"No player named '{left}' with an account."
					};
				return await RoleTargetAsync(parser, executor, left) switch
				{
					AnySharpObject target => Done(await management.SetObjectOverridesAsync(actor, target, scopes, state, reach, ct),
						_ => $"{target.Object().Name}: {changed}."),
					Error<string> error => error.Value
				};
		}
	}

	/// <summary>
	/// <c>/category/create</c>, <c>/describe</c>, <c>/rename</c> and <c>/delete</c> on the category list
	/// <paramref name="kind"/>: <c>@role</c>'s for roles, <c>@permission</c>'s for custom permissions.
	/// </summary>
	private static async ValueTask<string> CategoryChangeAsync(IMUSHCodeParser parser, AnySharpObject executor, CategoryKind kind,
		string operation, string left, string right, bool hasRight)
	{
		var command = CategoryCommand(kind);
		if (left.Length == 0 || (operation != "CATEGORY/DELETE" && !hasRight))
			return $"Usage: {command}/{operation.ToLowerInvariant()} {CategoryUsage(operation)}. See help {command}.";
		var ct = ExecutionBudget.CurrentToken;
		var management = parser.ServiceProvider.GetRequiredService<IRoleManagementService>();
		RoleActor actor = executor;
		var noun = Capitalized(Categories.Noun(kind));
		return operation switch
		{
			"CATEGORY/CREATE" => await management.CreateCategoryAsync(actor, kind, left, right, ct) switch
			{
				RoleCategory created => kind == CategoryKind.Role
					? $"Role category {created.Name} created. Put a role in it with @role/category <role>={created.Name}."
					: $"Permission category {created.Name} created. Put a permission in it with @permission/define <permission>={created.Name}/<description>.",
				RoleRefusal refusal => refusal.Message
			},
			"CATEGORY/DESCRIBE" => await management.DescribeCategoryAsync(actor, kind, left, right, ct) switch
			{
				RoleCategory described => $"{noun} {described.Name}: {described.Description}",
				RoleRefusal refusal => refusal.Message
			},
			"CATEGORY/RENAME" => await management.RenameCategoryAsync(actor, kind, left, right, ct) switch
			{
				RoleCategory renamed => $"{noun} {left} is now {renamed.Name}, with everything in it.",
				RoleRefusal refusal => refusal.Message
			},
			_ => Done(await management.DeleteCategoryAsync(actor, kind, left, ct), _ => $"{noun} {left} deleted.")
		};
	}

	/// <summary>
	/// <c>&lt;permissions&gt;[/&lt;role&gt;]</c>: the permissions, and the role an override's reach names after the
	/// slash (<see cref="OverrideReach"/>), or null for none.
	/// </summary>
	private static (string Scopes, string? Reach) ScopesAndReach(string value)
	{
		var slash = value.LastIndexOf('/');
		if (slash < 0) return (value, null);
		var reach = value[(slash + 1)..].Trim();
		return (value[..slash].Trim(), reach.Length == 0 ? null : reach);
	}

	/// <summary>
	/// The space-separated permissions in <paramref name="value"/>, or null when one is not a permission the game has. With
	/// <paramref name="patterns"/>, a pattern of custom permissions such as <c>group.*</c> will do too.
	/// </summary>
	private static async ValueTask<string[]?> ScopesAsync(IMUSHCodeParser parser, string value, bool patterns = false)
	{
		var scopes = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (scopes.Length == 0) return null;
		var custom = (await RoleRegistry(parser).GetCustomPermissionsAsync(ExecutionBudget.CurrentToken)).Select(p => p.Scope).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return scopes.All(s => PortalPermission.IsKnown(s) || custom.Contains(s) || (patterns && IsPattern(s))) ? scopes : null;
	}

	private static bool IsPattern(string scope) => CustomPermissions.IsValidPattern(scope.ToLowerInvariant());

	/// <summary>Why <see cref="ScopesAsync"/> refused <paramref name="value"/>.</summary>
	private static async ValueTask<string> UnknownScopeAsync(IMUSHCodeParser parser, string value, bool patterns = false)
	{
		var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (!patterns && words.FirstOrDefault(IsPattern) is { } pattern)
			return $"'{pattern}' is a pattern, which only a role can set: @role/allow <role>={pattern}. An override names one permission.";
		if (words.FirstOrDefault(s => s.Contains('*') && !IsPattern(s)) is { } refused)
			return $"'{refused}' can't be used. A pattern is the start of a custom permission's name, a dot and a star, such as group.*, and can't cover the permissions built into the game.";
		var custom = (await RoleRegistry(parser).GetCustomPermissionsAsync(ExecutionBudget.CurrentToken)).Select(p => p.Scope).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return words.FirstOrDefault(s => !PortalPermission.IsKnown(s) && !custom.Contains(s) && !(patterns && IsPattern(s))) is { } unknown
			? $"Unknown permission '{unknown}'. See @permission."
			: "Name at least one permission. See @permission.";
	}

	private static PermissionState StateOf(string operation) => operation switch
	{
		"ALLOW" => PermissionState.Allow,
		"DENY" => PermissionState.Deny,
		_ => PermissionState.Inherit
	};

	private static string PermissionUsage(string operation) => operation switch
	{
		"DEFINE" => "<permission>=<category>[/<description>]",
		"UNDEFINE" => "<permission>",
		"CATEGORY" => "<custom permission>=<category>",
		_ => "[/account] <object or player>=<permission> [<permission> ...]"
	};
}
