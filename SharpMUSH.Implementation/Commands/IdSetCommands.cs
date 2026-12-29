using System.Collections.Immutable;
using System.Globalization;
using MarkupString.Layout;
using SharpMUSH.Configuration;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using static MarkupString.MStringInterpolation;

namespace SharpMUSH.Implementation.Commands;

/// <summary>Whether someone may define or remove a set's name, or why not.</summary>
internal union IdSetDefining(Success, PermissionRefusal, Error<string>);

/// <summary><c>@ids</c> (<c>help @ids</c>): named sets of ids and points on an object, such as the posts a player has read.</summary>
public partial class Commands
{
	/// <summary>The most ranges and boxes <c>@ids</c> shows; <c>ids()</c> writes more.</summary>
	private const int MaxIdsShown = 200;

	/// <summary>The command's value is the number of ids it changed, the ids or set names shown, or the owner a set was given.</summary>
	[SharpCommand(Name = "@IDS", Switches = ["ADD", "REMOVE", "DEFINE", "UNDEFINE", "LIST", "QUIET"],
		Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 0, MaxArgs = 2, ParameterNames = ["object/set", "ids"])]
	public async ValueTask<Option<CallState>> IdSet(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var quiet = parser.CurrentState.Switches.Contains("QUIET");
		return parser.CurrentState.Switches.Where(name => name != "QUIET").ToArray() switch
		{
			["DEFINE"] => await DefineIdSetAsync(parser, executor, quiet),
			["UNDEFINE"] => await UndefineIdSetAsync(parser, executor, quiet),
			["LIST"] => await ListIdSetDefinitionsAsync(parser, executor),
			["ADD"] => await UseIdSetAsync(parser, executor, IdSetChange.Add, changes: true, quiet),
			["REMOVE"] => await UseIdSetAsync(parser, executor, IdSetChange.Remove, changes: true, quiet),
			[] => await UseIdSetAsync(parser, executor, IdSetChange.Replace, parser.CurrentState.ArgumentList.ContainsKey("1"), quiet),
			_ => await IdSetRefusedAsync(executor, "Choose one of /add, /remove, /define, /undefine and /list.", "#-1 CHOOSE ONE OPERATION")
		};
	}

	private async ValueTask<CallState> UseIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, IdSetChange change, bool changes, bool quiet)
	{
		var target = IdSets.Split(PlainArgument(parser, "0"));
		if (target.Object.Length == 0 || (changes && target.Set is null))
			return await IdSetRefusedAsync(executor, "Name the set as <object>/<set>.", IdSets.InvalidSetName);

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, target.Object, holder =>
			target.Set switch
			{
				{ } name when changes => ChangeIdSetAsync(parser, executor, holder, name, change, quiet),
				{ } name => ShowIdSetAsync(parser, executor, holder, name),
				_ => ListIdSetsAsync(parser, executor, holder)
			});
	}

	/// <summary>
	/// An object as <c>examine</c> heads it: its name, with the dbref and flags where <paramref name="viewer"/> may see them.
	/// An object destroyed in the meantime is its name alone.
	/// </summary>
	private async ValueTask<MString> IdSetObjectAsync(IMUSHCodeParser parser, AnySharpObject viewer, AnySharpObject shown)
		=> await IdSets.WhileItExistsAsync(parser, shown, async found => await MessageFormatting.UnparseObjectMStringAsync(
			PermissionService, viewer, found, ConnectionService,
			await new NameFormatter(AttributeService, Configuration).UnparseNameAsync(found, MonikerPlace.Unparse))) is MString heading
				? heading
				: MarkupText.Plain(shown.Object().Name);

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
			Error<string> error => await NoIdSetAsync(executor, name, error)
		};

	/// <summary>Says that a set's name is not one, or that nobody has defined it.</summary>
	private ValueTask<CallState> NoIdSetAsync(AnySharpObject executor, string name, Error<string> error)
		=> IdSetRefusedAsync(executor, error.Value == IdSets.InvalidSetName
			? $"A set's name has no spaces or slashes in it, and is at most {IIdSetStore.MaxNameBytes} bytes."
			: $"No id set named {name} is defined. See help @ids/define.", error.Value);

	/// <summary><c>@ids/define &lt;set&gt;=&lt;owner&gt;</c>: needs <c>ids.admin</c>, and control of the owner and of the one it had.</summary>
	private async ValueTask<CallState> DefineIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, bool quiet)
	{
		var (name, named) = (PlainArgument(parser, "0").Trim().ToUpperInvariant(), PlainArgument(parser, "1").Trim());
		return await DefinableAsync(parser, executor, name) switch
		{
			Success when named.Length == 0 => await IdSetRefusedAsync(executor, "Name the set and its owner as <set>=<object>.", ErrorMessages.Returns.NoMatch),
			Success => await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, named, LocateFlags.All,
				owner => DefineIdSetAsync(parser, executor, name, owner, quiet)),
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await NoIdSetAsync(executor, name, error)
		};
	}

	private async ValueTask<CallState> DefineIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, string name, AnySharpObject owner, bool quiet)
	{
		if (!await PermissionService.Controls(executor, owner)) return await NotifyService.PermissionDeniedNotControlled(executor, owner);
		if (await Mediator.Send(new DefineIdSetCommand(name, owner.Object().DBRef), ExecutionBudget.CurrentToken) is Error<string> error)
			return await IdSetRefusedAsync(executor, "That object is not there any more.", error.Value);

		if (!quiet) await NotifyService.Notify(executor, Format($"Id set {name} is owned by {await IdSetObjectAsync(parser, executor, owner)}."));
		return new CallState(owner.Object().DBRef.ToString());
	}

	/// <summary><c>@ids/undefine &lt;set&gt;</c>: removes the name and the set of that name on every object.</summary>
	private async ValueTask<CallState> UndefineIdSetAsync(IMUSHCodeParser parser, AnySharpObject executor, bool quiet)
	{
		var name = PlainArgument(parser, "0").Trim().ToUpperInvariant();
		return await DefinableAsync(parser, executor, name) switch
		{
			Success => await UndefineIdSetAsync(executor, name, quiet),
			PermissionRefusal refusal => await NotifyService.PermissionDenied(executor, refusal),
			Error<string> error => await NoIdSetAsync(executor, name, error)
		};
	}

	private async ValueTask<CallState> UndefineIdSetAsync(AnySharpObject executor, string name, bool quiet)
	{
		if (!await Mediator.Send(new UndefineIdSetCommand(name), ExecutionBudget.CurrentToken))
			return await NoIdSetAsync(executor, name, new Error<string>(IdSets.NoSuchSet));

		if (!quiet) await NotifyService.Notify(executor, $"Id set {name} is gone, with the ids in it on every object.");
		return new CallState(name);
	}

	/// <summary>Whether <paramref name="executor"/> may define or remove <paramref name="name"/>: one in use is its owner's controllers' to change.</summary>
	private async ValueTask<IdSetDefining> DefinableAsync(IMUSHCodeParser parser, AnySharpObject executor, string name)
	{
		if (!await executor.Can(PortalPermission.IdsAdmin)) return PermissionRefusal.Needs(PortalPermission.IdsAdmin);
		if (!IdSets.IsName(name)) return new Error<string>(IdSets.InvalidSetName);
		return await Mediator.Send(new GetIdSetDefinitionQuery(name), ExecutionBudget.CurrentToken) is IdSetDefinition definition
			&& await IdSets.OwnerAsync(parser, definition) is AnySharpObject owner
			&& await IdSets.WhileItExistsAsync(parser, owner, found => PermissionService.Controls(executor, found)) is false
				? PermissionRefusal.NotControlled(owner)
				: new Success();
	}

	/// <summary><c>@ids/list</c>: the defined sets whose owners <paramref name="executor"/> controls.</summary>
	private async ValueTask<CallState> ListIdSetDefinitionsAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		var readable = await IdSets.ReadableDefinitionsAsync(parser, executor);
		var names = new CallState(string.Join(' ', readable.Select(entry => entry.Name)));
		if (readable.Count == 0)
		{
			await NotifyService.Notify(executor, "No id sets you control are defined.");
			return names;
		}

		var rows = new List<ImmutableArray<Block>>(readable.Count);
		foreach (var entry in readable) rows.Add([new TextBlock(MarkupText.Plain(entry.Name)), new TextBlock(await IdSetObjectAsync(parser, executor, entry.Owner))]);
		var table = ServerLayout.Listing(
			[new TableColumn(MarkupText.Plain("Set")) { Wrap = false }, new TableColumn(MarkupText.Plain("Owner"))], rows);
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Id sets"), table), 78, parser.HouseLook()));
		return names;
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
			Error<string> error => await NoIdSetAsync(executor, name, error)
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
		var readable = await IdSets.ReadableSetsAsync(parser, executor, holder);

		var names = new CallState(string.Join(' ', readable.Select(entry => entry.Set.Name)));
		if (readable.Count == 0)
		{
			await NotifyService.Notify(executor, $"{holder.Object().Name} has no id sets you control.");
			return names;
		}

		var rows = new List<ImmutableArray<Block>>(readable.Count);
		foreach (var entry in readable)
			rows.Add([new TextBlock(MarkupText.Plain(entry.Set.Name)),
				new TextBlock(MarkupText.Plain(entry.Set.Count.ToString("N0", CultureInfo.InvariantCulture))),
				new TextBlock(await IdSetObjectAsync(parser, executor, entry.Owner))]);
		var table = ServerLayout.Listing(
			[
				new TableColumn(MarkupText.Plain("Set")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Ids")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Owner")),
			],
			rows);
		await NotifyService.Notify(executor, ServerLayout.Build(
			ServerLayout.Panel(Format($"Id sets on {await IdSetObjectAsync(parser, executor, holder)}"), table), 78, parser.HouseLook()));
		return names;
	}
}
