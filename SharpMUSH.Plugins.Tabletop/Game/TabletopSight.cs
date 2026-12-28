using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>What one reader sees of a tabletop.</summary>
/// <param name="Squares">The squares their tokens see; null when nothing is kept from them.</param>
/// <param name="Tokens">The ids of the tokens they see.</param>
public sealed record TabletopSeen(IReadOnlySet<(int X, int Y)>? Squares, IReadOnlySet<string> Tokens);

/// <summary>Works out what each reader sees: the storyteller everything, a player what their tokens see, anyone else what the players' tokens do.</summary>
public sealed class TabletopSight(TabletopGrounds grounds, TabletopRuleBook rules)
{
	/// <param name="game">The tabletop.</param>
	/// <param name="viewer">The reader; null for someone who is nobody in the game.</param>
	/// <param name="runs">Whether they run it.</param>
	/// <param name="cancellationToken">Stops the work.</param>
	public async ValueTask<TabletopSeen> SeenAsync(TabletopGame game, DBRef? viewer, bool runs, CancellationToken cancellationToken = default)
	{
		if (runs) return new TabletopSeen(null, game.Tokens.Select(token => token.Id).ToHashSet());
		var shown = game.Tokens.Where(token => !token.Hidden).ToList();
		if (!game.Sight) return new TabletopSeen(null, shown.Select(token => token.Id).ToHashSet());
		var asked = rules.IsAskedOfSight(game.Id);
		for (var at = 0; at < shown.Count; at++) shown[at] = asked ? shown[at] with { Size = shown[at].Size ?? 1, Range = shown[at].Range ?? game.Range } : await SizedAsync(game, shown[at], cancellationToken);

		// A hidden token shows nobody anything, not even its own player.
		var played = shown.Where(token => token.Character is not null).ToList();
		var own = played.Where(token => token.Character == viewer?.ToString()).ToList();
		var eyes = own.Count > 0 ? own : played;
		var squares = new HashSet<(int X, int Y)>();
		foreach (var token in eyes) squares.UnionWith(await FromAsync(game, token, cancellationToken));
		return new TabletopSeen(squares, shown.Where(token => eyes.Contains(token) || token.Squares().Any(squares.Contains))
			.Select(token => token.Id).ToHashSet());
	}

	/// <summary>The token as large as the storyteller or the rules have it, else one square.</summary>
	public async ValueTask<TabletopToken> SizedAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default) =>
		token.Size is not null ? token : token with { Size = (await rules.SheetAsync(game, token, cancellationToken)).Size ?? 1 };

	/// <summary>The squares one token sees, from all it stands on: it is given as <see cref="SizedAsync"/> has it.</summary>
	public async ValueTask<IReadOnlySet<(int X, int Y)>> FromAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default) =>
		await grounds.AroundAsync(game, token.X, token.Y, cancellationToken) is { } board
			? board.Seen(token, await RangeAsync(game, token, cancellationToken))
			: token.Squares().ToHashSet();

	/// <summary>How many squares far a token sees: as the storyteller set it, as the rules say, or as the tabletop has it.</summary>
	public async ValueTask<int> RangeAsync(TabletopGame game, TabletopToken token, CancellationToken cancellationToken = default) =>
		token.Range ?? (int)Math.Clamp(await rules.NumberAsync(TabletopQuestions.Sight, game, token, cancellationToken: cancellationToken) ?? game.Range, 0, TabletopBoard.FurthestSight);
}
