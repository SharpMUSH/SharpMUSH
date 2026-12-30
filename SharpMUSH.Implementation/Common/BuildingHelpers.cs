using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Services;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// The building work <c>@create</c> and <c>create()</c> share.
/// </summary>
/// <remarks>
/// PennMUSH's <c>fun_create</c> is a one-line call to <c>do_create</c> (<c>src/fundb.c</c>), so
/// every step of the command is a step of the function: the default-home check, the name
/// validation, the object landing in the creator's inventory, the zone inherited from the creator,
/// the report, the <c>OBJECT`CREATE</c> event and the C# object-lifecycle hook. Written out twice,
/// the function had none of the last four and put the new object in the creator's <em>room</em>.
/// </remarks>
public static class BuildingHelpers
{
	/// <inheritdoc cref="BuildingHelpers"/>
	public static async ValueTask<Result<DBRef>> CreateThingAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		IValidateService validateService,
		INotifyService notifyService,
		IEventService eventService,
		IPermissionService permissionService,
		AnySharpObject executor,
		MString name,
		MString? requestedDbref = null)
	{
		if (await HomeForNewObjectAsync(mediator, configuration, permissionService, executor) is not AnySharpContainer home)
		{
			await notifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.DefaultHomeLocationInvalid), executor);
			return new Error<string>(ErrorMessages.Returns.NotARoom);
		}

		if (!await validateService.Valid(IValidateService.ValidationType.Name, name, new None()))
		{
			await notifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.InvalidNameThing), executor);
			return new Error<string>(ErrorMessages.Returns.BadObjectName);
		}

		// PennMUSH do_create hands the new object to the executor (src/create.c). An exit cannot
		// hold anything — AnySharpObject.AsOptionalContainer is none for one — so code owned by an
		// exit builds into the room the exit is in. @CREATE threw outright in that case; create() had
		// the fallback and lost it when the two were merged.
		var into = executor.AsOptionalContainer is AnySharpContainer holder ? holder : await executor.Where();
		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);

		// do_create.c:561-565 — make_first_free_wrapper, which asks IsGarbage as well as the power,
		// runs before can_pay_fees. A requested slot that is already taken is therefore reported as
		// such, and not as an exhausted quota, whichever of the two would also have refused.
		return await WithRequestedDbrefsAsync(mediator, notifyService, executor, [requestedDbref],
			async at => await ThingChargedAsync(mediator, configuration, notifyService, executor, name.ToPlainText(),
				into, owner, home, at[0])) switch
		{
			// Outside the gate: CreatedAsync fires OBJECT`CREATE, which runs its handler inline.
			DBRef thing => await CreatedAsync(parser, mediator, cycleChecker, notifyService, eventService, executor,
				thing),
			Error<string> refused => refused
		};
	}

	/// <summary>
	/// Everything <c>do_create</c> does once the object exists, whichever dbref it landed on: the
	/// creator's zone, the report, the <c>OBJECT`CREATE</c> event and the object-lifecycle hook.
	/// </summary>
	/// <summary>
	/// Puts <paramref name="created"/> in the zones its <paramref name="creator"/> is in, in order, leaving out any the
	/// cycle guard refuses.
	/// </summary>
	private static async ValueTask InheritZonesAsync(IMediator mediator, IRelationshipCycleChecker cycleChecker,
		AnySharpObject creator, AnySharpObject created)
	{
		var zones = new List<AnySharpObject>();
		foreach (var zone in await mediator.ZonesOfAsync(creator))
		{
			if (await cycleChecker.SafeToAddZoneAsync(created, zone) is RelationshipSafety.Safe)
			{
				zones.Add(zone);
			}
		}

		if (zones.Count > 0)
		{
			await mediator.Send(new SetObjectZonesCommand(created, zones));
		}
	}

	private static async ValueTask<Result<DBRef>> CreatedAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		INotifyService notifyService,
		IEventService eventService,
		AnySharpObject executor,
		DBRef thing)
	{
		// A new object inherits its creator's zones, each the cycle guard allows.
		if (await mediator.Send(new GetObjectNodeQuery(thing)) is AnySharpObject created)
		{
			await InheritZonesAsync(mediator, cycleChecker, executor, created);
		}

		// create.c:604 — `Created: Object #N.`, and nothing more. Neither the name the builder just typed
		// nor the object's creation time is in it.
		await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CreatedObject), executor,
			$"#{thing.Number}");

		await eventService.TriggerEventAsync(SharpEvents.ObjectCreate, executor.Object().DBRef,
			thing.ToString(),
			""); // null for cloned-from (not a clone)

		// Phase 2b: C# object-lifecycle hooks fire alongside the softcode OBJECT`CREATE event.
		if (parser.ServiceProvider.GetService<IPluginHookDispatcher>() is { } createHooks)
		{
			await createHooks.ObjectCreatedAsync(thing, executor.Object().DBRef);
		}

		return thing;
	}

	/// <summary>
	/// The <c>OBJECT`CREATE</c> event and the object-lifecycle hook for a room or an exit.
	/// <c>do_real_open</c> and <c>do_dig</c> queue the event with the new object alone
	/// (<c>queue_event(player, "OBJECT`CREATE", "%s", unparse_objid(...))</c>, <c>src/create.c:181</c>,
	/// <c>:526</c>).
	/// </summary>
	/// <remarks>
	/// Callers run this after <see cref="WithRequestedDbrefsAsync"/> has released its gate: the event's
	/// handler runs inline, and one that builds at a requested dbref of its own would otherwise wait on
	/// the gate its caller is holding.
	/// </remarks>
	public static async ValueTask AnnounceCreatedAsync(IMUSHCodeParser parser, IEventService eventService,
		AnySharpObject executor, DBRef created)
	{
		await eventService.TriggerEventAsync(SharpEvents.ObjectCreate, executor.Object().DBRef, created.ToString());

		if (parser.ServiceProvider.GetService<IPluginHookDispatcher>() is { } createHooks)
		{
			await createHooks.ObjectCreatedAsync(created, executor.Object().DBRef);
		}
	}

	/// <summary>
	/// The end of PennMUSH's <c>do_pcreate</c> (<c>src/wiz.c:140-144</c>): the creation is recorded as the
	/// player's last connect (<see cref="ConnectRecord.CreatedAsync"/>), the creator is told the new
	/// player's dbref and password, and <c>PLAYER`CREATE</c> is queued. <c>@pcreate</c> and
	/// <c>pcreate()</c> (<c>src/fundb.c:2140</c>) both end here.
	/// </summary>
	/// <remarks>Like <see cref="AnnounceCreatedAsync"/>, callers run this once the requested-dbref gate is released.</remarks>
	public static async ValueTask AnnouncePlayerCreatedAsync(IMUSHCodeParser parser, IMediator mediator, INotifyService notifyService,
		IEventService eventService, AnySharpObject executor, string name, string password, DBRef player)
	{
		await ConnectRecord.CreatedAsync(mediator, player);
		await LastCreated.RecordAsync(mediator, executor.Object().DBRef, LastCreated.Slot.Player, player);
		await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PlayerCreatedFormat), executor,
			name, player.Number, password);

		// PennMUSH spec: player`create (objid, name, how, descriptor, email)
		await eventService.TriggerEventAsync(SharpEvents.PlayerCreate,
			executor.Object().DBRef, // Enactor is the wizard who did the creating
			player.ToString(),
			name,
			"pcreate",
			"", // descriptor (not applicable for pcreate)
			""); // email (not applicable for pcreate)
	}

	/// <summary>
	/// The whole of PennMUSH's <c>do_dig</c> (<c>src/create.c:466-522</c>): a room, optionally an exit
	/// to it from where the digger stands and an exit back, each charged on its own and each asked for
	/// independently — a refused exit costs only itself, and nothing already paid for is taken back.
	/// <para><c>fun_dig</c> hands <c>args</c> straight to <c>do_dig</c> (<c>src/fundb.c:2177-2189</c>),
	/// so <c>dig()</c> is this same body and not the thinner copy it used to be — it opened no exits at
	/// all.</para>
	/// </summary>
	/// <remarks>
	/// <c>@dig/teleport</c> (<c>create.c:518-521</c>) is not here: Penn re-runs the whole of
	/// <c>@teleport</c> so NO_TEL and Z_TEL still apply, which belongs with the teleport seam rather
	/// than with the digging.
	/// <para><paramref name="quiet"/> leaves out what was built. A refusal is always told.</para>
	/// </remarks>
	public static async ValueTask<Result<DBRef>> DigAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IEventService eventService,
		IPermissionService permissionService,
		ILockService lockService,
		IAttributeService attributeService,
		AnySharpObject executor,
		MString roomName,
		MString? exitTo,
		MString? exitFrom,
		MString? roomDbref,
		MString? toDbref,
		MString? fromDbref,
		Func<DBRef, ValueTask>? beforeRoomEvent = null,
		bool quiet = false)
	{
		if (string.IsNullOrWhiteSpace(roomName.ToPlainText()))
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef, nameof(ErrorMessages.Notifications.DigWhat),
				executor);
			return new Error<string>(ErrorMessages.Returns.NoRoomNameSpecified);
		}

		// create.c:480-490 settles all three requested dbrefs before new_object(), so one that cannot be
		// honoured digs nothing at all rather than leaving a room behind.
		var openedExits = new List<DBRef>();
		var dug = await WithRequestedDbrefsAsync(mediator, notifyService, executor,
			[roomDbref, toDbref, fromDbref],
			async at => await DugAsync(mediator, cycleChecker, configuration, notifyService, permissionService,
				lockService, attributeService, executor, roomName, exitTo, exitFrom, at[0], at[1], at[2], openedExits, quiet));

		// Outside the gate. Each exit's do_real_open queues its own event (create.c:181) before do_dig
		// queues the room's (:526), so the exits come first.
		foreach (var exit in openedExits)
		{
			await AnnounceCreatedAsync(parser, eventService, executor, exit);
		}

		if (dug is DBRef room)
		{
			// @dig/teleport moves the digger (:518-525) before the room's event is queued.
			if (beforeRoomEvent is not null)
			{
				await beforeRoomEvent(room);
			}

			await AnnounceCreatedAsync(parser, eventService, executor, room);
		}

		return dug;
	}

	/// <summary>The digging itself, once every requested dbref has passed its gate.</summary>
	private static async ValueTask<Result<DBRef>> DugAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		IAttributeService attributeService,
		AnySharpObject executor,
		MString roomName,
		MString? exitTo,
		MString? exitFrom,
		DBRef? roomAt,
		DBRef? toAt,
		DBRef? fromAt,
		List<DBRef> openedExits,
		bool quiet)
	{
		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);

		// create.c:480 — do_dig charges the room before new_object(), and each exit below is charged
		// again on its own inside do_real_open (:130). An exhausted quota and a dbref the provider
		// would not give up are different answers, so the one actually handed back is the one reported.
		return await RoomChargedAsync(mediator, configuration, notifyService, executor, roomName.ToPlainText(),
			owner, roomAt) switch
		{
			DBRef dug => await RoomDugAsync(mediator, cycleChecker, configuration, notifyService, permissionService,
				lockService, attributeService, executor, roomName, exitTo, exitFrom, dug, toAt, fromAt, openedExits, quiet),
			Error<string> refused => refused
		};
	}

	/// <summary>
	/// The zone, the report and the two exits, once the room exists — <c>do_dig</c> from
	/// <c>create.c:492</c> onwards. The answer is the room either way, as it is in Penn, and what was
	/// already paid for stays.
	/// </summary>
	private static async ValueTask<Result<DBRef>> RoomDugAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		IAttributeService attributeService,
		AnySharpObject executor,
		MString roomName,
		MString? exitTo,
		MString? exitFrom,
		DBRef dug,
		DBRef? toAt,
		DBRef? fromAt,
		List<DBRef> openedExits,
		bool quiet)
	{
		if (!quiet)
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef,
				nameof(ErrorMessages.Notifications.RoomCreatedWithNumberFormat), executor, roomName, dug.Number);
		}

		if (await mediator.Send(new GetObjectNodeQuery(dug)) is not (AnySharpObject and SharpRoom room))
		{
			throw new InvalidOperationException("The room just dug must exist.");
		}

		// Zone(room) = Zone(player) (create.c:494), each zone the cycle guard allows.
		await InheritZonesAsync(mediator, cycleChecker, executor, room);

		var where = await executor.Where();

		// create.c:507-517 — the exit to the new room is sourced where the digger stands, and the exit
		// back is sourced in the new room and linked to "here", which parse_linkable_room resolves to
		// speech_loc(player). do_dig discards each do_real_open's answer and asks for the next exit
		// regardless, so a forward exit the digger may not source where they stand does not cost them
		// the return exit, which is sourced in the room they just dug and do own. This is where do_dig
		// and do_open differ: do_open gates its return exit on GoodObject(forward) (:230), do_dig does
		// not.
		if (Given(exitTo) is not null)
		{
			await DugExitAsync(mediator, cycleChecker, configuration, notifyService, permissionService, lockService,
				attributeService, executor, exitTo!, where, $"#{dug.Number}", toAt, openedExits, quiet);
		}

		if (Given(exitFrom) is not null)
		{
			await DugExitAsync(mediator, cycleChecker, configuration, notifyService, permissionService, lockService,
				attributeService, executor, exitFrom!, room, "here", fromAt, openedExits, quiet);
		}

		return dug;
	}

	/// <summary>
	/// One of <c>do_dig</c>'s two exits. It is a <c>do_real_open</c> like any other
	/// (<c>create.c:507</c>, <c>:518</c>), so it is held to <c>can_open_from</c> on its source and
	/// <c>can_link_to</c> on its destination (<c>parse_linkable_room</c>, <c>create.c:61</c>) — which
	/// <c>@dig</c> never asked, and which matters more now that <c>dig()</c> reaches the same code from
	/// softcode.
	/// </summary>
	private static async ValueTask DugExitAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		IAttributeService attributeService,
		AnySharpObject executor,
		MString exitName,
		AnySharpContainer from,
		string linkTo,
		DBRef? requestedDbref,
		List<DBRef> openedExits,
		bool quiet)
	{
		if (await OpenExitAsync(mediator, cycleChecker, configuration, notifyService, permissionService, lockService,
				executor, exitName, from, requestedDbref, quiet) is not DBRef opened)
		{
			return;
		}

		openedExits.Add(opened);

		// unparse_dbref(room) for the exit in, "here" for the exit back (create.c:507, :517).
		await LinkOpenedExitAsync(mediator, notifyService, permissionService, attributeService, executor, opened,
			linkTo, quiet);
	}

	/// <summary>
	/// The source room <c>@open</c> and <c>open()</c> are given: <c>match_result(player, name, TYPE_ROOM,
	/// MAT_HERE | MAT_ABSOLUTE | MAT_TYPE)</c> (<c>src/create.c:211-212</c>, <c>src/fundb.c:2157-2158</c>),
	/// so <c>here</c> or a dbref that is a room, and nothing found by name. Silent: each caller words its
	/// own refusal — "Open from where?" and <c>#-1 INVALID SOURCE ROOM</c>.
	/// </summary>
	public static async ValueTask<AnyOptionalSharpContainer> SourceRoomAsync(IMUSHCodeParser parser,
		ILocateService locateService, AnySharpObject executor, string name)
		=> await locateService.Locate(parser, executor, executor, name, SourceRoomMatch) is AnySharpObject and SharpRoom room
			? new AnyOptionalSharpContainer(room)
			: new AnyOptionalSharpContainer(new None());

	/// <summary><c>MAT_HERE | MAT_ABSOLUTE | MAT_TYPE</c> with <c>TYPE_ROOM</c>.</summary>
	private const LocateFlags SourceRoomMatch = LocateFlags.MatchHereForLookerLocation | LocateFlags.AbsoluteMatch |
		LocateFlags.RoomsPreference | LocateFlags.OnlyMatchTypePreference;

	/// <summary>
	/// The link step of PennMUSH's <c>do_real_open</c> (<c>src/create.c:165-178</c>), which every exit
	/// a builder opens goes through: <c>@open</c>'s two, <c>open()</c>'s one and <c>@dig</c>'s two.
	/// "Trying to link..." first, then <c>check_var_link</c> and <c>parse_linkable_room</c>; an exit it
	/// cannot link is kept, unlinked, as Penn keeps it.
	/// </summary>
	/// <remarks>
	/// <c>parse_linkable_room</c> (<c>create.c:40-66</c>) reads <c>here</c>, <c>home</c> or a dbref
	/// (an objid too) and nothing else — not a name — and says "That is not a valid object." for the
	/// rest. <c>variable</c> is <c>check_var_link</c>'s (<c>:68-80</c>). The report prints both dbrefs
	/// bare, so a home link reads <c>#-3</c> and a variable one <c>#-2</c>: <c>Location(new_exit)</c> is
	/// <c>HOME</c> or <c>AMBIGUOUS</c> there, and SharpMUSH keeps those two in <c>_LINKTYPE</c>.
	/// <para>
	/// Each of <c>@open</c>, <c>open()</c> and <c>@dig</c> had a copy of this, and none of them read the
	/// keywords: <c>@open</c> matched a name and said why it could not, <c>open()</c> matched a name and
	/// said only "You can't link to that.", and <c>@dig</c> could link only the room it had dug.
	/// </para>
	/// </remarks>
	/// <returns>The container the exit now leads to; none for an exit left unlinked or linked to a keyword.</returns>
	public static async ValueTask<AnyOptionalSharpContainer> LinkOpenedExitAsync(
		IMediator mediator,
		INotifyService notifyService,
		IPermissionService permissionService,
		IAttributeService attributeService,
		AnySharpObject executor,
		DBRef opened,
		string linkTo,
		bool quiet = false)
	{
		if (!quiet)
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef, nameof(ErrorMessages.Notifications.TryingToLink),
				executor);
		}

		if (await mediator.Send(new GetObjectNodeQuery(opened)) is not (AnySharpObject exitObject and SharpExit exit))
		{
			throw new InvalidOperationException("The exit just opened must exist.");
		}

		// check_var_link, then parse_linkable_room's "home": both become Location(new_exit) unchecked.
		var keyword = linkTo.Trim() switch
		{
			var word when word.Equals(TeleportHelpers.LinkTypeVariable, StringComparison.OrdinalIgnoreCase)
				=> (Type: TeleportHelpers.LinkTypeVariable, Number: VariableDbref),
			var word when word.Equals(TeleportHelpers.LinkTypeHome, StringComparison.OrdinalIgnoreCase)
				=> (Type: TeleportHelpers.LinkTypeHome, Number: HomeDbref),
			_ => (Type: null, Number: 0)
		};

		if (keyword.Type is { } linkType)
		{
			await attributeService.SetAttributeAsync(executor, exitObject, TeleportHelpers.AttrLinkType,
				MarkupText.Plain(linkType));
			if (!quiet)
			{
				await notifyService.NotifyLocalized(executor.Object().DBRef,
					nameof(ErrorMessages.Notifications.LinkedExitToRoom), executor, opened.Number, keyword.Number);
			}

			return new AnyOptionalSharpContainer(new None());
		}

		return await LinkableRoomAsync(mediator, notifyService, permissionService, executor, linkTo.Trim()) switch
		{
			AnySharpContainer destination => await LinkedOpenedExitAsync(mediator, notifyService, executor, exit,
				destination, quiet),
			_ => new AnyOptionalSharpContainer(new None())
		};
	}

	/// <summary>The new exit's link, once <c>parse_linkable_room</c> has allowed the destination.</summary>
	private static async ValueTask<AnyOptionalSharpContainer> LinkedOpenedExitAsync(IMediator mediator,
		INotifyService notifyService, AnySharpObject executor, SharpExit exit, AnySharpContainer destination,
		bool quiet)
	{
		await mediator.Send(new LinkExitCommand(exit, destination));
		if (!quiet)
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef,
				nameof(ErrorMessages.Notifications.LinkedExitToRoom), executor, exit.Object.DBRef.Number,
				destination.Object().DBRef.Number);
		}

		return new AnyOptionalSharpContainer(destination);
	}

	/// <summary>
	/// PennMUSH <c>parse_linkable_room</c> (<c>src/create.c:40-66</c>) less its <c>home</c> arm, which
	/// <see cref="LinkOpenedExitAsync"/> reads with the keywords. It reports each refusal itself.
	/// </summary>
	private static async ValueTask<AnyOptionalSharpContainer> LinkableRoomAsync(IMediator mediator,
		INotifyService notifyService, IPermissionService permissionService, AnySharpObject executor, string roomName)
	{
		AnyOptionalSharpObject room = roomName.Equals("here", StringComparison.OrdinalIgnoreCase)
			? (await executor.Where()).WithExitOption()
			: DBRef.TryParse(roomName, out var dbref) && dbref is { } parsed
				? await mediator.Send(new GetObjectNodeQuery(parsed))
				: new AnyOptionalSharpObject(new None());

		if (room is not AnySharpObject found)
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef,
				nameof(ErrorMessages.Notifications.NotAValidObject), executor);
			return new AnyOptionalSharpContainer(new None());
		}

		if (await found.HasFlag("GOING"))
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef,
				nameof(ErrorMessages.Notifications.RoomBeingDestroyed), executor);
			return new AnyOptionalSharpContainer(new None());
		}

		// can_link_to. An exit is never a container in SharpMUSH, so it is refused here too.
		if (found.AsOptionalContainer is not AnySharpContainer container || !await permissionService.CanLinkToAsync(executor, found))
		{
			await notifyService.NotifyLocalized(executor.Object().DBRef,
				nameof(ErrorMessages.Notifications.CantLinkToThat), executor);
			return new AnyOptionalSharpContainer(new None());
		}

		return new AnyOptionalSharpContainer(container);
	}

	/// <summary>PennMUSH's <c>HOME</c> (<c>hdrs/dbdefs.h</c>), as <c>do_real_open</c> prints it.</summary>
	private const int HomeDbref = -3;

	/// <summary>PennMUSH's <c>AMBIGUOUS</c>, a variable link, as <c>do_real_open</c> prints it.</summary>
	private const int VariableDbref = -2;

	/// <summary>
	/// PennMUSH <c>can_open_from</c> (<c>hdrs/mushdb.h:94</c>): may <paramref name="player"/> source an
	/// exit in <paramref name="room"/>? Control, wizardry, royalty and the <c>Open_Anywhere</c> power
	/// each say yes outright; otherwise the room has to be OPEN_OK and its <c>@lock/open</c> has to
	/// pass. A guest may source one nowhere, and neither may anybody in something that is not a room.
	/// Refused, the answer says which of these failed.
	/// </summary>
	/// <remarks>
	/// Building (<c>@open</c>, <c>open()</c>, <c>@dig</c>, <c>dig()</c>, <c>@clone</c>) and
	/// <c>@teleport</c>'s exit relocation (<c>wiz.c:469</c>) all ask this one rule.
	/// </remarks>
	public static async ValueTask<Permission> OpenFromAsync(
		IPermissionService permissionService,
		ILockService lockService,
		AnySharpObject player,
		AnySharpContainer room)
	{
		var roomObject = room.WithExitOption();

		if (!room.IsRoom)
		{
			return new PermissionRefusal(nameof(ErrorMessages.Notifications.PermissionDeniedNotARoom),
				ErrorMessages.Notifications.PermissionDeniedNotARoom, roomObject.Object().Name);
		}

		if (await player.IsGuest())
		{
			return new PermissionRefusal(nameof(ErrorMessages.Notifications.PermissionDeniedGuest),
				ErrorMessages.Notifications.PermissionDeniedGuest);
		}

		if (await permissionService.Controls(player, roomObject)
				|| await player.IsWizard()
				|| await player.IsRoyalty()
				|| await player.HasPower("Open_Anywhere"))
		{
			return new Success();
		}

		if (!await roomObject.HasFlag("OPEN_OK"))
		{
			return PermissionRefusal.NotControlledNorFlag(roomObject, "OPEN_OK");
		}

		return await lockService.Evaluate(LockType.Open, roomObject, player)
			? new Success()
			: PermissionRefusal.Lock(roomObject, "Open");
	}

	/// <summary>
	/// PennMUSH's <c>do_real_open</c> (<c>src/create.c:96-180</c>) up to but not including the link:
	/// the source has to be a room (<c>:108-110</c>) the executor may open in (<c>:127</c>), a quota
	/// slot has to be payable (<c>:130</c>), the new exit inherits the executor's zone, and the opener
	/// is told which dbref it got.
	/// </summary>
	/// <remarks>
	/// The link is <see cref="LinkOpenedExitAsync"/>, which callers run once the exit exists:
	/// <c>@open</c> then reuses the destination as the second exit's source room (<c>create.c:236</c>).
	/// <para>So does <c>OBJECT`CREATE</c> (<c>create.c:181</c>): callers usually hold the requested-dbref
	/// gate here, and fire <see cref="AnnounceCreatedAsync"/> once it is released.</para>
	/// </remarks>
	public static async ValueTask<Result<DBRef>> OpenExitAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		AnySharpObject executor,
		MString exitName,
		AnySharpContainer sourceRoom,
		DBRef? requestedDbref = null,
		bool quiet = false)
	{
		if (!sourceRoom.IsRoom)
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ExitsOnlyFromRooms), executor);
			return new Error<string>(ErrorMessages.Returns.NotARoom);
		}

		// create.c:119-121.
		if (ExitNameAndAliases(exitName.ToPlainText(), configuration.CurrentValue.Cosmetic.OnlyAsciiInNames) is not (string name, string[] aliases))
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.StrangeExitName), executor);
			return new Error<string>(ErrorMessages.Returns.BadObjectName);
		}

		// create.c:127 then :130 — who may open here is settled before a slot is charged for it.
		if (await OpenFromAsync(permissionService, lockService, executor, sourceRoom) is PermissionRefusal refusal)
		{
			await notifyService.PermissionDenied(executor, refusal);
			return new Error<string>(refusal.ReturnText);
		}

		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);

		return await ExitChargedAsync(mediator, configuration, notifyService, executor, name, aliases,
			sourceRoom, owner, requestedDbref) switch
		{
			DBRef opened => await OpenedAsync(mediator, cycleChecker, notifyService, executor, opened, quiet),
			Error<string> refused => refused
		};
	}

	/// <summary>
	/// <c>ok_object_name</c>'s exit case (<c>src/predicat.c:808-850</c>): the name before the first
	/// <c>;</c>, then each alias with its leading spaces dropped. Each must be a legal name, and an empty
	/// alias may only come last. <see langword="null"/> when Penn would refuse the name.
	/// </summary>
	private static (string Name, string[] Aliases)? ExitNameAndAliases(string requested, bool asciiOnly)
	{
		var parts = requested.Split(';');
		if (!ObjectNames.IsLegal(parts[0], isExit: true, asciiOnly))
		{
			return null;
		}

		var aliases = parts[1..].Select(alias => alias.TrimStart(' ')).ToArray();
		var empty = Array.IndexOf(aliases, string.Empty);
		return (empty < 0 || empty == aliases.Length - 1) && aliases.All(alias => alias.Length == 0 || ObjectNames.IsLegal(alias, isExit: true, asciiOnly))
			? (parts[0], aliases.Where(alias => alias.Length > 0).ToArray())
			: null;
	}

	/// <summary>
	/// Unwraps the two unions a build at a requested dbref produces — the quota's refusal outside, the
	/// provider's refusal to give up the id inside — into the one a caller cares about.
	/// </summary>
	private static async ValueTask<Result<DBRef>> ChargedAtAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		AnySharpObject executor,
		Func<ValueTask<Result<DBRef>>> build)
	{
		switch (await WithBuildingQuotaAsync(mediator, configuration, notifyService, executor, build, takesFreeSlot: true))
		{
			case Result<DBRef> and DBRef created:
				return created;
			case Error<string> refused:
				return refused;
			default:
				await notifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.CreateDbrefUnavailable), executor);
				return new Error<string>(ErrorMessages.Returns.InvalidDbref);
		}
	}

	/// <summary><paramref name="creation"/>, with what it made recorded as the last <paramref name="slot"/> the executor created.</summary>
	private static async ValueTask<Result<DBRef>> RecordedAsync(IMediator mediator, AnySharpObject executor,
		LastCreated.Slot slot, ValueTask<Result<DBRef>> creation)
	{
		var result = await creation;
		if (result is DBRef created)
		{
			await LastCreated.RecordAsync(mediator, executor.Object().DBRef, slot, created);
		}

		return result;
	}

	/// <summary>A room, at the dbref asked for or at the next one the counter hands out, charged either way.</summary>
	private static ValueTask<Result<DBRef>> RoomChargedAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		AnySharpObject executor,
		string name,
		SharpPlayer owner,
		DBRef? requestedDbref,
		long? modified = null)
		=> RecordedAsync(mediator, executor, LastCreated.Slot.Room, requestedDbref is { } wanted
			? ChargedAtAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateRoomAtCommand(wanted, name, owner, modified)))
			: WithBuildingQuotaAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateRoomCommand(name, owner, ModifiedTime: modified))));

	/// <summary>An exit, at the dbref asked for or at the next one the counter hands out, charged either way.</summary>
	private static ValueTask<Result<DBRef>> ExitChargedAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		AnySharpObject executor,
		string name,
		string[] aliases,
		AnySharpContainer where,
		SharpPlayer owner,
		DBRef? requestedDbref)
		=> RecordedAsync(mediator, executor, LastCreated.Slot.Exit, requestedDbref is { } wanted
			? ChargedAtAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateExitAtCommand(wanted, name, aliases, where, owner)))
			: WithBuildingQuotaAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateExitCommand(name, aliases, where, owner))));

	/// <summary>A thing, at the dbref asked for or at the next one the counter hands out, charged either way.</summary>
	private static ValueTask<Result<DBRef>> ThingChargedAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		AnySharpObject executor,
		string name,
		AnySharpContainer into,
		SharpPlayer owner,
		AnySharpContainer home,
		DBRef? requestedDbref,
		long? modified = null)
		=> RecordedAsync(mediator, executor, LastCreated.Slot.Thing, requestedDbref is { } wanted
			? ChargedAtAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateThingAtCommand(wanted, name, into, owner, home, modified)))
			: WithBuildingQuotaAsync(mediator, configuration, notifyService, executor,
				async () => await mediator.Send(new CreateThingCommand(name, into, owner, home, ModifiedTime: modified))));

	/// <summary>The bookkeeping every freshly opened exit gets: the opener's zone, and the report.</summary>
	private static async ValueTask<Result<DBRef>> OpenedAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		INotifyService notifyService,
		AnySharpObject executor,
		DBRef exit,
		bool quiet)
	{
		if (await mediator.Send(new GetObjectNodeQuery(exit)) is AnySharpObject opened)
		{
			await InheritZonesAsync(mediator, cycleChecker, executor, opened);
		}

		if (!quiet)
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OpenedExit), executor,
				$"#{exit.Number}");
		}

		return exit;
	}

	/// <summary>
	/// One in-flight admission per owner. The count a build is measured against and the build it
	/// admits have to be taken together, or two callers spending an owner's last slot both see it
	/// free. PennMUSH needs no equivalent because it is single-threaded; SharpMUSH is single-process
	/// (<c>docs/design/engine-data-trunk.md</c>) but not single-threaded, so the serialization is per
	/// owner rather than global. The set is bounded by the number of players who have ever built.
	/// </summary>
	private static readonly ConcurrentDictionary<int, SemaphoreSlim> QuotaGates = new();

	/// <summary>
	/// PennMUSH's <c>can_pay_fees</c> (<c>src/predicat.c:435-463</c>) around one object's creation:
	/// guests may not build at all, and otherwise <c>pay_quota</c> (<c>:601-613</c>) must have a slot
	/// to charge. <paramref name="build"/> runs only if it does, so a refusal leaves nothing behind —
	/// Penn returns NOTHING from <c>do_create</c> rather than rolling anything back.
	/// <para>Every object is charged separately, as in Penn: <c>do_dig</c> charges the room
	/// (<c>create.c:480</c>) and each exit is charged again inside <c>do_real_open</c>
	/// (<c>:130</c>), so a dig that runs out mid-way keeps what it had already paid for.</para>
	/// <para>The money half of <c>can_pay_fees</c> is deliberately absent: SharpMUSH tracks no
	/// pennies. The database-size ceiling (<c>predicat.c:444-447</c>) applies to everyone: once the
	/// next creation would take a number above <c>max_dbref</c>, nothing more is built. A number freed
	/// for reuse is below it, so a full database still builds while one is free. A build at a dbref the
	/// command names (<paramref name="takesFreeSlot"/>) takes a free number below the counter, which Penn's
	/// <c>do_create</c> and <c>do_open</c> push onto the free list first, so the ceiling never refuses it.</para>
	/// </summary>
	public static async ValueTask<Result<T>> WithBuildingQuotaAsync<T>(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		AnySharpObject executor,
		Func<ValueTask<T>> build,
		bool takesFreeSlot = false)
	{
		if (await executor.IsGuest())
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.GuestCantBuild), executor);
			return new Error<string>(ErrorMessages.Returns.PermissionDenied);
		}

		if (!takesFreeSlot
			&& configuration.CurrentValue.Limit.MaxDbReference is > 0 and var maxDbref
			&& await mediator.Send(new GetNextDbrefQuery()) > maxDbref)
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DatabaseFull), executor);
			return new Error<string>(ErrorMessages.Returns.DatabaseFull);
		}

		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
		var gate = QuotaGates.GetOrAdd(owner.Object.DBRef.Number, _ => new SemaphoreSlim(1, 1));

		await gate.WaitAsync();
		try
		{
			if (!await AdmitsBuildAsync(mediator, configuration, executor, owner))
			{
				await notifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.BuildingQuotaExhausted), executor);
				return new Error<string>(ErrorMessages.Returns.BuildingQuotaExhausted);
			}

			return await build();
		}
		finally
		{
			gate.Release();
		}
	}

	/// <summary>
	/// The quota half of <c>can_pay_fees(newowner, ...)</c> that PennMUSH's <c>do_chown</c> asks
	/// (<c>src/set.c:226</c>), around the transfer itself: <paramref name="transfer"/> runs only when
	/// <paramref name="receiver"/> has a slot, under the receiver's gate in <see cref="QuotaGates"/>, so
	/// two transfers, or a transfer and a build, cannot both take the last slot.
	/// </summary>
	public static async ValueTask<bool> WithReceivingQuotaAsync(IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration, SharpPlayer receiver, Func<ValueTask> transfer)
	{
		var gate = QuotaGates.GetOrAdd(receiver.Object.DBRef.Number, _ => new SemaphoreSlim(1, 1));

		await gate.WaitAsync();
		try
		{
			if (!await AdmitsBuildAsync(mediator, configuration, new AnySharpObject(receiver), receiver))
			{
				return false;
			}

			await transfer();
			return true;
		}
		finally
		{
			gate.Release();
		}
	}

	/// <summary>
	/// <c>pay_quota</c> (<c>src/predicat.c:601-613</c>): <c>USE_QUOTA &amp;&amp; !NoQuota(who) &amp;&amp;
	/// (curr - cost &lt; 0)</c> is the refusal, so the system being off and the holder being exempt
	/// each let anything through.
	/// <para>Penn's <c>curr</c> is <c>get_current_quota</c>, the RQUOTA attribute it debits on every
	/// build and credits back on destruction (<c>destroy.c:642</c>) and <c>@chown</c>
	/// (<c>set.c:235</c>). SharpMUSH stores the limit instead and subtracts what the owner holds, which
	/// is Penn's own fallback when RQUOTA is missing (<c>predicat.c:561-572</c>). The two admit the
	/// same builds, and the derived form cannot drift out of step with reality, so nothing has to
	/// refund it.</para>
	/// </summary>
	private static async ValueTask<bool> AdmitsBuildAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		AnySharpObject executor,
		SharpPlayer owner)
	{
		if (!configuration.CurrentValue.Limit.UseQuota || await NoQuotaAsync(executor, owner))
		{
			return true;
		}

		var cost = (int)configuration.CurrentValue.Cost.QuotaCost;
		var owned = await mediator.Send(new GetOwnedObjectCountQuery(owner));

		return owner.Quota - owned >= cost;
	}

	/// <summary>
	/// How many more objects <paramref name="executor"/> may build before <see cref="WithBuildingQuotaAsync{T}"/> refuses
	/// one, by the same test; null when nothing limits it.
	/// </summary>
	public static async ValueTask<int?> BuildsLeftAsync(IMediator mediator, IOptionsWrapper<SharpMUSHOptions> configuration,
		AnySharpObject executor)
	{
		if (await executor.IsGuest()) return 0;
		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
		var cost = (int)configuration.CurrentValue.Cost.QuotaCost;
		if (!configuration.CurrentValue.Limit.UseQuota || cost <= 0 || await NoQuotaAsync(executor, owner)) return null;
		return BuildsAdmitted(owner.Quota - await mediator.Send(new GetOwnedObjectCountQuery(owner)), cost);
	}

	/// <summary>
	/// How much quota <paramref name="holder"/>'s owner has left, as <see cref="AdmitsBuildAsync"/> counts it; null when
	/// nothing limits what <paramref name="holder"/> builds.
	/// </summary>
	public static async ValueTask<int?> QuotaLeftAsync(IMediator mediator, IOptionsWrapper<SharpMUSHOptions> configuration,
		AnySharpObject holder)
	{
		if (await holder.IsGuest()) return 0;
		var owner = await holder.Object().Owner.WithCancellation(CancellationToken.None);
		if (!configuration.CurrentValue.Limit.UseQuota || await NoQuotaAsync(holder, owner)) return null;
		return owner.Quota - await mediator.Send(new GetOwnedObjectCountQuery(owner));
	}

	/// <summary>
	/// How many builds in a row <see cref="AdmitsBuildAsync"/> lets through with <paramref name="left"/> slots free: each
	/// needs <paramref name="cost"/> free, and takes one.
	/// </summary>
	public static int BuildsAdmitted(int left, int cost) => Math.Max(0, left - cost + 1);

	/// <summary>
	/// <c>NoQuota(x)</c> (<c>hdrs/mushdb.h:44-47</c>): privileged, or owned by someone privileged, or
	/// holding No_Quota, or — unless MISTRUSTed, which is what stops an object borrowing its owner's
	/// exemption — owned by a holder of it. The Immortal power, TinyMUX's and RhostMUSH's IMMORTAL, needs no quota
	/// either.
	/// </summary>
	private static async ValueTask<bool> NoQuotaAsync(AnySharpObject executor, SharpPlayer owner)
	{
		var ownerObject = new AnySharpObject(owner);

		return await executor.IsPriv()
			|| await ownerObject.IsPriv()
			|| await executor.HasPower("No_Quota")
			|| await executor.HasPower("Immortal")
			|| (!await executor.HasFlag("MISTRUST") && (await ownerObject.HasPower("No_Quota") || await ownerObject.HasPower("Immortal")));
	}

	/// <summary>
	/// The whole of PennMUSH's <c>do_clone</c> (<c>src/create.c:679-812</c>) and the
	/// <c>clone_object</c> (<c>:614-668</c>) it calls. <c>fun_clone</c> is one line of <c>do_clone</c>
	/// (<c>src/fundb.c</c>), so <c>@clone</c> and <c>clone()</c> are the same body with two different
	/// ways of naming the target; written out twice, the function was the weaker of the two and the
	/// command was missing what neither had.
	/// </summary>
	/// <remarks>
	/// Two places this deliberately parts company with Penn's implementation, both because the
	/// difference there is an artifact of which C function does the work rather than a contract:
	/// <list type="bullet">
	/// <item><c>OBJECT`CREATE</c> names the cloned-from object for every type. Penn's exit branch
	/// reaches the event through <c>do_real_open</c>, which knows nothing about cloning and passes the
	/// new exit alone (<c>:177</c>), while the thing and room branches pass both (<c>:663</c>).</item>
	/// <item><c>ACLONE</c> is <em>not</em> queued for an exit, which does match Penn: its branch returns
	/// at <c>:806</c> without ever reaching a <c>real_did_it</c>, unlike <c>:727</c> and <c>:742</c>.
	/// Queueing one there would be an invention.</item>
	/// </list>
	/// </remarks>
	public static async ValueTask<Result<DBRef>> CloneAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		IAttributeService attributeService,
		IFlagAndPowerService flagAndPowerService,
		IDidItService didItService,
		IEventService eventService,
		ILogger? logger,
		AnySharpObject executor,
		AnySharpObject target,
		MString? newName,
		bool preserve,
		MString? requestedDbref = null,
		CloneOptions options = default)
	{
		if (await permissionService.Check(executor, Requires.ControlOf(target)) is PermissionRefusal notControlled)
		{
			await notifyService.PermissionDenied(executor, notControlled);
			return new Error<string>(notControlled.ReturnText);
		}

		if (target.IsPlayer)
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CannotClonePlayers), executor);
			return new Error<string>(ErrorMessages.Returns.InvalidObjectType);
		}

		// create.c:711-714. Penn refuses the switch itself rather than quietly downgrading to a plain
		// clone, and refuses it before anything is built. Being allowed to set WIZARD is not the same
		// permission as being allowed to carry one across on someone else's object, which is why this
		// gate is wizardry and not whatever the flag setter would have accepted.
		if (preserve && !await executor.IsWizard())
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ClonePreserveWizardOnly), executor);
			return new Error<string>(ErrorMessages.Returns.PermissionDenied);
		}

		var name = newName?.ToPlainText() is { } given && !string.IsNullOrWhiteSpace(given)
			? given
			: target.Object().Name;
		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);

		// create.c:728-731 for a thing or a room — `if (IsRoom(player)) moveto(clone, player) else
		// moveto(clone, Location(player))` — and create.c:771-773 for an exit, whose do_real_open is
		// handed a pseudo of NOTHING and so sources from speech_loc(player) (create.c:97; speech.c:109:
		// a room is itself, an exit is its source, anything else is its location). The two agree, so one
		// expression serves both. @create's rule — hand it to the executor whenever the executor can hold
		// something — is the wrong one here: it is true of every player, so a player's clone landed in
		// their own inventory instead of beside the original.
		var into = await executor.Where();

		// TinyMUX's and RhostMUSH's /inventory: a thing cloned into the cloner's own hands, when the cloner
		// can hold one.
		if (options.Inventory && target.IsThing)
		{
			into = executor switch
			{
				SharpPlayer player => player,
				SharpThing thing => thing,
				_ => into
			};
		}

		// "We give the clone the same modification time that its other clone has, but update the
		// creation time" (create.c:653-655). A null creation time is now; the modification time is the
		// original's.
		var modified = target.Object().ModifiedTime;

		// create.c:725, :741 — each type's branch asks can_pay_fees before it clones anything, and the
		// exit branch reaches do_real_open, which asks for itself (:130).
		// cmd_clone passes args_right[2] as newdbref (cmds.c:382-386), and fun_clone args[2]
		// (fundb.c:2192-2212); both reach make_first_free_wrapper — power, syntax and availability —
		// before do_clone builds anything, and hold the slot for as long as the build takes.
		return await WithRequestedDbrefsAsync(mediator, notifyService, executor, [requestedDbref],
			async at => await CreateCloneAsync(mediator, cycleChecker, configuration, notifyService, permissionService,
				lockService, executor, target, name, into, owner, modified, at[0])) switch
		{
			// Outside the gate: ClonedAsync fires OBJECT`CREATE and the plugin hook, and queues ACLONE.
			DBRef cloneDbRef => await ClonedAsync(parser, mediator, notifyService, attributeService,
				flagAndPowerService, didItService, eventService, logger, executor, target, owner, preserve,
				cloneDbRef, options.FromParent),
			// A guest refusal, an exhausted quota and a dbref the provider would not give up are
			// three different answers; the caller is handed the one it was actually given.
			Error<string> refused => refused
		};
	}

	/// <summary>Everything <c>do_clone</c> carries across once the clone itself exists.</summary>
	private static async ValueTask<Result<DBRef>> ClonedAsync(
		IMUSHCodeParser parser,
		IMediator mediator,
		INotifyService notifyService,
		IAttributeService attributeService,
		IFlagAndPowerService flagAndPowerService,
		IDidItService didItService,
		IEventService eventService,
		ILogger? logger,
		AnySharpObject executor,
		AnySharpObject target,
		SharpPlayer owner,
		bool preserve,
		DBRef cloneDbRef,
		bool fromParent)
	{
		if (await mediator.Send(new GetObjectNodeQuery(cloneDbRef)) is not AnySharpObject clonedObj)
		{
			throw new InvalidOperationException("The clone just created must exist.");
		}

		// create.c:777-788: an exit cloned under a name with aliases keeps those, not the original's.
		var cloneAliases = clonedObj.IsExit
			? (await mediator.CreateStream(new GetAttributeQuery(cloneDbRef, [Library.Services.PlayerAliases.AttributeName]))
				.LastOrDefaultAsync())?.Value
			: null;

		// TinyMUX's and RhostMUSH's /parent: the clone inherits the original's attributes as its child
		// rather than holding copies.
		if (!fromParent)
		{
			await CopyAttributesAsync(mediator, attributeService, logger, executor, target, clonedObj, owner);
		}

		if (cloneAliases is not null)
		{
			await attributeService.SetAttributeAsync(executor, clonedObj, Library.Services.PlayerAliases.AttributeName, cloneAliases);
		}

		var clonedLocks = target.Object().Locks
			.Where(entry => !entry.Value.Flags.HasFlag(Library.Services.LockService.LockFlags.NoClone));
		foreach (var (lockName, _) in clonedLocks)
		{
			var copied = await mediator.Send(new CopyLockCommand(target.Object(), clonedObj.Object(), lockName, executor));
			if (copied is Error<string> failure)
			{
				await notifyService.Notify(executor, $"Unable to clone {lockName} lock: {failure.Value}", executor);
			}
		}

		await CopyFlagsAsync(flagAndPowerService, executor, target, clonedObj);
		await CopyPrivilegesAsync(mediator, flagAndPowerService, notifyService, executor, target, clonedObj,
			preserve);

		// create.c:636 and :788 — `Zone(clone) = Zone(thing)`, an unconditional assignment, so an
		// original with no zone leaves the clone with none. That matters for an exit, which reaches
		// here through do_real_open and so arrives carrying the cloner's zone (create.c:131); copying
		// only a zone that exists would leave the cloner's behind.
		// An original in several zones leaves the clone in all of them, in the same order.
		switch (await mediator.ZonesOfAsync(target))
		{
			case []:
				await mediator.Send(new UnsetObjectZoneCommand(clonedObj));
				break;
			case var zones:
				await mediator.Send(new SetObjectZonesCommand(clonedObj, zones));
				break;
		}

		if (fromParent)
		{
			await mediator.Send(new SetObjectParentCommand(clonedObj, target));
		}
		else if (await target.Object().Parent.WithCancellation(CancellationToken.None) is AnySharpObject parent)
		{
			await mediator.Send(new SetObjectParentCommand(clonedObj, parent));
		}

		// create.c:653-655 gives a cloned thing or room its original's modification time, and atr_cpy and
		// clone_locks leave it there; the attribute copies above stamped it, so it goes back. An exit is a
		// do_real_open, whose time is its own.
		if (!target.IsExit)
		{
			await mediator.Send(new SetObjectTimestampsCommand(cloneDbRef, clonedObj.Object().CreationTime,
				target.Object().ModifiedTime));
		}

		await eventService.TriggerEventAsync(SharpEvents.ObjectCreate, executor.Object().DBRef,
			cloneDbRef.ToString(),
			target.Object().DBRef.ToString()); // cloned-from

		if (parser.ServiceProvider.GetService<IPluginHookDispatcher>() is { } createHooks)
		{
			await createHooks.ObjectCreatedAsync(cloneDbRef, executor.Object().DBRef);
		}

		// create.c:727 `Cloned: Object %s.` for a thing and :744 `Cloned: Room #%d.` for a room, each with
		// the bare dbref. An exit gets neither: its branch is a do_real_open (:771-773), whose own
		// "Opened exit #N" is the only line do_clone leaves behind for one.
		if (!target.IsExit)
		{
			await notifyService.NotifyLocalized(executor,
				target.IsRoom
					? nameof(ErrorMessages.Notifications.ClonedRoom)
					: nameof(ErrorMessages.Notifications.ClonedObject),
				executor, $"#{cloneDbRef.Number}");
		}

		// real_did_it(player, clone, NULL, NULL, NULL, NULL, "ACLONE", …) — create.c:727 and :742. The
		// attribute has just been copied onto the clone, and it runs there with the cloner as enactor.
		// See the remarks above for why an exit gets none.
		if (!target.IsExit)
		{
			await didItService.DidIt(parser, new DidItRequest(executor, clonedObj, AWhat: "ACLONE"));
		}

		return cloneDbRef;
	}

	/// <summary>
	/// The object itself, per type. A thing keeps the original's home (<c>create.c:657</c>); a room
	/// arrives with no exits and no drop-to, which <c>create.c:656</c> clears and a fresh room does not
	/// have; an exit is re-opened onto the original's destination, which is what <c>do_real_open</c>
	/// does for <c>do_clone</c> at <c>create.c:765-780</c> and what SharpMUSH left out, so a cloned
	/// exit led nowhere. An unlinked original still clones to an unlinked exit.
	/// </summary>
	private static async ValueTask<Result<DBRef>> CreateCloneAsync(
		IMediator mediator,
		IRelationshipCycleChecker cycleChecker,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		INotifyService notifyService,
		IPermissionService permissionService,
		ILockService lockService,
		AnySharpObject executor,
		AnySharpObject target,
		string name,
		AnySharpContainer into,
		SharpPlayer owner,
		long modified,
		DBRef? requestedDbref)
	{
		switch (target)
		{
			case SharpThing thing:
				return await ThingChargedAsync(mediator, configuration, notifyService, executor, name, into, owner,
					await thing.Home.WithCancellation(CancellationToken.None), requestedDbref, modified);

			case SharpRoom:
				return await RoomChargedAsync(mediator, configuration, notifyService, executor, name, owner,
					requestedDbref, modified);

			case SharpExit exit:
				// create.c:771-773 — the exit branch is a do_real_open, so it is held to everything one
				// is: the source must be a room (:108-110), can_open_from must admit the cloner (:127),
				// and only then is a slot charged (:130). Charging the clone directly skipped the first
				// two, so a mortal could clone an exit into a room they may not open in. Its new_object takes
				// the time now (db.c), not the original's: create.c:653-655 is clone_object's, which an exit
				// never reaches.
				return await OpenExitAsync(mediator, cycleChecker, configuration, notifyService, permissionService,
					lockService, executor, MarkupText.Plain(name), into, requestedDbref) switch
				{
					DBRef cloned => await ReopenedAsync(mediator, notifyService, permissionService, executor, exit,
						cloned),
					Error<string> refused => refused
				};

			default:
				// CloneAsync refuses a player before reaching here, and the union has no fifth case.
				throw new InvalidOperationException($"Nothing can clone a {target.GetType().Name}.");
		}
	}

	/// <summary>
	/// The cloned exit's destination, which is the original's (create.c:765-780) — but only if the
	/// cloner may link there. <c>do_clone</c> hands that destination to <c>do_real_open</c> as its
	/// <c>linkto</c>, and says why in as many words: "For exits, we don't want people to be able to
	/// link it to a location they can't with <c>@open</c>. So, all this stuff." (create.c:753-756).
	/// <c>do_real_open</c> resolves a <c>linkto</c> through <c>parse_linkable_room</c>
	/// (<c>:41-67</c>), which is where <c>can_link_to</c> lives.
	/// <para>A refusal keeps the exit and leaves it unlinked (<c>create.c:165-171</c>), as every other
	/// link in this file does. Relinking unconditionally let someone who controls an exit mint more
	/// exits into a destination that is no longer open to them — the room was LINK_OK when the
	/// original was linked, or the exit was chowned to them afterwards.</para>
	/// </summary>
	private static async ValueTask<Result<DBRef>> ReopenedAsync(
		IMediator mediator,
		INotifyService notifyService,
		IPermissionService permissionService,
		AnySharpObject executor,
		SharpExit original,
		DBRef cloned)
	{
		if (await original.Home.WithCancellation(CancellationToken.None) is not AnySharpContainer destination)
		{
			// An unlinked original clones to an unlinked exit, with nothing to refuse.
			return cloned;
		}

		if (!await permissionService.CanLinkToAsync(executor, destination.WithExitOption()))
		{
			await notifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CantLinkToThat), executor);
			return cloned;
		}

		if (await mediator.Send(new GetObjectNodeQuery(cloned)) is AnySharpObject and SharpExit clonedExit)
		{
			await mediator.Send(new LinkExitCommand(clonedExit, destination));
		}

		return cloned;
	}

	/// <summary>
	/// Penn's <c>atr_cpy</c> (<c>attrib.c:1692-1710</c>) walks the source's flat, sorted attribute
	/// list — branch vs. leaf is purely a naming convention over one namespace — and for each attribute
	/// checks AF_Nocopy, then calls <c>atr_new_add(..., makeroots: false)</c>. With makeroots false,
	/// <c>atr_new_add</c> (<c>attrib.c:756-820</c>) silently aborts without adding when the immediate
	/// parent isn't already on the destination (<c>:804-806</c>). Because the list is sorted with parent
	/// before child, a no_clone BRANCH is itself skipped by atr_cpy, and its leaves then find no parent
	/// on the clone either and are dropped too — incidentally, via the missing-root abort, not via any
	/// permission walk of their own. <c>GetAttributesByRegexAsync</c> (via <c>GetAttributesQuery</c> in
	/// Regex mode) is used here rather than a depth-1 enumeration (or the unsorted
	/// <c>GetAttributesAsync</c>) because it walks the whole tree and sorts LongName ascending — parent
	/// before child — which this skip-propagation depends on.
	/// </summary>
	private static async ValueTask CopyAttributesAsync(
		IMediator mediator,
		IAttributeService attributeService,
		ILogger? logger,
		AnySharpObject executor,
		AnySharpObject target,
		AnySharpObject clonedObj,
		SharpPlayer owner)
	{
		var skippedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		await foreach (var sourceAttribute in mediator.CreateStream(
			new GetAttributesQuery(target.Object().DBRef, ".*", false, IAttributeService.AttributePatternMode.Regex)))
		{
			var attr = sourceAttribute.Attribute;
			var longName = attr.LongName!;
			var attrPath = longName.Split('`');
			var lastSeparator = longName.LastIndexOf('`');
			var parentLongName = lastSeparator < 0 ? null : longName[..lastSeparator];
			var parentSkipped = parentLongName is not null && skippedAttributes.Contains(parentLongName);

			// The "_"-prefix skip is a pre-existing SharpMUSH-only filter, orthogonal to Penn's
			// no_clone. It folds into the same skip set so that a "_"-prefixed branch's children don't
			// get silently auto-vivified a stripped-down parent — the missing-root hazard the no_clone
			// propagation above exists to avoid.
			if (attr.IsNoCopy() || attr.Name.StartsWith('_') || parentSkipped)
			{
				skippedAttributes.Add(longName);
				continue;
			}

			// AL_CREATOR(ptr) is passed through unchanged in atr_cpy (attrib.c:1706) — a cloned
			// attribute keeps its original creator, not the cloner.
			var creator = await attr.Owner.WithCancellation(CancellationToken.None) ?? owner;
			var setResult = attr.StoredValue is { } stored
				? await attributeService.SetStoredAttributeAsync(executor, clonedObj, longName, stored, creator)
				: await attributeService.SetAttributeAsync(executor, clonedObj, longName, attr.Value, creator);

			// A failed set means the branch was NOT actually copied. Treating it as skipped keeps the
			// invariant this whole loop depends on: a LongName only avoids the skip set if it genuinely
			// landed on the clone. Without this, a child under a branch that failed to set would still
			// see its parent as "not skipped" and auto-vivify a stripped-down stand-in — the exact
			// hazard this propagation exists to prevent. Unreachable today (the clone's owner always
			// controls the freshly-created destination), but one permission change away from live.
			if (setResult is Error<string>)
			{
				skippedAttributes.Add(longName);
				continue;
			}

			// AL_FLAGS(ptr) is assigned directly alongside AL_CREATOR on the very same atr_new_add call
			// (attrib.c:1706-1707) — Penn copies the flags too, with no permission gate at all:
			// atr_new_add is a deliberately "dangerous", bypass-everything helper reserved for database
			// load and atr_cpy (its own doc comment, attrib.c:750-754). SetAttributeAsync only just
			// created the destination attribute with whatever SharpAttributeEntry.DefaultFlags applies
			// (AttributeService.cs, applied inside SetAttributeCommand's handler) — a SharpMUSH-only
			// mechanism Penn has no equivalent of — so the destination flag set is forced to match the
			// source's exactly, mirroring Penn's unconditional overwrite rather than a union. Goes
			// straight through SetAttributeFlagCommand/UnsetAttributeFlagCommand (no permission checks
			// in either handler) rather than AttributeService.SetAttributeFlagsAsync, for the same
			// bypass reason atr_new_add itself bypasses can_write_attr.
			var destAttribute = await mediator.CreateStream(new GetAttributeQuery(clonedObj.Object().DBRef, attrPath))
				.LastOrDefaultAsync();

			if (destAttribute is null)
			{
				// SetAttributeAsync above reported success, so the destination attribute should exist —
				// this re-fetch failing is not the "copy failed" case handled above (that one still owns
				// skippedAttributes so children don't auto-vivify a stripped parent). Here the value
				// genuinely landed; only the flag sync had nothing to attach to. Surface it instead of
				// silently leaving the clone's flags at SetAttributeAsync's defaults.
				logger?.LogWarning(
					"Clone flag sync skipped for {LongName} on {CloneDbRef}: destination attribute was not found immediately after a successful set",
					longName, clonedObj.Object().DBRef);
				continue;
			}

			var sourceFlagNames = attr.Flags.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var destFlagNames = destAttribute.Flags.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

			foreach (var flag in destAttribute.Flags.Where(f => !sourceFlagNames.Contains(f.Name)))
			{
				await mediator.Send(new UnsetAttributeFlagCommand(clonedObj.Object().DBRef, destAttribute, flag));
			}

			foreach (var flag in attr.Flags.Where(f => !destFlagNames.Contains(f.Name)))
			{
				await mediator.Send(new SetAttributeFlagCommand(clonedObj.Object().DBRef, destAttribute, flag));
			}
		}
	}

	/// <summary>
	/// <c>Flags(clone) = clone_flag_bitmask("FLAG", Flags(thing))</c> (create.c:638). WIZARD and ROYALTY
	/// are roles, not stored flags, so they are not among these; <see cref="CopyPrivilegesAsync"/> carries
	/// them only when preserving (<c>:640-644</c>).
	/// </summary>
	/// <remarks>
	/// Synchronised to the source, not unioned with it. The clone is created through the same path as
	/// any other object and therefore arrives carrying the configured creation defaults, so copying only
	/// what the source has would leave a NO_COMMAND that the source had deliberately cleared — and the
	/// $-commands just copied onto the clone would not run. The attribute-flag sync works the same way,
	/// for the same reason.
	/// </remarks>
	private static async ValueTask CopyFlagsAsync(
		IFlagAndPowerService flagAndPowerService,
		AnySharpObject executor,
		AnySharpObject target,
		AnySharpObject clonedObj)
	{
		var copyable = await target.Object().Flags.Value
			.Select(flag => flag.Name)
			.ToHashSetAsync(StringComparer.OrdinalIgnoreCase);

		// Materialized: the clone's flags are unset while this list is walked.
		var clonedObjectFlags = await clonedObj.Object().Flags.Value.ToArrayAsync();
		foreach (var flag in clonedObjectFlags.Where(flag => !copyable.Contains(flag.Name)))
		{
			await flagAndPowerService.SetOrUnsetFlag(executor, clonedObj, $"!{flag.Name}", false);
		}

		foreach (var flagName in copyable)
		{
			await flagAndPowerService.SetOrUnsetFlag(executor, clonedObj, flagName, false);
		}
	}

	/// <summary>
	/// The half of <c>clone_object</c> that <c>/PRESERVE</c> exists for (create.c:643-652): without it
	/// the clone's powers and warnings are zapped, which is what a freshly created object already has;
	/// with it they come across and the cloner is warned that they did. Only a wizard reaches this — the
	/// gate is in <see cref="CloneAsync"/> — so the copy goes through the ordinary setter rather than
	/// around it.
	/// </summary>
	private static async ValueTask CopyPrivilegesAsync(
		IMediator mediator,
		IFlagAndPowerService flagAndPowerService,
		INotifyService notifyService,
		AnySharpObject executor,
		AnySharpObject target,
		AnySharpObject clonedObj,
		bool preserve)
	{
		if (!preserve)
		{
			return;
		}

		// The roles and overrides: WIZARD, ROYALTY and the built-in powers.
		await mediator.Send(new CopyObjectGrantsCommand(target, clonedObj));

		// Powers added with @power/add, which are still stored on the object.
		await foreach (var power in target.Object().Powers.Value)
		{
			await flagAndPowerService.SetPower(executor, clonedObj, power.Name, false);
		}

		if (target.Object().Warnings != WarningType.None)
		{
			await mediator.Send(new SetObjectWarningsCommand(clonedObj, target.Object().Warnings));
		}

		// create.c:652-656 — the notice fires on what the clone ended up with, not on what was asked for.
		var clonedGrants = await clonedObj.Object().Grants.WithCancellation(ExecutionBudget.CurrentToken);
		if (clonedGrants.Roles.Any(held => held.Source == RoleSource.Object)
			|| clonedGrants.Context.ObjectOverrides.Count > 0
			|| clonedObj.Object().Warnings != WarningType.None
			|| await clonedObj.Object().Powers.Value.AnyAsync())
		{
			await notifyService.NotifyLocalizedNotice(executor,
				nameof(ErrorMessages.Notifications.ClonePreserveCarriedPrivileges), executor, "CLONE", NoticeKind.Warn);
		}
	}

	/// <summary>An argument that was supplied and is not blank, or nothing.</summary>
	public static string? Given(MString? argument)
		=> argument?.ToPlainText() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

	/// <summary>The argument at <paramref name="index"/>, if one was supplied and is not blank.</summary>
	public static MString? Argument(IReadOnlyDictionary<string, CallState> args, string index)
		=> args.TryGetValue(index, out var argument) && Given(argument.Message) is not null
			? argument.Message
			: null;

	/// <summary>
	/// The permission-and-parse half of PennMUSH's <c>make_first_free_wrapper</c>
	/// (<c>src/destroy.c:930-943</c>), in its own order: the power first, then whether the id could
	/// name a slot at all. Both refuse outright — Penn returns NOTHING from the command and never falls
	/// back to the next free dbref, and neither does this. Whether the id is genuinely free is the
	/// provider's to answer, inside the same transaction as the write that takes it.
	/// </summary>
	public static async ValueTask<Result<DBRef>> RequestedDbrefAsync(
		INotifyService notifyService,
		AnySharpObject executor,
		string requested)
	{
		if (!await executor.IsWizard() && !await executor.Object().HasPower("Pick_DBRefs"))
		{
			var refusal = PermissionRefusal.Needs(PortalPermission.GameWizard, PortalPermission.GamePower("Pick_DBRefs"));
			await notifyService.PermissionDenied(executor, refusal);
			return new Error<string>(refusal.ReturnText);
		}

		if (ParseDbref(requested) is not { } wanted)
		{
			await notifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.CreateDbrefUnavailable), executor);
			return new Error<string>(ErrorMessages.Returns.InvalidDbref);
		}

		return wanted;
	}

	/// <summary>
	/// Every requested dbref a command names, settled before any object is built. <c>do_dig</c>
	/// (<c>create.c:480-490</c>) pushes <c>argv[5]</c>, <c>argv[4]</c> and <c>argv[3]</c> onto the free
	/// list before <c>new_object()</c>, and a push that cannot be honoured returns NOTHING with nothing
	/// dug; <c>do_open</c> (<c>:219-226</c>) does the same for its two. A slot not asked for comes back
	/// null.
	/// </summary>
	/// <summary>
	/// Serialises builds that name their own dbrefs, so the availability check below is worth
	/// something. Only these builds can take a hole at all — <c>AllocateDbref</c> hands out the next
	/// id from the counter and <c>AllocateDbrefAt</c> takes an id below it, so a build that names
	/// nothing can never contend for one. Process-wide rather than per owner, because two different
	/// owners can name the same slot; the engine is single-process by design
	/// (<c>docs/design/engine-data-trunk.md</c>), and naming a dbref is a wizard's rare act.
	/// <para>Always taken outside <see cref="QuotaGates"/>, never the other way round.</para>
	/// </summary>
	private static readonly SemaphoreSlim RequestedDbrefGate = new(1, 1);

	/// <summary>
	/// <see cref="RequestedDbrefsAsync"/> held across the whole of <paramref name="build"/>, which is
	/// what makes the availability check binding rather than advisory for a multi-object build: no
	/// other build that names a dbref can take one of these slots between the check and the last
	/// write, so <c>@dig name=to,from,#a,#b,#c</c> either gets all three or builds nothing.
	/// </summary>
	/// <remarks>
	/// <paramref name="build"/> <b>allocates, and does nothing else</b>. No <c>OBJECT`CREATE</c>, no
	/// plugin hook, no <c>real_did_it</c> — those lead to code the game's own softcode supplies, and a
	/// plugin hook or a did-it message runs in place. Code that then built at a requested dbref would
	/// re-enter this gate on the same call stack, and <see cref="SemaphoreSlim"/> is not reentrant: a
	/// deadlock, not a slow path. Everything after the object exists belongs to the caller, outside.
	/// <para>The contract this gate owes is only what check-then-allocate needs. PennMUSH has no lock
	/// here at all, being single-threaded.</para>
	/// </remarks>
	public static async ValueTask<Result<DBRef>> WithRequestedDbrefsAsync(
		IMediator mediator,
		INotifyService notifyService,
		AnySharpObject executor,
		MString?[] requested,
		Func<DBRef?[], ValueTask<Result<DBRef>>> build)
	{
		// A build that names nothing cannot take a hole, so it neither needs the gate nor should
		// queue behind one: serialising every @create in the game on a wizard's rare @dig would be a
		// bad trade for a guarantee it does not use.
		if (Array.TrueForAll(requested, argument => Given(argument) is null))
		{
			return await build(new DBRef?[requested.Length]);
		}

		await RequestedDbrefGate.WaitAsync();
		try
		{
			return await RequestedDbrefsAsync(mediator, notifyService, executor, requested) switch
			{
				DBRef?[] at => await build(at),
				Error<string> refused => refused
			};
		}
		finally
		{
			RequestedDbrefGate.Release();
		}
	}

	public static async ValueTask<Result<DBRef?[]>> RequestedDbrefsAsync(
		IMediator mediator,
		INotifyService notifyService,
		AnySharpObject executor,
		params MString?[] requested)
	{
		var wanted = new DBRef?[requested.Length];

		for (var i = 0; i < requested.Length; i++)
		{
			if (Given(requested[i]) is not { } text)
			{
				continue;
			}

			switch (await RequestedDbrefAsync(notifyService, executor, text))
			{
				case DBRef at:
					wanted[i] = at;
					break;
				case Error<string> refused:
					return refused;
			}
		}

		// make_first_free_wrapper asks IsGarbage and pushes the slot onto the free list before
		// new_object() runs (destroy.c:939-947), so every id a multi-object build names is settled
		// before the first object exists. Without this the room would be dug and the exit then refused.
		// Advisory: the authority is still the check inside the write that takes the id.
		for (var i = 0; i < wanted.Length; i++)
		{
			if (wanted[i] is not { } at)
			{
				continue;
			}

			// Penn's free list silently tolerates the same slot pushed twice and hands the second
			// object whatever came next instead. Building somewhere other than where you asked is the
			// whole thing a requested dbref exists to prevent, so a repeat is refused here.
			var repeated = Array.FindIndex(wanted, other => other is { } o && o.Number == at.Number) != i;

			if (repeated || !await mediator.Send(new DbrefAvailableQuery(at)))
			{
				// A destroyed object on the recover list holds its number until it is recovered or purged.
				if (!repeated && await mediator.Send(new GetRecoverEntryQuery(at.Number)) is RecoverEntry held)
				{
					await notifyService.Notify(executor,
						$"#{at.Number} is held by {held.Name}, destroyed and on the recover list. @recover/detail #{at.Number} shows it; @purge #{at.Number} frees the number.");
				}
				else
				{
					await notifyService.NotifyLocalized(executor,
						nameof(ErrorMessages.Notifications.CreateDbrefUnavailable), executor);
				}

				return new Error<string>(ErrorMessages.Returns.InvalidDbref);
			}
		}

		return wanted;
	}

	/// <summary>
	/// PennMUSH <c>parse_dbref</c> (<c>src/parse.c:120-138</c>) — strictly <c>#nnn</c>, because
	/// anything looser would swallow a possessive. The <c>GoodObject</c> half of its check is the
	/// provider's to answer, and <c>CreateThingAtCommand</c> answers it.
	/// </summary>
	private static DBRef? ParseDbref(string requested)
	{
		var trimmed = requested.Trim();
		return trimmed.Length > 1 && trimmed[0] == '#' && int.TryParse(trimmed[1..], out var number) && number >= 0
			? new DBRef(number)
			: null;
	}

	/// <summary>
	/// PennMUSH <c>do_create</c> (<c>src/create.c:589-597</c>) derives the new object's home from the
	/// creator and never from a configured constant:
	/// <code>
	/// if ((loc = Location(player)) != NOTHING &amp;&amp; (controls(player, loc) || Abode(loc)))
	///   Home(thing) = loc;
	/// else
	///   Home(thing) = Home(player);
	/// </code>
	/// <c>Database.DefaultHome</c> survives only as the last resort, for a creator whose own home is
	/// unset — a room without a drop-to, or an exit that has never been linked. Penn cannot reach that
	/// branch, because every one of its objects always carries a <c>home</c>.
	/// </summary>
	private static async ValueTask<AnyOptionalSharpContainer> HomeForNewObjectAsync(
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> configuration,
		IPermissionService permissionService,
		AnySharpObject executor)
	{
		var where = await executor.Where();
		if (await permissionService.Controls(executor, where.WithExitOption()) || await where.Object().HasFlag("ABODE"))
		{
			return new AnyOptionalSharpContainer(where);
		}

		if (await CreatorHomeAsync(executor) is AnySharpContainer own)
		{
			return new AnyOptionalSharpContainer(own);
		}

		var configured = new DBRef((int)configuration.CurrentValue.Database.DefaultHome);
		return await mediator.Send(new GetObjectNodeQuery(configured)) is AnySharpObject { AsOptionalContainer: AnySharpContainer fallback }
			? new AnyOptionalSharpContainer(fallback)
			: new AnyOptionalSharpContainer(new None());
	}

	/// <summary>
	/// PennMUSH's <c>home</c> field is one slot read differently per type, and <c>Home(player)</c> at
	/// create.c:595 reads whichever applies to the creator: a player's or thing's home, an exit's
	/// destination (<c>src/db.h</c> aliases <c>Destination</c> to it), or a room's drop-to.
	/// </summary>
	private static async ValueTask<AnyOptionalSharpContainer> CreatorHomeAsync(AnySharpObject executor) => executor switch
	{
		SharpPlayer player => new AnyOptionalSharpContainer(
			await player.Home.WithCancellation(CancellationToken.None)),
		SharpThing thing => new AnyOptionalSharpContainer(
			await thing.Home.WithCancellation(CancellationToken.None)),
		SharpExit exit => await exit.Home.WithCancellation(CancellationToken.None),
		SharpRoom room => await room.Location.WithCancellation(CancellationToken.None)
	};
}

/// <summary>
/// How <see cref="BuildingHelpers.CloneAsync"/> places and fills a clone: <paramref name="Inventory"/> puts a cloned
/// thing in the cloner's inventory, and <paramref name="FromParent"/> makes the original the clone's parent instead of
/// copying its attributes.
/// </summary>
public readonly record struct CloneOptions(bool Inventory = false, bool FromParent = false);
