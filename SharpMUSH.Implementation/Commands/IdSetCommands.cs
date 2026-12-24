using System.Globalization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

/// <summary><c>@ids</c> (<c>help @ids</c>): named sets of ids and points on an object, such as the posts a player has read.</summary>
public partial class Commands
{
	/// <summary>The most ranges and boxes <c>@ids</c> shows; <c>ids()</c> writes more.</summary>
	private const int MaxIdsShown = 200;

	/// <summary>The command's value is the number of ids it changed, or the ids shown.</summary>
	[SharpCommand(Name = "@IDS", Switches = ["ADD", "REMOVE", "QUIET"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged,
		MinArgs = 1, MaxArgs = 2, ParameterNames = ["object/set", "ids"])]
	public async ValueTask<Option<CallState>> IdSet(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches.ToArray();
		var (adds, removes) = (switches.Contains("ADD"), switches.Contains("REMOVE"));
		if (adds && removes) return await IdSetRefusedAsync(executor, "Choose one of /add and /remove.", "#-1 CHOOSE ONE OPERATION");

		if (HelperFunctions.SplitDbRefAndOptionalAttr(PlainArgument(parser, "0").Trim()) is not { } target)
			return await IdSetRefusedAsync(executor, "Name a set as <object>/<set>.", IdSets.InvalidSetName);

		var changes = adds || removes || parser.CurrentState.ArgumentList.ContainsKey("1");
		if (changes && target.Attribute is null)
			return await IdSetRefusedAsync(executor, "Name the set to change as <object>/<set>.", IdSets.InvalidSetName);

		var change = adds ? IdSetChange.Add : removes ? IdSetChange.Remove : IdSetChange.Replace;
		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, target.Object, holder =>
			(changes, target.Attribute) switch
			{
				(true, { } name) => ChangeIdSetAsync(parser, executor, holder, name, change, switches.Contains("QUIET")),
				(_, { } name) => ShowIdSetAsync(parser, executor, holder, name),
				_ => ListIdSetsAsync(parser, executor, holder)
			});
	}

	private async ValueTask<CallState> IdSetRefusedAsync(AnySharpObject executor, string said, string error)
	{
		await NotifyService.Notify(executor, said);
		return new CallState(error);
	}

	private async ValueTask<CallState> ChangeIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name,
		IdSetChange change, bool quiet)
		=> await IdSets.WritableAsync(parser, executor, holder, name) switch
		{
			IdSetRef set => IdText.Parse(PlainArgument(parser, "1")) switch
			{
				IdSelection ids => await ChangeIdSetAsync(executor, holder, set, ids, change, quiet),
				Error<string> error => await IdSetRefusedAsync(executor,
					"Give ids such as 5, 1:5 or 60:80/30:40/0, with spaces between, or all.", error.Value)
			},
			Error<string> error => await AttributeWriteRefusals.NotifyAsync(NotifyService, PermissionService, executor, holder, name, error.Value)
		};

	private async ValueTask<CallState> ChangeIdSetAsync(AnySharpObject executor, AnySharpObject holder, IdSetRef set, IdSelection ids,
		IdSetChange change, bool quiet)
		=> await Mediator.Send(new ChangeIdSetCommand(set, ids, change), ExecutionBudget.CurrentToken) switch
		{
			IdSetChanged changed => await IdSetChangedAsync(executor, holder, set, changed, change, quiet),
			Error<string> { Value: IIdSetStore.TooManyIds } error
				=> await IdSetRefusedAsync(executor, $"That is too many to put in at once. The most is {IIdSetStore.MaxAdded:N0}.", error.Value),
			Error<string> error => await IdSetRefusedAsync(executor, $"{holder.Object().Name} is not there any more.", error.Value)
		};

	private async ValueTask<CallState> IdSetChangedAsync(AnySharpObject executor, AnySharpObject holder, IdSetRef set, IdSetChanged changed,
		IdSetChange change, bool quiet)
	{
		if (!quiet && !await holder.Object().AreQuietAsync(executor))
		{
			await NotifyService.Notify(executor, $"{holder.Object().Name}/{set.Name} - {ChangeSaid(changed, change)}");
		}

		return new CallState((changed.Added + changed.Removed).ToString(CultureInfo.InvariantCulture));
	}

	private static string ChangeSaid(IdSetChanged changed, IdSetChange change) => change switch
	{
		IdSetChange.Add => $"{changed.Added:N0} added.",
		IdSetChange.Remove => $"{changed.Removed:N0} removed.",
		_ => $"Set. {changed.Added:N0} added, {changed.Removed:N0} removed."
	};

	private async ValueTask<CallState> ShowIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> await IdSets.ReadableAsync(parser, executor, holder, name) switch
		{
			IdSetRef set => await ShowIdSetAsync(executor, holder, set),
			Error<string> { Value: ErrorMessages.Returns.AttrPermissions } error => await IdSetRefusedAsync(executor,
				$"Permission denied. You may not read {name.ToUpperInvariant()} on {holder.Object().Name}.", error.Value),
			Error<string> error => await IdSetRefusedAsync(executor, error.Value, error.Value)
		};

	private async ValueTask<CallState> ShowIdSetAsync(AnySharpObject executor, AnySharpObject holder, IdSetRef set)
	{
		var found = await Mediator.Send(new ScanIdSetsQuery(IdSetScan.Of(set, IdSelection.All, MaxIdsShown)), ExecutionBudget.CurrentToken);
		var ids = IdText.Format(found.Boxes);
		await NotifyService.Notify(executor, $"{holder.Object().Name}/{set.Name} ({found.Count:N0}): {ids}{(found.Truncated ? " ..." : "")}");
		return new CallState(ids);
	}

	private async ValueTask<CallState> ListIdSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder)
	{
		var readable = new List<IdSetSummary>();
		foreach (var set in await Mediator.Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
		{
			if (await IdSets.ReadableAsync(parser, executor, holder, set.Name) is IdSetRef) readable.Add(set);
		}

		var names = new CallState(string.Join(' ', readable.Select(set => set.Name)));
		if (readable.Count == 0)
		{
			await NotifyService.Notify(executor, $"{holder.Object().Name} has no id sets you may read.");
			return names;
		}

		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Set")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Ids")) { Wrap = false },
			],
			readable.Select(set => new[] { set.Name, set.Count.ToString("N0", CultureInfo.InvariantCulture) }));
		await NotifyService.Notify(executor, ServerLayout.Build(
			ServerLayout.Panel(MarkupText.Plain($"Id sets on {holder.Object().Name}"), table), 78, parser.HouseLook()));
		return names;
	}
}
