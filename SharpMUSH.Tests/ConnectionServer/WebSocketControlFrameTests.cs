using SharpMUSH.SocketServer.ProtocolHandlers;

namespace SharpMUSH.Tests.ConnectionServer;

public class WebSocketControlFrameTests
{
	[Test]
	public async Task ValidNawsFrameParsesAndClamps()
	{
		var ok = WebSocketControlFrame.TryParseNaws("{\"type\":\"naws\",\"cols\":120,\"rows\":40}", out var cols, out var rows);
		await Assert.That(ok).IsTrue();
		await Assert.That(cols).IsEqualTo(120);
		await Assert.That(rows).IsEqualTo(40);
	}

	[Test]
	public async Task OversizeClampsToThousand()
	{
		var ok = WebSocketControlFrame.TryParseNaws("{\"type\":\"naws\",\"cols\":99999,\"rows\":0}", out var cols, out var rows);
		await Assert.That(ok).IsTrue();
		await Assert.That(cols).IsEqualTo(1000);
		await Assert.That(rows).IsEqualTo(1);
	}

	[Test]
	[Arguments("look north")]
	[Arguments("{not json")]
	[Arguments("{\"type\":\"chat\",\"msg\":\"hi\"}")]
	[Arguments("{\"hello\":1}")]
	[Arguments("{\"type\":\"naws\",\"cols\":1.5,\"rows\":40}")]
	public async Task NonNawsReturnsFalse(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseNaws(message, out _, out _)).IsFalse();
	}

	[Test]
	public async Task TerminalTypesFrameParsesInOrder()
	{
		var ok = WebSocketControlFrame.TryParseTerminalTypes(
			"{\"type\":\"ttype\",\"types\":[\"SHARPMUSH-PORTAL\",\"UTF8\",\"SCREEN_READER\"]}", out var types);
		await Assert.That(ok).IsTrue();
		await Assert.That(types).IsEquivalentTo(["SHARPMUSH-PORTAL", "UTF8", "SCREEN_READER"]);
	}

	[Test]
	[Arguments("{\"type\":\"ttype\",\"types\":[]}")]
	[Arguments("{\"type\":\"ttype\",\"types\":[\"ANSI\",1]}")]
	[Arguments("{\"type\":\"ttype\",\"types\":[\"ANSI\",\" \"]}")]
	[Arguments("{\"type\":\"ttype\",\"types\":\"ANSI\"}")]
	[Arguments("{\"type\":\"naws\",\"cols\":80,\"rows\":24}")]
	[Arguments("look")]
	public async Task MalformedTerminalTypesReturnFalse(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseTerminalTypes(message, out _)).IsFalse();
	}

	[Test]
	public async Task TerminalTypesOverTheLimitsReturnFalse()
	{
		var tooMany = "{\"type\":\"ttype\",\"types\":[" + string.Join(',', Enumerable.Repeat("\"ANSI\"", 17)) + "]}";
		var tooLong = "{\"type\":\"ttype\",\"types\":[\"" + new string('A', 65) + "\"]}";
		await Assert.That(WebSocketControlFrame.TryParseTerminalTypes(tooMany, out _)).IsFalse();
		await Assert.That(WebSocketControlFrame.TryParseTerminalTypes(tooLong, out _)).IsFalse();
	}

	[Test]
	public async Task TimeZoneFrameParses()
	{
		var ok = WebSocketControlFrame.TryParseTimeZone("{\"type\":\"environ\",\"vars\":{\"TZ\":\"Europe/Paris\"}}", out var zone);
		await Assert.That(ok).IsTrue();
		await Assert.That(zone).IsEqualTo("Europe/Paris");
	}

	[Test]
	[Arguments("look north")]
	[Arguments("{\"type\":\"environ\",\"vars\":{}}")]
	[Arguments("{\"type\":\"environ\",\"vars\":{\"TZ\":5}}")]
	[Arguments("{\"type\":\"environ\",\"vars\":{\"TZ\":\"\"}}")]
	[Arguments("{\"type\":\"naws\",\"vars\":{\"TZ\":\"UTC\"}}")]
	public async Task NonTimeZoneFrameReturnsFalse(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseTimeZone(message, out _)).IsFalse();
	}

	[Test]
	public async Task FormFrameParsesIdAndAnswers()
	{
		var ok = WebSocketControlFrame.TryParseForm("{\"type\":\"form\",\"id\":\"e13fff11\",\"answers\":[\"Wren & co\",null,\"Line\\ntwo\"]}",
			out var id, out var answers);

		await Assert.That(ok).IsTrue();
		await Assert.That(id).IsEqualTo("e13fff11");
		await Assert.That(answers.SequenceEqual(["Wren & co", null, "Line\ntwo"])).IsTrue();
	}

	[Test]
	[Arguments("PUEBLOFORM ?id=e13fff11&f1=Wren")]
	[Arguments("{\"type\":\"form\",\"answers\":[\"Wren\"]}")]
	[Arguments("{\"type\":\"form\",\"id\":\"\",\"answers\":[]}")]
	[Arguments("{\"type\":\"form\",\"id\":\"e13fff11\"}")]
	[Arguments("{\"type\":\"form\",\"id\":\"e13fff11\",\"answers\":[5]}")]
	[Arguments("{\"type\":\"form\",\"id\":\"e13fff11\",\"answers\":[\"1\",\"2\",\"3\",\"4\",\"5\",\"6\",\"7\",\"8\",\"9\",\"10\",\"11\"]}")]
	[Arguments("{\"type\":\"oob\",\"id\":\"e13fff11\",\"answers\":[]}")]
	public async Task NonFormFrameReturnsFalse(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseForm(message, out _, out _)).IsFalse();
	}

	[Test]
	public async Task OobFrameParsesPackageAndData()
	{
		var ok = WebSocketControlFrame.TryParseOob("{\"type\":\"oob\",\"package\":\"Client.Typing\",\"data\":{\"typing\":true}}",
			out var package, out var data);

		await Assert.That(ok).IsTrue();
		await Assert.That(package).IsEqualTo("Client.Typing");
		await Assert.That(data).IsEqualTo("{\"typing\":true}");
	}

	[Test]
	[Arguments("{\"type\":\"oob\",\"package\":\"Char.Items.Inv\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":\"Char.Items.Inv\",\"data\":null}")]
	public async Task OobFrameWithoutDataHasNone(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseOob(message, out var package, out var data)).IsTrue();
		await Assert.That(package).IsEqualTo("Char.Items.Inv");
		await Assert.That(data).IsEmpty();
	}

	[Test]
	[Arguments("look north")]
	[Arguments("{\"type\":\"oob\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":\"\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":5}")]
	[Arguments("{\"type\":\"oob\",\"package\":\"Client Typing\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":\"Client..Typing\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":\".Client\"}")]
	[Arguments("{\"type\":\"naws\",\"package\":\"Client.Typing\"}")]
	public async Task NonOobFrameReturnsFalse(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseOob(message, out _, out _)).IsFalse();
	}

	[Test]
	public async Task OobPackageNameOverTheLimitReturnsFalse()
	{
		var name = new string('A', WebSocketControlFrame.MaxOobPackageLength + 1);
		await Assert.That(WebSocketControlFrame.TryParseOob($"{{\"type\":\"oob\",\"package\":\"{name}\"}}", out _, out _)).IsFalse();
	}

	[Test]
	[Arguments("{\"type\":\"oob\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":\"bad name\"}")]
	[Arguments("{\"type\":\"environ\",\"vars\":{}}")]
	public async Task AnInvalidOobOrEnvironFrameIsStillReserved(string message)
	{
		await Assert.That(WebSocketControlFrame.IsReservedFrame(message)).IsTrue()
			.Because("a malformed control frame is dropped, never run as a command");
	}

	[Test]
	[Arguments("{\"type\":\"chat\"}")]
	[Arguments("{\"type\":\"somethingNewer\",\"data\":{\"a\":1}}")]
	[Arguments("  {\"cols\":80,\"type\":\"naws2\"}")]
	[Arguments("{\"type\":\"oob\",\"package\":")]
	public async Task A_frame_of_a_type_this_server_does_not_read_is_reserved(string message)
	{
		await Assert.That(WebSocketControlFrame.IsReservedFrame(message)).IsTrue()
			.Because("a newer portal's frame is dropped, never run as a command");
	}

	[Test]
	[Arguments("say {\"type\":\"oob\"}")]
	[Arguments("{\"package\":\"Client.Typing\"}")]
	[Arguments("{\"type\":1}")]
	[Arguments("{\"data\":{\"type\":\"oob\"}}")]
	[Arguments("{look}")]
	public async Task Text_that_is_not_a_typed_frame_is_not_reserved(string message)
	{
		await Assert.That(WebSocketControlFrame.IsReservedFrame(message)).IsFalse();
	}

	[Test]
	[Arguments("{\"type\":\"line\",\"text\":\"say Hello\"}", "say Hello")]
	[Arguments("{\"type\":\"line\",\"text\":\"{\\\"type\\\":\\\"oob\\\"}\"}", "{\"type\":\"oob\"}")]
	[Arguments("{\"type\":\"line\",\"text\":\"\"}", "")]
	public async Task A_line_frame_is_read_as_the_line_it_carries(string message, string expected)
	{
		await Assert.That(WebSocketControlFrame.TryParseLine(message, out var text)).IsTrue();
		await Assert.That(text).IsEqualTo(expected);
	}

	[Test]
	[Arguments("say Hello")]
	[Arguments("{\"type\":\"line\"}")]
	[Arguments("{\"type\":\"line\",\"text\":5}")]
	[Arguments("{\"type\":\"oob\",\"text\":\"x\"}")]
	public async Task Anything_else_is_not_a_line_frame(string message)
	{
		await Assert.That(WebSocketControlFrame.TryParseLine(message, out _)).IsFalse();
	}

	[Test]
	public async Task Every_frame_this_server_reads_is_listed()
	{
		await Assert.That(WebSocketControlFrame.Reads).IsEquivalentTo(["line", "naws", "ttype", "environ", "oob", "ping", "form"]);
	}

	[Test]
	public async Task A_ping_frame_reads_its_id()
	{
		await Assert.That(WebSocketControlFrame.TryParsePing("{\"type\":\"ping\",\"id\":\"a-7_B\"}", out var id)).IsTrue();
		await Assert.That(id).IsEqualTo("a-7_B");
	}

	[Test]
	[Arguments("{\"type\":\"ping\"}")]
	[Arguments("{\"type\":\"ping\",\"id\":7}")]
	[Arguments("{\"type\":\"ping\",\"id\":\"\"}")]
	[Arguments("{\"type\":\"ping\",\"id\":\"has space\"}")]
	[Arguments("{\"type\":\"ping\",\"id\":\"012345678901234567890123456789012\"}")]
	[Arguments("{\"type\":\"line\",\"text\":\"ping\"}")]
	[Arguments("ping")]
	public async Task Anything_else_is_not_a_ping(string frame)
	{
		await Assert.That(WebSocketControlFrame.TryParsePing(frame, out _)).IsFalse();
	}
}
