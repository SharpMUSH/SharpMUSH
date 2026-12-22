using System.Text;
using System.Text.Json;

namespace SharpMUSH.SocketServer.ProtocolHandlers;

/// <summary>
/// Discriminates browser-sent JSON control frames from ordinary command text on the WebSocket.
/// A frame that is one JSON object with a string <c>type</c> is a control frame, even an invalid or unknown one,
/// and is never run as a command.
/// </summary>
public static class WebSocketControlFrame
{
	/// <summary>
	/// The control frames this socket server acts on, as the <c>type</c> each carries. The resume token frame
	/// lists them, so a portal sends only these.
	/// </summary>
	public static readonly IReadOnlyList<string> Reads = ["line", "naws", "ttype", "environ", "oob", "ping", "form"];

	private static int Clamp(int v) => v < 1 ? 1 : v > 1000 ? 1000 : v;

	/// <summary>The most terminal types a frame may report, and the longest each may be.</summary>
	public const int MaxTerminalTypes = 16;

	public const int MaxTerminalTypeLength = 64;

	/// <summary>
	/// A browser terminal's terminal types, <c>{"type":"ttype","types":["NAME","ANSI",...]}</c>: what a telnet
	/// client reports with TTYPE and MTTS, already written as names, so the game reads both the same way. A
	/// frame with no names, more than <see cref="MaxTerminalTypes"/>, or one that is not a short string is not one.
	/// </summary>
	public static bool TryParseTerminalTypes(string message, out IReadOnlyList<string> types)
	{
		types = [];

		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "ttype"
				|| !root.TryGetProperty("types", out var typesEl))
				return false;

			return TryReadTerminalTypes(typesEl, out types);
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// Reads a list of terminal types, as a <c>ttype</c> frame or a hello's <c>types</c> carries it: an array of one to
	/// <see cref="MaxTerminalTypes"/> names, each a string of at most <see cref="MaxTerminalTypeLength"/> characters.
	/// </summary>
	public static bool TryReadTerminalTypes(JsonElement typesEl, out IReadOnlyList<string> types)
	{
		types = [];
		if (typesEl.ValueKind != JsonValueKind.Array)
			return false;

		var count = typesEl.GetArrayLength();
		if (count is 0 or > MaxTerminalTypes)
			return false;

		var names = new List<string>(count);
		foreach (var entry in typesEl.EnumerateArray())
		{
			if (entry.ValueKind != JsonValueKind.String
				|| entry.GetString()?.Trim() is not { Length: > 0 and <= MaxTerminalTypeLength } name)
				return false;
			names.Add(name);
		}

		types = names;
		return true;
	}

	/// <summary>
	/// A line the player typed, <c>{"type":"line","text":"say Hello"}</c>: game input, in the envelope every other
	/// browser frame uses, so a line is never mistaken for a control frame or one for a line. A browser that does not
	/// know this server reads it sends the bare text instead.
	/// </summary>
	public static bool TryParseLine(string message, out string text)
	{
		text = string.Empty;
		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "line"
				|| !root.TryGetProperty("text", out var textEl)
				|| textEl.ValueKind != JsonValueKind.String)
				return false;

			text = textEl.GetString() ?? string.Empty;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>The longest id a <c>ping</c> frame may carry.</summary>
	public const int MaxPingIdLength = 32;

	/// <summary>
	/// A browser asking whether its socket still works, <c>{"type":"ping","id":"7"}</c>: answered at once with a
	/// <c>pong</c> carrying the same id, and never passed to the game. A browser cannot see the WebSocket's own pings, so
	/// this is how it finds a socket that died while the page slept (a phone that changed networks, a proxy that
	/// dropped it). The id is one to <see cref="MaxPingIdLength"/> letters, digits, <c>-</c> or <c>_</c>.
	/// </summary>
	public static bool TryParsePing(string message, out string id)
	{
		id = string.Empty;
		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "ping"
				|| !root.TryGetProperty("id", out var idEl)
				|| idEl.ValueKind != JsonValueKind.String
				|| idEl.GetString() is not { Length: > 0 and <= MaxPingIdLength } value
				|| !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
				return false;

			id = value;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>The longest package name an <c>oob</c> frame may carry.</summary>
	public const int MaxOobPackageLength = 128;

	/// <summary>
	/// A browser client's out-of-band package, <c>{"type":"oob","package":"Client.Typing","data":{"typing":true}}</c>: what a
	/// telnet client sends as GMCP, in the envelope the server writes its own packages in. <paramref name="data"/> is
	/// the JSON of <c>data</c> as sent, empty when there is none or it is null. A package name is one to
	/// <see cref="MaxOobPackageLength"/> letters, digits, <c>_</c> and <c>-</c>, in parts joined by dots.
	/// </summary>
	public static bool TryParseOob(string message, out string package, out string data)
	{
		package = string.Empty;
		data = string.Empty;

		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "oob"
				|| !root.TryGetProperty("package", out var packageEl)
				|| packageEl.ValueKind != JsonValueKind.String
				|| packageEl.GetString() is not { } name
				|| !IsPackageName(name))
				return false;

			package = name;
			data = root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind != JsonValueKind.Null
				? dataEl.GetRawText()
				: string.Empty;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// A package this server sends a browser itself, such as the answer to its <c>Core.Ping</c>, in the envelope the
	/// game's own packages reach it in: <c>{"type":"oob","package":…,"data":…}</c>. <paramref name="data"/> is JSON text;
	/// empty is <c>null</c>, and text that is not JSON goes as a string.
	/// </summary>
	public static byte[] OobEnvelope(string package, string data)
	{
		using var buffer = new MemoryStream();
		using (var writer = new Utf8JsonWriter(buffer))
		{
			writer.WriteStartObject();
			writer.WriteString("type", "oob");
			writer.WriteString("package", package);
			writer.WritePropertyName("data");
			if (string.IsNullOrWhiteSpace(data)) writer.WriteNullValue();
			else if (IsJson(data)) writer.WriteRawValue(data);
			else writer.WriteStringValue(data);
			writer.WriteEndObject();
		}

		return buffer.ToArray();
	}

	private static bool IsJson(string text)
	{
		try
		{
			using var _ = JsonDocument.Parse(text);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private static bool IsPackageName(string name)
	{
		if (name.Length is 0 or > MaxOobPackageLength || name[0] == '.' || name[^1] == '.')
			return false;

		for (var i = 0; i < name.Length; i++)
		{
			var c = name[i];
			var ok = char.IsAsciiLetterOrDigit(c) || c is '_' or '-' || (c == '.' && name[i - 1] != '.');
			if (!ok) return false;
		}

		return true;
	}

	/// <summary>
	/// True when the message is a JSON object with a string <c>type</c>: a control frame, even one with an invalid
	/// payload or a type this server does not read (a newer portal's), which is dropped rather than run as a command.
	/// The type is read before the rest, so a truncated control frame is dropped too. A command that only contains
	/// JSON (<c>say {"type":"oob"}</c>) is still game input.
	/// </summary>
	public static bool IsReservedFrame(string message)
	{
		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{') return false;

		var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(message));
		try
		{
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
			while (reader.Read())
			{
				if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName
					&& reader.ValueTextEquals("type") && reader.Read()
					&& reader.TokenType == JsonTokenType.String)
					return true;
			}
		}
		catch (JsonException)
		{
			return false;
		}
		return false;
	}

	/// <summary>The longest form id a <c>form</c> frame may carry, the most answers, and the longest answer.</summary>
	public const int MaxFormIdLength = 64;

	public const int MaxFormAnswers = 10;

	public const int MaxFormAnswerLength = 64 * 1024;

	/// <summary>
	/// A form the portal drew, filled in and sent: <c>{"type":"form","id":"e13fff11","answers":["Wren",null]}</c>, one
	/// answer per field in order, <see langword="null"/> for one left out (an unticked box). The game checks the answers
	/// against the form it keeps; a frame without an id, with more than <see cref="MaxFormAnswers"/> answers, or with one
	/// that is not a string or null is not one.
	/// </summary>
	public static bool TryParseForm(string message, out string id, out IReadOnlyList<string?> answers)
	{
		id = string.Empty;
		answers = [];

		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "form"
				|| !root.TryGetProperty("id", out var idEl)
				|| idEl.ValueKind != JsonValueKind.String
				|| idEl.GetString()?.Trim() is not { Length: > 0 and <= MaxFormIdLength } name
				|| !root.TryGetProperty("answers", out var answersEl)
				|| answersEl.ValueKind != JsonValueKind.Array
				|| answersEl.GetArrayLength() > MaxFormAnswers)
				return false;

			var read = new List<string?>(answersEl.GetArrayLength());
			foreach (var answer in answersEl.EnumerateArray())
			{
				switch (answer.ValueKind)
				{
					case JsonValueKind.Null:
						read.Add(null);
						break;
					case JsonValueKind.String when answer.GetString() is { Length: <= MaxFormAnswerLength } text:
						read.Add(text);
						break;
					default:
						return false;
				}
			}

			id = name;
			answers = read;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>The longest time zone name a frame may report.</summary>
	public const int MaxTimeZoneLength = 64;

	/// <summary>
	/// A browser terminal's environment, <c>{"type":"environ","vars":{"TZ":"Europe/Paris"}}</c>: what a telnet client
	/// sends with NEW-ENVIRON. Only <c>TZ</c>, the browser's time zone, is read; a frame without one is not one.
	/// </summary>
	public static bool TryParseTimeZone(string message, out string zone)
	{
		zone = string.Empty;

		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "environ"
				|| !root.TryGetProperty("vars", out var varsEl)
				|| varsEl.ValueKind != JsonValueKind.Object
				|| !varsEl.TryGetProperty("TZ", out var zoneEl)
				|| zoneEl.ValueKind != JsonValueKind.String
				|| zoneEl.GetString()?.Trim() is not { Length: > 0 and <= MaxTimeZoneLength } name)
				return false;

			zone = name;
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static bool TryParseNaws(string message, out int cols, out int rows)
	{
		cols = 0;
		rows = 0;

		var trimmed = message.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{')
			return false;

		try
		{
			using var doc = JsonDocument.Parse(message);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var typeEl)
				|| typeEl.ValueKind != JsonValueKind.String
				|| typeEl.GetString() != "naws"
				|| !root.TryGetProperty("cols", out var colsEl) || colsEl.ValueKind != JsonValueKind.Number
				|| !root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Number)
				return false;

			if (!colsEl.TryGetInt32(out var rawCols) || !rowsEl.TryGetInt32(out var rawRows))
				return false;

			cols = Clamp(rawCols);
			rows = Clamp(rawRows);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}
}
