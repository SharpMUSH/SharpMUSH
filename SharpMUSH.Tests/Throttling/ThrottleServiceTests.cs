using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Tests.Authentication;
using SharpMUSH.Tests.Server;

namespace SharpMUSH.Tests.Throttling;

/// <summary>Which of a player's roles, their own settings and the game's options decide each limit, and who is told of a refusal.</summary>
public class ThrottleServiceTests
{
	private sealed class Clock : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
		public override DateTimeOffset GetUtcNow() => _now;
		public override long TimestampFrequency => TimeSpan.TicksPerSecond;
		public override long GetTimestamp() => _now.UtcTicks;
		public void Pass(TimeSpan time) => _now += time;
	}

	private readonly Clock _clock = new();

	private ThrottleService Service()
	{
		var mediator = Substitute.For<IMediator>();
		mediator.CreateStream(Arg.Any<GetAttributeQuery>(), Arg.Any<CancellationToken>())
			.Returns(_ => AsyncEnumerable.Empty<SharpAttribute>());
		var options = TestSharpMushOptions.Create();
		return new ThrottleService(mediator,
			new TestSharpMushOptions.FixedWrapper(options with { Limit = options.Limit with { InputRate = 300, GuestInputRate = 30 } }),
			NullLogger<ThrottleService>.Instance, _clock);
	}

	private static SharpRole Role(string slug, params (ThrottleLimit Limit, uint Value)[] limits) => new()
	{
		Slug = slug,
		Name = slug,
		Priority = 5,
		Limits = limits.ToDictionary(l => ThrottleLimits.NameOf(l.Limit), l => l.Value)
	};

	private static SharpPlayer Player(int number, params (SharpRole Role, RoleSource Source)[] roles)
		=> AdministrativeCapabilityTests.Player(number, grants: ObjectGrants.For(number, true, [.. BuiltInRoles.All, .. roles.Select(held => held.Role)],
			roles.Where(held => held.Source == RoleSource.Object).Select(held => held.Role.Slug), new Dictionary<string, PermissionState>(),
			new AccountGrants([.. roles.Where(held => held.Source == RoleSource.Account).Select(held => held.Role)], new Dictionary<string, PermissionState>()),
			[]));

	[Test]
	public async Task APlayerWithNothingSetHasTheGamesOptions()
	{
		var limits = await Service().ResolveAsync(Player(7));

		await Assert.That(limits.InputRate).IsEqualTo(new ThrottleSetting(300, ThrottleSource.Config));
	}

	[Test]
	public async Task GodHasNoLimits()
	{
		var limits = await Service().ResolveAsync(Player(1, (Role("slow", (ThrottleLimit.InputRate, 1)), RoleSource.Object)));

		await Assert.That(limits).IsEqualTo(EffectiveThrottles.Unlimited);
	}

	[Test]
	public async Task OfSeveralRolesTheLowestLimitApplies()
	{
		var player = Player(7,
			(Role("chatty", (ThrottleLimit.InputRate, 0)), RoleSource.Account),
			(Role("slow", (ThrottleLimit.InputRate, 20)), RoleSource.Object),
			(Role("slower", (ThrottleLimit.InputRate, 10)), RoleSource.Account));

		var limits = await Service().ResolveAsync(player);

		await Assert.That(limits.InputRate).IsEqualTo(new ThrottleSetting(10, ThrottleSource.Role, "slower"));
		await Assert.That(limits.OutputRate.Source).IsEqualTo(ThrottleSource.Config);
	}

	[Test]
	public async Task ARoleCanLiftTheGamesLimit()
	{
		var limits = await Service().ResolveAsync(Player(7, (Role("trusted", (ThrottleLimit.InputRate, 0)), RoleSource.Object)));

		await Assert.That(limits.InputRate).IsEqualTo(new ThrottleSetting(0, ThrottleSource.Role, "trusted"));
	}

	[Test]
	public async Task APlayerIsToldAtMostEveryTenSecondsAndTheEventIsRaisedAtMostEveryMinute()
	{
		var service = Service();
		var throttle = await service.ForPlayerAsync(Player(7, (Role("slow", (ThrottleLimit.InputRate, 1)), RoleSource.Object)));
		throttle.TryLine(1);

		throttle.TryLine(1);
		throttle.TryLine(1);
		_clock.Pass(TimeSpan.FromSeconds(10));
		throttle.TryLine(1);

		await Assert.That(service.Notices.TryRead(out var first)).IsTrue();
		await Assert.That((first!.Tell, first.EventCount)).IsEqualTo((true, 1));
		await Assert.That(service.Notices.TryRead(out var second)).IsTrue();
		await Assert.That((second!.Tell, second.EventCount)).IsEqualTo((true, 0));
		await Assert.That(service.Notices.TryRead(out _)).IsFalse();
		await Assert.That(service.Recent().Single().Count).IsEqualTo(3);
	}

	[Test]
	public async Task WithNoLimitTheRecordNamesTheGamesCeiling()
	{
		var service = Service();
		var throttle = await service.ForPlayerAsync(Player(7, (Role("storyteller", (ThrottleLimit.OutputLimit, 0)), RoleSource.Object)));
		throttle.OutputTooLong();

		await Assert.That(service.Recent().Single().Value).IsEqualTo((uint)ThrottleLimits.MaximumLength);
	}

	[Test]
	public async Task ARecordIsForgottenAfterADay()
	{
		var service = Service();
		var throttle = await service.ForPlayerAsync(Player(7));
		throttle.OutputTooLong();

		_clock.Pass(ThrottleService.KeepRecords + TimeSpan.FromSeconds(1));

		await Assert.That(service.Recent()).IsEmpty();
	}

	[Test]
	[Arguments("input_rate=60 output_rate=none", "input_rate=60 output_rate=none")]
	[Arguments("output_rate=none  input_rate=60 nonsense wealth=3 input_limit=2", "input_rate=60 output_rate=none")]
	[Arguments("", "")]
	public async Task StoredSettingsReadBackAndLeaveOutWhatDoesNotRead(string stored, string expected)
		=> await Assert.That(PlayerThrottleSettings.Format(PlayerThrottleSettings.Parse(stored))).IsEqualTo(expected);
}
