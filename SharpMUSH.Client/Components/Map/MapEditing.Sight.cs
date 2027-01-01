using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <remarks>What can be seen from a place, and which places a character has seen.</remarks>
public sealed partial class MapEditing
{
	/// <summary>How far to show the view from the chosen place; null when it is not shown.</summary>
	public int? Sight { get; set; }

	/// <summary>The character whose unseen places the builder has shaded, empty for what everyone has seen; null when none are.</summary>
	public string? SeenBy { get; private set; }

	/// <summary>Why the places seen could not be read.</summary>
	public string? SeenProblem { get; private set; }

	private int _seenAsked;

	/// <summary>The marks of <see cref="SeenBy"/> and those for everyone, and the places they were read for.</summary>
	private (MapMarksDto Own, MapMarksDto Common, MapCellsDto Of)? _seen;

	/// <summary>The place that is looked from: the one chosen, or the one the room chosen stands on.</summary>
	private (int X, int Y)? LookedFrom => map.Cell is var (x, y) ? ((int)x, (int)y)
		: map.Selected is not null && map.Shown.Rooms.TryGetValue(map.Selected, out var room) && room is { Placed: true, Region: false } && room.Level == map.Level
			&& map.Shown.Spot(room) is var (roomX, roomY, _) ? ((int)roomX, (int)roomY) : null;

	/// <summary>The places in sight as last worked out, and from what.</summary>
	private ((MapLayout Map, MapCellsDto Cells, int X, int Y, int Radius) From, IReadOnlySet<(int X, int Y)> Places)? _inSight;

	public IReadOnlySet<(int X, int Y)>? InSight()
	{
		if (!Active || Sight is not { } radius || LookedFrom is not var (x, y) || map.Shown.Space is not { } space || ShownCells() is not { } cells || cells.Level != map.Level) return null;
		var from = (map.Shown, cells, x, y, radius);
		if (_inSight is not { } last || last.From != from) _inSight = last = (from, MapSightPreview.From(map.Shown.Map, space.Kind, cells, x, y, radius));
		return last.Places;
	}

	public MapExploredDto? Unseen() => Active && Plan is not null && SeenBy is { } character && _seen is var (own, common, of) && of.Level == map.Level
		? Plan.Unseen(of, character, own, common)
		: null;

	public async Task ShowSeenAsync(string? character)
	{
		(SeenBy, _seen, SeenProblem) = (character, null, null);
		await ReadSeenAsync();
	}

	/// <summary>Reads which of the places on show are marked as seen, when the builder has asked.</summary>
	public async Task ReadSeenAsync()
	{
		var asked = ++_seenAsked;
		if (!Active || SeenBy is not { } character || map.Id is not { } id || map.Cells is not { } cells) return;
		var window = (cells.Left, cells.Bottom, cells.Right, cells.Top);
		var common = await game.SeenAsync(id, cells.Level, window, "", map.Reality);
		var own = character.Length == 0 ? common : await game.SeenAsync(id, cells.Level, window, character, map.Reality);
		if (asked != _seenAsked) return;
		if (own is MapMarksDto theirs && common is MapMarksDto everyone) (_seen, SeenProblem) = ((theirs, everyone, cells), null);
		else
		{
			(_seen, SeenProblem) = (null, own is ApiFailure { Status: System.Net.HttpStatusCode.NotFound }
				? loc["NavMapSeenNoOne", character].Value
				: loc["WidUnavailable"].Value);
		}
	}
}
