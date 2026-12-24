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
	[SharpCommand(Name = "@IDS", Switches = ["ADD", "REMOVE", "OWNER", "QUIET"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged,
		MinArgs = 1, MaxArgs = 2, ParameterNames = ["object/set", "ids"])]
	public async ValueTask<Option<CallState>> IdSet(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches.ToArray();
		var (adds, removes, owner) = (switches.Contains("ADD"), switches.Contains("REMOVE"), switches.Contains("OWNER"));
		if ((adds && removes) || (owner && (adds || removes)))
			return await IdSetRefusedAsync(executor, "Choose one of /add, /remove and /owner.", "#-1 CHOOSE ONE OPERATION");

		var target = IdSets.Split(PlainArgument(parser, "0"));
		var given = parser.CurrentState.ArgumentList.ContainsKey("1");
		var changes = adds || removes || given;
		if ((changes || owner) && target.Set is null)
			return await IdSetRefusedAsync(executor, "Name the set as <object>/<set>.", IdSets.InvalidSetName);

		var change = adds ? IdSetChange.Add : removes ? IdSetChange.Remove : IdSetChange.Replace;
		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, target.Object, holder =>
			(changes, target.Set) switch
			{
				(true, { } name) when owner => GiveIdSetAsync(parser, executor, holder, name, switches.Contains("QUIET")),
				(_, { } name) when owner => ShowIdSetOwnerAsync(parser, executor, holder, name),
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
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await InvalidSetNameAsync(executor, error)
		};

	private ValueTask<CallState> InvalidSetNameAsync(AnySharpObject executor, Error<string> error)
		=> IdSetRefusedAsync(executor, $"A set's name has no spaces or slashes in it, and is at most {IIdSetStore.MaxNameBytes} bytes.", error.Value);

	/// <summary>Gives a set to the object named, or back to its holder. Both the set and the object must be the executor's to control.</summary>
	private async ValueTask<CallState> GiveIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name, bool quiet)
		=> await IdSets.GivableAsync(parser, executor, holder, name) switch
		{
			IdSetRef set when PlainArgument(parser, "1").Trim() is { Length: > 0 } named
				=> await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, named,
					owner => GiveIdSetAsync(executor, holder, set, owner, quiet)),
			IdSetRef set => await GiveIdSetAsync(executor, holder, set, holder, quiet),
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await InvalidSetNameAsync(executor, error)
		};

	private async ValueTask<CallState> GiveIdSetAsync(AnySharpObject executor, AnySharpObject holder, IdSetRef set, AnySharpObject owner, bool quiet)
	{
		if (owner.Object().DBRef != holder.Object().DBRef && !await PermissionService.Controls(executor, owner))
			return await NotifyService.PermissionDeniedNotControlled(executor, owner);

		if (await Mediator.Send(new SetIdSetOwnerCommand(set, owner.Object().DBRef), ExecutionBudget.CurrentToken) is Error<string> error)
			return await IdSetRefusedAsync(executor, "That object is not there any more.", error.Value);

		if (!quiet && !await holder.Object().AreQuietAsync(executor))
			await NotifyService.Notify(executor, $"{holder.Object().Name}/{set.Name} - Belongs to {owner.Object().Name} now.");
		return new CallState(owner.Object().DBRef.ToString());
	}

	private async ValueTask<CallState> ShowIdSetOwnerAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> await IdSets.ReadableAsync(parser, executor, holder, name) switch
		{
			IdSetRef => await ShowIdSetOwnerAsync(executor, holder, name, await IdSets.OwnerAsync(parser, holder, name)),
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await InvalidSetNameAsync(executor, error)
		};

	private async ValueTask<CallState> ShowIdSetOwnerAsync(AnySharpObject executor, AnySharpObject holder, string name, AnySharpObject owner)
	{
		await NotifyService.Notify(executor, $"{holder.Object().Name}/{name} belongs to {owner.Object().Name}.");
		return new CallState(owner.Object().DBRef.ToString());
	}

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
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await InvalidSetNameAsync(executor, error)
		};

	private async ValueTask<CallState> ShowIdSetAsync(AnySharpObject executor, AnySharpObject holder, IdSetRef set)
	{
		var found = await Mediator.Send(new ScanIdSetsQuery(IdSetScan.Of(set, IdSelection.All, MaxIdsShown)), ExecutionBudget.CurrentToken);
		var ids = IdText.Format(found.Boxes);
		await NotifyService.Notify(executor, $"{holder.Object().Name}/{set.Name} ({found.Count:N0}): {ids}{(found.Truncated ? " ..." : "")}");
		return new CallState(ids);
	}

	private async ValueTask<CallState> ListIdSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder)
		=> await IdSets.ReadableSetsAsync(parser, executor, holder) switch
		{
			List<(IdSetSummary Set, AnySharpObject Owner)> readable => await ListIdSetsAsync(parser, executor, holder, readable),
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal)
		};

	private async ValueTask<CallState> ListIdSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder,
		List<(IdSetSummary Set, AnySharpObject Owner)> readable)
	{
		var names = new CallState(string.Join(' ', readable.Select(entry => entry.Set.Name)));
		if (readable.Count == 0)
		{
			await NotifyService.Notify(executor, $"{holder.Object().Name} has no id sets you control.");
			return names;
		}

		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Set")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Ids")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Belongs to")),
			],
			readable.Select(entry => new[]
				{ entry.Set.Name, entry.Set.Count.ToString("N0", CultureInfo.InvariantCulture), entry.Owner.Object().Name }));
		await NotifyService.Notify(executor, ServerLayout.Build(
			ServerLayout.Panel(MarkupText.Plain($"Id sets on {holder.Object().Name}"), table), 78, parser.HouseLook()));
		return names;
	}
}
