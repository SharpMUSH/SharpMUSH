using System.Collections.Frozen;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	// Deliberately small: each operation transforms explicit text or bounded decimal operands.
	// Data access, attribute evaluation, plugins, deferred work and side effects have no entry.
	// first/rest/extract/words scan through MushList, which allocates nothing for an item it does not
	// return and checks the execution budget as it goes (#977).
	private static readonly FrozenSet<string> RestrictedOperations = new[]
	{
		"add", "sub", "mul", "div", "cat", "strcat", "strlen", "ucstr", "lcstr", "trim",
		"space", "first", "rest", "extract", "words", "fn", "restrictedexpr"
	}.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

	[SharpFunction(Name = "restrictedexpr", MinArgs = 2, MaxArgs = 12, Flags = FunctionFlags.NoParse,
		ParameterNames = ["allowlist", "expression", "literal inputs..."])]
	public async ValueTask<CallState> RestrictedExpression(IMUSHCodeParser parser, SharpFunctionAttribute _)
	{
		var args = parser.CurrentState.ArgumentList;
		if (args["0"].Message.Length > 1024) return new CallState(EvaluationRestrictions.Error);
		var allowlist = args["0"].Message.ToPlainText();
		var operations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var name in allowlist.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (!parser.FunctionLibrary.TryGetValue(name, out var definition)
				|| definition.LibraryInformation.RestrictedOperation is not { } operation)
				return new CallState(EvaluationRestrictions.Error);
			operations.Add(operation);
		}
		if (FunctionLimits.ExceedsCombinedOutput(parser.CurrentState, args.Values.Select(value => value.Message)))
			return FunctionLimits.RejectOutput(parser.CurrentState);
		// The source and literal inputs remain live throughout the nested parse.
		using var retainedSource = RestrictedTextRetention.Enter(parser.CurrentState, recognizedEntry: true);
		foreach (var argument in args.Values) retainedSource!.Add(argument.Message.Length);
		using var scope = new EvaluationRestrictions(operations).Enter();
		var parent = parser.CurrentState;
		var inputs = ArgumentList.Of(Enumerable.Range(0, args.Count - 2).Select(i => new CallState(args[i + 2].Message)).ToArray());
		// A fresh root drops every evaluated register/history/response frame. Only explicit inputs
		// and shared execution accounting cross this boundary.
		var state = ParserState.RootFor(parent.Executor.GetValueOrDefault()).ForAttributeArguments(inputs) with
		{
			Executor = parent.Executor,
			Enactor = parent.Executor,
			Caller = parent.Executor,
			Flags = ParserStateFlags.NoDebug,
			CallDepth = parent.CallDepth,
			TotalInvocations = parent.TotalInvocations,
			FunctionRecursionDepths = parent.FunctionRecursionDepths,
			LimitExceeded = parent.LimitExceeded,
			ExecutionBudget = ExecutionBudget.Current ?? parent.ExecutionBudget,
			Restrictions = EvaluationRestrictions.Current,
			OutputLimit = parent.OutputLimit,
			Throttle = parent.Throttle
		};
		return await ParseRawArgument(parser.FromState(state), args["1"].Message) ?? CallState.Empty;
	}
}
