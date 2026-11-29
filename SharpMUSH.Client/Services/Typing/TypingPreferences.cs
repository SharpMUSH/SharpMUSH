using System.Text.Json;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services.Typing;

/// <summary>The typing package's account preferences, as the portal reads them.</summary>
public static class TypingPreferences
{
	/// <summary>The group's id: package <c>typing</c>, group <c>indicator</c>.</summary>
	public const string Group = "typing.indicator";

	/// <summary>"See when others are typing".</summary>
	public const string Show = "show";

	/// <summary>Whether <paramref name="group"/> says the player sees others typing; on unless set off.</summary>
	public static bool Shown(PreferenceGroupResponse group) =>
		group.Preferences.FirstOrDefault(p => string.Equals(p.Key, Show, StringComparison.OrdinalIgnoreCase)) is not { Value: { } value }
		|| value.ValueKind switch
		{
			JsonValueKind.False => false,
			JsonValueKind.Number => value.TryGetDecimal(out var number) && number != 0,
			JsonValueKind.String => value.GetString() is not ("0" or "false" or ""),
			_ => true
		};
}
