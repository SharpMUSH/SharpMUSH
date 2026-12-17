using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "]", Output = CommandOutput.Runs, Behavior = CommandBehavior.SingleToken | CommandBehavior.NoParse, MinArgs = 1, MaxArgs = 1, ParameterNames = [])]
	public ValueTask<Option<CallState>> NoParse(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> RedispatchModifier(parser, noEval: true);

	/// <summary>
	/// The <c>~</c> prefix command switches command argument parsing to strict mode for the
	/// remainder of the command.  By default, SharpMUSH uses lenient (ANTLR error-recovery)
	/// parsing for command arguments so that minor syntax errors are tolerated.  Prefixing any
	/// command with <c>~</c> opts that single invocation back into strict parsing: an unclosed
	/// parenthesis or other grammar error surfaces as <c>#-1 PARSER FAILURE</c> and the command
	/// is not executed.
	/// </summary>
	[SharpCommand(Name = "~", Output = CommandOutput.Runs, Behavior = CommandBehavior.SingleToken | CommandBehavior.NoParse, MinArgs = 1, MaxArgs = 1, ParameterNames = [])]
	public ValueTask<Option<CallState>> StrictParse(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> RedispatchModifier(parser, noEval: false);

	private async ValueTask<Option<CallState>> RedispatchModifier(IMUSHCodeParser parser, bool noEval)
	{
		var command = parser.CurrentState.ArgumentList.GetValueOrDefault(0)?.Message ?? MarkupText.Empty;
		if (string.IsNullOrWhiteSpace(command.ToPlainText())) return CallState.Empty;
		if (parser.CurrentState.CommandModifierDepth >= Configuration.CurrentValue.Limit.MaxDepth)
		{
			if (parser.CurrentState.Handle is { } handle)
				await NotifyService.Notify(handle, ErrorMessages.Returns.Call);
			else if (parser.CurrentState.Executor is { } executor)
				await NotifyService.Notify(executor, ErrorMessages.Returns.Call);
			return new CallState(ErrorMessages.Returns.Call) { HadErrors = true };
		}

		var result = await parser.With(state => state with
		{
			ParseMode = noEval ? ParseMode.NoEval : state.ParseMode,
			Flags = state.Flags | (noEval ? ParserStateFlags.PreserveBraces : ParserStateFlags.StrictParse),
			CommandModifierDepth = state.CommandModifierDepth + 1
		}, async modified => await modified.CommandParse(command));
		return result.HadErrors ? result : CallState.Empty;
	}

	// RSNoParse: only the RHS value is kept unevaluated (deferred/literal).
	// The LHS (object/attribute name slot) is evaluated normally by CommandArgumentSplitter so that
	// register substitutions like %q0 in "& attr %q0=[value]" resolve before the locate step.
	// This matches PennMUSH's CS_NOPARSE semantics for &, which apply only to the stored value.
	// RSBrace: braces in the RHS are preserved during ANTLR parsing so that
	// `& ATTR OBJ={code}` stores `{code}` verbatim (matching PennMUSH get(OBJ/ATTR) behavior).
	// The SetAttribute handler handles DirectInput vs queue context to evaluate vs store raw.
	[SharpCommand(Name = "&", Behavior = CommandBehavior.SingleToken | CommandBehavior.RSNoParse | CommandBehavior.RSBrace | CommandBehavior.EqSplit,
		MinArgs = 2, MaxArgs = 3, ParameterNames = ["object/attribute", "value"])]
	public async ValueTask<Option<CallState>> SetAttribute(IMUSHCodeParser parser,
		SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		// This will come in as arg[0] = <attr>, arg[1]: <object> and arg[2] as [value]
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		// The attribute name (arg["0"]) is extracted from the raw command token (e.g. &hdr_%q1 obj=val
		// → attr="hdr_%q1"). In PennMUSH, the attribute name IS evaluated so that register
		// substitutions like %q1 resolve to their current values before the attribute is set.
		var attrNameRaw = args["0"].Message;
		var attrNameResult = await parser.FunctionParse(attrNameRaw);
		var attrNameParsed = attrNameResult?.Message ?? attrNameRaw;
		var attrName = attrNameParsed.ToPlainText();

		// command_atrset() matches with match_controlled(executor, arg_left) (src/cmds.c:1784), so the
		// executor is both the search origin and the permission subject: "me" in a queued or forced
		// `&ATTR me=value` names the object running the command, not whoever set it going.
		var result = await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallStateFunction(parser, executor, args["1"].Message.ToPlainText(), async realLocated =>
			{
				var clears = !args.TryGetValue("2", out var tmpContents)
					|| (!Configuration.CurrentValue.Attribute.EmptyAttributes
						&& string.IsNullOrEmpty(tmpContents.Message.ToPlainText()));

				// match_controlled refuses an object the executor does not control before anything is
				// read or written (src/cmds.c:1786), with @set's refusal. The attribute's write key stands in for control
				// when setting, never when clearing.
				if ((clears || !await PermissionService.ControlsOrPassesWriteKey(executor, realLocated, attrName))
					&& await PermissionService.Check(executor, Requires.ControlOf(realLocated)) is PermissionRefusal refused)
				{
					return await NotifyService.PermissionDenied(executor, refused);
				}

				if (clears)
				{
					// PennMUSH: & attr obj (no '=') always clears.
					// & attr obj= (empty value) clears only when empty_attrs is off.
					// command_atrset() in cmds.c passes executor to do_set_atr() for both
					// match_controlled() permission check and notify().
					// https://github.com/pennmush/pennmush/blob/80a1d5b9dffee3587d0110759bdfc5f0f60cfb3f/src/cmds.c#L1790
					// https://github.com/pennmush/pennmush/blob/80a1d5b9dffee3587d0110759bdfc5f0f60cfb3f/src/attrib.c#L2449
					// Notifications go to executor so softcoded WIZARD objects don't leak confirmations to players.
					var clearResult = await AttributeService.ClearAttributeAsync(
						executor, realLocated, attrName,
						IAttributeService.AttributePatternMode.Exact);
					var (clearMessage, cleared) = clearResult switch
					{
						Success => (
							string.Format(ErrorMessages.Notifications.AttributeCleared, realLocated.Object().Name,
								attrName.ToUpperInvariant()),
							$"{realLocated.Object().Name}/{attrNameParsed}"),
						Error<string> failure => (failure.Value, string.Empty)
					};
					// A player's alias list was reported by the write itself (PlayerAliases). A refusal is
					// always told; the confirmation passes do_set_atr's QUIET gate (src/attrib.c:2446).
					if (!PlayerAliases.Applies(realLocated, attrName) && clearResult is Error<string> clearRefused)
					{
						await AttributeWriteRefusals.NotifyAsync(NotifyService, PermissionService, executor, realLocated, attrName,
							clearRefused.Value);
					}
					else if (!PlayerAliases.Applies(realLocated, attrName)
						&& !await AttributeWriteReport.IsSuppressedAsync(AttributeService, executor, realLocated, attrName))
					{
						await NotifyService.Notify(executor, clearMessage, executor);
					}

					return new CallState(cleared);
				}

				// PennMUSH QUEUE_NOLIST behavior via ParserStateFlags.DirectInput:
				// - DirectInput set   → command came directly from a player's network connection;
				//   treat the value as literal code (NoParse — no function evaluation).
				// - DirectInput clear → command is running from a queue/callback (@wait, @trigger,
				//   @force, etc.); evaluate the value before storage, matching PennMUSH behavior.
				var contents = parser.CurrentState.Flags.HasFlag(ParserStateFlags.DirectInput)
					? tmpContents!.Message
					: await tmpContents!.ParsedMessage() ?? MarkupText.Empty;

				// command_atrset() in cmds.c passes executor to do_set_atr() for both
				// match_controlled() permission check and notify().
				// https://github.com/pennmush/pennmush/blob/80a1d5b9dffee3587d0110759bdfc5f0f60cfb3f/src/cmds.c#L1790
				// https://github.com/pennmush/pennmush/blob/80a1d5b9dffee3587d0110759bdfc5f0f60cfb3f/src/attrib.c#L2449
				// Notifications go to executor so softcoded WIZARD objects don't leak confirmations to players.
				var setResult =
					await AttributeService.SetAttributeForReportAsync(executor, realLocated, attrName, contents);
				var storedName = await AttributeTreeSeparators.TypedOnAsync(Mediator, realLocated.Object().DBRef, attrName,
					Configuration.CurrentValue, ExecutionBudget.CurrentToken);
				var (setMessage, stored) = setResult switch
				{
					WrittenAttribute => (
						string.Format(ErrorMessages.Notifications.AttributeSet, realLocated.Object().Name,
							AttributeTreeSeparators.Shown(storedName, Configuration.CurrentValue).ToUpperInvariant()),
						$"{realLocated.Object().Name}/{attrNameParsed}"),
					Error<string> failure => (failure.Value, string.Empty)
				};
				if (!PlayerAliases.Applies(realLocated, attrName))
				{
					switch (setResult)
					{
						case Error<string> setRefused:
							await AttributeWriteRefusals.NotifyAsync(NotifyService, PermissionService, executor, realLocated, attrName,
								setRefused.Value);
							break;
						case WrittenAttribute written when !await AttributeWriteReport.IsSuppressedAsync(executor, realLocated, written):
							await NotifyService.Notify(executor, setMessage, executor);
							break;
					}
				}

				return new CallState(stored);
			});
		return result with { HadErrors = result.HadErrors || attrNameResult?.HadErrors == true };
	}
}
