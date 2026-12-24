using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	/// <summary>
	/// <c>throttle(&lt;player&gt;[, &lt;limit&gt;])</c>: the limits that apply to a player, as <c>name value</c> pairs
	/// separated by <c>|</c>, or one of them. A player reads their own; anyone else's takes <c>players.moderate</c>.
	/// </summary>
	[SharpFunction(Name = "throttle", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["player", "limit"])]
	public async ValueTask<CallState> ThrottleFunction(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await LocateService.Locate(parser, executor, executor, args["0"].Message.ToPlainText().Trim(), LocateFlags.All)
				is not (AnySharpObject target and SharpPlayer player))
			return new CallState(ErrorMessages.Returns.NoSuchPlayer);

		if (player.Object.DBRef != executor.Object().DBRef
			&& await PermissionService.Check(executor, Requires.Any(PortalPermission.PlayersModerate)) is PermissionRefusal refused)
			return refused.Return;

		var limits = await parser.ServiceProvider.GetRequiredService<IThrottleService>().ResolveAsync(target, ExecutionBudget.CurrentToken);
		var asked = args.TryGetValue("1", out var second) ? second.Message.ToPlainText().Trim() : "";
		if (asked.Length == 0)
			return new CallState(string.Join('|', ThrottleLimits.All.Select(limit => $"{ThrottleLimits.NameOf(limit)} {ThrottleLimits.Format(limits[limit].Value)}")));

		return ThrottleLimits.TryParseName(asked, out var named)
			? new CallState(ThrottleLimits.Format(limits[named].Value))
			: new CallState("#-1 NO SUCH LIMIT");
	}
}
