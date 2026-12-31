using SharpMUSH.Library.Authorization;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using System.Buffers;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "@RECYCLE", Switches = ["OVERRIDE"], Behavior = CB.Default | CB.NoGagged, MinArgs = 1,
		MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Recycle(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		// @recycle is an alias for @destroy
		return await Destroy(parser, _2);
	}

	/// <remarks>
	/// <c>CB.RSArgs</c> matches PennMUSH's <c>CMD_T_RS_ARGS</c> on <c>@CREATE</c>
	/// (<c>src/command.c:124</c>): the right side is <c>&lt;cost&gt;,&lt;dbref&gt;</c>, and without the
	/// split the whole of it arrived as one argument, so the dbref could not be read at all.
	/// NOTE: Cost parameter requires economy/quota system implementation.
	/// </remarks>
	[SharpCommand(Name = "@CREATE", Output = CommandOutput.Value, Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged, MinArgs = 1, MaxArgs = 3, ParameterNames = ["name", "cost", "dbref"])]
	public async ValueTask<Option<CallState>> Create(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!await executor.Can(PortalPermission.PlayerCreate))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerCreate));
		var args = parser.CurrentState.ArgumentList;

		return await BuildingHelpers.CreateThingAsync(parser, Mediator, RelationshipCycles, Configuration, ValidateService,
			NotifyService, EventService, PermissionService, executor, args["0"].Message,
			args.TryGetValue("2", out var requestedDbref) ? requestedDbref.Message : null) switch
		{
			DBRef thing => new CallState(thing.ToString()),
			Error<string> error => new CallState(error.Value)
		};
	}

	[SharpCommand(Name = "@FIRSTEXIT", Switches = [], Behavior = CB.Default | CB.Args, MinArgs = 0, MaxArgs = 0, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> FirstExit(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentsOrdered;

		foreach (var exit in args)
		{
			// NOTE: Should verify executor has CONTROL permission over the room containing the exit
			await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
				executor, executor, exit.Value.Message.ToPlainText(),
				LocateFlags.ExitsInTheRoomOfLooker | LocateFlags.ExitsPreference,
				async o =>
				{
					if (o is not SharpExit oldData)
					{
						throw new InvalidOperationException("An exits-only lookup found something that is not an exit.");
					}

					var oldLocation = await oldData.Location.WithCancellation(CancellationToken.None);
					await Mediator.Send(new UnlinkExitCommand(oldData));
					await Mediator.Send(new LinkExitCommand(oldData, oldLocation));
					return CallState.Empty;
				}
			);
		}

		return CallState.Empty;
	}

	[SharpCommand(Name = "@NAME", Switches = [], Behavior = CB.Default | CB.EqSplit | CB.NoGagged | CB.NoGuest,
		MinArgs = 2, MaxArgs = 2, ParameterNames = ["object", "name"])]
	public async ValueTask<Option<CallState>> Rename(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var target = parser.CurrentState.ArgumentList[0].Message.ToPlainText()!;
		var name = parser.CurrentState.ArgumentList[1].Message;

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, target,
			LocateFlags.All,
			async found =>
			{
				var oldName = found.Object().Name;
				var result = await ObjectNameService.SetName(executor, found, name, true);

				// If rename was successful, trigger OBJECT`RENAME event
				// PennMUSH spec: object`rename (objid, new name, old name)
				// SetName returns a dbref on success and an "#-1 ..." error string on any failure
				// (permission denied, name/alias already in use), so gate on that prefix rather than
				// a single literal error message.
				if (!result.Message.ToPlainText().StartsWith("#-1", StringComparison.Ordinal))
				{
					// set.c:151-154: queue_event(...OBJECT`RENAME...), then
					// `if (!AreQuiet(player, thing)) notify(player, T("Name set."))`.
					await EventService.TriggerEventAsync(SharpEvents.ObjectRename,
						executor.Object().DBRef,
						found.Object().DBRef.ToString(),
						name.ToPlainText(),
						oldName);

					if (!await found.Object().AreQuietAsync(executor))
					{
						await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NameSet),
							executor);
					}

					// real_did_it(player, thing, NULL, NULL, "ONAME", NULL, "ANAME", NOTHING, pe_regs,
					// NA_INTER_PRESENCE, AN_SYS) with %0 the old name and %1 the new (set.c:155-158).
					// There is no actor half — @name's own "Name set." is a separate notify — and the
					// loc of NOTHING resolves to the RENAMER's location, not the target's.
					await DidItService.DidIt(parser, new DidItRequest(
						Player: executor, Thing: found,
						OWhat: "ONAME", AWhat: "ANAME",
						Env0: oldName, Env1: name.ToPlainText(),
						Interact: IPermissionService.InteractType.Presence));
				}

				return result;
			}
		);
	}

	[SharpCommand(Name = "@SET", Switches = ["QUIET"], Behavior = CB.EqSplit | CB.NoGagged, MinArgs = 2, MaxArgs = 2, ParameterNames = ["object", "attribute", "value"])]
	public async ValueTask<Option<CallState>> SetCommand(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;

		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		return await SetHelpers.DoSet(parser, LocateService, AttributeService, FlagAndPowerService,
			NotifyService, PermissionService, executor, args["0"].Message, args["1"].Message,
			quiet: parser.CurrentState.Switches.Contains("QUIET"), options: Configuration.CurrentValue);
	}

	[SharpCommand(Name = "@DESTROY", Switches = ["OVERRIDE", "INSTANT"], Behavior = CB.Default, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Destroy(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();
		var override_ = parser.CurrentState.Switches.Contains("OVERRIDE");
		var instant = parser.CurrentState.Switches.Contains("INSTANT");

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All,
			async obj => await DestroyObjectAsync(parser, executor, obj, override_, instant)
		);
	}

	/// <summary>
	/// Core destroy logic shared by <c>@destroy</c> and <c>@nuke</c>: PennMUSH <c>what_to_destroy()</c>,
	/// <c>do_destroy()</c> and <c>pre_destroy()</c>. Scheduling is reversible — nothing changes owner
	/// here; a destroyed player's probate happens when the purge actually frees them.
	/// </summary>
	private async ValueTask<CallState> DestroyObjectAsync(
		IMUSHCodeParser parser,
		AnySharpObject executor,
		AnySharpObject obj,
		bool override_,
		bool instant = false)
	{
		// --- Edge-case guards (PennMUSH src/destroy.c what_to_destroy) ---

		// Guests may not destroy anything.
		if (await executor.IsGuest())
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.PermissionDenied,
				notifyMessage: ErrorMessages.Notifications.GuestCantDestroy,
				shouldNotify: true);
		}

		// Nobody may destroy God. Every refusal below comes before anything is marked or handed over.
		if (obj.IsGod())
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.PermissionDenied,
				notifyMessage: ErrorMessages.Notifications.DestroyGodBlasphemous,
				shouldNotify: true);
		}

		// DESTROY_OK only means anything on a thing (PennMUSH DestOk).
		var destroyOk = obj.IsThing && await obj.HasFlag("DESTROY_OK");

		if (!await MayDestroyAsync(executor, obj, destroyOk))
		{
			return await NotifyService.PermissionDenied(executor,
				destroyOk ? PermissionRefusal.Lock(obj, "Destroy") : PermissionRefusal.NotControlled(obj));
		}

		// Protect special configuration objects (player_start, master_room, base_room, default_home,
		// God, probate_judge) — PennMUSH special_object(). Shared with the destruction service so the
		// two cannot drift; a GOING special object is refused there too rather than freed.
		if (ObjectDestructionService.IsSpecialObject(obj.Object().DBRef))
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.PermissionDenied,
				notifyMessage: ErrorMessages.Notifications.TooSpecialToDestroy,
				shouldNotify: true);
		}

		// really_safe makes SAFE absolute: even @nuke is refused until the flag is cleared.
		var reallySafe = Configuration.CurrentValue.Command.ReallySafe;
		var safe = await obj.HasFlag("SAFE");
		if (safe && !destroyOk && (reallySafe || !override_))
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.SafeObject,
				notifyMessage: reallySafe
					? ErrorMessages.Notifications.SafeObjectMustUnset
					: ErrorMessages.Notifications.SafeObjectUseNuke,
				shouldNotify: true);
		}

		// "check to make sure there's no accidental destruction"
		if (!override_ && !destroyOk && !await executor.Owns(obj))
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.PermissionDenied,
				notifyMessage: ErrorMessages.Notifications.NotYoursUseNuke,
				shouldNotify: true);
		}

		if (obj.IsThing && !override_ && await obj.HasFlag("WIZARD"))
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.PermissionDenied,
				notifyMessage: ErrorMessages.Notifications.WizardThingUseNuke,
				shouldNotify: true);
		}

		// Player-specific guards (PennMUSH what_to_destroy, TYPE_PLAYER case)
		if (obj.IsPlayer)
		{
			if (!executor.IsPlayer)
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.ProgramsDontKillPeople,
					shouldNotify: true);
			}

			// Only a holder of game.nuke can destroy a player, and with a reach only one it reaches.
			if (!await executor.CanOver(PortalPermission.Nuke, obj))
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.NoSuicideAllowed,
					shouldNotify: true);
			}

			// Only God can destroy another wizard.
			if (await obj.IsWizard() && !executor.IsGod())
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.EvenYouCantDoThat,
					shouldNotify: true);
			}

			// Connected players may not be destroyed.
			var isConnected = await ConnectionService
				.Get(obj.Object().DBRef)
				.AnyAsync(x => x.State == IConnectionService.ConnectionState.LoggedIn);
			if (isConnected)
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.MayNotDestroyConnectedPlayer,
					shouldNotify: true);
			}

			// Plain @destroy cannot target a player — @nuke (= override) is required.
			if (!override_)
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.MustUseNukeToDestroyPlayer,
					shouldNotify: true);
			}
		}

		// "@destroying an object while it is set GOING destroys it immediately" — PennMUSH
		// src/destroy.c do_destroy(), which calls free_object() right here. GOING_TWICE is the purge
		// cycle's own second-pass marker, not a state @destroy stops at. TinyMUX's @destroy/instant
		// skips the wait the same way.
		if (instant || await obj.HasFlag("GOING"))
		{
			// Phase 2b: object-lifecycle destroy seam. Fired while the object is still in the DB so a
			// plugin hook can still read it; after FreeObjectAsync there is nothing left to read.
			await NotifyObjectDestroyingAsync(parser, obj.Object().DBRef);
			await ObjectDataService.SetExpandedDataAsync(new DestroyedByData(executor.Object().DBRef.ToString()), obj.Object());

			if (!await ObjectDestructionService.FreeObjectAsync(parser, obj))
			{
				return await NotifyService.NotifyAndReturn(
					executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.PermissionDenied,
					notifyMessage: ErrorMessages.Notifications.TooSpecialToDestroy,
					shouldNotify: true);
			}

			await Audit.RecordAsync(executor, obj.IsPlayer ? AuditActions.PlayerDestroy : AuditActions.ObjectDestroy,
				AuditTargets.Of(obj), "destroyed");

			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.Destroyed), executor);
			return CallState.Empty;
		}

		// Phase 2b: object-lifecycle destroy seam. The object is about to be marked GOING (scheduled for
		// destruction) but still present in the DB, so a plugin hook can read it before it is gone.
		await NotifyObjectDestroyingAsync(parser, obj.Object().DBRef);

		if (safe && !reallySafe)
		{
			await NotifyService.NotifyLocalizedNotice(executor, nameof(ErrorMessages.Notifications.SafeTargetScheduledAnyway), executor,
				"DESTROY", NoticeKind.Warn);
		}

		await NotifyScheduledAsync(executor, obj, destroyOk, reallySafe);

		await PreDestroyAsync(parser, executor, obj.Object().DBRef, []);
		await Audit.RecordAsync(executor, obj.IsPlayer ? AuditActions.PlayerDestroy : AuditActions.ObjectDestroy,
			AuditTargets.Of(obj), "scheduled");

		return CallState.Empty;
	}

	/// <summary>
	/// <c>do_destroy</c>'s messages for an object it schedules (<c>src/destroy.c:347-412</c>). It names
	/// the object with unparse_object, as each reader may see it, and its owner by name. Someone else's
	/// room, thing or exit is announced to its owner too, except a DESTROY_OK thing's.
	/// </summary>
	private async ValueTask NotifyScheduledAsync(AnySharpObject executor, AnySharpObject obj, bool destroyOk, bool reallySafe)
	{
		var owner = new AnySharpObject(await obj.Object().Owner.WithCancellation(CancellationToken.None));
		var ownsIt = await executor.Owns(obj);
		var seen = await MessageFormatting.UnparseObjectAsync(PermissionService, executor, obj, ConnectionService);
		var ownerName = owner.Object().Name;
		var executorName = executor.Object().Name;

		async ValueTask TellOwnerAsync(string key)
			=> await NotifyService.NotifyLocalized(owner.Object().DBRef, key, null, executorName,
				await MessageFormatting.UnparseObjectAsync(PermissionService, owner, obj, ConnectionService));

		switch (obj)
		{
			case SharpRoom:
				await CommunicationService.NotifyExceptAsync(obj, obj, null,
					MarkupText.Plain(LocalizationService.Get(nameof(ErrorMessages.Notifications.RoomShakesAndCrumbles))),
					IPermissionService.InteractType.None);
				if (ownsIt)
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.RewardedShortlyFormat), executor, seen);
				}
				else
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.WreckingBallFormat), executor, ownerName, seen);
					await TellOwnerAsync(nameof(ErrorMessages.Notifications.ScheduledYourRoomFormat));
				}

				break;

			case SharpPlayer:
				// Which of the three wordings applies is destroy_possessions and really_safe (:369-377).
				var playerKey = !Configuration.CurrentValue.Command.DestroyPossessions
					? nameof(ErrorMessages.Notifications.ObjectScheduledDestroyedFormat)
					: reallySafe
						? nameof(ErrorMessages.Notifications.PlayerAndNonSafeObjectsScheduledDestroyedFormat)
						: nameof(ErrorMessages.Notifications.PlayerAndObjectsScheduledDestroyedFormat);
				await NotifyService.NotifyLocalized(executor, playerKey, executor, seen);
				break;

			case SharpThing when !ownsIt:
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OthersObjectScheduledDestroyedFormat), executor, ownerName, seen);
				if (!destroyOk)
				{
					await TellOwnerAsync(nameof(ErrorMessages.Notifications.ScheduledYourObjectFormat));
				}

				break;

			case SharpExit when !ownsIt:
				// The exit's owner hears first here (:396-402), unlike a thing's.
				await TellOwnerAsync(nameof(ErrorMessages.Notifications.ScheduledYourObjectFormat));
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OthersObjectScheduledDestroyedFormat), executor, ownerName, seen);
				break;

			default:
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ObjectScheduledDestroyedFormat), executor, seen);
				break;
		}
	}

	/// <summary>
	/// PennMUSH <c>set_flag_internal</c> / <c>clear_flag_internal</c>: GOING and GOING_TWICE are
	/// wizard-only to set by hand, but scheduling and sparing an object is the server's bookkeeping, so
	/// it must not be refused for the mortal whose @destroy already passed its own permission checks.
	/// </summary>
	private async ValueTask SetFlagInternalAsync(AnySharpObject obj, string flagName, bool set)
	{
		if (await obj.HasFlag(flagName) == set
			|| await Mediator.Send(new GetObjectFlagQuery(flagName)) is not { } flag)
		{
			return;
		}

		_ = set
			? await Mediator.Send(new SetObjectFlagCommand(obj, flag))
			: await Mediator.Send(new UnsetObjectFlagCommand(obj, flag));
	}

	/// <summary>
	/// PennMUSH <c>what_to_destroy()</c>'s three routes to permission: control the object, control
	/// either end of it when it is an exit, or pass the <c>@lock/destroy</c> of a DESTROY_OK thing.
	/// </summary>
	private async ValueTask<bool> MayDestroyAsync(AnySharpObject executor, AnySharpObject obj, bool destroyOk)
	{
		if (await PermissionService.Controls(executor, obj))
		{
			return true;
		}

		// game.nuke is the whole of the permission to destroy a player; the player guards below still apply.
		if (obj.IsPlayer && await executor.CanOver(PortalPermission.Nuke, obj))
		{
			return true;
		}

		if (obj is SharpExit exit)
		{
			if (await exit.Home.WithCancellation(CancellationToken.None) is AnySharpContainer destination
				&& await PermissionService.Controls(executor, destination.WithExitOption()))
			{
				return true;
			}

			var source = await exit.Location.WithCancellation(CancellationToken.None);
			if (await PermissionService.Controls(executor, source.WithExitOption()))
			{
				return true;
			}
		}

		return destroyOk && await LockService.Evaluate(LockType.Destroy, obj, executor);
	}

	private async ValueTask NotifyObjectDestroyingAsync(IMUSHCodeParser parser, DBRef obj)
	{
		// Phase 2b: notify plugin IObjectLifecycleHooks that obj is about to be destroyed. No-op when no
		// dispatcher (or no hooks) is registered, so normal @destroy flow is unchanged. The object is still
		// present in the DB at the call site so a hook can read it.
		var hooks = parser.ServiceProvider.GetService<IPluginHookDispatcher>();
		if (hooks is not null)
		{
			await hooks.ObjectDestroyingAsync(obj);
		}
	}

	/// <summary>
	/// PennMUSH <c>pre_destroy()</c>: mark <paramref name="target"/> GOING, schedule what goes with it —
	/// a room's exits, and whatever a player's purge will free — and run its ADESTROY. Scheduling is
	/// reversible, so nothing changes owner here; see <see cref="UndestroyAsync"/>.
	/// </summary>
	/// <remarks>
	/// Terminates because an object is marked before anything it drags along is visited, and an
	/// already-GOING object is not revisited; <paramref name="visited"/> makes that hold even against a
	/// flag read that lags the write.
	/// </remarks>
	private async ValueTask PreDestroyAsync(IMUSHCodeParser parser, AnySharpObject executor, DBRef target,
		HashSet<int> visited)
	{
		if (!visited.Add(target.Number)
			|| await Mediator.Send(new GetObjectNodeQuery(target)) is not AnySharpObject thing
			|| await thing.HasFlag("GOING"))
		{
			return;
		}

		await SetFlagInternalAsync(thing, "GOING", true);
		await SetFlagInternalAsync(thing, "GOING_TWICE", false);
		await ObjectDataService.SetExpandedDataAsync(new DestroyedByData(executor.Object().DBRef.ToString()), thing.Object());

		if (thing is SharpExit exit)
		{
			await TellDraggedExitOwnerAsync(executor, exit);
		}

		var dragged = thing switch
		{
			SharpRoom room => await ExitsOfAsync(room),
			SharpPlayer player => await DoomedPossessionsAsync(player),
			_ => []
		};

		foreach (var next in dragged)
		{
			await PreDestroyAsync(parser, executor, next, visited);
		}

		await RunAdestroyAsync(parser, executor, thing);
	}

	/// <summary>
	/// <c>pre_destroy</c>'s one message (<c>src/destroy.c:487-497</c>): an exit dragged along by a GOING
	/// room is the only object whose owner may not have heard yet, when the room is someone else's and so
	/// is the exit.
	/// </summary>
	private async ValueTask TellDraggedExitOwnerAsync(AnySharpObject executor, SharpExit exit)
	{
		var source = (await exit.Location.WithCancellation(CancellationToken.None)).WithExitOption();
		var exitOwner = new AnySharpObject(await exit.Object.Owner.WithCancellation(CancellationToken.None));
		var exitObject = new AnySharpObject(exit);

		if (!await source.HasFlag("GOING")
			|| await exitOwner.Owns(source)
			|| await executor.Owns(exitObject))
		{
			return;
		}

		await NotifyService.NotifyLocalized(exitOwner.Object().DBRef, nameof(ErrorMessages.Notifications.ScheduledYourObjectFormat), null,
			executor.Object().Name, await MessageFormatting.UnparseObjectAsync(PermissionService, exitOwner, exitObject, ConnectionService));
	}

	/// <summary>
	/// PennMUSH <c>undestroy()</c>: spare <paramref name="target"/> and everything its survival
	/// requires — its GOING owner, an exit's source room — plus what was scheduled only on its account:
	/// a room's exits and a player's possessions. The exceptions are Penn's "two votes" compromise
	/// (<c>src/destroy.c:176-196</c>): an exit still doomed by something else stays GOING.
	/// </summary>
	/// <returns><see langword="false"/> when <paramref name="target"/> was not GOING.</returns>
	private async ValueTask<bool> UndestroyAsync(IMUSHCodeParser parser, AnySharpObject executor, DBRef target, HashSet<int> visited)
	{
		if (!visited.Add(target.Number)
			|| await Mediator.Send(new GetObjectNodeQuery(target)) is not AnySharpObject thing
			|| !await thing.HasFlag("GOING"))
		{
			return false;
		}

		await SetFlagInternalAsync(thing, "GOING", false);
		await SetFlagInternalAsync(thing, "GOING_TWICE", false);

		if (!await thing.HasFlag("HALT"))
		{
			await RunStartupAsync(parser, thing);
		}

		var owner = new AnySharpObject(await thing.Object().Owner.WithCancellation(CancellationToken.None));
		if (!visited.Contains(owner.Object().DBRef.Number) && await owner.HasFlag("GOING"))
		{
			// src/destroy.c:531-543: the owner is told before it is spared.
			if (owner.Object().DBRef.Number != executor.Object().DBRef.Number)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OwnerSparedFormat), executor,
					await MessageFormatting.UnparseObjectAsync(PermissionService, executor, owner, ConnectionService));
				await NotifyService.NotifyLocalized(owner.Object().DBRef, nameof(ErrorMessages.Notifications.YouSparedByFormat), null,
					executor.Object().Name);
			}
			else
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.YouSpared), executor);
			}

			await UndestroyAsync(parser, executor, owner.Object().DBRef, visited);
		}

		var destroyPossessions = Configuration.CurrentValue.Command.DestroyPossessions;

		switch (thing)
		{
			case SharpPlayer player when destroyPossessions:
				foreach (var owned in await OwnedByAsync(player))
				{
					if (owned is SharpExit exit && await IsInSomeoneElsesGoingSourceAsync(exit, player)) continue;
					await UndestroyAsync(parser, executor, owned.Object().DBRef, visited);
				}

				break;

			case SharpExit exit:
				var source = (await exit.Location.WithCancellation(CancellationToken.None)).WithExitOption();
				if (await UndestroyAsync(parser, executor, source.Object().DBRef, visited))
				{
					// src/destroy.c:561-571.
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.RoomSparedFormat), executor,
						await MessageFormatting.UnparseObjectAsync(PermissionService, executor, source, ConnectionService));
					var roomOwner = new AnySharpObject(await source.Object().Owner.WithCancellation(CancellationToken.None));
					if (roomOwner.Object().DBRef.Number != executor.Object().DBRef.Number)
					{
						await NotifyService.NotifyLocalized(roomOwner.Object().DBRef, nameof(ErrorMessages.Notifications.RoomSparedByFormat), null,
							await MessageFormatting.UnparseObjectAsync(PermissionService, roomOwner, source, ConnectionService),
							executor.Object().Name);
					}
				}

				break;

			case SharpRoom room:
				foreach (var exitRef in await ExitsOfAsync(room))
				{
					if (destroyPossessions && await IsDoomedByItsOwnerAsync(exitRef)) continue;
					await UndestroyAsync(parser, executor, exitRef, visited);
				}

				break;
		}

		return true;
	}

	/// <summary>Penn: <c>IsExit(tmp) &amp;&amp; !Owns(thing, Source(tmp)) &amp;&amp; Going(Source(tmp))</c>.</summary>
	private static async ValueTask<bool> IsInSomeoneElsesGoingSourceAsync(SharpExit exit, SharpPlayer player)
	{
		var source = (await exit.Location.WithCancellation(CancellationToken.None)).WithExitOption();
		var sourceOwner = await source.Object().Owner.WithCancellation(CancellationToken.None);
		return sourceOwner.Object.DBRef.Number != player.Object.DBRef.Number && await source.HasFlag("GOING");
	}

	/// <summary>Penn: <c>Going(Owner(tmp)) &amp;&amp; !Safe(tmp)</c> — the owner's purge still frees it.</summary>
	private async ValueTask<bool> IsDoomedByItsOwnerAsync(DBRef exitRef)
	{
		if (await Mediator.Send(new GetObjectNodeQuery(exitRef)) is not AnySharpObject exit)
		{
			return false;
		}

		var owner = await exit.Object().Owner.WithCancellation(CancellationToken.None);
		return await new AnySharpObject(owner).HasFlag("GOING") && !await exit.HasFlag("SAFE");
	}

	private async ValueTask<List<DBRef>> ExitsOfAsync(SharpRoom room)
		=> await Mediator.CreateStream(new GetExitsQuery(room.Object.DBRef))
			.Select(exit => exit.Object.DBRef)
			.ToListAsync();

	/// <summary>Everything <paramref name="player"/> owns except themselves, read in full before any write.</summary>
	/// <remarks>
	/// The owner predicate is pushed down, and each result's owner is read again: a provider that ignored
	/// the predicate would otherwise have scheduling one player mark the whole database.
	/// </remarks>
	private async ValueTask<List<AnySharpObject>> OwnedByAsync(SharpPlayer player)
	{
		var playerNumber = player.Object.DBRef.Number;
		return await Mediator
			.CreateStream(new GetFilteredObjectsQuery(new ObjectSearchFilter { Owner = player.Object.DBRef }))
			.Where(candidate => candidate.DBRef.Number != playerNumber)
			.Select(async (candidate, token) => await Mediator.Send(new GetObjectNodeQuery(candidate.DBRef), token) is AnySharpObject found
				&& (await found.Object().Owner.WithCancellation(token)).Object.DBRef.Number == playerNumber
					? found
					: null)
			.Where(owned => owned is not null)
			.Select(owned => owned!)
			.ToListAsync();
	}

	/// <summary>
	/// What <c>clear_player()</c> will free when <paramref name="player"/> is purged, and so what
	/// scheduling them schedules too.
	/// </summary>
	/// <remarks>
	/// DEVIATION: Penn's filter reads <c>!Safe(thing)</c> with <c>thing</c> the player, so under
	/// <c>really_safe</c> a SAFE possession is marked and then freed by its own purge pass. Its comment
	/// states the intent this follows instead: mark exactly what <c>clear_player()</c> would free.
	/// </remarks>
	private async ValueTask<List<DBRef>> DoomedPossessionsAsync(SharpPlayer player)
	{
		var config = Configuration.CurrentValue.Command;
		if (!config.DestroyPossessions)
		{
			return [];
		}

		var doomed = new List<DBRef>();
		foreach (var owned in await OwnedByAsync(player))
		{
			var ownedDbRef = owned.Object().DBRef;
			if (ObjectDestructionService.IsSpecialObject(ownedDbRef)
				|| (config.ReallySafe && await owned.HasFlag("SAFE"))) continue;

			doomed.Add(ownedDbRef);
		}

		return doomed;
	}

	/// <summary>
	/// PennMUSH <c>pre_destroy()</c>'s <c>did_it(player, thing, …, "ADESTROY", …)</c>, when the
	/// <c>adestroy</c> option is on: the action is queued with the object as executor and the destroyer
	/// as enactor, and is looked up through parents.
	/// </summary>
	private async ValueTask RunAdestroyAsync(IMUSHCodeParser parser, AnySharpObject executor, AnySharpObject thing)
	{
		if (!Configuration.CurrentValue.Attribute.ADestroy)
		{
			return;
		}

		await DidItService.DidIt(parser, new DidItRequest(executor, thing, AWhat: "ADESTROY"));
	}

	/// <summary>
	/// PennMUSH <c>undestroy()</c>'s <c>queue_attribute_noparent(thing, "STARTUP", thing)</c>: the
	/// object's own STARTUP, never a parent's, queued as a fresh command list with the object as both
	/// executor and enactor. The caller skips HALTed objects.
	/// </summary>
	private async ValueTask RunStartupAsync(IMUSHCodeParser parser, AnySharpObject thing)
	{
		// did_it looks the action up through parents; an object's own attribute shadows any inherited
		// one, so requiring the object's own first gives queue_attribute_noparent's lookup.
		if (await AttributeService.GetAttributeAsync(thing, thing, "STARTUP",
				IAttributeService.AttributeMode.Execute, parent: false) is not SharpAttribute[] { Length: > 0 })
		{
			return;
		}

		await DidItService.DidIt(parser, new DidItRequest(thing, thing, AWhat: "STARTUP"));
	}

	/// <remarks>
	/// PennMUSH <c>do_link</c> (<c>src/create.c:308-448</c>), which <c>fun_link</c> calls with the same
	/// arguments (<c>src/fundb.c:2219-2237</c>), so the whole body lives in
	/// <see cref="LinkHelpers.LinkAsync"/> and <c>link()</c> reaches it too.
	/// </remarks>
	[SharpCommand(Name = "@LINK", Switches = ["PRESERVE"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 1,
		MaxArgs = 2, ParameterNames = ["object", "destination"])]
	public async ValueTask<Option<CallState>> Link(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var exitName = args["0"].Message.ToPlainText();
		// MinArgs = 1: an absent or empty destination is @unlink (src/create.c:321-324), so it has to
		// reach do_link rather than be rejected as too few arguments.
		var destName = args.TryGetValue("1", out var destArg) ? destArg.Message.ToPlainText() : string.Empty;
		var preserve = parser.CurrentState.Switches.Contains("PRESERVE");

		return await LinkHelpers.LinkAsync(parser, Mediator, NotifyService, LocateService, PermissionService,
			LockService, AttributeService, FlagAndPowerService, ConnectionService, executor, exitName, destName,
			preserve) switch
		{
			Success => CallState.Empty,
			Error<string> refused => new CallState(refused.Value)
		};
	}

	[SharpCommand(Name = "@NUKE", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Nuke(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		// @nuke is @destroy/override: it bypasses the SAFE flag and the "use @nuke" player guard.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All,
			async obj => await DestroyObjectAsync(parser, executor, obj, override_: true)
		);
	}

	[SharpCommand(Name = "@UNDESTROY", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> UnDestroy(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All,
			async obj =>
			{
				if (await PermissionService.Check(executor, Requires.ControlOf(obj)) is PermissionRefusal refused)
				{
					return await NotifyService.PermissionDenied(executor, refused);
				}

				if (!await UndestroyAsync(parser, executor, obj.Object().DBRef, []))
				{
					return await NotifyService.NotifyAndReturn(
						executor.Object().DBRef,
						errorReturn: ErrorMessages.Returns.NotGoing,
						notifyMessage: ErrorMessages.Notifications.NotMarkedForDestruction,
						shouldNotify: true);
				}

				// do_undestroy (src/destroy.c:438-446): the owner is told, and whoever spared it if that is someone else.
				var owner = new AnySharpObject(await obj.Object().Owner.WithCancellation(CancellationToken.None));
				await NotifyService.NotifyLocalized(owner.Object().DBRef, nameof(ErrorMessages.Notifications.YourObjectSparedFormat), null,
					await MessageFormatting.UnparseObjectAsync(PermissionService, owner, obj, ConnectionService));
				if (owner.Object().DBRef.Number != executor.Object().DBRef.Number)
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OthersObjectSparedFormat), executor,
						owner.Object().Name, await MessageFormatting.UnparseObjectAsync(PermissionService, executor, obj, ConnectionService));
				}

				return CallState.Empty;
			}
		);
	}

	/// <remarks>
	/// PennMUSH <c>do_dig</c> (<c>src/create.c:466-522</c>), which <c>fun_dig</c> calls with the same
	/// arguments (<c>src/fundb.c:2177-2189</c>), so the whole body lives in
	/// <see cref="BuildingHelpers.DigAsync"/> and <c>dig()</c> reaches it too.
	/// <para><c>/TELEPORT</c> (<c>create.c:518-521</c>) runs the whole of <c>@teleport me=#room</c> after the
	/// dig, so NO_TEL and Z_TEL still apply and a refused teleport leaves the room dug. <c>dig()</c>
	/// passes no teleport flag (<c>fundb.c:2188</c>), so this lives here and not in the helper.</para>
	/// </remarks>
	[SharpCommand(Name = "@DIG", Output = CommandOutput.Value, Switches = ["TELEPORT", "QUIET"], Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged,
		MinArgs = 1, MaxArgs = 6,
		ParameterNames = ["name", "exit to", "exit from", "room dbref", "to dbref", "from dbref"])]
	public async ValueTask<Option<CallState>> Dig(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!await executor.Can(PortalPermission.PlayerCreate))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerCreate));
		var args = parser.CurrentState.ArgumentList;

		return await BuildingHelpers.DigAsync(parser, Mediator, RelationshipCycles, Configuration, NotifyService, EventService,
			PermissionService, LockService, AttributeService, executor, args["0"].Message,
			BuildingHelpers.Argument(args, "1"), BuildingHelpers.Argument(args, "2"),
			BuildingHelpers.Argument(args, "3"), BuildingHelpers.Argument(args, "4"),
			BuildingHelpers.Argument(args, "5"),
			parser.CurrentState.Switches.Contains("TELEPORT") ? Teleport : null,
			parser.CurrentState.Switches.Contains("QUIET")) switch
		{
			DBRef room => new CallState(room.ToString()),
			Error<string> refused => new CallState(refused.Value)
		};

		async ValueTask Teleport(DBRef room)
			=> await TeleportHelpers.TeleportAsync(parser, TeleportServices, executor, "me", room.ToString(),
				new TeleportOptions(List: false, Inside: false, Silent: false));
	}

	/// <summary>
	/// PennMUSH <c>do_open</c> (<c>src/create.c:205-237</c>), which reads a 1-based <c>links</c> array
	/// whose index N is this command's argument N: <c>links[1]</c> destination, <c>links[2]</c> an exit
	/// back (<c>:229-236</c>), <c>links[3]</c> the source room (<c>:210-217</c>), <c>links[4]</c> and
	/// <c>links[5]</c> requested dbrefs (<c>:219-226</c>). Penn ships the command
	/// <c>CMD_T_EQSPLIT | CMD_T_RS_ARGS</c> with five right-hand slots (<c>src/command.c:249-250</c>).
	/// </summary>
	/// <remarks>
	/// One deliberate difference: Penn opens the return exit through a second <c>do_real_open</c> whose
	/// <c>pseudo</c> is <c>Location(forward)</c>, and when the forward exit could not be linked that is
	/// <c>NOTHING</c>, which <c>do_real_open</c> silently reads as "no pseudo" and falls back to the
	/// opener's own room — a second exit in the room you are standing in, leading to the room you are
	/// standing in. That is an artifact of <c>NOTHING</c> doing double duty as a sentinel, not a
	/// contract, so an unlinked forward exit refuses the return one instead.
	/// </remarks>
	[SharpCommand(Name = "@OPEN", Output = CommandOutput.Value, Switches = ["QUIET"], Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged,
		MinArgs = 1, MaxArgs = 6,
		ParameterNames = ["exit", "destination", "return exit", "source room", "dbref", "return dbref"])]
	public async ValueTask<Option<CallState>> Open(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!await executor.Can(PortalPermission.PlayerCreate))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerCreate));
		var args = parser.CurrentState.ArgumentList;

		var sourceRoom = await executor.Where();
		if (BuildingHelpers.Argument(args, "3") is { } sourceRoomName)
		{
			// create.c:211-216.
			if (await BuildingHelpers.SourceRoomAsync(parser, LocateService, executor, sourceRoomName.ToPlainText())
					is not AnySharpContainer namedRoom)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OpenFromWhere), executor);
				return new CallState(ErrorMessages.Returns.NotARoom);
			}

			sourceRoom = namedRoom;
		}

		// create.c:219-226 settles both requested dbrefs before either exit is opened, and holds them
		// for the whole of the build.
		var opened = new List<DBRef>();
		var built = await BuildingHelpers.WithRequestedDbrefsAsync(Mediator, NotifyService, executor,
			[BuildingHelpers.Argument(args, "4"), BuildingHelpers.Argument(args, "5")],
			async at => await OpenBothAsync(executor, args, sourceRoom, at[0], at[1], opened,
				parser.CurrentState.Switches.Contains("QUIET")));

		// Outside the gate: each do_real_open queues its own OBJECT`CREATE (create.c:181), forward first.
		foreach (var exit in opened)
		{
			await BuildingHelpers.AnnounceCreatedAsync(parser, EventService, executor, exit);
		}

		return built switch
		{
			DBRef forward => new CallState(forward.ToString()),
			Error<string> refused => new CallState(refused.Value)
		};
	}

	/// <summary>The forward exit, and on success the rest of <c>do_open</c>.</summary>
	private async ValueTask<Result<DBRef>> OpenBothAsync(AnySharpObject executor,
		IReadOnlyDictionary<string, CallState> args, AnySharpContainer sourceRoom, DBRef? forwardAt, DBRef? backAt,
		List<DBRef> opened, bool quiet)
	{
		var result = await BuildingHelpers.OpenExitAsync(Mediator, RelationshipCycles, Configuration, NotifyService,
			PermissionService, LockService, executor, args["0"].Message, sourceRoom, forwardAt, quiet);
		if (result is not DBRef forward)
		{
			return result;
		}

		opened.Add(forward);
		return await LinkForwardAndOpenBackAsync(executor, args, forward, sourceRoom, backAt, opened, quiet);
	}

	/// <summary>
	/// The rest of <c>do_open</c> once the forward exit exists: link it to <c>links[1]</c>, and on a
	/// destination that took the link, open <c>links[2]</c> back from there to the source room
	/// (<c>create.c:229-236</c>). The return exit pays for itself inside its own <c>do_real_open</c>
	/// (<c>:130</c>), so a builder with one slot left gets the forward exit and is refused the return.
	/// Either way the answer is the forward exit, as it is in Penn.
	/// </summary>
	private async ValueTask<DBRef> LinkForwardAndOpenBackAsync(AnySharpObject executor,
		IReadOnlyDictionary<string, CallState> args, DBRef forward, AnySharpContainer sourceRoom, DBRef? backAt,
		List<DBRef> opened, bool quiet)
	{
		if (BuildingHelpers.Argument(args, "1") is not { } destinationName)
		{
			return forward;
		}

		// Penn keeps an exit it could not link (create.c:167-171), and opens no return exit from a
		// destination that is not an object (:230): LinkOpenedExitAsync has said why.
		if (await BuildingHelpers.LinkOpenedExitAsync(Mediator, NotifyService, PermissionService, AttributeService,
				executor, forward, destinationName.ToPlainText(), quiet) is not AnySharpContainer destination)
		{
			return forward;
		}

		if (BuildingHelpers.Argument(args, "2") is { } returnName
				&& await BuildingHelpers.OpenExitAsync(Mediator, RelationshipCycles, Configuration, NotifyService,
					PermissionService, LockService, executor, returnName, destination, backAt, quiet) is DBRef back)
		{
			opened.Add(back);

			// unparse_dbref(source) (create.c:236) — the bare #N, not the objid.
			await BuildingHelpers.LinkOpenedExitAsync(Mediator, NotifyService, PermissionService, AttributeService,
				executor, back, $"#{sourceRoom.Object().DBRef.Number}", quiet);
		}

		return forward;
	}

	/// <remarks>
	/// PennMUSH <c>cmd_clone</c> (<c>src/cmds.c</c>) is one call to <c>do_clone</c>, which
	/// <see cref="BuildingHelpers.CloneAsync"/> is; <c>clone()</c> reaches the same body.
	/// </remarks>
	[SharpCommand(Name = "@CLONE", Output = CommandOutput.Value, Switches = ["PRESERVE", "INVENTORY", "PARENT"], Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged,
		MinArgs = 1, MaxArgs = 3, ParameterNames = ["object", "name", "dbref"])]
	public async ValueTask<Option<CallState>> Clone(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!await executor.Can(PortalPermission.PlayerCreate))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.Needs(PortalPermission.PlayerCreate));
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches.ToArray();
		var preserve = switches.Contains("PRESERVE");
		var options = new CloneOptions(switches.Contains("INVENTORY"), switches.Contains("PARENT"));

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, args["0"].Message.ToPlainText(), LocateFlags.All,
			async obj => await BuildingHelpers.CloneAsync(parser, Mediator, RelationshipCycles, Configuration, NotifyService,
				PermissionService, LockService, AttributeService, FlagAndPowerService, DidItService,
				EventService, Logger, executor, obj,
				args.TryGetValue("1", out var newName) ? newName.Message : null, preserve,
				BuildingHelpers.Argument(args, "2"), options) switch
			{
				DBRef clone => new CallState(clone.ToString()),
				Error<string> error => new CallState(error.Value)
			}
		);
	}

	[SharpCommand(Name = "@MONIKER", Switches = [], Behavior = CB.Default | CB.EqSplit, MinArgs = 1, MaxArgs = 2, ParameterNames = ["object", "moniker"])]
	public async ValueTask<Option<CallState>> Moniker(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All,
			async obj =>
			{
				if (await PermissionService.Check(executor, Requires.ControlOf(obj)) is PermissionRefusal refused)
				{
					return await NotifyService.PermissionDenied(executor, refused);
				}

				// MONIKER is a wizard's attribute, and whoever controls the object may still set it with this command:
				// PennMUSH writes it as God too.
				if (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1))) is not AnySharpObject god)
					throw new InvalidOperationException("God (#1) must exist.");

				if (!args.ContainsKey("1") || string.IsNullOrWhiteSpace(args["1"].Message.ToPlainText()))
				{
					await AttributeService.SetAttributeAsync(god, obj, "MONIKER", MarkupText.Plain(""));
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.MonikerCleared), executor);
					return CallState.Empty;
				}

				var moniker = args["1"].Message;
				if (moniker.Runs.Length == 0)
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.MonikerNeedsAnsi), executor);
					return CallState.Empty;
				}

				await AttributeService.SetAttributeAsync(god, obj, "MONIKER", moniker);
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.MonikerSet), executor);
				return CallState.Empty;
			}
		);
	}

	[SharpCommand(Name = "@PARENT", Switches = [], Behavior = CB.Default | CB.EqSplit, MinArgs = 1, MaxArgs = 2, ParameterNames = ["object", "parent"])]
	public async ValueTask<Option<CallState>> Parent(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, args["0"].Message.ToPlainText(), LocateFlags.All,
			async target =>
			{
				if (await PermissionService.Check(executor, Requires.ControlOf(target)) is PermissionRefusal refused)
				{
					return await NotifyService.PermissionDenied(executor, refused);
				}

				switch (args)
				{
					case { Count: 1 }:
					case { Count: 2 } when args["1"].Message.ToPlainText()
						.Equals("none", StringComparison.InvariantCultureIgnoreCase):

						return await ObjectRelationshipService.UnsetParent(executor, target, true);
					default:

						return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(
							parser, executor, executor,
							args["1"].Message.ToPlainText(), LocateFlags.All,
							async newParent
								=> await ObjectRelationshipService.SetParent(executor, target, newParent, true));
				}
			}
		);
	}


	/// <remarks>
	/// PennMUSH <c>do_unlink</c> (<c>src/create.c:250-289</c>), which <c>do_link</c> falls back to when
	/// given no destination, so the body lives in <see cref="LinkHelpers.UnlinkAsync"/> and
	/// <c>@link foo=</c> — and <c>link(foo,)</c> — reach it too.
	/// </remarks>
	[SharpCommand(Name = "@UNLINK", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Unlink(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();

		return await LinkHelpers.UnlinkAsync(parser, Mediator, NotifyService, LocateService, PermissionService,
			AttributeService, ConnectionService, executor, targetName) switch
		{
			Success => CallState.Empty,
			Error<string> refused => new CallState(refused.Value)
		};
	}

	/// <summary>
	/// PennMUSH maps @UNRECYCLE onto cmd_undestroy (src/command.c:324), the same handler @UNDESTROY
	/// gets at :319 — the two are one command under two names. <see cref="SharpCommandAttribute"/>
	/// carries no alias field, so the alias is a delegation.
	/// </summary>
	[SharpCommand(Name = "@UNRECYCLE", Switches = [], Behavior = CB.Default | CB.NoGagged, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> UnRecycle(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> await UnDestroy(parser, _2);
}