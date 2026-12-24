using SharpMUSH.Library.Authorization;
using Humanizer;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Handlers;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using System.Diagnostics;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using ConfigGenerated = SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Configuration;
using System.Collections.Immutable;
using System.Buffers;
using System.Collections;
using System.Runtime.InteropServices;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "@SHUTDOWN", Switches = ["PANIC", "REBOOT", "PARANOID"], Behavior = CB.Default,
		CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = ["type"])]
	public async ValueTask<Option<CallState>> Shutdown(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var executorName = executor.Object().Name;

		if (switches.Contains("PANIC"))
		{
			if (!executor.IsGod())
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.ShutdownOnlyGodPanic,
					shouldNotify: true);
			}

			await GameBroadcastService.BroadcastShutdownAsync(executorName, isReboot: false);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownPanicInitiated), executor);
			// In a web-based environment, panic shutdown should trigger immediate termination
			// This would typically be handled by orchestration (Kubernetes, Docker, etc.)
			Logger.LogCritical("PANIC SHUTDOWN initiated by {Executor}", executorName);
		}
		else if (switches.Contains("REBOOT"))
		{
			// PennMUSH's reboot keeps connections; here the connection server holds them while the engine restarts.
			if (!await ServerRestart.RestartAsync(executorName))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownRebootPending), executor);
				return CallState.Empty;
			}

			await Audit.RecordAsync(executor, AuditActions.ServerRestart,
				new AuditTarget(AuditTargetKinds.Server, "engine", "Game engine"));
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownRebootInitiated), executor);
			return CallState.Empty;
		}
		else if (switches.Contains("PARANOID"))
		{
			// The world is always on disk, so there is nothing to save first: the game is shutting down, and says so.
			await GameBroadcastService.BroadcastShutdownAsync(executorName, isReboot: false);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownParanoidInitiated), executor);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownParanoidDatabase), executor);
			Logger.LogWarning("PARANOID SHUTDOWN requested by {Executor}", executorName);
		}
		else
		{
			// Broadcast shutdown to all connected players (PennMUSH src/bsd.c).
			await GameBroadcastService.BroadcastShutdownAsync(executorName, isReboot: false);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownInitiated), executor);
			Logger.LogWarning("SHUTDOWN requested by {Executor}", executorName);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownNoteWebApp), executor);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownNoteOrchestration), executor);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ShutdownNoteNoSave), executor);

		return CallState.Empty;
	}

	[SharpCommand(Name = "@DUMP", Switches = ["PARANOID", "DEBUG", "NOFORK"], Behavior = CB.Default,
		CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = ["type"])]
	public async ValueTask<Option<CallState>> Dump(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		// PennMUSH's dump writes the world out; SharpMUSH's world is always on disk, so its dump is a backup.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await BackupNowAsync(executor);
	}

	/// <summary>
	/// Takes a hot copy of the world into the backup directory, so a snapshot tool has a consistent
	/// one to read while the game runs. <c>@dump</c> does the same.
	///
	/// <para><c>/LIST</c> reports the copies already on disk, newest first. A provider that cannot copy
	/// its own world says why, in its own terms — a database server this game only talks to is not the
	/// same situation as one whose support is not written yet.</para>
	/// </summary>
	[SharpCommand(Name = "@BACKUP", Switches = ["LIST"], Behavior = CB.Default,
		CommandLock = "PERM^server.operate", MinArgs = 0, MaxArgs = 1, ParameterNames = ["page"])]
	public async ValueTask<Option<CallState>> Backup(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (!parser.CurrentState.Switches.Contains("LIST"))
		{
			if ((parser.CurrentState.ArgumentList.GetValueOrDefault(0)?.Message.ToPlainText() ?? "").Length > 0)
			{
				await NotifyService.Notify(executor, "Use @backup with no argument, or @backup/list <page>.");
				return new None();
			}
			return await BackupNowAsync(executor);
		}

		await BackupInventoryAsync(executor, parser.CurrentState.ArgumentList.GetValueOrDefault(0)?.Message.ToPlainText() ?? "");

		return new None();
	}

	/// <summary>Writes a backup for <c>@backup</c> or <c>@dump</c>, with the dump messages and events.</summary>
	private async ValueTask<Option<CallState>> BackupNowAsync(AnySharpObject executor)
	{
		if (!WorldBackupService.IsSupported)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupUnavailableFormat),
				executor, WorldBackupService.UnavailableReason);
			return new None();
		}

		// Said before the copy starts, because a large world takes long enough that silence reads as a
		// wedged command.
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupStarted), executor);

		return await BackupRunner.RunAsync(executor.Object().DBRef) switch
		{
			WorldBackup written => await BackupWrittenAsync(executor, written),
			Error<string> failure => await BackupFailedAsync(executor, failure.Value),
		};
	}

	/// <summary>Reports a finished <c>@backup</c> copy and returns its name.</summary>
	private async ValueTask<Option<CallState>> BackupWrittenAsync(AnySharpObject executor, WorldBackup written)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupCompleteFormat),
			executor, written.Name, DescribeBytes(written.SizeBytes), WorldBackupService.Keep);
		return new CallState(written.Name);
	}

	/// <summary>Reports why <c>@backup</c> wrote no copy.</summary>
	private async ValueTask<Option<CallState>> BackupFailedAsync(AnySharpObject executor, string reason)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupFailedFormat), executor,
			reason);
		return new None();
	}

	/// <summary>Byte count at a size a wizard reading it in a terminal can take in at a glance.</summary>
	private static string DescribeBytes(long bytes) => bytes switch
	{
		>= 1024L * 1024 * 1024 => $"{bytes / (double)(1024L * 1024 * 1024):F1} GB",
		>= 1024 * 1024 => $"{bytes / (double)(1024 * 1024):F1} MB",
		>= 1024 => $"{bytes / 1024.0:F1} KB",
		_ => $"{bytes} B"
	};

	/// <summary>
	/// PennMUSH's consistency check, for a world LMDB keeps consistent as it writes: <c>@dbck</c> tells the owners
	/// of disconnected rooms about them, then reads the newest backup through, so a damaged copy is found before
	/// it is needed, and raises <c>DB`DBCK</c> when it passes.
	/// </summary>
	[SharpCommand(Name = "@DBCK", Switches = [], Behavior = CB.Default, CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> DatabaseCheck(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		// dbck() (src/destroy.c:1081): the room check is the part of Penn's pass a world still needs.
		await ConnectedRoomCheck.WarnOwnersAsync(Mediator, NotifyService, PermissionService, ConnectionService,
			new DBRef((int)Configuration.CurrentValue.Database.BaseRoom),
			Configuration.CurrentValue.Database.ExitsConnectRooms);
		return await WorldBackupService.CheckLatestAsync() switch
		{
			WorldBackupCheck check => await BackupCheckedAsync(executor, check),
			Error<string> failure => await BackupCheckFailedAsync(executor, failure.Value)
		};
	}

	private async ValueTask<Option<CallState>> BackupCheckedAsync(AnySharpObject executor, WorldBackupCheck check)
	{
		await EventService.TriggerEventAsync(SharpEvents.DbDbck, executor.Object().DBRef);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupCheckedFormat), executor,
			check.Backup.Name, check.Tables, check.Entries);
		return new CallState(check.Backup.Name);
	}

	private async ValueTask<Option<CallState>> BackupCheckFailedAsync(AnySharpObject executor, string reason)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BackupCheckFailedFormat), executor,
			reason);
		return new None();
	}

	/// <remarks>
	/// PennMUSH <c>purge()</c> (<c>src/destroy.c</c>): one pass over the database, advancing objects
	/// marked <c>GOING</c> to <c>GOING_TWICE</c> and freeing the ones that already reached
	/// <c>GOING_TWICE</c>. Two passes, so an accidental <c>@destroy</c> stays recoverable via
	/// <c>@undestroy</c> for a whole purge interval. A special object that somehow got marked is
	/// spared rather than freed.
	/// <para>Given an object or a bulk switch it removes recover entries instead, as RhostMUSH's @purge does; see
	/// <c>RecoverCommands.cs</c>.</para>
	/// </remarks>
	[SharpCommand(Name = "@PURGE", Switches = ["CONFIRM", "ALL", "TIME", "TYPE", "OWNER"], Behavior = CB.Default, CommandLock = "PERM^server.operate",
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Purge(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches.ToArray();
		var argument = parser.CurrentState.ArgumentList.TryGet(0, out var first) ? first.Message!.ToPlainText().Trim() : string.Empty;
		if (switches.Length > 0 || argument.Length > 0)
		{
			var output = await PurgeRecoverListAsync(parser, executor, switches, argument);
			await NotifyService.Notify(executor, output);
			return new CallState(output);
		}

		await ObjectDestructionService.PurgeAsync(parser);

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PurgeComplete), executor);

		return CallState.Empty;
	}

	[SharpCommand(Name = "@READCACHE", Switches = [], Behavior = CB.Default, CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> ReadCache(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (TextFileService == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ReadCacheServiceNotAvailable), executor);
			return CallState.Empty;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ReadCacheReindexing), executor);

		var startTime = DateTime.UtcNow;
		try
		{
			await TextFileService.ReindexAsync();
			var elapsed = DateTime.UtcNow - startTime;
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ReadCacheCompleteFormat), executor, elapsed.TotalMilliseconds.ToString("F0"));
		}
		catch (Exception ex)
		{
			var elapsed = DateTime.UtcNow - startTime;
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ReadCacheErrorFormat), executor, elapsed.TotalMilliseconds.ToString("F0"), ex.Message);
		}

		return CallState.Empty;
	}

	[SharpCommand(Name = "@KICK", Switches = [], Behavior = CB.Default, CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = ["player"])]
	public async ValueTask<Option<CallState>> Kick(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;

		if (args.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.KickUsage), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var playerArg = args["0"].Message.ToPlainText();
		return await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, playerArg) switch
		{
			AnySharpObject and SharpPlayer playerObj => await KickAsync(executor, playerObj),
			AnySharpObject => throw new InvalidOperationException("A player lookup found something that is not a player."),
			Error<CallState> error => error.Value
		};
	}

	private async ValueTask<Option<CallState>> KickAsync(AnySharpObject executor, SharpPlayer playerObj)
	{
		var targetDbRef = playerObj.Object.DBRef;

		var connections = await ConnectionService.Get(targetDbRef).ToListAsync();
		// Every connection is going, so none of them is told the others partially disconnected.
		foreach (var cd in connections)
		{
			cd.Metadata[ConnectionStateEventHandler.LeavingMetadata] = "1";
		}

		var any = false;
		foreach (var cd in connections)
		{
			any = true;
			await NotifyService.NotifyLocalized(cd.Handle, nameof(ErrorMessages.Notifications.YouHaveBeenDisconnected));
			await ConnectionService.Disconnect(cd.Handle);
		}

		if (!any)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PlayerNotConnected), executor);
		}

		return CallState.Empty;
	}

	[SharpCommand(Name = "@BOOT", Switches = ["PORT", "ME", "SILENT"], Behavior = CB.Default, MinArgs = 0, MaxArgs = 0, ParameterNames = ["player"])]
	public async ValueTask<Option<CallState>> Boot(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var args = parser.CurrentState.ArgumentList;
		var silent = switches.Contains("SILENT");

		List<long> targetHandles = [];

		if (switches.Contains("ME"))
		{
			return await BootIdleSelves(executor, silent);
		}
		else if (switches.Contains("PORT"))
		{
			if (args.Count == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootPortUsage), executor);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			}
			var portText = args["0"].Message.ToPlainText();
			if (!long.TryParse(portText, out var handle))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootDescriptorMustBeNumber), executor);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			}
			if (ConnectionService.Get(handle) is not null)
			{
				targetHandles.Add(handle);
			}
			else
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootNoSuchDescriptorFormat), executor, handle);
				return CallState.Empty;
			}
		}
		else
		{
			if (args.Count == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootUsage), executor);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			}
			var playerArg = args["0"].Message.ToPlainText();
			switch (await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, playerArg))
			{
				case AnySharpObject and SharpPlayer playerObj:
					// Boot only the last active connection to match PennMUSH behavior
					var lastConnection = await ConnectionService.Get(playerObj.Object.DBRef).LastOrDefaultAsync();
					if (lastConnection is not null)
					{
						targetHandles.Add(lastConnection.Handle);
					}

					break;
				case AnySharpObject:
					throw new InvalidOperationException("A player lookup found something that is not a player.");
				case Error<CallState> error:
					return error.Value;
			}

			if (targetHandles.Count == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PlayerNotConnected), executor);
				return CallState.Empty;
			}
		}

		// PennMUSH's Can_Boot: anyone may boot their own connections; anyone else's takes the Boot power, or
		// players.moderate here, where the moderation half of WIZARD lives.
		var executorRef = executor.Object().DBRef;
		var targets = targetHandles
			.Select(handle => ConnectionService.Get(handle))
			.OfType<IConnectionService.ConnectionData>()
			.ToList();

		if (targets.Any(connection => connection.Ref is not { } owner || owner.Number != executorRef.Number)
			&& await PermissionService.Check(executor, Requires.Any(PortalPermission.PlayersModerate, PortalPermission.GamePower("Boot")))
				is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		// RhostMUSH's NO_BOOT: game.noboot shields its holder from booters it reaches.
		foreach (var connection in targets)
		{
			if (connection.Ref is not { } booted || booted.Number == executorRef.Number) continue;
			if (await Mediator.Send(new GetObjectNodeQuery(booted)) is AnySharpObject bootedObject
				&& await bootedObject.ShieldedFrom(PortalPermission.NoBoot, executor))
				return await NotifyService.PermissionDenied(executor, PermissionRefusal.Shielded(bootedObject, PortalPermission.NoBoot));
		}

		foreach (var handle in targetHandles)
		{
			if (ConnectionService.Get(handle)?.Ref is { } booted && booted.Number != executorRef.Number
				&& await Mediator.Send(new GetObjectNodeQuery(booted)) is AnySharpObject bootedPlayer)
			{
				await Audit.RecordAsync(executor, AuditActions.PlayerBoot, AuditTargets.Of(bootedPlayer),
					silent ? $"descriptor {handle}, silent" : $"descriptor {handle}");
			}

			if (!silent)
			{
				await NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.YouHaveBeenDisconnected));
			}
			await ConnectionService.Disconnect(handle);

			// Tell ConnectionServer to close the actual socket connection (mirrors the QUIT path in
			// SocketCommands.cs) — ConnectionService.Disconnect alone only updates server-side state
			// and does not close the socket.
			if (MessageBus != null)
			{
				await MessageBus.Publish(new DisconnectConnectionMessage(handle, "BOOT"));
			}
		}

		return CallState.Empty;
	}

	/// <summary>
	/// PennMUSH's <c>@boot/me</c> (<c>boot_player</c> with <c>idleonly</c>): the player's least idle connection
	/// stays, and every other one of theirs idle for more than a minute is closed.
	/// </summary>
	private async ValueTask<Option<CallState>> BootIdleSelves(AnySharpObject executor, bool silent)
	{
		var connections = await ConnectionService.Get(executor.Object().DBRef).ToListAsync();
		var idle = IdleSelves([.. connections.Select(connection => (connection.Handle, connection.Idle))]);

		foreach (var handle in idle)
		{
			if (!silent)
			{
				await NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.YouHaveBeenDisconnected));
			}
			await ConnectionService.Disconnect(handle);
			if (MessageBus != null)
			{
				await MessageBus.Publish(new DisconnectConnectionMessage(handle, "BOOT"));
			}
		}

		await (idle.Count switch
		{
			0 => NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootNoIdleSelves), executor),
			1 => NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootIdleSelf), executor),
			var count => NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BootIdleSelvesFormat), executor, count)
		});

		return CallState.Empty;
	}

	/// <summary>The handles <c>@boot/me</c> closes: all but the least idle, if idle for more than a minute.</summary>
	internal static IReadOnlyList<long> IdleSelves(IReadOnlyList<(long Handle, TimeSpan? Idle)> connections)
		=> [.. connections
			.OrderBy(connection => connection.Idle ?? TimeSpan.MaxValue)
			.Skip(1)
			.Where(connection => connection.Idle > TimeSpan.FromSeconds(60))
			.Select(connection => connection.Handle)];

	[SharpCommand(Name = "@UPTIME", Output = CommandOutput.Value, Switches = ["MORTAL"], Behavior = CB.Default, MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Uptime(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var data = (await ObjectDataService.GetExpandedServerDataAsync<UptimeData>())!;
		var upSince = data.StartTime;
		var lastReboot = data.LastRebootTime.Humanize();
		var reboots = data.Reboots.ToString();
		var now = DateTimeOffset.UtcNow;
		var nextPurge = (data.NextPurgeTime - DateTimeOffset.Now).Humanize();
		var nextWarning = (data.NextWarningTime - DateTimeOffset.Now).Humanize();
		var uptime = (DateTimeOffset.Now - data.StartTime).Humanize();

		var details = $"""
		                          Up since: {upSince}
		                       Last Reboot: {lastReboot}
		                     Total Reboots: {reboots}
		                          Time now: {now}
		                        Next Purge: {nextPurge}
		                     Next Warnings: {nextWarning}
		                  SharpMUSH Uptime: {uptime}
		               """;

		await NotifyService.Notify(executor, details, executor);

		// The start time, as uptime() gives it; the report is only shown.
		var output = new CallState(data.StartTime.ToUnixTimeSeconds().ToString());
		if (!await executor.Can(PortalPermission.ServerOperate) || parser.CurrentState.Switches.Contains("MORTAL"))
		{
			return output;
		}

		var process = Process.GetCurrentProcess();
		var pid = process.Id;
		var memoryUsage = process.WorkingSet64.Bytes().Humanize("0.00");
		var peakMemoryUsage = process.PeakWorkingSet64.Bytes().Humanize("0.00");
		var paged = process.PagedMemorySize64.Bytes().Humanize("0.00");
		var peakPaged = process.PeakPagedMemorySize64.Bytes().Humanize("0.00");

		var extra = $"""

		                    Process ID: {pid}
		                  Memory Usage: {memoryUsage}
		             Peak Memory Usage: {peakMemoryUsage}
		                  Paged Memory: {paged}
		             Peak Paged Memory: {peakPaged}
		             """;

		await NotifyService.Notify(executor, extra, executor);

		return output;
	}

	[SharpCommand(Name = "@LOG", Switches = ["CHECK", "CMD", "CONN", "ERR", "TRACE", "WIZ", "RECALL"],
		Behavior = CB.Default | CB.NoGagged, CommandLock = "PERM^server.operate", MinArgs = 0, ParameterNames = ["type", "message"])]
	public async ValueTask<Option<CallState>> Log(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;

		var category = switches.Contains("CHECK") ? "Check" :
									 switches.Contains("CMD") ? "Command" :
									 switches.Contains("CONN") ? "Connection" :
									 switches.Contains("ERR") ? "Error" :
									 switches.Contains("TRACE") ? "Trace" :
									 switches.Contains("WIZ") ? "Wizard" :
									 "Command"; // Default to Command log

		if (switches.Contains("RECALL"))
		{
			var countArg = parser.CurrentState.ArgumentList.TryGet(0, out var countCallState)
				? countCallState!.Message.ToPlainText()
				: "100";

			if (!int.TryParse(countArg, out var count))
			{
				count = 100;
			}

			count = Math.Max(1, Math.Min(count, 1000));

			var shown = 0;
			var lines = new System.Text.StringBuilder();
			await foreach (var log in Mediator.CreateStream(new GetConnectionLogsQuery(category, 0, count)))
			{
				shown++;
				var timestamp = log.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
				var message = log.Message ?? log.MessageTemplate ?? "(no message)";
				lines.AppendLine($"[{timestamp}] {message}");
			}

			if (shown == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NoLogEntriesForCategoryFormat), executor, category);
				return CallState.Empty;
			}

			await NotifyService.Notify(executor,
				$"--- Log entries for {category} (showing {shown}) ---{Environment.NewLine}{lines.ToString().TrimEnd()}", executor);
			return CallState.Empty;
		}

		var logMessageArg = parser.CurrentState.ArgumentList.TryGet(0, out var logCallState);

		if (!logMessageArg || string.IsNullOrWhiteSpace(logCallState!.Message.ToPlainText()))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LogUsage), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var logMessage = logCallState!.Message;

		using (Logger.BeginScope(new Dictionary<string, string>
		{
			["Category"] = category,
			["ExecutorDBRef"] = executor.Object().DBRef.ToString(),
			["ExecutorName"] = executor.Object().Name
		}))
		{
			Logger.LogInformation("{LogMessage}", MarkupTextSerializer.Serialize(logMessage));
		}

		// PennMUSH spec: log`<type> (message). Only @log raises it: the server's own log lines go to Serilog.
		await EventService.TriggerEventAsync(category switch
		{
			"Check" => SharpEvents.LogCheck,
			"Connection" => SharpEvents.LogConn,
			"Error" => SharpEvents.LogErr,
			"Trace" => SharpEvents.LogTrace,
			"Wizard" => SharpEvents.LogWiz,
			_ => SharpEvents.LogCmd
		}, executor.Object().DBRef, logMessage.ToPlainText());

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.MessageLoggedToCategoryFormat), executor, category);
		return CallState.Empty;
	}

	[SharpCommand(Name = "@ENABLE", Switches = [], Behavior = CB.Default | CB.NoGagged, CommandLock = "PERM^config.admin",
		MinArgs = 1, MaxArgs = 1, ParameterNames = ["command"])]
	public async ValueTask<Option<CallState>> Enable(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> await ToggleConfigOptionAsync(parser, enable: true);

	[SharpCommand(Name = "@DISABLE", Switches = [], Behavior = CB.Default, CommandLock = "PERM^config.admin",
		MinArgs = 1, MaxArgs = 1, ParameterNames = ["command"])]
	public async ValueTask<Option<CallState>> Disable(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> await ToggleConfigOptionAsync(parser, enable: false);

	/// <summary>
	/// PennMUSH's <c>do_enable</c> (<c>src/conf.c:1780</c>): <c>@config/set &lt;option&gt;=yes|no</c> for
	/// an on/off option, answered "Enabled." or "Disabled.".
	/// </summary>
	private async ValueTask<Option<CallState>> ToggleConfigOptionAsync(IMUSHCodeParser parser, bool enable)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var optionName = parser.CurrentState.ArgumentList.GetValueOrDefault(0)?.Message.ToPlainText().Trim();
		if (string.IsNullOrEmpty(optionName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EnableDisableUsageSyntaxFormat), executor, enable ? "enable" : "disable");
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		if (ConfigWriter.PropertyFor(optionName) is not { } property || !CanViewConfigOption(executor, property))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EnableDisableNoOptionFormat), executor, optionName);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		var name = ConfigGenerated.ConfigMetadata.PropertyMetadata[property].Name;
		if (!ConfigWriter.IsSettable(property))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigOptionNotSettableFormat), executor, name);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (ConfigGenerated.ConfigAccessor.GetPropertyType(property) != typeof(bool))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EnableDisableNotBooleanFormat), executor, name);
			return new CallState(ErrorMessages.Returns.InvalidType);
		}

		var before = await ConfigWriter.CurrentAsync();
		return await ConfigWriter.SetAsync(property, enable) switch
		{
			SharpMUSHOptions updated => await ConfigToggledAsync(executor, name, enable, before, updated, parser.HouseLook()),
			Error<string> error => await ConfigRefusedAsync(executor, name, enable ? "yes" : "no", error.Value)
		};
	}

	/// <summary>Reports the option toggled, then, as <c>@config/set</c> does, what its tighter value finds already in the game.</summary>
	private async ValueTask<CallState> ConfigToggledAsync(AnySharpObject executor, string name, bool enable,
		SharpMUSHOptions before, SharpMUSHOptions updated, LayoutTheme look)
	{
		Logger.LogInformation("{Option} {State} by {Executor}", name, enable ? "ENABLED" : "DISABLED", executor.Object().Name);
		await NotifyService.NotifyLocalized(executor,
			enable ? nameof(ErrorMessages.Notifications.ConfigOptionEnabled) : nameof(ErrorMessages.Notifications.ConfigOptionDisabled), executor);
		foreach (var report in await ConfigConflicts.FindAsync(before, updated, ExecutionBudget.CurrentToken))
		{
			await NotifyConflictsAsync(executor, report, look);
		}

		return new CallState(enable ? "1" : "0");
	}

	/// <summary>
	/// <c>@config/set</c> and <c>@config/save</c>, after <c>cmd_config</c>'s permission checks: find the
	/// option, refuse the ones <c>config_set</c> keeps out of a command's reach, parse the value for the
	/// option's type, and store it.
	/// </summary>
	private async ValueTask<CallState> SetConfigOptionAsync(AnySharpObject executor,
		string optionName, string? value, bool save, LayoutTheme look)
	{
		// config_set's restrict_command pseudo-option (conf.c:866-896), which cmd_config reaches on its
		// second try (cmds.c:334-335).
		if (optionName.Equals("restrict_command", StringComparison.OrdinalIgnoreCase))
		{
			return await SetCommandRestrictionAsync(executor, value, save);
		}

		if (ConfigWriter.PropertyFor(optionName) is not { } property || value is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigCouldntSet), executor);
			return new CallState(ErrorMessages.Returns.NoSuchConfigOption);
		}

		var name = ConfigGenerated.ConfigMetadata.PropertyMetadata[property].Name;
		if (ConfigOptionWriter.DatabaseSettings.Contains(property))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigOptionIsDatabaseSettingFormat), executor, name);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (!ConfigWriter.IsSettable(property))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigOptionNotSettableFormat), executor, name);
			if (ConfigGenerated.ConfigMetadata.PropertyMetadata[property].ReadOnly is { } setBy)
			{
				await NotifyService.Notify(executor, setBy, executor);
			}

			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (!ConfigWriter.TryParse(property, value, out var parsed))
		{
			return await ConfigRefusedAsync(executor, name, value, reason: null);
		}

		var before = await ConfigWriter.CurrentAsync();
		return await ConfigWriter.SetAsync(property, parsed) switch
		{
			SharpMUSHOptions updated => await ConfigSetWithConflictsAsync(executor, name,
				AppliedText(updated, property, parsed, value), save, before, updated, look),
			Error<string> error => await ConfigRefusedAsync(executor, name, value, error.Value)
		};
	}

	/// <summary>
	/// Reports the option set, then what is already in the world that its tighter value conflicts with: names,
	/// attribute counts and values kept from before, or logged pages the next purge deletes.
	/// </summary>
	private async ValueTask<CallState> ConfigSetWithConflictsAsync(AnySharpObject executor, string name, string value,
		bool save, SharpMUSHOptions before, SharpMUSHOptions updated, LayoutTheme look)
	{
		var result = await ConfigSetAsync(executor, name, value, save);
		foreach (var report in await ConfigConflicts.FindAsync(before, updated, ExecutionBudget.CurrentToken))
		{
			await NotifyConflictsAsync(executor, report, look);
		}

		return result;
	}

	/// <summary>
	/// <c>@config/preview &lt;option&gt;=&lt;value&gt;</c> (a SharpMUSH extension): what already in the world would
	/// conflict with the value, without setting it. Answers the number found.
	/// </summary>
	private async ValueTask<CallState> PreviewConfigOptionAsync(AnySharpObject executor, string optionName, string? value,
		LayoutTheme look)
	{
		if (optionName.Length == 0 || value is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigPreviewUsage), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		// restrict_command is @config/set's pseudo-option: it restricts a command and leaves nothing stored to conflict.
		if (optionName.Equals("restrict_command", StringComparison.OrdinalIgnoreCase))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigConflictNotCheckedFormat), executor, "restrict_command");
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		if (ConfigWriter.PropertyFor(optionName) is not { } property)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigNoOptionFormat), executor, optionName);
			return new CallState(ErrorMessages.Returns.NoSuchConfigOption);
		}

		var name = ConfigGenerated.ConfigMetadata.PropertyMetadata[property].Name;
		if (!ConfigConflicts.CheckedProperties.Contains(property))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigConflictNotCheckedFormat), executor, name);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		if (!ConfigWriter.TryParse(property, value, out var parsed))
		{
			return await ConfigRefusedAsync(executor, name, value, reason: null);
		}

		return await ConfigWriter.PreviewAsync(property, parsed) switch
		{
			SharpMUSHOptions proposed => await ConfigConflicts.MeasureAsync(property, proposed, ExecutionBudget.CurrentToken) switch
			{
				ConfigConflictReport report => await PreviewedAsync(executor, report, look),
				NotFound => new CallState(ErrorMessages.Returns.InvalidArguments)
			},
			Error<string> error => await ConfigRefusedAsync(executor, name, value, error.Value)
		};
	}

	private async ValueTask<CallState> PreviewedAsync(AnySharpObject executor, ConfigConflictReport report, LayoutTheme look)
	{
		if (report.Total == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigConflictNoneFormat), executor,
				report.Option, report.Value);
		}
		else
		{
			await NotifyConflictsAsync(executor, report, look);
		}

		return new CallState(report.Total.ToString(System.Globalization.CultureInfo.InvariantCulture));
	}

	/// <summary>
	/// One report: a line saying what conflicts and what happens to it, then a table of the largest of them (none for
	/// logged pages, which only their owners may read), then how many more there are.
	/// </summary>
	private async ValueTask NotifyConflictsAsync(AnySharpObject executor, ConfigConflictReport report, LayoutTheme look)
	{
		await NotifyService.NotifyLocalized(executor, ConflictMessageKey(report.Kind), executor, report.Total, report.Value);
		if (report.Examples.Count == 0) return;

		var measure = report.Kind switch
		{
			ConfigConflictKind.AttributesPerObject => "Attributes",
			ConfigConflictKind.AttributeValueLength => "Bytes",
			_ => "Characters"
		};
		// A name with a space is listed by name alone: its length says nothing about the rule it breaks.
		var size = (TableColumn?)(report.Kind == ConfigConflictKind.PlayerNameSpaces
			? null
			: new TableColumn(MarkupText.Plain(measure)) { Alignment = Alignment.Right, Wrap = false });
		var attributes = report.Kind == ConfigConflictKind.AttributeValueLength;
		ImmutableArray<TableColumn> columns =
		[
			new TableColumn(MarkupText.Plain("Object")) { Min = 8 },
			.. attributes ? [new TableColumn(MarkupText.Plain("Attribute")) { Min = 8 }] : Array.Empty<TableColumn>(),
			.. size is null ? Array.Empty<TableColumn>() : [size]
		];
		var rows = report.Examples.Select(example => (IEnumerable<string>)
		[
			example.Object,
			.. attributes ? [example.Attribute ?? ""] : Array.Empty<string>(),
			.. size is null ? Array.Empty<string>() : [example.Measure.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)]
		]);
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
			MarkupText.Plain($"{report.Option}={report.Value}"),
			ServerLayout.Listing(columns, rows)), 78, look), executor);

		if (report.Total > report.Examples.Count)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigConflictMoreFormat), executor,
				report.Total - report.Examples.Count);
		}
	}

	private static string ConflictMessageKey(ConfigConflictKind kind) => kind switch
	{
		ConfigConflictKind.PlayerNameSpaces => nameof(ErrorMessages.Notifications.ConfigConflictNameSpacesFormat),
		ConfigConflictKind.PlayerNameLength => nameof(ErrorMessages.Notifications.ConfigConflictNameLengthFormat),
		ConfigConflictKind.AttributesPerObject => nameof(ErrorMessages.Notifications.ConfigConflictAttributeCountFormat),
		ConfigConflictKind.AttributeValueLength => nameof(ErrorMessages.Notifications.ConfigConflictValueLengthFormat),
		_ => nameof(ErrorMessages.Notifications.ConfigConflictPageLogFormat)
	};

	/// <summary>
	/// <c>@config/set restrict_command=&lt;command&gt; &lt;restriction&gt;</c>: the command's name up to the
	/// first space, and the restriction <c>restrict_command</c> reads (<c>src/conf.c:866-896</c>). A name
	/// that finds no command, a missing restriction, or one that is neither restriction words nor a lock
	/// is "Couldn't set that option.".
	/// <para>
	/// PennMUSH applies it to the live command table and, for <c>/save</c> only, appends the line to
	/// <c>mush.cnf</c>. Here it becomes the command's entry in <c>command_restrictions</c>, stored as every
	/// <c>@config/set</c> is, and the setting is applied before the command answers — so it replaces the
	/// command's restriction just as PennMUSH's does, and lasts across a restart.
	/// </para>
	/// </summary>
	private async ValueTask<CallState> SetCommandRestrictionAsync(AnySharpObject executor, string? value, bool save)
	{
		var text = value?.Trim() ?? "";
		var space = text.IndexOfAny([' ', '\t']);
		var name = space < 0 ? "" : text[..space];
		var restriction = space < 0 ? "" : text[(space + 1)..].Trim();
		if (restriction.Length == 0 || !await IsValidRestrictionAsync(executor, name, restriction))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigCouldntSet), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var updated = await ConfigWriter.UpdateAsync(current =>
		{
			var restrictions = current.Restriction.CommandRestrictions
				.Where(entry => !entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
				.ToDictionary(entry => entry.Key, entry => entry.Value);
			restrictions[name] = [restriction];
			return current with { Restriction = current.Restriction with { CommandRestrictions = restrictions } };
		});
		// The reload reapplies the setting only when it changed. Applied here as well, because
		// restrict_command replaces the command's restriction even when the line is one already set,
		// and because the reload's own pass is not awaited.
		await ApplyConfiguredRestrictionsAsync(updated.Restriction.CommandRestrictions);

		return await ConfigSetAsync(executor, "restrict_command", text, save);
	}

	private async ValueTask<CallState> ConfigSetAsync(AnySharpObject executor, string name, string value, bool save)
	{
		Logger.LogInformation("Config option '{Option}' set to '{Value}'{Saved} by {Executor}",
			name, value, save ? " and saved" : "", executor.Object().Name);
		await Audit.RecordAsync(executor, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, name), value);
		await NotifyService.NotifyLocalized(executor,
			save ? nameof(ErrorMessages.Notifications.ConfigOptionSetAndSaved) : nameof(ErrorMessages.Notifications.ConfigOptionSet), executor);
		return new CallState(ConfigWriter.PropertyFor(name) is { } property && IsMarkupOption(property) ? ConfigMarkup.Read(value) : MarkupText.Plain(value));
	}

	/// <summary>
	/// The text <c>@config/set</c> stores for <paramref name="value"/>: a formatted option (<c>SharpConfig Markup</c>)
	/// keeps its formatting (<see cref="ConfigMarkup.Store"/>), any other option takes the plain text.
	/// </summary>
	private string? ConfigInput(string optionName, MString? value)
		=> value is null ? null
			: ConfigWriter.PropertyFor(optionName) is { } property && IsMarkupOption(property) ? ConfigMarkup.Store(value)
			: value.ToPlainText();

	private static bool IsMarkupOption(string property)
		=> ConfigGenerated.ConfigMetadata.PropertyMetadata.TryGetValue(property, out var option) && option.Markup;

	private async ValueTask<CallState> ConfigRefusedAsync(AnySharpObject executor, string name, string value, string? reason)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigInvalidValueFormat), executor, name, value);
		if (reason is not null)
		{
			await NotifyService.Notify(executor, reason, executor);
		}

		return new CallState(ErrorMessages.Returns.InvalidArguments);
	}

	/// <summary>
	/// The option's value as stored: <paramref name="given"/> as typed, unless the declared range moved it.
	/// </summary>
	private static string AppliedText(SharpMUSHOptions updated, string property, object? parsed, string given)
		=> ConfigGenerated.ConfigAccessor.GetValue(updated, property) is var applied && Equals(applied, parsed)
			? given
			: Convert.ToString(applied, System.Globalization.CultureInfo.InvariantCulture) ?? given;

	private static bool CanViewConfigOption(AnySharpObject viewer, string property)
		=> !ConfigOptionWriter.GodOnlyOptions.Contains(property) || viewer.IsGod();

	/// <remarks>
	/// PennMUSH <c>cmd_restart</c> (<c>src/cmds.c:1355-1361</c>): <c>/all</c> is <c>do_allrestart</c>
	/// (<c>src/cque.c:2366-2386</c>), anything else <c>do_restart_com</c> (<c>src/cque.c:2408-2449</c>).
	/// A restart is <c>do_halt</c> (<see cref="HaltQueuesAsync"/>) followed by <c>@STARTUP</c>.
	/// </remarks>
	[SharpCommand(Name = "@RESTART", Switches = ["ALL"], Behavior = CB.Default | CB.NoGagged, MinArgs = 0, MaxArgs = 1, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Restart(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;

		if (switches.Contains("ALL"))
		{
			if (!await HaltsAnything(executor))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.RestartWorldPowerDenied), executor);
				return new CallState(ErrorMessages.Returns.PermissionDenied);
			}

			// do_allrestart is do_allhalt, announcement and all, and then the restart.
			await HaltWorldAsync(executor);

			// Penn queues each STARTUP and tells each player in the same pass, so every player hears
			// of the restart before any STARTUP has run. These run in place, so the notices go first.
			var executorName = executor.Object().Name;
			await foreach (var obj in Mediator.CreateStream(new GetAllTypedObjectsQuery()).Where(obj => obj.IsPlayer))
			{
				await NotifyService.NotifyLocalized(obj, nameof(ErrorMessages.Notifications.GloballyRestartedByFormat),
					executor, executorName);
			}

			// Then run @STARTUP on every object — the same pass used at boot, so global
			// @function registrations etc. re-establish identically. Errors are swallowed.
			await StartupAttributeRunner.RunAllAsync(parser, Mediator, AttributeService, executor);

			return CallState.Empty;
		}

		// do_restart_com (src/cque.c:2412-2414): no object restarts the enactor, without a word of its own.
		var targetName = args.GetValueOrDefault("0")?.Message.ToPlainText();
		if (string.IsNullOrEmpty(targetName))
		{
			await HaltQueuesAsync(executor);
			await RunStartupsAsync(parser, executor, executor);
			return CallState.Empty;
		}

		var maybeTarget = await LocateService.LocateAndNotifyIfInvalid(
			parser,
			executor,
			executor,
			targetName,
			LocateFlags.All);

		if (maybeTarget is not AnySharpObject target)
		{
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		if (await PermissionService.Check(executor, Requires.ControlOf(target, HaltAnything)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		var targetObject = target.Object();
		var executorObject = executor.Object();
		var owner = (await targetObject.Owner.WithCancellation(CancellationToken.None)).Object;
		var dbref = $"#{targetObject.DBRef.Number}";

		// src/cque.c:2423-2445, which compares the owner with the enactor itself.
		if (owner.DBRef.Number != executorObject.DBRef.Number)
		{
			if (target.IsPlayer)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AllObjectsForPlayerRestartingFormat),
					executor, targetObject.Name);
				await NotifyService.NotifyLocalized(target, nameof(ErrorMessages.Notifications.AllYourObjectsRestartingByFormat),
					executor, executorObject.Name);
			}
			else
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.RestartingOthersObjectFormat),
					executor, owner.Name, targetObject.Name, dbref);
				await NotifyService.NotifyLocalized(owner.DBRef, nameof(ErrorMessages.Notifications.RestartingObjectByFormat),
					sender: executor, targetObject.Name, dbref, executorObject.Name);
			}
		}
		else if (targetObject.DBRef.Number == executorObject.DBRef.Number)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AllYourObjectsRestarting), executor);
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.RestartingObjectFormat),
				executor, targetObject.Name, dbref);
		}

		await HaltQueuesAsync(target);
		await RunStartupsAsync(parser, executor, target);
		return CallState.Empty;
	}

	/// <summary>
	/// PennMUSH <c>do_raw_restart</c> (<c>src/cque.c:2389-2403</c>): a player's restart runs the
	/// <c>@STARTUP</c> of everything they own, themselves included; anything else runs its own. Never
	/// inherited, and errors are non-fatal.
	/// </summary>
	private async ValueTask RunStartupsAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject victim)
	{
		var victimRef = victim.Object().DBRef;
		if (!victim.IsPlayer)
		{
			await RunStartupAsync(parser, executor, victim);
			return;
		}

		// Seeded from the owner index rather than a world scan, in the same ascending dbref order. Read
		// before any @STARTUP runs, since one may change ownership; each object's owner is asked again
		// when its turn comes, as the scan asked it then.
		var owned = await Mediator.CreateStream(new GetFilteredObjectsQuery(new ObjectSearchFilter { Owner = victimRef }))
			.Select(obj => obj.DBRef)
			.ToArrayAsync();
		foreach (var dbref in owned)
		{
			if (await Mediator.Send(new GetObjectNodeQuery(dbref)) is not AnySharpObject obj) continue;
			var owner = await obj.Object().Owner.WithCancellation(CancellationToken.None);
			if (owner.Object.DBRef.Number == victimRef.Number)
			{
				await RunStartupAsync(parser, executor, obj);
			}
		}
	}

	private async ValueTask RunStartupAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject obj)
	{
		// do_raw_restart skips a HALTed object (src/cque.c:2394, :2399).
		if (await obj.HasFlag("HALT")) return;

		try
		{
			await AttributeService.EvaluateAttributeFunctionAsync(
				parser, executor, obj, "STARTUP",
				new Dictionary<string, CallState>(),
				evalParent: false);
		}
		catch
		{
			// Ignore @STARTUP errors - they're non-fatal
		}
	}

	/// <summary>
	/// Line-for-line the shape of PennMUSH's <c>do_version</c> (src/version.c): the game's name, the
	/// address <em>only when one is configured</em>, the restart time, then the version banner — which is
	/// the very string <c>version()</c> returns, exactly as PennMUSH's <c>fun_version</c> and
	/// <c>do_version</c> both format from VERSION/PATCHLEVEL/PATCHDATE.
	/// </summary>
	[SharpCommand(Name = "@VERSION", Output = CommandOutput.Value, Switches = [], Behavior = CB.Default, MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Version(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var uptimeData = await ObjectDataService.GetExpandedServerDataAsync<UptimeData>();
		var net = Configuration.CurrentValue.Net;

		var lines = new List<MString> { MarkupText.Plain($"You are connected to {net.MudName}") };

		// PennMUSH: `if (MUDURL && *MUDURL)`. An unset mud_url means the game has no published address,
		// which is not the same fact as "the address is Unknown" — so the line is omitted, not filled in.
		if (!string.IsNullOrWhiteSpace(net.MudUrl))
		{
			lines.Add(MarkupText.Plain($"Address: {net.MudUrl}"));
		}

		if (uptimeData != null)
		{
			lines.Add(MarkupText.Plain($"Last restarted: {uptimeData.LastRebootTime:ddd MMM dd HH:mm:ss yyyy}"));
		}

		lines.Add(MarkupText.Plain(Implementation.Generated.VersionInfo.Version));

		var result = MarkupText.Join(MarkupText.NewLine, lines);

		await NotifyService.Notify(executor, result, executor);

		// The version string, as version() gives it; the rest is only shown.
		return new CallState(Implementation.Generated.VersionInfo.Version);
	}

	/// <summary>
	/// PennMUSH's <c>cmd_stats</c> (<c>src/cmds.c:1472</c>), open to everyone (<c>CMD_T_ANY</c>).
	/// <c>/TABLES</c> and <c>/FLAGS</c> report the same tables Penn does, counted by the services that
	/// hold them here. The four chunk switches describe Penn's attribute-chunk allocator, which
	/// SharpMUSH does not have, and say so instead of printing a figure that measures something else.
	/// </summary>
	[SharpCommand(Name = "@STATS", Switches = ["CHUNKS", "FREESPACE", "PAGING", "REGIONS", "TABLES", "FLAGS", "ALL", "ME"],
		Behavior = CB.Default, MinArgs = 0, MaxArgs = 1, ParameterNames = ["player"])]
	public async ValueTask<Option<CallState>> Stats(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;

		if (switches.Contains("TABLES"))
		{
			return await TableStatsAsync(executor);
		}

		if (switches.Contains("FLAGS"))
		{
			return await FlagStatsAsync(executor);
		}

		if (switches.FirstOrDefault(sw => sw is "CHUNKS" or "FREESPACE" or "PAGING" or "REGIONS") is { } chunkSwitch)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsChunksUnsupportedFormat),
				executor, chunkSwitch.ToLowerInvariant());
			return new CallState(ErrorMessages.Returns.ErrorNotSupported);
		}

		// TinyMUX's and RhostMUSH's /all and /me name the world and the executor's owner in place of the argument.
		if (switches.Contains("ME"))
		{
			var self = await executor.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
			return await ObjectStatsAsync(executor, self.Object.DBRef);
		}

		var name = parser.CurrentState.ArgumentList.GetValueOrDefault(0)?.Message.ToPlainText().Trim() ?? "";
		if (name.Length == 0 || switches.Contains("ALL"))
		{
			return await ObjectStatsAsync(executor, owner: null);
		}

		// do_stats resolves "me" to the executor itself before looking for a player.
		if (name.Equals("me", StringComparison.OrdinalIgnoreCase))
		{
			return await ObjectStatsAsync(executor, executor.Object().DBRef);
		}

		if (await LocateService.LocatePlayer(parser, executor, executor, name) is not AnySharpObject owner)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsNoSuchPlayerFormat), executor, name);
			return new CallState(ErrorMessages.Returns.NoSuchPlayer);
		}

		// do_stats: without Search_All, only your own objects or the world's.
		if (owner.Object().DBRef != executor.Object().DBRef && !await ObjectStatsHelpers.CanSearchAll(executor))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsNeedSearchWarrant), executor);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		return await ObjectStatsAsync(executor, owner.Object().DBRef);
	}

	/// <summary>
	/// <c>do_stats</c>: the object count by type, over the world or over one owner's objects. The world's
	/// line ends with the garbage count: the free numbers below the counter.
	/// </summary>
	private async ValueTask<Option<CallState>> ObjectStatsAsync(AnySharpObject executor, DBRef? owner)
	{
		var counts = await ObjectStatsHelpers.CountAsync(Mediator, owner);

		if (owner is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsWorldCountsFormat), executor,
				counts.Total, counts.Rooms, counts.Exits, counts.Things, counts.Players, counts.Garbage);
			return new CallState(counts.ForEveryone());
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsObjectCountsFormat), executor,
			counts.Total, counts.Rooms, counts.Exits, counts.Things, counts.Players);
		return new CallState(counts.ForOnePlayer());
	}

	/// <summary>
	/// <c>flag_stats</c> (<c>src/flags.c:1136</c>): per flagspace, the size of its table and how the
	/// objects' flag sets are distributed. Penn's flagset byte width, slab and cache-bucket lines
	/// describe its in-memory layout and have nothing to count here.
	/// </summary>
	private async ValueTask<Option<CallState>> FlagStatsAsync(AnySharpObject executor)
	{
		var flagSets = new Dictionary<string, int>();
		var powerSets = new Dictionary<string, int>();

		static async ValueTask Tally(Dictionary<string, int> sets, IAsyncEnumerable<string> names)
		{
			var key = string.Join(' ', (await names.ToArrayAsync()).Order(StringComparer.Ordinal));
			CollectionsMarshal.GetValueRefOrAddDefault(sets, key, out _)++;
		}

		await foreach (var obj in Mediator.CreateStream(new GetAllObjectsQuery()))
		{
			await Tally(flagSets, (await obj.ReadFlagsAsync(ExecutionBudget.CurrentToken)).Flags.Select(f => f.Name).ToAsyncEnumerable());
			await Tally(powerSets, (await obj.ReadPowersAsync(ExecutionBudget.CurrentToken)).Select(p => p.Name).ToAsyncEnumerable());
		}

		await ReportFlagspaceAsync(executor, "FLAG", await Mediator.CreateStream(new GetAllObjectFlagsQuery()).CountAsync(), flagSets);
		await ReportFlagspaceAsync(executor, "POWER", await Mediator.CreateStream(new GetPowersQuery()).CountAsync(), powerSets);
		return CallState.Empty;
	}

	private async ValueTask ReportFlagspaceAsync(AnySharpObject executor, string flagspace, int entries, Dictionary<string, int> sets)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsFlagspaceHeaderFormat), executor, flagspace);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsFlagspaceEntriesFormat), executor, entries);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsFlagspaceFlagsetsFormat), executor,
			sets.Count, sets.GetValueOrDefault(""));
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsFlagspaceMostCommonFormat), executor,
			sets.Values.DefaultIfEmpty(0).Max());
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsFlagspaceUniqueFormat), executor,
			sets.Values.Count(count => count == 1));
	}

	/// <summary>
	/// <c>do_list_memstats</c> (<c>src/game.c:2663</c>): Penn's lookup tables by entry count. Each row
	/// here is the count held by the service that owns that table. Penn's bucket, lookup-depth and
	/// memory columns measure its own hash tables and are not reported.
	/// </summary>
	private async ValueTask<Option<CallState>> TableStatsAsync(AnySharpObject executor)
	{
		var builtinFunctions = FunctionLibrary.Values.Count(entry => entry.IsSystem);
		(string Table, int Entries)[] rows =
		[
			("Functions", builtinFunctions),
			("@Functions", FunctionLibrary.Count - builtinFunctions),
			("Commands", CommandLibrary.Count),
			("Flags", await Mediator.CreateStream(new GetAllObjectFlagsQuery()).CountAsync()),
			("Powers", await Mediator.CreateStream(new GetPowersQuery()).CountAsync()),
			("Attributes", await Mediator.CreateStream(new GetAllAttributeEntriesQuery()).CountAsync()),
			("ConfigOpts", ConfigGenerated.ConfigMetadata.PropertyToAttributeName.Count),
			("Connections", await ConnectionService.GetAll().CountAsync())
		];

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsTablesHeader), executor);
		foreach (var (table, entries) in rows)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StatsTablesRowFormat), executor, table, entries);
		}

		return CallState.Empty;
	}

	[SharpCommand(Name = "@CONFIG", Output = CommandOutput.Value, Switches = ["SET", "SAVE", "LOWERCASE", "LIST", "PREVIEW"], Behavior = CB.Default | CB.EqSplit,
		MinArgs = 0, MaxArgs = 2, ParameterNames = ["option", "value"])]
	public async ValueTask<Option<CallState>> Config(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;
		var useLowercase = switches.Contains("LOWERCASE");

		var allCategories = ConfigGenerated.ConfigAccessor.Categories.ToList();

		// PropertyNames is declaration order; do_config_list walks its conftable in a fixed order too.
		IEnumerable<(string Category, string PropertyName, SharpConfigAttribute ConfigAttr, object? Value)> getAllOptions() =>
			ConfigGenerated.ConfigMetadata.PropertyNames
				.Where(propName => CanViewConfigOption(executor, propName))
				.Select(propName => (
				Category: ConfigGenerated.ConfigAccessor.GetCategoryForProperty(propName) ?? "",
				PropertyName: propName,
				ConfigAttr: ConfigGenerated.ConfigMetadata.PropertyMetadata[propName],
				Value: ConfigGenerated.ConfigAccessor.GetValue(Configuration.CurrentValue, propName)));

		// cmd_config: /set needs a wizard, /save needs God, and both need an option.
		if (switches.Contains("SET") || switches.Contains("SAVE"))
		{
			var save = switches.Contains("SAVE");
			if (!await executor.Can(PortalPermission.ConfigAdmin) || (save && !executor.IsGod()))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigCantRemakeWorld), executor);
				return new CallState(ErrorMessages.Returns.PermissionDenied);
			}

			var optionName = args.GetValueOrDefault("0")?.Message.ToPlainText().Trim() ?? "";
			if (optionName.Length == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigWhatToSet), executor);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			}

			return await SetConfigOptionAsync(executor, optionName, ConfigInput(optionName, args.GetValueOrDefault("1")?.Message), save,
				parser.HouseLook());
		}

		if (switches.Contains("PREVIEW"))
		{
			if (!await executor.Can(PortalPermission.ConfigAdmin))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigCantRemakeWorld), executor);
				return new CallState(ErrorMessages.Returns.PermissionDenied);
			}

			var previewed = args.GetValueOrDefault("0")?.Message.ToPlainText().Trim() ?? "";
			return await PreviewConfigOptionAsync(executor, previewed,
				ConfigInput(previewed, args.GetValueOrDefault("1")?.Message), parser.HouseLook());
		}

		if (args.Count == 0)
		{
			var counts = getAllOptions().CountBy(opt => opt.Category).ToDictionary(StringComparer.OrdinalIgnoreCase);
			var categories = ServerLayout.KeyValues(allCategories.Select(cat =>
				(ServerLayout.CommandLink(cat, $"@config {cat}"), MarkupText.Plain(counts.GetValueOrDefault(cat) == 1 ? "1 option" : $"{counts.GetValueOrDefault(cat)} options")))) with
			{ Columns = 2 };
			await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
				MarkupText.Plain(ErrorMessages.Notifications.ConfigCategoriesHeader),
				categories,
				new Rule(),
				new TextBlock(MarkupText.Plain($"{ErrorMessages.Notifications.ConfigUseCategoryHelp}\n{ErrorMessages.Notifications.ConfigUseOptionHelp}"))), 78, parser.HouseLook()), executor);
			return CallState.Empty;
		}

		var searchTerm = args.GetValueOrDefault("0")?.Message.ToPlainText() ?? "";

		var matchingCategory = allCategories.FirstOrDefault(c =>
			c.Equals(searchTerm, StringComparison.OrdinalIgnoreCase));

		if (matchingCategory != null)
		{
			var categoryOptions = getAllOptions()
				.Where(opt => opt.Category.Equals(matchingCategory, StringComparison.OrdinalIgnoreCase))
				.OrderBy(opt => opt.ConfigAttr.Name)
				.ToList();

			if (categoryOptions.Count == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigNoOptionsInCategoryFormat), executor, matchingCategory);
				return CallState.Empty;
			}

			Block options = categoryOptions.All(opt => opt.ConfigAttr.Emulates != CompatibilityServer.None)
				? CompatibilityListing(categoryOptions.Select(opt => (opt.ConfigAttr, opt.Value)), useLowercase)
				: new Fields([.. categoryOptions.Select(opt =>
				{
					var name = useLowercase ? opt.ConfigAttr.Name.ToLower() : opt.ConfigAttr.Name;
					return new Field(ServerLayout.CommandLink(name, $"@config {name}"), DescribedValueBlock(opt.PropertyName, opt.Value, opt.ConfigAttr));
				})]);
			await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
				MarkupText.Plain(string.Format(ErrorMessages.Notifications.ConfigOptionsInCategoryFormat, matchingCategory)),
				options,
				new Rule(),
				new TextBlock(ServerLayout.CommandLink(ErrorMessages.Notifications.ConfigAllCategories, "@config"))), 78, parser.HouseLook()), executor);
			return CallState.Empty;
		}

		// do_config_list (src/conf.c:1584-1621): every option whose name starts with the word, or failing
		// that every option whose name contains it, one config_to_string line each.
		var allOptions = getAllOptions().ToList();
		var matchingOptions = allOptions
			.Where(opt => opt.ConfigAttr.Name.StartsWith(searchTerm, StringComparison.OrdinalIgnoreCase))
			.ToList();
		if (matchingOptions.Count == 0)
		{
			matchingOptions = allOptions
				.Where(opt => opt.ConfigAttr.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
				.ToList();
		}

		if (matchingOptions.Count == 1)
		{
			return await ConfigOptionDetailAsync(executor, matchingOptions[0], useLowercase, parser.HouseLook());
		}

		if (matchingOptions.Count > 0)
		{
			// Laid out as the category listing is, with links under it to the categories the options are in.
			var options = new Fields([.. matchingOptions.Select(opt =>
			{
				var name = useLowercase ? opt.ConfigAttr.Name.ToLower() : opt.ConfigAttr.Name;
				return new Field(ServerLayout.CommandLink(name, $"@config {name}"), DescribedValueBlock(opt.PropertyName, opt.Value, opt.ConfigAttr));
			})]);
			var links = matchingOptions
				.Select(opt => opt.Category)
				.Where(category => category.Length > 0)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Select(category => ServerLayout.CommandLink(category, $"@config {category}"))
				.Append(ServerLayout.CommandLink(ErrorMessages.Notifications.ConfigAllCategories, "@config"));
			await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
				MarkupText.Plain(string.Format(ErrorMessages.Notifications.ConfigOptionsMatchingFormat, searchTerm)),
				options,
				new Rule(),
				new TextBlock(MarkupText.Join(MarkupText.Plain(" · "), links))), 78, parser.HouseLook()), executor);

			return CallState.Empty;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ConfigNoCategoryOrOptionFormat), executor, searchTerm);
		return new CallState(ErrorMessages.Returns.NotFound);
	}

	/// <summary>What an option does, as a listing shows it under the option's value.</summary>
	private static string DescribeOption(string property, SharpConfigAttribute option)
	{
		var description = CompatibilityServers.Describe(option, ConfigGenerated.ConfigAccessor.GetPropertyType(property) == typeof(bool));
		return option.Unused is null ? description : $"{description} ({ErrorMessages.Notifications.ConfigHelpNotUsed})";
	}

	/// <summary>An option's value in a listing, with what the option does under it in the muted tone.</summary>
	private static Block DescribedValueBlock(string property, object? value, SharpConfigAttribute option)
		=> new MarkupString.Layout.Stack([
			ConfigValueBlock(value, option),
			new TextBlock(ToneMarkup.Build(ToneMarkup.Tones["muted"], MarkupText.Plain(DescribeOption(property, option)),
				ToneMarkup.Standard(ThemeRole.Muted)))]);

	/// <summary>
	/// <c>@config &lt;option&gt;</c> when one option matches: what it does, its value and default, the values
	/// it takes, and a link to its help topic. Outputs the value, as <c>config()</c> returns it.
	/// </summary>
	private async ValueTask<Option<CallState>> ConfigOptionDetailAsync(AnySharpObject executor,
		(string Category, string PropertyName, SharpConfigAttribute ConfigAttr, object? Value) option, bool useLowercase, LayoutTheme look)
	{
		var (category, property, attribute, value) = option;
		var name = useLowercase ? attribute.Name.ToLower() : attribute.Name;
		var map = value is IDictionary;
		var details = new List<(MarkupText Label, MarkupText Value)>();
		if (!map)
		{
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpValue), ConfigValueText(value, attribute)));
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpDefault),
				ConfigValueText(ConfigGenerated.ConfigAccessor.GetValue(SharpMUSHOptions.Default(), property), attribute)));
		}
		details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpCategory), ServerLayout.CommandLink(category, $"@config {category}")));
		if (attribute.Choices is { Length: > 0 } choices)
		{
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpChoices), MarkupText.Plain(string.Join(", ", choices))));
		}
		if (attribute.Min is not null || attribute.Max is not null)
		{
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpRange), MarkupText.Plain((attribute.Min, attribute.Max) switch
			{
				({ } min, { } max) => string.Format(ErrorMessages.Notifications.ConfigHelpRangeFormat, min, max),
				({ } min, null) => string.Format(ErrorMessages.Notifications.ConfigHelpAtLeastFormat, min),
				(_, var max) => string.Format(ErrorMessages.Notifications.ConfigHelpAtMostFormat, max)
			})));
		}
		if (attribute.Unused is { } unused)
		{
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpNotUsed), MarkupText.Plain(unused)));
		}
		if (ConfigOptionHelp.TopicFor(attribute, await ConfigOptionHelp.TopicsAsync(HelpTopicResolver)) is { } topic)
		{
			details.Add((MarkupText.Plain(ErrorMessages.Notifications.ConfigHelpMore), ServerLayout.CommandLink($"help {topic}", $"help {topic}")));
		}

		Block[] parts = map
			? [ServerLayout.Body(MarkupText.Plain(DescribeOption(property, attribute))), new Rule(), ConfigValueBlock(value, attribute), new Rule(), ServerLayout.KeyValues(details)]
			: [ServerLayout.Body(MarkupText.Plain(DescribeOption(property, attribute))), new Rule(), ServerLayout.KeyValues(details)];
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain(name), parts), 78, look), executor);
		return new CallState(ConfigMarkup.Display(value, attribute));
	}

	/// <summary>An option's value as one line of text, formatted where the option takes formatting, a flag list without the leading space <c>cf_flag</c> stores.</summary>
	private static MarkupText ConfigValueText(object? value, SharpConfigAttribute option)
		=> option.Flag
			? MarkupText.Plain(ConfigValueDisplay.Format(value, option).TrimStart(' '))
			: ConfigMarkup.Display(value, option);

	/// <summary>
	/// The compatibility options as one table: each option, linked to its help, with its value, the servers it
	/// emulates and the database imports that set it.
	/// </summary>
	private static Block CompatibilityListing(IEnumerable<(SharpConfigAttribute Option, object? Value)> options, bool useLowercase)
		=> new MarkupString.Layout.Stack([
			ServerLayout.Listing(
				[
					new TableColumn(MarkupText.Plain("Option")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Value")) { Wrap = false },
					new TableColumn(MarkupText.Plain("Emulates")),
					new TableColumn(MarkupText.Plain("Set by import"))
				],
				options.Select(entry => ImmutableArray.Create<Block>(
					new TextBlock(ServerLayout.CommandLink(useLowercase ? entry.Option.Name.ToLower() : entry.Option.Name,
						$"help {entry.Option.HelpTopic ?? entry.Option.Name}")),
					new TextBlock(ConfigMarkup.Display(entry.Value, entry.Option)),
					new TextBlock(MarkupText.Plain(string.Join(", ", CompatibilityServers.Names(entry.Option.Emulates)))),
					new TextBlock(MarkupText.Plain(string.Join(", ", CompatibilityServers.Names(entry.Option.SetBy))))))),
			new TextBlock(MarkupText.Plain(ErrorMessages.Notifications.ConfigCompatibilityHelp))]);

	/// <summary>
	/// An option's value in an <c>@config</c> listing: a mapping option's entries as labelled values of
	/// their own, anything else as the text <c>config()</c> returns, with the values an option of a fixed
	/// set takes under it. A flag list drops the leading space <c>cf_flag</c> stores, which only
	/// <c>config()</c> keeps.
	/// </summary>
	private static Block ConfigValueBlock(object? value, SharpConfigAttribute metadata)
	{
		if (value is IDictionary map)
		{
			return ServerLayout.KeyValues(ConfigValueDisplay.Entries(map).Select(entry => (entry.Key, MarkupText.Plain(entry.Values))));
		}

		var shown = ServerLayout.Body(ConfigValueText(value, metadata));
		return metadata.Choices is { Length: > 0 } choices
			? new MarkupString.Layout.Stack([
				shown,
				new TextBlock(MarkupText.Plain(string.Format(ErrorMessages.Notifications.ConfigOptionChoicesFormat, string.Join(", ", choices))))])
			: shown;
	}

	[SharpCommand(Name = "@SLAVE", Switches = ["RESTART"], Behavior = CB.Default, CommandLock = "PERM^server.operate",
		MinArgs = 0, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Slave(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		await NotifyService.Notify(executor, "Slave command does nothing for SharpMUSH.", executor);
		return new None();
	}

	/// <summary>
	/// PennMUSH's <c>cmd_logwipe</c> (<c>src/cmds.c:971</c>) rotates, trims or wipes one of the game's
	/// log files. SharpMUSH owns no log file: its logs go to the logging sinks named in its
	/// configuration, and neither database provider stores them. There is nothing here that could
	/// honestly carry out any of the three policies, so each is refused by name.
	/// </summary>
	[SharpCommand(Name = "@LOGWIPE", Switches = ["CHECK", "CMD", "CONN", "ERR", "TRACE", "WIZ", "ROTATE", "TRIM", "WIPE"],
		Behavior = CB.Default | CB.NoGagged | CB.God, MinArgs = 0, MaxArgs = 1, ParameterNames = ["password"])]
	public async ValueTask<Option<CallState>> LogWipe(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;

		if (await PermissionService.Check(executor, Requires.God()) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		// logtype_from_switch(sw, LT_ERR) and the policy switches, each with Penn's default.
		var log = switches.FirstOrDefault(sw => sw is "CHECK" or "CMD" or "CONN" or "ERR" or "TRACE" or "WIZ") ?? "ERR";
		var policy = switches.FirstOrDefault(sw => sw is "ROTATE" or "TRIM" or "WIPE") ?? "WIPE";

		Logger.LogWarning("@logwipe/{Log}/{Policy} refused for {Executor}: no log file is owned by the game",
			log, policy, executor.Object().Name);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LogWipeUnsupportedFormat), executor,
			policy.ToLowerInvariant(), log.ToLowerInvariant());
		return new CallState(ErrorMessages.Returns.ErrorNotSupported);
	}
}
