using Microsoft.Extensions.DependencyInjection;
using Mediator;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Visitors;

/// <summary>
/// What evaluation tells a player about itself rather than computes: DEBUG and VERBOSE traces,
/// their forwarding, and the "DID YOU MEAN" hint on an unknown function.
/// </summary>
internal sealed class EvaluationDiagnostics(EvaluationServices services)
{
	/// <summary>
	/// The attribute-level DEBUG decision (PennMUSH's <c>QUEUE_DEBUG</c> / <c>QUEUE_NODEBUG</c>):
	/// <see langword="false"/> under <see cref="ParserStateFlags.NoDebug"/>, <see langword="true"/>
	/// under <see cref="ParserStateFlags.Debug"/>, and <see langword="null"/> when neither is set and
	/// the executor's own <c>DEBUG</c> flag decides.
	/// </summary>
	public static bool? DebugOverride(ParserStateFlags flags)
	{
		if (flags.HasFlag(ParserStateFlags.NoDebug))
			return false;
		if (flags.HasFlag(ParserStateFlags.Debug))
			return true;
		return null;
	}

	/// <summary>
	/// The <c>dbg</c> trace that shows <paramref name="executor"/>'s output to its watcher, or null.
	/// </summary>
	public ValueTask<DebugTrace?> TraceShowing(AnySharpObject executor)
		=> TraceShowing(services.Provider.GetRequiredService<IPermissionService>(), executor);

	/// <inheritdoc cref="TraceShowing(AnySharpObject)"/>
	public static async ValueTask<DebugTrace?> TraceShowing(IPermissionService permissions, AnySharpObject executor)
		=> DebugTrace.Current is { Active: true } trace && await trace.ShowsAsync(permissions, executor) ? trace : null;

	/// <summary>
	/// Sends debug or verbose output to the watcher of a <c>dbg</c> trace that shows <paramref name="executor"/>,
	/// and, when <paramref name="flag"/> is set on it, to its owner and DEBUGFORWARDLIST recipients.
	/// </summary>
	/// <param name="parser">The parser whose evaluation is being traced.</param>
	/// <param name="executor">The executor object</param>
	/// <param name="message">The message to send</param>
	/// <param name="flag">The flag that asks for this output: DEBUG (or the attribute's debug override), or VERBOSE.</param>
	/// <param name="output">How many characters at the end of <paramref name="message"/> are the result it reports.</param>
	public async ValueTask SendDebugOrVerboseOutput(IMUSHCodeParser parser, AnySharpObject executor, MString message,
		string flag = "DEBUG", int output = 0)
	{
		if (EvaluationRestrictions.Current is not null || parser.CurrentState.Restrictions is not null)
			return;
		var owner = await executor.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
		var trace = await TraceShowing(executor);
		var ownOutput = flag == "DEBUG"
			? DebugOverride(parser.CurrentState.Flags) ?? await executor.HasFlag("DEBUG")
			: await executor.HasFlag(flag);
		// The watcher of a dbg trace hears the line once, even when they own the object as well; a kept log still gets it.
		if (trace is not null && !(ownOutput && trace.HeardThrough(owner)))
			await trace.ShowAsync(services.NotifyService, message, executor, output);
		if (!ownOutput)
			return;
		await services.NotifyService.Notify(owner, message, executor);

		var debugForwardAttr = await services.AttributeService.GetAttributeAsync(
			executor, executor, "DEBUGFORWARDLIST",
			IAttributeService.AttributeMode.Read, parent: true);

		if (debugForwardAttr is not SharpAttribute[] forwardChain)
		{
			return;
		}

		var attr = forwardChain.Last();
		var forwardListText = attr.Value.ToPlainText();
		if (string.IsNullOrWhiteSpace(forwardListText))
		{
			return;
		}

		foreach (var targetStr in forwardListText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			// Forwarding is receiver-directed, like a page; the sender need not see the recipient.
			var locateResult = await services.LocateService.Locate(parser, executor, executor, targetStr,
				LocateFlags.AbsoluteMatch | LocateFlags.MatchForPage);
			if (locateResult is AnySharpObject forwardTarget)
			{
				await services.NotifyService.Notify(forwardTarget, message, executor);
			}
		}
	}

	/// <summary>
	/// PennMUSH substitution-only debug: when a function-position argument contains only
	/// substitutions (no function calls), emit a single-line debug trace: "#dbref! raw => evaluated".
	/// Only fires when the parse neither emitted function traces nor contains a restricted wrapper
	/// (<paramref name="suppressSubstitutionDebug"/>), and raw and evaluated text differ.
	/// <para>
	/// Shared by <see cref="MUSHCodeParser.FunctionParse(MString, bool)"/> and
	/// <see cref="CommandArgumentSplitter"/>, which evaluates a retained argument subtree directly
	/// instead of going through FunctionParse's own lex+parse pass.
	/// </para>
	/// </summary>
	/// <param name="callerState">
	/// The state to check DEBUG/NODEBUG flags and resolve the executor against — always the
	/// state of the parser that WOULD have called <see cref="MUSHCodeParser.FunctionParse(MString, bool)"/>
	/// (i.e. its current state at the call site), not any fresh tracking state pushed by
	/// <see cref="IMUSHCodeParser.ForTrackedEvaluation"/> for the evaluation itself.
	/// </param>
	public static async ValueTask EmitSubstitutionOnlyDebugTraceAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		INotifyService notifyService,
		ParserState callerState,
		string rawText,
		MString? resultMessage,
		bool suppressSubstitutionDebug,
		IPermissionService? permissions = null)
	{
		if (EvaluationRestrictions.Current is not null || callerState.Restrictions is not null
			|| suppressSubstitutionDebug || resultMessage is null)
		{
			return;
		}

		var evaluatedText = resultMessage.ToPlainText();
		if (rawText == evaluatedText)
		{
			return;
		}

		if (await callerState.ExecutorObject(mediator) is not AnySharpObject executorObj)
		{
			return;
		}

		var ownDebug = DebugOverride(callerState.Flags) ?? await executorObj.HasFlag("DEBUG");
		var trace = DebugOverride(callerState.Flags) is false || permissions is null
			? null
			: await TraceShowing(permissions, executorObj);
		if (!ownDebug && trace is null)
		{
			return;
		}

		var line = DebugTraceText.Returned(parser, executorObj.Object().DBRef.Number, string.Empty, rawText, evaluatedText);
		var owner = await executorObj.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
		if (trace is not null && !(ownDebug && trace.HeardThrough(owner)))
		{
			await trace.ShowAsync(notifyService, line, executorObj, evaluatedText.Length);
		}

		if (ownDebug)
		{
			await notifyService.Notify(owner, line, executorObj);
		}
	}

	/// <summary>
	/// The error an unknown function inside <c>[...]</c> reports: PennMUSH's <c>#-1 FUNCTION (X) NOT FOUND</c>,
	/// with its "DID YOU MEAN 'Y'" hint when a known name is close enough.
	/// </summary>
	public static string UnknownFunction(string name, LibraryService<string, FunctionDefinition> functions)
	{
		var notFound = string.Format(ErrorMessages.Returns.NoSuchFunction, name.ToUpperInvariant());
		var suggestion = SuggestFunctionName(name, functions);
		if (suggestion is not null)
		{
			notFound += $" DID YOU MEAN '{suggestion.ToUpperInvariant()}'";
		}

		return notFound;
	}

	/// <summary>
	/// PennMUSH's <c>suggest_name(name, "FUNCTIONS")</c> (src/function.c:189): the one spellfix1 match
	/// at scope 5 among the function names, or null. Only names that exist are suggested.
	/// </summary>
	public static string? SuggestFunctionName(string name,
		LibraryService<string, FunctionDefinition> functions)
		=> Spellfix.Match(functions.Select(function => function.Key), name.ToUpperInvariant(), limit: 1, scope: 5).FirstOrDefault();
}
