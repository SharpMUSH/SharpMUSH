using System.Collections.Concurrent;
using System.Text;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Server.Handlers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Handlers;

public class ConnectionStateChangeHandlerTests
{
	[Test]
	public async Task ReturningToConnectScreenClearsPlayerOutputPreferencesFirst()
	{
		const long handle = 42;
		var connectionService = Substitute.For<IConnectionService>();
		connectionService.Get(handle).Returns(new IConnectionService.ConnectionData(
			handle,
			null,
			IConnectionService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask,
			_ => ValueTask.CompletedTask,
			() => Encoding.UTF8,
			new ConcurrentDictionary<string, string>()));
		var messageBus = Substitute.For<IMessageBus>();
		var handler = new ConnectionStateChangeHandler(
			NullLogger<ConnectionStateChangeHandler>.Instance,
			connectionService,
			Substitute.For<IAttributeStore>(),
			messageBus,
			new ConnectionThrottle(Throttling.ThrottleStub.With(EffectiveThrottles.Unlimited), connectionService,
				Substitute.For<IMediator>(), Substitute.For<INotifyService>(), messageBus));

		await handler.Handle(new ConnectionStateChangeNotification(
			handle,
			new DBRef(7),
			IConnectionService.ConnectionState.LoggedIn,
			IConnectionService.ConnectionState.Connected),
			CancellationToken.None);

		await messageBus.Received(1).Publish(
			Arg.Is<ClearPlayerOutputPreferencesMessage>(message => message.Handle == handle),
			Arg.Any<CancellationToken>());
	}
}
