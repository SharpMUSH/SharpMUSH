using System.Globalization;

namespace SharpMUSH.Client.Services.Typing;

/// <summary>
/// Decides when an input box tells the game its player is typing, as the GMCP package <c>Client.Typing</c>
/// (the server's typing package passes it on to the room). <c>{"is":true,"since":…}</c> when the box first holds
/// something, and again on a keystroke once <see cref="Repeat"/> has passed since the last one, so the others keep
/// showing the player while they type; <c>{"is":false}</c> when the line is sent, the box is emptied, or no key has
/// come for <see cref="Idle"/>. <c>since</c> is when typing started, in milliseconds since 1970 UTC.
/// </summary>
/// <remarks>
/// Each method takes the time and returns the control frame to send, or null for none, so the caller owns the
/// clock and the timer: it calls <see cref="Tick"/> at <see cref="IdleAt"/>.
/// </remarks>
public sealed class TypingReporter
{
	/// <summary>How long after the last message a keystroke repeats it.</summary>
	public static readonly TimeSpan Repeat = TimeSpan.FromSeconds(10);

	/// <summary>How long without a keystroke before the player counts as stopped.</summary>
	public static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);

	/// <summary>The package a client sends.</summary>
	public const string Package = "Client.Typing";

	private DateTimeOffset _since;
	private DateTimeOffset _lastKey;
	private DateTimeOffset _lastSent;

	/// <summary>Whether the game was last told the player is typing.</summary>
	public bool Typing { get; private set; }

	/// <summary>When <see cref="Tick"/> stops the player for want of a keystroke; null while not typing.</summary>
	public DateTimeOffset? IdleAt => Typing ? _lastKey + Idle : null;

	/// <summary>The box now holds <paramref name="text"/>, typed at <paramref name="now"/>.</summary>
	public string? Changed(string text, DateTimeOffset now)
	{
		if (string.IsNullOrWhiteSpace(text)) return Stop();

		_lastKey = now;
		if (!Typing)
		{
			Typing = true;
			_since = now;
			_lastSent = now;
			return Started();
		}

		if (now - _lastSent < Repeat) return null;
		_lastSent = now;
		return Started();
	}

	/// <summary>The line was sent, or the box let go of: the player stopped.</summary>
	public string? Stop()
	{
		if (!Typing) return null;
		Typing = false;
		return Frame("{\"is\":false}");
	}

	/// <summary>The time is <paramref name="now"/>: stops the player once no key has come for <see cref="Idle"/>.</summary>
	public string? Tick(DateTimeOffset now) => Typing && now >= _lastKey + Idle ? Stop() : null;

	/// <summary>The connection closed: the server already told the room, so nothing is sent.</summary>
	public void Reset() => Typing = false;

	private string Started() =>
		Frame($"{{\"is\":true,\"since\":{_since.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}}}");

	private static string Frame(string data) => $"{{\"type\":\"oob\",\"package\":\"{Package}\",\"data\":{data}}}";
}
