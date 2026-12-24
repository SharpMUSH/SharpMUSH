using System.Globalization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Functions;

/// <summary>The id set functions (<c>help id sets</c>): reading and comparing what <c>@ids</c> keeps.</summary>
public partial class Functions
{
	private const string InvalidSetComparison = "#-1 USE WITH OR WITHOUT";
	private const string InvalidIdOutput = "#-1 INVALID OUTPUT";
	private const string TooManyIdResults = "#-1 TOO MANY RESULTS";

	/// <summary>The most ids, or ranges and boxes, one call writes out.</summary>
	private const int MaxIdsWritten = 10_000;

	/// <summary><c>ids(&lt;object&gt;[/&lt;set&gt;[, &lt;ids&gt;[, &lt;output&gt;]]])</c>: an object's sets, or the ids in one.</summary>
	[SharpFunction(Name = "ids", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object/set", "ids", "output"])]
	public async ValueTask<CallState> Ids(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (HelperFunctions.SplitDbRefAndOptionalAttr(IdArg(parser, 0)) is not { } target)
			return new CallState(IdSets.InvalidSetName);

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, target.Object, async holder =>
			target.Attribute is not { } name
				? await ReadableSetNamesAsync(parser, executor, holder)
				: await IdSets.ReadableAsync(parser, executor, holder, name) switch
				{
					IdSetRef set => await IdScanAsync([set], IdSetFilter.Without, [], IdArg(parser, 1), IdArg(parser, 2)),
					Error<string> error => new CallState(error.Value)
				});
	}

	private async ValueTask<CallState> ReadableSetNamesAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject holder)
	{
		var names = new List<string>();
		foreach (var (name, _) in await Mediator.Send(new GetIdSetsQuery(holder.Object().DBRef), ExecutionBudget.CurrentToken))
		{
			if (await IdSets.ReadableAsync(parser, executor, holder, name) is IdSetRef) names.Add(name);
		}

		return new CallState(string.Join(' ', names));
	}

	/// <summary>
	/// <c>idscan(&lt;sets&gt;, with|without, &lt;sets&gt;[, &lt;ids&gt;[, &lt;output&gt;]])</c>: the ids in any of the first
	/// sets that are, or are not, in any of the second.
	/// </summary>
	[SharpFunction(Name = "idscan", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["sets", "with|without", "sets", "ids", "output"])]
	public async ValueTask<CallState> IdScan(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		IdSetFilter? filter = IdArg(parser, 1).ToLowerInvariant() switch
		{
			"with" => IdSetFilter.With,
			"without" => IdSetFilter.Without,
			_ => null
		};
		if (filter is not { } keep) return new CallState(InvalidSetComparison);

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await ReadableSetsAsync(parser, executor, IdArg(parser, 0)) switch
		{
			List<IdSetRef> sets => await ReadableSetsAsync(parser, executor, IdArg(parser, 2)) switch
			{
				List<IdSetRef> others => await IdScanAsync(sets, keep, others, IdArg(parser, 3), IdArg(parser, 4)),
				Error<string> error => new CallState(error.Value)
			},
			Error<string> error => new CallState(error.Value)
		};
	}

	/// <summary>The sets in a list of <c>&lt;object&gt;/&lt;set&gt;</c>, or the first reason one of them cannot be read.</summary>
	private async ValueTask<Result<List<IdSetRef>>> ReadableSetsAsync(IMUSHCodeParser parser, AnySharpObject executor, string list)
	{
		var sets = new List<IdSetRef>();
		var holders = new Dictionary<string, AnySharpObject>(StringComparer.OrdinalIgnoreCase);
		foreach (var item in list.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (HelperFunctions.SplitDbRefAndOptionalAttr(item) is not { Attribute: { } name } target)
				return new Error<string>(IdSets.InvalidSetName);

			if (!holders.TryGetValue(target.Object, out var holder))
			{
				switch (await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, target.Object))
				{
					case AnySharpObject found:
						holders[target.Object] = holder = found;
						break;
					case Error<CallState> error:
						return new Error<string>(error.Value.Message.ToPlainText());
				}
			}

			switch (await IdSets.ReadableAsync(parser, executor, holder!, name))
			{
				case IdSetRef set:
					sets.Add(set);
					break;
				case Error<string> error:
					return error;
			}
		}

		return sets;
	}

	private async ValueTask<CallState> IdScanAsync(IReadOnlyList<IdSetRef> sets, IdSetFilter filter, IReadOnlyList<IdSetRef> others,
		string ids, string output)
	{
		Func<IdSetScanResult, string>? write = output.ToLowerInvariant() switch
		{
			"" or "ranges" => found => found.Truncated ? TooManyIdResults : IdText.Format(found.Boxes),
			"list" => found => found.Truncated || found.Count > MaxIdsWritten ? TooManyIdResults : IdText.Format(found.Boxes.SelectMany(box => box.Each())),
			"count" => found => found.Count.ToString(CultureInfo.InvariantCulture),
			"first" => found => found.First?.ToString() ?? "",
			"last" => found => found.Last?.ToString() ?? "",
			_ => null
		};
		if (write is null) return new CallState(InvalidIdOutput);

		return IdText.Parse(ids.Length == 0 ? "all" : ids) switch
		{
			IdSelection within => new CallState(write(await Mediator.Send(
				new ScanIdSetsQuery(new IdSetScan(sets, filter, others, within, MaxIdsWritten)), ExecutionBudget.CurrentToken))),
			Error<string> error => new CallState(error.Value)
		};
	}

	private static string IdArg(IMUSHCodeParser parser, int index)
		=> parser.CurrentState.ArgumentList.GetValueOrDefault(index.ToString(CultureInfo.InvariantCulture))?.Message.ToPlainText().Trim() ?? "";
}
