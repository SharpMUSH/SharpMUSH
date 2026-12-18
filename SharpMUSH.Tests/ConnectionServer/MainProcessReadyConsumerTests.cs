using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Consumers;
using SharpMUSH.SocketServer.Services;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>When the main process starts, the connection server tells it the telnet ports players reach it on.</summary>
public class MainProcessReadyConsumerTests
{
	/// <summary>Nothing else sends the ports once the MSSP report has arrived, so a failed publish is tried again.</summary>
	[Test]
	public async Task AFailedListenerReportIsSentAgain()
	{
		var connections = Substitute.For<IConnectionServerService>();
		connections.GetAll().Returns([]);
		var notices = new EngineLifecycleNoticeService(connections, Substitute.For<IMarkupOutputRenderer>(),
			Substitute.For<IOutputTransformService>(), NullLogger<EngineLifecycleNoticeService>.Instance);
		var bus = Substitute.For<IMessageBus>();
		var attempts = 0;
		bus.Publish(Arg.Any<TelnetListenersMessage>(), Arg.Any<CancellationToken>())
			.Returns(_ => ++attempts == 1 ? Task.FromException(new InvalidOperationException("bus down")) : Task.CompletedTask);
		var consumer = new MainProcessReadyConsumer(notices, bus, new ConnectionServerOptions { TelnetPort = 4000 },
			NullLogger<MainProcessReadyConsumer>.Instance);

		await consumer.HandleAsync(new MainProcessReadyMessage(DateTimeOffset.UnixEpoch, "test")).WaitAsync(TimeSpan.FromSeconds(20));

		await Assert.That(attempts).IsEqualTo(2);
		await bus.Received(2).Publish(new TelnetListenersMessage(4000, 0), Arg.Any<CancellationToken>());
	}
}
