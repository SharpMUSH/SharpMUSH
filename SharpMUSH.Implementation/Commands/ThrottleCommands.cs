using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

/// <summary>
/// <c>@throttle</c>: the limits on what one player may send into the game or have it produce, and who has gone over
/// theirs. The same limits are set for a role with <c>@role/limit</c> and for everyone with <c>@config</c>
/// (<see cref="IThrottleService"/>).
/// </summary>
public partial class Commands
{
	[SharpCommand(Name = "@THROTTLE", Switches = ["CLEAR", "RECENT"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged,
		MinArgs = 0, MaxArgs = 2, ParameterNames = ["player", "limit value"])]
	public async ValueTask<Option<CallState>> Throttle(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.PlayersModerate)) is PermissionRefusal refused)
			return await NotifyService.PermissionDenied(executor, refused);

		var throttles = parser.ServiceProvider.GetRequiredService<IThrottleService>();
		var switches = parser.CurrentState.Switches.ToArray();
		var name = PlainArgument(parser, "0").Trim();
		if (switches.Contains("RECENT") || (name.Length == 0 && switches.Length == 0))
			return await ShownAsync(executor, await RecentThrottlesAsync(parser, throttles));
		if (name.Length == 0) return await ThrottleRefusedAsync(executor, "Usage: @throttle/clear <player>[=<limit>]. See help @throttle.");

		if (await LocateService.LocatePlayerAndNotifyIfInvalid(parser, executor, executor, name.TrimStart('*'))
				is not (AnySharpObject target and SharpPlayer player))
			return new CallState(ErrorMessages.Returns.NoSuchPlayer);

		var value = PlainArgument(parser, "1").Trim();
		var clear = switches.Contains("CLEAR");
		if (!clear && value.Length == 0) return await ShownAsync(executor, await PlayerThrottlesAsync(parser, throttles, target));

		if (target.IsGod()) return await ThrottleRefusedAsync(executor, $"{player.Object.Name} is #1, which has no limits.");
		var mine = await Capabilities(parser).GetObjectGrantsAsync(executor, ExecutionBudget.CurrentToken);
		var theirs = await Capabilities(parser).GetObjectGrantsAsync(target, ExecutionBudget.CurrentToken);
		if (!RoleHierarchy.Outranks(mine.Context, theirs.Context.TopPriority))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Outranked(target));

		return clear
			? await ClearThrottleAsync(executor, throttles, player, value)
			: await SetThrottleAsync(executor, throttles, player, value);
	}

	private async ValueTask<CallState> SetThrottleAsync(AnySharpObject executor, IThrottleService throttles, SharpPlayer player, string text)
	{
		var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length != 2) return await ThrottleRefusedAsync(executor, "Usage: @throttle <player>=<limit> <value|none>. See help @throttle.");
		if (!ThrottleLimits.TryParseName(words[0], out var limit)) return await ThrottleRefusedAsync(executor, ThrottleLimits.UnknownName(words[0]));
		if (!ThrottleLimits.TryParseValue(limit, words[1], out var value)) return await ThrottleRefusedAsync(executor, ThrottleLimits.ValueRule(limit));

		await throttles.SetAsync(player, limit, value, ExecutionBudget.CurrentToken);
		await Audit.RecordAsync(executor, AuditActions.PlayerThrottle, AuditTargets.Of(player), $"{ThrottleLimits.NameOf(limit)}={ThrottleLimits.Format(value)}");
		return await ShownAsync(executor, MarkupText.Plain($"{player.Object.Name}: {ThrottleLimits.Describe(limit, value)}."));
	}

	private async ValueTask<CallState> ClearThrottleAsync(AnySharpObject executor, IThrottleService throttles, SharpPlayer player, string name)
	{
		if (name.Length == 0)
		{
			await throttles.ClearAsync(player, ExecutionBudget.CurrentToken);
			await Audit.RecordAsync(executor, AuditActions.PlayerThrottle, AuditTargets.Of(player), "cleared");
			return await ShownAsync(executor, MarkupText.Plain($"{player.Object.Name} has no limits of their own now. Their roles and the game's options decide."));
		}

		if (!ThrottleLimits.TryParseName(name, out var limit)) return await ThrottleRefusedAsync(executor, ThrottleLimits.UnknownName(name));
		await throttles.SetAsync(player, limit, null, ExecutionBudget.CurrentToken);
		await Audit.RecordAsync(executor, AuditActions.PlayerThrottle, AuditTargets.Of(player), $"{ThrottleLimits.NameOf(limit)} cleared");
		return await ShownAsync(executor, MarkupText.Plain($"{player.Object.Name} has no {ThrottleLimits.NameOf(limit)} of their own now. Their roles and the game's options decide."));
	}

	private async ValueTask<CallState> ThrottleRefusedAsync(AnySharpObject executor, string message)
	{
		await NotifyService.Notify(executor, message);
		return new CallState($"#-1 {message.ToUpperInvariant()}");
	}

	private async ValueTask<CallState> ShownAsync(AnySharpObject executor, MString output)
	{
		await NotifyService.Notify(executor, output);
		return new CallState(output);
	}

	private static async ValueTask<MString> PlayerThrottlesAsync(IMUSHCodeParser parser, IThrottleService throttles, AnySharpObject target)
	{
		var limits = await throttles.ResolveAsync(target, ExecutionBudget.CurrentToken);
		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Limit")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Value")) { Min = 10 },
				new TableColumn(MarkupText.Plain("Set by")) { Wrap = false, Priority = 2 },
			],
			ThrottleLimits.All.Select(limit => new[]
			{
				ThrottleLimits.NameOf(limit),
				ThrottleLimits.Amount(limit, limits[limit].Value),
				limits[limit].Source switch
				{
					ThrottleSource.Player => "@throttle",
					ThrottleSource.Role => $"role {limits[limit].Role}",
					ThrottleSource.GuestConfig => $"@config guest_{ThrottleLimits.NameOf(limit)}",
					ThrottleSource.Config => $"@config {ThrottleLimits.NameOf(limit)}",
					_ => "#1"
				}
			}));
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain($"Limits on {target.Object().Name}"), table), 78, parser.HouseLook());
	}

	private async ValueTask<MString> RecentThrottlesAsync(IMUSHCodeParser parser, IThrottleService throttles)
	{
		var recent = throttles.Recent().Take(50).ToArray();
		if (recent.Length == 0)
			return MarkupText.Plain("No one has gone over a limit in the last day.");

		var now = parser.ServiceProvider.GetService<TimeProvider>()?.GetUtcNow() ?? DateTimeOffset.UtcNow;
		var rows = new List<ImmutableArray<Block>>();
		foreach (var record in recent)
		{
			var who = record.Player is { } player
				? await Mediator.Send(new GetObjectNodeQuery(player), ExecutionBudget.CurrentToken) is AnySharpObject found
					? ServerLayout.CommandLink(found.Object().Name, $"@throttle #{player.Number}")
					: MarkupText.Plain($"#{player.Number}")
				: MarkupText.Plain($"descriptor {record.Handle}");
			rows.Add(
			[
				new TextBlock(who),
				new TextBlock(MarkupText.Plain(ThrottleLimits.NameOf(record.Limit))),
				new TextBlock(MarkupText.Plain(record.Value.ToString("N0", CultureInfo.InvariantCulture))),
				new TextBlock(MarkupText.Plain(record.Count.ToString("N0", CultureInfo.InvariantCulture))),
				new TextBlock(MarkupText.Plain(ElapsedSince(now - record.LastAt))),
			]);
		}

		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Player")) { Min = 10 },
				new TableColumn(MarkupText.Plain("Limit")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Value")) { Alignment = Alignment.Right, Wrap = false, Priority = 3 },
				new TableColumn(MarkupText.Plain("Times")) { Alignment = Alignment.Right, Wrap = false, Priority = 2 },
				new TableColumn(MarkupText.Plain("Last")) { Wrap = false },
			],
			rows);
		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Over a limit in the last day"), table), 78, parser.HouseLook());
	}

	private static string ElapsedSince(TimeSpan elapsed) => elapsed.TotalSeconds switch
	{
		< 60 => $"{(int)elapsed.TotalSeconds}s ago",
		< 3600 => $"{(int)elapsed.TotalMinutes}m ago",
		_ => $"{(int)elapsed.TotalHours}h ago"
	};
}
