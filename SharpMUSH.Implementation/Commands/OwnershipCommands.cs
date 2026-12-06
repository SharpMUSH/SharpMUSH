using SharpMUSH.Library.Authorization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "@CHOWN", Switches = ["PRESERVE"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged, MinArgs = 2,
		MaxArgs = 2, ParameterNames = ["object", "player"])]
	public async ValueTask<Option<CallState>> ChangeOwner(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();
		var newOwnerName = args["1"].Message.ToPlainText();
		var preserve = parser.CurrentState.Switches.Contains("PRESERVE");

		// cmd_chown (src/cmds.c:293): an object/attribute pair changes that attribute's owner, as @atrchown.
		if (targetName.Contains('/'))
		{
			return await ChangeAttributeOwner(parser, _2);
		}

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All,
			// do_chown (src/set.c:196-203): the new owner is "me" or any player by name, wherever they are.
			async obj => executor is SharpPlayer self && newOwnerName.Equals("me", StringComparison.OrdinalIgnoreCase)
				? await ChownAsync(executor, obj, self, preserve)
				: await LocateService.LocatePlayerAndNotifyIfInvalidWithCallStateFunction(parser,
					executor, executor, newOwnerName,
					async newOwner => await ChownAsync(executor, obj, newOwner, preserve)));
	}

	/// <summary>
	/// PennMUSH's <c>do_chown</c> (<c>src/set.c:205-239</c>) once both sides are found: a player keeps
	/// itself, <see cref="IObjectRelationshipService.CanChown"/> asks <c>chown_ok</c>, a thing has to be
	/// carried, <c>/preserve</c> is a wizard's, and the new owner needs a quota slot unless it is a Zone
	/// Master. The old owner's slot frees itself: SharpMUSH counts what an owner holds.
	/// </summary>
	private async ValueTask<CallState> ChownAsync(AnySharpObject executor, AnySharpObject obj,
		SharpPlayer newOwner, bool preserve)
	{
		if (obj.IsPlayer && !executor.IsGod())
		{
			return await Refused(nameof(ErrorMessages.Notifications.PlayersAlwaysOwnThemselves));
		}

		if (await ObjectRelationshipService.ChownPermission(executor, obj, newOwner) is PermissionRefusal refusal)
		{
			return await NotifyService.PermissionDenied(executor, refusal);
		}

		if (obj is SharpThing thing && !await executor.IsPriv() && !await executor.CanOver(PortalPermission.ChownSelf, obj)
			&& (await thing.Location.WithCancellation(CancellationToken.None)).Object().DBRef != executor.Object().DBRef)
		{
			return await Refused(nameof(ErrorMessages.Notifications.MustCarryToChown));
		}

		if (preserve && !await executor.CanOver(PortalPermission.ChownAny, obj))
		{
			return await Refused(nameof(ErrorMessages.Notifications.ChownPreserveIsForWizards));
		}

		var receiver = new AnySharpObject(newOwner);
		if (await receiver.IsGuest())
		{
			return await CantReceive(nameof(ErrorMessages.Notifications.GuestCantBuild));
		}

		Func<ValueTask> transfer = async () => await Mediator.Send(new SetObjectOwnerCommand(obj, newOwner));
		if (await receiver.HasFlag("SHARED"))
		{
			await transfer();
		}
		else if (!await BuildingHelpers.WithReceivingQuotaAsync(Mediator, Configuration, newOwner, transfer))
		{
			return await CantReceive(nameof(ErrorMessages.Notifications.BuildingQuotaExhausted));
		}

		if (!preserve)
		{
			await ResetForNewOwnerAsync(obj, newOwner.Object);
		}

		// do_chown (src/set.c:238): every successful @chown says so, QUIET or not.
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.OwnerChanged), executor);
		return true;

		// can_pay_fees (src/predicat.c:435-463) tells the new owner why; do_chown adds a line for whoever
		// gave it, when that is someone else.
		async ValueTask<CallState> CantReceive(string why)
		{
			await NotifyService.NotifyLocalized(newOwner.Object.DBRef, why, executor);
			if (newOwner.Object.DBRef != executor.Object().DBRef)
			{
				await NotifyService.NotifyLocalized(executor,
					nameof(ErrorMessages.Notifications.ChownReceiverHasNoQuota), executor);
			}

			return new CallState(ErrorMessages.Returns.BuildingQuotaExhausted);
		}

		async ValueTask<CallState> Refused(string key)
		{
			await NotifyService.NotifyLocalized(executor, key, executor);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}
	}

	/// <summary>
	/// The non-<c>/preserve</c> half of PennMUSH's <c>chown_object</c> (<c>src/set.c:332-340</c>): the
	/// privilege strip, HALT, and then <c>do_halt</c>, which tells the new owner
	/// <c>Halted: &lt;name&gt;(#&lt;dbref&gt;)</c> unless they are QUIET and wipes what the object had queued.
	/// </summary>
	private async ValueTask ResetForNewOwnerAsync(AnySharpObject obj, SharpObject newOwner)
	{
		await PrivilegeHelpers.ResetForNewOwnerAsync(Mediator, obj);
		await HaltQueuesAsync(obj, newOwner);
	}

	/// <remarks>
	/// PennMUSH <c>do_chzone</c> (<c>src/set.c:373-489</c>), which <c>do_chzoneall</c> calls once per
	/// object (<c>src/wiz.c:1046-1054</c>), so the whole body lives in
	/// <see cref="ZoneHelpers.ChangeZoneAsync"/> and <c>@CHZONEALL</c> reaches it too.
	/// <para><c>MinArgs = 1</c>: an absent or empty right-hand side is <c>none</c>, as it is in
	/// <c>do_chzone</c> (<c>src/set.c:384</c>).</para>
	/// </remarks>
	[SharpCommand(Name = "@CHZONE", Switches = ["PRESERVE", "ADD", "REMOVE"], Behavior = CB.Default | CB.EqSplit | CB.NoGagged,
		MinArgs = 1, MaxArgs = 2, ParameterNames = ["object", "zone"])]
	public async ValueTask<Option<CallState>> ChangeZone(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var targetName = args["0"].Message.ToPlainText();
		var zoneName = args.TryGetValue("1", out var zoneArg) ? zoneArg.Message.ToPlainText() : string.Empty;
		var preserve = parser.CurrentState.Switches.Contains("PRESERVE");
		var add = parser.CurrentState.Switches.Contains("ADD");
		var remove = parser.CurrentState.Switches.Contains("REMOVE");
		if (add && remove)
		{
			return await NotifyService.NotifyAndReturn(executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.TooManySwitches, notifyMessage: ErrorMessages.Notifications.ChzoneAddOrRemove,
				shouldNotify: true);
		}

		if (add || remove)
		{
			if (zoneName.Length == 0 || zoneName.Equals("none", StringComparison.InvariantCultureIgnoreCase))
			{
				return await NotifyService.NotifyAndReturn(executor.Object().DBRef,
					errorReturn: ErrorMessages.Returns.NoMatch, notifyMessage: ErrorMessages.Notifications.ChzoneNameTheZone,
					shouldNotify: true);
			}

			// The object is matched as @chzone matches it, the zone as @chzone matches it.
			return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
				executor, executor, targetName, LocateFlags.All | LocateFlags.OnlyMatchObjectsInLookerLocation,
				async obj => await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
					executor, executor, zoneName, LocateFlags.All,
					async zoneObj => Reported(add
						? await ZoneHelpers.AddZoneAsync(parser, Mediator, RelationshipCycles, NotifyService, PermissionService,
							LockService, DidItService, ObjectRelationshipService, Configuration, ConnectionService,
							executor, obj, zoneObj, preserve, noisy: true)
						: await ZoneHelpers.RemoveZoneAsync(Mediator, NotifyService, PermissionService, executor, obj, zoneObj,
							noisy: true))));
		}


		// set.c:380: MAT_NEARBY for the object, which is MAT_EVERYTHING plus MAT_NEAR — you re-zone what
		// is in front of you, not anything you can name. The zone below stays MAT_EVERYTHING (:386).
		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, targetName, LocateFlags.All | LocateFlags.OnlyMatchObjectsInLookerLocation,
			async obj => zoneName.Length == 0 || zoneName.Equals("none", StringComparison.InvariantCultureIgnoreCase)
				? Reported(await ChangeZoneAsync(parser, executor, obj, new AnyOptionalSharpObject(new None()), preserve,
					noisy: true))
				: await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
					executor, executor, zoneName, LocateFlags.All,
					async zoneObj => Reported(await ChangeZoneAsync(parser, executor, obj,
						new AnyOptionalSharpObject(zoneObj), preserve, noisy: true)))
		);
	}

	/// <summary>Binds this command instance's services to <see cref="ZoneHelpers.ChangeZoneAsync"/>.</summary>
	private ValueTask<Result<Success>> ChangeZoneAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject target, AnyOptionalSharpObject zone, bool preserve, bool noisy)
		=> ZoneHelpers.ChangeZoneAsync(parser, Mediator, RelationshipCycles, NotifyService, PermissionService, LockService,
			DidItService, ObjectRelationshipService, Configuration, ConnectionService, executor, target, zone, preserve,
			noisy);

	/// <summary>
	/// <c>do_chzone</c> reports its own refusals and returns 0; the command turns that into the error
	/// return softcode sees.
	/// </summary>
	private static CallState Reported(Result<Success> changed)
		=> changed switch
		{
			Success => CallState.Empty,
			Error<string> refused => new CallState(refused.Value)
		};

	[SharpCommand(Name = "@CHOWNALL", Switches = ["PRESERVE", "THINGS", "ROOMS", "EXITS"],
		Behavior = CB.Default | CB.EqSplit, CommandLock = "PERM^game.chown.any", MinArgs = 1, MaxArgs = 2, ParameterNames = ["old-owner", "new-owner"])]
	public async ValueTask<Option<CallState>> Chown(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var args = parser.CurrentState.ArgumentList;
		var preserve = switches.Contains("PRESERVE");

		if (await RejectIfTooFewArguments(parser, 1, executor,
				nameof(ErrorMessages.Notifications.ChownAllUsage), ErrorMessages.Returns.InvalidArguments) is { } usage)
		{
			return usage;
		}

		var playerArg = args["0"].Message.ToPlainText();
		return await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, playerArg) switch
		{
			AnySharpObject and SharpPlayer oldOwner => await ChownAllFromAsync(parser, executor, oldOwner, switches, args,
				preserve),
			AnySharpObject => throw new InvalidOperationException("A player lookup found something that is not a player."),
			Error<CallState> error => error.Value
		};
	}

	private async ValueTask<Option<CallState>> ChownAllFromAsync(IMUSHCodeParser parser, AnySharpObject executor,
		SharpPlayer oldOwner, IEnumerable<string> switches, ArgumentList args, bool preserve)
	{
		var newOwner = executor;
		if (args.Count > 1)
		{
			var newOwnerArg = args["1"].Message.ToPlainText();
			switch (await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, newOwnerArg))
			{
				case AnySharpObject found:
					newOwner = found;
					break;
				case Error<CallState> error:
					return error.Value;
			}
		}

		// The command lock asked for game.chown.any at no rank; a reach is judged against both owners here.
		if (!await executor.CanOver(PortalPermission.ChownAny, new AnySharpObject(oldOwner)))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.NotControlled(new AnySharpObject(oldOwner), PortalPermission.ChownAny));
		if (!await executor.CanOver(PortalPermission.ChownAny, newOwner))
			return await NotifyService.PermissionDenied(executor, PermissionRefusal.NotControlled(newOwner, PortalPermission.ChownAny));

		var chownThings = switches.Contains("THINGS") || (!switches.Contains("ROOMS") && !switches.Contains("EXITS"));
		var chownRooms = switches.Contains("ROOMS") || (!switches.Contains("THINGS") && !switches.Contains("EXITS"));
		var chownExits = switches.Contains("EXITS") || (!switches.Contains("THINGS") && !switches.Contains("ROOMS"));

		// The old owner's objects of the chosen types, from the owner index in ascending dbref order rather
		// than a world scan. Read before anything is chowned, since each chown rewrites that index; each
		// object's owner is asked again when its turn comes, as the scan asked it then.
		var types = new List<string>(3);
		if (chownThings) types.Add("THING");
		if (chownRooms) types.Add("ROOM");
		if (chownExits) types.Add("EXIT");
		var candidates = await Mediator.CreateStream(new GetFilteredObjectsQuery(new ObjectSearchFilter
		{
			Owner = oldOwner.Object.DBRef,
			Types = [.. types]
		}))
			.Select(found => found.DBRef)
			.ToArrayAsync();
		var count = 0;

		foreach (var candidate in candidates)
		{
			if (await Mediator.Send(new GetObjectNodeQuery(candidate)) is not AnySharpObject obj)
			{
				continue;
			}

			var objOwner = await obj.Object().Owner.WithCancellation(CancellationToken.None);

			if (objOwner.Object.DBRef.Number != oldOwner.Object.DBRef.Number)
			{
				continue;
			}

			var shouldChown = (chownThings && obj.IsThing) ||
												(chownRooms && obj.IsRoom) ||
												(chownExits && obj.IsExit);

			if (!shouldChown)
			{
				continue;
			}

			if (newOwner is not SharpPlayer newOwnerPlayer)
			{
				throw new InvalidOperationException("Objects are owned by players.");
			}

			await Mediator.Send(new SetObjectOwnerCommand(obj, newOwnerPlayer));
			count++;

			if (!preserve && !obj.IsPlayer)
			{
				await ResetForNewOwnerAsync(obj, newOwnerPlayer.Object);
			}
		}

		// do_chownall: `notify_format(player, T("Ownership changed for %d objects."), count)` (src/wiz.c:1002),
		// to the executor alone, whatever the count.
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ChownAllCompleteFormat), executor, count);

		return CallState.Empty;
	}

	/// <remarks>
	/// PennMUSH <c>do_chzoneall</c> (<c>src/wiz.c:1015-1056</c>) matches the owner and the zone once,
	/// then calls <c>do_chzone</c> per object with <c>noisy</c> off — "This keeps consistency on things
	/// like flag resetting, etc...". <see cref="ZoneHelpers.ChangeZoneAsync"/> is that call, so the
	/// destination's <c>@lock/chzone</c>, the cycle walk, <c>check_zone_lock</c>'s default lock and the
	/// already-in-that-zone skip all apply here as they do to <c>@CHZONE</c>.
	/// </remarks>
	[SharpCommand(Name = "@CHZONEALL", Switches = ["PRESERVE"], Behavior = CB.Default | CB.EqSplit, CommandLock = "FLAG^WIZARD",
		MinArgs = 1, MaxArgs = 2, ParameterNames = ["old-zone", "new-zone"])]
	public async ValueTask<Option<CallState>> ChangeZoneAll(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (await RejectIfTooFewArguments(parser, _2) is { } tooFewArguments) return tooFewArguments;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var playerName = args["0"].Message.ToPlainText();
		var zoneName = args.TryGetValue("1", out var zoneArg) ? zoneArg.Message.ToPlainText() : string.Empty;
		var preserve = parser.CurrentState.Switches.Contains("PRESERVE");

		// A player by name, so MAT_PMATCH: MAT_EVERYTHING carries MAT_PLAYER, which only answers to a
		// leading '*'.
		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, playerName,
			LocateFlags.All | LocateFlags.MatchOptionalWildCardForPlayerName,
			async player =>
			{
				if (!player.IsPlayer)
				{
					return await NotifyService.NotifyAndReturn(
						executor.Object().DBRef,
						errorReturn: ErrorMessages.Returns.InvalidPlayer,
						notifyMessage: ErrorMessages.Notifications.MustBePlayer,
						shouldNotify: true);
				}

				// wiz.c:1032-1035: unlike @CHZONE, an empty right-hand side here is a usage error and not
				// "none" — only the literal word unzones.
				if (zoneName.Length == 0)
				{
					return await NotifyService.NotifyAndReturn(
						executor.Object().DBRef,
						errorReturn: ErrorMessages.Returns.MissingArguments,
						notifyMessage: ErrorMessages.Notifications.NoZoneSpecified,
						shouldNotify: true);
				}

				if (zoneName.Equals("none", StringComparison.InvariantCultureIgnoreCase))
				{
					return await ReZoneOwnedAsync(parser, executor, player, new AnyOptionalSharpObject(new None()),
						preserve);
				}

				return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
					executor, executor, zoneName, LocateFlags.All,
					async zoneObj => await ReZoneOwnedAsync(parser, executor, player,
						new AnyOptionalSharpObject(zoneObj), preserve)
				);
			}
		);
	}

	/// <summary>
	/// <c>do_chzoneall</c>'s loop (<c>src/wiz.c:1046-1055</c>): every object the owner owns goes through
	/// <c>do_chzone</c>, and the count is how many of those returned 1.
	/// </summary>
	private async ValueTask<CallState> ReZoneOwnedAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject owner, AnyOptionalSharpObject zone, bool preserve)
	{
		var count = 0;

		// From the owner index in ascending dbref order rather than a world scan, read before any zone
		// changes (do_chzone can reset flags and run softcode); each owner is asked again in turn.
		var candidates = await Mediator.CreateStream(new GetFilteredObjectsQuery(
				new ObjectSearchFilter { Owner = owner.Object().DBRef }))
			.Select(found => found.DBRef)
			.ToArrayAsync();
		foreach (var candidate in candidates)
		{
			if (await Mediator.Send(new GetObjectNodeQuery(candidate)) is not AnySharpObject obj)
			{
				continue;
			}

			var objOwner = await obj.Object().Owner.WithCancellation(CancellationToken.None);
			if (objOwner.Object.DBRef.Number != owner.Object().DBRef.Number)
			{
				continue;
			}

			if (await ChangeZoneAsync(parser, executor, obj, zone, preserve, noisy: false) is Success)
			{
				count++;
			}
		}

		await NotifyService.NotifyLocalized(executor,
			nameof(ErrorMessages.Notifications.ZoneChangedForObjectsFormat), executor, count);
		return CallState.Empty;
	}
}
