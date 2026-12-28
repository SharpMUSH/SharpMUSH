using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>What another plugin may read of the tabletops. Changes go through <c>@tabletop</c> and <c>@token</c>, which check who may make them.</summary>
public interface ITabletops
{
	/// <summary>The tabletop with that number; null when there is none.</summary>
	TabletopGame? Get(string id);

	/// <summary>The tabletops on <paramref name="map"/>, or every one when that is null, the newest first.</summary>
	IReadOnlyList<TabletopGame> List(DBRef? map = null);

	/// <summary>
	/// What the rules said of the tokens is out of date, because a character's sheet changed: the bars and conditions of
	/// <paramref name="character"/>'s tokens are asked for again.
	/// </summary>
	ValueTask RefreshAsync(DBRef character, CancellationToken cancellationToken = default);
}
