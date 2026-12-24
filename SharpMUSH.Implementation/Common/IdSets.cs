using System.Text;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>A set someone may use, or why not: what they lack, or that the name is not a set's.</summary>
internal union IdSetAccess(IdSetRef, PermissionRefusal, Error<string>);

/// <summary>The sets on an object that someone may read, each with the object it belongs to, or what they lack to read any.</summary>
internal union IdSetListing(List<(IdSetSummary Set, AnySharpObject Owner)>, PermissionRefusal);

/// <summary>
/// Naming an id set, for <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>, and who may use it. <see cref="PortalPermission.IdsAdmin"/>,
/// which wizards hold, uses the sets whose object (<see cref="IIdSetStore.GetIdSetOwnerAsync"/>) the holder controls. A set's own
/// permission (<see cref="PortalPermission.IdSet"/>) uses the sets of that name on every object, and nothing else.
/// </summary>
internal static class IdSets
{
	public const string InvalidSetName = "#-1 INVALID SET NAME";

	/// <summary>
	/// The object and the set name of <c>&lt;object&gt;/&lt;set&gt;</c>, the name upper case, or null when there is no set in it.
	/// </summary>
	public static (string Object, string? Set) Split(string target)
		=> target.IndexOf('/') is var slash and >= 0
			? (target[..slash].Trim(), target[(slash + 1)..].Trim().ToUpperInvariant())
			: (target.Trim(), null);

	/// <summary>Whether a set can have this name: anything without a space, a slash or a control character.</summary>
	public static bool IsName(string name)
		=> name.Length > 0
			&& Encoding.UTF8.GetByteCount(name) <= IIdSetStore.MaxNameBytes
			&& !name.Any(character => character == '/' || char.IsWhiteSpace(character) || char.IsControl(character));

	/// <summary>The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may read it, else why not.</summary>
	public static ValueTask<IdSetAccess> ReadableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> UsableAsync(parser, executor, holder, name, owner => Permissions(parser).Oversees(executor, owner));

	/// <summary>The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may change it, else why not.</summary>
	public static ValueTask<IdSetAccess> WritableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> UsableAsync(parser, executor, holder, name, owner => Permissions(parser).Controls(executor, owner));

	/// <summary>
	/// The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may give it to another object,
	/// else why not. A set's own permission does not reach this far.
	/// </summary>
	public static async ValueTask<IdSetAccess> GivableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
	{
		if (!await executor.Can(PortalPermission.IdsAdmin)) return PermissionRefusal.Needs(PortalPermission.IdsAdmin);
		return IsName(name)
			? await ControlledAsync(parser, holder, name, owner => Permissions(parser).Controls(executor, owner))
			: new Error<string>(InvalidSetName);
	}

	private static async ValueTask<IdSetAccess> UsableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name,
		Func<AnySharpObject, ValueTask<bool>> controls)
	{
		var named = IsName(name);
		if (named && await executor.Can(PortalPermission.IdSet(name))) return new IdSetRef(holder.Object().DBRef, name);
		if (!await executor.Can(PortalPermission.IdsAdmin)) return PermissionRefusal.Needs(Allowing(name));
		return named ? await ControlledAsync(parser, holder, name, controls) : new Error<string>(InvalidSetName);
	}

	private static async ValueTask<IdSetAccess> ControlledAsync(IMUSHCodeParser parser, AnySharpObject holder, string name,
		Func<AnySharpObject, ValueTask<bool>> controls)
	{
		var owner = await OwnerAsync(parser, holder, name);
		return await controls(owner) ? new IdSetRef(holder.Object().DBRef, name) : PermissionRefusal.NotControlled(owner);
	}

	/// <summary>The permissions that let someone use a set: its own is one only when its name can be a permission's.</summary>
	private static string[] Allowing(string name)
		=> CustomPermissions.IsValidName(PortalPermission.IdSet(name))
			? [PortalPermission.IdsAdmin, PortalPermission.IdSet(name)]
			: [PortalPermission.IdsAdmin];

	/// <summary>The sets on <paramref name="holder"/> that <paramref name="executor"/> may read, or what they lack to read any.</summary>
	public static async ValueTask<IdSetListing> ReadableSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder)
	{
		var administers = await executor.Can(PortalPermission.IdsAdmin);
		var readable = await (await Requests(parser).Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
			.ToAsyncEnumerable()
			.Select(async (IdSetSummary set, CancellationToken _) => (Set: set, Owner: await ObjectAsync(parser, set.Owner, holder)))
			.Where(async (entry, _) => await executor.Can(PortalPermission.IdSet(entry.Set.Name))
				|| (administers && await Permissions(parser).Oversees(executor, entry.Owner)))
			.ToListAsync(ExecutionBudget.CurrentToken);
		return administers || readable.Count > 0 ? readable : PermissionRefusal.Needs(PortalPermission.IdsAdmin);
	}

	/// <summary>The object the set <paramref name="name"/> on <paramref name="holder"/> belongs to.</summary>
	public static async ValueTask<AnySharpObject> OwnerAsync(IMUSHCodeParser parser, AnySharpObject holder, string name)
		=> await ObjectAsync(parser,
			await Requests(parser).Send(new GetIdSetOwnerQuery(new IdSetRef(holder.Object().DBRef, name)), ExecutionBudget.CurrentToken), holder);

	/// <summary>The object an owner names, or <paramref name="holder"/> when it is gone.</summary>
	private static async ValueTask<AnySharpObject> ObjectAsync(IMUSHCodeParser parser, DBRef owner, AnySharpObject holder)
	{
		if (owner == holder.Object().DBRef) return holder;
		if (owner.IsAccountHolder())
			return await Requests(parser).Send(new GetAccountHolderQuery(owner), ExecutionBudget.CurrentToken) is SharpAccountHolder account ? account : holder;
		return await Requests(parser).Send(new GetObjectNodeQuery(owner), ExecutionBudget.CurrentToken) is AnySharpObject found ? found : holder;
	}

	private static IMediator Requests(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<IMediator>();

	private static IPermissionService Permissions(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<IPermissionService>();
}
