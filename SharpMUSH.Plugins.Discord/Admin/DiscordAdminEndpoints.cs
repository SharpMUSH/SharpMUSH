using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Portal.Discord;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Members;
using SharpMUSH.Plugins.Discord.Outbox;
using SharpMUSH.Plugins.Discord.Roles;

namespace SharpMUSH.Plugins.Discord.Admin;

/// <summary>
/// The portal's <c>/admin/discord</c>: the connection, linked channels, role mappings and linked members. Every call
/// needs <see cref="DiscordPlugin.AdminPermission"/>; mapping a role also checks the role hierarchy, as
/// <c>@discord/map</c> does.
/// </summary>
public static class DiscordAdminEndpoints
{
	/// <summary>How long a call waits on Discord before it answers that Discord did not.</summary>
	private static readonly TimeSpan DiscordTimeout = TimeSpan.FromSeconds(30);

	public static void Map(IEndpointRouteBuilder endpoints)
	{
		var group = endpoints.MapGroup("api/discord/admin").RequireAuthorization().AddEndpointFilter(async (context, next) =>
		{
			var http = context.HttpContext;
			var capabilities = http.RequestServices.GetRequiredService<IAdministrativeCapabilityService>();
			return Account(http.User) is { } account
				&& await capabilities.AuthorizeAsync(new CapabilityActor(account), DiscordPlugin.AdminPermission, http.RequestAborted)
					? await next(context)
					: Results.Forbid();
		});

		group.MapGet("connection", (DiscordGatewayService gateway, IDiscordSettingsStore settings)
			=> Connection(gateway.State, settings.Get()));

		group.MapPut("settings", async (DiscordSettingsRequest request, DiscordStandingSync standing, CancellationToken cancellationToken) =>
		{
			await standing.SetMirrorBansAsync(request.MirrorBans, cancellationToken);
			return request.MirrorBans
				? Answer("A game ban now bans the account's Discord member in every server the bot is in.", "ok")
				: Answer("Game bans are no longer mirrored. Bans the bot already made are lifted when their game bans end.", "ok");
		});

		group.MapPost("connection", (DiscordGatewayService gateway) =>
		{
			gateway.Reconnect();
			return Answer("Connecting to Discord again with the stored token.", "ok");
		});

		group.MapGet("channels", async (DiscordRelay relay, IDiscordChannelGate gate, IDiscordChannels discord, IDiscordKeyCheck check,
			CancellationToken cancellationToken) =>
		{
			List<DiscordChannelView> channels = [];
			foreach (var status in relay.Links())
			{
				channels.Add(Channel(status, gate.OpenTo(status.Link.ChannelId),
					status.Link.Key is null ? null : discord.AlsoSeenBy(status.Link.ChannelId),
					status.Link.Key is { } key && await check.SetByAsync(key, cancellationToken) is string setBy ? setBy : null));
			}

			return channels;
		});

		group.MapGet("channels/available", (DiscordGatewayService gateway, IDiscordLinkStore links)
			=> gateway.TextChannels()
				.Select(channel => new DiscordTextChannelView(Id(channel.ChannelId), channel.Name, channel.GuildName, channel.Missing,
					links.Get(channel.ChannelId) is not null))
				.ToList());

		group.MapPost("channels", async (DiscordLinkChannelRequest request, ClaimsPrincipal user, DiscordRelay relay,
			IDiscordChannelGate gate, IFeedService feeds, CancellationToken cancellationToken) =>
		{
			if (Parse(request.ChannelId) is not { } channelId)
			{
				return Answer("That is not a Discord channel id.", "error");
			}

			using var timeout = Timeout(cancellationToken);
			var actor = Account(user)!;
			return await relay.LinkAsync(channelId, $"account:{actor}", new SecretAuthor(actor, user.Identity?.Name ?? actor), timeout.Token) switch
			{
				DiscordChannelLink link => await LinkedAsync(feeds, link, await gate.GateAsync(channelId, timeout.Token)),
				Error<string> error => Answer(error.Value, "error"),
			};
		});

		group.MapDelete("channels/{channelId}", async (string channelId, DiscordRelay relay, CancellationToken cancellationToken) =>
		{
			using var timeout = Timeout(cancellationToken);
			if (Parse(channelId) is not { } id) return Answer("That is not a Discord channel id.", "error");
			return await relay.UnlinkAsync(id, timeout.Token) switch
			{
				DiscordChannelLink link => Answer($"Unlinked #{link.ChannelName} and put back who may see and post in it. Its feed discord/{link.FeedKey} stays, with its lines.", "ok"),
				Error<string> error => Answer(error.Value, "error"),
				_ => Answer("That channel is not linked.", "warn"),
			};
		});

		group.MapPost("channels/{channelId}/resume", async (string channelId, DiscordRelay relay, CancellationToken cancellationToken)
			=> Parse(channelId) is { } id && await relay.ResumeAsync(id, cancellationToken) is DiscordChannelLink link
				? Answer($"#{link.ChannelName} posts again.", "ok")
				: Answer("That channel is not linked.", "warn"));

		group.MapPost("channels/{channelId}/gate", async (string channelId, IDiscordLinkStore links, IDiscordChannelGate gate,
			CancellationToken cancellationToken) =>
		{
			if (Parse(channelId) is not { } id || links.Get(id) is not { } link)
			{
				return Answer("That channel is not linked.", "warn");
			}

			using var timeout = Timeout(cancellationToken);
			return await gate.GateAsync(id, timeout.Token) is { } problem
				? Answer($"Could not require linked accounts in #{link.ChannelName}: {problem}", "error")
				: Answer($"Only linked members may post in #{link.ChannelName} now.", "ok");
		});

		group.MapPut("channels/{channelId}/access", async (string channelId, DiscordChannelAccessRequest request,
			IDiscordLinkStore links, IDiscordChannelGate gate, CancellationToken cancellationToken) =>
		{
			if (Parse(channelId) is not { } id || links.Get(id) is not { } link)
				return Answer("That channel is not linked.", "warn");
			using var timeout = Timeout(cancellationToken);
			return await gate.SetUnrestrictedAsync(id, request.Unrestricted, timeout.Token) is { } problem
				? Answer($"Could not change access in #{link.ChannelName}: {problem}", "error")
				: Answer(request.Unrestricted
					? $"#{link.ChannelName} is unrestricted. Discord members can speak under their Discord identity without a game account."
					: $"Only linked members may post in #{link.ChannelName} now.", "ok");
		});

		group.MapPut("channels/{channelId}/lock", async (string channelId, DiscordChannelLockRequest request, IDiscordLinkStore links,
			IDiscordChannelGate gate, IServiceProvider services, CancellationToken cancellationToken) =>
		{
			if (Parse(channelId) is not { } id || links.Get(id) is not { } link)
			{
				return Answer("That channel is not linked.", "warn");
			}

			return await KeyAsync(services, request.Lock, cancellationToken) switch
			{
				DiscordChannelKey key => await LockAsync(gate, link, key, cancellationToken),
				Error<string> error => Answer(error.Value, "error"),
			};
		});

		group.MapPost("channels/{channelId}/refresh", (string channelId, IDiscordLinkStore links, DiscordChannelKeys keys) =>
		{
			if (Parse(channelId) is not { } id || links.Get(id) is not { Key: not null } link)
			{
				return Answer("That channel has no lock to check.", "warn");
			}

			keys.PassSoon(id);
			return Answer($"Checking who may see #{link.ChannelName}.", "ok");
		});

		group.MapGet("categories", (IDiscordChannels discord, IDiscordSettingsStore settings)
			=> new DiscordCategoriesView(settings.Get().Category is { } chosen ? Id(chosen) : null,
				discord.Categories().Select(category => new DiscordCategoryView(Id(category.CategoryId), category.Name, category.GuildName, category.Problem)).ToList()));

		group.MapPut("categories", async (DiscordCategoryRequest request, IDiscordChannels discord, IDiscordSettingsStore settings,
			CancellationToken cancellationToken) =>
		{
			if (request.CategoryId is null)
			{
				await settings.SaveAsync(settings.Get() with { Category = null }, cancellationToken);
				return Answer("The bot creates no more channels. Those it created stay linked.", "ok");
			}

			if (Parse(request.CategoryId) is not { } id)
			{
				return Answer("That is not a Discord category id.", "error");
			}

			switch (discord.Category(id))
			{
				case DiscordCategory category:
					await settings.SaveAsync(settings.Get() with { Category = id }, cancellationToken);
					return category.Problem is { } problem
						? Answer($"New channels go in {category.Name}, but the bot cannot create one yet: {problem}", "warn")
						: Answer($"New channels go in {category.Name} on {category.GuildName}.", "ok");
				case Error<string> error:
					return Answer(error.Value, "error");
				default:
					return Answer("That is not a Discord category id.", "error");
			}
		});

		group.MapPost("channels/made", async (DiscordMakeChannelRequest request, ClaimsPrincipal user, DiscordRelay relay,
			IDiscordChannelGate gate, IFeedService feeds, IDiscordSettingsStore settings, IServiceProvider services,
			CancellationToken cancellationToken) =>
		{
			if (settings.Get().Category is not { } category)
			{
				return Answer("Choose the category new channels go in first.", "error");
			}

			if (request.Name?.Trim() is not { Length: > 0 and <= 100 } name)
			{
				return Answer("A channel's name is 1 to 100 characters.", "error");
			}

			DiscordChannelKey? key = null;
			if (!string.IsNullOrWhiteSpace(request.Lock))
			{
				switch (await KeyAsync(services, request.Lock, cancellationToken))
				{
					case DiscordChannelKey valid:
						key = valid;
						break;
					case Error<string> error:
						return Answer(error.Value, "error");
				}
			}

			using var timeout = Timeout(cancellationToken);
			var actor = Account(user)!;
			return await relay.MakeAsync(category, name, $"account:{actor}", new SecretAuthor(actor, user.Identity?.Name ?? actor), key, timeout.Token) switch
			{
				DiscordChannelLink link => await LinkedAsync(feeds, link, await gate.GateAsync(link.ChannelId, timeout.Token)),
				Error<string> error => Answer(error.Value, "error"),
			};
		});

		// Discord cannot undo this, so the channel's name comes with it.
		group.MapDelete("channels/{channelId}/made", async (string channelId, string? name, DiscordRelay relay, CancellationToken cancellationToken) =>
		{
			using var timeout = Timeout(cancellationToken);
			if (Parse(channelId) is not { } id) return Answer("That is not a Discord channel id.", "error");
			return await relay.DeleteAsync(id, name ?? "", timeout.Token) switch
			{
				DiscordChannelLink link => Answer($"Deleted #{link.ChannelName} on Discord. Its feed discord/{link.FeedKey} stays, with its lines.", "ok"),
				Error<string> error => Answer(error.Value, "error"),
				_ => Answer("That channel is not linked.", "warn"),
			};
		});

		group.MapGet("roles", (DiscordRoleMaps maps, IDiscordRoleStore store) => Roles(maps, store));

		group.MapPost("roles", async (DiscordMapRequest request, ClaimsPrincipal user, DiscordRoleMaps maps,
			IAdministrativeCapabilityService capabilities, CancellationToken cancellationToken) =>
		{
			var actor = Account(user)!;
			var context = await capabilities.GetContextAsync(new CapabilityActor(actor), cancellationToken);
			return await maps.MapAsync(context, $"account:{actor}", request.Role, request.DiscordRole, request.Confirm, cancellationToken) switch
			{
				DiscordRoleMappingStatus { Problem: { } problem } status => Answer(
					$"{status.Mapping.RoleName} is mapped to {status.Mapping.Slug}, but nothing changes on Discord until it is fixed: {problem}.", "warn"),
				DiscordRoleMappingStatus status => Answer(
					$"{status.Mapping.RoleName} is mapped to {status.Mapping.Slug}. Linked members whose account holds {status.Mapping.Slug} get it, and anyone else loses it.", "ok"),
				Error<string> error => Answer(error.Value, "error"),
			};
		});

		group.MapDelete("roles/{roleId}", async (string roleId, DiscordRoleMaps maps, CancellationToken cancellationToken)
			=> await maps.UnmapAsync(roleId, cancellationToken) switch
			{
				DiscordRoleMapping mapping => Answer($"{mapping.RoleName} is no longer mapped to {mapping.Slug}. Members keep it as it is.", "ok"),
				Error<string> error => Answer(error.Value, "warn"),
			});

		group.MapPut("roles/{roleId}/mode", async (string roleId, DiscordModeRequest request, DiscordRoleMaps maps,
			CancellationToken cancellationToken) =>
		{
			if (!Enum.TryParse<DiscordRoleMode>(request.Mode, ignoreCase: true, out var mode))
			{
				return Answer("The mode is report or enforce.", "error");
			}

			return await maps.ModeAsync(roleId, mode, cancellationToken) switch
			{
				DiscordRoleMapping { Mode: DiscordRoleMode.Enforce } mapping => Answer(
					$"A change to {mapping.RoleName} made by hand on Discord is put back at once, and still listed.", "ok"),
				DiscordRoleMapping mapping => Answer(
					$"A change to {mapping.RoleName} made by hand on Discord is listed and left for you to decide.", "ok"),
				Error<string> error => Answer(error.Value, "warn"),
			};
		});

		// Puts the game's answer back for every member changed by hand, on one role or, with no id, on all.
		group.MapPost("roles/settle/{roleId?}", (string? roleId, DiscordRoleMaps maps, IDiscordRoles discord) =>
		{
			if (roleId is null)
			{
				discord.Settle(null);
				return Answer("Putting every role changed by hand back to the game's roles.", "ok");
			}

			if (maps.Lookup(roleId) is not { } mapping)
			{
				return Answer("That is not a mapped Discord role.", "warn");
			}

			discord.Settle(mapping.RoleId);
			return Answer($"Putting {mapping.RoleName} back to the game's roles wherever it was changed by hand.", "ok");
		});

		group.MapGet("members", async (string? search, IDiscordAccountStore store, IAccountService accounts,
			CancellationToken cancellationToken) =>
		{
			List<DiscordMemberView> members = [];
			foreach (var link in store.List().Where(link => link.Linked).OrderByDescending(link => link.LinkedAt))
			{
				var name = (await accounts.GetByIdAsync(link.AccountId, cancellationToken))?.Username;
				if (search is not { Length: > 0 } || Matches(search, link.Username, name, Id(link.UserId)))
				{
					members.Add(new DiscordMemberView(Id(link.UserId), link.Username, link.AccountId, name, link.LinkedAt));
				}
			}

			return members;
		});

		group.MapDelete("members/{userId}", async (string userId, DiscordAccounts accounts, CancellationToken cancellationToken)
			=> Parse(userId) is { } id && await accounts.UnlinkUserAsync(id, cancellationToken) is DiscordAccountLink link
				? Answer($"Unlinked {link.Username}. They lose the Linked role and every mapped role.", "ok")
				: Answer("That Discord user is not linked.", "warn"));
	}

	public static DiscordConnectionView Connection(DiscordGatewayState state, DiscordSettings settings)
	{
		var setup = DiscordSetup.View(state, settings.MirrorBans, settings.Category is not null);
		return new DiscordConnectionView(JsonName(state.Status.ToString()), state.BotName, setup.InviteUrl, state.Guilds,
			setup.Steps.Select(step => new DiscordSetupStepView(step.Key, step.Title, step.Done, step.Todo, step.Link)).ToList(),
			settings.MirrorBans);
	}

	public static DiscordChannelView Channel(DiscordLinkStatus status, IReadOnlyList<string>? openTo,
		IReadOnlyList<string>? alsoSeenBy = null, string? setBy = null)
		=> new(Id(status.Link.ChannelId), status.Link.ChannelName, status.Link.GuildName,
			$"{DiscordChannelLink.FeedKind}/{status.Link.FeedKey}",
			status.State switch
			{
				DiscordLinkState.Faulted => "stopped",
				DiscordLinkState.Backlogged => "backlogged",
				_ => "ok",
			},
			status.Depth, status.Link.Fault?.Reason, openTo, status.Link.LinkedAt, status.Link.Unrestricted, status.Link.PermissionProblem)
		{
			Lock = status.Link.Key is { } key
				? new DiscordChannelLockView(key.Lock, key.Applied, key.Granted.Count, key.Problem, alsoSeenBy) { SetBy = setBy }
				: null,
			Made = status.Link.Made,
		};

	public static DiscordRolesView Roles(DiscordRoleMaps maps, IDiscordRoleStore store)
	{
		var mappings = maps.List()
			.Select(status => new DiscordRoleMappingView(Id(status.Mapping.RoleId), status.Mapping.RoleName, status.Mapping.Slug,
				JsonName(status.Mapping.Mode.ToString()), status.Problem, status.Drift, status.Mapping.MappedAt))
			.ToList();
		var drift = store.Drift()
			.SelectMany(record => store.Mapping(record.RoleId) is { } mapping
				? record.Members.Select(member => new DiscordDriftView(Id(mapping.RoleId), mapping.RoleName, mapping.Slug,
					Id(member.UserId), member.UserName, member.Added, member.At))
				: [])
			.OrderBy(member => member.At)
			.ToList();
		return new DiscordRolesView(mappings, drift);
	}

	/// <summary>A lock typed in the portal. The Discord Bridge holds it, as it holds the feed kind's locks.</summary>
	private static async Task<Result<DiscordChannelKey>> KeyAsync(IServiceProvider services, string text, CancellationToken cancellationToken)
	{
		if (await services.GetRequiredService<IFeedService>().GetKindAsync(DiscordChannelLink.FeedKind) is not SharpFeedKind kind)
		{
			return new Error<string>("Install the discord package first: its Discord Bridge holds the lock.");
		}

		var key = new DiscordChannelKey(text.Trim(), kind.Owner.ToString());
		return await services.GetRequiredService<IDiscordKeyCheck>().ProblemAsync(key, cancellationToken) is { } problem
			? new Error<string>(problem)
			: key;
	}

	private static async Task<IResult> LockAsync(IDiscordChannelGate gate, DiscordChannelLink link, DiscordChannelKey key, CancellationToken cancellationToken)
	{
		using var timeout = Timeout(cancellationToken);
		return await gate.KeyAsync(link.ChannelId, key.Lock, key.Holder, timeout.Token) is { } problem
			? Answer($"Could not change access in #{link.ChannelName}: {problem}", "error")
			: Answer($"Only members who pass {key.Lock} see #{link.ChannelName} and post there. Letting them in now.", "ok");
	}

	private static async Task<IResult> LinkedAsync(IFeedService feeds, DiscordChannelLink link, string? gateProblem)
	{
		var linked = $"{(link.Made ? "Created and linked" : "Linked")} #{link.ChannelName} in {link.GuildName}. Lines sent on the feed discord/{link.FeedKey} are posted there.";
		if (await feeds.GetKindAsync(DiscordChannelLink.FeedKind) is Error<string>)
		{
			return Answer($"{linked} Install the discord package for the feed kind they are sent on.", "warn");
		}

		return (gateProblem, link.Key) switch
		{
			(null, { } key) => Answer($"{linked} Only members who pass {key.Lock} see it and post there.", "ok"),
			(null, null) => Answer($"{linked} Only linked members may post there.", "ok"),
			(_, not null) => Answer($"{linked} It is not hidden from everyone else yet, so nothing is posted there: {gateProblem}", "warn"),
			_ => Answer($"{linked} It is still open to everyone: {gateProblem} Fix that, then gate it again.", "warn"),
		};
	}

	private static bool Matches(string search, params string?[] values)
		=> values.Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);

	private static IResult Answer(string message, string kind) => Results.Ok(new DiscordAdminAnswer(message, kind));

	private static CancellationTokenSource Timeout(CancellationToken cancellationToken)
	{
		var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(DiscordTimeout);
		return timeout;
	}

	private static string? Account(ClaimsPrincipal user)
		=> user.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } account ? account : null;

	private static ulong? Parse(string id)
		=> ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

	private static string Id(ulong id) => id.ToString(CultureInfo.InvariantCulture);

	/// <summary>An enum member's name as the views carry it: camel case.</summary>
	private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
