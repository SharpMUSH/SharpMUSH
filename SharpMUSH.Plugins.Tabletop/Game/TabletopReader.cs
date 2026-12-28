using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>Whoever is shown something of the tabletops, and what they may look at.</summary>
/// <param name="service">The tabletops.</param>
/// <param name="sight">What tokens see.</param>
/// <param name="who">The person; null for a wizard's code that asks for nobody in particular, and is shown everything.</param>
/// <param name="sees">What the reader is shown as its storyteller is, for code that is a rule there; null for nothing.</param>
public sealed class TabletopReader(TabletopService service, TabletopSight sight, AnySharpObject? who, Func<TabletopGame, TabletopStage?, bool>? sees = null)
{
	/// <summary>Someone in the game.</summary>
	public static TabletopReader Of(IServiceProvider services, AnySharpObject who) => new(services.GetRequiredService<TabletopService>(), services.GetRequiredService<TabletopSight>(), who);

	/// <summary>One who is shown everything.</summary>
	public static TabletopReader All(IServiceProvider services) => new(services.GetRequiredService<TabletopService>(), services.GetRequiredService<TabletopSight>(), null);

	/// <summary>
	/// The object whose code reads. Code that is asked as a rule of a tabletop is shown all of it, and so are the object with a tabletop's house rules, and a
	/// map on the stages it is used for: the storyteller chose them.
	/// </summary>
	public static TabletopReader OfCode(IServiceProvider services, AnySharpObject code, AnySharpObject who)
	{
		var rules = services.GetRequiredService<TabletopRuleBook>();
		var holder = code.Object().DBRef.ToString();
		return new TabletopReader(services.GetRequiredService<TabletopService>(), services.GetRequiredService<TabletopSight>(), who,
			(game, stage) => rules.IsAsked(game.Id) || game.Rules == holder || (stage is not null && stage.Map == holder));
	}

	public AnySharpObject? Who => who;

	private DBRef? Dbref => who?.Object().DBRef;

	/// <summary>Whether the reader is shown everything about a tabletop, as its storytellers are.</summary>
	public async ValueTask<bool> RunsAsync(TabletopGame game) => who is null || sees?.Invoke(game, null) == true || await service.RunsAsync(who, game);

	/// <inheritdoc cref="RunsAsync(TabletopGame)"/>
	public async ValueTask<bool> RunsAsync(TabletopStage stage) => who is null || (service.Get(stage.Tabletop) is { } game && sees?.Invoke(game, stage) == true) || await service.RunsAsync(who, stage);

	/// <summary>Whether the reader may look at a tabletop.</summary>
	public async ValueTask<bool> MayLookAsync(TabletopGame game) => who is null || sees is not null && (sees(game, null) || game.Stages.Any(stage => sees(game, stage))) || await service.MayLookAsync(who, game);

	/// <summary>Whether the reader may look at a stage.</summary>
	public async ValueTask<bool> MayLookAsync(TabletopStage stage) => await RunsAsync(stage) || await service.MayLookAsync(who!, stage);

	/// <summary>Whether the reader moves a token, as its player.</summary>
	public async ValueTask<bool> PlaysAsync(TabletopToken token) => who is not null && await service.PlaysAsync(who, token);

	/// <summary>The stages of a tabletop the reader may look at.</summary>
	public async ValueTask<IReadOnlyList<TabletopStage>> StagesAsync(TabletopGame game)
	{
		var shown = new List<TabletopStage>();
		foreach (var stage in game.Stages)
		{
			if (await MayLookAsync(stage)) shown.Add(stage);
		}
		return shown;
	}

	/// <summary>What the reader sees of a stage.</summary>
	public async ValueTask<TabletopSeen> SeenAsync(TabletopStage stage, CancellationToken cancellationToken = default) => await sight.SeenAsync(stage, Dbref, await RunsAsync(stage), cancellationToken);
}
