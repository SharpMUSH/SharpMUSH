using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Authorization;
using System.Globalization;
using SharpMUSH.Implementation.Visitors;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	private const string AttrDrop = "DROP";

	private const string AttrODrop = "ODROP";

	private const string AttrADrop = "ADROP";

	private const string AttrSuccess = "SUCCESS";

	private const string AttrOSuccess = "OSUCCESS";

	private const string AttrASuccess = "ASUCCESS";

	private const string AttrGive = "GIVE";

	private const string AttrOGive = "OGIVE";

	private const string AttrAGive = "AGIVE";

	private const string AttrReceive = "RECEIVE";

	private const string AttrOReceive = "ORECEIVE";

	private const string AttrAReceive = "ARECEIVE";

	[SharpCommand(Name = "BUY", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 1, MaxArgs = 3, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Buy(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		// Money is out of scope, so buy answers as money() does.
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.BuyCommandNotSupported), executor);
		return CallState.Empty;
	}

	/// <summary>TinyMUX's <c>/quiet</c> on the getting, dropping, giving and moving commands.</summary>
	private static bool IsQuiet(IMUSHCodeParser parser) => parser.CurrentState.Switches.Contains("QUIET");

	/// <summary>Whether <c>/quiet</c> does what TinyMUX's does, chosen by mux_quiet.</summary>
	private bool MuxQuiet => Configuration.CurrentValue.Compatibility.MuxQuiet;

	/// <summary>
	/// Whether <c>/quiet</c> holds for a move of or through <paramref name="target"/>. TinyMUX honours it only
	/// on what the executor controls, and otherwise the command runs as if it had not been given.
	/// </summary>
	private async ValueTask<bool> QuietOver(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject target)
		=> IsQuiet(parser) && (!MuxQuiet || await PermissionService.Controls(executor, target));

	/// <summary>
	/// A triad under <c>/quiet</c>. With mux_quiet, as TinyMUX runs it: the executor still sees its message, and
	/// the o-message, its default included, and the action attribute are left out. Without it, the message and
	/// o-message are left out, defaults included, and only the action attribute runs.
	/// </summary>
	private DidItRequest Hushed(bool quiet, DidItRequest request)
		=> (quiet, MuxQuiet) switch
		{
			(false, _) => request,
			(true, true) => request with { OWhat = null, ODef = null, AWhat = null },
			(true, false) => request with { What = null, Def = null, OWhat = null, ODef = null, DefaultNotification = null }
		};

	[SharpCommand(Name = "DROP", Switches = ["QUIET"], Behavior = CB.Player | CB.Thing, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Drop(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var objectName = args["0"].Message.ToPlainText();

		var locateResult = await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, objectName, LocateFlags.All);

		if (locateResult is not AnySharpObject objectToDrop
				|| objectToDrop.AsOptionalContent is not AnySharpContent { IsExit: false } contentToDrop)
		{
			await NotifyService.Notify(executor, "You can't drop that.", executor);
			return CallState.Empty;
		}

		var executorLocation = await executor.Where();

		var objectLocation = await objectToDrop.Where();

		var isCarrying = objectLocation.Object().DBRef.Equals(executor.Object().DBRef);

		if (!isCarrying)
		{
			await NotifyService.Notify(executor, "You aren't carrying that.", executor);
			return CallState.Empty;
		}

		var currentRoom = executorLocation;

		// The drop lock fails on the object being dropped (move.c:736-738) and again on the room, when
		// the location is one (move.c:740-744); both return. The drop-in lock is the room's
		// (move.c:745-747), and its branch is the one `else if` in the chain with no `return` — the
		// object stays put, but do_drop still falls through to the DROP triad at move.c:768.
		if (!await LockService.Evaluate(LockType.Drop, objectToDrop, executor))
		{
			await DidItService.FailLock(parser, executor, objectToDrop, LockType.Drop,
				MarkupText.Plain(ErrorMessages.Notifications.CantSeemToGetRidOfThat));
			return CallState.Empty;
		}

		if (currentRoom.IsRoom && !await LockService.Evaluate(LockType.Drop, currentRoom.WithExitOption(), executor))
		{
			await DidItService.FailLock(parser, executor, currentRoom.WithExitOption(), LockType.Drop,
				MarkupText.Plain(ErrorMessages.Notifications.CantSeemToDropThingsHere));
			return CallState.Empty;
		}

		var dropInRefused = !await LockService.Evaluate(LockType.DropIn, currentRoom.WithExitOption(), executor);

		if (dropInRefused)
		{
			await DidItService.FailLock(parser, executor, currentRoom.WithExitOption(), LockType.DropIn,
				MarkupText.Plain(ErrorMessages.Notifications.CantSeemToDropThingsHere));
		}
		else
		{
			await DropTo(parser, executor, contentToDrop, currentRoom, "drop");
		}

		// did_it(player, thing, "DROP", "You drop X.", "ODROP", "drops X.", "ADROP", NOTHING)
		// (move.c:768-769). It is the tail of do_drop and runs whichever branch the object took —
		// the room, the drop-to, home, or the drop-in refusal that moves it nowhere — so it sits
		// after the drop-to handling rather than inside it, and it is the dropper's only success
		// message.
		await DidItService.DidIt(parser, Hushed(await QuietOver(parser, executor, objectToDrop), new DidItRequest(
			Player: executor, Thing: objectToDrop,
			What: AttrDrop,
			Def: MarkupText.Plain(string.Format(ErrorMessages.Notifications.YouDrop, objectToDrop.Object().Name)),
			OWhat: AttrODrop,
			ODef: string.Format(ErrorMessages.Notifications.Drops, objectToDrop.Object().Name),
			AWhat: AttrADrop,
			Loc: currentRoom)));

		return CallState.Empty;
	}

	/// <summary>
	/// Where a dropped object actually lands, and the single move that puts it there. PennMUSH
	/// <c>do_drop</c>'s three-way chain (<c>src/move.c:748-759</c>), shared with <c>EMPTY</c>, whose
	/// drop half is the same chain (<c>src/move.c:890-899</c>).
	/// </summary>
	/// <remarks>
	/// One move, straight to the destination. Landing the object in the room first and then pushing it
	/// through the drop-to would announce an arrival in a room it never stayed in, and would run the
	/// enter and leave triads for it.
	/// <para>
	/// DEVIATION on the STICKY branch, for <c>EMPTY</c> only: <c>do_empty</c> sends <c>thing</c> — the
	/// container being emptied — home rather than the item it just took out, and skips the
	/// <c>Dropped.</c> message <c>do_drop</c> sends. Both commands use <c>do_drop</c>'s shape here.
	/// </para>
	/// </remarks>
	private async ValueTask DropTo(
		IMUSHCodeParser parser,
		AnySharpObject dropper,
		AnySharpContent content,
		AnySharpContainer location,
		string cause)
	{
		var thing = content.WithRoomOption();
		AnySharpObject owner = await thing.Object().Owner.WithCancellation(CancellationToken.None);

		// move.c:748-750. Fixed(x) is a flag on the OWNER (hdrs/dbdefs.h:84), not on the object.
		if (await thing.HasFlag("STICKY") && !await owner.HasFlag("FIXED"))
		{
			await NotifyService.Notify(thing, ErrorMessages.Notifications.Dropped);

			var home = await content.Home();

			// safe_tel resolves HOME itself; MoveService takes a resolved container, so an object with
			// no home has nowhere to be sent and stays where it is.
			if (home is AnySharpContainer homeContainer)
			{
				await MoveService.SafeTel(parser, content, homeContainer, noMoveMsgs: false,
					dropper.Object().DBRef, cause);
			}

			return;
		}

		// move.c:751-755: the room's immediate drop-to, gated on the room NOT being STICKY — a STICKY
		// room holds its contents until the last Dropper leaves, which is what MoveService.EnterRoom's
		// maybe_dropto handles.
		var destination = location;

		if (location is SharpRoom room && !await location.WithExitOption().HasFlag("STICKY"))
		{
			// A drop-to of HOME sends the object to its own home (safe_tel resolving HOME).
			var dropTo = await LinkTypes.DropToForAsync(Mediator, room, content);

			// The drop-to lock is evaluated against the room with the OBJECT as the one being tested,
			// not the dropper (move.c:754).
			if (dropTo is AnySharpContainer dropToContainer
					&& await LockService.Evaluate(LockType.DropTo, location.WithExitOption(), thing))
			{
				destination = dropToContainer;
			}
		}

		// move.c:752 and :757 — the dropped object is told who dropped it, before the move.
		await NotifyService.Notify(thing,
			string.Format(ErrorMessages.Notifications.DropsYou, dropper.Object().Name));

		await MoveService.EnterRoom(parser, content, destination, noMoveMsgs: false,
			dropper.Object().DBRef, cause);
	}

	/// <summary>
	/// PennMUSH <c>do_empty</c> (<c>src/move.c:796</c>): every item in a container passes through the
	/// emptier's hands, so each one runs the same get and drop triads <c>GET</c> and <c>DROP</c> run.
	/// </summary>
	/// <remarks>
	/// The locks are re-evaluated per item rather than once for the whole container, which is Penn's
	/// documented choice (<c>src/move.c:783-789</c>): a lock that counts what is left has to see each
	/// move. Only the items <c>first_visible</c> (<c>src/predicat.c:292</c>) shows the emptier are
	/// walked, so an item they cannot see stays where it is.
	/// </remarks>
	[SharpCommand(Name = "EMPTY", Switches = [], CommandLock = "(TYPE^PLAYER|TYPE^THING)&!FLAG^GAGGED",
		Behavior = CB.Player | CB.Thing | CB.NoGagged, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Empty(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await RefusedNonHolder(executor) is not AnySharpContainer emptier) return CallState.Empty;
		var args = parser.CurrentState.ArgumentList;
		var objectName = args["0"].Message.ToPlainText();

		// move.c:809-812: an unmatchable name is noisy_match_result's refusal, not a usage line.
		if (string.IsNullOrWhiteSpace(objectName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return CallState.Empty;
		}

		var locateResult = await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, objectName, LocateFlags.All);

		if (locateResult is not AnySharpObject objectToEmpty)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return CallState.Empty;
		}

		// move.c:809: TYPE_THING | TYPE_PLAYER only.
		if (objectToEmpty.AsOptionalContainer is not AnySharpContainer { IsRoom: false } emptied)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CantEmptyThatFromHere), executor);
			return CallState.Empty;
		}

		var executorLocation = await executor.Where();
		var containerLocation = await objectToEmpty.Where();
		var containerObject = containerLocation.WithExitOption();

		var heldByEmptier = containerLocation.Object().DBRef.Equals(executor.Object().DBRef);
		var besideEmptier = containerLocation.Object().DBRef.Equals(executorLocation.Object().DBRef);

		// move.c:816-819: the container has to be in the emptier's inventory or beside them.
		if (!heldByEmptier && !besideEmptier)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CantEmptyThatFromHere), executor);
			return CallState.Empty;
		}

		var emptyingSelf = objectToEmpty.Object().DBRef.Equals(executor.Object().DBRef);

		// move.c:820 walks the contents with first_visible (predicat.c:292), which skips anything the
		// emptier cannot see: a DARK item, or any unLIGHT item in a DARK container (OPAQUE, for a
		// player), unless the emptier is See_All, is the container, or controls it or the item.
		var containerIsDark = objectToEmpty.IsPlayer ? await objectToEmpty.IsOpaque() : await objectToEmpty.IsDark();
		var contents = await emptied.Content(Mediator)
			.Where(async (item, _) =>
				await PermissionService.FirstVisible(executor, objectToEmpty, item.WithRoomOption(), containerIsDark))
			.ToListAsync();
		var count = 0;

		foreach (var item in contents)
		{
			var itemObject = item.WithRoomOption();

			// move.c:822-823: exits are not dropped.
			if (itemObject.IsExit)
			{
				continue;
			}

			// Deviation from PennMUSH: the reality layer. do_empty is two moves — into the emptier's
			// hands (move.c:874) and back out to where the container stands (move.c:881-899) — so a
			// destination the item cannot reach has to refuse the pair up front rather than leave the
			// item stranded in the emptier's inventory.
			if (!await CanMoveInReality(parser, itemObject.Object().DBRef, executor.Object().DBRef)
					|| (!heldByEmptier
							&& !await CanMoveInReality(parser, itemObject.Object().DBRef, containerLocation.Object().DBRef)))
			{
				continue;
			}

			bool emptyOk;

			if (emptyingSelf)
			{
				// move.c:825-832, "empty me": nothing is taken, because the items are already in hand,
				// so only the drop half is gated. This is the one branch that consults the drop-in lock,
				// and it consults it against the EMPTIER.
				emptyOk = await LockService.Evaluate(LockType.Drop, itemObject, executor)
									&& await LockService.Evaluate(LockType.DropIn, containerObject, executor)
									&& (!containerLocation.IsRoom
											|| await LockService.Evaluate(LockType.Drop, containerObject, executor));
			}
			else if (await PermissionService.Controls(executor, objectToEmpty)
							 || (await objectToEmpty.HasFlag("ENTER_OK")
									 && await LockService.Evaluate(LockType.Enter, objectToEmpty, executor)))
			{
				// move.c:838-843: could_doit on the ITEM, reported as a fail_lock on the CONTAINER with a
				// null default — silent unless the container carries a FAILURE attribute of its own.
				if (!await LockService.Evaluate(LockType.Basic, itemObject, executor))
				{
					await DidItService.FailLock(parser, executor, objectToEmpty, LockType.Basic);
					continue;
				}

				// move.c:846-853: taking it into your own hands is enough on its own; dropping it where
				// the container stands needs the drop locks as well.
				emptyOk = heldByEmptier
									|| (await LockService.Evaluate(LockType.Drop, itemObject, executor)
											&& (!containerLocation.IsRoom
													|| await LockService.Evaluate(LockType.Drop, containerObject, executor)));
			}
			else
			{
				emptyOk = false;
			}

			if (!emptyOk)
			{
				continue;
			}

			count++;

			var itemName = itemObject.Object().Name;

			// move.c:864-878, the get half — skipped when the emptier IS the container.
			if (!emptyingSelf)
			{
				await NotifyService.Notify(objectToEmpty,
					string.Format(ErrorMessages.Notifications.WasTakenFromYou, itemName));
				await NotifyService.Notify(itemObject,
					string.Format(ErrorMessages.Notifications.TookYou, executor.Object().Name));

				var takeMove = await MoveService.EnterRoom(parser, item, emptier,
					noMoveMsgs: false, executor.Object().DBRef, "empty");

				// A refused take leaves the item in the container, so it is not one of the objects the
				// tally at the end reports, and none of its triads describe anything that happened.
				if (takeMove is Error<string> error)
				{
					count--;
					await NotifyService.Notify(executor, error.Value, executor);
					continue;
				}

				// did_it_with(player, item, "SUCCESS", …, NOTHING, thing_loc, NOTHING, NA_INTER_HEAR)
				// (move.c:874-876). The 8th argument is `loc` and it is NOTHING, which real_did_it
				// resolves to the emptier's own room; the 9th is `env0`, and it is the CONTAINER'S
				// location rather than the container itself — where do_get puts the source container.
				await DidItService.DidIt(parser, new DidItRequest(
					Player: executor, Thing: itemObject,
					What: AttrSuccess,
					Def: MarkupText.Plain(string.Format(ErrorMessages.Notifications.YouTakeFrom,
						itemName, objectToEmpty.Object().Name)),
					OWhat: AttrOSuccess,
					ODef: string.Format(ErrorMessages.Notifications.TakesFrom,
						itemName, objectToEmpty.Object().Name),
					AWhat: AttrASuccess,
					Env0: containerLocation.Object().DBRef.ToString()));

				// move.c:877-878: the emptier's own receive triad, with the item in %0.
				await DidItService.DidIt(parser, new DidItRequest(
					Player: executor, Thing: executor,
					What: AttrReceive, OWhat: AttrOReceive, AWhat: AttrAReceive,
					Env0: itemObject.Object().DBRef.ToString()));
			}

			// move.c:881-903, the drop half — skipped when the container is already in the emptier's
			// inventory, because its items have nowhere further to go.
			if (!heldByEmptier)
			{
				await DropTo(parser, executor, item, containerLocation, "empty");

				// did_it(player, item, "DROP", …, "ADROP", NOTHING) (move.c:901-902): `loc` NOTHING is
				// the emptier's own room.
				await DidItService.DidIt(parser, new DidItRequest(
					Player: executor, Thing: itemObject,
					What: AttrDrop,
					Def: MarkupText.Plain(string.Format(ErrorMessages.Notifications.YouDrop, itemName)),
					OWhat: AttrODrop,
					ODef: string.Format(ErrorMessages.Notifications.Drops, itemName),
					AWhat: AttrADrop));
			}
		}

		// move.c:906-911: the tally, printed whatever the count — nothing moved still reports zero.
		await NotifyService.Notify(executor,
			count == 1
				? string.Format(ErrorMessages.Notifications.RemovedOneObjectFrom, objectToEmpty.Object().Name)
				: string.Format(ErrorMessages.Notifications.RemovedObjectsFrom, count, objectToEmpty.Object().Name),
			executor);

		return CallState.Empty;
	}

	/// <summary>
	/// Ordinary GET's matcher: <c>MAT_NEIGHBOR | MAT_CHECK_KEYS | MAT_NEAR | MAT_ENGLISH</c>, preferring a
	/// thing (<c>move.c:566</c>, <c>:578</c>). Long_Fingers adds <c>MAT_ABSOLUTE</c> (<c>move.c:575-576</c>).
	/// </summary>
	private const LocateFlags GetMatchFlags = LocateFlags.MatchObjectsInLookerLocation | LocateFlags.PreferLockPass
		| LocateFlags.OnlyMatchObjectsInLookerLocation | LocateFlags.EnglishStyleMatching | LocateFlags.ThingsPreference;

	/// <summary>
	/// <c>parse_match_possessor</c>'s container match, <c>MAT_NEAR_THINGS | MAT_ENGLISH</c>
	/// (<c>predicat.c:1186-1187</c>).
	/// </summary>
	private const LocateFlags GetPossessorMatchFlags = LocateFlags.MatchMeForLooker | LocateFlags.AbsoluteMatch
		| LocateFlags.MatchWildCardForPlayerName | LocateFlags.MatchObjectsInLookerLocation
		| LocateFlags.MatchObjectsInLookerInventory | LocateFlags.OnlyMatchObjectsInLookerLocation
		| LocateFlags.EnglishStyleMatching;

	/// <summary>
	/// <c>MAT_OBJ_CONTENTS</c>, searched from the container on the taker's authority:
	/// <c>match_result_relative(player, box, objname, NOTYPE, MAT_OBJ_CONTENTS)</c> (<c>move.c:595-596</c>).
	/// </summary>
	private const LocateFlags GetPossessedMatchFlags = LocateFlags.MatchObjectsInLookerInventory
		| LocateFlags.MatchWildCardForPlayerName | LocateFlags.AbsoluteMatch
		| LocateFlags.OnlyMatchObjectsInLookerInventory | LocateFlags.EnglishStyleMatching;

	[SharpCommand(Name = "GET", Switches = ["QUIET"], Behavior = CB.Player | CB.Thing | CB.NoGagged, MinArgs = 1, MaxArgs = 0, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Get(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await RefusedNonHolder(executor) is not AnySharpContainer) return CallState.Empty;
		var what = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		if (string.IsNullOrWhiteSpace(what))
		{
			await NotifyService.Notify(executor, "Get what?", executor);
			return CallState.Empty;
		}

		// move.c:571-574: inside anything but a room, the taker must be let in or be in charge before
		// anything is matched.
		var surroundings = (await executor.Where()).WithExitOption();
		if (!surroundings.IsRoom
				&& !await surroundings.HasFlag("ENTER_OK")
				&& !await PermissionService.Controls(executor, surroundings))
		{
			await NotifyService.PermissionDeniedNotControlledNorFlag(executor, surroundings, "ENTER_OK");
			return CallState.Empty;
		}

		var matchFlags = await executor.HasLongFingers() ? GetMatchFlags | LocateFlags.AbsoluteMatch : GetMatchFlags;

		// move.c:578-579: the whole argument is an ordinary name first, so a nearby item literally named
		// "Bob's hat" beats whatever Bob carries. Only a miss falls back to the possessive form; an
		// ambiguous match is reported as one.
		switch (await LocateService.Locate(parser, executor, executor, what, matchFlags))
		{
			case AnySharpObject thing:
				await GetNearby(parser, executor, surroundings, thing);
				break;
			case Error<string>:
				// noisy_match_result (move.c:647) matches again to say why.
				await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, what, matchFlags);
				break;
			default:
				if (Configuration.CurrentValue.Command.PossessiveGet)
				{
					await GetPossessed(parser, executor, what);
				}
				else
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
				}

				break;
		}

		return CallState.Empty;
	}

	/// <summary>do_get's ordinary branch (<c>move.c:646-704</c>).</summary>
	private async ValueTask GetNearby(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject surroundings,
		AnySharpObject thing)
	{
		var oldLocation = await thing.Where();

		if (await GetRefusal(executor, surroundings, thing, oldLocation) is { } refusal)
		{
			await NotifyService.Notify(executor, refusal, executor);
			return;
		}

		// The take lock is evaluated and failed against the object's own location, not against the
		// item: `oldloc = Location(thing)` (move.c:649), then `eval_lock_with(player, oldloc,
		// Take_Lock, pe_info)` and `fail_lock(player, oldloc, Take_Lock, ...)` (move.c:668-671).
		// Aiming it at the item would look for TAKE_LOCK`FAILURE on the item, so a container's own
		// take-failure message and action would never run. It is checked BEFORE the item's own basic
		// lock (move.c:668-675).
		var takeSource = oldLocation.WithExitOption();

		if (!await LockService.Evaluate(LockType.Take, takeSource, executor))
		{
			await DidItService.FailLock(parser, executor, takeSource, LockType.Take,
				MarkupText.Plain(ErrorMessages.Notifications.CantTakeThatFromThere));
			return;
		}

		if (!await LockService.Evaluate(LockType.Basic, thing, executor))
		{
			await DidItService.FailLock(parser, executor, thing, LockType.Basic,
				MarkupText.Plain(ErrorMessages.Notifications.CantPickThatUp));
			return;
		}

		if (!await MovedToTaker(parser, executor, thing))
		{
			return;
		}

		// move.c:676: plain GET tells the item after moveto, so the item has already had its look.
		await NotifyService.Notify(thing,
			string.Format(ErrorMessages.Notifications.TookYou, executor.Object().Name));

		await GetSucceeded(parser, executor, thing, oldLocation, possessive: false);
	}

	/// <summary>
	/// GET and EMPTY are for a player or a thing (<c>CMD_T_PLAYER | CMD_T_THING</c>): an exit holds
	/// nothing to take into, and is told so as PennMUSH tells a type-restricted command's user.
	/// </summary>
	private async ValueTask<AnyOptionalSharpContainer> RefusedNonHolder(AnySharpObject executor)
	{
		if (executor.AsOptionalContainer is AnySharpContainer holder)
		{
			return holder;
		}

		await NotifyService.PermissionDenied(executor, nameof(ErrorMessages.Notifications.PermissionDeniedCannotHold));
		return new None();
	}

	/// <summary>
	/// Why ordinary GET will not take <paramref name="thing"/> at all, in Penn's order and before either
	/// lock (<c>move.c:651-666</c>, <c>:690-695</c>); null when nothing stands in the way.
	/// </summary>
	private async ValueTask<string?> GetRefusal(AnySharpObject executor, AnySharpObject surroundings,
		AnySharpObject thing, AnySharpContainer oldLocation)
	{
		var executorRef = executor.Object().DBRef;
		var thingRef = thing.Object().DBRef;
		var isSelf = thingRef.Equals(executorRef);

		if (thing is { IsRoom: false, IsExit: false } && oldLocation.Object().DBRef.Equals(executorRef))
			return "You already have that!";
		if (surroundings.Object().DBRef.Equals(thingRef)) return "It's all around you!";
		if (await HoldsTaker(thing, executor, isSelf)) return ErrorMessages.Notifications.BadDestination;
		if (thing.IsExit) return "You can't pick up exits.";
		if (thing.IsRoom) return "You can't take that!";
		return isSelf ? "You cannot get yourself!" : null;
	}

	/// <summary>
	/// <c>recursive_member(player, thing, 0)</c> (<c>move.c:659</c>): the taker is somewhere inside
	/// <paramref name="thing"/>. A room holds the taker when it is the taker's outermost room; anything
	/// else is asked the containment-loop question a move into the taker would be.
	/// </summary>
	private async ValueTask<bool> HoldsTaker(AnySharpObject thing, AnySharpObject taker, bool isSelf)
		=> thing switch
		{
			_ when isSelf || thing.IsExit => false,
			// utils.c:513: a walk that runs out of depth answers 1, so too many containers holds.
			{ IsRoom: true } => await MoveService.AbsoluteRoom(taker) is var walk
				&& (walk.TooManyContainers || walk.Room is { } room && room.Object().DBRef.Equals(thing.Object().DBRef)),
			{ AsOptionalContent: AnySharpContent held } when taker.AsOptionalContainer is AnySharpContainer holder
				=> await MoveService.WouldCreateLoop(held, holder),
			// An exit holds nothing, so nothing can be a loop through it.
			_ => false
		};

	/// <summary>
	/// do_get's possessive branch (<c>move.c:580-642</c>): <c>get &lt;container&gt;'s &lt;object&gt;</c>,
	/// reached only when the whole argument matched nothing.
	/// </summary>
	private async ValueTask GetPossessed(IMUSHCodeParser parser, AnySharpObject executor, string what)
	{
		// parse_match_possessor (predicat.c:1172-1184): up to the first apostrophe is the container, which
		// must be followed by an 's' or 'S'; the object name starts after the whitespace that follows.
		var apostrophe = what.IndexOf('\'');
		if (apostrophe < 0 || apostrophe + 1 >= what.Length || what[apostrophe + 1] is not ('s' or 'S'))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return;
		}

		var containerName = what[..apostrophe];
		var objectName = what[(apostrophe + 2)..].TrimStart();

		var containerResult = await LocateService.Locate(parser, executor, executor, containerName, GetPossessorMatchFlags);
		if (containerResult is Error<string> { Value: ErrorMessages.Returns.AmbiguousMatch })
		{
			await NotifyService.Notify(executor, $"I can't tell which {what}.", executor);
			return;
		}

		if (containerResult is not AnySharpObject container || (!container.IsPlayer && !container.IsThing))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return;
		}

		var thingResult = await LocateService.Locate(parser, container, executor, objectName, GetPossessedMatchFlags);
		if (thingResult is Error<string> { Value: ErrorMessages.Returns.AmbiguousMatch })
		{
			await NotifyService.Notify(executor, $"I can't tell which {what}.", executor);
			return;
		}

		if (thingResult is not AnySharpObject thing || thing.IsRoom || thing.IsExit)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return;
		}

		// move.c:603-610.
		if (container.Object().DBRef.Equals(executor.Object().DBRef))
		{
			await NotifyService.Notify(executor, "You already have that!", executor);
			return;
		}

		if (thing.Object().DBRef.Equals(executor.Object().DBRef))
		{
			await NotifyService.Notify(executor, "You cannot get yourself!", executor);
			return;
		}

		// `box = Location(thing)` (move.c:614). Both locks and possessive_get_d fold into one `if` with a
		// single `else` (move.c:615-642), so every refusal reports as `fail_lock(player, thing,
		// Basic_Lock, "You can't take that from there.")`: the FAILURE family on the *item*, carrying
		// the take lock's text. possessive_get_d is POSSGET_ON_DISCONNECTED (conf.h:491): without it a
		// disconnected player cannot be robbed. The container's ENTER_OK and take lock are asked only of
		// a taker who does not control the item (move.c:618-620); there is no separate container gate.
		var source = await thing.Where();
		var sourceObject = source.WithExitOption();
		var canSteal = await LockService.Evaluate(LockType.Basic, thing, executor)
									 && (Configuration.CurrentValue.Command.PossessiveGetD
											 || !sourceObject.IsPlayer
											 || await ConnectionService.IsConnected(sourceObject))
									 && (await PermissionService.Controls(executor, thing)
											 || (await sourceObject.HasFlag("ENTER_OK")
													 && await LockService.Evaluate(LockType.Take, sourceObject, executor)));

		if (!canSteal)
		{
			await DidItService.FailLock(parser, executor, thing, LockType.Basic,
				MarkupText.Plain(ErrorMessages.Notifications.CantTakeThatFromThere));
			return;
		}

		if (!await MovedToTaker(parser, executor, thing))
		{
			return;
		}

		// Deviation from PennMUSH: move.c:627-628 tells the robbed container and the item before moveto,
		// so a move enter_room refuses still announces a theft. They hear it once the item has moved.
		await NotifyService.Notify(sourceObject,
			string.Format(ErrorMessages.Notifications.WasTakenFromYou, thing.Object().Name));
		await NotifyService.Notify(thing, string.Format(ErrorMessages.Notifications.TookYou, executor.Object().Name));

		await GetSucceeded(parser, executor, thing, source, possessive: true);
	}

	/// <summary>
	/// <c>moveto(thing, player, player, "get")</c> (<c>move.c:633</c>, <c>:675</c>), which is
	/// <c>enter_room</c> with movement messages on: the vacated room's drop-to and the item's automatic
	/// look come with it. A move it refuses is reported to the taker and ends the GET, so a pickup that
	/// did not happen never reports success.
	/// </summary>
	private async ValueTask<bool> MovedToTaker(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject thing)
	{
		// GET has refused a taker that holds nothing, and GetRefusal a room or an exit, so both always bind.
		if (thing.AsOptionalContent is not AnySharpContent taken
				|| executor.AsOptionalContainer is not AnySharpContainer taker)
		{
			return false;
		}

		switch (await MoveService.EnterRoom(parser, taken, taker, noMoveMsgs: false,
					executor.Object().DBRef, "get"))
		{
			case Error<string> refused:
				await NotifyService.Notify(executor, refused.Value, executor);
				return false;
			default:
				return true;
		}
	}

	/// <summary>The SUCCESS and RECEIVE triads of a completed GET (<c>move.c:634-639</c>, <c>:684-689</c>).</summary>
	private async ValueTask GetSucceeded(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject thing,
		AnySharpContainer source, bool possessive)
	{
		var takenName = thing.Object().Name;
		var sourceName = source.Object().Name;

		// did_it_with(player, thing, "SUCCESS", …, "OSUCCESS", …, "ASUCCESS", NOTHING, box, NOTHING, 0).
		// The 8th argument is `loc` and the 9th is `env0`: `loc` is NOTHING, which real_did_it resolves
		// to Location(player) (predicat.c:230), so the o-message audience is the taker's own room; the
		// source container rides in %0. The final `flags` is 0 on both get paths, so this o-message
		// consults no interaction lock — unlike the RECEIVE triad below, which Penn gives NA_INTER_HEAR.
		await DidItService.DidIt(parser, Hushed(await QuietOver(parser, executor, thing), new DidItRequest(
			Player: executor, Thing: thing,
			What: AttrSuccess,
			Def: MarkupText.Plain(possessive
				? string.Format(ErrorMessages.Notifications.YouTakeFrom, takenName, sourceName)
				: string.Format(ErrorMessages.Notifications.YouTake, takenName)),
			OWhat: AttrOSuccess,
			ODef: possessive
				? string.Format(ErrorMessages.Notifications.TakesFrom, takenName, sourceName)
				: string.Format(ErrorMessages.Notifications.Takes, takenName),
			AWhat: AttrASuccess,
			Env0: source.Object().DBRef.ToString(),
			Interact: IPermissionService.InteractType.None)));

		// did_it_with(player, player, "RECEIVE", NULL, "ORECEIVE", NULL, "ARECEIVE", NOTHING, thing,
		// NOTHING, NA_INTER_HEAR, AN_MOVE): the taker's own receive triad. `loc` is NOTHING — the room
		// the taker is in — and the taken object is %0.
		await DidItService.DidIt(parser, new DidItRequest(
			Player: executor, Thing: executor,
			What: AttrReceive, OWhat: AttrOReceive, AWhat: AttrAReceive,
			Env0: thing.Object().DBRef.ToString()));
	}

	/// <summary>
	/// <c>match_result(player, recipient, TYPE_PLAYER, MAT_NEAR_THINGS | MAT_ENGLISH)</c>
	/// (<c>src/rob.c:283-284</c>), member for member. <c>MAT_NEAR_THINGS</c> is
	/// <c>MAT_OBJECTS | MAT_NEAR</c> (<c>hdrs/match.h:63-64</c>), so three things fall out of it that
	/// <see cref="LocateFlags.All"/> gets wrong.
	/// <para>
	/// <c>MAT_NEAR</c> — <see cref="LocateFlags.OnlyMatchObjectsInLookerLocation"/> — is the one the
	/// parity gap turned on. <c>*&lt;player&gt;</c> resolves globally, but under <c>MAT_NEAR</c> a
	/// resolved player is still dropped unless <c>nearby || controls</c> or Long_Fingers
	/// (<c>src/match.c:398-399</c>), so <c>give *Bob=1</c> from another room finds nothing at all and
	/// never reaches the amount. Without it SharpMUSH matched Bob anywhere on the game and answered
	/// about the transfer instead.
	/// </para>
	/// <para>
	/// <c>MAT_HERE</c> and <c>MAT_EXIT</c> are absent, so "here" and a local exit are not recipients;
	/// and the <c>TYPE_PLAYER</c> preference arrives without <c>MAT_TYPE</c>
	/// (<see cref="LocateFlags.OnlyMatchTypePreference"/>), which makes it a tie-breaker rather than a
	/// filter — a thing in the room is still a perfectly good recipient.
	/// </para>
	/// </summary>
	private const LocateFlags GiveRecipientFlags =
		LocateFlags.MatchMeForLooker | LocateFlags.AbsoluteMatch | LocateFlags.MatchWildCardForPlayerName |
		LocateFlags.MatchObjectsInLookerLocation | LocateFlags.MatchObjectsInLookerInventory |
		LocateFlags.OnlyMatchObjectsInLookerLocation | LocateFlags.EnglishStyleMatching |
		LocateFlags.PlayersPreference;

	[SharpCommand(Name = "GIVE", Switches = ["SILENT", "QUIET"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 2,
		MaxArgs = 0, ParameterNames = ["player", "amount"])]
	public async ValueTask<Option<CallState>> Give(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;

		var recipientName = args["0"].Message.ToPlainText();
		var thingToGive = args["1"].Message.ToPlainText();

		if (string.IsNullOrWhiteSpace(recipientName))
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.GiveToWhom, executor);
			return CallState.Empty;
		}

		if (string.IsNullOrWhiteSpace(thingToGive))
		{
			await NotifyService.Notify(executor, "Give what?", executor);
			return CallState.Empty;
		}

		var recipientResult = await LocateService.Locate(parser, executor, executor, recipientName, GiveRecipientFlags);

		// rob.c:284-291 answers a failed recipient match with its own two lines, so the match has to be
		// the silent one: the notifying locate says "I can't see that here." and then this reported a
		// second line on top of it.
		if (recipientResult is Error<string> { Value: var recipientError }
				&& recipientError == ErrorMessages.Returns.AmbiguousMatch)
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.DontKnowWhoYouMean, executor);
			return CallState.Empty;
		}

		if (recipientResult is not AnySharpObject recipient)
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.GiveToWhom, executor);
			return CallState.Empty;
		}

		// rob.c has no equivalent refusal — with MAT_NEAR_THINGS a room can still arrive by dbref, and
		// Penn carries on to the ENTER_OK/controls gate. SharpMUSH stops here; that difference is older
		// than this fix and no harness step reaches it.
		if (recipient.AsOptionalContainer is not AnySharpContainer { IsRoom: false } recipientContainer)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return CallState.Empty;
		}

		// player.give on the giver, against the recipient's owner; player.receive on the recipient.
		if (!await executor.CanOver(PortalPermission.PlayerGive, recipient))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerGive));
		if (!await recipient.Can(PortalPermission.PlayerReceive))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.NotReceiving(recipient));

		// /SILENT belongs to this branch alone: it hushes the recipient's penny message
		// (rob.c:483) and has no bearing on the object form's triads, which rob.c fires
		// unconditionally.
		if (int.TryParse(thingToGive, out _))
		{
			await NotifyService.Notify(executor, "Money transfer will not be implemented.", executor);
			return CallState.Empty;
		}

		// Silent for the same reason as the recipient: rob.c:302-310 has its own two lines for a failed
		// gift match, and the notifying locate prefixed each of them with "I can't see that here."
		var objectResult = await LocateService.Locate(parser, executor, executor, thingToGive, LocateFlags.All);

		if (objectResult is Error<string> { Value: var giftError } && giftError == ErrorMessages.Returns.AmbiguousMatch)
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.DontKnowWhichYouMeanBare, executor);
			return CallState.Empty;
		}

		if (objectResult is not AnySharpObject objectToGive
				|| objectToGive.AsOptionalContent is not AnySharpContent { IsExit: false } contentToGive)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontHaveThat), executor);
			return CallState.Empty;
		}

		var objectLocation = await objectToGive.Where();

		var isCarrying = objectLocation.Object().DBRef.Equals(executor.Object().DBRef);

		if (!isCarrying)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontHaveThat), executor);
			return CallState.Empty;
		}

		// rob.c:325-343 orders these give lock, from lock, receive lock, and only then the
		// ENTER_OK/controls gate. Of the three, only the give lock is a fail_lock — the other two
		// report a plain message and trigger nothing on the recipient.
		if (!await LockService.Evaluate(LockType.Give, objectToGive, executor))
		{
			await DidItService.FailLock(parser, executor, objectToGive, LockType.Give,
				MarkupText.Plain(ErrorMessages.Notifications.CantGiveThatAway));
			return CallState.Empty;
		}

		if (!await LockService.Evaluate(LockType.From, recipient, executor))
		{
			await NotifyService.Notify(executor,
				string.Format(ErrorMessages.Notifications.DoesntWantAnythingFromYou, recipient.Object().Name), executor);
			return CallState.Empty;
		}

		// The receive lock is evaluated with the OBJECT as the one being tested, not the giver
		// (rob.c:337).
		if (!await LockService.Evaluate(LockType.Receive, recipient, objectToGive))
		{
			await NotifyService.Notify(executor,
				string.Format(ErrorMessages.Notifications.DoesntWantThat, recipient.Object().Name), executor);
			return CallState.Empty;
		}

		if (!await recipient.HasFlag("ENTER_OK") && !await PermissionService.Controls(executor, recipient))
		{
			await NotifyService.PermissionDeniedNotControlledNorFlag(executor, recipient, "ENTER_OK");
			return CallState.Empty;
		}

		if (await MoveService.WouldCreateLoop(contentToGive, recipientContainer))
		{
			await NotifyService.Notify(executor, "You can't give that - it would create a containment loop.", executor);
			return CallState.Empty;
		}

		// rob.c:346 hands the gift to moveto, and moveto IS enter_room (move.c:53-56): a gift changes
		// hands through the same pipeline every other move uses, and fires the same move triads.
		var giveMove = await MoveService.EnterRoom(parser, contentToGive, recipientContainer,
			noMoveMsgs: false, executor.Object().DBRef, "give");

		// A refused move leaves the gift where it was, so none of the triads below describe anything
		// that happened. rob.c has no analogue because moveto cannot fail there.
		if (giveMove is Error<string> error)
		{
			await NotifyService.Notify(executor, error.Value, executor);
			return CallState.Empty;
		}

		var giverName = executor.Object().Name;
		var giftName = objectToGive.Object().Name;
		var recipientDisplayName = recipient.Object().Name;
		// With mux_quiet, give/quiet is TinyMUX's wizard switch and leaves out only the default notices of the gift
		// changing hands. Without it, it hushes the GIVE and SUCCESS triads.
		var muxQuiet = MuxQuiet && IsQuiet(parser) && await executor.IsWizard();
		var hushed = !MuxQuiet && IsQuiet(parser);

		// rob.c:357-358. GIVE/OGIVE/AGIVE live on the GIVER, not on the gift: did_it_with's `thing`
		// argument here is `player`. %0 is the gift and %1 the recipient.
		await DidItService.DidIt(parser, Hushed(hushed, new DidItRequest(
			Player: executor, Thing: executor,
			What: AttrGive,
			Def: muxQuiet ? null : MarkupText.Plain(string.Format(ErrorMessages.Notifications.YouGaveTo, giftName, recipientDisplayName)),
			OWhat: AttrOGive,
			AWhat: AttrAGive,
			Env0: objectToGive.Object().DBRef.ToString(),
			Env1: recipient.Object().DBRef.ToString(),
			Interact: IPermissionService.InteractType.See)));

		// rob.c:361 — the gift is told what happened to it.
		if (!muxQuiet)
		{
			await NotifyService.Notify(objectToGive,
				string.Format(ErrorMessages.Notifications.GaveYouTo, giverName, recipientDisplayName));
		}

		// rob.c:364-365: the GIFT's success triad, fired with the RECIPIENT as the enactor.
		await DidItService.DidIt(parser, Hushed(hushed, new DidItRequest(
			Player: recipient, Thing: objectToGive,
			What: AttrSuccess, OWhat: AttrOSuccess, AWhat: AttrASuccess)));

		// rob.c:369-370: RECEIVE/ORECEIVE/ARECEIVE live on the RECIPIENT and run with the recipient
		// as the enactor, so a recipient who cannot see the giver still gets their own message.
		// %0 is the gift and %1 the giver.
		await DidItService.DidIt(parser, new DidItRequest(
			Player: recipient, Thing: recipient,
			What: AttrReceive,
			Def: muxQuiet ? null : MarkupText.Plain(string.Format(ErrorMessages.Notifications.GaveYou, giverName, giftName)),
			OWhat: AttrOReceive,
			AWhat: AttrAReceive,
			Env0: objectToGive.Object().DBRef.ToString(),
			Env1: executor.Object().DBRef.ToString(),
			Interact: IPermissionService.InteractType.See));

		return CallState.Empty;
	}

	[SharpCommand(Name = "INVENTORY", Output = CommandOutput.Value, Switches = [], Behavior = CB.Default, MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Inventory(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (executor.AsOptionalContainer is not AnySharpContainer { IsRoom: false } container)
		{
			await NotifyService.Notify(executor, "You can't carry anything.", executor);
			return CallState.Empty;
		}

		var perceive = await ObserveRealityAsync(parser, executor);
		var contents = container.Content(Mediator).Where((item, ct) => perceive(item.Object().DBRef, ct));

		// PennMUSH do_inventory (look.c:1027, 1053) lists each item through unparse_object_myopic: Name(#dbrefFlags)
		// when the player may see the dbref (real_unparse, src/unparse.c:118), else the bare name, which is
		// also all a MYOPIC player sees.
		var myopic = await executor.IsMyopic();
		var carried = await contents.ToListAsync(ExecutionBudget.CurrentToken);
		var items = await carried.ToAsyncEnumerable()
			.Select((AnySharpContent item, CancellationToken _) => myopic
				? ValueTask.FromResult(item.Object().Name)
				: MessageFormatting.UnparseObjectAsync(PermissionService, executor, item.WithRoomOption(), ConnectionService))
			.ToListAsync(ExecutionBudget.CurrentToken);

		// look.c do_inventory: an INVFORMAT replaces the whole listing, evaluated by the player with %0 the
		// carried dbrefs and %1 their names, '|'-separated. An empty result shows nothing.
		if (await AttributeService.GetAttributeAsync(executor, executor, "INVFORMAT",
					IAttributeService.AttributeMode.Read, true) is SharpAttribute[])
		{
			var formatArgs = CallbackArguments.Of(
				("contents", string.Join(" ", carried.Select(item => $"#{item.Object().DBRef.Number}"))),
				("names", string.Join("|", items)));
			var formatted = await AttributeService.EvaluateAttributeFunctionAsync(
				parser, executor, executor, "INVFORMAT", formatArgs);
			if (formatted.Length > 0)
			{
				await NotifyService.Notify(executor, formatted, executor);
			}
		}
		else if (items.Count == 0)
		{
			await NotifyService.Notify(executor, "You aren't carrying anything.", executor);
		}
		else
		{
			await NotifyService.Notify(executor, "You are carrying:", executor);
			foreach (var (item, itemName) in carried.Zip(items))
			{
				await NotifyService.Notify(executor, CarriedMenu(item, itemName), executor);
			}
		}

		// What it carries, as lcon(me) lists it.
		return new CallState(string.Join(" ", carried.Select(item => $"#{item.Object().DBRef.Number}")));
	}

	/// <summary>
	/// A carried item's line as a menu: Look at it, or Drop it. The name is escaped, because both commands evaluate their
	/// argument.
	/// </summary>
	private static MString CarriedMenu(AnySharpContent item, string shown)
	{
		var name = SoftcodeDecomposer.SoftcodeSpecial().Replace(item.Object().Name, @"\$0");
		return ServerLayout.CommandMenu(MarkupText.Plain(shown),
			new CommandChoice("Look", $"look {name}"),
			new CommandChoice("Drop", $"drop {name}"));
	}

	[SharpCommand(Name = "SCORE", Switches = [], Behavior = CB.Default, MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Score(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		await NotifyService.Notify(executor, "The SCORE command is not supported.", executor);
		await NotifyService.Notify(executor, "SharpMUSH does not track money or pennies.", executor);

		return CallState.Empty;
	}

	[SharpCommand(Name = "TEACH", Output = CommandOutput.Runs, Switches = ["LIST"], Behavior = CB.Default | CB.NoParse, MinArgs = 1, MaxArgs = 1, ParameterNames = ["player", "attribute"])]
	public async ValueTask<Option<CallState>> Teach(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var args = parser.CurrentState.ArgumentList;

		if (switches.Contains("LIST"))
		{
			if (!args.ContainsKey("0"))
			{
				await NotifyService.Notify(executor, "Teach what action list?", executor);
				return CallState.Empty;
			}

			var actionList = args["0"].Message.ToPlainText();

			var executorLocation = await executor.Where();
			await CommunicationService.SendToRoomAsync(executor, executorLocation,
				_ => MarkupText.Plain($"{executor.Object().Name} types --> {actionList}"),
				INotifyService.NotificationType.Emit);

			var result = await parser.CommandListParse(MarkupText.Plain(actionList));

			return CallState.Empty with { HadErrors = result?.HadErrors == true };
		}

		if (!args.ContainsKey("0"))
		{
			await NotifyService.Notify(executor, "Teach what?", executor);
			return CallState.Empty;
		}

		var command = args["0"].Message.ToPlainText();

		var location = await executor.Where();
		await CommunicationService.SendToRoomAsync(executor, location,
			_ => MarkupText.Plain($"{executor.Object().Name} types --> {command}"),
			INotifyService.NotificationType.Emit);

		// The lesson runs without QUEUE_SOCKET, so a $-command it reaches is queued.
		var commandResult = await parser.With(
			s => s with { Flags = s.Flags | ParserStateFlags.QueueMatches },
			np => np.CommandParse(MarkupText.Plain(command)));

		return CallState.Empty with { HadErrors = commandResult.HadErrors };
	}

	[SharpCommand(Name = "USE", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 0, MaxArgs = 0, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Use(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;

		if (!args.ContainsKey("0") || string.IsNullOrWhiteSpace(args["0"].Message.ToPlainText()))
		{
			await NotifyService.Notify(executor, "Use what?", executor);
			return CallState.Empty;
		}

		var objectName = args["0"].Message.ToPlainText();

		var locateResult = await LocateService.LocateAndNotifyIfInvalid(
			parser, executor, executor, objectName, LocateFlags.All);

		if (locateResult is not AnySharpObject objectToUse)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return CallState.Empty;
		}

		// fail_lock(player, thing, Use_Lock, T("Permission denied."), NOTHING) (set.c:1413): the use
		// lock fails on the thing being used, and its failure attributes are UFAIL/OUFAIL/AUFAIL
		// through lock_msgs (lock.c:102).
		if (!await LockService.Evaluate(LockType.Use, objectToUse, executor))
		{
			await DidItService.FailLock(parser, executor, objectToUse, LockType.Use,
				MarkupText.Plain(PermissionRefusal.Lock(objectToUse, "Use").Text));
			return CallState.Empty;
		}

		// did_it(player, thing, "USE", T("Used."), "OUSE", NULL, charge_action(thing) ? "AUSE" : "RUNOUT",
		// NOTHING, AN_SYS) (set.c:1416-1417). The charge is spent before the triad runs.
		var charged = await ChargeAction(objectToUse, executor.Object().DBRef);
		await DidItService.DidIt(parser, new DidItRequest(
			Player: executor, Thing: objectToUse,
			What: "USE",
			Def: MarkupText.Plain(ErrorMessages.Notifications.Used),
			OWhat: "OUSE",
			AWhat: charged ? "AUSE" : "RUNOUT"));

		return CallState.Empty;
	}

	/// <summary>
	/// PennMUSH <c>charge_action</c> (<c>src/predicat.c:88</c>): an object with no <c>CHARGES</c> of its
	/// own (parents are not consulted) always runs <c>AUSE</c>. One with charges left spends one and runs
	/// <c>AUSE</c>; at zero or below it runs <c>RUNOUT</c> instead and the count is left alone.
	/// </summary>
	/// <remarks>
	/// The count is read the way <c>atoi</c> reads it, so a value that does not start with a number is
	/// zero. The decremented value is written under the attribute's existing owner, as Penn's
	/// <c>atr_add(..., Owner(b->creator), 0)</c> does. Penn's queue is single-threaded; here two
	/// <c>USE</c>s of one object can run at once, so the read and the write share a gate striped by
	/// object, as <c>MailDelivery</c>'s mailbox gates are, and one charge buys one <c>AUSE</c>. The
	/// object doing the <c>USE</c> is the write's enactor, so a watch on <c>CHARGES</c> names it.
	/// </remarks>
	private async ValueTask<bool> ChargeAction(AnySharpObject thing, DBRef user)
	{
		var token = ExecutionBudget.CurrentToken;
		var dbref = thing.Object().DBRef;
		var gate = ChargeGates[(int)((uint)dbref.Number % ChargeGates.Length)];
		await gate.WaitAsync(token);
		try
		{
			return await SpendCharge(thing, dbref, user, token);
		}
		finally
		{
			gate.Release();
		}
	}

	private static readonly SemaphoreSlim[] ChargeGates = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

	private async ValueTask<bool> SpendCharge(AnySharpObject thing, DBRef dbref, DBRef user, CancellationToken token)
	{
		var charges = await Mediator.CreateStream(new GetAttributeQuery(dbref, ["CHARGES"]), token)
			.LastOrDefaultAsync(token);

		if (charges is null || !charges.Name.Equals("CHARGES", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		var remaining = LeadingInteger(charges.Value.ToPlainText());
		if (remaining <= 0)
		{
			return false;
		}

		var owner = await charges.Owner.WithCancellation(token)
								?? await thing.Object().Owner.WithCancellation(token);
		await Mediator.Send(new SetAttributeCommand(dbref, ["CHARGES"],
			MarkupText.Plain((remaining - 1).ToString(CultureInfo.InvariantCulture)), owner, user), token);
		return true;
	}

	/// <summary>C's <c>atoi</c>: optional leading whitespace and sign, then digits up to the first non-digit.</summary>
	private static long LeadingInteger(string text)
	{
		var span = text.AsSpan().TrimStart();
		var end = span.Length > 0 && span[0] is '-' or '+' ? 1 : 0;
		while (end < span.Length && char.IsAsciiDigit(span[end])) end++;
		return long.TryParse(span[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
			? value
			: 0;
	}

	[SharpCommand(Name = "WITH", Output = CommandOutput.Runs, Switches = ["NOEVAL", "ROOM"], Behavior = CB.Player | CB.Thing | CB.EqSplit, MinArgs = 0,
		MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> With(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;

		if (!args.ContainsKey("0") || string.IsNullOrWhiteSpace(args["0"].Message.ToPlainText()))
		{
			await NotifyService.Notify(executor, "With whom?", executor);
			return CallState.Empty;
		}

		if (!args.TryGetValue("1", out var arg1) || string.IsNullOrWhiteSpace(arg1.Message.ToPlainText()))
		{
			await NotifyService.Notify(executor, "Do what with them?", executor);
			return CallState.Empty;
		}

		if (!await executor.Can(PortalPermission.PlayerCommands))
			return await NotifyService.PermissionDeniedNeeds(executor, PortalPermission.PlayerCommands);

		var targetName = args["0"].Message.ToPlainText();
		var command = arg1.Message;

		var roomSwitch = switches.Contains("ROOM");

		// cmd_with (src/game.c:1389) matches as the player whether or not /ROOM is given: the player is
		// both the looker and the one the miss is reported to, and /ROOM only changes what is done with
		// the match. A miss has already been reported by the locate.
		var targetResult = await LocateService.LocateAndNotifyIfInvalid(
			parser, executor, executor, targetName, LocateFlags.All);

		if (targetResult is not AnySharpObject target)
		{
			return CallState.Empty;
		}

		var targetRef = target.Object().DBRef.Number;

		if (!await global::SharpMUSH.Library.Services.LocateService.Nearby(executor, target)
				&& !await executor.HasLongFingers()
				&& !await PermissionService.Controls(executor, target))
		{
			// Out of reach, only the player's own ZMO or (with /ROOM) the master room may still be used.
			var isZone = (await Mediator.ZonesOfAsync(executor)).Any(zone => zone.Object().DBRef.Number == targetRef);
			var isMasterRoom = targetRef == Convert.ToInt32(Configuration.CurrentValue.Database.MasterRoom);

			if ((roomSwitch && !isMasterRoom && !isZone) || (!roomSwitch && (!isZone || target.IsRoom)))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
				return CallState.Empty;
			}

			if (roomSwitch && isZone && !target.IsRoom)
			{
				await NotifyService.Notify(executor, "Make room! Make room!", executor);
				return CallState.Empty;
			}
		}

		IAsyncEnumerable<AnySharpObject> candidates;
		if (!roomSwitch)
		{
			candidates = new[] { target }.ToAsyncEnumerable();
		}
		else
		{
			// /ROOM treats a room, or wherever the player stands, as a master room and tries its contents.
			var isLocation = executor.AsOptionalContent is AnySharpContent located
				&& (await located.Location()).Object().DBRef.Number == targetRef;
			if ((!target.IsRoom && !isLocation) || target.AsOptionalContainer is not AnySharpContainer masterRoom)
			{
				await NotifyService.Notify(executor, "Make room! Make room!", executor);
				return CallState.Empty;
			}

			// Exits live on their own chain in PennMUSH (Exits(x), hdrs/dbdefs.h:36), so Contents(x) never
			// hands one to list_match. GetContentsQuery returns them, so the exclusion has to be ours.
			candidates = masterRoom.Content(Mediator).Where(x => !x.IsExit).Select(x => x.WithRoomOption());
		}

		// Only $-commands are tried, with the player as the matcher and QUEUE_DEFAULT: each match is a
		// new queue entry, even for a line typed at a connection.
		var matches = await CommandDiscoveryService.MatchUserDefinedCommand(parser, candidates, command, executor);

		if (!matches.TryGetValue(out var matched))
		{
			await NotifyService.Notify(executor, "No matching command.", executor);
			return CallState.Empty;
		}

		foreach (var (obj, attr, arguments) in matched)
		{
			if (await obj.HasFlag("HALT")) continue;

			await QueuedCommandMatch.Admit(Mediator, parser.CurrentState, obj, attr, arguments,
				executor.Object().DBRef, ExecutionBudget.CurrentToken);
		}

		return CallState.Empty;
	}
}
