using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;
using NSubstitute;
using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using TelnetNegotiationCore.Builders;
using TelnetNegotiationCore.Interpreters;
using TelnetNegotiationCore.Plugins;
using TelnetNegotiationCore.Protocols;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>
/// What the telnet listener actually offers a connecting client, driven over a real duplex pipe
/// rather than a socket. These cover the two options a MUD client is judged by and that SharpMUSH
/// was silently not offering: RFC 1091 terminal type (without which <c>terminfo()</c> can only ever
/// answer "unknown") and MXP (without which no client can turn it on, however capable).
/// </summary>
public partial class TelnetServerNegotiationTests
{
	private const byte IAC = 255;
	private const byte DO = 253;
	private const byte WILL = 251;
	private const byte SB = 250;
	private const byte SE = 240;
	private const byte IS = 0;
	private const byte SEND = 1;
	private const byte TTYPE = 24;
	private const byte MXP = 91;

	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	[Test]
	public async Task TncProvidesNativeTerminalTypeNotifications()
	{
		var builder = new TelnetInterpreterBuilder()
			.AddPlugin<TerminalTypeProtocol>()
			.OnTerminalTypes(_ => ValueTask.CompletedTask);

		await Assert.That(builder).IsNotNull();
	}

	[Test]
	public async Task RegistrationFailureReleasesAllocatedDescriptor()
	{
		var service = Substitute.For<IConnectionServerService>();
		service.RegisterAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<Encoding>>(),
			Arg.Any<Action>(), Arg.Any<Func<string, string, ValueTask>>(), Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(),
			Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("registration failed")));
		var descriptors = Substitute.For<IDescriptorGeneratorService>();
		descriptors.GetNextTelnetDescriptorAsync(Arg.Any<CancellationToken>()).Returns(42L);
		var plugin = Substitute.For<ITelnetProtocolPlugin>();
		plugin.ProtocolType.Returns(typeof(ITelnetProtocolPlugin));
		plugin.Dependencies.Returns([]);
		plugin.DisposeAsync().Returns(ValueTask.FromException(new InvalidOperationException("dispose failed")));
		var input = new Pipe();
		var output = new Pipe();
		using var cancellation = new CancellationTokenSource();
		var context = new FakeConnectionContext(new PipeDuplex(input.Reader, output.Writer), cancellation.Token);
		var server = new TelnetServer(NullLogger<TelnetServer>.Instance, service, Substitute.For<IMessageBus>(),
			descriptors, new ServerBuilderFactory(plugin), new ConnectionServerOptions(), new MsspReportHolder(), new TerminalProbes());
		try
		{
			await Assert.That(async () => await server.OnConnectedAsync(context).WaitAsync(Timeout)).Throws<IOException>();
			await service.Received(1).DisconnectAsync(42, Arg.Any<CancellationToken>());
			descriptors.Received(1).ReleaseTelnetDescriptor(42);
			await plugin.Received(1).DisposeAsync();

			while (output.Reader.TryRead(out var pending))
			{
				output.Reader.AdvanceTo(pending.Buffer.End);
			}

			await WriteAsync(input.Writer, IAC, WILL, TTYPE);
			using var probe = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
			await Assert.That(async () => await output.Reader.ReadAsync(probe.Token))
				.Throws<OperationCanceledException>();
		}
		finally
		{
			cancellation.Cancel();
			await input.Writer.CompleteAsync();
			await output.Reader.CompleteAsync();
		}
	}

	// A monitoring probe (connect, then close at once) can be gone before Kestrel calls the handler.
	// The handle reservation then sees an already-closed connection, which is how a client leaves,
	// not an error, so nothing may escape to Kestrel's "Unhandled exception" log.
	[Test]
	public async Task ClientGoneBeforeAHandleIsReservedEndsQuietly()
	{
		var kv = Substitute.For<INatsKVStore>();
		kv.TryGetEntryAsync<string>(DurableDescriptorGeneratorService.HighWaterKey, Arg.Any<ulong>(),
				Arg.Any<INatsDeserialize<string>>(), Arg.Any<CancellationToken>())
			.Returns(new NatsResult<NatsKVEntry<string>>(new NatsKVKeyNotFoundException()));
		kv.TryUpdateAsync(DurableDescriptorGeneratorService.HighWaterKey, Arg.Any<string>(), Arg.Any<ulong>(),
				Arg.Any<INatsSerialize<string>>(), Arg.Any<CancellationToken>())
			.Returns(new NatsResult<ulong>(1UL));
		await using var descriptors = await DurableDescriptorGeneratorService.CreateAsync(kv, 4, 0);
		var service = Substitute.For<IConnectionServerService>();
		using var closed = new CancellationTokenSource();
		closed.Cancel();
		var pipe = new Pipe();
		var context = new FakeConnectionContext(new PipeDuplex(pipe.Reader, pipe.Writer), closed.Token);
		var server = new TelnetServer(NullLogger<TelnetServer>.Instance, service, Substitute.For<IMessageBus>(),
			descriptors, new ServerBuilderFactory(), new ConnectionServerOptions(), new MsspReportHolder(), new TerminalProbes());

		await server.OnConnectedAsync(context).WaitAsync(Timeout);

		await Assert.That(service.ReceivedCalls().Any()).IsFalse();
	}

	[Test]
	public async Task ClientGoneDuringRegistrationEndsQuietlyAndTearsDown()
	{
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var service = Substitute.For<IConnectionServerService>();
		service.RegisterAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<Encoding>>(),
			Arg.Any<Action>(), Arg.Any<Func<string, string, ValueTask>>(), Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(),
			Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(async call =>
			{
				entered.SetResult();
				try
				{
					await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, call.ArgAt<CancellationToken>(13));
				}
				catch
				{
					// ConnectionServerService closes an incomplete session before rethrowing.
					call.ArgAt<Action>(7)();
					throw;
				}
			});
		var descriptors = Substitute.For<IDescriptorGeneratorService>();
		descriptors.GetNextTelnetDescriptorAsync(Arg.Any<CancellationToken>()).Returns(42L);
		var input = new Pipe();
		var output = new Pipe();
		using var closed = new CancellationTokenSource();
		var context = new FakeConnectionContext(new PipeDuplex(input.Reader, output.Writer), closed.Token)
		{
			OnAbort = closed.Cancel
		};
		var server = new TelnetServer(NullLogger<TelnetServer>.Instance, service, Substitute.For<IMessageBus>(),
			descriptors, new ServerBuilderFactory(), new ConnectionServerOptions(), new MsspReportHolder(), new TerminalProbes());

		var handler = server.OnConnectedAsync(context);
		await entered.Task.WaitAsync(Timeout);
		await closed.CancelAsync();
		await handler.WaitAsync(Timeout);

		await service.Received(1).DisconnectAsync(42, Arg.Any<CancellationToken>());
		descriptors.Received(1).ReleaseTelnetDescriptor(42);
	}

	// Hold the read loop outside TNC's finally: registration cleanup must not turn an already
	// cancelled client token into a server-originated close. The inverse order must still fail.
	[Test]
	[Arguments(false, false)]
	[Arguments(false, true)]
	[Arguments(true, false)]
	public async Task RegistrationCloseOriginDoesNotDependOnReadCompletion(bool serverClosesFirst, bool readEndsFirst)
	{
		var entered = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
		var finishRegistration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var cleanupClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var service = Substitute.For<IConnectionServerService>();
		service.RegisterAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<Encoding>>(),
			Arg.Any<Action>(), Arg.Any<Func<string, string, ValueTask>>(), Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(),
			Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(async call =>
			{
				var close = call.ArgAt<Action>(7);
				entered.SetResult(close);
				await finishRegistration.Task;
				try
				{
					call.ArgAt<CancellationToken>(13).ThrowIfCancellationRequested();
				}
				catch (OperationCanceledException)
				{
					close();
					close(); // Repeated cleanup must preserve the first close's origin.
					cleanupClosed.SetResult();
					throw;
				}
			});
		var descriptors = Substitute.For<IDescriptorGeneratorService>();
		descriptors.GetNextTelnetDescriptorAsync(Arg.Any<CancellationToken>()).Returns(42L);
		var input = new Pipe();
		var output = new Pipe();
		var reader = new GatedReader(input.Reader);
		using var closed = new CancellationTokenSource();
		var context = new FakeConnectionContext(new PipeDuplex(reader, output.Writer), closed.Token)
		{
			OnAbort = closed.Cancel
		};
		var server = new TelnetServer(NullLogger<TelnetServer>.Instance, service, Substitute.For<IMessageBus>(),
			descriptors, new ServerBuilderFactory(), new ConnectionServerOptions(), new MsspReportHolder(), new TerminalProbes());
		var handler = server.OnConnectedAsync(context);
		try
		{
			var close = await entered.Task.WaitAsync(Timeout);
			await reader.Entered.Task.WaitAsync(Timeout);
			if (readEndsFirst)
			{
				// EOF first: TNC marks the read ended before cancelling its linked reading token.
				// Wait for that signal while the endpoint token is still live, then run cleanup.
				var readStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				using var registration = reader.ReadingToken.Register(() => readStopped.TrySetResult());
				await input.Writer.CompleteAsync();
				reader.Release.SetResult();
				await readStopped.Task.WaitAsync(Timeout);
			}
			if (serverClosesFirst) close();
			await closed.CancelAsync();
			finishRegistration.SetResult();
			await cleanupClosed.Task.WaitAsync(Timeout);
			if (!readEndsFirst)
			{
				await Assert.That(handler.IsCompleted).IsFalse();
				reader.Release.SetResult();
			}

			if (serverClosesFirst)
				await Assert.That(async () => await handler.WaitAsync(Timeout)).Throws<OperationCanceledException>();
			else
				await handler.WaitAsync(Timeout);

			await service.Received(1).DisconnectAsync(42, Arg.Any<CancellationToken>());
			descriptors.Received(1).ReleaseTelnetDescriptor(42);
		}
		finally
		{
			closed.Cancel();
			finishRegistration.TrySetResult();
			reader.Release.TrySetResult();
			try { await handler.WaitAsync(Timeout); }
			catch (OperationCanceledException)
			{
				// The server-close case ends this way, and the body already asserted it; cleanup must not hide that.
			}
			await input.Writer.CompleteAsync();
			await input.Reader.CompleteAsync();
			await output.Writer.CompleteAsync();
			await output.Reader.CompleteAsync();
		}
	}

	private sealed class GatedReader(PipeReader inner) : PipeReader
	{
		public CancellationToken ReadingToken { get; private set; }
		public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public override async ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
		{
			ReadingToken = cancellationToken;
			Entered.TrySetResult();
			// Deliberately do not observe cancellation until the test releases the read continuation.
			await Release.Task;
			return await inner.ReadAsync(cancellationToken);
		}
		public override void AdvanceTo(SequencePosition consumed) => inner.AdvanceTo(consumed);
		public override void AdvanceTo(SequencePosition consumed, SequencePosition examined) => inner.AdvanceTo(consumed, examined);
		public override void CancelPendingRead() => inner.CancelPendingRead();
		public override void Complete(Exception? exception = null) => inner.Complete(exception);
		public override bool TryRead(out ReadResult result) => inner.TryRead(out result);
	}

	// Registration that times out (or is cut short by shutdown) closes the connection before it rethrows,
	// and that close cancels ConnectionClosed too. It is still the server's failure, not a client leaving.
	[Test]
	public async Task RegistrationTheServerGaveUpOnStillFails()
	{
		var service = Substitute.For<IConnectionServerService>();
		service.RegisterAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
			Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<Encoding>>(),
			Arg.Any<Action>(), Arg.Any<Func<string, string, ValueTask>>(), Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(),
			Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(call =>
			{
				call.ArgAt<Action>(7)();
				return Task.FromException(new OperationCanceledException("registration deadline"));
			});
		var descriptors = Substitute.For<IDescriptorGeneratorService>();
		descriptors.GetNextTelnetDescriptorAsync(Arg.Any<CancellationToken>()).Returns(42L);
		var input = new Pipe();
		var output = new Pipe();
		using var closed = new CancellationTokenSource();
		var context = new FakeConnectionContext(new PipeDuplex(input.Reader, output.Writer), closed.Token)
		{
			OnAbort = closed.Cancel
		};
		var server = new TelnetServer(NullLogger<TelnetServer>.Instance, service, Substitute.For<IMessageBus>(),
			descriptors, new ServerBuilderFactory(), new ConnectionServerOptions(), new MsspReportHolder(), new TerminalProbes());

		await Assert.That(async () => await server.OnConnectedAsync(context).WaitAsync(Timeout))
			.Throws<OperationCanceledException>();

		await Assert.That(closed.IsCancellationRequested).IsTrue();
		await service.Received(1).DisconnectAsync(42, Arg.Any<CancellationToken>());
		descriptors.Received(1).ReleaseTelnetDescriptor(42);
	}

	/// <summary>A builder factory in server mode, standing in for the one DI registers.</summary>
	private sealed class ServerBuilderFactory(ITelnetProtocolPlugin? plugin = null) : ITelnetInterpreterFactory
	{
		public TelnetInterpreterBuilder CreateBuilder()
		{
			var builder = new TelnetInterpreterBuilder()
				.UseMode(TelnetInterpreter.TelnetMode.Server)
				.UseLogger(NullLogger<TelnetInterpreter>.Instance);

			return plugin is null ? builder : builder.AddPlugin(plugin);
		}
	}

	private sealed class PipeDuplex(PipeReader input, PipeWriter output) : IDuplexPipe
	{
		public PipeReader Input { get; } = input;
		public PipeWriter Output { get; } = output;
	}

	private sealed class FakeConnectionContext(IDuplexPipe transport, CancellationToken closed) : ConnectionContext
	{
		public override IDuplexPipe Transport { get; set; } = transport;
		public override string ConnectionId { get; set; } = "test-connection";
		public override IFeatureCollection Features { get; } = new FeatureCollection();
		public override IDictionary<object, object?> Items { get; set; } = new Dictionary<object, object?>();
		public override CancellationToken ConnectionClosed { get; set; } = closed;
		public override EndPoint? RemoteEndPoint { get; set; } = new IPEndPoint(IPAddress.Loopback, 4321);
		public Action? OnAbort { get; init; }
		public override void Abort(ConnectionAbortedException abortReason) => OnAbort?.Invoke();
	}

	/// <summary>
	/// Runs the handler against a pipe pair and returns the client half: what to write to the server,
	/// what the server wrote back, and the handler's own task.
	/// </summary>
	private static (PipeWriter ToServer, PipeReader FromServer, Task Handler, List<object> Published, CancellationTokenSource Cts)
		StartServer(
			ConnectionServerOptions? options = null,
			IConnectionServerService? connectionService = null,
			Func<object, Task>? beforePublish = null,
			Action<IReadOnlyList<object>>? afterPublish = null,
			OutputSettingsHolder? settings = null,
			ConnectionTrafficCounters? traffic = null,
			uint negotiationWaitMilliseconds = 0)
	{
		settings ??= new OutputSettingsHolder();
		settings.Replace(new OutputSettingsMessage(settings.AsciiTranslations, settings.MediaBaseUrl,
			Pueblo: settings.Pueblo, NegotiationWaitMilliseconds: negotiationWaitMilliseconds));
		var clientToServer = new Pipe();
		var serverToClient = new Pipe();
		var cts = new CancellationTokenSource();

		var published = new List<object>();
		var bus = Substitute.For<IMessageBus>();
		bus.Publish(Arg.Any<object>(), Arg.Any<CancellationToken>())
			.ReturnsForAnyArgs(async call =>
			{
				if (beforePublish is not null)
				{
					await beforePublish(call[0]);
				}

				lock (published)
				{
					published.Add(call[0]);
					afterPublish?.Invoke(published);
				}
			});

		var descriptors = Substitute.For<IDescriptorGeneratorService>();
		descriptors.GetNextTelnetDescriptorAsync(Arg.Any<CancellationToken>()).Returns(42L);

		var server = new TelnetServer(
			NullLogger<TelnetServer>.Instance,
			connectionService ?? Substitute.For<IConnectionServerService>(),
			bus,
			descriptors,
			new ServerBuilderFactory(),
			// Registration is immediate unless a test is about the wait for negotiation.
			options ?? new ConnectionServerOptions(),
			new MsspReportHolder(),
			new TerminalProbes(),
			settings,
			traffic);

		var context = new FakeConnectionContext(
			new PipeDuplex(clientToServer.Reader, serverToClient.Writer), cts.Token);

		return (clientToServer.Writer, serverToClient.Reader, server.OnConnectedAsync(context), published, cts);
	}

	[Test]
	public async Task RegistrationCompletingMidTerminalTypeCycle_PreservesSnapshotOrder()
	{
		var releaseRegistration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var registrationComplete = 0;
		var partialPublishStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releasePartialPublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var laterPublishStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var bothSnapshotsRecorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var terminalPublishCount = 0;

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(), Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(),
				Arg.Any<string?>(), Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				await releaseRegistration.Task;
				Volatile.Write(ref registrationComplete, 1);
			});
		connectionService.Get(42).Returns(_ => Volatile.Read(ref registrationComplete) == 0
			? null
			: new ConnectionServerService.ConnectionData(
				42, null, ConnectionServerService.ConnectionState.Connected,
				_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
				() => Encoding.UTF8, () => { }, null, new ProtocolCapabilities(), null));

		async Task BeforePublish(object message)
		{
			if (message is not TerminalTypeNegotiatedMessage)
			{
				return;
			}

			if (Interlocked.Increment(ref terminalPublishCount) == 1)
			{
				partialPublishStarted.TrySetResult();
				await releasePartialPublish.Task;
				return;
			}

			laterPublishStarted.TrySetResult();
		}

		// Starting a publish is not the same as having recorded it: the second snapshot's publish can
		// have begun while its message is not yet in the list, so the assertions wait for the record.
		void AfterPublish(IReadOnlyList<object> recorded)
		{
			if (recorded.OfType<TerminalTypeNegotiatedMessage>().Count() == 2)
			{
				bothSnapshotsRecorded.TrySetResult();
			}
		}

		var (toServer, fromServer, handler, published, cancellation) = StartServer(
			connectionService: connectionService, beforePublish: BeforePublish, afterPublish: AfterPublish);
		using var cts = cancellation;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			await WriteAsync(toServer, [IAC, SB, TTYPE, IS, .. Encoding.ASCII.GetBytes("SharpMUTerm"), IAC, SE]);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));
			await Task.Delay(25);

			releaseRegistration.TrySetResult();
			await partialPublishStarted.Task.WaitAsync(Timeout);

			await WriteAsync(toServer, [IAC, SB, TTYPE, IS, .. Encoding.ASCII.GetBytes("MTTS 8"), IAC, SE]);
			await Task.Delay(100);
			await Assert.That(laterPublishStarted.Task.IsCompleted).IsFalse()
				.Because("post-registration snapshots must not overtake the queue being drained");

			releasePartialPublish.TrySetResult();
			await bothSnapshotsRecorded.Task.WaitAsync(Timeout);

			TerminalTypeNegotiatedMessage[] terminalTypes;
			lock (published)
			{
				terminalTypes = [.. published.OfType<TerminalTypeNegotiatedMessage>()];
			}

			await Assert.That(terminalTypes.Length).IsEqualTo(2);
			await Assert.That(terminalTypes[0].TerminalTypes.Count).IsLessThan(terminalTypes[1].TerminalTypes.Count);
		}
		finally
		{
			releaseRegistration.TrySetResult();
			releasePartialPublish.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>Reads from the server until <paramref name="predicate"/> accepts what has arrived so far.</summary>
	private static async Task<byte[]> ReadUntilAsync(PipeReader reader, Func<byte[], bool> predicate)
	{
		var seen = new List<byte>();
		using var cts = new CancellationTokenSource(Timeout);

		while (!predicate([.. seen]))
		{
			var result = await reader.ReadAsync(cts.Token);
			foreach (var segment in result.Buffer)
			{
				seen.AddRange(segment.ToArray());
			}

			reader.AdvanceTo(result.Buffer.End);

			if (result.IsCompleted && !predicate([.. seen]))
			{
				throw new InvalidOperationException(
					$"Server closed the pipe before the expected bytes arrived. Saw: {Describe(seen)}");
			}
		}

		return [.. seen];
	}

	private static string Describe(IEnumerable<byte> bytes) => string.Join(" ", bytes.Select(b => b.ToString()));

	private static bool Contains(byte[] haystack, params byte[] needle)
	{
		for (var i = 0; i + needle.Length <= haystack.Length; i++)
		{
			if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
			{
				return true;
			}
		}

		return false;
	}

	private static async Task WriteAsync(PipeWriter writer, params byte[] bytes)
	{
		await writer.WriteAsync(bytes);
		await writer.FlushAsync();
	}

	private static async Task<T?> WaitForPublishedAsync<T>(List<object> published) where T : class
	{
		var deadline = DateTimeOffset.UtcNow + Timeout;
		while (DateTimeOffset.UtcNow < deadline)
		{
			lock (published)
			{
				if (published.OfType<T>().FirstOrDefault() is { } found)
				{
					return found;
				}
			}

			await Task.Delay(25);
		}

		return null;
	}

	[Test]
	public async Task ServerOffersTerminalTypeNegotiation()
	{
		var (toServer, fromServer, handler, _, cts) = StartServer();
		try
		{
			var negotiation = await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await Assert.That(Contains(negotiation, IAC, DO, TTYPE)).IsTrue()
				.Because("terminfo() can only name a client that was asked to name itself (RFC 1091)");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	[Test]
	public async Task ServerOffersMxpByDefault()
	{
		var (toServer, fromServer, handler, _, cts) = StartServer();
		try
		{
			var negotiation = await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MXP));
			await Assert.That(Contains(negotiation, IAC, WILL, MXP)).IsTrue()
				.Because("a client cannot turn MXP on unless the server offers telnet option 91");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// The game's <c>pueblo</c> option is the switch: with it off, a connection is not sent the hello, and a
	/// <c>PUEBLOCLIENT</c> line is ordinary input rather than a handshake.
	/// </summary>
	[Test]
	public async Task PuebloOff_SendsNoHelloAndTakesNoHandshake()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer(settings: new OutputSettingsHolder());
		try
		{
			var seen = await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await WriteAsync(toServer, Encoding.ASCII.GetBytes("PUEBLOCLIENT 2.50\r\n"));

			var input = await WaitForPublishedAsync<TelnetInputMessage>(published);
			await Assert.That(input?.Input).IsEqualTo("PUEBLOCLIENT 2.50");
			await Assert.That(Encoding.ASCII.GetString(seen)).DoesNotContain(PuebloProtocol.Hello);
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// PennMUSH answers <c>PUEBLOCLIENT</c> with <c>PUEBLO_SEND</c>, and that answer is what moves the
	/// client into HTML mode. Recognising the handshake without sending it left a real Pueblo client in
	/// text mode, showing every tag as text. A repeat gets the short form, without the clear.
	/// </summary>
	[Test]
	public async Task PuebloHandshake_IsAnsweredWithTheStartSequence()
	{
		var settings = new OutputSettingsHolder();
		settings.Replace(new OutputSettingsMessage(new Dictionary<string, string>(), Pueblo: true));
		var (toServer, fromServer, handler, _, cancellation) = StartServer(settings: settings);
		using var cts = cancellation;
		try
		{
			await ReadUntilAsync(fromServer, seen => Encoding.ASCII.GetString(seen).Contains(PuebloProtocol.Hello));
			await WriteAsync(toServer, Encoding.ASCII.GetBytes("PUEBLOCLIENT 2.50\r\n"));
			var answered = await ReadUntilAsync(fromServer,
				seen => Encoding.ASCII.GetString(seen).Contains(PuebloProtocol.Start));
			await Assert.That(Encoding.ASCII.GetString(answered)).Contains(PuebloProtocol.Start);

			await WriteAsync(toServer, Encoding.ASCII.GetBytes("PUEBLOCLIENT 2.50\r\n"));
			var again = await ReadUntilAsync(fromServer,
				seen => Encoding.ASCII.GetString(seen).Contains(PuebloProtocol.Restart));
			await Assert.That(Encoding.ASCII.GetString(again)).Contains(PuebloProtocol.Restart);
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// A Pueblo client that answers the hello inside the negotiation window (MUSHclient answers at once) is
	/// registered as Pueblo, so the connect screen it is shown is already Pueblo. One that answers after
	/// registration was shown the screen as ANSI, and is switched to Pueblo from there.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task PuebloAnswer_RegistersAsPuebloOnlyWhenItCameBeforeRegistration(bool beforeRegistration)
	{
		var registered = new TaskCompletionSource<ProtocolCapabilities?>(TaskCreationOptions.RunContinuationsAsynchronously);
		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				registered.TrySetResult(call.ArgAt<ProtocolCapabilities?>(9));
				return Task.CompletedTask;
			});
		var settings = new OutputSettingsHolder();
		settings.Replace(new OutputSettingsMessage(new Dictionary<string, string>(), Pueblo: true));
		var (toServer, fromServer, handler, published, cancellation) = StartServer(
			connectionService: connectionService, settings: settings,
			negotiationWaitMilliseconds: beforeRegistration ? 2000u : 0u);
		using var cts = cancellation;
		try
		{
			await ReadUntilAsync(fromServer, seen => Encoding.ASCII.GetString(seen).Contains(PuebloProtocol.Hello));
			if (!beforeRegistration) await registered.Task.WaitAsync(Timeout);
			await WriteAsync(toServer, Encoding.ASCII.GetBytes("PUEBLOCLIENT 1.10\r\n"));

			var message = await WaitForPublishedAsync<PuebloNegotiatedMessage>(published);
			var capabilities = await registered.Task.WaitAsync(Timeout);

			await Assert.That(message).IsNotNull();
			await Assert.That(capabilities!.Format)
				.IsEqualTo(beforeRegistration ? OutputFormat.Pueblo : OutputFormat.Ansi);
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// MXP's <c>&lt;SUPPORT&gt;</c> question, and the answer recorded on the connection so the renderer
	/// can hold the client to it.
	/// </summary>
	/// <remarks>
	/// The first thing recorded has to be the client's answer. The question is asked from the callback
	/// that runs while the interpreter is processing the bytes which started MXP mode, and the read loop
	/// is waiting on that processing — so waiting there for the reply would stall the loop that delivers
	/// it, time out, and write down that a client which answered at once supports nothing. Until the
	/// deadline passes that is what the renderer would have gone by.
	/// </remarks>
	[Test]
	public async Task MxpSupport_IsAskedAndTheAnswerRecorded()
	{
		var recorded = new List<string?>();
		var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var capabilities = new ProtocolCapabilities();

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService.Get(42).Returns(_ => new ConnectionServerService.ConnectionData(
			42, null, ConnectionServerService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
			() => Encoding.UTF8, () => { }, null, capabilities, null));
		connectionService
			.UpdateCapabilities(Arg.Any<long>(), Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>())
			.Returns(call =>
			{
				capabilities = call.Arg<Func<ProtocolCapabilities, ProtocolCapabilities>>()(capabilities);
				lock (recorded)
				{
					// The empty placeholder written when MXP starts is not an answer.
					if (!string.IsNullOrEmpty(capabilities.MxpSupported))
					{
						recorded.Add(capabilities.MxpSupported);
						answered.TrySetResult();
					}
				}

				return true;
			});

		// Register immediately: later SUPPORT replies must still reach the capability callback.
		var (toServer, fromServer, handler, _, cancellation) = StartServer(
			new ConnectionServerOptions(), connectionService);
		using var cts = cancellation;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MXP));
			await WriteAsync(toServer, IAC, DO, MXP);

			// The question goes out on a secure line, since that is the only mode a tag is read in.
			var asked = await ReadUntilAsync(fromServer, seen => Encoding.ASCII.GetString(seen).Contains("<SUPPORT "));
			await Assert.That(Encoding.ASCII.GetString(asked)).Contains("IMAGE")
				.Because("the question names the elements this server writes");
			await Assert.That(Encoding.ASCII.GetString(asked)).Contains(" SEND")
				.Because("the renderer reads SEND to tell whether the client follows command links");

			await WriteAsync(toServer, Encoding.ASCII.GetBytes("\u001b[1z<SUPPORTS +SOUND +IMAGE -FRAME +SEND>\r\n"));
			await answered.Task.WaitAsync(Timeout);

			string first;
			lock (recorded) first = recorded[0]!;

			await Assert.That(first).Contains("SOUND");
			await Assert.That(first).Contains("IMAGE");
			await Assert.That(first).Contains("SEND");
			await Assert.That(first).DoesNotContain("FRAME")
				.Because("an element the client refused is one the renderer must not write");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// While the <c>&lt;SUPPORT&gt;</c> question is outstanding, the connection is MXP and renders none
	/// of the elements asked about. A client that is slow to answer, or never does, would otherwise be
	/// sent a SOUND, IMAGE or FRAME tag by whatever output raced the question — the welcome, a login —
	/// since a connection with no answer on record is written every element.
	/// </summary>
	[Test]
	public async Task MxpSupport_WhileUnanswered_NoElementIsWritten()
	{
		var capabilities = new ProtocolCapabilities();

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService.Get(42).Returns(_ => new ConnectionServerService.ConnectionData(
			42, null, ConnectionServerService.ConnectionState.Connected,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
			() => Encoding.UTF8, () => { }, null, capabilities, null));
		connectionService
			.UpdateCapabilities(Arg.Any<long>(), Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>())
			.Returns(call =>
			{
				lock (connectionService)
				{
					capabilities = call.Arg<Func<ProtocolCapabilities, ProtocolCapabilities>>()(capabilities);
				}

				return true;
			});

		var (toServer, fromServer, handler, _, cancellation) = StartServer(
			new ConnectionServerOptions(), connectionService);
		using var cts = cancellation;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MXP));
			await WriteAsync(toServer, IAC, DO, MXP);

			// The question is asked only after the connection became MXP; the client does not answer.
			await ReadUntilAsync(fromServer, seen => Encoding.ASCII.GetString(seen).Contains("<SUPPORT "));

			ProtocolCapabilities seen;
			lock (connectionService) seen = capabilities;

			await Assert.That(seen.Format).IsEqualTo(OutputFormat.Mxp);
			await Assert.That(seen.MxpSupported).IsEqualTo(string.Empty)
				.Because("an unanswered question must not leave every element enabled");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// A client agrees to MXP in its first answer, well before the connection registers. The switch to
	/// MXP output waits for registration like every other capability, instead of giving up on a handle
	/// that is not there yet and leaving the connection on ANSI for good.
	/// </summary>
	[Test]
	public async Task MxpBeforeRegistration_StillSwitchesTheFormat()
	{
		var registrationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releaseRegistration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var registrationComplete = 0;
		var capabilities = new ProtocolCapabilities();

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				registrationStarted.TrySetResult();
				await releaseRegistration.Task;
				Volatile.Write(ref registrationComplete, 1);
			});
		connectionService.Get(42).Returns(_ => Volatile.Read(ref registrationComplete) == 0
			? null
			: new ConnectionServerService.ConnectionData(
				42, null, ConnectionServerService.ConnectionState.Connected,
				_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
				() => Encoding.UTF8, () => { }, null, capabilities, null));
		connectionService
			.UpdateCapabilities(Arg.Any<long>(), Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>())
			.Returns(call =>
			{
				lock (connectionService)
				{
					capabilities = call.Arg<Func<ProtocolCapabilities, ProtocolCapabilities>>()(capabilities);
				}

				return true;
			});

		var (toServer, fromServer, handler, published, cts) = StartServer(
			new ConnectionServerOptions(), connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MXP));
			await registrationStarted.Task.WaitAsync(Timeout);
			await WriteAsync(toServer, IAC, DO, MXP);
			await ReadUntilAsync(fromServer, seen =>
				Contains(seen, IAC, SB, MXP, IAC, SE) && Encoding.ASCII.GetString(seen).Contains("<SUPPORT "));

			// Longer than a retry against the unregistered handle would have waited.
			await Task.Delay(ConnectionRetryPolicy.MaxAttempts * ConnectionRetryPolicy.Delay * 2);
			releaseRegistration.TrySetResult();

			await Assert.That(await WaitForPublishedAsync<MxpNegotiatedMessage>(published)).IsNotNull();

			ProtocolCapabilities seen;
			lock (connectionService) seen = capabilities;
			await Assert.That(seen.Format).IsEqualTo(OutputFormat.Mxp);
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	[Test]
	public async Task ServerOmitsMxp_WhenDisabled()
	{
		var (toServer, fromServer, handler, _, cts) = StartServer(new ConnectionServerOptions { MxpEnabled = false });
		try
		{
			// TTYPE is offered in the same initial burst, so seeing it means MXP's absence is settled
			// rather than merely not having arrived yet.
			var negotiation = await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await Assert.That(Contains(negotiation, IAC, WILL, MXP)).IsFalse()
				.Because("MxpEnabled=false must keep the option off the wire");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	[Test]
	public async Task ClientTerminalType_IsPublishedToTheMainProcess()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await WriteAsync(toServer, IAC, WILL, TTYPE);

			// The server answers WILL with IAC SB TTYPE SEND IAC SE, and asks again after each answer
			// until one repeats — RFC 1091's way of saying the list has ended.
			var name = Encoding.ASCII.GetBytes("SharpMUTerm");
			foreach (var _ in Enumerable.Range(0, 2))
			{
				await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));
				await WriteAsync(toServer, [IAC, SB, TTYPE, IS, .. name, IAC, SE]);
			}

			var message = await WaitForPublishedAsync<TerminalTypeNegotiatedMessage>(published);

			await Assert.That(message).IsNotNull()
				.Because("the terminal type lives in the main process's connection metadata, so it has to be published");
			await Assert.That(message!.Handle).IsEqualTo(42L);
			await Assert.That(message.TerminalTypes).Contains("SharpMUTerm")
				.Because("terminfo() reports the first reported terminal type as the client");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// The plaintext listener attaches no ITlsHandshakeFeature, so a connection on it must report
	/// ssl() as false. The claim is made from the handshake that happened, never from the port
	/// number — a TLS endpoint is what makes it true, and there is none here.
	/// </summary>
	/// <summary>
	/// The race CodeRabbit flagged, made deterministic: the read loop starts at BuildAndStartAsync,
	/// which is before RegisterAsync, so a client answering TTYPE inside one round trip can outrun its
	/// own registration. Every consumer that writes connection metadata gives up on an unregistered
	/// handle after ConnectionRetryPolicy's five 50ms attempts, so anything published in that window
	/// used to be dropped — the client's terminal type silently lost, and terminfo() back to "unknown"
	/// for exactly the clients that answered. Here registration is held well past that budget; nothing
	/// may leave until it completes.
	/// </summary>
	[Test]
	public async Task NegotiationBeforeRegistration_IsHeldRatherThanDropped()
	{
		var registrationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releaseRegistration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var registrationComplete = 0;

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				registrationStarted.TrySetResult();
				await releaseRegistration.Task;
				Volatile.Write(ref registrationComplete, 1);
			});
		connectionService.Get(42).Returns(_ => Volatile.Read(ref registrationComplete) == 0
			? null
			: new ConnectionServerService.ConnectionData(
				42, null, ConnectionServerService.ConnectionState.Connected,
				_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
				() => Encoding.UTF8, () => { }, null, new ProtocolCapabilities(), null));

		var (toServer, fromServer, handler, published, cts) = StartServer(connectionService: connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await registrationStarted.Task.WaitAsync(Timeout);

			// A complete TTYPE exchange while registration is still in flight.
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			var name = Encoding.ASCII.GetBytes("SharpMUTerm");
			foreach (var _ in Enumerable.Range(0, 2))
			{
				await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));
				await WriteAsync(toServer, [IAC, SB, TTYPE, IS, .. name, IAC, SE]);
			}

			// Longer than the consumers would wait for a registration that had not happened.
			await Task.Delay(ConnectionRetryPolicy.MaxAttempts * ConnectionRetryPolicy.Delay * 2);

			lock (published)
			{
				var leaked = published.ToArray();

				Assert.That(leaked).IsEmpty()
					.Because("a consumer would drop these: the handle is not registered yet")
					.GetAwaiter().GetResult();
			}

			connectionService.DidNotReceive().UpdateCapabilities(
				Arg.Any<long>(), Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>());

			releaseRegistration.TrySetResult();

			var terminalType = await WaitForPublishedAsync<TerminalTypeNegotiatedMessage>(published);
			await Assert.That(terminalType).IsNotNull()
				.Because("held is not dropped — it goes out once the handle exists to receive it");
			await Assert.That(terminalType!.TerminalTypes).Contains("SharpMUTerm");
			connectionService.Received(1).UpdateCapabilities(
				42, Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>());

			await Assert.That(await WaitForPublishedAsync<TelnetNegotiatedMessage>(published)).IsNotNull();
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// GRA-83: a client that types as soon as it connects — the parity harness sends INFO the moment
	/// the socket opens — could deliver its first line before RegisterAsync. Published then, the line
	/// carried no SessionId, so the engine skipped its registration wait and parsed it for a handle it
	/// had not registered: about one connection in five never got an answer. The line has to be held
	/// until registration and go out stamped with the session it belongs to, in the order typed.
	/// </summary>
	[Test]
	public async Task InputBeforeRegistration_IsHeldAndCarriesItsSession()
	{
		var registrationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var releaseRegistration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var registrationComplete = 0;

		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				registrationStarted.TrySetResult();
				await releaseRegistration.Task;
				Volatile.Write(ref registrationComplete, 1);
			});
		connectionService.Get(42).Returns(_ => Volatile.Read(ref registrationComplete) == 0
			? null
			: new ConnectionServerService.ConnectionData(
				42, null, ConnectionServerService.ConnectionState.Connected,
				_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
				() => Encoding.UTF8, () => { }, null, new ProtocolCapabilities(), null, SessionId: "session-1"));

		var (toServer, fromServer, handler, published, cts) = StartServer(connectionService: connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await registrationStarted.Task.WaitAsync(Timeout);

			await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes("INFO\r\nWHO\r\n")]);
			// The read loop handles bytes in order, so once the server answers this WILL, both lines
			// above have been submitted.
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			lock (published)
			{
				Assert.That(published.OfType<TelnetInputMessage>().ToArray()).IsEmpty()
					.Because("published now, the line has no session and the engine loses it")
					.GetAwaiter().GetResult();
			}

			releaseRegistration.TrySetResult();

			var deadline = DateTimeOffset.UtcNow + Timeout;
			TelnetInputMessage[] inputs = [];
			while (inputs.Length < 2 && DateTimeOffset.UtcNow < deadline)
			{
				await Task.Delay(25);
				lock (published)
				{
					inputs = [.. published.OfType<TelnetInputMessage>()];
				}
			}

			await Assert.That(inputs.Select(input => input.Input)).IsEquivalentTo(["INFO", "WHO"]);
			await Assert.That(inputs[0].Input).IsEqualTo("INFO");
			await Assert.That(inputs.All(input => input.SessionId == "session-1")).IsTrue()
				.Because("the engine matches input to a registration by its session");
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// Registration held back while a client floods: what it may send first is capped, so a slow
	/// registration cannot make the server buffer input at network speed. Past the cap lines are
	/// dropped; once registered, input flows as normal.
	/// </summary>
	[Test]
	public async Task InputBeforeRegistration_IsCapped()
	{
		var (connectionService, releaseRegistration) = HeldRegistration();
		var (toServer, fromServer, handler, published, cts) = StartServer(connectionService: connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));

			var line = new string('x', 1024);
			var lines = TelnetServer.MaxInputHeldBeforeRegistration / line.Length + 1;
			foreach (var _ in Enumerable.Range(0, lines))
			{
				await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes(line + "\r\n")]);
			}
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			releaseRegistration.TrySetResult();
			// Until what was held has been flushed, the cap still applies to anything new.
			await WaitForInputsAsync(published, lines - 1);
			await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes("WHO\r\n")]);

			var inputs = await WaitForInputsAsync(published, lines);
			await Assert.That(inputs.Length).IsEqualTo(lines)
				.Because("every line under the cap, then the one sent after registration; the one over it is dropped");
			await Assert.That(inputs[^1].Input).IsEqualTo("WHO");
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>Blank lines are queued messages too, so they count against the cap.</summary>
	[Test]
	public async Task BlankInputBeforeRegistration_IsCapped()
	{
		var (connectionService, releaseRegistration) = HeldRegistration();
		var (toServer, fromServer, handler, published, cts) = StartServer(connectionService: connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));

			var blanks = string.Concat(Enumerable.Repeat("\r\n", TelnetServer.MaxInputHeldBeforeRegistration + 100));
			await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes(blanks)]);
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			releaseRegistration.TrySetResult();

			// Everything held goes out before anything sent after registration, so once WHO arrives the
			// count of blanks ahead of it is final.
			await WaitForInputsAsync(published, TelnetServer.MaxInputHeldBeforeRegistration);
			await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes("WHO\r\n")]);
			var deadline = DateTimeOffset.UtcNow + Timeout;
			TelnetInputMessage[] inputs = [];
			while (inputs.LastOrDefault()?.Input != "WHO" && DateTimeOffset.UtcNow < deadline)
			{
				await Task.Delay(25);
				lock (published)
				{
					inputs = [.. published.OfType<TelnetInputMessage>()];
				}
			}

			await Assert.That(inputs.LastOrDefault()?.Input).IsEqualTo("WHO");
			await Assert.That(inputs.Length - 1).IsEqualTo(TelnetServer.MaxInputHeldBeforeRegistration);
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>
	/// A negotiation report held for registration that then fails to publish must not take the input
	/// queued behind it down with it.
	/// </summary>
	[Test]
	public async Task HeldInput_IsPublishedEvenWhenAHeldNegotiationReportFails()
	{
		var (connectionService, releaseRegistration) = HeldRegistration();
		var (toServer, fromServer, handler, published, cts) = StartServer(
			connectionService: connectionService,
			beforePublish: message => message is TelnetNegotiatedMessage or TerminalTypeNegotiatedMessage
				? Task.FromException(new InvalidOperationException("publish timed out"))
				: Task.CompletedTask);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));
			// The telnet report is queued first; INFO behind it, then the terminal type. The second SEND
			// answers the terminal type, so INFO has been read by the time it arrives.
			await WriteAsync(toServer, [.. Encoding.ASCII.GetBytes("INFO\r\n"), IAC, SB, TTYPE, IS, .. Encoding.ASCII.GetBytes("SharpMUTerm"), IAC, SE]);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			releaseRegistration.TrySetResult();

			var inputs = await WaitForInputsAsync(published, 1);
			await Assert.That(inputs.Select(input => input.Input).ToArray()).IsEquivalentTo(["INFO"]);
		}
		finally
		{
			releaseRegistration.TrySetResult();
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	/// <summary>A connection service whose RegisterAsync waits for the returned source; handle 42.</summary>
	private static (IConnectionServerService Service, TaskCompletionSource Release) HeldRegistration()
	{
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var complete = 0;
		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(), Arg.Any<bool>(), cancellationToken: Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				await release.Task;
				Volatile.Write(ref complete, 1);
			});
		connectionService.Get(42).Returns(_ => Volatile.Read(ref complete) == 0
			? null
			: new ConnectionServerService.ConnectionData(
				42, null, ConnectionServerService.ConnectionState.Connected,
				_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask,
				() => Encoding.UTF8, () => { }, null, new ProtocolCapabilities(), null, SessionId: "session-1"));
		return (connectionService, release);
	}

	private static async Task<TelnetInputMessage[]> WaitForInputsAsync(List<object> published, int count)
	{
		var deadline = DateTimeOffset.UtcNow + Timeout;
		TelnetInputMessage[] inputs = [];
		while (inputs.Length < count && DateTimeOffset.UtcNow < deadline)
		{
			await Task.Delay(25);
			lock (published)
			{
				inputs = [.. published.OfType<TelnetInputMessage>()];
			}
		}

		return inputs;
	}

	[Test]
	public async Task PlaintextListener_DoesNotClaimSsl()
	{
		var connectionService = Substitute.For<IConnectionServerService>();
		var (toServer, fromServer, handler, _, cts) = StartServer(connectionService: connectionService);
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));

			await connectionService.Received(1).RegisterAsync(
				Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), "telnet",
				Arg.Any<Func<byte[], ValueTask>>(), Arg.Any<Func<byte[], ValueTask>>(),
				Arg.Any<Func<Encoding>>(), Arg.Any<Action>(),
				Arg.Any<Func<string, string, ValueTask>>(),
				Arg.Any<ProtocolCapabilities?>(), Arg.Any<string>(),
				isSecure: false, cancellationToken: Arg.Any<CancellationToken>());
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	[Test]
	public async Task AnsweringAnOption_MarksTheClientAsSpeakingTelnet()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));
			await WriteAsync(toServer, IAC, WILL, TTYPE);

			// The client need not finish naming itself; agreeing to the option is already proof it
			// speaks telnet, and a crawler that reads the login screen and leaves never sends a line.
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			await Assert.That(await WaitForPublishedAsync<TelnetNegotiatedMessage>(published)).IsNotNull()
				.Because("terminfo() reports \"telnet\" from a negotiated option, so one has to be reported");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	[Test]
	public async Task RawSocket_IsNotMarkedAsSpeakingTelnet()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, TTYPE));

			// A bare "nc host port" session: it ignores every option we offered and just types.
			await WriteAsync(toServer, Encoding.ASCII.GetBytes("connect God\r\n"));

			var input = await WaitForPublishedAsync<TelnetInputMessage>(published);
			await Assert.That(input).IsNotNull()
				.Because("the line still has to reach the parser; only the telnet claim is withheld");

			bool claimed;
			lock (published)
			{
				claimed = published.OfType<TelnetNegotiatedMessage>().Any();
			}

			await Assert.That(claimed).IsFalse()
				.Because("arriving on the telnet port is not the same as speaking telnet");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
			cts.Dispose();
		}
	}

	private const byte DONT = 254;
	private const byte EOR = 25;
	private const byte EORMARK = 239;
	private const byte GA = 249;
	private const byte MSDP = 69;
	private const byte MSDP_VAR = 1;
	private const byte MSDP_VAL = 2;
	private const byte GMCP = 201;

	/// <summary>
	/// An MSDP request used to be written straight back to the client as text, so a client that asked
	/// <c>LIST COMMANDS</c> saw <c>{"LIST":"COMMANDS"}</c> printed in its window and got no answer.
	/// </summary>
	[Test]
	public async Task MsdpRequest_IsAnsweredOverMsdpNotEchoedAsText()
	{
		var (toServer, fromServer, handler, _, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MSDP));
			await WriteAsync(toServer, IAC, DO, MSDP);
			await WriteAsync(toServer, [IAC, SB, MSDP, MSDP_VAR, .. "LIST"u8.ToArray(), MSDP_VAL, .. "COMMANDS"u8.ToArray(), IAC, SE]);

			var answer = await ReadUntilAsync(fromServer,
				seen => Contains(seen, [IAC, SB, MSDP, MSDP_VAR, .. "COMMANDS"u8.ToArray()]));

			await Assert.That(Contains(answer, "REPORT"u8.ToArray())).IsTrue()
				.Because("LIST COMMANDS is answered with the commands the server understands");
			await Assert.That(Contains(answer, "{\"LIST\""u8.ToArray())).IsFalse()
				.Because("the request is not the answer, and must never reach the client as text");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	[Test]
	public async Task MsdpClientName_IsPublishedToTheMainProcess()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, MSDP));
			await WriteAsync(toServer, IAC, DO, MSDP);
			await WriteAsync(toServer, [IAC, SB, MSDP, MSDP_VAR, .. "CLIENT_NAME"u8.ToArray(), MSDP_VAL, .. "Mudlet"u8.ToArray(), IAC, SE]);

			var message = await WaitForPublishedAsync<MSDPUpdateMessage>(published);

			await Assert.That(message).IsNotNull();
			await Assert.That(message!.Variables["CLIENT_NAME"]).IsEqualTo("Mudlet");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// A prompt ends in IAC EOR once the client agrees to End of Record, and in IAC GA otherwise.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Prompt_EndsInEorOnlyWhenTheClientAgrees(bool agrees)
	{
		var service = Substitute.For<IConnectionServerService>();
		var (toServer, fromServer, handler, _, cts) = StartServer(connectionService: service);
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, EOR));
			await WriteAsync(toServer, IAC, agrees ? DO : DONT, EOR);
			// Settled once a later option is answered: the read loop handles bytes in order.
			await WriteAsync(toServer, IAC, WILL, TTYPE);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, TTYPE, SEND, IAC, SE));

			var prompt = await RegisteredPromptWriterAsync(service);
			await prompt("> "u8.ToArray());

			var written = await ReadUntilAsync(fromServer, seen => Contains(seen, (byte)'>', (byte)' ', IAC));
			await Assert.That(Contains(written, (byte)'>', (byte)' ', IAC, agrees ? EORMARK : GA)).IsTrue()
				.Because($"saw {Describe(written)}");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// <c>oob()</c> sends GMCP to a connection marked as speaking it. That mark used to wait for the client
	/// to send a GMCP package; agreeing to the option is enough.
	/// </summary>
	[Test]
	public async Task GmcpAgreement_IsPublishedToTheMainProcess()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, GMCP));
			await WriteAsync(toServer, IAC, DO, GMCP);

			var message = await WaitForPublishedAsync<GMCPNegotiatedMessage>(published);

			await Assert.That(message).IsNotNull();
			await Assert.That(message!.Agreed).IsTrue();
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	[Test]
	public async Task GmcpCorePing_IsAnswered()
	{
		var (toServer, fromServer, handler, _, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, GMCP));
			await WriteAsync(toServer, IAC, DO, GMCP);
			await WriteAsync(toServer, [IAC, SB, GMCP, .. "Core.Ping"u8.ToArray(), IAC, SE]);

			var answer = await ReadUntilAsync(fromServer,
				seen => Contains(seen, [IAC, SB, GMCP, .. "Core.Ping"u8.ToArray(), IAC, SE]));

			await Assert.That(Contains(answer, [IAC, SB, GMCP, .. "Core.Ping"u8.ToArray(), IAC, SE])).IsTrue();
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// The client's Core.Supports list leaves the connection server: gmcpsupports() and
	/// <c>oob(..., supported)</c> read it in the main process. Each change sends the whole list.
	/// </summary>
	[Test]
	public async Task GmcpCoreSupports_IsPublishedToTheMainProcess()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, WILL, GMCP));
			await WriteAsync(toServer, IAC, DO, GMCP);
			await WriteAsync(toServer,
				[IAC, SB, GMCP, .. "Core.Supports.Set [\"Room 1\", \"Client.Media 1\"]"u8.ToArray(), IAC, SE]);

			var message = await WaitForPublishedAsync<GMCPSupportsMessage>(published);

			await Assert.That(message).IsNotNull();
			await Assert.That(message!.Modules).IsEquivalentTo(["Room 1", "Client.Media 1"]);
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>
	/// The renderer sends Client.Media only to a client that agreed to GMCP and listed it, so the connection keeps
	/// the list: empty once GMCP is agreed, then what Core.Supports says. With <c>media_base_url</c> set, the client
	/// is told where the game's sounds are as soon as it agrees.
	/// </summary>
	[Test]
	public async Task GmcpModules_AreKeptOnTheConnectionAndTheMediaDefaultIsSent()
	{
		var capabilities = new ProtocolCapabilities();
		var listed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var seen = new List<string?>();
		var connectionService = Substitute.For<IConnectionServerService>();
		connectionService
			.UpdateCapabilities(Arg.Any<long>(), Arg.Any<Func<ProtocolCapabilities, ProtocolCapabilities>>())
			.Returns(call =>
			{
				lock (seen)
				{
					capabilities = call.Arg<Func<ProtocolCapabilities, ProtocolCapabilities>>()(capabilities);
					seen.Add(capabilities.GmcpModules);
					if (capabilities.GmcpModules?.Contains("Client.Media") == true) listed.TrySetResult();
				}

				return true;
			});
		var settings = new OutputSettingsHolder();
		settings.Replace(new OutputSettingsMessage(new Dictionary<string, string>(), "https://example.com/media"));

		var (toServer, fromServer, handler, _, cts) = StartServer(connectionService: connectionService, settings: settings);
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, bytes => Contains(bytes, IAC, WILL, GMCP));
			await WriteAsync(toServer, IAC, DO, GMCP);
			var sent = await ReadUntilAsync(fromServer, bytes => Contains(bytes, "Client.Media.Default"u8.ToArray()));
			await Assert.That(Encoding.UTF8.GetString(sent)).Contains("https://example.com/media/");

			await WriteAsync(toServer,
				[IAC, SB, GMCP, .. "Core.Supports.Set [\"Room 1\", \"Client.Media 1\"]"u8.ToArray(), IAC, SE]);
			await listed.Task.WaitAsync(Timeout);

			string?[] recorded;
			lock (seen) recorded = [.. seen.Where(modules => modules is not null)];
			await Assert.That(recorded.First()).IsEqualTo(string.Empty);
			await Assert.That(recorded.Last()).IsEqualTo("Room 1 Client.Media 1");
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	private const byte NEW_ENVIRON = 39;
	private const byte ENV_VAR = 0;
	private const byte ENV_VAL = 1;

	/// <summary>
	/// MNES: the server asks for the client's variables, and its name, version and time zone are reported.
	/// IPADDRESS is sent too, and must go nowhere.
	/// </summary>
	[Test]
	public async Task MnesClientNameAndTimeZone_ArePublishedAndIpAddressIgnored()
	{
		var (toServer, fromServer, handler, published, cts) = StartServer();
		using var serverLifetime = cts;
		try
		{
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, DO, NEW_ENVIRON));
			await WriteAsync(toServer, IAC, WILL, NEW_ENVIRON);
			await ReadUntilAsync(fromServer, seen => Contains(seen, IAC, SB, NEW_ENVIRON, SEND));
			await WriteAsync(toServer, [IAC, SB, NEW_ENVIRON, IS,
				ENV_VAR, .. "CLIENT_NAME"u8.ToArray(), ENV_VAL, .. "Mudlet"u8.ToArray(),
				ENV_VAR, .. "CLIENT_VERSION"u8.ToArray(), ENV_VAL, .. "4.17"u8.ToArray(),
				ENV_VAR, .. "TZ"u8.ToArray(), ENV_VAL, .. "America/Chicago"u8.ToArray(),
				ENV_VAR, .. "IPADDRESS"u8.ToArray(), ENV_VAL, .. "203.0.113.9"u8.ToArray(),
				IAC, SE]);

			var message = await WaitForPublishedAsync<ClientIdentityMessage>(published);

			await Assert.That(message).IsNotNull();
			await Assert.That(message!.Name).IsEqualTo("Mudlet");
			await Assert.That(message.Version).IsEqualTo("4.17");
			var zone = await WaitForPublishedAsync<ClientTimeZoneMessage>(published);
			await Assert.That(zone?.Zone).IsEqualTo("America/Chicago");

			bool leaked;
			bool gameInput;
			lock (published)
			{
				leaked = published.Any(item => item.ToString()?.Contains("203.0.113.9") == true);
				gameInput = published.OfType<TelnetInputMessage>().Any();
			}

			await Assert.That(leaked).IsFalse().Because("a client may not choose the address sitelock sees");
			await Assert.That(gameInput).IsFalse();
		}
		finally
		{
			await cts.CancelAsync();
			await toServer.CompleteAsync();
			await handler.WaitAsync(Timeout);
		}
	}

	/// <summary>The prompt writer the connection handed the connection service when it registered.</summary>
	private static async Task<Func<byte[], ValueTask>> RegisteredPromptWriterAsync(IConnectionServerService service)
	{
		var deadline = DateTimeOffset.UtcNow + Timeout;
		while (DateTimeOffset.UtcNow < deadline)
		{
			var registration = service.ReceivedCalls()
				.FirstOrDefault(call => call.GetMethodInfo().Name == nameof(IConnectionServerService.RegisterAsync));
			if (registration is not null)
			{
				return (Func<byte[], ValueTask>)registration.GetArguments()[5]!;
			}

			await Task.Delay(25);
		}

		throw new TimeoutException("The connection never registered");
	}
}
