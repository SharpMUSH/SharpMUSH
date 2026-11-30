using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using static SharpMUSHParser;

namespace SharpMUSH.Implementation.Visitors;

/// <summary>
/// Splits and evaluates a command's arguments: PennMUSH's <c>command_argparse</c>, including the
/// <c>/noeval</c> and leading-<c>]</c> rules, the EqSplit/RSArgs/NoParse/RSNoParse behaviors, and
/// re-visiting the split's retained parse subtrees rather than re-parsing each argument.
/// </summary>
internal sealed class CommandArgumentSplitter(EvaluationServices services)
{
	/// <summary>
	/// Splits a command's arguments the way its <see cref="CommandBehavior"/> asks and evaluates the
	/// ones it evaluates, or reports why they would not split.
	/// </summary>
	/// <param name="visitor">The visitor running the command, whose options and logger a re-visited
	/// argument subtree is evaluated under.</param>
	/// <param name="prs">The command's parser.</param>
	/// <param name="src">The source the command was parsed from.</param>
	/// <param name="context">The command.</param>
	/// <param name="libraryCommandDefinition">The command being run.</param>
	/// <param name="clock">The clock of the call that evaluates a deferred argument when it asks for it, paused
	/// while it does: the command's own, or for a command that keeps no clock, its caller's.</param>
	/// <param name="rootCommand">The command name as typed, stripped when the arguments follow it with no space.</param>
	/// <param name="noEvalSwitch">Whether the command was given <c>/NOEVAL</c>.</param>
	/// <param name="singleArgument">Whether a switch makes the command take its arguments as one.</param>
	public async ValueTask<Result<CommandArguments>> SplitAsync(SharpMUSHParserVisitor visitor, IMUSHCodeParser prs,
		MString src, ICommandContext context, CommandDefinition libraryCommandDefinition, InvocationClock? clock,
		string? rootCommand = null,
		bool noEvalSwitch = false, bool singleArgument = false)
	{
		var mode = SplitMode.For(libraryCommandDefinition.Attribute.Behavior, prs.CurrentState.ParseMode, noEvalSwitch,
			singleArgument);
		var newNoParseParser = prs.Push(prs.CurrentState with
		{
			ParseMode = ParseMode.NoParse,
			Flags = mode.PreserveBraces
				? prs.CurrentState.Flags | ParserStateFlags.PreserveBraces
				: prs.CurrentState.Flags & ~ParserStateFlags.PreserveBraces
		});

		// The exact text the NoParse pass below parses to produce argCallState. Retained
		// IEvaluationStringContext nodes on argCallState.ArgumentContexts have token offsets
		// relative to THIS text (not the command's full source line), so re-visiting them later
		// in EvaluateArgumentSubtree requires a visitor whose `source` field is this same MString.
		if (ArgumentText(CommandSubtext(src, context), rootCommand) is not { } parsedArgumentText)
		{
			return new CommandArguments();
		}

		var argCallState = await SplitAs(newNoParseParser, mode.Behavior, parsedArgumentText);

		// Arguments is empty (the EmptyArgument sentinel) when none were given.
		if (argCallState is null or { Arguments: [] })
		{
			return new CommandArguments();
		}

		// Parse failure: the argument split detected a syntax error. Bubble it up as Error<string>.
		if (argCallState is not { Arguments: { } rawArguments })
		{
			var errorText = argCallState.Message.ToPlainText();
			return new Error<string>(errorText);
		}

		var pieces = await PiecesAsync(newNoParseParser, mode, parsedArgumentText, argCallState, rawArguments);
		return await EvaluateSplitAsync(visitor, prs, mode, pieces, argCallState.Depth, clock);
	}

	/// <summary>
	/// One argument of the split: its raw text, the parse subtree it came from (an
	/// <c>IEvaluationStringContext</c>, or <see langword="null"/>) and the text that subtree's offsets
	/// are relative to, whether it is on the left of the <c>=</c>, and whether its split recovered
	/// from a syntax error.
	/// </summary>
	private readonly record struct ArgumentPiece(MString Raw, object? Context, MString Source, bool LeftSide,
		bool HadErrors);

	/// <summary>
	/// The split's arguments in order. With <see cref="CommandBehavior.LSArgs"/> on an EqSplit command the left
	/// side is split again on its commas (PennMUSH's <c>CMD_T_LS_ARGS</c>), so <c>a,b=c</c> gives <c>a</c>,
	/// <c>b</c> and then the right side. Without EqSplit, LSArgs already split the whole text in
	/// <see cref="SplitAs"/>.
	/// </summary>
	private static async ValueTask<List<ArgumentPiece>> PiecesAsync(IMUSHCodeParser noParseParser, SplitMode mode,
		MString parsedArgumentText, CallState argCallState, MString[] rawArguments)
	{
		var contexts = argCallState.ArgumentContexts ?? [];
		var pieces = new List<ArgumentPiece>(rawArguments.Length);
		for (var i = 0; i < rawArguments.Length; i++)
		{
			pieces.Add(new ArgumentPiece(rawArguments[i], i < contexts.Length ? contexts[i] : null, parsedArgumentText,
				LeftSide: !mode.EqSplit || i == 0, argCallState.HadErrors));
		}

		if (!mode.EqSplit || !mode.Behavior.HasFlag(CommandBehavior.LSArgs)
				|| LeftSideText(parsedArgumentText, pieces[0].Context) is not { } leftText
				|| await noParseParser.CommandCommaArgsParse(leftText) is not { Arguments: [_, _, ..] leftArguments } leftSplit)
		{
			return pieces;
		}

		var leftContexts = leftSplit.ArgumentContexts ?? [];
		pieces.RemoveAt(0);
		pieces.InsertRange(0, leftArguments.Select((raw, i) => new ArgumentPiece(raw,
			i < leftContexts.Length ? leftContexts[i] : null, leftText, LeftSide: true,
			argCallState.HadErrors || leftSplit.HadErrors)));
		return pieces;
	}

	/// <summary>
	/// The left side's text as typed, cut from <paramref name="parsedArgumentText"/> by its parse subtree's
	/// tokens, or <see langword="null"/> when it is empty. The split's raw left side is not used: the NoParse
	/// pass has already taken the braces off it, and a braced comma must stay inside its part.
	/// </summary>
	private static MString? LeftSideText(MString parsedArgumentText, object? leftContext)
		=> leftContext is ISoftcodeContext { Start: { } start, Stop: { } stop }
				&& start.StartIndex >= 0 && stop.StopIndex >= start.StartIndex
			? parsedArgumentText.Substring(start.StartIndex, stop.StopIndex - start.StartIndex + 1)
			: null;

	/// <summary>
	/// How a command's arguments split and which of them are evaluated, from its behavior, the parse
	/// mode it runs in and its switches.
	/// </summary>
	private readonly record struct SplitMode(CommandBehavior Behavior, bool NoEval, bool NoEvalEqSplitSwitch)
	{
		public static SplitMode For(CommandBehavior behavior, ParseMode parseMode, bool noEvalSwitch, bool singleArgument)
		{
			if (singleArgument) behavior &= ~(CommandBehavior.EqSplit | CommandBehavior.RSArgs);

			// PennMUSH's command_parse computes `noeval = SW_ISSET(sw, SWITCH_NOEVAL) || noevtoken` and
			// hands it to command_argparse, so /noeval suppresses evaluation for ANY command that takes
			// the switch — `say/noeval [add(1,2)]` says "[add(1,2)]". The leading ] mode applies to
			// both EQSPLIT sides. The explicit switch on an EQSPLIT command is the other branch
			// (command.c:1436-1446): with an '=' the left side is evaluated after all and only the right
			// side is left raw, so `@force/noeval *Alice=think %!` hands Alice `%!` to evaluate herself;
			// without one the left side is the whole argument and stays raw.
			var noEval = parseMode == ParseMode.NoEval
				|| noEvalSwitch && !behavior.HasFlag(CommandBehavior.EqSplit);
			var noEvalEqSplitSwitch = noEvalSwitch && behavior.HasFlag(CommandBehavior.EqSplit);
			return new SplitMode(behavior, noEval, noEvalEqSplitSwitch);
		}

		public bool EqSplit => Behavior.HasFlag(CommandBehavior.EqSplit);

		public bool NoParse => Behavior.HasFlag(CommandBehavior.NoParse) || NoEval;

		/// <summary>
		/// Do not parse the argument splitting.
		/// Set PreserveBraces so VisitBracePattern preserves outer braces when:
		/// - RSBrace (PennMUSH CS_BRACES): commands like @wait, @force, @halt preserve braces
		///   during parsing, then strip them at execution time via StripOuterBraces.
		///   Also used for &amp; (attribute value storage): player-typed `&amp; ATTR OBJ={code}` must
		///   store the braces verbatim so get(OBJ/ATTR) returns `{code}`, matching PennMUSH.
		/// - NoParse (PennMUSH QUEUE_NOLIST/noeval): commands like ] store the raw value text.
		///   In PennMUSH, noeval arguments never go through process_expression, so braces
		///   naturally survive. In SharpMUSH, the ANTLR walk still processes them, so we
		///   preserve braces via the flag to match PennMUSH behavior.
		/// </summary>
		public bool PreserveBraces => Behavior.HasFlag(CommandBehavior.RSBrace)
			|| Behavior.HasFlag(CommandBehavior.NoParse)
			|| NoEval
			|| NoEvalEqSplitSwitch;

		/// <summary>
		/// Whether an argument, on the left of the <c>=</c> or not (<paramref name="leftSide"/>, always
		/// <see langword="true"/> without EqSplit), is left raw for the command to evaluate on demand rather
		/// than evaluated now. <paramref name="hasRightSide"/> is whether an <c>=</c> was given.
		/// <para>
		/// The LHS of an EqSplit command is evaluated unless the command declares full NoParse.
		/// Commands that only want their RHS unevaluated (like &amp;) use RSNoParse instead of NoParse,
		/// so that the LHS (object reference) is evaluated normally here while the RHS is deferred.
		/// For a full-NoParse EqSplit command the LHS stays raw, BUT we still attach a
		/// deferred ParsedMessage (mirroring the RHS args below) so a command that opts
		/// to evaluate its LHS — e.g. @SCENE, which evaluates args itself unless /NOEVAL —
		/// can do so. Without this, the raw LHS (e.g. "[scenewhere(%L)]") never evaluated.
		/// </para>
		/// <para>
		/// Without EqSplit, a NoParse command still gets a deferred ParsedMessage so a self-evaluating
		/// NoParse command (e.g. @SCENE/undo &lt;poseId&gt;) can evaluate a functional single arg on demand.
		/// </para>
		/// </summary>
		public bool Defers(bool leftSide, bool hasRightSide) => EqSplit
			? leftSide
				? NoParse || (NoEvalEqSplitSwitch && !hasRightSide)
				: Behavior.HasFlag(CommandBehavior.RSNoParse) || NoParse || NoEvalEqSplitSwitch
			: NoParse;
	}

	/// <summary>
	/// This command's slice of <paramref name="src"/>, without the leading spaces PennMUSH's
	/// command_parse skips (`while (*p == ' ') p++`) before it reads the command name, so `  say hi`
	/// says "hi". CommandDispatcher.DispatchAsync already TrimStart()s to find the
	/// command name; without the same trim here the first space would read as the name/argument
	/// boundary and the command name itself would land in the argument.
	/// </summary>
	private static MString CommandSubtext(MString src, ICommandContext context)
	{
		var realSubtext = src.Substring(context.evaluationString().Start.StartIndex, context.evaluationString().Stop.StopIndex - context.evaluationString().Start.StartIndex + 1);
		var leadingSpaces = SkipSpaces(realSubtext, 0);
		return leadingSpaces > 0
			? realSubtext.Substring(leadingSpaces, realSubtext.Length - leadingSpaces)
			: realSubtext;
	}

	/// <summary>
	/// The text after the command name that its arguments split from, or <see langword="null"/> when
	/// there is none.
	/// </summary>
	private static MString? ArgumentText(MString realSubtext, string? rootCommand)
	{
		var spaceInContext = realSubtext.IndexOf(" ");

		// command (space) argument(s)
		if (spaceInContext != -1)
		{
			// PennMUSH's command_argparse (src/command.c) opens each argument with
			// `while (*f == ' ') f++`, so EVERY space between the command name and its argument is
			// eaten, not just the one that ended the command word: `say   hi` says "hi", and so do
			// `pose   waves` and `"  hi`. Skipping only one space left the rest inside the argument.
			var argumentStart = SkipSpaces(realSubtext, spaceInContext);
			var remainder = realSubtext.Substring(argumentStart, realSubtext.Length - argumentStart);

			// Nothing but trailing spaces after the command name: the command has no arguments at all
			// (`say ` is `say`), so leave the EmptyArgument sentinel in place rather than splitting "".
			return remainder.Length == 0 ? null : remainder;
		}

		if (realSubtext.Length == 0)
		{
			return null;
		}

		// No space found but the realSubtext is non-empty.
		// This can happen when the command name is directly followed by its arguments without a space
		// (e.g., "addcom=Public" where "addcom" is the command and "=Public" is the arg,
		//  or "@retry gt(%0,-1)=dec(%0)" where the args portion has no space).
		// Strip the command name prefix (if present) to get just the arguments portion.
		var realSubtextStr = realSubtext.ToPlainText();
		var argsStr = !string.IsNullOrEmpty(rootCommand)
				&& realSubtextStr.StartsWith(rootCommand, StringComparison.OrdinalIgnoreCase)
			? realSubtextStr[rootCommand.Length..]
			: realSubtextStr;

		argsStr = WithoutSwitchPrefixes(argsStr);
		return argsStr.Length > 0 ? MarkupText.Plain(argsStr) : null;
	}

	/// <summary>
	/// Strip any switch prefixes (e.g., "/type" in "@respond/type") that appear before
	/// the actual argument. Switches start with '/' and precede the first space or end of string.
	/// </summary>
	private static string WithoutSwitchPrefixes(string argsStr)
	{
		while (argsStr.StartsWith('/'))
		{
			var nextSlash = argsStr.IndexOf('/', 1);
			var nextSpace = argsStr.IndexOf(' ', 1);
			int endPos;
			if (nextSlash >= 0 && (nextSpace < 0 || nextSlash < nextSpace))
				endPos = nextSlash;
			else if (nextSpace >= 0)
				endPos = nextSpace;
			else
				endPos = argsStr.Length;
			argsStr = argsStr[endPos..].TrimStart();
		}

		return argsStr;
	}

	/// <summary>
	/// The split's arguments in order, each either evaluated now against the parse-tree slot it came
	/// from or left raw with a deferred evaluation, as <see cref="SplitMode.Defers"/> decides.
	/// </summary>
	private async ValueTask<Result<CommandArguments>> EvaluateSplitAsync(SharpMUSHParserVisitor visitor,
		IMUSHCodeParser prs, SplitMode mode, List<ArgumentPiece> pieces, int depth, InvocationClock? clock)
	{
		var argumentResults = new CommandArguments();
		var arguments = argumentResults.Values;
		var hasRightSide = pieces.Any(piece => !piece.LeftSide);
		if (mode.EqSplit) argumentResults.LeftSideCount = pieces.Count(piece => piece.LeftSide);

		// Each piece carries the parse-tree node retained from the NoParse pass (see
		// CallState.ArgumentContexts), so an evaluated argument is produced by re-visiting the
		// already-lexed/parsed subtree (via EvaluateArgumentSubtree) instead of running
		// FunctionParse's full lex+parse pipeline a third time on text the NoParse pass already
		// tokenized and structured.
		//
		// The split pass always runs lenient (CommandCommaArgsParse etc. pass lenient: !StrictParse,
		// and StrictParse is only ever set by the single-token command handler) — so a syntax error
		// in the argument text does NOT surface as the Arguments:null branch above; ANTLR's
		// LenientErrorStrategy recovers and the split still returns a best-effort
		// Arguments/ArgumentContexts array with CallState.HadErrors set. EvaluateArgumentSubtree must
		// not trust a retained subtree built from an error-recovered parse, so when the split had
		// errors ANYWHERE, every argument from it falls back to a strict re-parse of its raw text,
		// which surfaces the error as #-1 PARSER FAILURE.
		//
		// Arguments evaluate left to right, one at a time, each against the parse-tree slot it came from.
		// An EqSplit command's left side is evaluated without the substitution-only debug trace.
		foreach (var piece in pieces)
		{
			arguments.Add(mode.Defers(piece.LeftSide, hasRightSide)
				? DeferredArgument(piece.Raw)
				: (await EvaluateArgumentSubtree(visitor, prs, piece.Source, piece.Context, piece.Raw,
					emitSubstDebug: !(mode.EqSplit && piece.LeftSide), piece.HadErrors))!);
		}

		return argumentResults;

		CallState DeferredArgument(MString text)
		{
			// The command evaluates it when it asks for it; that time is the argument's, not the command's.
			async ValueTask<CallState?> Evaluate()
			{
				using (InvocationClock.PauseRunning(clock))
					return argumentResults.Record(await prs.FunctionParse(text));
			}

			return new CallState(text, depth, null, async () => (await Evaluate())?.Message)
			{ ParsedResult = Evaluate };
		}
	}

	/// <summary>
	/// The one split a command's arguments get, chosen by its behavior: <c>arg0 = arg1,arg2</c>
	/// (EqSplit and RSArgs), <c>arg0 = arg1,still arg 1</c> (EqSplit), <c>arg0,arg1,arg2</c> (RSArgs or
	/// LSArgs), or the whole text as one argument. An EqSplit command's left side is split on its commas
	/// afterwards, in <see cref="PiecesAsync"/>.
	/// </summary>
	private static ValueTask<CallState?> SplitAs(IMUSHCodeParser parser, CommandBehavior behavior, MString text)
		=> behavior.HasFlag(CommandBehavior.EqSplit) && behavior.HasFlag(CommandBehavior.RSArgs)
			? parser.CommandEqSplitArgsParse(text)
			: behavior.HasFlag(CommandBehavior.EqSplit)
				? parser.CommandEqSplitParse(text)
				: behavior.HasFlag(CommandBehavior.RSArgs) || behavior.HasFlag(CommandBehavior.LSArgs)
					? parser.CommandCommaArgsParse(text)
					: parser.CommandSingleArgParse(text);

	/// <summary>
	/// Evaluates a single command argument by re-visiting the parse subtree retained from the
	/// NoParse argument-splitting pass (<see cref="CallState.ArgumentContexts"/>) instead of
	/// re-lexing and re-parsing the argument's raw text a third time via
	/// <see cref="IMUSHCodeParser.FunctionParse(MString, bool)"/>. Falls back to the original
	/// FunctionParse pipeline when no retained context is available for this slot (e.g. an empty
	/// comma-separated argument).
	/// </summary>
	/// <param name="visitor">The visitor running the command, whose logger and options the subtree is evaluated under.</param>
	/// <param name="prs">The command's own parser — equal to the visitor's own parser at every current
	/// call site (all three SplitAsync callers pass it through unchanged).</param>
	/// <param name="argumentSourceText">
	/// The exact text the NoParse pass parsed to produce <paramref name="retainedContext"/>
	/// (SplitAsync's local <c>remainder</c>/<c>argsSubtext</c>) — the retained context's token
	/// offsets are relative to this text, NOT the command's full source line, so a sub-visitor
	/// evaluating it must be constructed with this exact text as its own `source`.
	/// </param>
	/// <param name="retainedContext">The <see cref="CallState.ArgumentContexts"/> slot for this
	/// argument (an <c>IEvaluationStringContext</c> boxed as <see cref="object"/>), or null.</param>
	/// <param name="argument">The raw argument text — same value FunctionParse's `text` parameter
	/// would receive on the fallback path.</param>
	/// <param name="emitSubstDebug">Mirrors <see cref="IMUSHCodeParser.FunctionParse(MString, bool)"/>'s
	/// substitution-only QUEUE_DEBUG trace flag.</param>
	/// <param name="splitHadErrors">
	/// <see cref="CallState.HadErrors"/> from the NoParse split pass that produced
	/// <paramref name="retainedContext"/>. That pass always runs lenient, so a syntax error
	/// anywhere in the split doesn't fail it outright — ANTLR's error recovery just produces a
	/// best-effort tree. When true, this argument (and every sibling from the same split) falls
	/// back to the strict re-parse, matching pre-optimization behavior instead of trusting a
	/// recovered tree.
	/// </param>
	private async ValueTask<CallState?> EvaluateArgumentSubtree(
		SharpMUSHParserVisitor visitor,
		IMUSHCodeParser prs,
		MString argumentSourceText,
		object? retainedContext,
		MString argument,
		bool emitSubstDebug,
		bool splitHadErrors)
	{
		// A syntax error anywhere in the split (splitHadErrors) falls back to the strict re-parse —
		// see the parameter doc above and CallState.HadErrors.
		if (retainedContext is not IEvaluationStringContext ctx
				|| splitHadErrors)
		{
			return await prs.FunctionParse(argument, emitSubstDebug);
		}

		var evalParser = prs.ForTrackedEvaluation();

		// A fresh visitor per call mirrors ParseInternalCore's "new SharpMUSHParserVisitor(...)
		// per parse": its diagnostic-suppression flag must start false for THIS argument alone, not
		// be shared/polluted by the outer command's own visitor (`this`), which is handling the
		// whole command line and whose flag may already be set from a sibling argument or an
		// enclosing function call.
		var subVisitor = new SharpMUSHParserVisitor(visitor.Logger, evalParser, visitor.Configuration, services,
			argumentSourceText);

		var result = await subVisitor.Visit(ctx);

		if (emitSubstDebug)
		{
			var rawText = argument.ToPlainText();
			await EvaluationDiagnostics.EmitSubstitutionOnlyDebugTraceAsync(
				prs, services.Mediator, services.NotifyService, prs.CurrentState, rawText, result?.Message, subVisitor.SuppressSubstitutionOnlyDebugTrace,
				DebugTrace.Current is null ? null : services.Provider.GetRequiredService<IPermissionService>());
		}

		return result;
	}

	/// <summary>
	/// Tells the handle that typed the command why its arguments would not split, and runs nothing. Shared by
	/// every command pattern that splits arguments.
	/// </summary>
	public async ValueTask<Option<CallState>> RefuseAsync(IMUSHCodeParser prs, string reason)
	{
		if (prs.CurrentState.Handle.HasValue)
			await services.NotifyService.Notify(prs.CurrentState.Handle.Value, reason);
		return new CallState(reason) { HadErrors = true };
	}

	/// <summary>
	/// The index of the first non-space character at or after <paramref name="from"/>, or the length of
	/// <paramref name="text"/> when there is none.
	/// </summary>
	public static int SkipSpaces(MString text, int from)
	{
		var plain = text.ToPlainText();
		var index = from;
		while (index < plain.Length && plain[index] == ' ')
		{
			index++;
		}

		return index;
	}
}

/// <summary>
/// The arguments of one command dispatch, and whether any of them failed.
/// </summary>
/// <remarks>
/// Each dispatch owns its arguments and observes only deferred evaluations actually requested
/// by that command. Raw/skipped arguments never contribute a failure, and no state is ambient.
/// </remarks>
internal sealed class CommandArguments
{
	private bool _deferredHadErrors;
	public List<CallState> Values { get; } = [];

	/// <summary>
	/// How many of <see cref="Values"/> come from the left of the <c>=</c>, or <see langword="null"/> when every
	/// argument does (no <c>=</c> split) or none was given. More than one only for an EqSplit command with
	/// <see cref="CommandBehavior.LSArgs"/>.
	/// </summary>
	public int? LeftSideCount { get; set; }
	public bool HadErrors => _deferredHadErrors || Values.Any(argument => argument.HadErrors);

	public CallState? Record(CallState? result)
	{
		if (result?.HadErrors == true) _deferredHadErrors = true;
		return result;
	}

	/// <summary><paramref name="result"/>, marked as failed when any of these arguments failed.</summary>
	public Option<CallState> Preserve(Option<CallState> result)
		=> HadErrors
			? (result is CallState value ? value : CallState.Empty) with { HadErrors = true }
			: result;
}
