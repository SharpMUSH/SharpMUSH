using System.Collections.Concurrent;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// A connection with <c>@sockset speakergmcp</c> gets the speaker of each line it is told someone said, posed or
/// emitted, as that GMCP package riding on the line; a command's own answers carry none, and a connection without
/// the option gets the line alone.
/// </summary>
public class SpeakerGmcpTests
{
	private static readonly DBRef Listener = new(7101, 1);
	private const long Beip = 21;
	private const long Plain = 22;

	private static (NotifyService Service, IMessageBus Bus) BuildService()
	{
		var connections = Substitute.For<IConnectionService>();
		var beip = Connection(Beip, new() { [NotifyService.SpeakerGmcpMetadata] = "Beip.Line.Id" });
		var plain = Connection(Plain, new());
		connections.Get(Beip).Returns(beip);
		connections.Get(Plain).Returns(plain);
		connections.Get(Listener).Returns(_ => new[] { beip, plain }.ToAsyncEnumerable());
		var bus = Substitute.For<IMessageBus>();
		return (new NotifyService(bus, connections, Substitute.For<ILocalizationService>(), DisabledRealityPolicy.Instance,
			null, null, null), bus);
	}

	private static IConnectionService.ConnectionData Connection(long handle, Dictionary<string, string> metadata)
	{
		metadata["ConnectionType"] = "telnet";
		return new(handle, Listener, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>(metadata));
	}

	private static MarkupOutputMessage Line(IMessageBus bus, long handle) =>
		bus.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MarkupOutputMessage>().Single(m => m.Handle == handle);

	[Test]
	public async Task ASaidLineCarriesItsSpeaker_OnlyWhereTheOptionIsSet()
	{
		var (service, bus) = BuildService();
		var speaker = new TestObjectFactory().CreatePlayer(7102, "Speaker");

		await service.Notify(Listener, MString.Plain("Speaker says, \"Hi.\""), speaker, INotifyService.NotificationType.Say);

		var beip = Line(bus, Beip);
		await Assert.That(beip.LineGmcpPackage).IsEqualTo("Beip.Line.Id");
		await Assert.That(beip.LineGmcpJson).IsEqualTo($"\"{speaker.Object().DBRef}\"");
		await Assert.That(Line(bus, Plain).LineGmcpPackage).IsNull();
	}

	[Test]
	public async Task ACommandsOwnAnswerHasNoSpeaker()
	{
		var (service, bus) = BuildService();
		var sender = new TestObjectFactory().CreatePlayer(7103, "Builder");

		await service.Notify(Listener, MString.Plain("Set."), sender, INotifyService.NotificationType.Announce);

		await Assert.That(Line(bus, Beip).LineGmcpPackage).IsNull();
	}
}

/// <summary>The socket owner writes a line's GMCP package just before the line, on a telnet connection that speaks GMCP.</summary>
public class SpeakerGmcpFrameTests
{
	[Test]
	public async Task ThePackageGoesOutJustBeforeItsLine()
	{
		var written = new List<string>();
		var connection = new SharpMUSH.SocketServer.Services.ConnectionServerService.ConnectionData(1, null,
			SharpMUSH.SocketServer.Services.ConnectionServerService.ConnectionState.Connected,
			bytes => { written.Add("text:" + Encoding.UTF8.GetString(bytes).TrimEnd()); return ValueTask.CompletedTask; },
			_ => ValueTask.CompletedTask, () => Encoding.UTF8, () => { },
			(package, json) => { written.Add($"{package} {json}"); return ValueTask.CompletedTask; },
			new SharpMUSH.SocketServer.Models.ProtocolCapabilities(), null, "telnet");
		var connections = Substitute.For<SharpMUSH.SocketServer.Services.IConnectionServerService>();
		connections.Get(1).Returns(connection);
		var renderer = new SharpMUSH.RenderingWorker.Services.MarkupOutputRenderer();
		var transform = Substitute.For<SharpMUSH.SocketServer.Services.IOutputTransformService>();
		transform.TransformAsync(Arg.Any<byte[]>(), Arg.Any<SharpMUSH.SocketServer.Models.ProtocolCapabilities>(), Arg.Any<CancellationToken>())
			.Returns(call => ValueTask.FromResult(call.Arg<byte[]>()));
		var consumer = new SharpMUSH.SocketServer.Consumers.MarkupOutputConsumer(connections, renderer,
			transform, Microsoft.Extensions.Logging.Abstractions.NullLogger<SharpMUSH.SocketServer.Consumers.MarkupOutputConsumer>.Instance);
		var line = MarkupString.MarkupTextSerializer.Serialize(MString.Plain("Wren says, \"Hi.\""));

		await consumer.HandleAsync(new MarkupOutputMessage(1, line) { LineGmcpPackage = "Beip.Line.Id", LineGmcpJson = "\"#5:1\"" });
		await consumer.HandleAsync(new MarkupOutputMessage(1, line));

		await Assert.That(written).IsEquivalentTo([
			"Beip.Line.Id \"#5:1\"", "text:Wren says, \"Hi.\"", "text:Wren says, \"Hi.\""],
			TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}
}
