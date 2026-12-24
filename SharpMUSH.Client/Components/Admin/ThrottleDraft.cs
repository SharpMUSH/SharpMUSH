using SharpMUSH.Library.Models;

namespace SharpMUSH.Client.Components.Admin;

/// <summary>The input and output limits as typed into their boxes: a number, <c>none</c>, or empty where none is set.</summary>
public sealed class ThrottleDraft
{
	private readonly Dictionary<ThrottleLimit, string> _text = [];

	public string this[ThrottleLimit limit]
	{
		get => _text.GetValueOrDefault(limit, "");
		set => _text[limit] = value;
	}

	/// <summary>Whether every box is empty or holds a value its limit takes.</summary>
	public bool AllValid => ThrottleLimits.All.All(IsValid);

	public bool IsValid(ThrottleLimit limit)
		=> string.IsNullOrWhiteSpace(this[limit]) || ThrottleLimits.TryParseValue(limit, this[limit], out _);

	/// <summary>Fills the boxes with <paramref name="limits"/>, by name, and empties the rest.</summary>
	public void Load(IReadOnlyDictionary<string, uint>? limits)
	{
		_text.Clear();
		foreach (var limit in ThrottleLimits.All)
			if (limits is not null && limits.TryGetValue(ThrottleLimits.NameOf(limit), out var value))
				_text[limit] = ThrottleLimits.Format(value);
	}

	/// <summary>The value in the box, or null when it is empty or does not read.</summary>
	public uint? ValueOf(ThrottleLimit limit)
		=> ThrottleLimits.TryParseValue(limit, this[limit], out var value) ? value : null;

	/// <summary>The limits that are set, by name.</summary>
	public Dictionary<string, uint> Set() => ThrottleLimits.All
		.Where(limit => ValueOf(limit) is not null)
		.ToDictionary(ThrottleLimits.NameOf, limit => ValueOf(limit)!.Value);
}
