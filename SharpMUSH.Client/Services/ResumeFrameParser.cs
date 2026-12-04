using System.Text.Json;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Client-side codec for the terminal control frames, the inverse of the server's <c>SeqEnvelope</c>.
/// Every frame shares one flat discriminated envelope <c>{"type":"&lt;kind&gt;",...}</c>. Builds the
/// outbound first frame (<c>{"type":"hello"}</c> / <c>{"type":"resume","token","lastSeq"}</c>) and
/// recognises the inbound <c>{"type":"reattached"}</c>, <c>{"type":"bye"}</c>,
/// <c>{"type":"resumeToken","token"}</c>, and <c>{"type":"seq","seq","data"}</c> frames (<see cref="Read"/>). Pure and
/// side-effect-free for easy testing.
/// </summary>
public static class ResumeFrameParser
{
	private static readonly JsonSerializerOptions Json = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	/// <summary>
	/// The fresh-connect first frame: <c>{"type":"hello","class":"&lt;presenceClass&gt;"}</c>. The presence
	/// class ("play" for a real interactive session, "portal" for a background query connection) rides on
	/// the first frame so the server knows it at registration time; it survives reconnects because a
	/// resume-to-dead re-registers fresh off its own first frame.
	/// </summary>
	/// <param name="signIn">The client logs in with a token or as a guest the moment the socket opens, so the
	/// server leaves out the connect screen it would otherwise draw for the login prompt.</param>
	/// <param name="types">The terminal types (<c>"types"</c>), so the connection is named before its first line runs,
	/// as the <c>ttype</c> frame names it later.</param>
	public static string Hello(string presenceClass = "play", bool signIn = false, IReadOnlyList<string>? types = null)
		=> JsonSerializer.Serialize(new HelloFrame("hello", presenceClass, signIn ? true : null, types), Json);

	/// <summary>
	/// The reconnect first frame: <c>{"type":"resume","token":"...","lastSeq":n,"class":"...","recall":true}</c>.
	/// <c>recall</c> says this client reads a recall (<see cref="RecallStartFrame"/>), which a server sends only then.
	/// </summary>
	public static string Resume(string token, long lastSeq, string presenceClass = "play", bool signIn = false,
		IReadOnlyList<string>? types = null)
		=> JsonSerializer.Serialize(new ResumeFrame("resume", token, lastSeq, presenceClass, signIn ? true : null, types, true), Json);

	/// <summary>True if the frame is the <c>{"type":"reattached"}</c> rebind acknowledgement.</summary>
	public static bool IsReattached(string frame) => Read(frame) is ReattachedFrame;

	/// <summary>
	/// True if the frame is the <c>{"type":"bye"}</c> engine-initiated-logout notice — the server sent it
	/// just before closing an intentional disconnect (QUIT / ban / @boot), so the client must not
	/// auto-reconnect. Absent on a raw socket drop, which stays resumable.
	/// </summary>
	public static bool IsBye(string frame) => Read(frame) is ByeFrame;

	/// <summary>True if the frame is a <c>{"type":"resumeToken","token":"...","reads":[...]}</c> control frame.</summary>
	public static bool TryReadResumeToken(string frame, out string? token)
	{
		token = Read(frame) is ResumeTokenFrame resume ? resume.Token : null;
		return token is not null;
	}

	/// <summary>True if the frame is a <c>{"type":"seq","seq":n,"data":...}</c> envelope; yields seq + inner payload.</summary>
	public static bool TryReadSeq(string frame, out long seq, out string? data)
	{
		var read = Read(frame);
		(seq, data) = read is SequencedFrame sequenced ? (sequenced.Seq, sequenced.Data) : (0, null);
		return read is SequencedFrame;
	}

	/// <summary>
	/// Reads what a frame from the server is, in one parse: a frame of output can be large, and every
	/// control frame is checked for before it is shown. The payload of a sequence envelope is the frame it
	/// carries, as text: a JSON object (markup, OOB) as written, or the plain text of a banner.
	/// </summary>
	public static ServerFrame Read(string frame)
	{
		if (!LooksLikeJson(frame)) return new OtherFrame();
		try
		{
			using var doc = JsonDocument.Parse(frame);
			var root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out var type)
				|| type.ValueKind != JsonValueKind.String)
				return new OtherFrame();
			return type.GetString() switch
			{
				"bye" => new ByeFrame(),
				"reattached" => new ReattachedFrame(),
				"pong" when root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
					=> new PongFrame(id.GetString()!),
				"resumeToken" when root.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String
					=> new ResumeTokenFrame(token.GetString()!, Reads(root)),
				"recallStart" when root.TryGetProperty("endedAt", out var endedAt) && endedAt.ValueKind == JsonValueKind.Number
					&& endedAt.TryGetInt64(out var ended)
					=> new RecallStartFrame(DateTimeOffset.FromUnixTimeMilliseconds(ended),
						!root.TryGetProperty("complete", out var complete) || complete.ValueKind != JsonValueKind.False),
				"linesLost" => new LinesLostFrame(),
				"recallEnd" => new RecallEndFrame(
					!root.TryGetProperty("complete", out var allSent) || allSent.ValueKind != JsonValueKind.False),
				"seq" when root.TryGetProperty("seq", out var seq) && seq.ValueKind == JsonValueKind.Number
					&& seq.TryGetInt64(out var sequence)
					&& root.TryGetProperty("data", out var data) && Payload(data) is { } payload
					=> new SequencedFrame(sequence, payload),
				_ => new OtherFrame()
			};
		}
		catch (JsonException)
		{
			return new OtherFrame();
		}
	}

	/// <summary>The control frame types a resume token frame lists under <c>reads</c>; null when it lists none.</summary>
	private static IReadOnlySet<string>? Reads(JsonElement root) =>
		root.TryGetProperty("reads", out var reads) && reads.ValueKind == JsonValueKind.Array
			&& reads.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!)
				.ToHashSet(StringComparer.Ordinal) is { Count: > 0 } listed
			? listed
			: null;

	private static string? Payload(JsonElement data) => data.ValueKind switch
	{
		JsonValueKind.String => data.GetString(),
		JsonValueKind.Object => data.GetRawText(),
		_ => null
	};

	private static bool LooksLikeJson(string frame) => frame.Length > 0 && frame[0] == '{';

	private sealed record HelloFrame(string Type, string Class,
		[property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SignIn,
		[property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Types);

	private sealed record ResumeFrame(string Type, string Token, long LastSeq, string Class,
		[property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SignIn,
		[property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Types,
		bool Recall);
}

/// <summary>A frame from the server, as <see cref="ResumeFrameParser.Read"/> found it.</summary>
public union ServerFrame(ByeFrame, ReattachedFrame, ResumeTokenFrame, SequencedFrame, PongFrame, RecallStartFrame,
	RecallEndFrame, LinesLostFrame, OtherFrame);

/// <summary><c>{"type":"bye"}</c>: the server ended the session; do not reconnect.</summary>
public readonly record struct ByeFrame;

/// <summary><c>{"type":"reattached"}</c>: the resume was accepted.</summary>
public readonly record struct ReattachedFrame;

/// <summary>
/// <c>{"type":"resumeToken","token":"...","reads":["naws",...]}</c>: the token a reconnect resumes with, and the control
/// frames the socket server acts on (null from a socket server that lists none).
/// </summary>
public readonly record struct ResumeTokenFrame(string Token, IReadOnlySet<string>? Reads = null);

/// <summary><c>{"type":"seq","seq":n,"data":...}</c>: a frame of output and its place in the session.</summary>
public readonly record struct SequencedFrame(long Seq, string Data);

/// <summary><c>{"type":"pong","id":"..."}</c>: the answer to a <c>ping</c> this socket sent. Never shown.</summary>
public readonly record struct PongFrame(string Id);

/// <summary>
/// <c>{"type":"recallStart","endedAt":ms,"complete":bool}</c>: the server could not resume the session, which ended at
/// <paramref name="EndedAt"/> when its hold ran out, and sends the frames it missed (as <c>seq</c> frames of that ended
/// session) before the fresh one begins. <paramref name="Complete"/> is false when some of them were no longer kept.
/// </summary>
public readonly record struct RecallStartFrame(DateTimeOffset EndedAt, bool Complete);

/// <summary>
/// <c>{"type":"recallEnd","complete":bool}</c>: the recall is over; the fresh session follows. <paramref name="Complete"/>
/// is false when some of the frames its start counted were gone before they could be sent.
/// </summary>
public readonly record struct RecallEndFrame(bool Complete);

/// <summary>
/// <c>{"type":"linesLost"}</c>: some of the frames a resumed session missed are no longer kept, so the frames before and
/// after it do not join up.
/// </summary>
public readonly record struct LinesLostFrame;

/// <summary>Anything else: a frame that is not one of the above, shown as it is.</summary>
public readonly record struct OtherFrame;
