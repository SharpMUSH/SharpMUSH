using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Tests.Throttling;

/// <summary>What one player may send and be sent for, and how their allowance comes back.</summary>
public class PlayerThrottleTests
{
	private sealed class Clock : TimeProvider
	{
		private long _ticks;
		public override long TimestampFrequency => TimeSpan.TicksPerSecond;
		public override long GetTimestamp() => _ticks;
		public void Pass(TimeSpan time) => _ticks += time.Ticks;
	}

	private readonly Clock _clock = new();
	private readonly List<ThrottleLimit> _refused = [];

	private PlayerThrottle Throttle(uint inputLimit = 0, uint inputRate = 0, uint outputRate = 0)
		=> new(new DBRef(7, 1), null, Limits(inputLimit, inputRate, outputRate), _clock, (_, limit) => _refused.Add(limit));

	private static EffectiveThrottles Limits(uint inputLimit = 0, uint inputRate = 0, uint outputRate = 0, uint outputLimit = 0)
		=> EffectiveThrottles.Of(limit => new ThrottleSetting(limit switch
		{
			ThrottleLimit.InputLimit => inputLimit,
			ThrottleLimit.InputRate => inputRate,
			ThrottleLimit.OutputRate => outputRate,
			ThrottleLimit.OutputLimit => outputLimit,
			_ => 0
		}, ThrottleSource.Config));

	[Test]
	public async Task ALineLongerThanTheLimitIsRefused()
	{
		var throttle = Throttle(inputLimit: 200);

		await Assert.That(throttle.TryLine(200)).IsNull();
		await Assert.That(throttle.TryLine(201)).IsEqualTo(ThrottleLimit.InputLimit);
		await Assert.That(_refused).IsEquivalentTo([ThrottleLimit.InputLimit]);
	}

	[Test]
	public async Task WithNoLimitTheGamesCeilingStillHolds()
	{
		var throttle = Throttle();

		await Assert.That(throttle.TryLine((int)ThrottleLimits.MaximumLength)).IsNull();
		await Assert.That(throttle.TryLine((int)ThrottleLimits.MaximumLength + 1)).IsEqualTo(ThrottleLimit.InputLimit);
	}

	[Test]
	public async Task LinesPastTheRateAreRefusedUntilTheAllowanceRefills()
	{
		var throttle = Throttle(inputRate: 60);
		for (var i = 0; i < 60; i++) await Assert.That(throttle.TryLine(1)).IsNull();
		await Assert.That(throttle.TryLine(1)).IsEqualTo(ThrottleLimit.InputRate);

		_clock.Pass(TimeSpan.FromSeconds(2));

		await Assert.That(throttle.TryLine(1)).IsNull();
		await Assert.That(throttle.TryLine(1)).IsNull();
		await Assert.That(throttle.TryLine(1)).IsEqualTo(ThrottleLimit.InputRate);
	}

	[Test]
	public async Task ANewLimitAppliesAtOnce()
	{
		var throttle = Throttle();
		for (var i = 0; i < 100; i++) throttle.TryLine(1);

		throttle.Limits = Limits(inputRate: 1);

		await Assert.That(throttle.TryLine(1)).IsNull();
		await Assert.That(throttle.TryLine(1)).IsEqualTo(ThrottleLimit.InputRate);
	}

	[Test]
	public async Task OneMessageToARoomCountsOnceAndReachesEveryoneOrNoOne()
	{
		var throttle = Throttle(outputRate: 150);
		var passed = Enumerable.Range(10, 50).Select(n => throttle.TrySend(new DBRef(n, 1), new string('x', 100))).ToArray();
		var refused = Enumerable.Range(10, 50).Select(n => throttle.TrySend(new DBRef(n, 1), new string('y', 100))).ToArray();

		await Assert.That(passed).DoesNotContain(false);
		await Assert.That(refused).DoesNotContain(true);
		await Assert.That(_refused.Count).IsEqualTo(1).Because("one message was refused, not fifty");
	}

	[Test]
	public async Task TheSameTextSentAgainToOnePersonCountsAgain()
	{
		var throttle = Throttle(outputRate: 160);
		var victim = new DBRef(10, 1);

		await Assert.That(throttle.TrySend(victim, "hi")).IsTrue();
		await Assert.That(throttle.TrySend(victim, "hi")).IsTrue();
		await Assert.That(throttle.TrySend(victim, "hi")).IsFalse().Because("each short message costs 80");
	}

	[Test]
	public async Task TheSameTextSentLaterToSomeoneElseIsANewMessage()
	{
		var throttle = Throttle(outputRate: 80);
		await Assert.That(throttle.TrySend(new DBRef(10, 1), "hi")).IsTrue();

		_clock.Pass(TimeSpan.FromSeconds(2));
		await Assert.That(throttle.TrySend(new DBRef(11, 1), "hi")).IsFalse().Because("the first took the whole allowance");

		_clock.Pass(TimeSpan.FromMinutes(1));
		await Assert.That(throttle.TrySend(new DBRef(12, 1), "hi")).IsTrue().Because("the allowance has refilled");
	}

	[Test]
	public async Task ALowerOutputLimitHoldsForWorkAlreadyQueued()
	{
		var throttle = Throttle();
		var queued = ParserState.RootFor(new DBRef(7, 1)) with
		{
			OutputLimit = throttle.Limits.OutputCeiling,
			Throttle = throttle
		};
		await Assert.That(FunctionLimits.ExceedsOutput(queued, 5000)).IsFalse();

		throttle.Limits = Limits(outputLimit: 1000);

		await Assert.That(FunctionLimits.ExceedsOutput(queued, 1001)).IsTrue();
		await Assert.That(FunctionLimits.ExceedsOutput(queued with { OutputLimit = 500 }, 501)).IsTrue()
			.Because("a stricter evaluation keeps its own ceiling");
	}

	[Test]
	public async Task WhatThePlayerSeesThemselvesNeverCounts()
	{
		var throttle = Throttle(outputRate: 80);

		for (var i = 0; i < 20; i++)
			await Assert.That(throttle.TrySend(new DBRef(7, 1), $"line {i}")).IsTrue();
	}
}
