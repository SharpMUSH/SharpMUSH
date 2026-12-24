using System.Collections.Concurrent;
using System.Text;
using Mediator;
using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Authentication;

namespace SharpMUSH.Tests.Throttling;

/// <summary>What the game does with a line as it arrives from the connection server.</summary>
public class ConnectionThrottleTests
{
	private const long Handle = 42;
	private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
	private readonly INotifyService _notify = Substitute.For<INotifyService>();

	private ConnectionThrottle Throttle(uint limit, DBRef? player)
	{
		var metadata = new ConcurrentDictionary<string, string>();
		var connections = Substitute.For<IConnectionService>();
		connections.Get(Handle).Returns(new IConnectionService.ConnectionData(Handle, player,
			player is null ? IConnectionService.ConnectionState.Connected : IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, metadata));
		connections.When(c => c.Update(Handle, Arg.Any<string>(), Arg.Any<string>()))
			.Do(call => metadata[call.ArgAt<string>(1)] = call.ArgAt<string>(2));
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(ValueTask.FromResult<AnyOptionalSharpObject>((AnySharpObject)AdministrativeCapabilityTests.Player(7)));
		var limits = EffectiveThrottles.Of(kind => new ThrottleSetting(kind == ThrottleLimit.InputLimit ? limit : 0, ThrottleSource.Config));
		return new ConnectionThrottle(ThrottleStub.With(limits), connections, mediator, _notify, _bus);
	}

	[Test]
	public async Task ThePlayersLimitIsToldToTheConnectionServerOnce()
	{
		var throttle = Throttle(300, new DBRef(7, 1));

		await Assert.That(await throttle.AdmitAsync(Handle, 300, CancellationToken.None)).IsTrue();
		await Assert.That(await throttle.AdmitAsync(Handle, 301, CancellationToken.None)).IsFalse();

		await _bus.Received(1).Publish(Arg.Is<UpdateInputLimitMessage>(m => m.Handle == Handle && m.Limit == 300), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task BeforeLoginNothingIsToldAndTheGuestLimitHolds()
	{
		var throttle = Throttle(300, null);

		await Assert.That(await throttle.AdmitAsync(Handle, 301, CancellationToken.None)).IsFalse();
		await Assert.That(_bus.ReceivedCalls()).IsEmpty();
	}

	/// <summary>The connection server refused it under a limit raised since: the player is asked to send it again.</summary>
	[Test]
	[Arguments(300u, 0)]
	[Arguments(1000u, 1)]
	public async Task ALineRefusedUnderAnOldLimitIsAskedForAgain(uint limit, int asked)
	{
		await Throttle(limit, new DBRef(7, 1)).RefusedAsync(Handle, 500, CancellationToken.None);

		await Assert.That(_notify.ReceivedCalls().Count()).IsEqualTo(asked);
	}
}
