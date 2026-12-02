using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.SocketServer.Services;
using TelnetNegotiationCore.WebSockets;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>
/// One telnet connection, start to end, over every way a client reaches the connection server: the telnet port, and
/// <c>/telnet</c> with each subprotocol it answers. Each runs on the real host (Kestrel, TelnetServer, the
/// connection service); only the broker is replaced.
/// </summary>
public class TelnetTransportSmokeTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

	public enum Transport
	{
		Tcp,
		WebSocketTelnet,
		WebSocketTelnetAlias,
		WebSocketNoSubprotocol,
		WebSocketTelnetBase64
	}

	[Test]
	[Arguments(Transport.Tcp)]
	[Arguments(Transport.WebSocketTelnet)]
	[Arguments(Transport.WebSocketTelnetAlias)]
	[Arguments(Transport.WebSocketNoSubprotocol)]
	[Arguments(Transport.WebSocketTelnetBase64)]
	public async Task TheServerEndingAConnectionClosesItAndUnregistersIt(Transport transport)
	{
		using var timeout = new CancellationTokenSource(Timeout);
		await using var server = await StartAsync(timeout.Token);
		await using var client = await Client.ConnectAsync(server, transport, timeout.Token);
		var handle = await ExchangeAsync(server, client, timeout.Token);
		var connections = server.App.Services.GetRequiredService<IConnectionServerService>();

		// What QUIT and @boot do.
		connections.Get(handle)!.DisconnectFunction();

		await client.ReadUntilClosedAsync(timeout.Token);
		await WaitUntilGoneAsync(connections, handle, timeout.Token);
		if (client.Socket is { } socket)
			await Assert.That(socket.CloseStatus).IsEqualTo(WebSocketCloseStatus.NormalClosure);
	}

	[Test]
	[Arguments(Transport.Tcp)]
	[Arguments(Transport.WebSocketTelnet)]
	[Arguments(Transport.WebSocketTelnetAlias)]
	[Arguments(Transport.WebSocketNoSubprotocol)]
	[Arguments(Transport.WebSocketTelnetBase64)]
	public async Task TheClientLeavingUnregistersTheConnection(Transport transport)
	{
		using var timeout = new CancellationTokenSource(Timeout);
		await using var server = await StartAsync(timeout.Token);
		var client = await Client.ConnectAsync(server, transport, timeout.Token);
		var handle = await ExchangeAsync(server, client, timeout.Token);
		var connections = server.App.Services.GetRequiredService<IConnectionServerService>();

		await client.DisposeAsync();

		await WaitUntilGoneAsync(connections, handle, timeout.Token);
	}

	/// <summary>
	/// Registration as telnet, the server's opening negotiation, a line of input to the main process and a line of
	/// output back: what every telnet connection does first.
	/// </summary>
	private static async Task<long> ExchangeAsync(NativeTelnetTlsTests.TestServer server, Client client, CancellationToken ct)
	{
		var established = await server.Backend.Established.Reader.ReadAsync(ct);
		await Assert.That(established.ConnectionType).IsEqualTo("telnet");
		await Assert.That(established.IsSecure).IsFalse();

		await client.ReadThroughAsync([255, 253, 24], ct); // IAC DO TTYPE
		await client.WriteAsync("look\r\n"u8.ToArray(), ct);
		var input = await server.Backend.Input.Reader.ReadAsync(ct);
		await Assert.That(input.Handle).IsEqualTo(established.Handle);
		await Assert.That(input.Input).IsEqualTo("look");

		var connection = server.App.Services.GetRequiredService<IConnectionServerService>().Get(established.Handle)
			?? throw new InvalidOperationException("The telnet connection was not registered.");
		await connection.OutputFunction("smoke-test-output"u8.ToArray()).AsTask().WaitAsync(ct);
		await client.ReadThroughAsync("smoke-test-output"u8.ToArray(), ct);
		return established.Handle;
	}

	private static async Task WaitUntilGoneAsync(IConnectionServerService connections, long handle, CancellationToken ct)
	{
		while (connections.Get(handle) is not null)
			await Task.Delay(20, ct);
	}

	/// <summary>The connection server's host with the telnet port and <c>/telnet</c> as Program maps it; no broker or portal.</summary>
	private static Task<NativeTelnetTlsTests.TestServer> StartAsync(CancellationToken ct) =>
		NativeTelnetTlsTests.TestServer.StartAsync(0, null, ct, app =>
		{
			app.UseWebSockets();
			SharpMUSH.SocketServer.Program.MapTelnetWebSocket(app);
		});

	/// <summary>A telnet client on one transport: the bytes it reads and writes, whatever carries them.</summary>
	private sealed class Client : IAsyncDisposable
	{
		private readonly TcpClient? _tcp;
		private readonly bool _base64;
		private readonly List<byte> _seen = [];

		private Client(TcpClient? tcp, ClientWebSocket? socket, bool base64)
		{
			_tcp = tcp;
			Socket = socket;
			_base64 = base64;
		}

		public ClientWebSocket? Socket { get; }

		public static async Task<Client> ConnectAsync(NativeTelnetTlsTests.TestServer server, Transport transport, CancellationToken ct)
		{
			if (transport == Transport.Tcp)
			{
				var tcp = new TcpClient();
				await tcp.ConnectAsync(IPAddress.Loopback, server.PlaintextPort, ct);
				return new Client(tcp, null, false);
			}

			var subprotocol = transport switch
			{
				Transport.WebSocketTelnet => MudWebSocketSubprotocols.Telnet,
				Transport.WebSocketTelnetAlias => MudWebSocketSubprotocols.TelnetAlias,
				Transport.WebSocketTelnetBase64 => MudWebSocketSubprotocols.TelnetBase64,
				_ => null
			};
			var socket = new ClientWebSocket();
			if (subprotocol is not null) socket.Options.AddSubProtocol(subprotocol);
			await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{server.HttpPort}/telnet"), ct);
			await Assert.That(socket.SubProtocol).IsEqualTo(subprotocol);
			return new Client(null, socket, transport == Transport.WebSocketTelnetBase64);
		}

		public async Task WriteAsync(byte[] data, CancellationToken ct)
		{
			if (_tcp is not null)
				await _tcp.GetStream().WriteAsync(data, ct);
			else if (_base64)
				await Socket!.SendAsync(Encoding.ASCII.GetBytes(Convert.ToBase64String(data)), WebSocketMessageType.Text, true, ct);
			else
				await Socket!.SendAsync(data, WebSocketMessageType.Binary, true, ct);
		}

		/// <summary>Reads until <paramref name="marker"/> has arrived, keeping what came before it.</summary>
		public async Task ReadThroughAsync(byte[] marker, CancellationToken ct)
		{
			while (_seen.ToArray().AsSpan().IndexOf(marker) < 0)
			{
				if (!await ReadAsync(ct))
					throw new IOException("The connection closed before the expected telnet bytes arrived.");
				if (_seen.Count > 65536) throw new IOException("Expected telnet bytes did not arrive within 64 KiB.");
			}

			_seen.Clear();
		}

		/// <summary>Reads until the server ends the connection: a close frame, or the TCP stream's end or reset.</summary>
		public async Task ReadUntilClosedAsync(CancellationToken ct)
		{
			try
			{
				while (await ReadAsync(ct))
				{
					// Discard whatever arrives before the close.
				}
			}
			catch (IOException) when (_tcp is not null)
			{
				// The telnet port drops the socket at once, as PennMUSH does; a reset is how that can arrive.
			}
		}

		private async Task<bool> ReadAsync(CancellationToken ct)
		{
			var buffer = new byte[4096];
			if (_tcp is not null)
			{
				var length = await _tcp.GetStream().ReadAsync(buffer, ct);
				_seen.AddRange(buffer.AsSpan(0, length).ToArray());
				return length > 0;
			}

			var message = new List<byte>();
			while (true)
			{
				var result = await Socket!.ReceiveAsync(buffer, ct);
				if (result.MessageType == WebSocketMessageType.Close)
				{
					// Answer the close so the server's close handshake completes.
					if (Socket.State == WebSocketState.CloseReceived)
						await Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
					return false;
				}

				await Assert.That(result.MessageType)
					.IsEqualTo(_base64 ? WebSocketMessageType.Text : WebSocketMessageType.Binary);
				message.AddRange(buffer.AsSpan(0, result.Count).ToArray());
				if (result.EndOfMessage) break;
			}

			_seen.AddRange(_base64 ? Convert.FromBase64String(Encoding.ASCII.GetString(message.ToArray())) : message);
			return true;
		}

		public async ValueTask DisposeAsync()
		{
			if (Socket is { State: WebSocketState.Open } open)
			{
				using var closing = new CancellationTokenSource(Timeout);
				await open.CloseAsync(WebSocketCloseStatus.NormalClosure, null, closing.Token);
			}

			Socket?.Dispose();
			_tcp?.Dispose();
		}
	}
}
