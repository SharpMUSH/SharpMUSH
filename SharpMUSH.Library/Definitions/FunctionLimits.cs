using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Definitions;

/// <summary>Output ceiling, checked before expanding or joining text as well as at dispatch.</summary>
public static class FunctionLimits
{
	/// <summary>Maximum UTF-16 code units in one function result, for anyone. Producers check before
	/// expansion; the evaluator also checks every completed result. An evaluation may lower it
	/// (<see cref="ParserState.OutputLimit"/>), never raise it.</summary>
	public const int MaxOutputCodeUnits = 5 * 1024 * 1024;

	/// <summary>
	/// Ceiling for evaluation a player's input starts, whether typed as a command or as a reply to
	/// <c>@input</c>: <paramref name="guestOutputLimit"/> for a guest, the full ceiling otherwise. The engine itself takes the
	/// player's own limit from <see cref="Throttling.IThrottleService"/>; this stays for plugins that call it.
	/// </summary>
	public static async ValueTask<int> OutputLimitForAsync(AnySharpObject? player, uint guestOutputLimit)
		=> player is not null && await player.IsGuest()
			? (int)Math.Min(guestOutputLimit, MaxOutputCodeUnits)
			: MaxOutputCodeUnits;

	public static bool ExceedsOutput(ParserState state, long characters) => characters > state.OutputLimit;

	public static bool ExceedsCombinedOutput(ParserState state, IEnumerable<MString> values, int separatorLength = 0)
	{
		long length = 0;
		var first = true;
		foreach (var value in values)
		{
			length += value.Length + (first ? 0L : separatorLength);
			if (ExceedsOutput(state, length)) return true;
			first = false;
		}
		return false;
	}

	public static CallState RejectOutput(ParserState state)
	{
		if (state.LimitExceeded is { } exceeded)
		{
			exceeded.IsExceeded = true;
			exceeded.ErrorMessage ??= ErrorMessages.Returns.OutputTooLarge;
		}
		state.Throttle?.OutputTooLong();
		return new CallState(ErrorMessages.Returns.OutputTooLarge);
	}
}
