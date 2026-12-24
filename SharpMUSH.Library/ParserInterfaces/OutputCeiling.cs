using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Library.ParserInterfaces;

/// <summary>
/// The output limit of the evaluation in progress. A parser root that a service creates while
/// that evaluation runs (an evaluation lock, a triggered attribute) has no caller state to copy
/// the limit from; <see cref="ParserState.OutputLimit"/> starts from this instead, and a root that
/// takes <see cref="Flag"/> reports a limit it hits to the evaluation that caused it.
/// </summary>
public sealed class OutputCeiling
{
	private static readonly AsyncLocal<OutputCeiling?> Ambient = new();

	private readonly int _limit;

	private OutputCeiling(int limit, LimitExceededFlag? flag, PlayerThrottle? throttle)
		=> (_limit, Flag, Throttle) = (limit, flag, throttle);

	public static OutputCeiling? Current => Ambient.Value;

	/// <summary>Most UTF-16 code units one function may produce in this flow.</summary>
	public int Limit => Throttle is { } throttle ? Math.Min(_limit, throttle.Limits.OutputCeiling) : _limit;

	/// <summary>The limit flag of the evaluation that lowered the ceiling.</summary>
	public LimitExceededFlag? Flag { get; }

	/// <summary>
	/// The throttle of the player whose line set this flow off: what it sends other people counts against them. Null when
	/// no player's line did.
	/// </summary>
	public PlayerThrottle? Throttle { get; }

	/// <summary>The ceiling a new parser root starts with.</summary>
	public static int CurrentLimit => Current?.Limit ?? FunctionLimits.MaxOutputCodeUnits;

	/// <summary>
	/// Lowers the ceiling to <paramref name="state"/>'s, and makes its throttle this flow's, until disposed.
	/// A state that would do neither changes nothing: an evaluation never raises the ceiling.
	/// </summary>
	public static IDisposable? Enter(ParserState state)
	{
		var previous = Current;
		var lowers = state.OutputLimit < CurrentLimit;
		var throttle = state.Throttle ?? previous?.Throttle;
		if (!lowers && ReferenceEquals(throttle, previous?.Throttle)) return null;
		Ambient.Value = lowers
			? new OutputCeiling(state.OutputLimit, state.LimitExceeded, throttle)
			: new OutputCeiling(CurrentLimit, previous?.Flag, throttle);
		return new Scope(previous);
	}

	private sealed class Scope(OutputCeiling? previous) : IDisposable
	{
		public void Dispose() => Ambient.Value = previous;
	}
}
