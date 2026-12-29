using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>What another plugin may read of the tabletops. Changes go through <c>@tabletop</c> and its functions.</summary>
public interface ITabletops
{
	/// <summary>The tabletop with that number; null when there is none.</summary>
	TabletopGame? Get(string id);

	/// <summary>Every tabletop, the newest first.</summary>
	IReadOnlyList<TabletopGame> List();

	/// <summary>
	/// The stage <paramref name="character"/> is on, as the packages in the slot <c>tabletop/people</c> say; null when they are on none.
	/// </summary>
	ValueTask<TabletopStage?> StageOfAsync(DBRef character, CancellationToken cancellationToken = default);

	/// <summary>
	/// What the rules said of the tokens is out of date, because a character's sheet changed: the bars and conditions of
	/// <paramref name="character"/>'s tokens are asked for again, and so is the stage they are on.
	/// </summary>
	ValueTask RefreshAsync(DBRef character, CancellationToken cancellationToken = default);
}
