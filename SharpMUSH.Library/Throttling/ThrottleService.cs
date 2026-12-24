using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Throttling;

/// <summary>
/// Works out the limits on each player's input and output, and keeps what is left of their rates. For each limit the first
/// of these that sets it decides: the player's own <c>@throttle</c>, the lowest of the roles assigned to them or their
/// account, the game's <c>@config</c> option (the guest one for a guest). #1 has no limits.
/// </summary>
public interface IThrottleService
{
	/// <summary>The limits on <paramref name="player"/>, and where each comes from.</summary>
	ValueTask<EffectiveThrottles> ResolveAsync(AnySharpObject player, CancellationToken cancellationToken = default);

	/// <summary>The player's running throttle, with its limits brought up to date.</summary>
	ValueTask<PlayerThrottle> ForPlayerAsync(AnySharpObject player, CancellationToken cancellationToken = default);

	/// <summary>The running throttle of a connection no one is logged in on: the guest limits.</summary>
	PlayerThrottle ForConnection(IConnectionService.ConnectionData connection);

	/// <summary>Sets one of <paramref name="player"/>'s own limits, or takes it off when <paramref name="value"/> is null, at once.</summary>
	ValueTask SetAsync(SharpPlayer player, ThrottleLimit limit, uint? value, CancellationToken cancellationToken = default);

	/// <summary>Takes off every limit of <paramref name="player"/>'s own, at once.</summary>
	ValueTask ClearAsync(SharpPlayer player, CancellationToken cancellationToken = default);

	/// <summary>Who went over a limit in the last day, latest first.</summary>
	IReadOnlyList<ThrottleRecord> Recent();

	/// <summary>The notices to deliver, for the one worker that delivers them.</summary>
	ChannelReader<ThrottleNotice> Notices { get; }
}

/// <inheritdoc />
public sealed class ThrottleService(
	IMediator mediator,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	ILogger<ThrottleService> logger,
	TimeProvider clock) : IThrottleService
{
	/// <summary>How often one player is told they are over one limit.</summary>
	public static readonly TimeSpan TellEvery = TimeSpan.FromSeconds(10);

	/// <summary>How often <c>PLAYER`THROTTLE</c> is raised for one player and limit.</summary>
	public static readonly TimeSpan EventEvery = TimeSpan.FromMinutes(1);

	/// <summary>How long a record is kept after the last refusal.</summary>
	public static readonly TimeSpan KeepRecords = TimeSpan.FromDays(1);

	/// <summary>The most records kept; past it the one quiet longest goes.</summary>
	public const int MaxRecords = 500;

	private sealed class Tally
	{
		public required ThrottleRecord Record { get; set; }
		public DateTimeOffset ToldAt { get; set; } = DateTimeOffset.MinValue;
		public DateTimeOffset RaisedAt { get; set; } = DateTimeOffset.MinValue;
		public int Unraised { get; set; }
	}

	private readonly ConcurrentDictionary<DBRef, PlayerThrottle> _players = new();
	private readonly ConditionalWeakTable<IConnectionService.BindingLifetime, PlayerThrottle> _connections = new();
	private readonly Dictionary<(DBRef? Player, long? Handle, ThrottleLimit Limit), Tally> _tallies = [];
	private readonly Lock _gate = new();
	private readonly SemaphoreSlim _writing = new(1, 1);

	// Bounded and dropping: a notice nobody has read yet is worth less than the memory a flood would take.
	private readonly Channel<ThrottleNotice> _notices = Channel.CreateBounded<ThrottleNotice>(
		new BoundedChannelOptions(1024) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

	public ChannelReader<ThrottleNotice> Notices => _notices.Reader;

	public async ValueTask<EffectiveThrottles> ResolveAsync(AnySharpObject player, CancellationToken cancellationToken = default)
	{
		if (player.IsGod()) return EffectiveThrottles.Unlimited;

		var own = await PlayerThrottleSettings.ReadAsync(mediator, player.Object().DBRef, cancellationToken);
		var grants = await player.Object().Grants.WithCancellation(cancellationToken);
		var roles = grants.Roles.Where(held => held.Source != RoleSource.Implicit && held.Role.Limits.Count > 0)
			.Select(held => held.Role)
			.ToArray();
		var options = configuration.CurrentValue.Limit;
		var guest = await player.IsGuest();
		return EffectiveThrottles.Of(limit =>
			own.TryGetValue(limit, out var value) ? new ThrottleSetting(value, ThrottleSource.Player)
			: Strictest(roles, limit) ?? FromConfig(options, limit, guest));
	}

	/// <summary>The lowest value among the roles that set the limit; one that sets no limit counts as the highest.</summary>
	private static ThrottleSetting? Strictest(SharpRole[] roles, ThrottleLimit limit)
	{
		var name = ThrottleLimits.NameOf(limit);
		var strictest = roles.Where(role => role.Limits.ContainsKey(name))
			.OrderBy(role => role.Limits[name] == 0 ? uint.MaxValue : role.Limits[name])
			.ThenBy(role => role.Slug, StringComparer.Ordinal)
			.FirstOrDefault();
		return strictest is null ? null : new ThrottleSetting(strictest.Limits[name], ThrottleSource.Role, strictest.Slug);
	}

	private static ThrottleSetting FromConfig(LimitOptions options, ThrottleLimit limit, bool guest) => new(
		(limit, guest) switch
		{
			(ThrottleLimit.InputLimit, false) => options.InputLimit,
			(ThrottleLimit.InputLimit, true) => options.GuestInputLimit,
			(ThrottleLimit.InputRate, false) => options.InputRate,
			(ThrottleLimit.InputRate, true) => options.GuestInputRate,
			(ThrottleLimit.OutputLimit, false) => options.OutputLimit,
			(ThrottleLimit.OutputLimit, true) => options.GuestOutputLimit,
			(_, false) => options.OutputRate,
			(_, true) => options.GuestOutputRate
		},
		guest ? ThrottleSource.GuestConfig : ThrottleSource.Config);

	public async ValueTask<PlayerThrottle> ForPlayerAsync(AnySharpObject player, CancellationToken cancellationToken = default)
	{
		var limits = await ResolveAsync(player, cancellationToken);
		var throttle = _players.GetOrAdd(player.Object().DBRef, dbref => new PlayerThrottle(dbref, null, limits, clock, Refused));
		throttle.Limits = limits;
		return throttle;
	}

	public PlayerThrottle ForConnection(IConnectionService.ConnectionData connection)
	{
		var options = configuration.CurrentValue.Limit;
		var limits = EffectiveThrottles.Of(limit => FromConfig(options, limit, guest: true));
		var throttle = _connections.GetValue(connection.Binding,
			_ => new PlayerThrottle(null, connection.Handle, limits, clock, Refused));
		throttle.Limits = limits;
		return throttle;
	}

	public async ValueTask SetAsync(SharpPlayer player, ThrottleLimit limit, uint? value, CancellationToken cancellationToken = default)
		=> await WriteAsync(player, settings =>
		{
			if (value is { } number) settings[limit] = number;
			else settings.Remove(limit);
		}, cancellationToken);

	public async ValueTask ClearAsync(SharpPlayer player, CancellationToken cancellationToken = default)
		=> await WriteAsync(player, settings => settings.Clear(), cancellationToken);

	private async ValueTask WriteAsync(SharpPlayer player, Action<Dictionary<ThrottleLimit, uint>> change, CancellationToken cancellationToken)
	{
		await _writing.WaitAsync(cancellationToken);
		try
		{
			var settings = new Dictionary<ThrottleLimit, uint>(
				await PlayerThrottleSettings.ReadAsync(mediator, player.Object.DBRef, cancellationToken));
			change(settings);
			await PlayerThrottleSettings.WriteAsync(mediator, player, settings, cancellationToken);
		}
		finally { _writing.Release(); }

		// What the player already has running hears of it now rather than at their next line.
		await ForPlayerAsync(player, cancellationToken);
	}

	public IReadOnlyList<ThrottleRecord> Recent()
	{
		lock (_gate)
		{
			Forget(clock.GetUtcNow());
			return _tallies.Values.Select(tally => tally.Record).OrderByDescending(record => record.LastAt).ToArray();
		}
	}

	private void Refused(PlayerThrottle throttle, ThrottleLimit limit)
	{
		var value = throttle.Limits.Enforced(limit);
		var now = clock.GetUtcNow();
		bool tell;
		var raise = 0;
		lock (_gate)
		{
			var key = (throttle.Player, throttle.Handle, limit);
			if (!_tallies.TryGetValue(key, out var tally))
			{
				if (_tallies.Count >= MaxRecords) Forget(now);
				if (_tallies.Count >= MaxRecords) _tallies.Remove(_tallies.MinBy(entry => entry.Value.Record.LastAt).Key);
				_tallies[key] = tally = new Tally { Record = new(throttle.Player, throttle.Handle, limit, value, 0, now, now) };
			}

			tally.Record = tally.Record with { Value = value, Count = tally.Record.Count + 1, LastAt = now };
			tally.Unraised++;
			tell = now - tally.ToldAt >= TellEvery;
			if (tell) tally.ToldAt = now;
			if (now - tally.RaisedAt >= EventEvery)
			{
				tally.RaisedAt = now;
				(raise, tally.Unraised) = (tally.Unraised, 0);
			}
		}

		if (raise > 0)
			logger.LogInformation("{Player} went over {Limit} ({Value}), {Count} times since this was last logged",
				throttle.Player?.ToString() ?? $"descriptor {throttle.Handle}", ThrottleLimits.NameOf(limit), value, raise);
		if (tell || raise > 0)
			_notices.Writer.TryWrite(new ThrottleNotice(throttle.Player, throttle.Handle, limit, value, tell, raise));
	}

	private void Forget(DateTimeOffset now)
	{
		foreach (var quiet in _tallies.Where(entry => now - entry.Value.Record.LastAt > KeepRecords).Select(entry => entry.Key).ToArray())
			_tallies.Remove(quiet);
	}
}
