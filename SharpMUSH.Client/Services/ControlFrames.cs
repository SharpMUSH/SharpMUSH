using System.Text.Json;

namespace SharpMUSH.Client.Services;

/// <summary>The browser's JSON control frames, <c>{"type":"&lt;kind&gt;",...}</c>, and which socket servers read them.</summary>
public static class ControlFrames
{
	private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

	private sealed record LineFrame(string Type, string Text);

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

	/// <summary>The <c>type</c> of a control frame, or null when <paramref name="frame"/> is not one.</summary>
	public static string? TypeOf(string frame)
	{
		if (frame.Length == 0 || frame[0] != '{') return null;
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
