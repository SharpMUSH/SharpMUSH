using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Tests.ConnectionServer.TestSchedulers;

namespace SharpMUSH.Tests.ConnectionServer;

public class ConnectionCleanupServiceTests
{
	[Test]
	public async Task OneFailedRecordDoesNotPreventOtherRecordsFromBeingCleaned()
	{
		var store = Substitute.For<IConnectionStateStore>();
		var bus = Substitute.For<IMessageBus>();
		var records = Enumerable.Range(1, 20).Select(handle => ((long)handle, new ConnectionStateData
		{
			Handle = handle, State = "Connected", ConnectionType = "telnet", IpAddress = "ip", Hostname = "host",
			ConnectedAt = DateTimeOffset.UtcNow, LastSeen = DateTimeOffset.UtcNow,
			Metadata = new() { ["SessionId"] = $"session-{handle}" }
		})).ToArray();
		store.GetAllConnectionsAsync(Arg.Any<CancellationToken>()).Returns(records);
		store.RemoveConnectionAsync(1, Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("failed record")));
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, Substitute.For<IConnectionServerService>(), bus,
			Substitute.For<IDescriptorGeneratorService>(), new TerminalReplayStore(), new ResumeTokenService(),
			new SessionSinkRegistry(), new DetachedSessionTracker(new ManualScheduler()), TimeSpan.FromMinutes(2));
		var cleanup = new ConnectionCleanupService(store, NullLogger<ConnectionCleanupService>.Instance,
			pump, new ConfigurationBuilder().Build(), bus, new ResumeTokenService());

		await cleanup.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(3));

		await store.Received(20).RemoveConnectionAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
		await bus.Received(19).Publish(Arg.Any<ConnectionClosedMessage>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_browser_session_whose_hold_ran_out_while_no_server_held_it_is_kept_for_recall()
	{
		var store = Substitute.For<IConnectionStateStore>();
		var bus = Substitute.For<IMessageBus>();
		var session = Guid.NewGuid().ToString("N");
		var expired = new ConnectionStateData
		{
			Handle = 4, PlayerObjid = "#5:1234", State = "LoggedIn", ConnectionType = "websocket", IpAddress = "ip",
			Hostname = "host", ConnectedAt = DateTimeOffset.UtcNow.AddHours(-1), LastSeen = DateTimeOffset.UtcNow.AddHours(-1),
			Metadata = new() { ["SessionId"] = session, ["AccountId"] = "account-1", ["ResumeExpiresAt"] = "1" }
		};
		store.GetAllConnectionsAsync(Arg.Any<CancellationToken>()).Returns(new[] { (4L, expired) });
		var tokens = new ResumeTokenService();
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, Substitute.For<IConnectionServerService>(), bus,
			Substitute.For<IDescriptorGeneratorService>(), new TerminalReplayStore(), tokens,
			new SessionSinkRegistry(), new DetachedSessionTracker(new ManualScheduler()), TimeSpan.FromMinutes(2));
		var cleanup = new ConnectionCleanupService(store, NullLogger<ConnectionCleanupService>.Instance,
			pump, new ConfigurationBuilder().Build(), bus, tokens);

		await cleanup.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(3));

		await Assert.That(await tokens.TryGetSealAsync(session) is SealedSession { PlayerObjid: "#5:1234", AccountId: "account-1" })
			.IsTrue();
		await store.Received(1).RemoveConnectionAsync(4, Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_seal_that_cannot_be_written_still_ends_the_session()
	{
		var store = Substitute.For<IConnectionStateStore>();
		var bus = Substitute.For<IMessageBus>();
		var session = Guid.NewGuid().ToString("N");
		var expired = new ConnectionStateData
		{
			Handle = 4, PlayerObjid = "#5:1234", State = "LoggedIn", ConnectionType = "websocket", IpAddress = "ip",
			Hostname = "host", ConnectedAt = DateTimeOffset.UtcNow.AddHours(-1), LastSeen = DateTimeOffset.UtcNow.AddHours(-1),
			Metadata = new() { ["SessionId"] = session, ["ResumeExpiresAt"] = "1" }
		};
		store.GetAllConnectionsAsync(Arg.Any<CancellationToken>()).Returns(new[] { (4L, expired) });
		var tokens = Substitute.For<IResumeTokenStore>();
		tokens.SealAsync(Arg.Any<string>(), Arg.Any<SealedSession>(), Arg.Any<CancellationToken>())
			.Returns<ValueTask>(_ => throw new IOException("bucket unavailable"));
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, Substitute.For<IConnectionServerService>(), bus,
			Substitute.For<IDescriptorGeneratorService>(), new TerminalReplayStore(), new ResumeTokenService(),
			new SessionSinkRegistry(), new DetachedSessionTracker(new ManualScheduler()), TimeSpan.FromMinutes(2));
		var cleanup = new ConnectionCleanupService(store, NullLogger<ConnectionCleanupService>.Instance,
			pump, new ConfigurationBuilder().Build(), bus, tokens);

		await cleanup.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(3));

		await tokens.Received(1).SealAsync(session, Arg.Any<SealedSession>(), Arg.Any<CancellationToken>());
		await store.Received(1).RemoveConnectionAsync(4, Arg.Any<CancellationToken>());
		await bus.Received(1).Publish(Arg.Is<ConnectionClosedMessage>(m => m.Handle == 4), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_seal_that_does_not_finish_in_time_still_ends_the_session()
	{
		var store = Substitute.For<IConnectionStateStore>();
		var bus = Substitute.For<IMessageBus>();
		var expired = new ConnectionStateData
		{
			Handle = 4, PlayerObjid = "#5:1234", State = "LoggedIn", ConnectionType = "websocket", IpAddress = "ip",
			Hostname = "host", ConnectedAt = DateTimeOffset.UtcNow.AddHours(-1), LastSeen = DateTimeOffset.UtcNow.AddHours(-1),
			Metadata = new() { ["SessionId"] = Guid.NewGuid().ToString("N"), ["ResumeExpiresAt"] = "1" }
		};
		store.GetAllConnectionsAsync(Arg.Any<CancellationToken>()).Returns(new[] { (4L, expired) });
		var tokens = Substitute.For<IResumeTokenStore>();
		tokens.SealAsync(Arg.Any<string>(), Arg.Any<SealedSession>(), Arg.Any<CancellationToken>())
			.Returns(_ => new ValueTask(Task.Delay(TimeSpan.FromSeconds(11))));
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, Substitute.For<IConnectionServerService>(), bus,
			Substitute.For<IDescriptorGeneratorService>(), new TerminalReplayStore(), new ResumeTokenService(),
			new SessionSinkRegistry(), new DetachedSessionTracker(new ManualScheduler()), TimeSpan.FromMinutes(2));
		var cleanup = new ConnectionCleanupService(store, NullLogger<ConnectionCleanupService>.Instance,
			pump, new ConfigurationBuilder().Build(), bus, tokens);

		await cleanup.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(20));

		// A seal that ignores its deadline, past startup's own for the record, still leaves time to remove it.
		await store.Received(1).RemoveConnectionAsync(4, Arg.Is<CancellationToken>(t => !t.IsCancellationRequested));
		await bus.Received(1).Publish(Arg.Is<ConnectionClosedMessage>(m => m.Handle == 4), Arg.Any<CancellationToken>());
	}
}
