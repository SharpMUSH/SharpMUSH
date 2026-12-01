using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Tests.ConnectionServer.TestSchedulers;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>A portal's <c>oob</c> frames are GMCP: its Core session keeps <c>Core.Supports</c> and answers <c>Core.Ping</c>.</summary>
public class WebSocketGmcpTests
{
	private const long Handle = 11;

	[Test]
	public async Task CoreSupports_FromThePortal_ReachesTheGameAsATelnetClientsDoes()
	{
		var (bus, connections, transport, running) = Start(
			"""{"type":"oob","package":"Core.Supports.Set","data":["Client.Typing 1"]}""");

		await transport.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));

		await bus.Received(1).Publish(Arg.Is<GMCPSupportsMessage>(message =>
			message.Handle == Handle && message.Modules.SequenceEqual(new[] { "Client.Typing 1" })), Arg.Any<CancellationToken>());
		await Assert.That(connections.Get(Handle)!.Capabilities.GmcpModules).IsEqualTo("Client.Typing 1");
		await bus.Received(1).Publish(Arg.Is<GMCPSignalMessage>(message =>
			message.Handle == Handle && message.Package == "Core.Supports.Set"), Arg.Any<CancellationToken>());

		await transport.CloseAsync();
		await running.WaitAsync(TimeSpan.FromSeconds(10));
	}

	[Test]
	public async Task CorePing_FromThePortal_IsAnsweredInTheOobEnvelope()
	{
		var (_, _, transport, running) = Start("""{"type":"oob","package":"Core.Ping","data":{"avg":12}}""");

		await transport.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));

		await Assert.That(transport.Sent.Any(frame => frame.Contains("\"type\":\"oob\"") && frame.Contains("\"package\":\"Core.Ping\"")))
			.IsTrue();

		await transport.CloseAsync();
		await running.WaitAsync(TimeSpan.FromSeconds(10));
	}

	[Test]
	[Arguments("", "{\"type\":\"oob\",\"package\":\"Core.Ping\",\"data\":null}")]
	[Arguments("{\"is\":true}", "{\"type\":\"oob\",\"package\":\"Client.Typing\",\"data\":{\"is\":true}}")]
	[Arguments("not json", "{\"type\":\"oob\",\"package\":\"Client.Typing\",\"data\":\"not json\"}")]
	public async Task OobEnvelope_CarriesTheDataAsJson(string data, string expected)
	{
		var package = expected.Contains("Core.Ping") ? "Core.Ping" : "Client.Typing";

		await Assert.That(Encoding.UTF8.GetString(WebSocketControlFrame.OobEnvelope(package, data))).IsEqualTo(expected);
	}

	private static (IMessageBus Bus, ConnectionServerService Connections, FramesTransport Transport, Task Running) Start(string frame)
	{
		var bus = Substitute.For<IMessageBus>();
		var connections = new ConnectionServerService(NullLogger<ConnectionServerService>.Instance, bus);
		var pump = new ConnectionPump(NullLogger<ConnectionPump>.Instance, connections, bus,
			new DescriptorGeneratorService(new ConnectionServerOptions()), new TerminalReplayStore(), new ResumeTokenService(),
			new SessionSinkRegistry(), new DetachedSessionTracker(new ManualScheduler()), TimeSpan.FromMinutes(2));
		var transport = new FramesTransport(frame);
		return (bus, connections, transport, pump.RunAsync(transport, Handle, default));
	}

	/// <summary>Says hello, sends one frame, and stays open until closed.</summary>
	private sealed class FramesTransport(string frame) : IDuplexTransport
	{
		private int _frame;
		private readonly TaskCompletionSource<string?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public ConcurrentQueue<string> Sent { get; } = new();
		public string Kind => "websocket";
		public string RemoteIp => "localhost";
		public string Hostname => "localhost";
		public bool IsSecure => false;

		public Task<string?> ReceiveTextAsync(CancellationToken ct)
		{
			switch (_frame++)
			{
				case 0:
					return Task.FromResult<string?>("{\"type\":\"hello\"}");
				case 1:
					return Task.FromResult<string?>(frame);
				default:
					Done.TrySetResult();
					return _closed.Task;
			}
		}

		public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
		{
			Sent.Enqueue(Encoding.UTF8.GetString(data.Span));
			return Task.CompletedTask;
		}

		public Task CloseAsync(CancellationToken ct = default)
		{
			_closed.TrySetResult(null);
			return Task.CompletedTask;
		}
	}
}
