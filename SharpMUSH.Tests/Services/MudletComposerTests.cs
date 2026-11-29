using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Consumers;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// Once a connection was sent IRE.Composer.Edit, the lines Mudlet's editor types (<c>*s</c>, or <c>*q</c> and its
/// answer) are its own and run nothing; every other line, and those lines anywhere else, are commands.
/// </summary>
public class MudletComposerTests
{
	private static IConnectionService.ConnectionData Connection() =>
		new(31, new DBRef(7201, 1), IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>());

	[Test]
	public async Task SavingIsTheEditorsLine_AndOnlyWhileItIsOpen()
	{
		var connection = Connection();
		await Assert.That(MudletComposer.Swallows(connection, "*s")).IsFalse().Because("no editor was opened");

		MudletComposer.Sent(connection, "Room.Info");
		await Assert.That(MudletComposer.Swallows(connection, "*s")).IsFalse();

		MudletComposer.Sent(connection, "ire.composer.edit");
		await Assert.That(MudletComposer.Swallows(connection, "look")).IsFalse().Because("a command typed meanwhile still runs");
		await Assert.That(MudletComposer.Swallows(connection, "*s")).IsTrue();
		await Assert.That(MudletComposer.Swallows(connection, "*s")).IsFalse().Because("saving closed the editor");
	}

	[Test]
	public async Task CancellingTakesTheQuitAndItsAnswer()
	{
		var connection = Connection();
		MudletComposer.Sent(connection, MudletComposer.EditPackage);

		await Assert.That(MudletComposer.Swallows(connection, "*q")).IsTrue();
		await Assert.That(MudletComposer.Swallows(connection, "no")).IsTrue();
		await Assert.That(MudletComposer.Swallows(connection, "no")).IsFalse();

		MudletComposer.Sent(connection, MudletComposer.EditPackage);
		await Assert.That(MudletComposer.Swallows(connection, "*q")).IsTrue();
		await Assert.That(MudletComposer.Swallows(connection, "look")).IsFalse().Because("a line that is no answer is a command");
		await Assert.That(connection.Metadata.ContainsKey(MudletComposer.MetadataKey)).IsFalse();
	}

	[Test]
	public async Task ClosingTheEditorRaisesSocketEditor_AndRunsNothing()
	{
		var connection = Connection();
		var connections = Substitute.For<IConnectionService>();
		connections.Get(31).Returns(connection);
		var scheduler = Substitute.For<ITaskScheduler>();
		var events = Substitute.For<IEventService>();
		var consumer = new TelnetInputConsumer(NullLogger<TelnetInputConsumer>.Instance, scheduler, connections, null, events);

		MudletComposer.Sent(connection, MudletComposer.EditPackage);
		await consumer.HandleAsync(new TelnetInputMessage(31, "*q"));
		await consumer.HandleAsync(new TelnetInputMessage(31, "no"));
		MudletComposer.Sent(connection, MudletComposer.EditPackage);
		await consumer.HandleAsync(new TelnetInputMessage(31, "*s"));

		await events.Received(1).TriggerEventAsync("SOCKET`EDITOR", connection.Ref, "31", "cancelled", "#7201");
		await events.Received(1).TriggerEventAsync("SOCKET`EDITOR", connection.Ref, "31", "saved", "#7201");
		await Assert.That(scheduler.ReceivedCalls().Any()).IsFalse();
	}
}
