using System.Text.Json.Nodes;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Requests;
using SharpMUSH.Library.Services;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.Models.SchedulerModels;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>
	/// <c>dbg[/verbose][/puppet] &lt;command&gt;</c>: runs the command and shows its player the DEBUG output of every object
	/// they control that it reaches, through <c>@dolist</c>, <c>@wait</c>, <c>@trigger</c> and <c>$</c>-commands, without
	/// setting any flag. <c>/verbose</c> adds each command those objects run, <c>/puppet</c> what they hear.
	/// <c>dbg/stop</c> ends the trace running.
	/// </summary>
	[SharpCommand(Name = "DBG", Switches = ["VERBOSE", "PUPPET", "STOP"],
		Behavior = CB.Default | CB.NoParse | CB.RSBrace, MinArgs = 0, MaxArgs = 1, ParameterNames = ["command"])]
	public async ValueTask<Option<CallState>> Dbg(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches.ToArray();

		if (switches.Contains("STOP"))
		{
			if (DebugTraces.Of(executor) is not { } running)
			{
				await NotifyService.NotifyLocalized(executor.Object().DBRef, nameof(ErrorMessages.Notifications.DebugTraceNoneRunning), executor);
				return CallState.Empty;
			}

			running.Stop();
			return CallState.Empty;
		}

		var command = HelperFunctions.StripOuterBraces(
			ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty));
		if (string.IsNullOrWhiteSpace(command.ToPlainText()))
		{
			await NotifyService.NotifyLocalized(executor.Object().DBRef, nameof(ErrorMessages.Notifications.DebugTraceNothingToRun), executor);
			return CallState.Empty;
		}

		var trace = new DebugTrace(executor, switches.Contains("VERBOSE"), switches.Contains("PUPPET"), parser.CurrentState.Handle);
		DebugTraces.Start(trace);

		QueueAdmissionResult admission;
		using (DebugTrace.Begin(trace))
		{
			admission = await Mediator.Send(new AdmitCommandListRequest(
				command,
				parser.CurrentState.SnapshotForQueuedAction(),
				new DbRefAttribute(executor.Object().DBRef, DefaultSemaphoreAttributeArray),
				-1), ExecutionBudget.CurrentToken);
		}

		if (!admission.Accepted)
		{
			trace.Stop();
			return new CallState(admission.Error);
		}

		// The report outlives this queue entry, so it must not carry the entry's flow: its execution budget is
		// cancelled once the entry ends, and would cancel the report with it.
		using (ExecutionContext.SuppressFlow())
		{
			_ = Task.Run(() => ReportEndAsync(trace));
		}

		return CallState.Empty;
	}

	/// <summary>Tells the watcher, on the connection that started it, how the trace ended.</summary>
	private async Task ReportEndAsync(DebugTrace trace)
	{
		var why = await trace.Completion;
		var key = why switch
		{
			DebugTraceEnd.Finished => nameof(ErrorMessages.Notifications.DebugTraceFinished),
			DebugTraceEnd.Stopped => nameof(ErrorMessages.Notifications.DebugTraceStopped),
			_ => nameof(ErrorMessages.Notifications.DebugTraceTimedOutFormat)
		};
		object[] args = why == DebugTraceEnd.TimedOut
			? [(int)DebugTraces.Limit.TotalMinutes, string.Join(" ", trace.Pending)]
			: [];

		if (trace.Handle is { } handle)
		{
			await NotifyService.NotifyLocalized(handle, key, trace.Watcher, args);
			// The portal's debug page waits for this to know the trace is over.
			if (ConnectionService.Get(handle) is { ConnectionType: "websocket" })
			{
				await MessageBus.Publish(new WebSocketOutputMessage(handle, WebSocketOobEnvelope.Build(WebSocketOobEnvelope.DebugPackage,
					new JsonObject { ["ended"] = why.ToString().ToLowerInvariant() }.ToJsonString())));
			}
		}
		else
		{
			await NotifyService.NotifyLocalized(trace.Watcher.Object().DBRef, key, trace.Watcher, args);
		}
	}
}
