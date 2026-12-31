namespace SharpMUSH.Client.Models;

/// <summary>
/// When players are free, as the package filling the <c>scene/free-times</c> slot answers it: time cut into slots of
/// <paramref name="Step"/> seconds from <paramref name="From"/>.
/// </summary>
/// <param name="From">When the first slot starts, in seconds since 1970.</param>
/// <param name="Step">How long a slot lasts, in seconds.</param>
/// <param name="Length">How long a scene is taken to last, in seconds.</param>
/// <param name="People">The players who set times.</param>
/// <param name="Unset">The players asked about who set none.</param>
/// <param name="Missing">The names asked about that no player has.</param>
/// <param name="More">How many players with times were left out, over the game's limit.</param>
/// <param name="Error">Why there is no answer, or empty.</param>
public sealed record FreeTimes(long From, int Step, int Length, IReadOnlyList<FreePerson>? People, IReadOnlyList<string>? Unset,
	IReadOnlyList<string>? Missing, int More, string? Error)
{
	/// <summary>Whether <paramref name="person"/> is free for a whole scene that starts at <paramref name="start"/>.</summary>
	public bool IsFree(FreePerson person, DateTimeOffset start)
	{
		if (Step <= 0) return false;
		var offset = start.ToUnixTimeSeconds() - From;
		if (offset < 0) return false;
		var first = offset / Step;
		var end = (offset + Math.Max(Length, 1) + Step - 1) / Step;
		return end <= person.Free.Length && person.Free.AsSpan((int)first, (int)(end - first)).IndexOfAnyExcept('1') < 0;
	}

	/// <summary>How many of the players who set times are free for a whole scene that starts at <paramref name="start"/>.</summary>
	public int CountFree(DateTimeOffset start) => (People ?? []).Count(person => IsFree(person, start));
}

/// <summary>One player's free slots: a <c>1</c> for each slot they are free in and a <c>0</c> for each other.</summary>
public sealed record FreePerson(string Name, string Free);
