using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Throttling;

/// <summary>
/// One player's limits and what is left of their rates. A line the player types carries it
/// (<see cref="ParserInterfaces.ParserState.Throttle"/>) into everything the line sets off, queued work included, so an
/// object's output counts against whoever started it. A change to the limits applies at once to work already running.
/// </summary>
public sealed class PlayerThrottle
{
	/// <summary>What the shortest message counts as: a flood of one-character lines is still a flood of lines.</summary>
	public const int MinimumMessageCost = 80;

	/// <summary>How long after its last recipient a text is still the same message on its way to the next one.</summary>
	private static readonly TimeSpan SameMessage = TimeSpan.FromSeconds(1);

	private readonly TimeProvider _clock;
	private readonly Action<PlayerThrottle, ThrottleLimit> _refused;
	private readonly RateAllowance _lines = new();
	private readonly RateAllowance _output = new();
	private readonly Lock _gate = new();
	private volatile EffectiveThrottles _limits;
	private string? _message;
	private bool _messagePassed;
	private long _messageAt;
	private readonly HashSet<DBRef> _told = [];

	public PlayerThrottle(DBRef? player, long? handle, EffectiveThrottles limits, TimeProvider clock,
		Action<PlayerThrottle, ThrottleLimit> refused)
		=> (Player, Handle, _limits, _clock, _refused) = (player, handle, limits, clock, refused);

	/// <summary>Who is limited, or null for a connection not logged in.</summary>
	public DBRef? Player { get; }

	/// <summary>The connection limited, when no one is logged in on it.</summary>
	public long? Handle { get; }

	public EffectiveThrottles Limits
	{
		get => _limits;
		set => _limits = value;
	}

	/// <summary>
	/// Counts a line of <paramref name="length"/> characters the player sent. Null when it may run, else the limit it is
	/// over. A line that is too long counts as a line too.
	/// </summary>
	public ThrottleLimit? TryLine(int length)
	{
		var limits = _limits;
		bool allowed;
		lock (_gate) allowed = _lines.TryTake(1, limits.InputRate.Value, _clock);
		ThrottleLimit? over = length > limits.InputCeiling ? ThrottleLimit.InputLimit
			: allowed ? null
			: ThrottleLimit.InputRate;
		if (over is { } limit) _refused(this, limit);
		return over;
	}

	/// <summary>
	/// Counts <paramref name="text"/> on its way to <paramref name="recipient"/>; false when it may not be sent. The same
	/// text sent to one person right after another, as a pose to a room is, counts once and is sent to all of them or
	/// none; sent again later, it is a new message.
	/// What the player is told themselves never counts.
	/// </summary>
	public bool TrySend(DBRef recipient, string text)
	{
		var rate = _limits.OutputRate.Value;
		if (rate == 0 || text.Length == 0 || recipient == Player) return true;
		bool allowed;
		lock (_gate)
		{
			var now = _clock.GetTimestamp();
			var continues = _message == text && _clock.GetElapsedTime(_messageAt, now) < SameMessage;
			_messageAt = now;
			if (continues && _told.Add(recipient)) return _messagePassed;
			_message = text;
			_told.Clear();
			_told.Add(recipient);
			_messagePassed = allowed = _output.TryTake(Math.Max(text.Length, MinimumMessageCost), rate, _clock);
		}

		if (!allowed) _refused(this, ThrottleLimit.OutputRate);
		return allowed;
	}

	/// <summary>Notes that a function's result was longer than <c>output_limit</c>.</summary>
	public void OutputTooLong() => _refused(this, ThrottleLimit.OutputLimit);

	/// <summary>An allowance that holds a minute's worth and refills steadily.</summary>
	private sealed class RateAllowance
	{
		private double _left = double.MaxValue;
		private long _at;

		public bool TryTake(int cost, uint perMinute, TimeProvider clock)
		{
			var now = clock.GetTimestamp();
			if (perMinute == 0)
			{
				// With no limit nothing is counted, so one set later starts with its whole minute.
				_left = double.MaxValue;
				return true;
			}

			var refilled = _left == double.MaxValue
				? perMinute
				: _left + clock.GetElapsedTime(_at, now).TotalMinutes * perMinute;
			_left = Math.Min(perMinute, refilled);
			_at = now;
			if (_left < cost) return false;
			_left -= cost;
			return true;
		}
	}
}
