using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Softcode;

/// <summary>
/// The compatibility options the running code is evaluated under. An import from another server turns options on so the
/// game's own softcode keeps its meaning. A package is written for SharpMUSH, so its code
/// (<see cref="IPackageCode"/>) has <see cref="ForPackages"/> instead, unless its attribute has a dialect flag of its own.
/// </summary>
public static class SoftcodeRules
{
	private sealed record Known(CompatibilityOptions Game, CompatibilityOptions Packages);

	private static volatile Known? _known;

	/// <summary>The options for the attribute <paramref name="parser"/> is evaluating.</summary>
	public static CompatibilityOptions For(IMUSHCodeParser parser)
		=> For(parser, parser.CurrentState.CurrentEvaluation);

	/// <summary>The options for <paramref name="evaluation"/>, an attribute about to be evaluated.</summary>
	public static CompatibilityOptions For(IMUSHCodeParser parser, DBAttribute? evaluation)
	{
		var game = parser.ServiceProvider.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue.Compatibility;
		if (_known is not { } known || !ReferenceEquals(known.Game, game))
		{
			var packages = ForPackages(game);
			_known = known = new Known(game, packages == game ? game : packages);
		}

		return !ReferenceEquals(known.Packages, game)
			&& DBAttribute.Scope(evaluation) is { Dialect: null } running
			&& parser.ServiceProvider.GetService<IPackageCode>()?.Includes(running.DB, running.Name) is true
				? known.Packages
				: game;
	}

	/// <summary>The dialect of the attribute <paramref name="parser"/> is evaluating, or null.</summary>
	public static SoftcodeDialect? DialectFor(IMUSHCodeParser parser)
		=> SoftcodeDialects.InForce(parser.CurrentState.CurrentEvaluation, For(parser).Dialect);

	/// <summary>
	/// <paramref name="game"/> with every option that changes what an expression means or does put back to SharpMUSH's
	/// own. <c>paren_groups</c> stays as the game has it: the text is parsed by it before its attribute counts.
	/// </summary>
	public static CompatibilityOptions ForPackages(CompatibilityOptions game) => game with
	{
		NullEqualsZero = true,
		TinyBooleans = false,
		TinyMath = false,
		TinyTrimFun = false,
		MuxLogic = false,
		MuxJustify = false,
		MuxCollation = false,
		MuxArguments = false,
		MuxFunctionCaller = false,
		InnermostTokens = false,
		RhostEdit = false,
		RhostLattr = false,
		RhostPrintf = false,
		RhostMapArgs = false,
		RhostList = false,
		RhostLrooms = false,
		SpaceCompress = true,
		SidefxFlag = false,
		Dialect = null
	};
}
