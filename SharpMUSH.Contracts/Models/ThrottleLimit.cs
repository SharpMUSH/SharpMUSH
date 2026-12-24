using System.Globalization;

namespace SharpMUSH.Library.Models;

/// <summary>A limit on what one player may send into the game or have it produce, as <c>@throttle</c>, a role and <c>@config</c> set it.</summary>
public enum ThrottleLimit
{
	/// <summary><c>input_limit</c>: characters in one line the player sends.</summary>
	InputLimit,

	/// <summary><c>input_rate</c>: lines the player sends in a minute.</summary>
	InputRate,

	/// <summary><c>output_limit</c>: characters one function may produce for the player.</summary>
	OutputLimit,

	/// <summary><c>output_rate</c>: characters the player's commands and code send other people in a minute.</summary>
	OutputRate
}

/// <summary>
/// The names, ranges and written form of the <see cref="ThrottleLimit"/>s, shared by the game, the store and the portal.
/// A value of 0 is no limit, written <c>none</c>.
/// </summary>
public static class ThrottleLimits
{
	/// <summary>The most characters any line or function result may have, whatever a limit says.</summary>
	public const uint MaximumLength = 5 * 1024 * 1024;

	/// <summary>The highest number a rate takes.</summary>
	public const uint MaximumRate = 1_000_000_000;

	/// <summary>The word for no limit.</summary>
	public const string None = "none";

	public static IReadOnlyList<ThrottleLimit> All { get; } =
		[ThrottleLimit.InputLimit, ThrottleLimit.InputRate, ThrottleLimit.OutputLimit, ThrottleLimit.OutputRate];

	/// <summary>The limit's name, the same in <c>@config</c>, <c>@role/limit</c> and <c>@throttle</c>.</summary>
	public static string NameOf(ThrottleLimit limit) => limit switch
	{
		ThrottleLimit.InputLimit => "input_limit",
		ThrottleLimit.InputRate => "input_rate",
		ThrottleLimit.OutputLimit => "output_limit",
		_ => "output_rate"
	};

	public static bool TryParseName(string name, out ThrottleLimit limit)
	{
		foreach (var candidate in All)
		{
			if (!NameOf(candidate).Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
			limit = candidate;
			return true;
		}

		limit = default;
		return false;
	}

	/// <summary>The lowest number the limit takes: a lower <c>input_limit</c> would leave no room to type a command.</summary>
	public static uint Minimum(ThrottleLimit limit) => limit switch
	{
		ThrottleLimit.InputLimit => 128,
		ThrottleLimit.OutputLimit => 1024,
		_ => 1
	};

	public static uint Maximum(ThrottleLimit limit)
		=> limit is ThrottleLimit.InputLimit or ThrottleLimit.OutputLimit ? MaximumLength : MaximumRate;

	/// <summary>What the number counts, as it is shown after it.</summary>
	public static string UnitOf(ThrottleLimit limit) => limit switch
	{
		ThrottleLimit.InputLimit => "characters a line",
		ThrottleLimit.InputRate => "lines a minute",
		ThrottleLimit.OutputLimit => "characters a function",
		_ => "characters a minute to other people"
	};

	/// <summary>Whether <paramref name="value"/> is one the limit takes: 0 for none, or a number in its range.</summary>
	public static bool IsValid(ThrottleLimit limit, uint value)
		=> value == 0 || (value >= Minimum(limit) && value <= Maximum(limit));

	/// <summary>Reads <c>none</c>, or a whole number in the limit's range.</summary>
	public static bool TryParseValue(ThrottleLimit limit, string text, out uint value)
	{
		text = text.Trim();
		if (text.Equals(None, StringComparison.OrdinalIgnoreCase))
		{
			value = 0;
			return true;
		}

		return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && IsValid(limit, value);
	}

	/// <summary>The rule a value broke, as a sentence.</summary>
	public static string ValueRule(ThrottleLimit limit)
		=> string.Create(CultureInfo.InvariantCulture, $"{NameOf(limit)} is a whole number from {Minimum(limit)} to {Maximum(limit)}, or none.");

	/// <summary>What is said of a name that is no limit's.</summary>
	public static string UnknownName(string name)
		=> $"No limit named '{name}'. The limits are {string.Join(", ", All.Select(NameOf))}.";

	/// <summary>The value with its unit, <c>60 lines a minute</c>, or <c>no limit</c>.</summary>
	public static string Amount(ThrottleLimit limit, uint value)
		=> value == 0 ? "no limit" : string.Create(CultureInfo.InvariantCulture, $"{value:N0} {UnitOf(limit)}");

	/// <summary>The limit and its value as part of a sentence: <c>input_rate is 60 lines a minute</c>.</summary>
	public static string Describe(ThrottleLimit limit, uint value) => $"{NameOf(limit)} is {Amount(limit, value)}";

	/// <summary>The value as it is written: the number, or <c>none</c>.</summary>
	public static string Format(uint value) => value == 0 ? None : value.ToString(CultureInfo.InvariantCulture);
}
