using System.Globalization;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Someone drawn on a map.</summary>
/// <param name="Key">Changes when the figure appears where it is rather than walking there.</param>
/// <param name="Style">Where its middle is.</param>
/// <param name="Name">How wide the name under it may be, in pixels; null when there is no room for one.</param>
public sealed record MapFigure(string Key, MapPersonDto Person, string Style, double? Name);

/// <summary>How many more people there are in a room than have a figure.</summary>
public sealed record MapMore(string Room, int Count, string Style);

/// <summary>A sign on a room, or how many more it has than are drawn when <paramref name="Mark"/> is null.</summary>
public sealed record MapSign(string Key, MapMarkDto? Mark, int More, string Style);

/// <summary>
/// Remembers which room each figure on a map stands in, to tell a walk from a jump: one who goes through an exit, or to a
/// room close by, is seen walking there; one who is suddenly far away disappears and appears there.
/// </summary>
public sealed class MapWalks
{
	/// <summary>The farthest apart two rooms with no exit between them are, in cells, for a figure to walk from one to the other.</summary>
	private const double Near = 2.5;

	private readonly Dictionary<string, (string Room, int Jumps)> _last = [];
	private string? _map;

	/// <summary>
	/// The key of <paramref name="person"/>, now in <paramref name="room"/>. <paramref name="joined"/> says whether an exit
	/// joins two rooms, and <paramref name="apart"/> how many cells there are between them, null when one is not on show.
	/// </summary>
	public string Key(string map, string person, string room, Func<string, string, bool> joined, Func<string, string, double?> apart)
	{
		if (_map != map) _last.Clear();
		_map = map;
		var jumps = 0;
		if (_last.TryGetValue(person, out var last))
			jumps = last.Room == room || joined(last.Room, room) || apart(last.Room, room) is <= Near ? last.Jumps : last.Jumps + 1;
		_last[person] = (room, jumps);
		return jumps == 0 ? person : string.Create(CultureInfo.InvariantCulture, $"{person}/{jumps}");
	}

	/// <summary>Forgets everyone but <paramref name="present"/>: someone who comes back appears where they are.</summary>
	public void Keep(IReadOnlySet<string> present)
	{
		foreach (var gone in _last.Keys.Where(person => !present.Contains(person)).ToList()) _last.Remove(gone);
	}
}
