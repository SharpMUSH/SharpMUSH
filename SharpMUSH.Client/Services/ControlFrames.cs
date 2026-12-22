using System.Text.Encodings.Web;
using System.Text.Json;

namespace SharpMUSH.Client.Services;

/// <summary>The browser's JSON control frames, <c>{"type":"&lt;kind&gt;",...}</c>, and which socket servers read them.</summary>
public static class ControlFrames
{
	// A line's text is written as it is wherever JSON allows (letters in any script, quotes as \"), so its frame is
	// hardly longer than the text.
	private static readonly JsonSerializerOptions Json = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	/// <summary>The longest frame the socket server takes (its <c>WebSocketTransport.MaxMessageBytes</c>, a telnet line's limit).</summary>
	public const int MaxFrameBytes = 5 * 1024 * 1024;

	private sealed record LineFrame(string Type, string Text);

	private sealed record PingFrame(string Type, string Id);

	private sealed record FormFrame(string Type, string Id, IReadOnlyList<string?> Answers);

	/// <summary>
	/// A filled-in <c>form()</c>, <c>{"type":"form","id":"...","answers":["...",null]}</c>: one answer per field in order,
	/// null for one left out. Sent only to a socket server that lists <c>form</c> among what it reads; the game checks
	/// the answers against the form it keeps.
	/// </summary>
	public static string Form(string id, IReadOnlyList<string?> answers) =>
		JsonSerializer.Serialize(new FormFrame("form", id, answers), Json);

	/// <summary>
	/// Asks the socket server whether this socket still carries frames both ways, <c>{"type":"ping","id":"..."}</c>. It
	/// answers with a <c>pong</c> at once. Sent only to a socket server that lists <c>ping</c> among what it reads.
	/// </summary>
	public static string Ping(string id) => JsonSerializer.Serialize(new PingFrame("ping", id), Json);

	/// <summary>
	/// The control frames every released socket server acts on. A socket server that lists what it reads in its
	/// resume token frame is asked for anything else; one that lists nothing gets only these.
	/// </summary>
	public static readonly IReadOnlySet<string> ReadByEveryRelease = new HashSet<string>(StringComparer.Ordinal)
	{
		"naws", "ttype", "environ"
	};

	/// <summary>
	/// A typed line, <c>{"type":"line","text":"..."}</c>, for a socket server that reads <c>line</c>. Its text is never
	/// taken for a control frame, even one that is JSON itself.
	/// </summary>
	public static string Line(string text) => JsonSerializer.Serialize(new LineFrame("line", text), Json);

	/// <summary>
	/// Whether the socket server would take <paramref name="text"/>, sent bare, for a control frame: a JSON object with a
	/// string <c>type</c>, read as far as the type, as its <c>WebSocketControlFrame.IsReservedFrame</c> reads it, so a
	/// cut-off one counts.
	/// </summary>
	public static bool LooksTyped(string text)
	{
		var trimmed = text.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{') return false;
		var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(text));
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

	/// <summary>The <c>type</c> of a control frame, or null when <paramref name="frame"/> is not one.</summary>
	public static string? TypeOf(string frame)
	{
		var trimmed = frame.AsSpan().TrimStart();
		if (trimmed.Length == 0 || trimmed[0] != '{') return null;
		try
		{
			using var doc = JsonDocument.Parse(frame);
			return doc.RootElement.ValueKind == JsonValueKind.Object
				&& doc.RootElement.TryGetProperty("type", out var type)
				&& type.ValueKind == JsonValueKind.String
					? type.GetString()
					: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
