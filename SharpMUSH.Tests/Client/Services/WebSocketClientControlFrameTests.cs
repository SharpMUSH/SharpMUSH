using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// The portal sends a control frame only to a socket server that reads its type, and a typed line as a <c>line</c>
/// frame to one that reads those: a socket server older than the portal runs anything else as a command.
/// </summary>
public class WebSocketClientControlFrameTests
{
	private const string Typing = "{\"type\":\"oob\",\"package\":\"Client.Typing\",\"data\":{\"is\":true,\"since\":1}}";
	private const string Naws = "{\"type\":\"naws\",\"cols\":80,\"rows\":24}";

	private static string Token(string token, params string[]? reads) => reads is null
		? JsonSerializer.Serialize(new { type = "resumeToken", token })
		: JsonSerializer.Serialize(new { type = "resumeToken", token, reads });

	private static async Task<(WebSocketClientService Client, ScriptedTerminalServer Server)> ConnectAsync(string token)
	{
		var server = await ScriptedTerminalServer.StartAsync(_ => [token]);
		var client = new WebSocketClientService(NullLogger<WebSocketClientService>.Instance, new TerminalResumeStore(new FakeResumeJs()));
		await client.ConnectAsync(server.Uri);
		await server.FirstFrameAsync();
		return (client, server);
	}

	[Test]
	public async Task A_socket_server_that_lists_oob_is_sent_the_typing_frame_and_lines_as_line_frames()
	{
		var (client, server) = await ConnectAsync(Token("t", "line", "naws", "ttype", "environ", "oob"));
		await using var _ = server;
		await Eventually.TrueAsync(() => client.ReadsControl("oob"));

		await Assert.That(await client.SendControlAsync(Typing)).IsTrue();
		await client.SendAsync("{\"type\":\"oob\"} is what I typed");

		await Assert.That(await Eventually.TrueAsync(() => server.LaterFrames.Count == 2)).IsTrue();
		var frames = server.LaterFrames.ToArray();
		await Assert.That(frames[0]).IsEqualTo(Typing);
		using var line = JsonDocument.Parse(frames[1]);
		await Assert.That(line.RootElement.GetProperty("type").GetString()).IsEqualTo("line");
		await Assert.That(line.RootElement.GetProperty("text").GetString()).IsEqualTo("{\"type\":\"oob\"} is what I typed");
		await client.DisposeAsync();
	}

	[Test]
	public async Task A_socket_server_that_lists_nothing_gets_only_the_frames_every_release_reads()
	{
		var (client, server) = await ConnectAsync(Token("t", null));
		await using var _ = server;
		await Eventually.TrueAsync(() => client.IsConnected);

		await client.SendControlAsync(Typing);
		await client.SendControlAsync(Naws);
		await client.SendAsync("look");

		await Assert.That(await Eventually.TrueAsync(() => server.LaterFrames.Count == 2)).IsTrue();
		await Task.Delay(100);
		await Assert.That(server.LaterFrames.ToArray()).IsEquivalentTo([Naws, "look"])
			.Because("an older socket server would say the typing frame aloud, and reads a line only as bare text");
		await client.DisposeAsync();
	}

	[Test]
	public async Task A_socket_server_that_lists_types_is_not_sent_one_it_leaves_out()
	{
		var (client, server) = await ConnectAsync(Token("t", "line", "naws"));
		await using var _ = server;
		await Eventually.TrueAsync(() => client.ReadsControl("line"));

		await client.SendControlAsync(Typing);
		await client.SendControlAsync(Naws);

		await Assert.That(await Eventually.TrueAsync(() => server.LaterFrames.Count == 1)).IsTrue();
		await Task.Delay(100);
		await Assert.That(server.LaterFrames.ToArray()).IsEquivalentTo([Naws]);
		await client.DisposeAsync();
	}

	[Test]
	public async Task What_depends_on_the_socket_servers_answer_waits_for_it_and_keeps_its_order()
	{
		using var answer = new ManualResetEventSlim();
		var server = await ScriptedTerminalServer.StartAsync(_ =>
		{
			answer.Wait(TimeSpan.FromSeconds(5));
			return [Token("t", "line", "naws", "ttype", "environ", "oob")];
		});
		await using var _ = server;
		var client = new WebSocketClientService(NullLogger<WebSocketClientService>.Instance, new TerminalResumeStore(new FakeResumeJs()));
		await client.ConnectAsync(server.Uri);
		await server.FirstFrameAsync();

		await client.SendControlAsync(Naws);
		await client.SendControlAsync(Typing);
		await client.SendAsync("look");
		await client.SendAsync("{\"type\":\"oob\"}");
		answer.Set();

		// Sent before the answer, the typing frame would have been dropped and the lines sent bare.
		await Assert.That(await Eventually.TrueAsync(() => server.LaterFrames.Count == 4)).IsTrue();
		var frames = server.LaterFrames.ToArray();
		await Assert.That(frames[0]).IsEqualTo(Naws);
		await Assert.That(frames[1]).IsEqualTo(Typing);
		await Assert.That(frames[2]).IsEqualTo(ControlFrames.Line("look"));
		await Assert.That(frames[3]).IsEqualTo(ControlFrames.Line("{\"type\":\"oob\"}"));
		await client.DisposeAsync();
	}

	[Test]
	public async Task Text_that_is_not_a_control_frame_is_never_sent_as_one()
	{
		var (client, server) = await ConnectAsync(Token("t", "line", "oob"));
		await using var _ = server;
		await Eventually.TrueAsync(() => client.ReadsControl("oob"));

		await Assert.That(await client.SendControlAsync("say hello")).IsFalse();
		await Assert.That(await client.SendControlAsync("{\"package\":\"x\"}")).IsFalse();
		await Task.Delay(100);

		await Assert.That(server.LaterFrames).IsEmpty();
		await client.DisposeAsync();
	}
}
