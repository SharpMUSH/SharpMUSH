using System.Text;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// Naming an id set, for <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>. One rule guards a set: whoever controls the object it
/// belongs to (<see cref="IIdSetStore.GetIdSetOwnerAsync"/>) may read and change it.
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
	public static ValueTask<Result<IdSetRef>> ReadableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> NamedAsync(parser, holder, name, owner => Permissions(parser).Oversees(executor, owner));

	/// <summary>The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may change it, else why not.</summary>
	public static ValueTask<Result<IdSetRef>> WritableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> NamedAsync(parser, holder, name, owner => Permissions(parser).Controls(executor, owner));

	private static async ValueTask<Result<IdSetRef>> NamedAsync(IMUSHCodeParser parser, AnySharpObject holder, string name,
		Func<AnySharpObject, ValueTask<bool>> controls)
	{
		if (!IsName(name)) return new Error<string>(InvalidSetName);
		if (!await controls(await OwnerAsync(parser, holder, name))) return new Error<string>(ErrorMessages.Returns.PermissionDenied);
		return new IdSetRef(holder.Object().DBRef, name);
	}

	/// <summary>The sets on <paramref name="holder"/> that <paramref name="executor"/> may read, each with the object it belongs to.</summary>
	public static async ValueTask<List<(IdSetSummary Set, AnySharpObject Owner)>> ReadableSetsAsync(IMUSHCodeParser parser,
		AnySharpObject executor, AnySharpObject holder)
		=> await (await Requests(parser).Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
			.ToAsyncEnumerable()
			.Select(async (IdSetSummary set, CancellationToken _) => (Set: set, Owner: await ObjectAsync(parser, set.Owner, holder)))
			.Where(async (entry, _) => await Permissions(parser).Oversees(executor, entry.Owner))
			.ToListAsync(ExecutionBudget.CurrentToken);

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
