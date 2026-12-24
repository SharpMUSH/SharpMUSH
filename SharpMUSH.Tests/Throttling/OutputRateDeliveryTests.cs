using System.Collections.Concurrent;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Tests.Throttling;

/// <summary><c>output_rate</c> where text is delivered: other people's connections stop hearing it, the player's own does not.</summary>
public class OutputRateDeliveryTests
{
	private static readonly DBRef Sender = new(43, null);
	private static readonly DBRef Reader = new(44, null);
	private const long SenderHandle = 8;
	private const long ReaderHandle = 9;

	private static IConnectionService.ConnectionData Connection(long handle, DBRef player) =>
		new(handle, player, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, new ConcurrentDictionary<string, string>());

	private static int Heard(IMessageBus bus, long handle) =>
		bus.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MarkupOutputMessage>().Count(m => m.Handle == handle);

	[Test]
	public async Task PastTheRateOthersHearNothingMoreAndThePlayerStillDoes()
	{
		var connections = Substitute.For<IConnectionService>();
		var own = Connection(SenderHandle, Sender);
		var other = Connection(ReaderHandle, Reader);
		connections.Get(SenderHandle).Returns(own);
		connections.Get(ReaderHandle).Returns(other);
		connections.Get(Sender).Returns(_ => new[] { own }.ToAsyncEnumerable());
		connections.Get(Reader).Returns(_ => new[] { other }.ToAsyncEnumerable());
		var bus = Substitute.For<IMessageBus>();
		var notify = new NotifyService(bus, connections, Substitute.For<ILocalizationService>(), DisabledRealityPolicy.Instance, null, null, null);
		var refused = new List<ThrottleLimit>();
		var throttle = new PlayerThrottle(Sender, null, EffectiveThrottles.Of(limit =>
			new ThrottleSetting(limit == ThrottleLimit.OutputRate ? 1000u : 0u, ThrottleSource.Player)), new StoppedClock(), (_, limit) => refused.Add(limit));

		using (OutputCeiling.Enter(ParserState.Empty with { Throttle = throttle }))
		{
			foreach (var letter in "abc")
			{
				await notify.Notify(Reader, new string(letter, 400), sender: null);
				await notify.Notify(Sender, new string(letter, 400), sender: null);
			}
		}

		await notify.Notify(Reader, "from someone else", sender: null);

		await Assert.That(Heard(bus, ReaderHandle)).IsEqualTo(3).Because("two of the three fit in 1000 characters, and nobody else is limited");
		await Assert.That(Heard(bus, SenderHandle)).IsEqualTo(3);
		await Assert.That(refused).IsEquivalentTo([ThrottleLimit.OutputRate]);
	}

	private sealed class StoppedClock : TimeProvider
	{
		public override long GetTimestamp() => 0;
	}
}
