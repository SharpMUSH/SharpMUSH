using System.Collections.Concurrent;
using System.Text;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Implementation.Handlers;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Handlers;

/// <summary>
/// A browser session held after its socket dropped was said to have partially disconnected when it was held, and the
/// character's other connections were told then. When its hold runs out, neither is said again.
/// </summary>
public class HeldSessionDisconnectTests
{
	[Test]
	[Arguments("1", true)]
	[Arguments("0", false)]
	public async Task A_held_session_that_was_announced_is_not_announced_again_when_it_ends(string heldAnnounced, bool held)
	{
		var objects = new TestObjectFactory();
		var player = objects.CreatePlayer(7, "Alice", objects.CreateRoom(40, "Quay")).Expect<SharpPlayer>();
		var leaving = new IConnectionService.ConnectionData(42, player.Object.DBRef, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string> { ["HeldAnnounced"] = heldAnnounced });
		var other = new IConnectionService.ConnectionData(43, player.Object.DBRef, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8, new ConcurrentDictionary<string, string>());
		var connections = Substitute.For<IConnectionService>();
		connections.Get(player.Object.DBRef).Returns(_ => new[] { leaving, other }.ToAsyncEnumerable());
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(_ => ValueTask.FromResult<AnyOptionalSharpObject>(new AnySharpObject(player)));
		var notify = Substitute.For<INotifyService>();
		var announce = Substitute.For<IConnectionAnnounceService>();
		var holds = Substitute.For<IConnectionHoldAnnounceService>();
		var handler = new ConnectionStateEventHandler(connections, Substitute.For<IEventService>(), notify, mediator, announce,
			holds, Substitute.For<IGameMessageService>(), NullLogger<ConnectionStateEventHandler>.Instance);

		await handler.Handle(new ConnectionStateChangeNotification(42, player.Object.DBRef,
			IConnectionService.ConnectionState.LoggedIn, IConnectionService.ConnectionState.Disconnected,
			RemainingConnections: 1, FormerConnection: leaving), CancellationToken.None);

		await notify.Received(held ? 0 : 1).Notify(43, ErrorMessages.Notifications.YouHavePartiallyDisconnected);
		await holds.Received(held ? 1 : 0).AnnounceHeldEndedAsync(Arg.Any<AnySharpObject>(), 1, false);
		await announce.Received(held ? 0 : 1).AnnounceDisconnectAsync(Arg.Any<AnySharpObject>(), 1, false);
	}
}
