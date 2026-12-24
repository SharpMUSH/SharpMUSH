using System.Text;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>Naming an id set, for <c>@ids</c>, <c>ids()</c> and <c>idscan()</c>: guarded as an attribute of its name is.</summary>
internal static class IdSets
{
	public const string InvalidSetName = "#-1 INVALID SET NAME";

	/// <summary>The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may read it, else why not.</summary>
	public static async ValueTask<Result<IdSetRef>> ReadableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> Named(holder, await Access(parser).ReadablePathAsync(executor, holder, name));

	/// <summary>The set <paramref name="name"/> on <paramref name="holder"/> when <paramref name="executor"/> may change it, else why not.</summary>
	public static async ValueTask<Result<IdSetRef>> WritableAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder, string name)
		=> Named(holder, await Access(parser).WritablePathAsync(executor, holder, name));

	/// <summary>The sets on <paramref name="holder"/> that <paramref name="executor"/> may read.</summary>
	public static async ValueTask<List<IdSetSummary>> ReadableSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder)
		=> await (await parser.ServiceProvider.GetRequiredService<IMediator>()
				.Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
			.ToAsyncEnumerable()
			.Where(async (set, _) => await ReadableAsync(parser, executor, holder, set.Name) is IdSetRef)
			.ToListAsync(ExecutionBudget.CurrentToken);

	private static IAttributePathAccess Access(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<IAttributePathAccess>();

	private static Result<IdSetRef> Named(AnySharpObject holder, Result<string> path) => path switch
	{
		string name when Encoding.UTF8.GetByteCount(name) <= IIdSetStore.MaxNameBytes => new IdSetRef(holder.Object().DBRef, name),
		string => new Error<string>(InvalidSetName),
		Error<string> error => error
	};
}
