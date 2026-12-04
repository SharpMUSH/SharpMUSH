using System.Collections.Concurrent;
using System.Text;
using Mediator;
using NSubstitute;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Consumers;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Definitions;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// The connection server rebound a socket to a session (a reload, or a dropped connection coming back).
/// The engine re-sends the session's current state, as on connect, when the session is the one it
/// knows and is logged in as a player.
/// </summary>
public class SessionResumedConsumerTests
{
	private static readonly DBRef Player = new(7, 1234L);

	private static (SessionResumedConsumer Consumer, IPublisher Publisher) Build(
		IConnectionService.ConnectionState state, DBRef? player, string session = "session")
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(42).Returns(new IConnectionService.ConnectionData(42, player, state,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string> { ["SessionId"] = session }));
		var publisher = Substitute.For<IPublisher>();
		return (new SessionResumedConsumer(connections, publisher, Substitute.For<IConnectionHoldAnnounceService>(),
			Substitute.For<IMediator>(), NullLogger<SessionResumedConsumer>.Instance), publisher);
	}

	[Test]
	public async Task A_resumed_player_session_is_announced_to_the_engine()
	{
		var (consumer, publisher) = Build(IConnectionService.ConnectionState.LoggedIn, Player);

		await consumer.HandleAsync(new SessionResumedMessage(42, "session"));

		await publisher.Received(1).Publish(
			Arg.Is<ConnectionResumedNotification>(n => n.Handle == 42 && n.Player == Player), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Another_incarnation_of_the_handle_is_not_announced()
	{
		var (consumer, publisher) = Build(IConnectionService.ConnectionState.LoggedIn, Player, session: "newer");

		await consumer.HandleAsync(new SessionResumedMessage(42, "session"));

		await publisher.DidNotReceive().Publish(Arg.Any<ConnectionResumedNotification>(), Arg.Any<CancellationToken>());
	}

	/// <summary>A session at the login prompt, or in account mode, has no character whose state to send.</summary>
	[Test]
	public async Task A_session_not_logged_in_as_a_player_is_not_announced()
	{
		var (consumer, publisher) = Build(IConnectionService.ConnectionState.AccountMode, null);

		await consumer.HandleAsync(new SessionResumedMessage(42, "session"));
		await consumer.HandleAsync(new SessionResumedMessage(43, "session"));

		await publisher.DidNotReceive().Publish(Arg.Any<ConnectionResumedNotification>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_resumed_session_is_no_longer_held()
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(42).Returns(new IConnectionService.ConnectionData(42, Player, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string> { ["SessionId"] = "session" }));

		await new SessionResumedConsumer(connections, Substitute.For<IPublisher>(), Substitute.For<IConnectionHoldAnnounceService>(),
				Substitute.For<IMediator>(), NullLogger<SessionResumedConsumer>.Instance)
			.HandleAsync(new SessionResumedMessage(42, "session"));

		connections.Received(1).Update(42, "Detached", "0");
	}
}

/// <summary>
/// A socket dropped and the connection server holds its session. Nobody is reading it, so the player is
/// not online until it resumes or the hold ends.
/// </summary>
public class SessionDetachedConsumerTests
{
	private static SessionDetachedConsumer Detached(IConnectionService connections,
		IConnectionHoldAnnounceService? holds = null, IMediator? mediator = null, INotifyService? notify = null) =>
		new(connections, holds ?? Substitute.For<IConnectionHoldAnnounceService>(), mediator ?? Substitute.For<IMediator>(),
			notify ?? Substitute.For<INotifyService>(), TimeProvider.System, NullLogger<SessionDetachedConsumer>.Instance)
		{
			Settle = TimeSpan.Zero
		};

	private static IConnectionService.ConnectionData Connection(ConcurrentDictionary<string, string> metadata)
		=> new(42, new DBRef(7, 1234L), IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, metadata);

	[Test]
	public async Task A_held_session_records_when_the_hold_ends()
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(42).Returns(Connection(new() { ["SessionId"] = "session" }));
		var heldUntil = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);

		await Detached(connections).HandleAsync(new SessionDetachedMessage(42, "session", heldUntil));

		connections.Received(1).Update(42, "Detached", "1800000000000");
	}

	[Test]
	public async Task Another_incarnation_of_the_handle_is_not_marked()
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(42).Returns(Connection(new() { ["SessionId"] = "newer" }));

		await Detached(connections)
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		connections.DidNotReceive().Update(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>());
	}

	[Test]
	public async Task Only_a_hold_that_has_not_ended_hides_the_connection()
	{
		// 2100 and 1970: either side of any clock the test runs under.
		const string future = "4102444800000";
		const string past = "1000";

		await Assert.That(Connection(new() { ["Detached"] = future }).IsPresent).IsFalse();
		await Assert.That(Connection(new() { ["Detached"] = past }).IsPresent).IsTrue();
		await Assert.That(Connection(new() { ["Detached"] = "0" }).IsPresent).IsTrue();
		await Assert.That(Connection(new()).IsPresent).IsTrue();
		await Assert.That(Connection(new() { ["PresenceClass"] = "portal" }).IsPresent).IsFalse();
	}

	/// <summary>
	/// A connections double whose metadata follows its <c>Update</c> calls, and which lists <paramref name="others"/> beside
	/// the held connection as the player's.
	/// </summary>
	private static IConnectionService Live(IConnectionService.ConnectionData held, params IConnectionService.ConnectionData[] others)
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(held.Handle).Returns(held);
		connections.When(c => c.Update(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>()))
			.Do(call => held.Metadata[call.ArgAt<string>(1)] = call.ArgAt<string>(2));
		connections.Get(Arg.Any<DBRef>()).Returns(_ => new[] { held }.Concat(others).ToAsyncEnumerable());
		return connections;
	}

	private static IMediator PlayerLookup(out SharpPlayer player)
	{
		var objects = new TestObjectFactory();
		var found = objects.CreatePlayer(7, "Alice", objects.CreateRoom(40, "Quay")).Expect<SharpPlayer>();
		player = found;
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(_ => ValueTask.FromResult<AnyOptionalSharpObject>(new AnySharpObject(found)));
		return mediator;
	}

	[Test]
	public async Task A_held_play_session_is_said_to_have_partially_disconnected_and_its_other_connections_are_told()
	{
		var held = Connection(new() { ["SessionId"] = "session" });
		var other = new IConnectionService.ConnectionData(43, held.Ref, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, new() { ["SessionId"] = "other" });
		var portal = new IConnectionService.ConnectionData(44, held.Ref, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new() { ["SessionId"] = "portal", ["PresenceClass"] = "portal" });
		var connections = Live(held, other, portal);
		var holds = Substitute.For<IConnectionHoldAnnounceService>();
		var notify = Substitute.For<INotifyService>();

		await Detached(connections, holds, PlayerLookup(out _), notify)
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await holds.Received(1).AnnounceHeldAsync(Arg.Any<AnySharpObject>(), false);
		await notify.Received(1).Notify(43, ErrorMessages.Notifications.YouHavePartiallyDisconnected);
		await notify.DidNotReceive().Notify(44, Arg.Any<SharpMessage>(), Arg.Any<AnySharpObject?>(), Arg.Any<INotifyService.NotificationType>());
		await notify.DidNotReceive().Notify(42, Arg.Any<SharpMessage>(), Arg.Any<AnySharpObject?>(), Arg.Any<INotifyService.NotificationType>());
		await Assert.That(held.Metadata["HeldAnnounced"]).IsEqualTo("1");
	}

	[Test]
	public async Task A_session_back_before_the_settle_says_nothing()
	{
		var holds = Substitute.For<IConnectionHoldAnnounceService>();
		var back = Connection(new() { ["SessionId"] = "session", ["Detached"] = "0" });
		var connections = Live(back);
		var consumer = Detached(connections, holds, PlayerLookup(out _));
		connections.Update(42, "Detached", "0");
		await consumer.AnnounceIfStillHeldAsync(
			new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await holds.DidNotReceive().AnnounceHeldAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
	}

	[Test]
	public async Task A_hold_already_announced_is_not_announced_again()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["Detached"] = "4102444800000", ["HeldAnnounced"] = "1" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();

		await Detached(Live(held), holds, PlayerLookup(out _))
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await holds.DidNotReceive().AnnounceHeldAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
	}

	/// <summary>
	/// The tab came back and dropped again: the first drop's timer ends early against the second hold, and stays quiet
	/// so the second gets its own settle.
	/// </summary>
	[Test]
	public async Task An_earlier_drop_s_timer_says_nothing_about_a_later_hold()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["Detached"] = "4102444900000" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();

		await Detached(Live(held), holds, PlayerLookup(out _)).AnnounceIfStillHeldAsync(
			new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await holds.DidNotReceive().AnnounceHeldAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
		await Assert.That(held.Metadata.ContainsKey("HeldAnnounced")).IsFalse();
	}

	[Test]
	public async Task A_connection_that_cannot_be_told_does_not_stop_the_others()
	{
		var held = Connection(new() { ["SessionId"] = "session" });
		IConnectionService.ConnectionData Other(long handle) => new(handle, held.Ref, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, new() { ["SessionId"] = $"other{handle}" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();
		var notify = Substitute.For<INotifyService>();
		notify.Notify(43, Arg.Any<SharpMessage>(), Arg.Any<AnySharpObject?>(), Arg.Any<INotifyService.NotificationType>())
			.Returns<ValueTask>(_ => throw new InvalidOperationException("gone"));

		await Detached(Live(held, Other(43), Other(45)), holds, PlayerLookup(out _), notify)
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await notify.Received(1).Notify(45, ErrorMessages.Notifications.YouHavePartiallyDisconnected);
		await holds.Received(1).AnnounceHeldAsync(Arg.Any<AnySharpObject>(), false);
	}

	[Test]
	public async Task A_tab_back_while_its_drop_is_told_stops_the_telling()
	{
		var held = Connection(new() { ["SessionId"] = "session" });
		IConnectionService.ConnectionData Other(long handle) => new(handle, held.Ref, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, new() { ["SessionId"] = $"other{handle}" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();
		var notify = Substitute.For<INotifyService>();
		notify.When(n => n.Notify(43, Arg.Any<SharpMessage>(), Arg.Any<AnySharpObject?>(), Arg.Any<INotifyService.NotificationType>()))
			.Do(_ => held.Metadata["Detached"] = "0");

		await Detached(Live(held, Other(43), Other(45)), holds, PlayerLookup(out _), notify)
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await notify.DidNotReceive().Notify(45, Arg.Any<SharpMessage>(), Arg.Any<AnySharpObject?>(), Arg.Any<INotifyService.NotificationType>());
		await holds.DidNotReceive().AnnounceHeldAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
	}

	[Test]
	public async Task A_tab_back_gets_its_state_even_when_the_room_cannot_be_told()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["Detached"] = "4102444800000", ["HeldAnnounced"] = "1" });
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns<ValueTask<AnyOptionalSharpObject>>(_ => throw new InvalidOperationException("lookup failed"));
		var publisher = Substitute.For<IPublisher>();

		await new SessionResumedConsumer(Live(held), publisher, Substitute.For<IConnectionHoldAnnounceService>(), mediator,
				NullLogger<SessionResumedConsumer>.Instance)
			.HandleAsync(new SessionResumedMessage(42, "session"));

		await publisher.Received(1).Publish(Arg.Any<ConnectionResumedNotification>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task The_portal_s_background_session_leaves_quietly()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["PresenceClass"] = "portal" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();

		await Detached(Live(held), holds, PlayerLookup(out _))
			.HandleAsync(new SessionDetachedMessage(42, "session", DateTimeOffset.FromUnixTimeMilliseconds(4102444800000)));

		await holds.DidNotReceive().AnnounceHeldAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
	}

	[Test]
	public async Task A_tab_back_after_it_was_said_to_have_gone_is_said_to_have_reconnected()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["Detached"] = "4102444800000", ["HeldAnnounced"] = "1" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();

		await new SessionResumedConsumer(Live(held), Substitute.For<IPublisher>(), holds, PlayerLookup(out _),
				NullLogger<SessionResumedConsumer>.Instance)
			.HandleAsync(new SessionResumedMessage(42, "session"));

		await holds.Received(1).AnnounceReturnedAsync(Arg.Any<AnySharpObject>(), false);
		await Assert.That(held.Metadata["HeldAnnounced"]).IsEqualTo("0");
	}

	[Test]
	public async Task A_tab_back_before_anything_was_said_says_nothing()
	{
		var held = Connection(new() { ["SessionId"] = "session", ["Detached"] = "4102444800000" });
		var holds = Substitute.For<IConnectionHoldAnnounceService>();

		await new SessionResumedConsumer(Live(held), Substitute.For<IPublisher>(), holds, PlayerLookup(out _),
				NullLogger<SessionResumedConsumer>.Instance)
			.HandleAsync(new SessionResumedMessage(42, "session"));

		await holds.DidNotReceive().AnnounceReturnedAsync(Arg.Any<AnySharpObject>(), Arg.Any<bool>());
	}
}
