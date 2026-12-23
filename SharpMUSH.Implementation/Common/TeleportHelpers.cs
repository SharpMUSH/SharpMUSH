using SharpMUSH.Library.Authorization;
using SharpMUSH.Configuration;
using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// Why an exit could not say where it leads.
/// </summary>
public enum ExitDestinationFailure
{
	/// <summary>No destination at all — never linked, or <c>@unlink</c>ed.</summary>
	Unlinked,

	/// <summary>A variable exit failed to resolve one, and has already told the executor why.</summary>
	AlreadyReported
}

/// <summary>
/// Where an exit leads for one mover, or why it leads nowhere.
/// </summary>
public union ExitDestination(AnySharpContainer, ExitDestinationFailure);

/// <summary>
/// The three teleport modes. <c>@teleport</c> names them with switches, <c>tel()</c> with its third
/// and fourth arguments (<c>TEL_SILENT</c> and <c>TEL_INSIDE</c>, <c>src/fundb.c:2320-2323</c>);
/// <c>TEL_LIST</c> has no function spelling, because <c>fun_tel</c> moves one object. <paramref name="Quiet"/> is
/// TinyMUX's <c>@teleport/quiet</c>: the teleport triads are left out as with <paramref name="Silent"/>, and so are
/// the messages of leaving and entering, while the MOVE triad still runs.
/// </summary>
public readonly record struct TeleportOptions(bool List, bool Inside, bool Silent, bool Quiet = false);

/// <summary>
/// The services <see cref="TeleportHelpers"/> works through. Bundled rather than passed one at a
/// time because <c>do_teleport</c> reaches most of the engine: it locates, notifies, evaluates
/// locks, runs attribute triads and moves.
/// </summary>
public sealed record TeleportServices(
	IMediator Mediator,
	INotifyService NotifyService,
	ILocateService LocateService,
	IAttributeService AttributeService,
	IPermissionService PermissionService,
	ILockService LockService,
	IMoveService MoveService,
	IDidItService DidItService,
	ICommunicationService CommunicationService,
	IOptionsWrapper<SharpMUSHOptions> Configuration);

/// <summary>
/// The teleport <c>@teleport</c> and <c>tel()</c> share, and the exit-destination resolution
/// <c>GOTO</c> shares with both.
/// </summary>
/// <remarks>
/// PennMUSH's <c>fun_tel</c> (<c>src/fundb.c:2309-2327</c>) is four lines: the side-effect gate, the
/// <c>@tel</c> command restriction, the two flags, then <c>do_teleport</c> — the same routine
/// <c>@teleport</c> calls. Written out a second time, <c>tel()</c> reached none of the policy:
/// destination authorization, the TELEPORT lock against the victim, NO_TEL / Leave / Z_TEL on the
/// absolute source room, HEAVY / FIXED / Tel_Anything, exit relocation, the
/// OXTPORT/TPORT/OTPORT/ATPORT triads or TEL_INSIDE.
/// <para><see cref="TeleportAsync"/> is <c>do_teleport</c> (<c>src/wiz.c:359-387</c>): it resolves the
/// destination once and loops. <see cref="TeleportOneAsync"/> is <c>do_teleport_one</c>
/// (<c>src/wiz.c:402</c>).</para>
/// </remarks>
public static class TeleportHelpers
{
	/// <summary>
	/// The attribute SharpMUSH records an exit's HOME/AMBIGUOUS linkage in, and the two values it
	/// takes. <c>@link</c>, <c>link()</c> and <c>loc()</c> write and read the same three.
	/// </summary>
	public const string AttrLinkType = LinkTypes.Attribute;

	/// <inheritdoc cref="AttrLinkType"/>
	public const string LinkTypeVariable = LinkTypes.Variable;

	/// <inheritdoc cref="AttrLinkType"/>
	public const string LinkTypeHome = LinkTypes.Home;

	/// <summary>
	/// PennMUSH <c>do_teleport</c> (<c>src/wiz.c:359</c>). The destination is resolved once for the
	/// whole list; where it is an exit, only the resolution that cannot depend on the mover happens
	/// here, because a home-linked exit leads somewhere different for each of them.
	/// </summary>
	/// <returns>The destination that was named, or <see cref="NotFound"/> when it named nothing.</returns>
	public static async ValueTask<Found<AnySharpObject>> TeleportAsync(
		IMUSHCodeParser parser,
		TeleportServices services,
		AnySharpObject executor,
		string toTeleport,
		string destinationName,
		TeleportOptions options)
	{
		IEnumerable<DbRefOrName> toTeleportList;
		if (options.List)
		{
			toTeleportList = ArgHelpers.NameList(toTeleport);
		}
		else
		{
			var isDbRef = DBRef.TryParse(toTeleport, out var objToTeleport);
			toTeleportList = [isDbRef ? objToTeleport!.Value : toTeleport];
		}

		var destination = await services.LocateService.LocateAndNotifyIfInvalid(parser,
			executor,
			executor,
			destinationName,
			LocateFlags.All);

		// The lookup has already said why it found nothing; one line is enough (do_teleport says "No match.").
		if (destination is not AnySharpObject validDestination)
		{
			return new NotFound();
		}

		// Teleporting to an exit means going where it leads. That is resolved per target inside the loop,
		// because a home-linked exit leads somewhere different for each mover.
		var destinationExit = validDestination is SharpExit exitDestination ? exitDestination : null;
		var fixedDestination = validDestination.AsOptionalContainer is AnySharpContainer container ? container : null;

		foreach (var obj in toTeleportList.Select(x => x switch
		{
			DBRef dbref => dbref.ToString(),
			string str => str
		}))
		{
			await TeleportOneAsync(parser, services, executor, obj, destinationName, destinationExit,
				fixedDestination, options);
		}

		return validDestination;
	}

	/// <summary>
	/// PennMUSH <c>do_teleport_one</c> (<c>src/wiz.c:402</c>): everything that happens to one victim.
	/// </summary>
	private static async ValueTask TeleportOneAsync(
		IMUSHCodeParser parser,
		TeleportServices services,
		AnySharpObject executor,
		string objectName,
		string destinationName,
		SharpExit? destinationExit,
		AnySharpContainer? fixedDestination,
		TeleportOptions options)
	{
		var locateTarget = await services.LocateService.LocateAndNotifyIfInvalid(parser, executor, executor,
			objectName, LocateFlags.All);
		if (locateTarget is not AnySharpObject target || target.AsOptionalContent is not AnySharpContent targetContent)
		{
			// Rooms cannot be teleported (PennMUSH src/wiz.c).
			if (locateTarget.IsRoom)
			{
				await services.NotifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.CantTeleportRooms), executor);
			}
			else
			{
				await services.NotifyService.Notify(executor, ErrorMessages.Returns.NotVisible, executor);
			}

			return;
		}

		AnySharpContainer destinationContainer;

		if (destinationExit is null)
		{
			destinationContainer = fixedDestination!;
		}
		else
		{
			var resolvedExit = await ResolveExitDestination(
				parser, services, executor, target, destinationExit, destinationName);

			if (resolvedExit is not AnySharpContainer resolvedContainer)
			{
				if (resolvedExit is ExitDestinationFailure.Unlinked)
				{
					await services.NotifyService.NotifyLocalized(executor,
						nameof(ErrorMessages.Notifications.ExitGoesNowhere), executor);
				}

				return;
			}

			destinationContainer = resolvedContainer;
		}

		// recursive_member(destination, victim, 0) || victim == destination (wiz.c:440). This is a
		// refusal, so it has to be decided before anything announces the departure — safe_tel
		// declining the move afterwards would leave the room told about a move that never happened.
		if (targetContent.Object().DBRef.Equals(destinationContainer.Object().DBRef)
				|| await services.MoveService.WouldCreateLoop(targetContent, destinationContainer))
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.BadDestination), executor);
			return;
		}

		// Two privilege sets run through the rest of this, and they are not the same one.
		// Tel_Anywhere (hdrs/mushdb.h:17) waives the restrictions on WHERE something may go;
		// Tel_Anything (hdrs/mushdb.h:19) waives the restrictions on WHAT may be moved. Each is
		// Hasprivs — Wizard or Royalty — or the matching power (SharpMUSH.Database/Seed/PowerSeed.cs:50-51).
		// A power held with a reach counts against the destination's owner for Tport_Anywhere and the victim's
		// owner for Tport_Anything, as RhostMUSH ranks TEL_ANYWHERE and TEL_ANYTHING. Hasprivs needs neither power.
		var hasPrivs = await executor.IsWizard() || await executor.IsRoyalty();
		var telAnywhere = hasPrivs || await executor.HasPowerOver("Tport_Anywhere", destinationContainer.WithExitOption());
		var telAnything = hasPrivs || await executor.HasPowerOver("Tport_Anything", target);

		// player.teleport: a teleport that only control or JUMP_OK allows. The powers and Hasprivs do not need it.
		if (!telAnywhere && !telAnything && !await executor.CanOver(PortalPermission.PlayerTeleport, target))
		{
			await services.NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerTeleport));
			return;
		}

		// wiz.c:442: without Tel_Anywhere, another player is not a destination at all — the
		// /INSIDE question below only arises for someone who could have gone there.
		if (!telAnywhere && target.IsPlayer && destinationContainer.IsPlayer)
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.BadDestination), executor);
			return;
		}

		// wiz.c:450-479: an exit is not carried to the destination. Its SOURCE is rewritten, so it
		// now leads out of the destination room instead, keeping where it leads. Penn returns here
		// and never reaches safe_tel, which is why safe_tel has nothing to say about exits.
		if (target.IsExit)
		{
			await TeleportExitAsync(services, executor, target, targetContent, destinationContainer, telAnything);
			return;
		}

		// wiz.c:487: a Tel_Anywhere teleporter sending a player TO a player lands them beside that
		// player rather than inside them. /INSIDE is what asks for the containment instead.
		// Penn's branch (wiz.c:487-497) does its own OXTPORT/safe_tel/TPORT and returns before
		// wiz.c:585, so it never prints "Teleported."; this shares the path below and skips only that.
		var besidePlayer = telAnywhere && target.IsPlayer && destinationContainer.IsPlayer && !options.Inside;

		if (besidePlayer)
		{
			destinationContainer = await destinationContainer.Location();
		}

		// wiz.c:519-566. Every restriction here reads the victim's ABSOLUTE room — the room at the
		// end of the containment walk, not the immediate container — so nesting inside a vehicle is
		// no way around the room's policy. Penn checks the VICTIM's room rather than the
		// teleporter's, which is what stops someone in a NO_TEL room having one of their objects
		// @tel them out; the exemption, though, is the command-giving player's, and it is waived
		// for a teleporter who controls that room or holds Tel_Anywhere. Penn's player-to-player
		// branch returned before any of it (wiz.c:497), so that branch skips it here too.
		if (!besidePlayer
				&& !await SourceRoomAllowsAsync(parser, services, executor, target, destinationContainer, telAnywhere))
		{
			return;
		}

		// PennMUSH do_teleport_one (wiz.c:568-579). /SILENT suppresses the OXTPORT and TPORT
		// triads and, through safe_tel's nomovemsgs, the MOVE triad. It does not reach ENTER or
		// LEAVE, and it does not reach the automatic look enter_room ends with.
		var currentLocation = await targetContent.Location();
		var changesRoom = !currentLocation.Object().DBRef.Equals(destinationContainer.Object().DBRef);

		// wiz.c:570-574. One conjunction authorises the whole move: authority over the victim where
		// it stands, authority over where it is going, and the FIXED rule. Any of the three failing
		// is the same refusal, and it is the destination's ENTER lock failure triad (wiz.c:590) —
		// not a bare notification — shown to the room the teleporter is standing in.
		var refusal = !await TportControlOk(services, executor, target, currentLocation, telAnything)
			? ControlRefusal(executor, target)
			: !await TportDestOk(services, executor, target, destinationContainer, telAnywhere)
				? new PermissionRefusal(nameof(ErrorMessages.Notifications.PermissionDeniedTeleportDestination),
					ErrorMessages.Notifications.PermissionDeniedTeleportDestination, destinationContainer.Object().Name, target.Object().Name)
				: !await FixedAllows(executor, target, destinationContainer, telAnywhere, telAnything)
					? new PermissionRefusal(nameof(ErrorMessages.Notifications.PermissionDeniedTeleportFixed),
						ErrorMessages.Notifications.PermissionDeniedTeleportFixed)
					: null;
		if (refusal is not null)
		{
			await services.DidItService.FailLock(parser, executor, destinationContainer.WithExitOption(),
				LockType.Enter,
				MarkupText.Plain(refusal.Text),
				await executor.Where());
			return;
		}

		if (!options.Silent && !options.Quiet && changesRoom)
		{
			await services.DidItService.DidIt(parser, new DidItRequest(
				Place: MonikerPlace.Movement, Player: target, Thing: target, OWhat: "OXTPORT",
				Loc: currentLocation, Env0: executor.Object().DBRef.ToString()));
		}

		var moveResult = await services.MoveService.SafeTel(
			parser, targetContent, destinationContainer, options.Silent, executor.Object().DBRef, "teleport",
			options.Quiet ? MoveHush.Enter | MoveHush.Leave : MoveHush.None);

		if (moveResult is Error<string> error)
		{
			await services.NotifyService.Notify(executor, error.Value, executor);
			return;
		}

		if (!options.Silent && !options.Quiet && changesRoom)
		{
			await services.DidItService.DidIt(parser, new DidItRequest(
				Place: MonikerPlace.Movement, Player: target, Thing: target,
				What: "TPORT", OWhat: "OTPORT", AWhat: "ATPORT",
				Loc: destinationContainer,
				Env0: executor.Object().DBRef.ToString(), Env1: currentLocation.Object().DBRef.ToString()));
		}

		// wiz.c:585-588: the teleporter is told the move happened, unless they were the one moved,
		// unless the victim is their own puppet (which reports for itself), and unless AreQuiet.
		// The beside-a-player branch returned before reaching it (wiz.c:497).
		if (!besidePlayer
				&& !target.Object().DBRef.Equals(executor.Object().DBRef)
				&& !await IsOwnPuppet(target, executor)
				&& !await target.Object().AreQuietAsync(executor))
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.Teleported), executor);
		}
	}

	/// <summary>
	/// PennMUSH <c>wiz.c:450-479</c>: an exit's SOURCE is rewritten, and where it leads is untouched.
	/// </summary>
	private static async ValueTask TeleportExitAsync(
		TeleportServices services,
		AnySharpObject executor,
		AnySharpObject target,
		AnySharpContent targetContent,
		AnySharpContainer destinationContainer,
		bool telAnything)
	{
		if (!destinationContainer.IsRoom)
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.ExitsOnlyTeleportToRooms), executor);
			return;
		}

		if (await destinationContainer.WithExitOption().HasFlag("GOING"))
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.ExitDestinationCrumbling), executor);
			return;
		}

		var oldSource = await targetContent.Location();

		// wiz.c:468: the room the exit sits in decides the eviction, and the new room has to be
		// one the teleporter could have opened an exit in to begin with.
		if (!await TportControlOk(services, executor, target, oldSource, telAnything))
		{
			await services.NotifyService.PermissionDenied(executor, ControlRefusal(executor, target));
			return;
		}

		if (await BuildingHelpers.OpenFromAsync(services.PermissionService, services.LockService,
				executor, destinationContainer) is PermissionRefusal openRefusal)
		{
			await services.NotifyService.PermissionDenied(executor, openRefusal);
			return;
		}

		await services.Mediator.Send(new MoveObjectCommand(
			targetContent, destinationContainer, oldSource.Object().DBRef,
			executor.Object().DBRef, IsSilent: true, Cause: "teleport"));

		// wiz.c:478: the exit branch has no victim==player case to exclude, so AreQuiet is the
		// whole of it.
		if (!await target.Object().AreQuietAsync(executor))
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.Teleported), executor);
		}
	}

	/// <summary>
	/// PennMUSH <c>do_move(mover, "home")</c> (<c>move.c:399-419</c>): the HOME command, and where
	/// <c>@teleport</c> sends a victim it cannot place. Returns the home the mover was sent to, or
	/// null once the mover has been told why not.
	/// </summary>
	public static async ValueTask<DBRef?> SendHomeAsync(
		IMUSHCodeParser parser,
		TeleportServices services,
		AnySharpObject mover)
	{
		// move.c:402-404: !Mobile, no home, a home the mover is carrying, and being its own home are
		// one refusal — "Bad destination.".
		if (mover.AsOptionalContent is not AnySharpContent { IsExit: false } mobile
				|| await mobile.Home() is not AnySharpContainer homeLocation
				|| homeLocation.Object().DBRef.Number < 0
				|| homeLocation.Object().DBRef.Equals(mover.Object().DBRef)
				|| await services.MoveService.WouldCreateLoop(mobile, homeLocation))
		{
			await services.NotifyService.NotifyLocalized(mover,
				nameof(ErrorMessages.Notifications.BadDestination), mover);
			return null;
		}

		var currentLocation = await mover.Where();

		// move.c:407-412: neither the mover nor the room it stands in may be Dark for the room to be
		// told.
		if (!await mover.IsDark() && !await currentLocation.WithExitOption().IsDark())
		{
			await services.CommunicationService.SendToRoomAsync(
				mover,
				currentLocation,
				_ => MarkupText.Plain(string.Format(ErrorMessages.Notifications.GoesHomeFormat, mover.Object().Name)),
				INotifyService.NotificationType.Emit,
				excludeObjects: [mover],
				interact: IPermissionService.InteractType.See);
		}

		// PennMUSH sends all three (move.c:415-417); that is not a transcription slip.
		for (var i = 0; i < 3; i++)
		{
			await services.NotifyService.NotifyLocalized(mover,
				nameof(ErrorMessages.Notifications.NoPlaceLikeHome), mover);
		}

		// move.c:418. safe_tel steals the possessions the mover does not control, and the automatic
		// look it reaches through enter_room is the only one the command needs.
		var moveResult = await services.MoveService.SafeTel(parser, mobile, homeLocation,
			noMoveMsgs: false, mover.Object().DBRef, "home");

		if (moveResult is Error<string> error)
		{
			await services.NotifyService.Notify(mover, error.Value, mover);
			return null;
		}

		return homeLocation.Object().DBRef;
	}

	/// <summary>
	/// PennMUSH <c>wiz.c:519-566</c>: NO_TEL, the LEAVE lock and Z_TEL, each read off the victim's
	/// absolute room. Returns <see langword="false"/> once the victim has been refused and told why.
	/// </summary>
	/// <remarks>
	/// A victim nested past <c>Limit.MaxDepth</c> has no absolute room to read the checks off, and
	/// is not let through for it: <c>wiz.c:529</c> tells them they are in too many containers and
	/// sends them home instead, before any exemption — a wizard's teleport goes the same way.
	/// </remarks>
	private static async ValueTask<bool> SourceRoomAllowsAsync(
		IMUSHCodeParser parser,
		TeleportServices services,
		AnySharpObject executor,
		AnySharpObject target,
		AnySharpContainer destinationContainer,
		bool telAnywhere)
	{
		var walk = await services.MoveService.AbsoluteRoom(target);

		if (walk.TooManyContainers)
		{
			await services.NotifyService.NotifyLocalized(target,
				nameof(ErrorMessages.Notifications.TooManyContainers), target);

			// wiz.c:531: a home that is the container they are stuck in would leave them stuck.
			if (target.AsOptionalContent is AnySharpContent targetContent
					&& await targetContent.Home() is AnySharpContainer home
					&& home.Object().DBRef.Equals((await targetContent.Location()).Object().DBRef)
					&& await services.Mediator.Send(new GetObjectNodeQuery(
						new DBRef((int)services.Configuration.CurrentValue.Database.PlayerStart)))
						is AnySharpObject { AsOptionalContainer: AnySharpContainer playerStart })
			{
				await services.Mediator.Send(new SetObjectHomeCommand(targetContent, playerStart));
			}

			await SendHomeAsync(parser, services, target);
			return false;
		}

		// DEVIATION: Penn sends a victim in the void home too (wiz.c:521). A SharpMUSH object always
		// has a location, so the void is a chain that loops without reaching a room, and has nothing
		// to read the checks off.
		if (walk.Room is not { } absoluteRoom)
		{
			return true;
		}

		var absoluteRoomObject = absoluteRoom.WithExitOption();
		switch (await SourceRefusalAsync(services, executor, absoluteRoomObject, destinationContainer, telAnywhere))
		{
			case SourceRefusal.NoTeleport:
				await services.NotifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.TeleportsNotAllowed), executor);
				return false;
			case SourceRefusal.LeaveLock:
				await services.DidItService.FailLock(parser, executor, absoluteRoomObject, LockType.Leave,
					MarkupText.Plain(ErrorMessages.Notifications.TeleportsNotAllowed));
				return false;
			case SourceRefusal.Zone:
				await services.NotifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.NoZoneTeleport), executor);
				return false;
			default:
				return true;
		}
	}

	/// <summary>Why the room something stands in does not let it be teleported out.</summary>
	private enum SourceRefusal { None, NoTeleport, LeaveLock, Zone }

	/// <summary>
	/// Whether <paramref name="absoluteRoomObject"/>, the room at the end of the containment walk, lets
	/// <paramref name="executor"/> teleport something out of it to <paramref name="destinationContainer"/>. Tells nobody.
	/// </summary>
	private static async ValueTask<SourceRefusal> SourceRefusalAsync(TeleportServices services, AnySharpObject executor,
		AnySharpObject absoluteRoomObject, AnySharpContainer destinationContainer, bool telAnywhere)
	{
		var sourceExempt = telAnywhere || await services.PermissionService.Controls(executor, absoluteRoomObject);

		if (sourceExempt)
		{
			return SourceRefusal.None;
		}

		// wiz.c:543.
		if (await absoluteRoomObject.HasFlag("NO_TEL"))
		{
			return SourceRefusal.NoTeleport;
		}

		// wiz.c:549: the room's LEAVE lock, evaluated against the teleporter.
		if (!await services.PermissionService.PassesLock(executor, absoluteRoomObject, LockType.Leave))
		{
			return SourceRefusal.LeaveLock;
		}

		// wiz.c:561: Z_TEL on the room, or on the room's zone object, pins the victim inside
		// that zone. The Zone lock has no part in this — where it matters is `controls`, which
		// `sourceExempt` already went through.
		//
		// The zone test comes FIRST, and deliberately: Penn opens the condition with
		// `GoodObject(Zone(absroom))`, so a Z_TEL room carrying no zone is not restricted at
		// all, because `ZTel(absroom)` is never reached. That reads like an oversight and is
		// not one — Z_TEL confines you to a zone, and a room in none has none to confine you
		// to — and it is also what makes reading the zone object's own Z_TEL safe, which
		// would otherwise be the zone of NOTHING. Penn never compares a missing source zone
		// against the destination's.
		//
		// A room in several zones confines to those of them that pin: every one when the room is Z_TEL, else each zone
		// that is. The destination has to be in one of them.
		var sourceZones = await services.Mediator.ZonesOfAsync(absoluteRoomObject);
		if (sourceZones.Count == 0)
		{
			return SourceRefusal.None;
		}

		var roomPins = await absoluteRoomObject.HasFlag("Z_TEL");
		var pinning = new List<DBRef>();
		foreach (var sourceZone in sourceZones)
		{
			if (roomPins || await sourceZone.HasFlag("Z_TEL"))
			{
				pinning.Add(sourceZone.Object().DBRef);
			}
		}

		if (pinning.Count > 0)
		{
			var destinationZones = await services.Mediator.ZonesOfAsync(destinationContainer.WithExitOption());
			if (!destinationZones.Any(zone => pinning.Contains(zone.Object().DBRef)))
			{
				return SourceRefusal.Zone;
			}
		}

		return SourceRefusal.None;
	}

	/// <summary>
	/// Whether <c>@teleport</c> would take <paramref name="traveller"/> to <paramref name="destination"/>, a room, at their
	/// own word: the rules of <see cref="TeleportOneAsync"/>, with nobody moved or told.
	/// </summary>
	public static async ValueTask<bool> MayTeleportAsync(TeleportServices services, AnySharpObject traveller, AnySharpContainer destination)
	{
		var hasPrivs = await traveller.IsWizard() || await traveller.IsRoyalty();
		var telAnywhere = hasPrivs || await traveller.HasPowerOver("Tport_Anywhere", destination.WithExitOption());
		var telAnything = hasPrivs || await traveller.HasPowerOver("Tport_Anything", traveller);

		if (!telAnywhere && !telAnything && !await traveller.CanOver(PortalPermission.PlayerTeleport, traveller)) return false;
		if (!await TportControlOk(services, traveller, traveller, await traveller.Where(), telAnything)) return false;
		if (!await TportDestOk(services, traveller, traveller, destination, telAnywhere)) return false;
		if (!await FixedAllows(traveller, traveller, destination, telAnywhere, telAnything)) return false;

		var walk = await services.MoveService.AbsoluteRoom(traveller);
		return !walk.TooManyContainers && (walk.Room is not { } from
			|| await SourceRefusalAsync(services, traveller, from.WithExitOption(), destination, telAnywhere) == SourceRefusal.None);
	}

	/// <summary>
	/// PennMUSH <c>Puppet(victim) &amp;&amp; (Owner(victim) == Owner(player))</c> (<c>src/wiz.c:585</c>):
	/// a puppet relays everything it is told to its owner, so an owner acting on their own puppet does
	/// not need a second confirmation.
	/// </summary>
	private static async ValueTask<bool> IsOwnPuppet(AnySharpObject thing, AnySharpObject player)
	{
		if (!await thing.HasFlag("PUPPET"))
		{
			return false;
		}

		var thingOwner = (await thing.Object().Owner.WithCancellation(CancellationToken.None)).Object.DBRef;
		var playerOwner = (await player.Object().Owner.WithCancellation(CancellationToken.None)).Object.DBRef;

		return thingOwner.Equals(playerOwner);
	}

	/// <summary>
	/// PennMUSH <c>tport_control_ok</c> (<c>src/wiz.c:330</c>): may <paramref name="player"/> move
	/// <paramref name="victim"/> out of <paramref name="loc"/> at all. Owning the room something is
	/// standing in is authority enough to evict it — that is how a room owner clears their own room —
	/// except for a HEAVY object belonging to someone else.
	/// </summary>
	private static async ValueTask<bool> TportControlOk(
		TeleportServices services, AnySharpObject player, AnySharpObject victim, AnySharpContainer loc,
		bool telAnything)
	{
		// wiz.c:334: nobody but God moves God.
		if (victim.IsGod() && !player.IsGod())
		{
			return false;
		}

		if (telAnything || await services.PermissionService.Controls(player, victim))
		{
			return true;
		}

		if (!await services.PermissionService.Controls(player, loc.WithExitOption()))
		{
			return false;
		}

		// wiz.c:345: "mortals can't @tel HEAVY players just on basis of location ownership".
		if (!await victim.HasFlag("HEAVY"))
		{
			return true;
		}

		var playerOwner = (await player.Object().Owner.WithCancellation(CancellationToken.None)).Object.DBRef;
		var victimOwner = (await victim.Object().Owner.WithCancellation(CancellationToken.None)).Object.DBRef;

		return playerOwner.Equals(victimOwner);
	}

	/// <summary>Why <see cref="TportControlOk"/> said no: God is God's alone to move, and anything else is control.</summary>
	private static PermissionRefusal ControlRefusal(AnySharpObject player, AnySharpObject victim)
		=> victim.IsGod() && !player.IsGod() ? PermissionRefusal.GodOnly() : PermissionRefusal.NotControlled(victim);

	/// <summary>
	/// PennMUSH <c>tport_dest_ok</c> (<c>src/wiz.c:302</c>): may <paramref name="player"/> legitimately
	/// send <paramref name="victim"/> to <paramref name="destination"/>. Controlling the destination is
	/// enough on its own; short of that only a room takes a stranger, and only one that is JUMP_OK and
	/// whose TELEPORT lock admits the victim.
	/// </summary>
	private static async ValueTask<bool> TportDestOk(
		TeleportServices services, AnySharpObject player, AnySharpObject victim, AnySharpContainer destination,
		bool telAnywhere)
	{
		if (telAnywhere)
		{
			return true;
		}

		var destinationObject = destination.WithExitOption();

		if (await services.PermissionService.Controls(player, destinationObject))
		{
			return true;
		}

		// wiz.c:313: past here, something you do not control and that is not a room is hopeless.
		if (!destination.IsRoom)
		{
			return false;
		}

		// wiz.c:320: the unlocker is the VICTIM, not the teleporter — the room says who may arrive,
		// not who may send.
		if (!await services.LockService.Evaluate(LockType.Teleport, destinationObject, victim))
		{
			return false;
		}

		return await destinationObject.HasFlag("JUMP_OK");
	}

	/// <summary>
	/// PennMUSH <c>wiz.c:572</c>. A FIXED player is pinned: nothing they own is teleported, and they
	/// teleport nothing — unless the teleporter has Tel_Anything, or is Tel_Anywhere and is moving
	/// only themselves, or the destination is the victim's own owner.
	/// </summary>
	private static async ValueTask<bool> FixedAllows(
		AnySharpObject player, AnySharpObject victim, AnySharpContainer destination,
		bool telAnywhere, bool telAnything)
	{
		if (telAnything || (telAnywhere && player.Object().DBRef.Equals(victim.Object().DBRef)))
		{
			return true;
		}

		// dbdefs.h:84: Fixed() is read on the OWNER, never on the object itself.
		AnySharpObject victimOwner = await victim.Object().Owner.WithCancellation(CancellationToken.None);

		if (destination.Object().DBRef.Equals(victimOwner.Object().DBRef))
		{
			return true;
		}

		AnySharpObject playerOwner = await player.Object().Owner.WithCancellation(CancellationToken.None);

		return !await victimOwner.HasFlag("FIXED") && !await playerOwner.HasFlag("FIXED");
	}

	/// <summary>
	/// Where an exit leads for a particular mover. <c>goto</c>, <c>@teleport</c> and <c>tel()</c> all
	/// need this and must not drift apart: a variable exit computes its destination from
	/// <c>@DESTINATION</c>, a home-linked exit sends the mover to <em>their own</em> home — which is why
	/// the mover is a separate parameter from the executor — and otherwise it is the stored destination
	/// edge.
	/// </summary>
	public static async ValueTask<ExitDestination> ResolveExitDestination(
		IMUSHCodeParser parser, TeleportServices services, AnySharpObject executor, AnySharpObject mover,
		SharpExit exitObj, string typedName)
	{
		var exitObject = new AnySharpObject(exitObj);
		var linkType = await LinkTypeOf(services, exitObject);

		if (linkType == LinkTypeVariable)
		{
			var variableDestination = await FindVariableDestination(parser, services, executor, exitObject, typedName);

			return variableDestination is null
				? ExitDestinationFailure.AlreadyReported
				: variableDestination;
		}

		if (linkType == LinkTypeHome)
		{
			// PennMUSH do_move (move.c:451): an exit linked to HOME sends the mover to their own home.
			if (mover.AsOptionalContent is not AnySharpContent moving)
			{
				return ExitDestinationFailure.Unlinked;
			}

			return await moving.Home() switch
			{
				AnySharpContainer moverHome => moverHome,
				None => ExitDestinationFailure.Unlinked
			};
		}

		return await exitObj.Home.WithCancellation(CancellationToken.None) switch
		{
			AnySharpContainer destination => destination,
			None => ExitDestinationFailure.Unlinked
		};
	}

	/// <summary>
	/// How the exit was linked. PennMUSH stores HOME and AMBIGUOUS directly in Destination(); SharpMUSH
	/// records them in a <c>_LINKTYPE</c> attribute instead, which is the convention <c>loc()</c> already
	/// reads to answer <c>#-3</c> and <c>#-2</c>. It is read without the mover's permissions, as PennMUSH reads
	/// Destination(): a mover who may not read the exit's attributes still goes where it leads.
	/// </summary>
	private static async ValueTask<string?> LinkTypeOf(TeleportServices services, AnySharpObject exitObject)
	{
		await foreach (var linkTypeAttr in services.Mediator.CreateStream(
			new GetAttributeQuery(exitObject.Object().DBRef, [AttrLinkType])))
		{
			var linkType = linkTypeAttr.Value.ToPlainText().Trim();
			return string.IsNullOrEmpty(linkType) ? null : linkType.ToLowerInvariant();
		}

		return null;
	}

	/// <summary>
	/// PennMUSH <c>find_var_dest</c> (<c>move.c:360</c>): a variable exit works out where it leads at move
	/// time by evaluating its <c>DESTINATION</c> attribute — with <c>%0</c> set to the exit name or alias
	/// the mover typed — falling back to <c>EXITTO</c>. The result is parsed as an objid, so it must name
	/// an object rather than merely matching something nearby. Both are read through <c>call_attrib</c>
	/// (<c>move.c:376-377</c>), so they inherit from the exit's parents and ancestor, and the mover need not
	/// be able to read them.
	/// <para>Returns <c>null</c> after notifying the mover when no usable destination comes back.</para>
	/// </summary>
	private static async ValueTask<AnySharpContainer?> FindVariableDestination(
		IMUSHCodeParser parser, TeleportServices services, AnySharpObject executor, AnySharpObject exitObject,
		string typedName)
	{
		var attributeArgs = new Dictionary<string, CallState> { { "0", new CallState(typedName) } };

		var resolved = await AttributeHelpers.EvaluateFormatAttribute(
			services.AttributeService, parser, executor, exitObject, "DESTINATION", attributeArgs, MarkupText.Empty);

		if (resolved.Length == 0)
		{
			resolved = await AttributeHelpers.EvaluateFormatAttribute(
				services.AttributeService, parser, executor, exitObject, "EXITTO", attributeArgs, MarkupText.Empty);
		}

		var destinationText = resolved.ToPlainText().Trim();
		var located = DBRef.TryParse(destinationText, out var destinationRef)
			? await services.Mediator.Send(new GetObjectNodeQuery(destinationRef!.Value))
			: new AnyOptionalSharpObject(new None());

		// PennMUSH only permits a variable destination the exit itself could have been linked to
		// (move.c:457), and an exit is not somewhere you can end up.
		if (located is not AnySharpObject destination || destination.AsOptionalContainer is not AnySharpContainer container
				|| !await ExitCanLinkTo(services, exitObject, destination))
		{
			await services.NotifyService.NotifyLocalized(executor,
				nameof(ErrorMessages.Notifications.VariableExitDestinationInvalidFormat), executor,
				located switch
				{
					AnySharpObject found => found.Object().DBRef.Number.ToString(),
					None => "#-1"
				});

			return null;
		}

		return container;
	}

	/// <summary>
	/// PennMUSH <c>can_link_to</c> (<c>mushdb.h:87</c>), asked of the exit rather than of the player: the
	/// exit controls the destination, is allowed to link anywhere, or the destination is LINK_OK and the
	/// exit passes its link lock.
	/// </summary>
	private static async ValueTask<bool> ExitCanLinkTo(
		TeleportServices services, AnySharpObject exitObject, AnySharpObject destination)
	{
		if (await services.PermissionService.Controls(exitObject, destination))
		{
			return true;
		}

		if (await exitObject.HasPower("Link_Anywhere"))
		{
			return true;
		}

		return await destination.HasFlag("LINK_OK")
					 && await services.LockService.Evaluate(LockType.Link, destination, exitObject);
	}
}
