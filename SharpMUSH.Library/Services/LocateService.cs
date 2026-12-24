using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Services;

public class LocateService(
	IMediator mediator,
	INotifyService notifyService,
	IPermissionService permissionService,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	IConnectionService? connectionService = null,
	Tags.ObjectTagRegistry? tags = null) : ILocateService
{
	/// <summary>
	/// What PennMUSH's <c>match_result_internal</c> keeps in locals and its macros mutate in place.
	/// The C macros are textually inlined, so their <c>continue</c>/<c>break</c> reach the caller's
	/// loop; carrying that across as a control-flow token and a six-tuple only ever encoded
	/// "keep going" and "stop", so <see cref="Done"/> is the whole of it.
	///
	/// It also holds the search's invariants, which is the other half of what those locals are:
	/// <c>flags</c>, <c>type</c> and <c>abs</c> are read once per candidate and never change, so
	/// deriving them per candidate meant re-running a <see cref="Regex"/> and four
	/// <see cref="Enum.HasFlag"/> tests down a hot loop.
	/// </summary>
	internal sealed class MatchState(LocateFlags flags, Option<DBRef> absolute, int final)
	{
		/// <summary>match.c's <c>flags</c>, after <c>parse_english</c> has had its say.</summary>
		public LocateFlags Flags { get; } = flags;

		/// <summary>match.c's <c>type</c>. Derived from <see cref="Flags"/> exactly once.</summary>
		public SharpObjectTypes Preferred { get; } = PreferredTypes(flags);

		/// <summary>match.c's <c>abs</c> — <c>parse_objid(xname)</c>, before english matching.</summary>
		public Option<DBRef> Absolute { get; } = absolute;

		/// <summary>The N of an English ordinal match; 0 when the search is not one.</summary>
		public int Final { get; } = final;

		/// <summary>match.c's <c>bestmatch</c>.</summary>
		public AnyOptionalSharpObjectOrError Best { get; set; } = new None();

		/// <summary>match.c's <c>curr</c> — how many candidates have matched.</summary>
		public int Count { get; set; }

		/// <summary>How many of those were of the preferred type. Exactly one breaks a tie.</summary>
		public int RightType { get; set; }

		/// <summary>Whether any match so far was exact, which retires the partial ones.</summary>
		public bool Exact { get; set; }

		/// <summary>The Nth item of an ordinal search has been found; every remaining scope is skipped.</summary>
		public bool Done { get; set; }

		/// <summary>
		/// match.c's <c>nocontrol</c>: something answered to the name and was dropped only because
		/// <c>MAT_CONTROL</c> was set and the executor does not control it. It does not change what is
		/// returned — the search still fails — it changes what the noisy path *says*, since "I can't see
		/// that here" is a lie when the object is right there and the answer is that it isn't yours.
		/// </summary>
		public bool NoControl { get; set; }
	}

	// Notify's sender is nullable, and a locate need not have a caller — a system-originated one has none.
	private static AnySharpObject? Sender(AnyOptionalSharpObject caller)
		=> caller is AnySharpObject found ? found : null;

	/// <summary>Whoever set off the code <paramref name="parser"/> runs; null when it runs none.</summary>
	private static DBRef? EnactorOf(IMUSHCodeParser parser)
		=> parser.State is { IsEmpty: false } && parser.CurrentState is { } state ? state.Enactor : null;

	/// <summary>What a failed noisy locate tells the executor. match.c picks between exactly these three.</summary>
	private static string LocateNotifyMessage(AnyOptionalSharpObjectOrError loc, bool noControl)
		=> loc switch
		{
			Error<string> { Value: var e } when e == ErrorMessages.Returns.AmbiguousMatch
				=> ErrorMessages.Notifications.AmbiguousMatch,
			_ when noControl => ErrorMessages.Notifications.PermissionDeniedNotControlledMatch,
			// Anything else that arrived as an error carries its own wording (the looker gate, say).
			Error<string> { Value: var e } when e != ErrorMessages.Returns.CantSeeThat => e,
			// match.c's remaining arm is "I can't see that here." for a plain miss as much as for a
			// candidate that could not be seen. Notifications.NoMatch ("I don't see that here.") is
			// do_look's string, not match_result_internal's.
			_ => ErrorMessages.Notifications.CantSeeThat
		};

	public async ValueTask<AnyOptionalSharpObjectOrError> LocateAndNotifyIfInvalid(IMUSHCodeParser parser,
		AnySharpObject looker, AnySharpObject executor, string name, LocateFlags flags)
	{
		var (loc, noControl) = await LocateWithDiagnosis(parser, looker, executor, name, flags);
		if (!loc.IsValid())
		{
			var caller = await parser.CurrentState.CallerObject(mediator);
			await notifyService.Notify(executor, LocateNotifyMessage(loc, noControl), Sender(caller));
		}

		return loc;
	}

	public async ValueTask<AnyOptionalSharpObjectOrError> Locate(
		IMUSHCodeParser parser,
		AnySharpObject looker,
		AnySharpObject executor,
		string name,
		LocateFlags flags)
		=> (await LocateWithDiagnosis(parser, looker, executor, name, flags)).Result;

	/// <summary>
	/// Everything that is not a place to look, and so does not count as having named a scope.
	///
	/// match_result takes the preferred <c>type</c> as a parameter *separate* from <c>flags</c>, and
	/// fun_locate's injection tests only <c>match_flags &amp; ~(MAT_CHECK_KEYS | MAT_TYPE | MAT_EXACT |
	/// MAT_CONTROL)</c> — so a bare type preference leaves match_flags empty and the default set is
	/// injected. SharpMUSH folds the type into the same word, which is why the type bits have to be
	/// named here: without them `LocateFlags.PlayersPreference` alone reads as a scope, suppresses the
	/// injection, and leaves a search with nowhere to look that can only ever return nothing.
	///
	/// <c>MAT_NEAR</c> and <c>MAT_CONTENTS</c> are here for the same reason and are the same kind of
	/// thing — filters over whatever the scopes turn up. No fun_locate switch sets either, so Penn's
	/// four-bit test never had to name them; SharpMUSH's internal callers pass them bare, and a filter
	/// that suppressed the injection left those searches with nowhere to look at all.
	/// </summary>
	private const LocateFlags NonScopeFlags =
		// match.c's four modifiers.
		LocateFlags.PreferLockPass | LocateFlags.OnlyMatchTypePreference | LocateFlags.NoPartialMatches |
		LocateFlags.OnlyMatchLookerControlledObjects | LocateFlags.ReadControlSuffices |
		// MAT_NEAR and MAT_CONTENTS, which narrow a scope rather than naming one.
		LocateFlags.OnlyMatchObjectsInLookerLocation | LocateFlags.OnlyMatchObjectsInLookerInventory |
		// The `type` parameter, which is not part of match_flags at all.
		LocateFlags.NoTypePreference | LocateFlags.PlayersPreference | LocateFlags.RoomsPreference |
		LocateFlags.ThingsPreference | LocateFlags.ExitsPreference |
		// SharpMUSH's own, and MAT_LAST, which fun_locate applies at the call rather than in match_flags.
		LocateFlags.UseLastIfAmbiguous | LocateFlags.MatchAccountHolders;

	/// <summary>
	/// fun_locate's default-scope injection: with no scope named there is nowhere to search, so the
	/// default set is supplied. The old test asked whether four unrelated flags were absent, which is a
	/// different question and fired even when a scope had been named.
	/// </summary>
	/// <remarks>
	/// Public because ordering matters and fun_locate has it one way round: it injects <em>before</em>
	/// applying <see cref="LookerRelativeScopes"/> (fundb.c), so a flags string naming no scope — <c>N</c>
	/// is one — still acquires MAT_NEIGHBOR and friends and still has to clear the gate. Gating on the
	/// flags as typed reads no relative-scope bit and waves the call through, which is a permission
	/// bypass rather than a missed search. Callers that gate must resolve first, with this.
	/// </remarks>
	public static LocateFlags ApplyDefaultScopes(LocateFlags flags)
		=> (flags & ~NonScopeFlags) == 0
			? flags | LocateFlags.All | LocateFlags.MatchAgainstLookerLocationName | LocateFlags.ExitsInsideOfLooker
			: flags;

	/// <summary>
	/// The scopes that make a search depend on where the looker stands. <c>fun_locate</c> gates on
	/// exactly this set (fundb.c: <c>MAT_NEIGHBOR | MAT_CONTAINER | MAT_POSSESSION | MAT_HERE |
	/// MAT_EXIT | MAT_CARRIED_EXIT</c>) and is the only caller that does: it asks it of
	/// <c>executor</c> against <c>looker</c>, while passing <c>looker</c> as the match subject, so the
	/// two cannot be folded into one call. It is public for that one caller.
	/// </summary>
	public const LocateFlags LookerRelativeScopes =
		LocateFlags.MatchObjectsInLookerLocation | LocateFlags.MatchAgainstLookerLocationName |
		LocateFlags.MatchObjectsInLookerInventory | LocateFlags.MatchHereForLookerLocation |
		LocateFlags.ExitsInTheRoomOfLooker | LocateFlags.ExitsInsideOfLooker;

	/// <summary>
	/// <see cref="Locate"/>, plus the one thing a caller cannot read off its answer: whether the search
	/// came up empty because a candidate was refused for control. Only the noisy entry points want it,
	/// and it stays off the public surface because it changes nothing about what is found.
	/// </summary>
	private async ValueTask<(AnyOptionalSharpObjectOrError Result, bool NoControl)> LocateWithDiagnosis(
		IMUSHCodeParser parser,
		AnySharpObject looker,
		AnySharpObject executor,
		string name,
		LocateFlags flags)
	{
		flags = ApplyDefaultScopes(flags);

		// No gate here. match_result_relative(who, where, ...) goes straight to match_result_internal
		// (match.c:314-325), and the only permission questions inside are can_interact per candidate and
		// `nearby || controls` under MAT_NEAR (match.c:399, :417). The relative-scope gate that used to
		// stand here is fun_locate's, and it stays in fun_locate: on every other caller it refused
		// searches PennMUSH performs — a Long_Fingers mortal's possessive GET (#1222, #1215) and
		// `@oemit <room>/<list>`, which drops the recipient without a word. findable(), which had no
		// permission check of its own, now asks fun_findable's (fundb.c:1447-1449).
		//
		// match.c parses `abs` once, from the name as typed and before english matching. It is asked for
		// three times over a search — here, in the dbref scope, and once per candidate — and every one
		// of those was re-running the same GeneratedRegex over the same string.
		var absolute = HelperFunctions.ParseDbRef(name);

		// An account's holder is not an object: only a search that asks for holders finds one, and it is found by its
		// reference alone, never by name or from where the looker stands.
		if (absolute is DBRef reference && reference.IsAccountHolder())
		{
			if (!flags.HasFlag(LocateFlags.MatchAccountHolders)
				|| await mediator.Send(new GetAccountHolderQuery(reference)) is not SharpAccountHolder holder)
				return (new AnyOptionalSharpObjectOrError(new None()), false);
			var account = new AnySharpObject(holder);
			return !flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects) || await MatchControls(flags, executor, account)
				? (new AnyOptionalSharpObjectOrError(account), false)
				: (new AnyOptionalSharpObjectOrError(new None()), true);
		}

		// RhostMUSH's #tag is a dbref by another name, wherever a dbref would match.
		if (absolute.IsNone() && await TaggedAsync(executor, name) is DBRef tagged)
		{
			absolute = tagged;
		}

		// And that is the whole of it. match_result_internal asks exactly one permission question of a
		// candidate — can_interact(match, who, INTERACT_MATCH), which MatchList does per candidate — and
		// there is no Can_Examine, DarkLegal or INTERACT_SEE anywhere in match.c. That block belongs to
		// fun_locate, which applies it to what match_result hands back; it lives in Functions.Locate now.
		// Having it here put fun_locate's filter on every caller, so commands rejected objects PennMUSH
		// resolves and reported them as "I can't see that here" rather than as a suppressed match.
		return await LocateMatch(executor, looker, EnactorOf(parser), flags, name, absolute);
	}

	private async ValueTask<Found<DBRef>> TaggedAsync(AnySharpObject executor, string name)
	{
		if (tags is null || name.Length < 2 || name[0] != '#' || !Tags.ObjectTagRegistry.ValidName(name[1..]))
		{
			return new NotFound();
		}

		var owner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
		return await tags.ResolveAsync(name[1..], owner.Object.DBRef);
	}

	// PennMUSH's match_result_internal has one object; SharpMUSH splits it. `executor` is match.c's
	// `who` — the permission subject every Controls/CanInteract/Nearby/Long_Fingers question is asked
	// of. `looker` is its `where` — the search origin, whose surroundings are walked and whose "me"
	// and "here" these are.
	//
	// None of the special-case blocks fails the search. match.c returns on a control *pass* and
	// otherwise sets nocontrol and falls through to normal matching, so "me" with MAT_CONTROL over an
	// object you do not control is not an error — it is a search that carries on and reports
	// "Permission denied." if it finds nothing else.
	private async ValueTask<(AnyOptionalSharpObjectOrError Match, bool NoControl)> LocateMatch(
		AnySharpObject executor,
		AnySharpObject looker,
		DBRef? enactor,
		LocateFlags flags,
		string name,
		Option<DBRef> absolute)
	{
		var preferred = PreferredTypes(flags);
		var noControl = false;

		// match.c: match_player answering AMBIGUOUS leaves bestmatch AMBIGUOUS, which only an object
		// matched by name afterwards replaces.
		var playerAmbiguous = false;

		// match.c: loc = where for a room, Source(where) for an exit — the room it sits in, not where it
		// leads — and Location(where) otherwise. FriendlyWhereIs is all three. Read only when a scope
		// needs it: a "#dbref" or "me" match, the common case in softcode, answers without it.
		AnySharpContainer? location = null;
		async ValueTask<AnySharpContainer> Location() => location ??= await FriendlyWhereIs(looker);

		// MATCH_CONTENTS: under MAT_CONTENTS a candidate has to be in the looker's own contents.
		async ValueTask<bool> InLookerContents(AnySharpObject candidate)
			=> !flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerInventory)
				 || (await FriendlyWhereIs(candidate)).Object().DBRef == looker.Object().DBRef;

		// "me"
		if (TypeAllows(preferred, flags, TypeOf(looker))
				&& flags.HasFlag(LocateFlags.MatchMeForLooker)
				&& !flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerInventory)
				&& name.Equals("me", StringComparison.OrdinalIgnoreCase)
				&& await permissionService.CanInteract(executor, looker, MatchInteraction(flags)))
		{
			if (!flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects)
					|| await MatchControls(flags, executor, looker))
			{
				return (looker.WithNoneOption().WithErrorOption(), noControl);
			}

			noControl = true;
		}

		// "here" — match.c takes Location(where), and NOTHING when where is itself a room, so a room
		// looking for "here" falls through to normal matching rather than answering with itself.
		if (!looker.IsRoom
				&& flags.HasFlag(LocateFlags.MatchHereForLookerLocation)
				&& !flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerInventory)
				&& name.Equals("here", StringComparison.OrdinalIgnoreCase)
				&& await Location() is var here
				&& TypeAllows(preferred, flags, TypeOf(here.WithExitOption()))
				&& await permissionService.CanInteract(executor, here.WithExitOption(), MatchInteraction(flags)))
		{
			if (!flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects)
					|| await MatchControls(flags, executor, here.WithExitOption()))
			{
				return (here.WithExitOption().WithNoneOption().WithErrorOption(), noControl);
			}

			noControl = true;
		}

		// "*<player>" under MAT_PLAYER, or any name at all under MAT_PMATCH.
		if ((flags.HasFlag(LocateFlags.MatchOptionalWildCardForPlayerName)
				 || (flags.HasFlag(LocateFlags.MatchWildCardForPlayerName) && name.StartsWith('*')))
				&& TypeAllows(preferred, flags, SharpObjectTypes.Player))
		{
			// match.c match_player: one leading '*' and any spaces after it are dropped, lookup_player
			// takes the rest whole, and a miss falls back to the connected players the looker can see —
			// unless the search is MAT_EXACT.
			var playerName = (name.StartsWith('*') ? name[1..] : name).TrimStart();
			var found = await LookupPlayer(playerName);

			if (found is null && !flags.HasFlag(LocateFlags.NoPartialMatches))
			{
				switch (await VisibleShortPage(executor, playerName))
				{
					case AnySharpObject online:
						found = online;
						break;
					case Error<string>:
						playerAmbiguous = true;
						break;
				}
			}

			if (found is not null)
			{
				if (await permissionService.CanInteract(executor, found, MatchInteraction(flags))
						&& await InLookerContents(found)
						&& (!flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerLocation)
								|| await executor.HasLongFingers()
								|| await Nearby(executor, found)
								|| await permissionService.Controls(executor, found)))
				{
					if (!flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects)
							|| await MatchControls(flags, executor, found))
					{
						return (found.WithNoneOption().WithErrorOption(), noControl);
					}

					noControl = true;
				}
			}
		}

		// "#<dbref>"
		if (absolute.TryGetValue(out var reference) && flags.HasFlag(LocateFlags.AbsoluteMatch)
				&& await mediator.Send(new GetObjectNodeQuery(reference)) is AnySharpObject known)
		{
			// Whoever set the executor's code off is there for it in every reality: a game's own commands answer a
			// ghost that the object they are on does not perceive.
			if ((await permissionService.CanInteract(executor, known, MatchInteraction(flags)) || known.Object().DBRef.Equals(enactor))
					&& TypeAllows(preferred, flags, TypeOf(known))
					&& await InLookerContents(known)
					&& (!flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerLocation)
							|| await executor.HasLongFingers()
							|| await Nearby(executor, known)
							|| await permissionService.Controls(executor, known)))
			{
				// MATCH_CONTROLS is per candidate — the object that matched, never the search origin.
				if (!flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects)
						|| await MatchControls(flags, executor, known))
				{
					return (known.WithNoneOption().WithErrorOption(), noControl);
				}

				noControl = true;
			}
		}

		var final = 0;
		if (flags.HasFlag(LocateFlags.EnglishStyleMatching))
		{
			(name, flags, final) = EnglishMatcher.Parse(name, flags);
		}

		var state = new MatchState(flags, absolute, final) { NoControl = noControl };
		await MatchList(state, Candidates(looker, await Location(), state), executor, name);

		// match.c: a `final` search that never reached the Nth item leaves bestmatch NOTHING, and
		// ambiguity is only ever considered for a non-ordinal search that matched more than once.
		if (state.Best.IsNone)
		{
			if (playerAmbiguous) return (new Error<string>(ErrorMessages.Returns.AmbiguousMatch), state.NoControl);

			return (new None(), state.NoControl);
		}

		if (state.Final == 0
				&& state.Count > 1
				&& state.RightType != 1
				&& !flags.HasFlag(LocateFlags.UseLastIfAmbiguous))
		{
			return (new Error<string>(ErrorMessages.Returns.AmbiguousMatch), state.NoControl);
		}

		return (state.Best, state.NoControl);
	}

	/// <summary>
	/// plyrlist.c <c>lookup_player</c> (:163): a <c>#dbref</c> or objid that names a player, and
	/// otherwise the exact name or alias with one leading <c>*</c> dropped.
	/// </summary>
	private async ValueTask<AnySharpObject?> LookupPlayer(string name)
	{
		if (name.Length == 0) return null;

		if (name[0] == '#')
		{
			if (DBRef.TryParse(name, out var dbref) && dbref is { } reference
					&& await mediator.Send(new GetObjectNodeQuery(reference)) is AnySharpObject known
					&& known.IsPlayer)
			{
				return known;
			}

			return null;
		}

		var lookup = name[0] == '*' ? name[1..] : name;
		if (lookup.Length == 0) return null;

		var player = await mediator.CreateStream(new GetPlayerQuery(lookup)).FirstOrDefaultAsync();
		if (player is null) return null;

		return new AnySharpObject(player);
	}

	/// <summary>
	/// bsd.c <c>visible_short_page</c> (:6416) over <c>short_page</c> (:6376): the one connected player
	/// whose name starts with <paramref name="name"/>, case-insensitively. A whole-name match wins
	/// outright; two different prefix matches are ambiguous. A looker without See_All does not find a
	/// DARK player, nor one whose connections are all hidden unless they are nearby.
	/// </summary>
	private async ValueTask<AnyOptionalSharpObjectOrError> VisibleShortPage(AnySharpObject who, string name)
	{
		if (connectionService is null || name.Length == 0) return new None();

		var count = 0;
		AnySharpObject? match = null;
		DBRef? previous = null;

		await foreach (var connection in connectionService.GetAll())
		{
			// short_page walks connected descriptors only: a socket at the connect screen is nobody.
			if (connection.State is not IConnectionService.ConnectionState.LoggedIn || connection.Ref is null)
			{
				continue;
			}

			if (await mediator.Send(new GetObjectNodeQuery(connection.Ref.Value)) is not AnySharpObject player)
			{
				continue;
			}

			var playerName = player.Object().Name;
			if (!playerName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			if (playerName.Equals(name, StringComparison.OrdinalIgnoreCase))
			{
				match = player;
				count = 1;
				break;
			}

			// short_page compares against the previous match, not a set of them.
			if (previous is null || !connection.Ref.Value.Equals(previous.Value))
			{
				previous = connection.Ref.Value;
				match = player;
				count++;
			}
		}

		if (count > 1) return new Error<string>(ErrorMessages.Returns.AmbiguousMatch);
		if (count == 0 || match is null) return new None();
		if (await who.IsSee_All()) return match.WithNoneOption().WithErrorOption();

		if (await match.IsDark()
				|| (await Hidden(connectionService, match.Object().DBRef) && !await Nearby(who, match)))
		{
			return new None();
		}

		return match.WithNoneOption().WithErrorOption();
	}

	/// <summary>bsd.c <c>hidden</c>: connected, and every one of the player's connections is hidden.</summary>
	private static async ValueTask<bool> Hidden(IConnectionService connections, DBRef player)
	{
		var any = false;
		await foreach (var connection in connections.Get(player))
		{
			if (!connection.IsHidden) return false;
			any = true;
		}

		return any;
	}

	/// <summary>
	/// match.c's <c>MATCH_TYPE</c>, whose third state is the point: a wrong-type object is only rejected
	/// under <c>MAT_TYPE</c>, and is otherwise still matchable and merely loses in ChooseThing.
	///
	/// The first arm is not redundant. PennMUSH's <c>NOTYPE</c> is <c>0xFFFF</c> — every bit set, so
	/// <c>type &amp; Typeof(match)</c> is truthy for anything and a search with no preference matches
	/// everything even under <c>MAT_TYPE</c>. <see cref="SharpObjectTypes.None"/> is that same sentinel
	/// spelt as zero, which masks to the exact opposite answer and has to be named.
	/// </summary>
	private static bool TypeAllows(SharpObjectTypes preferred, LocateFlags flags, SharpObjectTypes actual)
		=> preferred == SharpObjectTypes.None
			 || (preferred & actual) != SharpObjectTypes.None
			 || !flags.HasFlag(LocateFlags.OnlyMatchTypePreference);

	/// <summary>
	/// Every place a name may be found, in match.c's order, as one lazy stream. Each scope is gated on
	/// the flag that says *where to look*; a type preference says what to prefer once looked, and is no
	/// longer spelt with the same bits. Laziness is what MATCH_LIST's opening <c>if (done) break</c>
	/// buys: <see cref="MatchList"/> stops enumerating on the Nth ordinal match, so a scope past it is
	/// never queried.
	/// </summary>
	private async IAsyncEnumerable<AnySharpObject> Candidates(
		AnySharpObject looker,
		AnySharpContainer location,
		MatchState state)
	{
		var flags = state.Flags;
		var reader = new ContentsReader(mediator);
		var sameSpot = location.Object().DBRef == looker.Object().DBRef;
		var contentsOnly = flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerInventory);

		// Exits are only walked when they are a preferred type, or when nothing is being filtered by
		// type at all — match.c's `(type & TYPE_EXIT) || !(flags & MAT_TYPE)`, which wraps both exit
		// scopes and neither of the others.
		var walksExits = TypeAllows(state.Preferred, flags, SharpObjectTypes.Exit);

		// MAT_POSSESSION — the looker's own contents.
		if (flags.HasFlag(LocateFlags.MatchObjectsInLookerInventory)
				&& looker.AsOptionalContainer is AnySharpContainer carrier)
		{
			foreach (var candidate in ContentsOf(await reader.Of(carrier))) yield return candidate;
		}

		// MAT_NEIGHBOR — what is in the room with the looker.
		if (flags.HasFlag(LocateFlags.MatchObjectsInLookerLocation) && !contentsOnly && !sameSpot)
		{
			foreach (var candidate in ContentsOf(await reader.Of(location))) yield return candidate;
		}

		// MAT_EXIT, and note the order: the zone master room and the master room are searched *before*
		// the looker's own room, not after.
		if (walksExits && flags.HasFlag(LocateFlags.ExitsInTheRoomOfLooker) && location.IsRoom)
		{
			var remote = !flags.HasFlag(LocateFlags.OnlyMatchObjectsInLookerLocation) && !contentsOnly;

			// MAT_REMOTES — the Zone Master Room's exits.
			if (flags.HasFlag(LocateFlags.MatchRemoteContents) && remote)
			{
				// A room in several zones offers the exits of each zone master room.
				foreach (var zone in await mediator.ZonesOfAsync(location.WithExitOption()))
				{
					if (zone is not SharpRoom zoneRoom) continue;
					foreach (var candidate in ExitsIn(await reader.Of(zoneRoom))) yield return candidate;
				}
			}

			// MAT_GLOBAL — the Master Room's exits.
			if (flags.HasFlag(LocateFlags.MatchGlobalExits) && remote)
			{
				var masterRoom = new DBRef(Convert.ToInt32(configuration.CurrentValue.Database.MasterRoom));
				foreach (var candidate in ExitsIn(await reader.Of(masterRoom))) yield return candidate;
			}

			foreach (var candidate in ExitsIn(await reader.Of(location))) yield return candidate;
		}

		// MAT_CONTAINER — the looker's location, matched by its *own* name. One candidate, not its
		// contents: that is MAT_NEIGHBOR above, and the two were crossed for as long as this existed.
		if (flags.HasFlag(LocateFlags.MatchAgainstLookerLocationName) && !contentsOnly)
		{
			yield return location.WithExitOption();
		}

		// MAT_CARRIED_EXIT — exits held by a looker that is itself a room.
		if (walksExits
				&& flags.HasFlag(LocateFlags.ExitsInsideOfLooker)
				&& looker.IsRoom
				&& looker.AsOptionalContainer is AnySharpContainer lookerRoom
				&& (!sameSpot || !flags.HasFlag(LocateFlags.ExitsInTheRoomOfLooker)))
		{
			foreach (var candidate in ExitsIn(await reader.Of(lookerRoom))) yield return candidate;
		}
	}

	/// <summary>
	/// One read of a container per locate. The neighbour scope and the room's exit scope draw from the
	/// same container, so a search read it twice — and <see cref="GetContentsQuery"/>'s only cache tag is
	/// <c>ObjectContents</c>, which any object moving anywhere in the game invalidates, so the second
	/// read is not reliably a cache hit. Holding the list costs nothing that was not already paid:
	/// <c>StreamQueryCachingBehavior</c> materialises the stream a layer down regardless.
	/// </summary>
	private sealed class ContentsReader(IMediator mediator)
	{
		private readonly Dictionary<int, IReadOnlyList<AnySharpContent>> _read = [];

		public ValueTask<IReadOnlyList<AnySharpContent>> Of(AnySharpContainer container)
			=> Of(container.Object().DBRef.Number, new GetContentsQuery(container));

		public ValueTask<IReadOnlyList<AnySharpContent>> Of(DBRef container)
			=> Of(container.Number, new GetContentsQuery(container));

		private async ValueTask<IReadOnlyList<AnySharpContent>> Of(int number, GetContentsQuery query)
		{
			if (_read.TryGetValue(number, out var already)) return already;

			var stream = mediator.CreateStream(query);
			IReadOnlyList<AnySharpContent> contents = stream is null ? [] : await stream.ToListAsync();

			_read[number] = contents;
			return contents;
		}
	}

	// PennMUSH keeps exits on their own chain, so Contents() never yields one and the neighbour scope
	// and the exit scope cannot overlap. GetContentsQuery returns both, so the exclusion is ours: without
	// it an exit in the room is matched twice — once here, once in ExitsIn — and reads as ambiguous.
	private static IEnumerable<AnySharpObject> ContentsOf(IReadOnlyList<AnySharpContent> contents)
		=> contents.Where(x => !x.IsExit).Select(x => x.WithRoomOption());

	private static IEnumerable<AnySharpObject> ExitsIn(IReadOnlyList<AnySharpContent> contents)
	{
		foreach (var content in contents)
		{
			if (content is SharpExit exit) yield return exit;
		}
	}

	/// <summary>PennMUSH's <c>MATCH_LIST</c> over one candidate list, accumulating into <paramref name="state"/>.</summary>
	internal async ValueTask MatchList(
		MatchState state,
		IAsyncEnumerable<AnySharpObject> list,
		AnySharpObject executor,
		string name)
	{
		var abs = state.Absolute;
		var allowPartial = !state.Flags.HasFlag(LocateFlags.NoPartialMatches);

		await foreach (var cur in list)
		{
			// match.c MATCH_TYPE: a wrong-type object is only *skipped* under MAT_TYPE. Otherwise it
			// stays a candidate and merely loses to a preferred-type one in ChooseThing.
			if (!TypeAllows(state.Preferred, state.Flags, TypeOf(cur))) continue;

			// Resolve exact identity before classifying names; every candidate still passes interaction policy.
			var absolute = abs.TryGetValue(out var reference) && cur.Object().DBRef.Matches(reference);
			var kind = absolute
				? NameMatcher.MatchKind.Exact
				// Once an exact match exists, a partial one is not a candidate at all: without that guard
				// it still runs ChooseThing and still bumps Count, so an exact match reads as ambiguous.
				: NameMatcher.Classify(cur, name, allowPartial && (!state.Exact || !state.Best.IsValid()));

			if (kind == NameMatcher.MatchKind.None) continue;

			// match.c asks can_interact before comparing names. A candidate whose name does not match is
			// skipped either way, so asking only about the ones that matched is the same answer for
			// fewer questions — and this is a per-candidate permission call.
			if (!await permissionService.CanInteract(executor, cur, MatchInteraction(state.Flags)))
			{
				continue;
			}

			await Matched(state, cur, kind == NameMatcher.MatchKind.Exact, executor);
			if (state.Done) return;
		}
	}

	private static IPermissionService.InteractType MatchInteraction(LocateFlags flags)
		=> flags.HasFlag(LocateFlags.MatchForPage)
			? IPermissionService.InteractType.Page
			: IPermissionService.InteractType.Match;

	private async ValueTask<AnyOptionalSharpObject> ChooseThing(AnySharpObject who,
		MatchState state,
		AnyOptionalSharpObject thing1, AnyOptionalSharpObject thing2)
	{
		if (thing1 is not AnySharpObject firstThing) return thing2;
		if (thing2 is not AnySharpObject secondThing) return thing1;

		if (state.Preferred != SharpObjectTypes.None)
		{
			var first = (state.Preferred & TypeOf(firstThing)) != SharpObjectTypes.None;
			var second = (state.Preferred & TypeOf(secondThing)) != SharpObjectTypes.None;

			// Only decisive when exactly one is preferred; two of the preferred type fall through to
			// the lock check, which is what match.c's nested if/else-if does.
			if (first && !second) return thing1;
			if (!first && second) return thing2;
		}

		if (state.Flags.HasFlag(LocateFlags.PreferLockPass))
		{
			var first = await permissionService.CouldDoIt(who, thing1);
			var second = await permissionService.CouldDoIt(who, thing2);

			if (first && !second) return thing1;
			if (!first && second) return thing2;
		}

		// No luck. Return last match.
		return thing2;
	}

	/// <summary>
	/// <c>MATCH_CONTROLS</c>' test for one candidate: control, or read control under
	/// <see cref="LocateFlags.ReadControlSuffices"/>.
	/// </summary>
	private ValueTask<bool> MatchControls(LocateFlags flags, AnySharpObject executor, AnySharpObject candidate)
		=> flags.HasFlag(LocateFlags.ReadControlSuffices)
			? permissionService.Oversees(executor, candidate)
			: permissionService.Controls(executor, candidate);

	/// <summary>PennMUSH's <c>MATCHED</c> macro: fold one matched candidate into the running state.</summary>
	private async ValueTask Matched(
		MatchState state,
		AnySharpObject cur,
		bool full,
		AnySharpObject executor)
	{
		if (state.Flags.HasFlag(LocateFlags.OnlyMatchLookerControlledObjects)
				&& !await MatchControls(state.Flags, executor, cur))
		{
			// match.c sets nocontrol and continues: an uncontrolled candidate is skipped, and any
			// previously found controlled match survives. The flag is what makes the failure say
			// "Permission denied." rather than "I don't see that here."
			state.NoControl = true;
			return;
		}

		if (state.Final != 0) // An English ordinal match: count, and take only the Nth.
		{
			state.Count++;
			// match.c assigns bestmatch only on the Nth item; anything else leaves it alone, or a search
			// that never reaches N returns whatever it happened to walk past last.
			if (state.Count != state.Final) return;

			state.Best = cur.WithNoneOption().WithErrorOption();
			state.Done = true;
			return;
		}

		AnyOptionalSharpObject best = state.Best switch
		{
			AnySharpObject found => found,
			None none => none,
			Error<string> => throw new InvalidOperationException("A match in progress never holds an error.")
		};
		var chosen = await ChooseThing(executor, state, best, cur.WithNoneOption());
		state.Best = chosen.WithErrorOption();

		// A previously matched item won on type or @lock — it stays, and cur is not counted.
		if (chosen is AnySharpObject winner && winner.Object().DBRef != cur.Object().DBRef)
		{
			return;
		}

		if (full && !state.Exact)
		{
			// Ignore any previous partial matches now we have an exact match.
			state.Exact = true;
			state.Count = 1;
			state.RightType = 0;
		}
		else
		{
			state.Count++;
		}

		// match.c: `if (type != NOTYPE && (Typeof(bestmatch) & type)) right_type++` — whether the winner
		// is *of the preferred type*. Comparing it to cur's type is a tautology here: they are the same
		// object by the time this runs.
		if (state.Preferred != SharpObjectTypes.None
				&& chosen is AnySharpObject counted
				&& (state.Preferred & TypeOf(counted)) != SharpObjectTypes.None)
		{
			state.RightType++;
		}
	}

	public async ValueTask<AnySharpContainer> Room(AnySharpObject content)
	{
		// One location fetch per hop: the old loop awaited Location() in the condition and again in the
		// body, so every step of the containment chain cost two. A corrupted chain is caught by the
		// visited set; maxDepth bounds a pathologically long acyclic one.
		const int maxDepth = 50;

		var current = await FriendlyWhereIs(content);
		var visited = new HashSet<DBRef> { current.Object().DBRef };

		while (visited.Count <= maxDepth)
		{
			var next = await current.Location();
			if (next.Id == current.Id || !visited.Add(next.Object().DBRef)) break;

			current = next;
		}

		return current;
	}

	// Not async: a room already holds the answer, and the other three hand back the AsyncLazy's own
	// (cached) Task, which a ValueTask wraps for free. The state machine this used to allocate was paid
	// once per candidate under MAT_CONTENTS, twice per Nearby, and once per hop in Room.
	public static ValueTask<AnySharpContainer> FriendlyWhereIs(AnySharpObject obj)
		=> FriendlyWhereIs(obj, CancellationToken.None);

	/// <summary>Resolves the containing location within an explicit read lifetime.</summary>
	public static ValueTask<AnySharpContainer> FriendlyWhereIs(AnySharpObject obj, CancellationToken cancellationToken)
		=> obj switch
		{
			SharpPlayer player => new(player.Location.WithCancellation(cancellationToken)),
			SharpRoom room => ValueTask.FromResult<AnySharpContainer>(room),
			SharpExit exit => new(exit.Location.WithCancellation(cancellationToken)),
			SharpThing thing => new(thing.Location.WithCancellation(cancellationToken))
		};

	/// <summary>
	/// PennMUSH's <c>nearby</c> (predicat.c:1251), which resolves each side with <c>where_is</c>.
	/// </summary>
	/// <remarks>
	/// <c>where_is</c> returns <c>Home(thing)</c> for an exit, and <c>Home(x)</c>, <c>Source(x)</c> and
	/// <c>Exits(x)</c> are all the same field — <c>db[x].exits</c> (dbdefs.h:35-40). So an exit's
	/// <c>where_is</c> is the room it <em>sits in</em>, not where it leads; <c>Destination(x)</c> is the
	/// separate <c>db[x].location</c> field. <see cref="FriendlyWhereIs"/> already answers that, because
	/// <see cref="SharpExit.Location"/> is documented as <c>Source()</c>.
	///
	/// The other divergence, <c>where_is</c> answering <c>NOTHING</c> for a room where this hands back
	/// the room itself, does not reach an observable difference: the only arms it could change are
	/// guarded by the both-rooms early return, and a room's own dbref answers the two remaining
	/// comparisons the same way <c>NOTHING</c> would fail them.
	/// </remarks>
	public static async ValueTask<bool> Nearby(
		AnySharpObject obj1,
		AnySharpObject obj2)
	{
		if (obj1.IsRoom && obj2.IsRoom) return false;

		var loc1 = (await FriendlyWhereIs(obj1)).Object().DBRef;

		if (loc1 == obj2.Object().DBRef) return true;

		var loc2 = (await FriendlyWhereIs(obj2)).Object().DBRef;

		return loc2 == obj1.Object().DBRef || loc2 == loc1;
	}

	/// <summary>PennMUSH's <c>type</c> mask — <c>SharpObjectTypes.None</c> is its <c>NOTYPE</c>.</summary>
	public static SharpObjectTypes PreferredTypes(LocateFlags flags)
		=> (flags.HasFlag(LocateFlags.PlayersPreference) ? SharpObjectTypes.Player : SharpObjectTypes.None)
			 | (flags.HasFlag(LocateFlags.ThingsPreference) ? SharpObjectTypes.Thing : SharpObjectTypes.None)
			 | (flags.HasFlag(LocateFlags.RoomsPreference) ? SharpObjectTypes.Room : SharpObjectTypes.None)
			 | (flags.HasFlag(LocateFlags.ExitsPreference) ? SharpObjectTypes.Exit : SharpObjectTypes.None);

	public static SharpObjectTypes TypeOf(AnySharpObject obj)
		=> obj.IsPlayer ? SharpObjectTypes.Player
			: obj.IsRoom ? SharpObjectTypes.Room
			: obj.IsExit ? SharpObjectTypes.Exit
			: SharpObjectTypes.Thing;

}
