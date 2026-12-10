using SharpMUSH.Library.Markup;
using MoreLinq.Extensions;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Definitions;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using DotNext;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	[SharpFunction(Name = "elements", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "positions", "delimiter"])]
	public ValueTask<CallState> Elements(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var positionsArg = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 2);
		var sep = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, delimiter);

		var list = MushText.SplitList(delimiter, listArg ?? MarkupText.Empty);

		// fun_elements (src/funlist.c): the positions are answered in the order they were asked for,
		// 1-based with a negative counting from the end, and one that names no element is skipped.
		var picked = new List<MString>();
		var positions = positionsArg.AsSpan();
		foreach (var range in positions.Split(' '))
		{
			if (TryListPosition(parser, positions[range], list.Length, out var index))
			{
				picked.Add(list[index]);
			}
		}

		return ValueTask.FromResult<CallState>(MarkupText.Join(sep, picked));
	}

	/// <summary>
	/// PennMUSH's <c>find_list_position</c> without <c>insert</c> (<c>src/funlist.c:197</c>): a 1-based
	/// position, or a negative one counting back from the end, as a 0-based index into a list of
	/// <paramref name="total"/> items. The position is read by <c>is_integer</c> (<c>:202</c>), so
	/// TINY_MATH and NULL_EQ_ZERO apply to it.
	/// </summary>
	private static bool TryListPosition(IMUSHCodeParser parser, ReadOnlySpan<char> text, int total, out int index)
	{
		index = -1;
		if (!ArgHelpers.TryInteger(parser, text.ToString(), out var position)) return false;
		if (position < 0) position = total + 1 + position;
		if (position < 1 || position > total) return false;
		index = position - 1;
		return true;
	}

	/// <summary>The 0-based indexes named by a space-separated list of positions, see <see cref="TryListPosition"/>.</summary>
	private static HashSet<int> ListPositions(IMUSHCodeParser parser, string positionsArg, int total)
	{
		var indexes = new HashSet<int>();
		var positions = positionsArg.AsSpan();
		foreach (var range in positions.Split(' '))
		{
			if (TryListPosition(parser, positions[range], total, out var index))
			{
				indexes.Add(index);
			}
		}

		return indexes;
	}

	[SharpFunction(Name = "elist", MinArgs = 1, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list", "conjunction", "delim", "osep", "punctuation"])]
	public ValueTask<CallState> SeperatedList(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var space = MarkupText.Space;
		var list = parser.CurrentState.ArgumentsOrdered["0"].Message;
		var conjunction = ArgHelpers.NoParseDefaultNoParseArgument(args, 1, "and");
		var delim = ArgHelpers.Delimiter(args, 2);
		var outSeparator = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, space);
		var punctuation = ArgHelpers.NoParseDefaultNoParseArgument(args, 4, ",");
		var splitList = MushText.SplitList(delim, list);

		if (splitList.Length == 2)
		{
			return ValueTask.FromResult<CallState>(
				MarkupText.Join(outSeparator, [splitList[0], MarkupText.Concat([conjunction, outSeparator, splitList[1]])]));
		}

		if (splitList.Length > 2)
		{
			splitList[^1] = MarkupText.Concat([conjunction, outSeparator, splitList[^1]]);
		}

		return ValueTask.FromResult<CallState>(
			MarkupText.Join(MarkupText.Concat(punctuation, outSeparator), splitList));
	}

	/// <remarks>A fifth argument is TinyMUX's output separator, which defaults to the delimiter.</remarks>
	[SharpFunction(Name = "extract", MinArgs = 1, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list", "start", "length", "delimiter", "osep"])]
	public async ValueTask<CallState> Extract(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		await Task.CompletedTask;

		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var first = ArgHelpers.NoParseDefaultNoParseArgument(args, 1, MushText.One).ToPlainText();
		var length = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, MushText.One).ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 3);

		// fun_extract checks both before splitting the list, with e_ints for either (src/funlist.c:1529-1538).
		if (!ArgHelpers.TryInteger(parser, first, out var firstNumber))
		{
			return new CallState(ErrorMessages.Returns.Integers);
		}

		if (!ArgHelpers.TryInteger(parser, length, out var lengthNumber))
		{
			return new CallState(ErrorMessages.Returns.Integers);
		}

		var extracted = MushList.Extract(delimiter, listArg ?? MarkupText.Empty, firstNumber, lengthNumber);
		return args.Count > 4
			? new CallState(MarkupText.Join(MuxOutputSeparator(args, 4, delimiter),
				MushText.SplitList(delimiter, extracted)))
			: new CallState(extracted);
	}

	[SharpFunction(Name = "filter", MinArgs = 2, MaxArgs = 35, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "delimiter"])]
	public async ValueTask<CallState> Filter(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Space);
		// Arguments after the output separator are RhostMUSH's form, where an empty one is the delimiter.
		var sep = await errors.OutputSeparatorAsync(parser, 3, delim,
			parser.CurrentState.ArgumentList.Count > 4 ? delim : null);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var lambdaResults = await EvaluateLambdaOrApplyForEachItemAsync(parser, executor, rawAttrArg, list, errors,
				extraArguments: ExtraPredicateArguments(parser, 4));
			var filteredItems = list.Zip(lambdaResults, (item, boolResult) => (item, boolResult))
				.Where(pair => pair.boolResult.ToPlainText() == "1")
				.Select(pair => pair.item);
			return errors.Complete(new CallState(MarkupText.Join(sep, filteredItems)));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				await ItemsKeptByAttributeAsync(parser, function, list, errors, result => result.ToPlainText() == "1")))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	// (attribute, list, delimiter, outsep) — arg 0 is the boolean predicate attribute, read below
	// as Arguments["0"]; matches the helpfile filterbool([<obj>]/<attr>, <list>[, <delim>[, <osep>]]).
	// These names drive the LSP's inlay hints, so a wrong order mislabels real code.
	[SharpFunction(Name = "filterbool", MinArgs = 2, MaxArgs = 35, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "delimiter", "outsep"])]
	public async ValueTask<CallState> FilterBool(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Space);
		// Arguments after the output separator are RhostMUSH's form, where an empty one is the delimiter.
		var sep = await errors.OutputSeparatorAsync(parser, 3, delim,
			parser.CurrentState.ArgumentList.Count > 4 ? delim : null);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var lambdaResults = await EvaluateLambdaOrApplyForEachItemAsync(parser, executor, rawAttrArg, list, errors,
				extraArguments: ExtraPredicateArguments(parser, 4));
			var filteredItems = list.Zip(lambdaResults, (item, boolResult) => (item, boolResult))
				.Where(pair => pair.boolResult.Truthy(parser))
				.Select(pair => pair.item);

			return errors.Complete(new CallState(MarkupText.Join(sep, filteredItems)));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				await ItemsKeptByAttributeAsync(parser, function, list, errors, result => result.Truthy(parser))))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>
	/// filter() and filterbool() over a fetched attribute: the items whose result passes
	/// <paramref name="keep"/>, in list order. Arguments from position 4 on reach the attribute as
	/// %1, %2, ... beside the item as %0.
	/// </summary>
	private async ValueTask<IEnumerable<MString>> ItemsKeptByAttributeAsync(IMUSHCodeParser parser,
		AttributeFunction function, MString[] list, ListEvaluationErrors errors, Func<MString, bool> keep)
	{
		var results = await CallAttributeForEachItemAsync(parser, function, list, errors, ExtraPredicateArguments(parser, 4));
		return list.Zip(results)
			.Where(pair => keep(pair.Second))
			.Select(pair => pair.First);
	}

	/// <summary>
	/// A predicate's extra arguments: the function's arguments from position <paramref name="first"/>
	/// on, as the registers %1, %2, ...
	/// </summary>
	private static Dictionary<string, CallState> ExtraPredicateArguments(IMUSHCodeParser parser, int first)
	{
		var environmentRegisters = new Dictionary<string, CallState>();
		for (var i = first; i < parser.CurrentState.ArgumentsOrdered.Count; i++)
		{
			environmentRegisters[(i - first + 1).ToString()] = parser.CurrentState.ArgumentsOrdered[i.ToString()];
		}

		return environmentRegisters;
	}

	[SharpFunction(Name = "first", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> FirstInList(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var delim = ArgHelpers.Delimiter(args, 1);
		var listArg = parser.CurrentState.ArgumentList[0].Message;

		return ValueTask.FromResult(new CallState(MushList.First(delim, listArg ?? MarkupText.Empty)));
	}

	[SharpFunction(Name = "firstof", MinArgs = 0, MaxArgs = int.MaxValue, Flags = FunctionFlags.NoParse, ParameterNames = ["object..."])]
	public async ValueTask<CallState> FirstOf(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var args = parser.CurrentState.ArgumentsOrdered;

		// PennMUSH: evaluate each arg in order, return the first truthy one.
		// If none are truthy, return the value of the last arg.
		CallState lastValue = CallState.Empty;
		foreach (var arg in args)
		{
			var parsed = errors.Record(await arg.Value.GetParsedResultAsync());
			lastValue = parsed;
			if (parsed.Truthy(parser))
			{
				return errors.Complete(new CallState(parsed));
			}
		}

		return errors.Complete(lastValue);
	}

	// Argument order is (attr, list, base, delimiter) — matching the helpfile and the indices read
	// below. These names drive the LSP's inlay hints, so a wrong order mislabels real code.
	[SharpFunction(Name = "fold", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "base", "delimiter"])]
	public async ValueTask<CallState> Fold(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var baseCase = parser.CurrentState.ArgumentsOrdered.TryGetValue("2", out var baseCaseArg)
			? baseCaseArg.Message
			: null;
		var delim = await errors.DefaultArgumentAsync(parser, 3, MarkupText.Space);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);

		if (list.Length == 0)
		{
			// Folding nothing into a base case is the base case — the identity every reduce
			// shares (Haskell `foldl f z [] = z`, Python `reduce(f, [], init)`). The base is the
			// answer when there is nothing to combine into it, not merely a seed for a first
			// call, so returning empty here loses the caller's own value. With no base there is
			// genuinely nothing to return.
			// PennMUSH's fun_fold has no empty-list guard: it calls <attr> once with %1 read
			// from an unset slot. That is a defect, not a contract, and is not reproduced.
			return errors.Complete(baseCase is null ? CallState.Empty : new CallState(baseCase));
		}

		MString accumulator;
		var startIndex = 0;
		var iteration = 0;

		if (baseCase != null)
		{
			accumulator = baseCase;
		}
		else
		{
			if (list.Length < 2)
			{
				return errors.Complete(new CallState(list[0]));
			}
			accumulator = list[0];
			startIndex = 1;
		}

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var lambda = AttributeFunction.OfLambda(executor, rawAttrArg, parser.CurrentState.CurrentEvaluation);
			for (var i = startIndex; i < list.Length; i++)
			{
				accumulator = errors.Record(await CallLambdaOrApplyAsync(
					parser,
					executor,
					rawAttrArg,
					lambda,
					new Dictionary<string, CallState>
					{
						{ "0", new CallState(accumulator) },
						{ "1", new CallState(list[i]) },
						{ "2", new CallState(iteration) }
					}));
				iteration++;
			}
			return errors.Complete(new CallState(accumulator));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(
				await FoldByAttributeAsync(parser, function, list, startIndex, accumulator, errors))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>
	/// fold() over a fetched attribute: folds the items from <paramref name="startIndex"/> on into
	/// <paramref name="accumulator"/>, each call seeing the running value as %0, the item as %1 and
	/// the step number as %2, and answers the final value.
	/// </summary>
	private async ValueTask<MString> FoldByAttributeAsync(IMUSHCodeParser parser, AttributeFunction function,
		MString[] list, int startIndex, MString accumulator, ListEvaluationErrors errors)
	{
		var iteration = 0;
		for (var i = startIndex; i < list.Length; i++)
		{
			accumulator = errors.Record(await CallAttributeWithArgumentsAsync(parser, function, new Dictionary<string, CallState>
			{
				["0"] = new CallState(accumulator),
				["1"] = new CallState(list[i]),
				["2"] = new CallState(iteration)
			}));
			iteration++;
		}

		return accumulator;
	}

	/// <summary>
	/// What a list function answers when the player's glob could not finish inside
	/// <see cref="SoftcodeRegex.MatchTimeout"/>. Not an empty list: these are softcode functions, and
	/// "no element matched" and "your pattern could not be evaluated" are different answers.
	/// </summary>
	private static ValueTask<CallState> TimedOut
		=> ValueTask.FromResult(new CallState(ErrorMessages.Returns.RegexpTimeout));

	/// <summary>
	/// The one body behind <c>grab</c>, <c>graball</c>, <c>match</c> and <c>matchall</c>: split the
	/// list, wildcard-match each element, and emit either the element or its one-based position,
	/// either the first hit or every hit. The four differ in nothing else, and their
	/// regular-expression counterparts already share <c>RegGrabInternal(parser, ci, all)</c>.
	/// </summary>
	private static ValueTask<CallState> WildcardScan(IMUSHCodeParser parser, bool all, bool positions)
	{
		var arguments = parser.CurrentState.ArgumentsOrdered;
		var pattern = parser.CurrentState.ArgumentList[1].Message.ToPlainText()!;
		var regex = SoftcodeRegex.Wildcard(pattern);
		// An empty delimiter is a space (delim_check, src/function.c:253-255); an output separator
		// given explicitly is used as it is, even empty (fun_matchall, src/funlist.c:402-407).
		var delimiter = ArgHelpers.Delimiter(arguments, 2);
		if (delimiter.Length == 0) delimiter = MarkupText.Space;
		var outputSeparator = ArgHelpers.NoParseDefaultNoParseArgument(arguments, 3, delimiter);
		var split = MushText.SplitList(delimiter, parser.CurrentState.ArgumentList[0].Message);

		try
		{
			var matched = split
				.Select((item, index) => (item, position: index + 1))
				.Where(pair => regex.IsMatch(pair.item.ToPlainText()))
				.Select(pair => positions ? MarkupText.Plain(pair.position.ToString()) : pair.item);

			// No match is an empty element for grab and a zero position for match, which is what
			// falling out of PennMUSH's loop with the accumulator untouched produces.
			return ValueTask.FromResult<CallState>(all
				? MarkupText.Join(outputSeparator, matched)
				: matched.FirstOrDefault() ?? (positions ? MarkupText.Plain("0") : MarkupText.Empty));
		}
		catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
		{
			return TimedOut;
		}
	}

	[SharpFunction(Name = "grab", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["list", "pattern", "delimiter"])]
	public ValueTask<CallState> Grab(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> WildcardScan(parser, all: false, positions: false);

	[SharpFunction(Name = "graball", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "pattern", "delimiter", "outsep"])]
	public ValueTask<CallState> GrabAll(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> WildcardScan(parser, all: true, positions: false);

	[SharpFunction(Name = "index", MinArgs = 4, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "first", "length"])]
	public ValueTask<CallState> Index(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var delimiter = args["1"].Message;
		var firstArg = args["2"].Message.ToPlainText();
		var lengthArg = args["3"].Message.ToPlainText();

		if (!ArgHelpers.TryInteger(parser, firstArg, out var first))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integer));
		}

		if (!ArgHelpers.TryInteger(parser, lengthArg, out var length))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integer));
		}

		return ValueTask.FromResult(new CallState(IndexItems(listArg, delimiter.Text is "" ? " " : delimiter.Text, first, length)));
	}

	/// <summary>
	/// PennMUSH's <c>fun_index</c>: the text from the start of item <paramref name="first"/> to the end of
	/// item <paramref name="first"/> + <paramref name="length"/> - 1, separators included, with the spaces
	/// round it trimmed. Nothing when either number is below 1.
	/// </summary>
	private static MString IndexItems(MString list, string delimiter, int first, int length)
	{
		var text = list.Text;
		if (first < 1 || length < 1 || text.Length == 0) return MarkupText.Empty;

		var start = 0;
		while (--first > 0)
		{
			var next = text.IndexOf(delimiter, start, StringComparison.Ordinal);
			if (next < 0) return MarkupText.Empty;
			start = next + delimiter.Length;
		}

		while (start < text.Length && text[start] == ' ') start++;
		if (start == text.Length) return MarkupText.Empty;

		// An empty item already starts on its separator, which then counts as one of the items.
		if (string.CompareOrdinal(text, start, delimiter, 0, delimiter.Length) == 0) length--;

		var end = start;
		var cursor = start + 1;
		while (length-- > 0)
		{
			var next = text.IndexOf(delimiter, cursor, StringComparison.Ordinal);
			if (next < 0)
			{
				end = text.Length;
				break;
			}

			end = next;
			cursor = next + delimiter.Length;
		}

		while (end > start && text[end - 1] == ' ') end--;
		return list.Substring(start, end - start);
	}
	[SharpFunction(Name = "iter", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.NoParse, ParameterNames = ["list", "pattern", "delimiter", "output-separator"])]
	public async ValueTask<CallState> Iter(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var listArg = errors.Record(await parser.CurrentState.ArgumentList[0].GetParsedResultAsync());

		var delim = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 3, MarkupText.Space);
		var list = MushText.SplitList(delim, listArg);
		var wrappedIteration = new IterationWrapper<MString>
		{
			Value = MarkupText.Empty, Break = false, NoBreak = false, Iteration = 0,
			Spliced = true, Evaluation = parser.CurrentState.CurrentEvaluation
		};
		var result = new List<MString>();

		var patternArg = parser.CurrentState.ArgumentList[1];

		parser.CurrentState.IterationRegisters.Push(wrappedIteration);

		foreach (var item in list)
		{
			wrappedIteration.Value = item!;
			wrappedIteration.Iteration++;
			var parsed = errors.Record(await patternArg.GetParsedResultAsync());
			result.Add(parsed!);

			if (wrappedIteration.Break)
			{
				break;
			}
		}

		parser.CurrentState.IterationRegisters.TryPop(out _);

		return errors.Complete(new CallState(MarkupText.Join(sep, result)));
	}

	[SharpFunction(Name = "items", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> Items(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var list = parser.CurrentState.ArgumentList[0].Message;
		var delimiter = parser.CurrentState.ArgumentList[1].Message;

		// items() counts the number of delimiter occurrences + 1; this naturally handles null items
		var listStr = list.ToPlainText();
		var delimStr = delimiter.ToPlainText();

		if (string.IsNullOrEmpty(delimStr))
		{
			return ValueTask.FromResult(new CallState(listStr.Length));
		}

		if (ListSeparators.IsMarked(delimiter))
		{
			return ValueTask.FromResult(new CallState(Math.Max(1, ListSeparators.Split(list, delimStr).Length)));
		}

		var count = 1;
		var index = 0;
		while ((index = listStr.IndexOf(delimStr, index, StringComparison.Ordinal)) != -1)
		{
			count++;
			index += delimStr.Length;
		}

		return ValueTask.FromResult(new CallState(count));
	}

	[SharpFunction(Name = "itemize", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "conjunction", "punctuation"])]
	public ValueTask<CallState> Itemize(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var space = MarkupText.Space;
		var list = parser.CurrentState.ArgumentsOrdered["0"].Message;
		var delim = ArgHelpers.Delimiter(args, 1);
		var conjunction = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, "and");
		var punctuation = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, ",");
		var splitList = MushText.SplitList(delim, list);

		if (splitList.Length == 2)
		{
			return ValueTask.FromResult<CallState>(
				MarkupText.Join(space, [splitList[0], MarkupText.Concat([conjunction, space, splitList[1]])]));
		}

		if (splitList.Length > 2)
		{
			splitList[^1] = MarkupText.Concat([conjunction, space, splitList[^1]]);
		}

		return ValueTask.FromResult<CallState>(
			MarkupText.Join(MarkupText.Concat(punctuation, space), splitList));
	}

	[SharpFunction(Name = "last", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> Last(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var delim = ArgHelpers.Delimiter(args, 1);
		var listArg = parser.CurrentState.ArgumentList[0].Message;
		var list = MushText.SplitList(delim, listArg ?? MarkupText.Empty);
		var last = list.LastOrDefault() ?? MarkupText.Empty;

		return ValueTask.FromResult(new CallState(last));
	}

	[SharpFunction(Name = "ldelete", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "position", "delimiter"])]
	public ValueTask<CallState> ListDelete(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var positionsArg = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 2);
		var outputSep = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, delimiter);

		var list = listArg ?? MarkupText.Empty;
		var deleted = ListPositions(parser, positionsArg, MushList.Count(delimiter, list));

		return ValueTask.FromResult<CallState>(MushList.Delete(delimiter, outputSep, list, deleted));
	}

	/// <summary>
	/// map(): the attribute once per item, the item as %0. Arguments from position 4 on reach it as %1,
	/// %2, ..., as RhostMUSH passes them. Without any, %1 is the item's position from 1, as PennMUSH
	/// passes it, unless <c>rhost_map_args</c> is on, when %1 is empty as on RhostMUSH.
	/// </summary>
	[SharpFunction(Name = "map", MinArgs = 2, MaxArgs = 35, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "delimiter", "outsep", "argument..."])]
	public async ValueTask<CallState> Map(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Space);
		var extras = ExtraPredicateArguments(parser, 4);
		// Arguments after the output separator are RhostMUSH's form, where an empty one is a space.
		var sep = await errors.OutputSeparatorAsync(parser, 3, delim, extras.Count > 0 ? MarkupText.Space : null);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);
		var withPosition = extras.Count == 0 && !Configuration.CurrentValue.Compatibility.RhostMapArgs;

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var lambdaResults = await EvaluateLambdaOrApplyForEachItemAsync(parser, executor, rawAttrArg, list, errors,
				withPosition, extras);
			return errors.Complete(new CallState(MarkupText.Join(sep, lambdaResults)));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				await CallAttributeForEachItemAsync(parser, function, list, errors, extras, withPosition)))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	[SharpFunction(Name = "match", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "pattern", "delimiter"])]
	public ValueTask<CallState> Match(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> WildcardScan(parser, all: false, positions: true);

	[SharpFunction(Name = "matchall", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "pattern", "delimiter", "outsep"])]
	public ValueTask<CallState> MatchAll(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> WildcardScan(parser, all: true, positions: true);

	[SharpFunction(Name = "member", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.StripAnsi, ParameterNames = ["list", "element", "delimiter"])]
	public ValueTask<CallState> Member(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var list = args["0"].Message;
		var word = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(parser.CurrentState.ArgumentsOrdered, 2);
		var index = Array.FindIndex(MushText.SplitList(delimiter, list), x => x.Text == word);

		return ValueTask.FromResult<CallState>(index + 1);
	}

	[SharpFunction(Name = "mix", MinArgs = 2, MaxArgs = 35, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list1", "list2", "list-or-delimiter..."])]
	public async ValueTask<CallState> Mix(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var argCount = parser.CurrentState.ArgumentsOrdered.Count;
		MString delimiter;
		var listCount = argCount - 1;

		// With any optional arguments, the last is the delimiter; earlier optional arguments are lists.
		if (argCount > 3)
		{
			delimiter = parser.CurrentState.ArgumentsOrdered[(argCount - 1).ToString()].Message;
			listCount--;
		}
		else
		{
			delimiter = MarkupText.Space;
		}

		var lists = new List<MString[]>();
		var maxLength = 0;
		for (var i = 1; i <= listCount; i++)
		{
			var list = MushText.SplitList(delimiter, parser.CurrentState.ArgumentsOrdered[i.ToString()].Message);
			lists.Add(list);
			maxLength = Math.Max(maxLength, list.Length);
		}

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var result = new List<MString>();
			var lambda = AttributeFunction.OfLambda(executor, rawAttrArg, parser.CurrentState.CurrentEvaluation);
			for (var i = 0; i < maxLength; i++)
			{
				var args = new Dictionary<string, CallState>();
				for (var j = 0; j < lists.Count; j++)
				{
					args[j.ToString()] = new CallState(i < lists[j].Length ? lists[j][i] : MarkupText.Empty);
				}
				result.Add(errors.Record(await CallLambdaOrApplyAsync(parser, executor, rawAttrArg, lambda, args)));
			}
			return errors.Complete(new CallState(MarkupText.Join(delimiter, result)));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(delimiter,
				await MixByAttributeAsync(parser, function, lists, maxLength, errors)))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>
	/// mix() over a fetched attribute: one call per position up to <paramref name="length"/>, each
	/// list's element there as %0, %1, ..., a list that has run out giving an empty one.
	/// </summary>
	private async ValueTask<List<MString>> MixByAttributeAsync(IMUSHCodeParser parser, AttributeFunction function,
		List<MString[]> lists, int length, ListEvaluationErrors errors)
	{
		var attrResult = new List<MString>();
		for (var i = 0; i < length; i++)
		{
			var args = new Dictionary<string, CallState>();
			for (var j = 0; j < lists.Count; j++)
			{
				args[j.ToString()] = new CallState(i < lists[j].Length ? lists[j][i] : MarkupText.Empty);
			}

			attrResult.Add(errors.Record(await CallAttributeWithArgumentsAsync(parser, function, args)));
		}

		return attrResult;
	}

	[SharpFunction(Name = "munge", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list1", "list2", "delimiter", "osep"])]
	public async ValueTask<CallState> Munge(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 3, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 4, delim);

		var list1 = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);
		var list2 = MushText.SplitList(delim, parser.CurrentState.ArgumentList[2].Message);

		// Build args for the transformation call: %0 = whole list1, %1 = delimiter
		var mungeArgs = new Dictionary<string, CallState>
		{
			{ "0", new CallState(MarkupText.Join(delim, list1)) },
			{ "1", new CallState(delim) }
		};

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var transformedList1Str = errors.Record(await AttributeService.EvaluateAttributeFunctionResultAsync(
				parser, executor, rawAttrArg, mungeArgs));
			return errors.Complete(new CallState(MarkupText.Join(sep,
				MungeRearrange(list1, list2, MushText.SplitList(delim, transformedList1Str)))));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep, MungeRearrange(list1, list2,
				MushText.SplitList(delim, await MungeTransformByAttributeAsync(parser, function, mungeArgs, errors)))))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>munge()'s one call of a fetched attribute: the transformation of list1, from <paramref name="mungeArgs"/>.</summary>
	private async ValueTask<MString> MungeTransformByAttributeAsync(IMUSHCodeParser parser, AttributeFunction function,
		Dictionary<string, CallState> mungeArgs, ListEvaluationErrors errors)
	{
		return errors.Record(await CallAttributeWithArgumentsAsync(parser, function, mungeArgs));
	}

	/// <summary>
	/// munge()'s answer: <paramref name="list2"/> rearranged the way the transformation rearranged
	/// <paramref name="list1"/>. Each transformed element takes the list2 element beside the first
	/// list1 element equal to it that no earlier one took, as fun_munge marks used positions, so equal
	/// elements keep their own partners; one that stands for none is dropped.
	/// </summary>
	private static List<MString> MungeRearrange(MString[] list1, MString[] list2, MString[] transformedList1)
	{
		var originals = list1.Take(list2.Length).Select(x => x.ToPlainText()).ToArray();
		var used = new bool[originals.Length];
		var result = new List<MString>();

		foreach (var item in transformedList1.Select(x => x.ToPlainText()))
		{
			var position = Enumerable.Range(0, originals.Length)
				.FirstOrDefault(i => !used[i] && string.Equals(originals[i], item, StringComparison.Ordinal), -1);
			if (position < 0) continue;

			used[position] = true;
			result.Add(list2[position]);
		}

		return result;
	}

	/// <summary>One entry of a namegrab() list: the dbref as the caller spelled it, and the object's name.</summary>
	private sealed record NamedDbRef(string Token, string Name);

	/// <summary>
	/// The objects named by a delimited list of dbrefs, each looked up once, or <c>null</c> when an
	/// entry is not a dbref at all. An entry that names no object is skipped, as fun_namegrab skips
	/// garbage.
	/// </summary>
	private async ValueTask<List<NamedDbRef>?> NamedDbRefs(string list, string delimiter)
	{
		var named = new List<NamedDbRef>();
		foreach (var token in list.Split(delimiter, StringSplitOptions.RemoveEmptyEntries))
		{
			if (HelperFunctions.ParseDbRef(token) is not DBRef dbref)
			{
				return null;
			}

			if (await Mediator.Send(new GetObjectNodeQuery(dbref)) is AnySharpObject item)
			{
				named.Add(new NamedDbRef(token, item.Object().Name));
			}
		}

		return named;
	}

	[SharpFunction(Name = "namegrab", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "pattern", "delimiter"])]
	public async ValueTask<CallState> NameGrab(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var name = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 2).ToPlainText();

		var named = await NamedDbRefs(args["0"].Message.ToPlainText(), delimiter);
		if (named is null)
		{
			return "INVALID DBREF IN LIST";
		}

		// fun_namegrab: an exact name (strcasecmp) beats a partial one.
		var match = named.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? named.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

		return match is null ? CallState.Empty : match.Token;
	}

	[SharpFunction(Name = "namegraball", MinArgs = 2, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "pattern", "delimiter"])]
	public async ValueTask<CallState> NameGrabAll(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var name = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 2).ToPlainText();

		var named = await NamedDbRefs(args["0"].Message.ToPlainText(), delimiter);
		if (named is null)
		{
			return "INVALID DBREF IN LIST";
		}

		var exact = named.Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
		var matches = exact.Count > 0
			? exact
			: named.Where(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();

		// PennMUSH's fun_namegraball separates with the INPUT delimiter, not a space:
		// `if (!first) safe_chr(sep, buff, bp);` (src/funlist.c:1371-1373). With a non-space
		// delimiter the result was not a list in the delimiter the caller asked for.
		return string.Join(delimiter, matches.Select(x => x.Token));
	}

	[SharpFunction(Name = "randextract", MinArgs = 1, MaxArgs = 5, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = ["list", "count", "delim", "type", "osep"])]
	public ValueTask<CallState> RandomExtract(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		// fun_randword answers an empty list with nothing before it reads any other argument
		// (src/funlist.c:1154-1156).
		if (listArg is null || listArg.Text.Length == 0)
		{
			return ValueTask.FromResult(CallState.Empty);
		}

		var countArg = args.TryGetValue("1", out var countValue) ? countValue.Message.ToPlainText() : "1";
		var delimiter = ArgHelpers.Delimiter(args, 2);
		// fun_randword reads only the type's first letter (src/funlist.c:1175-1186).
		var typeArg = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, MarkupText.Plain("R")).ToPlainText() switch
		{
			"" => 'R',
			var type => char.ToUpperInvariant(type[0]),
		};
		var outputSep = ArgHelpers.NoParseDefaultNoParseArgument(args, 4, delimiter);

		// fun_randword: a count that is given must be a strict integer, but an empty one is not checked
		// and reads as 0 (src/funlist.c:1160-1164); a count below 1 then answers nothing (:1165-1167).
		if (countArg.Length > 0 && !ArgHelpers.TryStrictInteger(countArg, out int _))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integer));
		}

		var count = ArgHelpers.ParseInteger(countArg);
		if (count < 1)
		{
			return ValueTask.FromResult(CallState.Empty);
		}

		if (typeArg is not ('L' or 'R' or 'D'))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidType));
		}

		var list = MushText.SplitList(delimiter, listArg ?? MarkupText.Empty);
		if (list.Length == 0)
		{
			return ValueTask.FromResult(CallState.Empty);
		}

		var random = new Random();
		IEnumerable<MString> result;

		if (typeArg == 'L')
		{
			// Linear from random start
			var start = random.Next(list.Length);
			result = list.Skip(start).Take(count);
		}
		else if (typeArg == 'D')
		{
			// Random with duplicates allowed
			result = Enumerable.Range(0, count).Select(_ => list[random.Next(list.Length)]);
		}
		else
		{
			// "R" or default: Random without duplicates
			result = list.OrderBy(_ => random.Next()).Take(count);
		}

		return ValueTask.FromResult<CallState>(MarkupText.Join(outputSep, result));
	}

	[SharpFunction(Name = "randword", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> RandomWord(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var orderedArgs = parser.CurrentState.ArgumentsOrdered;
		var list = orderedArgs["0"].Message;
		var delimiter = ArgHelpers.Delimiter(orderedArgs, 1);
		return ValueTask.FromResult<CallState>(
			MushText.SplitList(delimiter, list).RandomSubset(1).FirstOrDefault() ?? MarkupText.Empty);
	}

	/// <remarks>A fourth argument is TinyMUX's output separator, which defaults to the delimiter.</remarks>
	[SharpFunction(Name = "remove", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "words", "delimiter", "osep"])]
	public ValueTask<CallState> Remove(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var orderedArgs = parser.CurrentState.ArgumentsOrdered;
		var list = parser.CurrentState.ArgumentList[0].Message;
		var words = parser.CurrentState.ArgumentList[1].Message;
		var delimiter = ArgHelpers.Delimiter(orderedArgs, 2);

		var splitList = MushText.SplitList(delimiter, list).ToList();
		var splitWords = MushText.SplitList(delimiter, words);

		foreach (var word in splitWords)
		{
			var text = word.Text;
			var index = splitList.FindIndex(x => x.Text == text);
			if (index != -1)
			{
				splitList.RemoveAt(index);
			}
		}

		return ValueTask.FromResult<CallState>(MarkupText.Join(MuxOutputSeparator(orderedArgs, 3, delimiter), splitList));
	}

	[SharpFunction(Name = "lreplace", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list", "positions", "new-item", "delimiter", "osep"])]
	public ValueTask<CallState> ListReplace(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var positionsArg = args["1"].Message.ToPlainText();
		var newItem = args["2"].Message;
		var delimiter = ArgHelpers.Delimiter(args, 3);
		var outputSep = ArgHelpers.NoParseDefaultNoParseArgument(args, 4, delimiter);

		var list = listArg ?? MarkupText.Empty;
		var replaced = ListPositions(parser, positionsArg, MushList.Count(delimiter, list));

		return ValueTask.FromResult<CallState>(
			MushList.Replace(delimiter, outputSep, list, replaced, newItem ?? MarkupText.Empty));
	}

	[SharpFunction(Name = "rest", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> Rest(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var delim = ArgHelpers.Delimiter(args, 1);

		return ValueTask.FromResult(new CallState(MushList.Rest(delim, parser.CurrentState.ArgumentList[0].Message)));
	}

	[SharpFunction(Name = "revwords", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["list", "delimiter", "output-separator"])]
	public async ValueTask<CallState> ReverseList(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var delim = await errors.DefaultArgumentAsync(parser, 1, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 2, delim);
		var list = MushText.SplitList(delim, errors.Record(await parser.CurrentState.ArgumentList[0].GetParsedResultAsync()));

		return errors.Complete(new CallState(MarkupText.Join(sep, list.Reverse())));
	}

	[SharpFunction(Name = "shuffle", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = ["list", "delimiter"])]
	public ValueTask<CallState> Shuffle(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var delimiter = ArgHelpers.Delimiter(args, 1);
		var sep = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, delimiter);

		var list = MushText.SplitList(delimiter, listArg ?? MarkupText.Empty);
		var shuffled = ShuffleExtension.Shuffle(list);
		var result = MarkupText.Join(sep, shuffled);

		return ValueTask.FromResult<CallState>(result);
	}

	[SharpFunction(Name = "sort", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "sort-type", "delimiter", "outsep"])]
	public async ValueTask<CallState> Sort(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var orderedArgs = parser.CurrentState.ArgumentsOrdered;
		var list = orderedArgs["0"].Message;
		var sortType = ArgHelpers.NoParseDefaultNoParseArgument(orderedArgs, 1, MarkupText.Plain("")).ToPlainText();
		var delimiter = ArgHelpers.NoParseDefaultNoParseArgument(orderedArgs, 2, MarkupText.Space);
		var outputSeparator = ArgHelpers.NoParseDefaultNoParseArgument(orderedArgs, 3, delimiter);
		var listItems = MushText.SplitList(delimiter, list);

		// Without a sort type, mux_collation sorts text the way TinyMUX does: a A b B, not A a b B.
		var sortInformation = sortType.Length == 0 && Compatibility(parser).MuxCollation
			? new ISortService.SortInformation(ISortService.SortType.Collated, MoreLinq.OrderByDirection.Ascending, null)
			: SortService.StringToSortType(sortType);
		var sorted = SortService.Sort(listItems, (x, ct) => ValueTask.FromResult(x.ToPlainText()), parser,
			sortInformation);

		return MarkupText.Join(outputSeparator, await sorted.ToArrayAsync());
	}

	[SharpFunction(Name = "sortby", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "delimiter", "outsep"])]
	public async ValueTask<CallState> SortBy(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 3, delim);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);

		async Task<int> CompareViaLambda(MString a, MString b)
		{
			var result = errors.Record(await AttributeService.EvaluateAttributeFunctionResultAsync(
				parser,
				executor,
				rawAttrArg,
				new Dictionary<string, CallState>
				{
					{ "0", new CallState(a) },
					{ "1", new CallState(b) }
				}));
			// u_comp reads the result with parse_integer (src/sort.c:146).
			return Math.Sign(ArgHelpers.ParseInteger(result.ToPlainText()));
		}

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			return errors.Complete(new CallState(MarkupText.Join(sep, await SortByComparisons(list, CompareViaLambda))));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				await SortByComparisons(list, (a, b) => CompareViaAttributeAsync(parser, function, a, b, errors))))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>
	/// sortby()'s comparison through a fetched attribute: <paramref name="a"/> as %0, <paramref name="b"/>
	/// as %1, and the sign of the integer it answers (0 when it answers none).
	/// </summary>
	private async Task<int> CompareViaAttributeAsync(IMUSHCodeParser parser, AttributeFunction function,
		MString a, MString b, ListEvaluationErrors errors)
	{
		var result = errors.Record(await CallAttributeWithArgumentsAsync(parser, function, new Dictionary<string, CallState>
		{
			["0"] = new CallState(a),
			["1"] = new CallState(b)
		})).ToPlainText();
		// u_comp reads the result with parse_integer (src/sort.c:146).
		return Math.Sign(ArgHelpers.ParseInteger(result));
	}

	/// <summary>
	/// sortby()'s order: a stable top-down merge sort, so about n log n comparisons, and items the
	/// comparator calls equal keep list order. PennMUSH's fun_sortby (funlist.c) sorts with
	/// sane_qsort (sort.c), a quicksort that is not stable; for a consistent comparator both give the
	/// same order apart from equal items.
	/// </summary>
	/// <remarks>
	/// Comparisons run one at a time, in a fixed order. Every comparison shares the evaluation's call
	/// counters and recursion-depth dictionary, which are not thread-safe: running items concurrently
	/// corrupted that dictionary, and the throw surfaced as an empty, errored sortby() (GRA-39). It also
	/// made a comparator's side effects run in no fixed order.
	/// </remarks>
	private static async Task<MString[]> SortByComparisons(MString[] list,
		Func<MString, MString, Task<int>> compare)
	{
		var items = list.ToArray();
		var scratch = new MString[items.Length];
		await MergeSort(0, items.Length);
		return items;

		async Task MergeSort(int from, int to)
		{
			if (to - from < 2) return;

			var middle = (from + to) / 2;
			await MergeSort(from, middle);
			await MergeSort(middle, to);

			var left = from;
			var right = middle;
			var next = from;
			while (left < middle && right < to)
			{
				// Only a right item that sorts strictly before the left one goes first; that keeps it stable.
				scratch[next++] = await compare(items[left], items[right]) > 0 ? items[right++] : items[left++];
			}

			Array.Copy(items, left, scratch, next, middle - left);
			next += middle - left;
			Array.Copy(items, right, scratch, next, to - right);
			Array.Copy(scratch, from, items, from, to - from);
		}
	}

	[SharpFunction(Name = "sortkey", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "sort-type", "delimiter", "osep"])]
	public async ValueTask<CallState> SortKey(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var sortType = await errors.DefaultArgumentAsync(parser, 2, MarkupText.Plain(""));
		var delim = await errors.DefaultArgumentAsync(parser, 3, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 4, delim);

		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var lambdaKeys = await EvaluateLambdaOrApplyForEachItemAsync(parser, executor, rawAttrArg, list, errors);
			return errors.Complete(new CallState(MarkupText.Join(sep, SortedByKeys(list, lambdaKeys, sortType))));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				SortedByKeys(list, await CallAttributeForEachItemAsync(parser, function, list, errors), sortType)))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>sortkey()'s order: <paramref name="list"/> sorted by each item's key, as <paramref name="sortType"/> compares them.</summary>
	private static IEnumerable<MString> SortedByKeys(MString[] list, List<MString> keyResults, MString sortType)
	{
		var keys = keyResults.Select(key => key.ToPlainText()).ToList();
		var indexes = Enumerable.Range(0, list.Length);
		// A leading - reverses the order, as it does for sort() (help sorting).
		var type = sortType.ToPlainText().ToLower();
		var descending = type.StartsWith('-');
		var sortedIndexes = (descending ? type[1..] : type) switch
		{
			// gen_num: a numeric key is parse_integer of its text (src/sort.c:346-349).
			"n" => Ordered(i => ArgHelpers.ParseInteger(keys[i])),
			"f" => Ordered(i => double.TryParse(keys[i], out var f) ? f : 0.0),
			"i" => Ordered(i => keys[i], StringComparer.OrdinalIgnoreCase),
			// keep: the list as it came, whatever the keys.
			"keep" => descending ? indexes.Reverse() : indexes,
			_ => Ordered(i => keys[i])
		};

		return sortedIndexes.Select(i => list[i]);

		IEnumerable<int> Ordered<TKey>(Func<int, TKey> key, IComparer<TKey>? comparer = null)
			=> descending ? indexes.OrderByDescending(key, comparer) : indexes.OrderBy(key, comparer);
	}

	/// <summary>
	/// PennMUSH's <c>fun_splice</c> (<c>src/funlist.c:1973</c>): each word of the first list that equals
	/// <c>word</c>, compared without markup and case-sensitively, is replaced by the word at the same
	/// position in the second list. A fifth argument, as TinyMUX takes it, is the output separator.
	/// </summary>
	[SharpFunction(Name = "splice", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list1", "list2", "word", "delimiter", "osep"])]
	public ValueTask<CallState> Splice(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var list2Arg = args["1"].Message;
		var wordArg = args["2"].Message;
		var delimiter = ArgHelpers.Delimiter(args, 3);

		var word = wordArg.ToPlainText();
		if (word.Length == 0)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.NeedAWord));
		}

		if (MushList.Count(delimiter, MarkupText.Plain(word)) != 1)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.TooManyWords));
		}

		var list = MushText.SplitList(delimiter, listArg);
		var list2 = MushText.SplitList(delimiter, list2Arg);

		if (list.Length != list2.Length)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.NumberOfWordsMustBeEqual));
		}

		var spliced = list.Select((item, index)
			=> string.Equals(item.ToPlainText(), word, StringComparison.Ordinal) ? list2[index] : item);

		return ValueTask.FromResult(new CallState(MarkupText.Join(MuxOutputSeparator(args, 4, delimiter), spliced)));
	}

	// (attribute, list, step, delimiter, outsep) — arg 0 is the attribute, arg 2 the group size,
	// matching the helpfile step([<obj>/]<attr>, <list>, <step>[, <delim>[, <osep>]]). The previous
	// names (start, end, increment, expression) were copied from an unrelated numeric-range function
	// and mislabelled every argument in the LSP's inlay hints.
	[SharpFunction(Name = "step", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "step", "delimiter", "outsep"])]
	public async ValueTask<CallState> Step(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var stepArg = parser.CurrentState.ArgumentList[2].Message.ToPlainText();
		if (!ArgHelpers.TryInteger(parser, stepArg, out var step) || step < 1 || step > 30)
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		return await StepAsync(parser, Enumerable.Range(0, step).Select(position => position.ToString()).ToArray());
	}

	/// <summary>
	/// <c>stepargs([&lt;obj&gt;/]&lt;attr&gt;, &lt;list&gt;, &lt;names&gt;[, &lt;delim&gt;[, &lt;osep&gt;]])</c>: step() that
	/// takes as many items at a time as <c>&lt;names&gt;</c> has words and passes each under its name, read
	/// as <c>%&lt;name&gt;</c>. A short last run leaves its last names unset.
	/// </summary>
	[SharpFunction(Name = "stepargs", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["attribute", "list", "names", "delimiter", "outsep"])]
	public async ValueTask<CallState> StepArguments(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var names = parser.CurrentState.ArgumentList[2].Message.ToPlainText()
			.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (names.Length is 0 or > 30 || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length
			|| names.Select((name, position) => (name, position)).Any(pair => pair.name.All(char.IsAsciiDigit) && pair.name.TrimStart('0') != (pair.position == 0 ? "" : pair.position.ToString())))
		{
			return new CallState(ErrorMessages.Returns.BadArgumentName);
		}

		return await StepAsync(parser, names);
	}

	/// <summary>
	/// step() and stepargs(): one call of the attribute per run of <paramref name="names"/>.Length items,
	/// each item passed under the name in its place (the last run may be shorter).
	/// </summary>
	private async ValueTask<CallState> StepAsync(IMUSHCodeParser parser, string[] names)
	{
		var errors = new ListEvaluationErrors();
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rawAttrArg = parser.CurrentState.ArgumentList[0].Message;
		var rawAttrStr = rawAttrArg.ToPlainText();

		var delim = await errors.DefaultArgumentAsync(parser, 3, MarkupText.Space);
		var sep = await errors.OutputSeparatorAsync(parser, 4, delim);
		var list = MushText.SplitList(delim, parser.CurrentState.ArgumentList[1].Message);
		var runs = list.Chunk(names.Length).Select(run =>
		{
			var arguments = new Dictionary<string, CallState>(StringComparer.OrdinalIgnoreCase);
			foreach (var (item, position) in run.Select((item, position) => (item, position)))
			{
				var value = new CallState(item);
				arguments[position.ToString()] = value;
				var name = names[position];
				if (name.All(char.IsAsciiDigit)) name = position.ToString();
				arguments[name] = value;
			}
			return arguments;
		}).ToList();

		if (HelperFunctions.IsLambdaOrApply(rawAttrStr))
		{
			var result = new List<MString>();
			var lambda = AttributeFunction.OfLambda(executor, rawAttrArg, parser.CurrentState.CurrentEvaluation);
			foreach (var args in runs)
			{
				result.Add(errors.Record(await CallLambdaOrApplyAsync(parser, executor, rawAttrArg, lambda, args)));
			}
			return errors.Complete(new CallState(MarkupText.Join(sep, result)));
		}

		return await AttributeService.FetchAttributeFunctionAsync(parser, executor, rawAttrStr) switch
		{
			AttributeFunction function => errors.Complete(new CallState(MarkupText.Join(sep,
				await StepByAttributeAsync(parser, function, runs, errors)))),
			CallState refusal => errors.Complete(refusal),
		};
	}

	/// <summary>step() over a fetched attribute: one call per run of arguments.</summary>
	private async ValueTask<List<MString>> StepByAttributeAsync(IMUSHCodeParser parser, AttributeFunction function,
		List<Dictionary<string, CallState>> runs, ListEvaluationErrors errors)
	{
		var attrResult = new List<MString>();
		foreach (var args in runs)
		{
			attrResult.Add(errors.Record(await CallAttributeWithArgumentsAsync(parser, function, args)));
		}

		return attrResult;
	}

	/// <summary>
	/// PennMUSH <c>strfirstof()</c>: the first argument that evaluates to a non-empty string, or the
	/// last argument when none does. NoParse only defers evaluation — the value handed back is the
	/// EVALUATED one, never the source text. Returning the raw text instead
	/// (<c>strfirstof(add(1,1),7)</c> answering <c>add(1,1)</c>) is what
	/// <c>fun_strfirstof</c> in <c>src/funmisc.c</c> never does, and it broke every caller that wrote
	/// <c>strfirstof(r(page,args),1)</c> — the unevaluated text carries a comma, which then split the
	/// argument list of whatever consumed it.
	/// </summary>
	[SharpFunction(Name = "strfirstof", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.NoParse, ParameterNames = ["expression...", "default"])]
	public async ValueTask<CallState> StringFirstOf(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		var argsArray = parser.CurrentState.ArgumentsOrdered.ToArray();

		for (var i = 0; i < argsArray.Length - 1; i++)
		{
			var parsed = errors.Record(await argsArray[i].Value.GetParsedResultAsync());
			if (!string.IsNullOrEmpty(parsed?.ToPlainText()))
			{
				return errors.Complete(new CallState(parsed));
			}
		}

		return errors.Complete(new CallState(errors.Record(await argsArray[^1].Value.GetParsedResultAsync())));
	}

	/// <summary>
	/// The non-empty candidates joined by the trailing delimiter.
	/// </summary>
	/// <remarks>
	/// <c>FN_NOPARSE</c> in PennMUSH (<c>{"STRALLOF", fun_allof, 2, INT_MAX, FN_NOPARSE}</c>,
	/// <c>src/function.c:765</c>): <c>do_whichof</c> parses the trailing delimiter before any
	/// candidate (<c>src/funmisc.c:1405-1413</c>), so a side effect written there is visible to
	/// every candidate. It is registered <c>NoParse</c> for that reason: a <c>Regular</c> function has
	/// its arguments evaluated left to right before it runs, which would run the candidates first.
	///
	/// <para>This is <see cref="AllOf"/> with PennMUSH's <c>isbool</c> flag off — one C function
	/// serves both, differing only in whether a candidate counts because it is true or because it
	/// is non-empty, so both names run the one shared body.</para>
	/// </remarks>
	[SharpFunction(Name = "strallof", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.NoParse, ParameterNames = ["expression..."])]
	public ValueTask<CallState> StringAllOf(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> WhichOfAllAsync(parser, isBool: false);

	/// <summary>
	/// The list laid out in columns.
	/// </summary>
	/// <remarks>
	/// <c>fun_table</c> (<c>src/funlist.c:2440</c>) clamps every width rather than refusing one: a
	/// field width below 1 becomes 1 (<c>:2483-2484</c>), a line length below 2 becomes 2
	/// (<c>:2470-2471</c>), and a field width at or above the line length becomes
	/// <c>line_length - 1</c> (<c>:2488-2489</c>).
	///
	/// <para>The packing is incremental (<c>:2533-2544</c>) rather than a column count: the width of
	/// each field is added to the running column before the wrap test, and the output separator is
	/// charged to the line only when one is actually written — which is why the separator can push a
	/// line past <c>&lt;line length&gt;</c> by its own width but never causes the wrap itself. A
	/// column count derived from <c>line / field</c> gets the same answer only while the separator is
	/// one character and divides evenly.</para>
	///
	/// <para>A sixth argument, as TinyMUX takes it, fills each field in place of spaces.</para>
	/// </remarks>
	[SharpFunction(Name = "table", MinArgs = 1, MaxArgs = 6, Flags = FunctionFlags.Regular, ParameterNames = ["list", "field width", "line length", "delimiter", "osep", "fill"])]
	public async ValueTask<CallState> Table(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		await ValueTask.CompletedTask;

		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var fieldWidthArg = ArgHelpers.NoParseDefaultNoParseArgument(args, 1, "10").ToPlainText();
		var lineWidthArg = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, "78").ToPlainText();
		var delimiterArg = ArgHelpers.Delimiter(args, 3);
		var separatorArg = ArgHelpers.NoParseDefaultNoParseArgument(args, 4, " ");
		var fillArg = ArgHelpers.NoParseDefaultNoParseArgument(args, 5, MarkupText.Space);
		var fieldAlignment = "<";

		if (fieldWidthArg.StartsWith('<') || fieldWidthArg.StartsWith('>') || fieldWidthArg.StartsWith('-'))
		{
			fieldAlignment = fieldWidthArg[..1];
			fieldWidthArg = fieldWidthArg[1..];
		}

		if (!ArgHelpers.TryInteger(parser, fieldWidthArg, out var fieldWidth))
		{
			return new CallState(ErrorMessages.Returns.InvalidFieldWidth);
		}

		if (!ArgHelpers.TryInteger(parser, lineWidthArg, out var lineWidth))
		{
			return new CallState(ErrorMessages.Returns.InvalidLineWidth);
		}

		if (lineWidth < 2) lineWidth = 2;
		fieldWidth = Math.Clamp(fieldWidth, 1, PennBufferLength - 1);
		if (fieldWidth >= lineWidth) fieldWidth = lineWidth - 1;

		// Alignment rather than PadType: PadType names the side the *fill* lands on, which is the
		// opposite of the side the text lands on, and this read the two the wrong way round.
		var field = new ColumnFormat
		{
			Width = fieldWidth,
			Fill = fillArg.Length == 0 ? MarkupText.Space : fillArg,
			Alignment = fieldAlignment switch
			{
				">" => Alignment.Right,
				"-" => Alignment.Center,
				_ => Alignment.Left,
			},
		};

		var cells = MushText.SplitList(delimiterArg, listArg ?? MarkupText.Empty)
			.Select(x => x.FormatColumn(field)[0])
			.ToList();

		if (cells.Count == 0)
		{
			return new CallState(MarkupText.Empty);
		}

		var separatorWidth = separatorArg.Length;
		var packed = new List<MString> { cells[0] };
		var column = fieldWidth;

		foreach (var cell in cells.Skip(1))
		{
			column += fieldWidth;
			if (column > lineWidth)
			{
				packed.Add(MarkupText.NewLine);
				column = fieldWidth;
			}
			else if (separatorWidth > 0)
			{
				packed.Add(separatorArg);
				column += separatorWidth;
			}

			packed.Add(cell);
		}

		// The packing is by column width, so the result is laid out by its own spacing. See align().
		return new CallState(MarkupText.Preformatted(MarkupText.Join(MarkupText.Empty, packed)));
	}

	/// <summary>
	/// PennMUSH's <c>BUFFER_LEN</c>, which is what <c>fun_table</c> caps a field width against
	/// (<c>src/funlist.c:2485-2486</c>) before the line-length clamp narrows it further.
	/// </summary>
	private const int PennBufferLength = 8192;

	[SharpFunction(Name = "unique", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["list", "sort-type", "delimiter", "osep"])]
	public ValueTask<CallState> DistinctAndSort(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var sortType = ArgHelpers.NoParseDefaultNoParseArgument(args, 1, MarkupText.Plain(""));
		var delimiter = ArgHelpers.Delimiter(args, 2);
		var outputSep = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, delimiter);

		var list = MushText.SplitList(delimiter, listArg ?? MarkupText.Empty);
		var sortTypeStr = sortType.ToPlainText().ToLower();

		// Consecutive duplicates collapse, compared the way the sort type compares.
		static bool SameItem(string sortType, string current, string previous) => sortType switch
		{
			"f" => double.TryParse(current, out var c) && double.TryParse(previous, out var p) && Math.Abs(c - p) < 0.0000001,
			// Numeric items compare as gen_num reads them, by parse_integer (src/sort.c:346-349).
			"n" => ArgHelpers.ParseInteger(current) == ArgHelpers.ParseInteger(previous),
			_ => current == previous
		};

		// keep: every repeat goes, wherever it is, and the rest stay where they first appear (reversed under -keep).
		if (sortTypeStr is "keep" or "-keep")
		{
			var comparer = SortService.GetEqualityComparer(SortService.StringToSortType(sortTypeStr));
			var kept = Enumerable.DistinctBy(list, item => item.ToPlainText(), comparer).ToList();
			return ValueTask.FromResult<CallState>(MarkupText.Join(outputSep, sortTypeStr == "-keep" ? Enumerable.Reverse(kept) : kept));
		}

		var result = list.Where((item, i) => i == 0 || !SameItem(sortTypeStr, item.Text, list[i - 1].Text));

		return ValueTask.FromResult<CallState>(MarkupText.Join(outputSep, result));
	}

	[SharpFunction(Name = "wordpos", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["list", "number", "delimiter"])]
	public ValueTask<CallState> WordPosition(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var list = args["0"].Message;
		var numberArg = args["1"].Message.ToPlainText();
		var delimiter = ArgHelpers.Delimiter(args, 2);

		if (!ArgHelpers.TryInteger(parser, numberArg, out var number))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.PositiveInteger));
		}

		if (number < 1 || number > list.Length)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WordNumberOutOfRange));
		}

		// fun_wordpos (src/funlist.c) walks the words in place and stops at the first one that ends past
		// the character, so a delimiter belongs to the word after it: wordpos(foo bar baz, 5) is 2. A
		// space delimiter merges its runs, every other delimiter counts an empty word between two of
		// its own, which is what SplitList does with the items. A marked delimiter splits only where it
		// is marked, and keeps its empty items even when it is a space.
		var target = number - 1;
		var word = 1;
		var mergesRuns = delimiter.Text == " " && !ListSeparators.IsMarked(delimiter);
		var offset = 0;
		foreach (var item in MushText.Split(delimiter, list))
		{
			var end = offset + item.Length;
			offset = end + delimiter.Length;
			if (mergesRuns && item.Length == 0) continue;
			if (target < end) break;
			word++;
		}

		return ValueTask.FromResult(new CallState(word));
	}

	[SharpFunction(Name = "words", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["string", "delimiter"])]
	public async ValueTask<CallState> ListCount(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var errors = new ListEvaluationErrors();
		// Argument indexes are 0-based, and words() takes two arguments: the delimiter is 1. Reading
		// it from 2 meant a delimiter was never seen and words(a|b|c,|) always counted space-separated
		// words.
		var delim = await errors.DefaultArgumentAsync(parser, 1, MarkupText.Space);
		var count = MushList.Count(delim, errors.Record(await parser.CurrentState.ArgumentList[0].GetParsedResultAsync()));

		return errors.Complete(new CallState(count.ToString()));
	}

	/// <summary><c>linsert()</c>, and PennMUSH's <c>insert()</c>, an alias of it.</summary>
	/// <remarks>A fifth argument is TinyMUX's output separator, which defaults to the delimiter.</remarks>
	[SharpFunction(Name = "linsert", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list", "position", "new-item", "delim", "osep"])]
	[SharpFunction(Name = "INSERT", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list", "position", "new-item", "delim", "osep"])]
	public async ValueTask<CallState> ListInsert(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		await Task.CompletedTask;

		var args = parser.CurrentState.ArgumentsOrdered;
		var listArg = args["0"].Message;
		var positionArg = args["1"].Message.ToPlainText();
		var newItemArg = args["2"].Message;
		var delimiter = ArgHelpers.Delimiter(args, 3);

		// fun_insert (src/funlist.c:1819) asks find_list_position, which answers -1 for a position
		// is_integer refuses (:202); the list then comes back as it was (:1820) rather than an error.
		if (!ArgHelpers.TryInteger(parser, positionArg, out var position))
		{
			return new CallState(listArg);
		}

		var list = listArg ?? MarkupText.Empty;
		var count = MushList.Count(delimiter, list);

		// PennMUSH find_list_position logic with insert=true
		int insertIndex;
		if (position < 0)
		{
			// Negative: convert to positive 1-indexed from end
			// i = (total + 1) - abs(position)
			var i = (count + 1) - Math.Abs(position);
			if (i < 1 || i > count)
			{
				// Special case: inserting into an empty list
				if (count == 0 && (i == 0 || i == 1))
				{
					insertIndex = 0; // Will insert as first (only) element
				}
				else
				{
					// Out of range: return original list unchanged
					return new CallState(listArg);
				}
			}
			else
			{
				// insert && negative: return i + 1 (1-indexed), then subtract 1 for 0-indexed
				insertIndex = i; // i+1-1 = i
			}
		}
		else if (position > 0)
		{
			if (position > count)
			{
				// Special case: inserting into an empty list. TinyMUX's five-argument form also appends at count + 1.
				if ((count == 0 && position == 1) || (args.Count > 4 && position == count + 1))
				{
					insertIndex = count;
				}
				else
				{
					// Out of range: return original list unchanged
					return new CallState(listArg);
				}
			}
			else
			{
				// Convert 1-indexed to 0-indexed: insert BEFORE this position
				insertIndex = position - 1;
			}
		}
		else
		{
			// Position 0: return original list unchanged (no-op per PennMUSH)
			return new CallState(listArg);
		}

		return new CallState(
			MushList.Insert(delimiter, MuxOutputSeparator(args, 4, delimiter), list, insertIndex, newItemArg ?? MarkupText.Empty));
	}

	/// <summary>
	/// The output separator TinyMUX's extra argument gives extract(), insert() and remove(): the delimiter when it
	/// is left out, and nothing for TinyMUX's null separator <c>@@</c>.
	/// </summary>
	private static MString MuxOutputSeparator(OrderedArguments args, int index, MString delimiter)
		=> ArgHelpers.NoParseDefaultNoParseArgument(args, index, delimiter) is var separator && separator.ToPlainText() == "@@"
			? MarkupText.Empty
			: separator;

	[SharpFunction(Name = "setunion", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list1", "list2", "delimiter", "sort-type", "osep"])]
	public ValueTask<CallState> SetUnion(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> SetManipulationAsync(parser, onlyInFirst: true, onlyInSecond: true, inBoth: true);

	[SharpFunction(Name = "setdiff", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list1", "list2", "delimiter", "sort-type", "osep"])]
	public ValueTask<CallState> SetDifference(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> SetManipulationAsync(parser, onlyInFirst: true, onlyInSecond: false, inBoth: false);

	[SharpFunction(Name = "setinter", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list1", "list2", "delimiter", "sort-type", "osep"])]
	public ValueTask<CallState> SetIntersection(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> SetManipulationAsync(parser, onlyInFirst: false, onlyInSecond: false, inBoth: true);

	[SharpFunction(Name = "setsymdiff", MinArgs = 2, MaxArgs = 5, Flags = FunctionFlags.Regular, ParameterNames = ["list1", "list2", "delimiter", "sort-type", "osep"])]
	public ValueTask<CallState> SetSymmetricalDifference(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> SetManipulationAsync(parser, onlyInFirst: true, onlyInSecond: true, inBoth: false);

	/// <summary>
	/// The body of setunion/setdiff/setinter/setsymdiff, PennMUSH's fun_setmanip
	/// (src/funlist.c): which items survive is chosen by whether they are only in the
	/// first list, only in the second, or in both.
	/// </summary>
	private async ValueTask<CallState> SetManipulationAsync(IMUSHCodeParser parser,
		bool onlyInFirst, bool onlyInSecond, bool inBoth)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var list1 = args["0"].Message;
		var list2 = args["1"].Message;

		// PennMUSH: no lists, no work.
		if (list1.Length == 0 && list2.Length == 0)
		{
			return CallState.Empty;
		}

		// Unlike PennMUSH, a delimiter may be longer than one character.
		var delimiter = ArgHelpers.Delimiter(args, 2);
		if (delimiter.Length == 0)
		{
			delimiter = MarkupText.Space;
		}

		// PennMUSH: with four arguments a non-empty fourth is the sort type, whatever it says, and an
		// empty one is the output separator. With five, the fourth is the sort type and the fifth the
		// separator, unless the fourth is text that names no sort type and the fifth names one: that is
		// TinyMUX's order (list1, list2, delimiter, separator, sort type), which mux_arguments always reads.
		var fourth = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, MarkupText.Empty);
		var fifth = ArgHelpers.NoParseDefaultNoParseArgument(args, 4, MarkupText.Empty);
		var muxOrder = Configuration.CurrentValue.Compatibility.MuxArguments;
		var (sortType, outputSeparator) = args.Count switch
		{
			4 or 5 when muxOrder => (fifth.ToPlainText(), MuxOutputSeparator(args, 3, delimiter)),
			4 when fourth.Length == 0 => (string.Empty, MarkupText.Empty),
			4 => (fourth.ToPlainText(), delimiter),
			5 when fourth.Length > 0 && !SortService.IsSortType(fourth.ToPlainText())
				&& SortService.IsSortType(fifth.ToPlainText()) => (fifth.ToPlainText(), fourth),
			5 => (fourth.ToPlainText(), args["4"].Message),
			_ => (string.Empty, delimiter)
		};
		if (sortType.Length == 0)
		{
			sortType = "m";
		}

		var aList1 = MushText.SplitList(delimiter, list1);
		var aList2 = MushText.SplitList(delimiter, list2);

		var sortTypeType = SortService.StringToSortType(sortType);
		var comparer = SortService.GetEqualityComparer(sortTypeType);
		var set1 = new HashSet<string>(aList1.Select(x => x.ToPlainText()), comparer);
		var set2 = new HashSet<string>(aList2.Select(x => x.ToPlainText()), comparer);

		var kept = aList1.Where(x => set2.Contains(x.ToPlainText()) ? inBoth : onlyInFirst)
			.Concat(aList2.Where(x => !set1.Contains(x.ToPlainText()) && onlyInSecond));

		var sorted = SortService.Sort(Enumerable.DistinctBy(kept, x => x.ToPlainText(), comparer),
			(x, ct) => ValueTask.FromResult(x.ToPlainText()), parser, sortTypeType);

		return new CallState(MarkupText.Join(outputSeparator, await sorted.ToArrayAsync()));
	}

	/// <summary>
	/// Evaluates a #lambda or #apply expression for each item in a list, the item as %0 and, when
	/// <paramref name="withPosition"/>, its position from 1 as %1, as map() passes them;
	/// <paramref name="extraArguments"/>, when given, follow as %1, %2, ...
	/// A #lambda is resolved once, and each item is one call of it.
	/// </summary>
	private async ValueTask<List<MString>> EvaluateLambdaOrApplyForEachItemAsync(
		IMUSHCodeParser parser,
		AnySharpObject executor,
		MString rawAttrArg,
		MString[] list,
		ListEvaluationErrors errors,
		bool withPosition = false,
		Dictionary<string, CallState>? extraArguments = null)
	{
		var results = new List<MString>(list.Length);
		var lambda = AttributeFunction.OfLambda(executor, rawAttrArg, parser.CurrentState.CurrentEvaluation);
		for (var position = 0; position < list.Length; position++)
		{
			var item = list[position];
			var arguments = ItemArguments(item, position, withPosition);
			foreach (var (key, value) in extraArguments ?? [])
			{
				arguments.TryAdd(key, value);
			}

			results.Add(errors.Record(await CallLambdaOrApplyAsync(parser, executor, rawAttrArg, lambda, arguments)));
		}

		return results;
	}

	/// <summary>
	/// One call of <paramref name="rawAttrArg"/>, a #lambda or #apply, with <paramref name="arguments"/> as its %0-%9:
	/// <paramref name="lambda"/> when it is the #lambda resolved once for the whole list, else the #apply.
	/// </summary>
	private ValueTask<CallState> CallLambdaOrApplyAsync(IMUSHCodeParser parser, AnySharpObject executor, MString rawAttrArg,
		Found<AttributeFunction> lambda, Dictionary<string, CallState> arguments)
		=> lambda switch
		{
			AttributeFunction function => AttributeService.CallAttributeFunctionAsync(parser, function, arguments, arguments),
			NotFound => AttributeService.EvaluateAttributeFunctionResultAsync(parser, executor, rawAttrArg, arguments)
		};

	/// <summary>
	/// One call of a fetched attribute with <paramref name="arguments"/> as both its arguments and its
	/// %0-%9: the push every attribute-driven function in the list family makes for each call.
	/// </summary>
	private ValueTask<CallState> CallAttributeWithArgumentsAsync(IMUSHCodeParser parser, AttributeFunction function,
		Dictionary<string, CallState> arguments)
		=> AttributeService.CallAttributeFunctionAsync(parser, function, arguments, new Dictionary<string, CallState>(arguments));

	/// <summary>An item as %0 and, when <paramref name="withPosition"/>, its position from 1 as %1.</summary>
	private static Dictionary<string, CallState> ItemArguments(MString item, int position, bool withPosition)
		=> withPosition
			? new Dictionary<string, CallState> { ["0"] = new CallState(item), ["1"] = PositionArgument(position + 1) }
			: new Dictionary<string, CallState> { ["0"] = new CallState(item) };

	/// <summary>The positions map() hands out most, each made once: a CallState is immutable, so items share it.</summary>
	private static readonly CallState?[] PositionArguments = new CallState?[1024];

	/// <summary><paramref name="position"/> as an argument, shared up to <see cref="PositionArguments"/>' length.</summary>
	private static CallState PositionArgument(int position)
		=> position < PositionArguments.Length
			? PositionArguments[position] ??= new CallState(position)
			: new CallState(position);

	/// <summary>A list with nothing in it: no items, or the one empty item splitting an empty string gives.</summary>
	private static bool IsBlankList(MString[] list)
		=> list.Length == 0 || (list.Length == 1 && string.IsNullOrEmpty(list[0].ToPlainText()));

	/// <summary>
	/// Runs a fetched attribute for each item in a list, the item as %0, its position from 1 as %1 when
	/// <paramref name="withPosition"/>, and <paramref name="environmentRegisters"/>, when given, as the
	/// rest of the environment.
	/// </summary>
	private async ValueTask<List<MString>> CallAttributeForEachItemAsync(
		IMUSHCodeParser parser,
		AttributeFunction function,
		MString[] list,
		ListEvaluationErrors errors,
		Dictionary<string, CallState>? environmentRegisters = null,
		bool withPosition = false)
	{
		var results = new List<MString>(list.Length);
		for (var position = 0; position < list.Length; position++)
		{
			var item = list[position];
			var registers = ItemArguments(item, position, withPosition);
			if (environmentRegisters is { Count: > 0 })
			{
				var arguments = registers;
				registers = new Dictionary<string, CallState>(environmentRegisters);
				foreach (var (key, value) in arguments)
				{
					registers[key] = value;
				}
			}

			results.Add(errors.Record(await AttributeService.CallAttributeFunctionAsync(parser, function, registers, registers)));
		}

		return results;
	}

	[SharpFunction(Name = "listset", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi)]
	public ValueTask<CallState> ListSet(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		if (!args.TryGetValue("0", out var arg0))
		{
			return ValueTask.FromResult(CallState.Empty);
		}
		var listStr = arg0.Message;

		if (!args.TryGetValue("1", out var arg1) ||
				!int.TryParse(arg1.Message.ToPlainText(), out var position))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		}

		if (!args.TryGetValue("2", out var arg2))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		}
		var newValue = arg2.Message;

		var inputDelimiter = args.TryGetValue("3", out var arg3) ? arg3.Message : MarkupText.Space;
		var outputDelimiter = args.TryGetValue("4", out var arg4) ? arg4.Message : inputDelimiter;

		var items = MushText.SplitList(inputDelimiter, listStr);

		if (position < 1 || position > items.Length)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ArgRange));
		}

		// Set the item at the position (convert to 0-based)
		items[position - 1] = newValue;

		return ValueTask.FromResult(new CallState(MarkupText.Join(outputDelimiter, items)));
	}
}