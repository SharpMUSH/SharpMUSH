using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>What another plugin may read of the tabletops. Changes go through <c>@tabletop</c> and its functions.</summary>
public interface ITabletops
{
	/// <summary>The tabletop with that number; null when there is none.</summary>
	TabletopGame? Get(string id);

	/// <summary>Every tabletop, the newest first.</summary>
	IReadOnlyList<TabletopGame> List();

	/// <summary>The stage <paramref name="character"/> is on at the tabletop they play at; null when they are on none.</summary>
	TabletopStage? PlaceOf(DBRef character);

	/// <summary>
	/// What the rules said of the tokens is out of date, because a character's sheet changed: the bars and conditions of
	/// <paramref name="character"/>'s tokens are asked for again.
	/// </summary>
	ValueTask RefreshAsync(DBRef character, CancellationToken cancellationToken = default);
}
