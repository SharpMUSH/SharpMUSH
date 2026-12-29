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

/// <summary>A set someone may use, or why not: they do not control its owner, or the name is no set's.</summary>
internal union IdSetAccess(IdSetRef, PermissionRefusal, Error<string>);

/// <summary>
/// Naming an id set, for <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>, and who may use it. One rule guards sets, as it does feeds:
/// a holder of <see cref="PortalPermission.IdsAdmin"/> defines a set's name and the object that owns it, and whoever controls
/// that object uses the sets of that name, on any object.
/// </summary>
internal static class IdSets
{
	public const string InvalidSetName = "#-1 INVALID SET NAME";
	public const string NoSuchSet = "#-1 NO SUCH SET";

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

	private static async ValueTask<IdSetAccess> UsableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name,
		Func<AnySharpObject, ValueTask<bool>> controls)
	{
		if (!IsName(name)) return new Error<string>(InvalidSetName);
		if (await Requests(parser).Send(new GetIdSetDefinitionQuery(name), ExecutionBudget.CurrentToken) is not IdSetDefinition definition)
			return new Error<string>(NoSuchSet);
		// Nobody controls an owner that is gone, so the set waits until it is defined again.
		if (await OwnerAsync(parser, definition) is not AnySharpObject owner) return PermissionRefusal.Needs(PortalPermission.IdsAdmin);
		return await WhileItExistsAsync(parser, owner, controls) switch
		{
			true => new IdSetRef(holder.Object().DBRef, name),
			false => PermissionRefusal.NotControlled(owner),
			NotFound => PermissionRefusal.Needs(PortalPermission.IdsAdmin)
		};
	}

	/// <summary>The sets on <paramref name="holder"/> that <paramref name="executor"/> may read, each with its owner.</summary>
	public static async ValueTask<List<(IdSetSummary Set, AnySharpObject Owner)>> ReadableSetsAsync(IMUSHCodeParser parser,
		AnySharpObject executor, AnySharpObject holder)
	{
		var readable = new List<(IdSetSummary, AnySharpObject)>();
		foreach (var set in await Requests(parser).Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
		{
			if (await Requests(parser).Send(new GetIdSetDefinitionQuery(set.Name), ExecutionBudget.CurrentToken) is IdSetDefinition definition
				&& await ReadableOwnerAsync(parser, executor, definition) is AnySharpObject owner)
			{
				readable.Add((set, owner));
			}
		}

		return readable;
	}

	/// <summary>The set names whose sets <paramref name="executor"/> may read, each with its owner.</summary>
	public static async ValueTask<List<(string Name, AnySharpObject Owner)>> ReadableDefinitionsAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		var readable = new List<(string, AnySharpObject)>();
		foreach (var definition in await Requests(parser).Send(new GetIdSetDefinitionsQuery(), ExecutionBudget.CurrentToken))
		{
			if (await ReadableOwnerAsync(parser, executor, definition) is AnySharpObject owner) readable.Add((definition.Name, owner));
		}

		return readable;
	}

	/// <summary>The owner of a definition's sets when <paramref name="executor"/> may read them, else none.</summary>
	private static async ValueTask<AnyOptionalSharpObject> ReadableOwnerAsync(IMUSHCodeParser parser, AnySharpObject executor, IdSetDefinition definition)
		=> await OwnerAsync(parser, definition) is AnySharpObject owner
			&& await WhileItExistsAsync(parser, owner, found => Permissions(parser).Oversees(executor, found)) is true
				? owner
				: new None();

	/// <summary>The object that owns a definition's sets, or none when it is gone.</summary>
	public static ValueTask<AnyOptionalSharpObject> OwnerAsync(IMUSHCodeParser parser, IdSetDefinition definition)
		=> Requests(parser).Send(new GetObjectNodeQuery(definition.Owner), ExecutionBudget.CurrentToken);

	/// <summary>
	/// What <paramref name="read"/> answers about <paramref name="target"/>, or <see cref="NotFound"/> when the object is destroyed
	/// before it has answered: reading the owner of a destroyed object throws.
	/// </summary>
	public static async ValueTask<Found<T>> WhileItExistsAsync<T>(IMUSHCodeParser parser, AnySharpObject target, Func<AnySharpObject, ValueTask<T>> read)
	{
		try
		{
			return await read(target);
		}
		catch (InvalidOperationException)
		{
			if (await ExistsAsync(parser, target.Object())) throw;
			return new NotFound();
		}
	}

	/// <summary>
	/// Whether an object still has its owner, which a destroyed one loses, and its number has not gone to a new object.
	/// </summary>
	private static async ValueTask<bool> ExistsAsync(IMUSHCodeParser parser, SharpObject target)
		=> await Requests(parser).Send(new GetOwnerOfQuery(target.Key.ToString(), target.Key), ExecutionBudget.CurrentToken) is AnySharpObject
			&& await Requests(parser).Send(new GetObjectNodeQuery(target.DBRef), ExecutionBudget.CurrentToken) is AnySharpObject;

	private static IMediator Requests(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<IMediator>();

	private static IPermissionService Permissions(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<IPermissionService>();
}
