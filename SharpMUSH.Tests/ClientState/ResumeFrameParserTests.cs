using System.Text;
using SharpMUSH.Client.Services;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.SocketServer.Services;

namespace SharpMUSH.Tests.ClientState;

public class ResumeFrameParserTests
{
	// --- Cross-contract: the client builders and the server codec must agree on the wire format. ---

	[Test]
	public async Task Client_resume_frame_is_parsed_by_the_server()
	{
		var frame = ResumeFrameParser.Resume("TOK123", lastSeq: 7);
		var ok = SeqEnvelope.TryReadResume(frame, out var token, out var lastSeq);
		await Assert.That(ok).IsTrue();
		await Assert.That(token).IsEqualTo("TOK123");
		await Assert.That(lastSeq).IsEqualTo(7L);
	}

	[Test]
	public async Task Client_resume_frame_asks_the_server_for_a_recall()
	{
		await Assert.That(SeqEnvelope.ReadsRecall(ResumeFrameParser.Resume("TOK123", lastSeq: 7))).IsTrue();
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Server_recall_frames_are_parsed_by_the_client(bool complete)
	{
		var endedAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
		var start = Encoding.UTF8.GetString(SeqEnvelope.RecallStart(endedAt, complete));
		await Assert.That(ResumeFrameParser.Read(start) is RecallStartFrame read
			&& read.EndedAt == endedAt && read.Complete == complete).IsTrue();
		await Assert.That(ResumeFrameParser.Read(Encoding.UTF8.GetString(SeqEnvelope.RecallEnd())) is RecallEndFrame { Complete: true })
			.IsTrue();
		await Assert.That(ResumeFrameParser.Read(Encoding.UTF8.GetString(SeqEnvelope.RecallEnd(false))) is RecallEndFrame { Complete: false })
			.IsTrue();
		// A connection server that writes no flag ended a recall it sent whole.
		await Assert.That(ResumeFrameParser.Read("{\"type\":\"recallEnd\"}") is RecallEndFrame { Complete: true }).IsTrue();
	}

	[Test]
	public async Task Server_resumeToken_frame_is_parsed_by_the_client()
	{
		var frame = Encoding.UTF8.GetString(SeqEnvelope.ResumeToken("TOK123"));
		var ok = ResumeFrameParser.TryReadResumeToken(frame, out var token);
		await Assert.That(ok).IsTrue();
		await Assert.That(token).IsEqualTo("TOK123");
	}

	[Test]
	public async Task Server_resumeToken_frame_tells_the_client_every_frame_type_it_reads()
	{
		var frame = Encoding.UTF8.GetString(SeqEnvelope.ResumeToken("TOK123"));
		await Assert.That(ResumeFrameParser.Read(frame) is ResumeTokenFrame { Reads: { } reads }
			&& reads.SetEquals(WebSocketControlFrame.Reads)).IsTrue()
			.Because($"got {frame}");
	}

	[Test]
	public async Task A_resumeToken_frame_without_reads_lists_none()
	{
		await Assert.That(ResumeFrameParser.Read("{\"type\":\"resumeToken\",\"token\":\"A\"}") is ResumeTokenFrame { Reads: null })
			.IsTrue();
	}

	[Test]
	public async Task A_resumeToken_frame_with_an_empty_reads_list_lists_none()
	{
		await Assert.That(ResumeFrameParser.Read("{\"type\":\"resumeToken\",\"token\":\"A\",\"reads\":[]}") is ResumeTokenFrame { Reads: null })
			.IsTrue()
			.Because("a socket server that names nothing it reads is treated as one that reads what every release reads");
	}

	// --- Control frames: the portal and the socket server agree on what one is. ---

	[Test]
	[Arguments("{\"type\":\"oob\",\"package\":\"Client.Typing\"}")]
	[Arguments("  {\"type\":\"chat\"}")]
	[Arguments("{\"type\":\"chat\",\"text\":\"cut off")]
	[Arguments("{\"type\":\"\"}")]
	public async Task Text_the_socket_server_takes_for_a_control_frame_looks_typed(string text)
	{
		await Assert.That(ControlFrames.LooksTyped(text)).IsTrue();
		await Assert.That(WebSocketControlFrame.IsReservedFrame(text)).IsTrue();
	}

	[Test]
	[Arguments("look")]
	[Arguments("{look}")]
	[Arguments("{\"package\":\"x\"}")]
	[Arguments("{\"type\":3}")]
	[Arguments("{\"data\":{\"type\":\"oob\"}}")]
	[Arguments("\"type\":\"oob\"")]
	public async Task Text_the_socket_server_takes_for_input_does_not_look_typed(string text)
	{
		await Assert.That(ControlFrames.LooksTyped(text)).IsFalse();
		await Assert.That(WebSocketControlFrame.IsReservedFrame(text)).IsFalse();
	}

	[Test]
	public async Task A_control_frame_with_leading_whitespace_keeps_its_type()
	{
		await Assert.That(ControlFrames.TypeOf(" \n{\"type\":\"naws\",\"cols\":80,\"rows\":24}")).IsEqualTo("naws");
	}

	[Test]
	public async Task The_portal_and_the_socket_server_share_one_frame_size_limit()
	{
		var portal = ControlFrames.MaxFrameBytes;
		await Assert.That(portal).IsEqualTo(WebSocketTransport.MaxMessageBytes);
	}

	[Test]
	public async Task Server_reattached_frame_is_recognised_by_the_client()
	{
		var frame = Encoding.UTF8.GetString(SeqEnvelope.Reattached());
		await Assert.That(ResumeFrameParser.IsReattached(frame)).IsTrue();
	}

	[Test]
	public async Task Server_bye_frame_is_recognised_by_the_client()
	{
		var frame = Encoding.UTF8.GetString(SeqEnvelope.Bye());
		await Assert.That(ResumeFrameParser.IsBye(frame)).IsTrue();
	}

	[Test]
	public async Task Client_hello_frame_is_wellformed_json()
	{
		var frame = ResumeFrameParser.Hello();
		await Assert.That(frame).IsEqualTo("{\"type\":\"hello\",\"class\":\"play\"}");
	}

	// --- Presence class: it must survive the client→server hop on both first frames, defaulting to "play". ---

	[Test]
	public async Task Client_hello_presence_class_is_read_by_the_server()
	{
		var portal = ResumeFrameParser.Hello("portal");
		await Assert.That(SeqEnvelope.TryReadHello(portal, out var portalClass)).IsTrue();
		await Assert.That(portalClass).IsEqualTo("portal");

		var play = ResumeFrameParser.Hello();
		await Assert.That(SeqEnvelope.TryReadHello(play, out var playClass)).IsTrue();
		await Assert.That(playClass).IsEqualTo("play");
	}

	[Test]
	public async Task Client_resume_presence_class_is_read_by_the_server()
	{
		var portal = ResumeFrameParser.Resume("TOK", lastSeq: 3, presenceClass: "portal");
		var okPortal = SeqEnvelope.TryReadResume(portal, out _, out _, out var portalClass);
		await Assert.That(okPortal).IsTrue();
		await Assert.That(portalClass).IsEqualTo("portal");

		var play = ResumeFrameParser.Resume("TOK", lastSeq: 3);
		var okPlay = SeqEnvelope.TryReadResume(play, out _, out _, out var playClass);
		await Assert.That(okPlay).IsTrue();
		await Assert.That(playClass).IsEqualTo("play");
	}

	// --- Sign-in: a client that logs in as the socket opens says so, so the server leaves out the connect screen. ---

	[Test]
	public async Task Client_sign_in_is_read_by_the_server()
	{
		await Assert.That(SeqEnvelope.ReadsSignIn(ResumeFrameParser.Hello(signIn: true))).IsTrue();
		await Assert.That(SeqEnvelope.ReadsSignIn(ResumeFrameParser.Resume("TOK", lastSeq: 3, signIn: true))).IsTrue();
		await Assert.That(SeqEnvelope.ReadsSignIn(ResumeFrameParser.Hello())).IsFalse();
		await Assert.That(SeqEnvelope.ReadsSignIn(ResumeFrameParser.Resume("TOK", lastSeq: 3))).IsFalse();
		await Assert.That(SeqEnvelope.ReadsSignIn("say \"hello\"")).IsFalse();
	}

	// --- Terminal types: the first frame names the terminal, so its login reads terminfo() as the portal (#2896). ---

	[Test]
	public async Task Client_terminal_types_are_read_by_the_server()
	{
		string[] types = ["SHARPMUSH-PORTAL", "ANSI", "256 COLORS"];

		var hello = ResumeFrameParser.Hello(signIn: true, types: types);
		await Assert.That(SeqEnvelope.IsHello(hello)).IsTrue();
		await Assert.That(SeqEnvelope.ReadTerminalTypes(hello)).IsEquivalentTo(types);
		await Assert.That(SeqEnvelope.ReadTerminalTypes(ResumeFrameParser.Resume("TOK", lastSeq: 3, types: types)))
			.IsEquivalentTo(types);
		await Assert.That(SeqEnvelope.ReadTerminalTypes(ResumeFrameParser.Hello())).IsNull();
	}

	/// <summary>A list that is not one is left out; the hello itself still counts.</summary>
	[Test]
	[Arguments("{\"type\":\"hello\",\"types\":[]}")]
	[Arguments("{\"type\":\"hello\",\"types\":[1]}")]
	[Arguments("{\"type\":\"hello\",\"types\":\"SHARPMUSH-PORTAL\"}")]
	[Arguments("{\"type\":\"hello\",\"types\":[\"\"]}")]
	public async Task Hello_with_unreadable_terminal_types_is_still_a_hello(string frame)
	{
		await Assert.That(SeqEnvelope.IsHello(frame)).IsTrue();
		await Assert.That(SeqEnvelope.ReadTerminalTypes(frame)).IsNull();
	}

	[Test]
	public async Task Hello_frame_without_a_class_field_defaults_to_play()
	{
		await Assert.That(SeqEnvelope.TryReadHello("{\"type\":\"hello\"}", out var helloClass)).IsTrue();
		await Assert.That(helloClass).IsEqualTo("play");
	}

	[Test]
	public async Task Resume_frame_without_a_class_field_defaults_to_play()
	{
		var ok = SeqEnvelope.TryReadResume("{\"type\":\"resume\",\"token\":\"tok\",\"lastSeq\":2}", out _, out _, out var resumeClass);
		await Assert.That(ok).IsTrue();
		await Assert.That(resumeClass).IsEqualTo("play");
	}


	[Test]
	public async Task Reads_resume_token_control_frame()
	{
		var ok = ResumeFrameParser.TryReadResumeToken("{\"type\":\"resumeToken\",\"token\":\"ABC123\"}", out var token);
		await Assert.That(ok).IsTrue();
		await Assert.That(token).IsEqualTo("ABC123");
	}

	[Test]
	public async Task Reads_seq_envelope_and_yields_inner_payload()
	{
		var ok = ResumeFrameParser.TryReadSeq("{\"type\":\"seq\",\"seq\":42,\"data\":\"look here\"}", out var seq, out var data);
		await Assert.That(ok).IsTrue();
		await Assert.That(seq).IsEqualTo(42L);
		await Assert.That(data).IsEqualTo("look here");
	}

	[Test]
	public async Task A_seq_that_is_not_a_whole_number_is_not_a_sequenced_frame()
	{
		await Assert.That(ResumeFrameParser.TryReadSeq("{\"type\":\"seq\",\"seq\":1.5,\"data\":\"x\"}", out _, out _)).IsFalse();
		await Assert.That(ResumeFrameParser.TryReadSeq("{\"type\":\"seq\",\"seq\":1e40,\"data\":\"x\"}", out _, out _)).IsFalse();
	}

	[Test]
	public async Task Server_seq_envelope_carries_a_json_frame_in_place_and_text_as_a_string()
	{
		const string markup = """{"type":"markup","data":{"t":"═ jobs ═"}}""";
		var wrappedFrame = Encoding.UTF8.GetString(SeqEnvelope.Wrap(3, Encoding.UTF8.GetBytes(markup)));
		var wrappedText = Encoding.UTF8.GetString(SeqEnvelope.Wrap(4, "{not json"));

		await Assert.That(wrappedFrame).IsEqualTo("""{"type":"seq","seq":3,"data":""" + markup + "}");
		await Assert.That(ResumeFrameParser.TryReadSeq(wrappedFrame, out var seq, out var data)).IsTrue();
		await Assert.That(seq).IsEqualTo(3L);
		await Assert.That(TerminalFrameRenderer.Parse(data!).Plain).IsEqualTo("═ jobs ═");

		await Assert.That(ResumeFrameParser.TryReadSeq(wrappedText, out var textSeq, out var text)).IsTrue();
		await Assert.That(textSeq).IsEqualTo(4L);
		await Assert.That(text).IsEqualTo("{not json");
		await Assert.That(SeqEnvelope.ReadSeq(Encoding.UTF8.GetBytes(wrappedFrame))).IsEqualTo(3L);
	}

	[Test]
	public async Task Passes_through_a_normal_oob_frame_as_neither()
	{
		const string oob = "{\"type\":\"html\",\"content\":\"<b>hi</b>\"}";
		await Assert.That(ResumeFrameParser.TryReadResumeToken(oob, out _)).IsFalse();
		await Assert.That(ResumeFrameParser.TryReadSeq(oob, out _, out _)).IsFalse();
	}

	[Test]
	public async Task Ignores_non_json_text()
	{
		await Assert.That(ResumeFrameParser.TryReadSeq("look north", out _, out _)).IsFalse();
		await Assert.That(ResumeFrameParser.TryReadResumeToken("plain text", out _)).IsFalse();
	}

	[Test]
	public async Task Recognises_reattached_ack_only_when_true()
	{
		await Assert.That(ResumeFrameParser.IsReattached("{\"type\":\"reattached\"}")).IsTrue();
		await Assert.That(ResumeFrameParser.IsReattached("{\"type\":\"bye\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsReattached("{\"type\":\"seq\",\"seq\":1,\"data\":\"x\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsReattached("{\"type\":\"markup\",\"data\":\"x\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsReattached("look")).IsFalse();
	}

	[Test]
	public async Task Recognises_bye_only_when_true_and_never_confuses_other_frames()
	{
		await Assert.That(ResumeFrameParser.IsBye("{\"type\":\"bye\"}")).IsTrue();
		await Assert.That(ResumeFrameParser.IsBye("{\"type\":\"reattached\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsBye("{\"type\":\"seq\",\"seq\":1,\"data\":\"x\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsBye("{\"type\":\"markup\",\"data\":\"x\"}")).IsFalse();
		await Assert.That(ResumeFrameParser.IsBye("say goodbye")).IsFalse();
	}

	[Test]
	public async Task A_pong_is_read_as_one_and_a_ping_is_written_for_the_socket_server()
	{
		await Assert.That(ResumeFrameParser.Read("{\"type\":\"pong\",\"id\":\"3\"}") is PongFrame { Id: "3" }).IsTrue();
		await Assert.That(ControlFrames.Ping("3")).IsEqualTo("{\"type\":\"ping\",\"id\":\"3\"}");
		await Assert.That(ControlFrames.TypeOf(ControlFrames.Ping("3"))).IsEqualTo("ping");
		await Assert.That(WebSocketControlFrame.TryParsePing(ControlFrames.Ping("3"), out var id) && id == "3").IsTrue();
		await Assert.That(ResumeFrameParser.Read(Encoding.UTF8.GetString(SeqEnvelope.Pong("3"))) is PongFrame { Id: "3" }).IsTrue();
	}
}
