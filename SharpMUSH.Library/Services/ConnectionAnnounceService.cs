using System.Globalization;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Softcode;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Ports PennMUSH's announce_connect/announce_disconnect (src/bsd.c:5906-6017): room/inventory
/// broadcasts, a SUSPECT-&gt;WIZARD broadcast, the HEAR_CONNECT-flagged broadcast, and queueing the
/// ACONNECT/ADISCONNECT hooks of the player, their room, their zone, and the master room.
/// </summary>
public class ConnectionAnnounceService(
	ICommunicationService communicationService,
	IGameBroadcastService gameBroadcastService,
	IAttributeService attributeService,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	IMediator mediator,
	Lazy<ITaskScheduler> scheduler,
	ILogger<ConnectionAnnounceService> logger) : IConnectionAnnounceService, IConnectionHoldAnnounceService
{
	/// <inheritdoc />
	public async ValueTask AnnounceConnectAsync(AnySharpObject player, int connectionCount, bool isHiddenConnection)
	{
		// What this queues runs once the announcement is done, as announce_connect's queue entries do.
		await using var hold = QueueHold.Enter(logger);
		try
		{
			var isDark = await player.IsDark();
			var name = await new NameFormatter(attributeService, configuration).NameAsync(player, MonikerPlace.Announcements);
			var wording = (isHiddenConnection, connectionCount > 1) switch
			{
				(true, true) => ErrorMessages.Notifications.GameHasHiddenReconnected,
				(true, false) => ErrorMessages.Notifications.GameHasHiddenConnected,
				(false, true) => ErrorMessages.Notifications.GameHasReconnected,
				(false, false) => ErrorMessages.Notifications.GameHasConnected,
			};
			var fullMessage = MarkupText.Concat(name, MarkupText.Plain($" {wording}"));

			if (await player.HasFlag("SUSPECT"))
			{
				await gameBroadcastService.BroadcastToFlagAsync(
					"WIZARD", GameNotice.Of(MarkupText.Concat(MarkupText.Plain(string.Format(ErrorMessages.Notifications.GameSuspectActivity, string.Empty)), fullMessage)));
			}

			var gameLine = GameNotice.Of(fullMessage);
			if (isDark)
			{
				await gameBroadcastService.BroadcastToFlagAsync(["ROYALTY", "WIZARD"], "HEAR_CONNECT", gameLine);
			}
			else
			{
				await gameBroadcastService.BroadcastToFlagAsync(null, "HEAR_CONNECT", gameLine);
			}

			await BroadcastAnnouncementAsync(player, fullMessage, isDark, isHiddenConnection);
			await PublishOnlineChangedAsync(player, online: true);

			await QueueHookAsync(player, player, "ACONNECT", connectionCount.ToString());

			if (configuration.CurrentValue.Attribute.RoomConnects)
			{
				var loc = await player.Where();
				var locObj = loc.WithExitOption();
				if (locObj.IsRoom || locObj.IsThing)
				{
					await QueueHookAsync(locObj, player, "ACONNECT", connectionCount.ToString());
				}
			}

			await DispatchZoneAndMasterRoomHooksAsync(player, "ACONNECT", connectionCount.ToString());
		}
		catch (Exception ex)
		{
			// Log error but don't propagate - a broken ACONNECT hook (or a transient failure
			// resolving the player's zone/master room) shouldn't skip whatever the caller runs
			// after this, most concretely the room-contents refresh other players depend on.
			logger.LogError(ex, "Error announcing connect for player {Player}", player.Object().DBRef);
		}
	}

	/// <inheritdoc />
	public ValueTask AnnounceDisconnectAsync(AnySharpObject player, int remainingConnections, bool isHiddenConnection) =>
		AnnounceDisconnectAsync(player, remainingConnections, isHiddenConnection, saidPartially: false);

	/// <inheritdoc />
	public ValueTask AnnounceHeldEndedAsync(AnySharpObject player, int remainingConnections, bool isHiddenConnection) =>
		AnnounceDisconnectAsync(player, remainingConnections, isHiddenConnection, saidPartially: true);

	/// <inheritdoc />
	public async ValueTask AnnounceHeldAsync(AnySharpObject player, bool isHiddenConnection)
	{
		try
		{
			await SayAsync(player, isHiddenConnection, isHiddenConnection
				? ErrorMessages.Notifications.GameHasPartiallyHiddenDisconnected
				: ErrorMessages.Notifications.GameHasPartiallyDisconnected);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error announcing a held session for player {Player}", player.Object().DBRef);
		}
	}

	/// <inheritdoc />
	public async ValueTask AnnounceReturnedAsync(AnySharpObject player, bool isHiddenConnection)
	{
		try
		{
			await SayAsync(player, isHiddenConnection, isHiddenConnection
				? ErrorMessages.Notifications.GameHasHiddenReconnected
				: ErrorMessages.Notifications.GameHasReconnected);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error announcing a returned session for player {Player}", player.Object().DBRef);
		}
	}

	/// <param name="saidPartially">The player was already said to have partially disconnected, when this session was held
	/// (<see cref="IConnectionHoldAnnounceService"/>): with other connections left, nothing more is said.</param>
	private async ValueTask AnnounceDisconnectAsync(AnySharpObject player, int remainingConnections, bool isHiddenConnection,
		bool saidPartially)
	{
		// The ADISCONNECT hooks run once LASTLOGOUT is written, as announce_disconnect's queue entries do.
		await using var hold = QueueHold.Enter(logger);
		try
		{
			var wording = (isHiddenConnection, remainingConnections > 0) switch
			{
				(true, true) => ErrorMessages.Notifications.GameHasPartiallyHiddenDisconnected,
				(true, false) => ErrorMessages.Notifications.GameHasHiddenDisconnected,
				(false, true) => ErrorMessages.Notifications.GameHasPartiallyDisconnected,
				(false, false) => ErrorMessages.Notifications.GameHasDisconnected,
			};
			if (!saidPartially || remainingConnections == 0)
				await SayAsync(player, isHiddenConnection, wording);
			if (remainingConnections == 0)
			{
				await PublishOnlineChangedAsync(player, online: false);
				await UngagChannelsAsync(player);
			}

			await QueueHookAsync(player, player, "ADISCONNECT", remainingConnections.ToString());

			if (configuration.CurrentValue.Attribute.RoomConnects)
			{
				var loc = await player.Where();
				var locObj = loc.WithExitOption();
				if (locObj.IsRoom || locObj.IsThing)
				{
					await QueueHookAsync(locObj, player, "ADISCONNECT", remainingConnections.ToString());
				}
			}

			await DispatchZoneAndMasterRoomHooksAsync(player, "ADISCONNECT", remainingConnections.ToString());

			if (remainingConnections == 0)
			{
				var lastLogout = DateTimeOffset.UtcNow.ToLocalTime()
					.ToString("ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture);

				// LASTLOGOUT is engine-maintained bookkeeping, not a player-authored write - PennMUSH
				// stamps it with GOD's ownership (src/bsd.c:6162: atr_add(player, "LASTLOGOUT", ..., GOD,
				// 0)), matching this codebase's convention for other automatic attribute writes (see e.g.
				// GeneralCommands.cs's SetAttributeCommand call sites, all stamped with #1/God). Going
				// through AttributeService.SetAttributeAsync's permission-gated wrapper is wrong here:
				// LASTLOGOUT is seeded wizard-flagged (AttributeEntrySeed.cs), so once the attribute exists
				// (created by the player's first-ever disconnect), PermissionService.CanSetInternal denies
				// every subsequent write from a mortal player - freezing LASTLOGOUT after one update.
				// Sending SetAttributeCommand directly bypasses that permission gate entirely, the same
				// way the engine's other automatic bookkeeping writes do.
				if (await HelperFunctions.GetGod(mediator) is not SharpPlayer god)
				{
					throw new InvalidOperationException("God (#1) is not a player, so LASTLOGOUT has no writer.");
				}

				await mediator.Send(new SetAttributeCommand(
					player.Object().DBRef, ["LASTLOGOUT"], MarkupText.Plain(lastLogout), god));
			}
		}
		catch (Exception ex)
		{
			// Log error but don't propagate - a broken ADISCONNECT hook (or a transient failure
			// resolving the player's zone/master room) shouldn't skip whatever the caller runs
			// after this, most concretely the room-contents refresh other players depend on.
			logger.LogError(ex, "Error announcing disconnect for player {Player}", player.Object().DBRef);
		}
	}

	/// <summary>
	/// Ends every <c>@channel/gag</c> of a player whose last connection closed, as PennMUSH's
	/// <c>chat_player_announce</c> does.
	/// </summary>
	private async ValueTask UngagChannelsAsync(AnySharpObject player)
	{
		var channels = await mediator.CreateStream(new GetOnChannelQuery(player)).ToArrayAsync();
		foreach (var channel in channels)
		{
			var membership = await mediator.Send(new GetChannelMemberStatusQuery(channel, new DBRef(player.Object().DBRef.Number)));
			if (membership is SharpChannelStatus { Gagged: true } status)
			{
				await mediator.Send(new UpdateChannelUserStatusCommand(channel, player, status with { Gagged = false }));
			}
		}
	}

	/// <summary>
	/// Says <c>&lt;name&gt; &lt;wording&gt;</c> to everyone a connect or disconnect is said to: SUSPECT watchers, HEAR_CONNECT
	/// (wizards and royalty only for a DARK player), and the room, inventory and channels.
	/// </summary>
	private async ValueTask SayAsync(AnySharpObject player, bool isHiddenConnection, string wording)
	{
		var isDark = await player.IsDark();
		var name = await new NameFormatter(attributeService, configuration).NameAsync(player, MonikerPlace.Announcements);
		var fullMessage = MarkupText.Concat(name, MarkupText.Plain($" {wording}"));

		if (await player.HasFlag("SUSPECT"))
		{
			await gameBroadcastService.BroadcastToFlagAsync(
				"WIZARD", GameNotice.Of(MarkupText.Concat(MarkupText.Plain(string.Format(ErrorMessages.Notifications.GameSuspectActivity, string.Empty)), fullMessage)));
		}

		var gameLine = GameNotice.Of(fullMessage);
		if (isDark)
		{
			await gameBroadcastService.BroadcastToFlagAsync(["ROYALTY", "WIZARD"], "HEAR_CONNECT", gameLine);
		}
		else
		{
			await gameBroadcastService.BroadcastToFlagAsync(null, "HEAR_CONNECT", gameLine);
		}

		await BroadcastAnnouncementAsync(player, fullMessage, isDark, isHiddenConnection);
	}

	/// <summary>
	/// Isolates the room/inventory/channel broadcast (gated on <c>Cosmetic.AnnounceConnects</c>) with
	/// its own try/catch, mirroring <see cref="QueueHookAsync"/>'s. Without this, a broadcast failure
	/// (a bad room reference, a permission-check exception, any other transient failure inside
	/// <see cref="ICommunicationService.SendToRoomAsync"/> or <see cref="AnnounceOnChannelsAsync"/>)
	/// would jump straight to the caller's outer catch, skipping the ACONNECT/ADISCONNECT hook
	/// dispatch and (on disconnect) LASTLOGOUT that are meant to run regardless. Shared between
	/// <see cref="AnnounceConnectAsync"/> and <see cref="AnnounceDisconnectAsync"/>, whose broadcast
	/// sections are otherwise identical.
	/// </summary>
	private async ValueTask BroadcastAnnouncementAsync(
		AnySharpObject player, MString fullMessage, bool isDark, bool isHiddenConnection)
	{
		if (!configuration.CurrentValue.Cosmetic.AnnounceConnects)
		{
			return;
		}

		try
		{
			if (player.AsOptionalContainer is AnySharpContainer playerContainer)
			{
				await communicationService.SendToRoomAsync(
					player, playerContainer, _ => fullMessage, INotifyService.NotificationType.Announce);
			}

			if (!isDark)
			{
				var loc = await player.Where();
				await communicationService.SendToRoomAsync(
					player, loc, _ => fullMessage, INotifyService.NotificationType.Announce,
					excludeObjects: [player]);
			}

			await AnnounceOnChannelsAsync(player, fullMessage, isHiddenConnection);
		}
		catch (Exception ex)
		{
			// Log error but don't propagate - a broadcast failure must not prevent the caller from
			// reaching the hook dispatch (and, on disconnect, LASTLOGOUT) that follow it.
			logger.LogError(ex, "Error broadcasting connect/disconnect announcement for player {Player}", player.Object().DBRef);
		}
	}

	/// <summary>
	/// Tells the channels the player is on that they came or went, for their live member lists. Not gated
	/// on <c>Cosmetic.AnnounceConnects</c> or a channel's <c>Quiet</c> privilege: a member list is not an
	/// announcement. Isolated as <see cref="BroadcastAnnouncementAsync"/> is, for the same reason.
	/// </summary>
	private async ValueTask PublishOnlineChangedAsync(AnySharpObject player, bool online)
	{
		try
		{
			await mediator.Publish(new PlayerOnlineChangedNotification(player, online));
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error updating channel member lists for player {Player}", player.Object().DBRef);
		}
	}

	/// <summary>
	/// Ports the zone (src/bsd.c:5994-6011) and master-room (src/bsd.c:6012-6015) traversal from
	/// announce_connect; announce_disconnect (:6085-6127) does the same walk. If the player's zone is
	/// set and is a Thing, the hook runs once on the zone itself; if it's a Room, the hook runs on
	/// every object in the zone's contents. A location in several zones does this for each. The hook then always runs on every object in the master
	/// room's contents.
	/// </summary>
	private async ValueTask DispatchZoneAndMasterRoomHooksAsync(
		AnySharpObject player, string attrName, string countArg)
	{
		// PennMUSH zones the player's LOCATION, not the player itself (bsd.c:5992, loc = Location(player)) -
		// zones are attached to rooms, so reading player.Object().Zone directly was dead code in practice.
		var loc = await player.Where();
		// A location in several zones runs the hook for each.
		foreach (var zone in await mediator.ZonesOfAsync(loc.WithExitOption()))
		{
			if (zone.IsThing)
			{
				await QueueHookAsync(zone, player, attrName, countArg);
			}
			else if (zone.AsOptionalContainer is AnySharpContainer { IsRoom: true } zoneRoom)
			{
				await foreach (var content in zoneRoom.Content(mediator))
				{
					await QueueHookAsync(content.WithRoomOption(), player, attrName, countArg);
				}
			}
		}

		var masterRoomDbref = new DBRef(Convert.ToInt32(configuration.CurrentValue.Database.MasterRoom));
		if (await mediator.Send(new GetObjectNodeQuery(masterRoomDbref)) is AnySharpObject { AsOptionalContainer: AnySharpContainer masterRoom })
		{
			await foreach (var content in masterRoom.Content(mediator))
			{
				await QueueHookAsync(content.WithRoomOption(), player, attrName, countArg);
			}
		}
	}

	/// <summary>
	/// Ports the channel-broadcast portion of chat_player_announce (src/extchat.c:3187-3205): the
	/// connect/disconnect line is published to every channel the player belongs to, skipping channels
	/// with the "Quiet" privilege. A line from a hidden connection - or from a member who is hidden on
	/// that particular channel - goes out CB_SEEALL, so only See_All members (and the player
	/// themselves) receive it; that is PennMUSH's
	/// <c>if (Chanuser_Hide(up) || (desc_player-&gt;hide == 1))</c> at :3190. Per-viewer
	/// CHATFORMAT/combine formatting remains out of scope for this port.
	/// </summary>
	private async ValueTask AnnounceOnChannelsAsync(
		AnySharpObject player, MString fullMessage, bool isHiddenConnection)
	{
		var playerNumber = player.Object().DBRef.Number;

		var announcing = mediator.CreateStream(new GetOnChannelQuery(player))
			.Where(channel => !channel.HasPriv("Quiet"));
		await foreach (var channel in announcing)
		{
			var hiddenOnChannel = isHiddenConnection;
			if (!hiddenOnChannel)
			{
				var membership = await channel.Members.Value
					.FirstOrDefaultAsync(x => x.Member.Object().DBRef.Number == playerNumber);
				hiddenOnChannel = membership?.Status.Hide ?? false;
			}

			await mediator.Publish(new ChannelMessageNotification(
				channel,
				player.WithNoneOption(),
				INotifyService.NotificationType.Announce,
				fullMessage,
				MarkupText.Empty,
				await new NameFormatter(attributeService, configuration).NameAsync(player, MonikerPlace.Chat),
				MarkupText.Empty,
				[],
				SeeAllOnly: hiddenOnChannel,
				// CB_CHECKQUIET (src/extchat.c:3234): connect and disconnect lines are exactly what
				// @channel/mute exists to suppress.
				CheckQuiet: true));
		}
	}

	/// <summary>
	/// Ports PennMUSH's queue_attribute_base plus the %0/%1 PE_REGS binding: queues
	/// <paramref name="attrName"/> on <paramref name="owner"/> (if set) as a queue entry of its own,
	/// with %0 reserved (empty, matching ACONNECT/ADISCONNECT) and %1 the connection count.
	/// <paramref name="owner"/> is the hook's executor/%! and is charged for it; <paramref name="player"/>
	/// (the connecting/disconnecting player) is both enactor/%# and caller/%@.
	/// </summary>
	/// <remarks>
	/// Each hook is its own entry with its own time limit, as in PennMUSH, so one slow or broken global
	/// object can neither take out the others nor run the login or logout that fired it out of time.
	/// A failure to queue one hook is logged and the next is still queued.
	/// </remarks>
	private async ValueTask QueueHookAsync(
		AnySharpObject owner, AnySharpObject player, string attrName, string countArg)
	{
		try
		{
			// Whether OWNER may run its own attribute, not whether the player may: queue_attribute_base
			// is a system-triggered execution with the hook owner's own authority, so a WIZARD master-room
			// object's hook runs for a mortal player.
			var attrResult = await attributeService.GetAttributeAsync(
				owner, owner, attrName, IAttributeService.AttributeMode.Execute, parent: true);

			if (attrResult is not SharpAttribute[] { Length: > 0 } hook)
			{
				return;
			}

			// %0 is reserved (PennMUSH leaves it unset for ACONNECT/ADISCONNECT), %1 is the connection count.
			var argsDict = new AttributeArgumentEnvironment { ["0"] = new(string.Empty), ["1"] = new(countArg) };
			argsDict.GeneratedKeys.Add("0");

			var ownerRef = owner.Object().DBRef;
			var playerRef = player.Object().DBRef;
			var state = ParserState.RootFor(ownerRef).ForAttributeArguments(ArgumentList.From(argsDict)) with
			{
				Enactor = playerRef,
				Caller = playerRef,
				CurrentEvaluation = new DBAttribute(ownerRef, attrName) { Dialect = SoftcodeDialects.Of(hook.Last()) }
			};

			var admission = await QueueHold.AdmitAsync(scheduler.Value, MarkupText.Plain(hook.Last().Value.ToPlainText()), state);
			if (!admission.Accepted)
			{
				logger.LogWarning("{AttrName} hook on {Owner} for player {Player} was not queued: {Reason}",
					attrName, ownerRef, playerRef, admission.Reason);
			}
		}
		catch (Exception ex)
		{
			// Log error but don't propagate - a broken hook on one object (player/room/zone/master
			// room object) must not prevent the caller from queuing the next hook or, on disconnect,
			// writing LASTLOGOUT.
			logger.LogError(ex, "Error running {AttrName} hook on {Owner} for player {Player}",
				attrName, owner.Object().DBRef, player.Object().DBRef);
		}
	}
}
