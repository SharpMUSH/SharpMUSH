using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Snapshots;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Snapshots;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "@SNAPSHOT", Output = CommandOutput.Value, Switches = ["CAPTURE", "LIST", "PREVIEW", "RESTORE", "RESOLVE", "LOCKS", "FLAGS", "NAME"],
		Behavior = CB.Default | CB.EqSplit | CB.Switches | CB.NoGagged, MinArgs = 1, MaxArgs = 2,
		ParameterNames = ["object", "description or snapshot-id,preview-token"])]
	public async ValueTask<Option<CallState>> Snapshot(IMUSHCodeParser parser, SharpCommandAttribute command)
	{
		if (await RejectIfTooFewArguments(parser, command) is { } invalid) return invalid;
		var cancellationToken = ExecutionBudget.CurrentToken;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var capabilities = parser.ServiceProvider.GetRequiredService<IAdministrativeCapabilityService>();
		var snapshots = parser.ServiceProvider.GetRequiredService<IObjectSnapshotService>();
		var actor = await capabilities.GetGameActorAsync(executor.Object().DBRef, cancellationToken);
		if (actor is null) return await NotifyService.NotifyAndReturn(executor.Object().DBRef, "#-1 PERMISSION DENIED", "A linked player executor is required.", true);
		var target = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		// Snapshots are for live objects. A destroyed one keeps its history on the recover list, and comes back
		// with it through @recover.
		if (DBRef.TryParse(target, out var named) && named is { } number
			&& await Mediator.Send(new GetObjectNodeQuery(new DBRef(number.Number)), cancellationToken) is not AnySharpObject
			&& await Mediator.Send(new GetRecoverEntryQuery(number.Number), cancellationToken) is RecoverEntry destroyed)
		{
			return await NotifyService.NotifyAndReturn(executor.Object().DBRef, ErrorMessages.Returns.NoSuchObject,
				$"{destroyed.Name}(#{number.Number}) was destroyed. @recover/detail #{number.Number} shows it, and @recover #{number.Number} brings it back with its snapshots.",
				true);
		}

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor,
			target, LocateFlags.All, async obj =>
			{
				MString output;
				// What %> holds: the ids or token a snapshot function would return, or nothing.
				var value = "";
				try
				{
					var switches = parser.CurrentState.Switches;
					var rhs = parser.CurrentState.ArgumentList.TryGet(1, out var argument) ? argument.Message.ToPlainText() : "";
					var operations = switches.Where(s => s is "CAPTURE" or "LIST" or "PREVIEW" or "RESTORE" or "RESOLVE").ToArray();
					if (operations.Length != 1) throw new SnapshotOperationException("invalid", "Choose one of /capture, /list, /preview, /restore or /resolve.");
					if (operations[0] == "CAPTURE")
					{
						value = (await snapshots.CaptureAsync(actor, obj.Object().DBRef, rhs, ct: cancellationToken)).Id;
						output = MarkupText.Plain("Captured snapshot " + value);
					}
					else if (operations[0] == "RESOLVE")
					{
						await snapshots.ResolveRecoveryAsync(actor, obj.Object().DBRef, rhs, cancellationToken);
						output = MarkupText.Plain("Recovery marker acknowledged; current object kept.");
					}
					else
					{
						var history = await snapshots.ListAsync(actor, obj.Object().DBRef, cancellationToken);
						if (operations[0] == "LIST")
						{
							output = SnapshotListing(obj.Object(), history);
							value = string.Join(' ', history.Snapshots.Select(snapshot => snapshot.Id));
						}
						else
						{
							var parts = rhs.Split(',', 2);
							var saved = history.Snapshots.SingleOrDefault(s => s.Id == parts[0]) ?? throw new SnapshotOperationException("missing", "Snapshot not found.");
							var selection = new SnapshotSelection(saved.DefaultAttributes(), switches.Contains("LOCKS"), switches.Contains("FLAGS"), switches.Contains("NAME"));
							if (operations[0] == "PREVIEW")
							{
								var preview = await snapshots.PreviewAsync(actor, obj.Object().DBRef, saved.Id, selection, cancellationToken);
								output = SnapshotPreviewListing(preview);
								value = preview.Token;
							}
							else
							{
								if (parts.Length != 2) throw new SnapshotOperationException("invalid", "Restore requires snapshot-id,preview-token.");
								var result = await snapshots.RestoreAsync(actor, obj.Object().DBRef, saved.Id, selection, parts[1], cancellationToken);
								output = MarkupText.Plain(result.Completed ? "Restored. Recovery snapshot: " + result.RecoverySnapshotId : result.Error!);
								value = result.Completed ? result.RecoverySnapshotId : "#-1 " + result.Error;
							}
						}
					}
				}
				catch (SnapshotOperationException ex)
				{
					value = "#-1 " + ex.Message;
					output = MarkupText.Plain(value);
				}
				await NotifyService.Notify(executor, output);
				return new CallState(value);
			});
	}

	/// <summary>An object's snapshots, newest last, and any restore still waiting to be resolved.</summary>
	private MString SnapshotListing(SharpObject target, SnapshotHistory history)
	{
		Block snapshots = history.Snapshots.Length == 0
			? new TextBlock(MarkupText.Plain("No snapshots."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Snapshot")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Description")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Taken")) { Wrap = false, Priority = 2 },
				],
				history.Snapshots.Select(snapshot => (IEnumerable<string>)
				[
					snapshot.Id, snapshot.Description,
					DateTimeOffset.FromUnixTimeMilliseconds(snapshot.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"
				]));
		var title = MarkupText.Plain($"Snapshots of {target.Name}(#{target.DBRef.Number})");
		return ServerLayout.Build(history.PendingRecoveryId is { } recovery
			? ServerLayout.Panel(title, snapshots, new Rule(),
				ServerLayout.KeyValues([("Pending recovery", MarkupText.Plain(recovery))]))
			: ServerLayout.Panel(title, snapshots), 78, HouseLook.Look);
	}

	/// <summary>What a restore would change, field by field, then the token that confirms it.</summary>
	private MString SnapshotPreviewListing(SnapshotPreview preview)
	{
		Block changes = preview.Changes.Length == 0
			? new TextBlock(MarkupText.Plain("Nothing would change."))
			: ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Field")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Now")) { Min = 10 },
					new TableColumn(MarkupText.Plain("Restored")) { Min = 10 },
				],
				preview.Changes.Select(change => (IEnumerable<string>)[change.Field, change.Before, change.After]));
		// The token stays outside the frame, on one line, so it copies whole.
		return MarkupText.Join(MarkupText.NewLine, [
			ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain($"Restore preview of {preview.SnapshotId}"), changes), 78, HouseLook.Look),
			MarkupText.Plain("Preview token: " + preview.Token)]);
	}
}
