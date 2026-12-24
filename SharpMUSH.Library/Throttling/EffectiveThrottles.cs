using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Throttling;

/// <summary>What decided a player's limit.</summary>
public enum ThrottleSource
{
	/// <summary>The game's <c>@config</c> option for everyone.</summary>
	Config,

	/// <summary>The game's <c>@config</c> option for guests and connections not logged in.</summary>
	GuestConfig,

	/// <summary>A role the player holds.</summary>
	Role,

	/// <summary>The player's own <c>@throttle</c>.</summary>
	Player,

	/// <summary>Nothing limits #1.</summary>
	Owner
}

/// <summary>One limit as it applies to one player: 0 is no limit. <paramref name="Role"/> names the role that set it, if one did.</summary>
public readonly record struct ThrottleSetting(uint Value, ThrottleSource Source, string? Role = null);

/// <summary>The four limits as they apply to one player or connection.</summary>
public sealed record EffectiveThrottles(ThrottleSetting InputLimit, ThrottleSetting InputRate, ThrottleSetting OutputLimit, ThrottleSetting OutputRate)
{
	/// <summary>No limits: #1.</summary>
	public static readonly EffectiveThrottles Unlimited = Of(_ => new ThrottleSetting(0, ThrottleSource.Owner));

	public static EffectiveThrottles Of(Func<ThrottleLimit, ThrottleSetting> setting) => new(
		setting(ThrottleLimit.InputLimit), setting(ThrottleLimit.InputRate),
		setting(ThrottleLimit.OutputLimit), setting(ThrottleLimit.OutputRate));

	public ThrottleSetting this[ThrottleLimit limit] => limit switch
	{
		ThrottleLimit.InputLimit => InputLimit,
		ThrottleLimit.InputRate => InputRate,
		ThrottleLimit.OutputLimit => OutputLimit,
		_ => OutputRate
	};

	/// <summary>The most characters a line may have: the limit, or the game's ceiling when there is none.</summary>
	public int InputCeiling => Ceiling(InputLimit.Value);

	/// <summary>The most characters a function may produce: the limit, or the game's ceiling when there is none.</summary>
	public int OutputCeiling => Ceiling(OutputLimit.Value);

	/// <summary>The number <paramref name="limit"/> is held to: its value, or the game's ceiling for a length with no limit.</summary>
	public uint Enforced(ThrottleLimit limit) => limit switch
	{
		ThrottleLimit.InputLimit => (uint)InputCeiling,
		ThrottleLimit.OutputLimit => (uint)OutputCeiling,
		_ => this[limit].Value
	};

	private static int Ceiling(uint value) => (int)(value == 0 ? ThrottleLimits.MaximumLength : Math.Min(value, ThrottleLimits.MaximumLength));
}
