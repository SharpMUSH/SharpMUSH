using DotNext.Threading;
using Mediator;
using SharpMUSH.Library.Authorization;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

public class PermissionService(
	ILockService lockService,
	IOptionsMonitor<SharpMUSHOptions> options,
	IRealityPolicy reality,
	IConnectionService connectionService,
	Lazy<IAttributeService> attributeService,
	Lazy<IMediator>? mediator) : IPermissionService, IChannelPermissionService, IReadControl, IAttributeKeyAccess
{
	/// <summary>Without a mediator, zone control reads only an object's first zone.</summary>
	public PermissionService(ILockService lockService, IOptionsMonitor<SharpMUSHOptions> options, IRealityPolicy reality,
		IConnectionService connectionService, Lazy<IAttributeService> attributeService)
		: this(lockService, options, reality, connectionService, attributeService, null)
	{
	}

	public async ValueTask<Permission> Check(AnySharpObject who, Requires requirement)
	{
		if (requirement.GodOnly)
		{
			return who.IsGod() ? new Success() : requirement.Refusal;
		}

		if (requirement.Target is { } target && await Controls(who, target))
		{
			return new Success();
		}

		foreach (var scope in requirement.Scopes)
		{
			if (await Holds(who, scope))
			{
				return new Success();
			}
		}

		return requirement.Refusal;
	}

	/// <summary>A scope read as the check it stands for: the ROYALTY flag, a built-in power, or a permission.</summary>
	private static ValueTask<bool> Holds(AnySharpObject who, string scope)
		=> scope == PortalPermission.GameRoyalty ? who.IsRoyalty()
			: GamePowers.ForScope(scope) is { } power ? who.HasPower(power.Name)
			: who.Can(scope);

	public ValueTask<bool> PassesLock(AnySharpObject who, AnySharpObject target, string lockString)
		=> lockService.Evaluate(lockString, target, who);

	/// <remarks>
	/// <c>game.override.movement</c>, RhostMUSH's WRAITH, passes enter and leave locks on what it reaches.
	/// </remarks>
	public async ValueTask<bool> PassesLock(AnySharpObject who, AnySharpObject target, LockType lockType)
		=> (lockType is LockType.Enter or LockType.Leave && await PassesMovementLock(who, target))
			|| await lockService.Evaluate(lockType, target, who);

	/// <summary>Whether <paramref name="who"/> holds <c>game.override.movement</c> against <paramref name="target"/>.</summary>
	private static async ValueTask<bool> PassesMovementLock(AnySharpObject who, AnySharpObject target)
		=> !who.IsGod() && await who.CanOver(PortalPermission.OverrideMovement, target);

	public async ValueTask<bool> CanSet(AnySharpObject executor, AnySharpObject target, params SharpAttribute[] attribute)
		=> await CanSetInternal(executor, target, attribute, obeySafe: true);

	public async ValueTask<bool> CanSetValueOnceAllowed(AnySharpObject executor, AnySharpObject target, params SharpAttribute[] attribute)
		=> await CanSetInternal(executor, target, attribute, obeySafe: true, allowed: true);

	// AF_SAFE ignore-safe variant: PennMUSH's af_helper (src/set.c:509-511) is the one call
	// site in the whole codebase that passes safe=0 (Can_Write_Attr_Ignore_Safe,
	// hdrs/mushdb.h:120-121) instead of safe=1 (Can_Write_Attr) - and only when the flag
	// operation being performed is clearing AF_SAFE itself off the attribute
	// (`(af->clrf & AF_SAFE) && Can_Write_Attr_Ignore_Safe(...)`). Every other write, including
	// setting or unsetting any OTHER attribute flag, still goes through the normal safe-obeying
	// check. AttributeFlagWriter.ApplyAsync is the one caller: it uses this overload when the
	// batch clears SAFE, and CanSet (obeying safe) for every other batch.
	public async ValueTask<bool> CanSetIgnoringSafe(AnySharpObject executor, AnySharpObject target, params SharpAttribute[] attribute)
		=> await CanSetInternal(executor, target, attribute, obeySafe: false);

	/// <param name="allowed">Whether the caller has already established control, or the write key, for the write.</param>
	private async ValueTask<bool> CanSetInternal(AnySharpObject executor, AnySharpObject target, SharpAttribute[] attribute,
		bool obeySafe, bool allowed = false)
	{
		if (!allowed && !await Controls(executor, target)) return false;

		if (attribute.Length == 0) return true;

		// God bypasses every per-flag gate below: PennMUSH's Cannot_Write_This_Attr wraps its
		// whole body in `!God(p) && (...)` (src/attrib.c:364), and can_create_attr's AF_NODUMP
		// guard reads `player != GOD` directly (src/attrib.c:479-483).
		if (executor.IsGod())
			return true;

		// A write key (@attribute/lock/write) decides who writes the attribute: failing it refuses the write even to
		// whoever controls the object. Only God and game.override pass every key.
		if (!await PassesWriteKeys(executor, target, attribute))
			return false;

		// Each test below walks every level named in `attribute` - PennMUSH's own
		// can_write_attr_internal (src/attrib.c:383-408) calls Cannot_Write_This_Attr once per
		// ancestor node while walking the tree to the target, denying the whole write the
		// moment any single level fails. `Inheritable` (the object-@parent axis - whether a
		// flag survives onto a child object) has nothing to do with that walk and is
		// deliberately not consulted here.

		// AF_INTERNAL: Cannot_Write_This_Attr - denies writes to everyone but God. Unlike the
		// wizard-attribute-lock gate below, Wizard(p) does not exempt a write to an internal
		// attribute.
		if (attribute.Any(a => a.IsInternal()))
			return false;

		// AF_SAFE: Cannot_Write_This_Attr's `(s) && AF_Safe(a)` term - see CanSetIgnoringSafe
		// above for the one case (clearing SAFE itself) where `obeySafe` is false.
		if (obeySafe && attribute.Any(a => a.IsSafe()))
			return false;

		// AF_NODUMP: can_create_attr (src/attrib.c:479-483) - "Only GOD can create an
		// AF_NODUMP attribute (used for semaphores) or add a leaf to a tree with such an
		// attribute." The God exemption already happened above, so reaching here means deny.
		//
		// DELIBERATE PARITY DEVIATION: Penn's can_write_attr_internal (the plain-write path
		// used by every ordinary @set on an attribute that already exists) never tests
		// AF_NODUMP at all - only can_create_attr's ancestor walk does, so Penn lets a wizard
		// overwrite the VALUE of an attribute that already carries AF_NODUMP; only creating a
		// new nodump-flagged attribute, or a new leaf underneath one, is God-only. CanSet
		// cannot make that same distinction: it is handed a single already-persisted
		// SharpAttribute with no marker for "this call is checking whether the attribute
		// itself may be overwritten" vs "this call is gating a not-yet-created descendant" -
		// both AttributeService.SetAttributeAsync call sites (the `existing` loop for
		// overwrites, and the prefix walk for new leaves) invoke this same CanSet with the
		// same shape of argument. So this denies both cases: overwriting a nodump attribute's
		// own value is God-only here too, a strict superset of Penn (more restrictive, never
		// less). Inert today - no seeded attribute defaults to nodump - but it will bite if a
		// standard attribute (e.g. SEMAPHORE, GeneralCommands.cs:174) is ever given nodump for
		// parity: a wizard who could freely re-arm it in Penn would be denied here. Resolving
		// this precisely means threading a create-vs-overwrite flag through CanSet's signature
		// and both AttributeService call sites - out of scope for this fix.
		if (attribute.Any(a => a.IsNoDump()))
			return false;

		// Wizard(p) bypasses BOTH the AF_Wizard(a) check and the locked-attribute check below
		// entirely (Cannot_Write_This_Attr's `Wizard(p) || (!AF_Wizard(a) && ...)`). That half of WIZARD is
		// game.override here, reaching the target's owner.
		if (await executor.CanOver(PortalPermission.Override, target))
			return true;

		// AF_WIZARD: a non-wizard, non-God executor may never write a wizard-flagged
		// attribute, regardless of ownership.
		if (attribute.Any(a => a.IsWizard()))
			return false;

		// AF_LOCKED: `!AF_Locked(a) || AL_CREATOR(a) == Owner(p)` - a non-wizard executor may
		// only write a locked attribute it created itself; owning the TARGET object is not
		// enough.
		var executorOwner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
		foreach (var a in attribute.Where(a => a.IsLocked()))
		{
			var attrOwner = await a.Owner.WithCancellation(CancellationToken.None);

			// Fail closed on an unresolvable owner: `AL_CREATOR(a) == Owner(p)` cannot hold for
			// a creator that could not be looked up, but `attrOwner?.Id != executorOwner?.Id`
			// would read null == null as a match and permit the write.
			if (attrOwner is null || executorOwner is null || attrOwner.Id != executorOwner.Id)
				return false;
		}

		return true;
	}

	/// <summary>
	/// False when the write key that applies to the deepest level of <paramref name="attribute"/> (its own, else the nearest
	/// ancestor's) is one <paramref name="executor"/> does not pass, unless the executor has <c>game.override</c> over
	/// <paramref name="target"/>. An ancestor's key does not reach a level with a key of its own.
	/// </summary>
	private async ValueTask<bool> PassesWriteKeys(AnySharpObject executor, AnySharpObject target, SharpAttribute[] attribute)
		=> await KeyForAsync(AttributeLockKind.Write, attribute[^1].LongName) is not { } key
			|| await PassesKeyAsync(executor, target, key)
			|| await executor.CanOver(PortalPermission.Override, target);

	public async ValueTask<bool> Controls(AnySharpObject executor, AnySharpObject target, params SharpAttribute[] attribute)
	{
		if (!await Controls(executor, target))
			return false;

		if (attribute.Length == 0)
			return true;

		var finalAttr = attribute[^1];

		if (executor.IsGod())
			return true;

		if (await executor.CanOver(PortalPermission.Override, target) && !finalAttr.IsWizard())
			return true;

		if (finalAttr.IsLocked())
		{
			var attrOwner = await finalAttr.Owner.WithCancellation(CancellationToken.None);
			var targetOwner = await target.Object().Owner.WithCancellation(CancellationToken.None);

			// Same fail-closed rule as CanSetInternal: an attribute whose creator cannot be
			// resolved matches nobody, rather than matching every other unresolvable owner.
			if (attrOwner is null)
				return false;

			return (attrOwner.Id == executor.Id())
						 || (targetOwner is not null && attrOwner.Id == targetOwner.Id && await executor.Owns(target));
		}

		return true;
	}

	public ValueTask<bool> CanViewAttribute(AnySharpObject viewer, AnySharpObject target,
		params SharpAttribute[] attribute)
		=> CanViewAttributeAsync(viewer, target, null, attribute,
			static x => x.IsInternal(), static x => x.IsMortalDark(), static x => x.IsWizardDark(), static x => x.IsVisual(), static x => x.IsNearby(),
			static x => x.LongName, static x => x.Owner);

	public ValueTask<bool> CanViewAttribute(AnySharpObject viewer, AnySharpObject target,
		params LazySharpAttribute[] attribute)
		=> CanViewAttributeAsync(viewer, target, null, attribute,
			static x => x.IsInternal(), static x => x.IsMortalDark(), static x => x.IsWizardDark(), static x => x.IsVisual(), static x => x.IsNearby(),
			static x => x.LongName, static x => x.Owner);

	public ValueTask<bool> CanViewAttribute(AnySharpObject viewer, AnySharpObject target, AttributeViewMemo memo,
		params SharpAttribute[] attribute)
		=> CanViewAttributeAsync(viewer, target, memo, attribute,
			static x => x.IsInternal(), static x => x.IsMortalDark(), static x => x.IsWizardDark(), static x => x.IsVisual(), static x => x.IsNearby(),
			static x => x.LongName, static x => x.Owner);

	public ValueTask<bool> CanViewAttribute(AnySharpObject viewer, AnySharpObject target, AttributeViewMemo memo,
		params LazySharpAttribute[] attribute)
		=> CanViewAttributeAsync(viewer, target, memo, attribute,
			static x => x.IsInternal(), static x => x.IsMortalDark(), static x => x.IsWizardDark(), static x => x.IsVisual(), static x => x.IsNearby(),
			static x => x.LongName, static x => x.Owner);

	/// <summary>
	/// PennMUSH's <c>Can_Read_Attr</c> for one attribute path, root first. The tests that depend only
	/// on the viewer and the object - privilege, <c>can_examine</c>, <c>can_look_at</c> - go through
	/// <paramref name="memo"/> when there is one, so a listing asks each once per object.
	/// </summary>
	private async ValueTask<bool> CanViewAttributeAsync<T>(AnySharpObject viewer, AnySharpObject target,
		AttributeViewMemo? memo, T[] attribute, Func<T, bool> isInternal, Func<T, bool> isMortalDark,
		Func<T, bool> isWizardDark, Func<T, bool> isVisual, Func<T, bool> isNearby, Func<T, string> longName,
		Func<T, AsyncLazy<SharpPlayer?>> creator)
	{
		// AF_INTERNAL denies reads to everyone, including wizards and God: PennMUSH's
		// Can_Read_Attr macro (hdrs/mushdb.h:100-101) checks `!AF_Internal(a)` before the
		// `See_All(p) ||` easy-out ever runs, so - unlike mortal_dark below - there is no
		// privileged escape from it. Leaf-only, like Penn: can_read_attr_internal
		// (src/attrib.c:282-320) tests AF_Internal once on the passed-in leaf attribute before
		// any tree walk, and the separate per-branch-segment loop below it only ever tests
		// AF_Private (no_inherit) - AF_Internal never propagates across `-segments.
		if (attribute.Length > 0 && isInternal(attribute[^1]))
			return false;

		// Not PennMUSH: wizard_dark (TinyMUX's and RhostMUSH's AF_DARK) hides from all but God, at any level of the tree.
		if (AnyOf(attribute, isWizardDark) && !viewer.IsGod())
			return false;

		// mortal_dark hides from all but See_All viewers, regardless of ownership
		if (AnyOf(attribute, isMortalDark) && !await MaySeeMortalDarkAsync(memo, viewer, target))
			return false;

		if (await AttributeViewMemo.CanExamineAsync(memo, viewer, target, _canExamine ??= CanExamine))
			return true;

		if (attribute.Length == 0)
			return false;

		// PennMUSH attrib.c:305-310 - AF_Nearby overrides AF_Visual's grant when the viewer
		// could not look at the target (can_look_at, hdrs/mushdb.h:104). Only pay for the
		// nearby/location lookups when some level of the path actually carries the flag.
		var canLook = AnyOf(attribute, isNearby)
			&& await AttributeViewMemo.CanLookAtAsync(memo, viewer, target, _canLookAt ??= CanLookAt);

		// Every level must be visual, or created by the viewer's owner (unless the viewer is MISTRUST, or NOEXAMINE keeps it
		// out): attrib.c:305-310 for the leaf and :332-336 for each branch.
		var readable = true;
		int? viewerOwner = null;
		foreach (var attr in attribute)
		{
			if (isVisual(attr) && (!isNearby(attr) || canLook)) continue;
			viewerOwner ??= await ViewerOwnerAsync(viewer, target);
			if (viewerOwner >= 0 && (await creator(attr).WithCancellation(ExecutionBudget.CurrentToken))?.Object.Key == viewerOwner) continue;
			readable = false;
			break;
		}

		// Last, the read key: it grants what the rules above refuse, never what the dark flags hide.
		return readable || await PassesReadKeyAsync(viewer, target, attribute, longName);
	}

	private async ValueTask<bool> PassesReadKeyAsync<T>(AnySharpObject viewer, AnySharpObject target, T[] attribute,
		Func<T, string> longName)
	{
		var leaf = longName(attribute[^1]);
		if (await KeyForAsync(AttributeLockKind.Read, leaf) is not { } key) return false;

		// A caller holding only the leaf (examine lists leaves) checked the leaf's dark flags only; a key never reaches past
		// an ancestor's.
		if (attribute.Length == 1 && leaf.Contains('`') && mediator?.Value is { } send)
		{
			// Read around the attribute service, so memo() is not told what it found.
			ParserInterfaces.AttributeReadLog.Untracked();
			var chain = await send.CreateStream(new GetAttributeQuery(target.Object().DBRef,
				leaf.ToUpperInvariant().Split('`'))).ToListAsync();
			if (chain.Any(level => level.IsWizardDark()) && !viewer.IsGod()) return false;
			if (chain.Any(level => level.IsMortalDark()) && !await MaySeeMortalDarkAsync(null, viewer, target)) return false;
		}

		return await PassesKeyAsync(viewer, target, key);
	}

	public async ValueTask<bool> PassesAttributeKey(AnySharpObject who, AnySharpObject target, AttributeLockKind kind,
		string longName)
		=> await KeyForAsync(kind, longName) is { } key && await PassesKeyAsync(who, target, key);

	/// <summary>
	/// The <paramref name="kind"/> key that applies to <paramref name="longName"/>: the attribute table entry's of the
	/// nearest level that has one, from the leaf up. Null when none does.
	/// </summary>
	private async ValueTask<string?> KeyForAsync(AttributeLockKind kind, string longName)
	{
		if (mediator?.Value is not { } send || longName.Length == 0) return null;
		var segments = longName.Split('`');
		for (var depth = segments.Length; depth > 0; depth--)
		{
			var level = string.Join('`', segments[..depth]).ToUpperInvariant();
			if (await send.Send(new GetAttributeEntryQuery(level)) is { } entry
				&& (kind is AttributeLockKind.Read ? entry.ReadLock : entry.WriteLock) is { } key)
			{
				return key;
			}
		}

		return null;
	}

	/// <summary>
	/// Whether <paramref name="who"/> passes <paramref name="key"/> on <paramref name="target"/>. An account's holder runs
	/// no code, so an evaluation key never passes there.
	/// </summary>
	private async ValueTask<bool> PassesKeyAsync(AnySharpObject who, AnySharpObject target, string key)
		=> !(target.Object().DBRef.IsAccountHolder() && LockKeyReferences.HasEvaluationLeaf(key))
			&& await lockService.Evaluate(key, target, who);

	private static bool AnyOf<T>(T[] attribute, Func<T, bool> test)
	{
		foreach (var attr in attribute)
		{
			if (test(attr)) return true;
		}

		return false;
	}

	/// <summary>
	/// The viewer's owner's number, for matching an attribute's creator; -1, which matches none, for a MISTRUST viewer, a
	/// target whose NOEXAMINE keeps the viewer out (<c>protection_flags</c>), or an account's holder, whose readers are
	/// the account's own.
	/// </summary>
	private async ValueTask<int> ViewerOwnerAsync(AnySharpObject viewer, AnySharpObject target)
	{
		var token = ExecutionBudget.CurrentToken;
		if (target.Object().DBRef.IsAccountHolder()
				|| await viewer.IsMistrust(token)
				|| await ProtectedFrom(viewer, target, "NOEXAMINE", token)
				|| await ProtectedFrom(viewer, target, "NO_EXAMINE", token))
		{
			return -1;
		}

		return (await viewer.Object().Owner.WithCancellation(token)).Object.Key;
	}

	private static async ValueTask<bool> IsPrivilegedAsync(AnySharpObject viewer) => viewer.IsGod() || await viewer.IsWizard();

	/// <summary>
	/// Whether <paramref name="viewer"/> reads past <c>mortal_dark</c> on <paramref name="target"/>. On an object that is
	/// PennMUSH's <c>See_All</c> (<c>hdrs/mushdb.h:100-101</c>): a wizard, royalty, or a holder of the See_All power. An
	/// account's holder keeps it from all but <c>game.wizard</c> holders, moderators and royalty included.
	/// </summary>
	private static ValueTask<bool> MaySeeMortalDarkAsync(AttributeViewMemo? memo, AnySharpObject viewer, AnySharpObject target)
		=> target.Object().DBRef.IsAccountHolder()
			? IsPrivilegedAsync(viewer)
			: AttributeViewMemo.PrivilegedAsync(memo, viewer, static viewer => viewer.IsSee_All());

	// Built once: a method group made into a delegate is a new delegate every time it is passed.
	private Func<AnySharpObject, AnySharpObject, ValueTask<bool>>? _canExamine;
	private Func<AnySharpObject, AnySharpObject, ValueTask<bool>>? _canLookAt;

	/// <summary>
	/// PennMUSH's <c>can_look_at</c> (<c>hdrs/mushdb.h:104</c>): whether <paramref name="viewer"/>
	/// could look at <paramref name="target"/> - same location, one location away through a
	/// non-opaque room (or one the viewer controls), or the Long_Fingers power/privilege.
	/// Gates the <c>nearby</c> attribute flag's override of <c>visual</c> in
	/// <see cref="CanViewAttribute(AnySharpObject,AnySharpObject,SharpAttribute[])"/>.
	/// </summary>
	private async ValueTask<bool> CanLookAt(AnySharpObject viewer, AnySharpObject target)
	{
		// An account's holder is in no place, so nobody is near it: a nearby attribute on one is read only by examiners.
		if (target.Object().DBRef.IsAccountHolder())
			return false;

		if (await viewer.HasLongFingers())
			return true;

		if (await LocateService.Nearby(viewer, target))
			return true;

		var targetLocation = (await target.Where()).WithExitOption();
		if (await LocateService.Nearby(viewer, targetLocation)
				&& (!await targetLocation.IsOpaque() || await Oversees(viewer, targetLocation)))
			return true;

		var viewerLocation = (await viewer.Where()).WithExitOption();
		return await LocateService.Nearby(viewerLocation, target)
					 && (!await viewerLocation.IsOpaque() || await Oversees(viewer, viewerLocation));
	}

	public async ValueTask<bool> CanSee(AnySharpObject viewer, AnySharpObject target)
	{
		if (!await reality.CanPerceiveAsync(viewer.Object().DBRef, target.Object().DBRef)) return false;
		if (await viewer.IsSee_All())
		{
			return true;
		}

		return !await target.IsDark();
	}

	public async ValueTask<bool> CanSee(AnySharpObject viewer, SharpObject target)
	{
		if (!await reality.CanPerceiveAsync(viewer.Object().DBRef, target.DBRef)) return false;
		if (await viewer.IsSee_All())
		{
			return true;
		}

		return !await target.IsDark();
	}

	public async ValueTask<bool> CanHide(AnySharpObject executor)
		=> await executor.IsPriv() || await executor.HasPower("HIDE");

	public ValueTask<bool> CanLogin(AnySharpObject executor)
		=> executor.CanLoginWhileClosed(ExecutionBudget.CurrentToken);

	public async ValueTask<bool> CanIdle(AnySharpObject executor)
		=> await executor.IsPriv() || await executor.HasPower("IDLE");

	/// <summary>
	/// PennMUSH <c>Can_Locate</c> (<c>hdrs/mushdb.h:75</c>): may <paramref name="who"/> tell where
	/// <paramref name="what"/> is.
	/// </summary>
	/// <remarks>
	/// The macro's last clause is gated on <c>command_check_byname(p, "@whereis")</c>. SharpMUSH's
	/// <c>@WHEREIS</c> carries no command lock, so that half is unconditionally true and the clause
	/// reduces to whether the target is a findable player.
	/// </remarks>
	public async ValueTask<bool> CanLocate(AnySharpObject who, AnySharpObject what)
	{
		if (await Oversees(who, what)
				|| await LocateService.Nearby(who, what)
				|| await who.IsSee_All())
		{
			return true;
		}

		if (what is not SharpPlayer player || await what.HasFlag("UNFINDABLE"))
		{
			return false;
		}

		return !await IsUnfindable((await player.Location.WithCancellation(CancellationToken.None)).WithExitOption());
	}

	/// <summary>
	/// PennMUSH <c>unfindable</c> (<c>src/utils.c:523</c>): the object, or any container it sits
	/// inside, carries UNFINDABLE. Penn caps the walk at a hard 50; SharpMUSH uses the configured
	/// <c>Limit.MaxDepth</c>, so one setting bounds every containment walk in the server.
	/// </summary>
	private async ValueTask<bool> IsUnfindable(AnySharpObject thing)
	{
		var current = thing;
		var maxDepth = (int)options.CurrentValue.Limit.MaxDepth;

		for (var depth = 0; depth < maxDepth; depth++)
		{
			if (await current.HasFlag("UNFINDABLE"))
			{
				return true;
			}

			if (current.IsRoom || current.AsOptionalContent is not AnySharpContent content)
			{
				return false;
			}

			current = (await content.Location()).WithExitOption();
		}

		// Fail closed. Reaching the cap means the walk never found a room or a terminating container,
		// so it cannot say the chain is findable — and answering "findable" here would disclose a
		// player's location on exactly the malformed chain that defeated the walk. Only a verified
		// non-UNFINDABLE terminator returns false, above.
		return true;
	}

	/// <summary>
	/// Check if viewer can execute an attribute on target.
	/// Checks full attribute path - all parent attributes must allow evaluation.
	/// </summary>
	public async ValueTask<bool> CanExecuteAttribute(AnySharpObject viewer, AnySharpObject target,
		params SharpAttribute[] attribute)
	{
		if (attribute.Length == 0)
			return false;

		foreach (var attr in attribute)
		{
			if (!await CanEvalAttr(viewer, target, attr))
				return false;
		}

		return true;
	}

	/// <summary>
	/// Check if viewer can execute a lazy attribute on target.
	/// Checks full attribute path - all parent attributes must allow evaluation.
	/// </summary>
	public async ValueTask<bool> CanExecuteAttribute(AnySharpObject viewer, AnySharpObject target,
		params LazySharpAttribute[] attribute)
	{
		if (attribute.Length == 0)
			return false;

		foreach (var attr in attribute)
		{
			if (!await CanEvalAttr(viewer, target, attr))
				return false;
		}

		return true;
	}

	public async ValueTask<bool> Controls(AnySharpObject who, AnySharpObject target)
		=> !await ProtectedFrom(who, target, "NOMODIFY", ExecutionBudget.CurrentToken) && await Oversees(who, target);

	/// <summary>
	/// Control for reading and finding, which a NOMODIFY target does not take away: only changes are
	/// <see cref="Controls(AnySharpObject, AnySharpObject)"/>'s.
	/// </summary>
	public async ValueTask<bool> Oversees(AnySharpObject who, AnySharpObject target)
	{
		var token = ExecutionBudget.CurrentToken;
		token.ThrowIfCancellationRequested();
		if (await who.HasPower("guest", token))
			return false;

		if (who.Id() == target.Id())
			return true;

		// An account's holder is changed by its own characters and by players.moderate. What staff lock with a write key
		// or an attribute's stored flags stays theirs: CanSet asks that of each attribute after this. A table flag
		// reaches a copy when it is created, or an existing copy through @attribute/access/retroactive.
		if (target is SharpThing thing && thing is SharpAccountHolder holder)
			return (who.IsPlayer && (await holder.Characters.WithCancellation(token)).Contains(who.Object().Key))
				|| await who.Can(PortalPermission.PlayersModerate);

		// Each object's flags and grants are read once and asked every question below. Privilege here is
		// scopes, never role order. First the target's guards: each role it holds that allows protect.role
		// refuses a who without control.role.<that role>. They are PennMUSH's God(what) (only #1 passes god's),
		// Wizard(what) and Hasprivs(what) && !Hasprivs(who). Then control.all on who, PennMUSH's Wizard(who),
		// which #1 holds as the owner.
		var whoFlags = await who.ReadFlagsAsync(token);
		var targetFlags = await target.ReadFlagsAsync(token);
		if (!whoFlags.PassesGuardsOf(targetFlags))
			return false;

		// control.all held through an override with a reach controls only what that reach covers.
		if (whoFlags.IsGod || !whoFlags.Grants.Context.HasReaches
				? whoFlags.ControlsAll
				: whoFlags.Grants.Has(PortalPermission.ControlAll, await target.RankAsTargetAsync(token)))
			return true;

		if (whoFlags.IsMistrust)
			return false;

		var targetInheritable = await target.Inheritable(targetFlags, token);

		if (await who.Owns(target, token) && (!targetInheritable || await who.Inheritable(whoFlags, token)))
			return true;

		if (targetInheritable || target.IsPlayer)
			return false;

		// player.modify: the control below does not come from owning the target, and a deny, on who or its owner, takes it away.
		if (!await who.CanOver(PortalPermission.PlayerModify, target))
			return false;

		// Zone Master Object (ZMO) control
		// If zone_control_zmp_only is false, check if target has a zone and if who passes the Zone_Lock
		if (!options.CurrentValue.Database.ZoneControlZmpOnly)
		{
			// Each of its zones hands control to whoever passes that zone's lock.
			if (await target.Object().Zone.WithCancellation(token) is AnySharpObject firstZone)
			{
				IReadOnlyList<AnySharpObject> zones = mediator is null
					? [firstZone]
					: await mediator.Value.Send(new Queries.Database.GetZonesOfQuery(target.Object().DBRef), token);
				foreach (var zone in zones)
				{
					if (await lockService.Evaluate(LockType.Zone, zone, who)) return true;
				}
			}
		}

		// Zone Master Player (ZMP) control
		// If target's owner has SHARED flag and who passes the owner's Zone_Lock
		if (!target.IsPlayer)
		{
			var targetOwner = await target.Object().Owner.WithCancellation(token);
			var ownerObject = new AnySharpObject(targetOwner);
			if (await ownerObject.HasFlag("SHARED", token))
			{
				if (await lockService.Evaluate(LockType.Zone, ownerObject, who))
				{
					return true;
				}
			}
		}

		// PennMUSH controls() (predicat.c:416) reads the control lock raw and skips it when unset, rather
		// than evaluating it: an unset lock passes everybody, so evaluating it here would grant control of
		// every object without an explicit control lock to everyone. Only a lock that was actually set,
		// and that `who` passes, grants control. It is getlock_noparent: the target's own lock, never one
		// inherited from a parent or the type ancestor, even one set !no_inherit.
		return target.Object().Locks.TryGetValue(LockNames.Canonical(nameof(LockType.Control)), out var controlLock)
			&& await lockService.Evaluate(controlLock.LockString, target, who);
	}

	public async ValueTask<bool> PassesSetLock(AnySharpObject who, AnySharpObject target, LockType lockType)
		=> await lockService.LookupAsync(target, lockType.ToString(), ExecutionBudget.CurrentToken) is ResolvedLock resolved
			&& await lockService.Evaluate(resolved.Data.LockString, target, who);

	public async ValueTask<bool> CanLinkToAsync(AnySharpObject executor, AnySharpObject destination)
		=> (options.CurrentValue.Command.LinkToObject || destination.IsRoom)
			// Linking to a destination does not change it, so NOMODIFY on it does not refuse its owner.
			&& (await Oversees(executor, destination) || await executor.IsPriv() || await executor.HasPower("Link_Anywhere")
				|| (!await executor.IsGuest() && await destination.HasFlag("LINK_OK")
					&& await lockService.Evaluate(LockType.Link, destination, executor)));

	public async ValueTask<bool> CanExamine(AnySharpObject examiner, AnySharpObject examinee)
		=> examinee is SharpThing thing && thing is SharpAccountHolder holder
			? await CanExamineAccountAsync(examiner, holder)
			: examiner.Object().DBRef == examinee.Object().DBRef
			|| (!await ProtectedFrom(examiner, examinee, "NOEXAMINE", ExecutionBudget.CurrentToken)
				// TinyMUX's flag is NO_EXAMINE, aliased NOEXAMINE unless the game already had a flag by that name.
				&& !await ProtectedFrom(examiner, examinee, "NO_EXAMINE", ExecutionBudget.CurrentToken)
				&& (await Oversees(examiner, examinee)
					|| await examiner.IsSee_All()
					|| (await examinee.IsVisual() && await examiner.CanOver(PortalPermission.PlayerExamine, examinee)
						&& await lockService.Evaluate(LockType.Examine, examinee, examiner))));

	/// <summary>
	/// An account's holder is examined with <c>players.view</c> or <c>players.moderate</c>, and by a character on the
	/// account or anything such a character owns.
	/// </summary>
	private static async ValueTask<bool> CanExamineAccountAsync(AnySharpObject examiner, SharpAccountHolder holder)
	{
		var token = ExecutionBudget.CurrentToken;
		if (await examiner.HasPower("guest", token)) return false;
		if (await examiner.Can(PortalPermission.PlayersView) || await examiner.Can(PortalPermission.PlayersModerate)) return true;
		var characters = await holder.Characters.WithCancellation(token);
		if (characters.Contains(examiner.Object().Key)) return true;
		var owner = await examiner.Object().Owner.WithCancellation(token);
		return characters.Contains(owner.Object.Key);
	}

	/// <summary>
	/// Whether <paramref name="target"/>'s RhostMUSH and TinyMUX protection <paramref name="flag"/> keeps
	/// <paramref name="who"/> out (<c>protection_flags</c>): wizards and royalty pass it.
	/// </summary>
	private async ValueTask<bool> ProtectedFrom(AnySharpObject who, AnySharpObject target, string flag, CancellationToken token)
		=> options.CurrentValue.Compatibility.ProtectionFlags && await target.HasFlag(flag, token) && !await who.IsPriv(token);

	/// <inheritdoc />
	public async ValueTask<bool> CanReadLock(AnySharpObject viewer, AnySharpObject target, LockService.LockFlags lockFlags)
		=> await viewer.IsSee_All()
			 || await Oversees(viewer, target)
			 || ((await target.IsVisual() || lockFlags.HasFlag(LockService.LockFlags.Visual))
				 && await lockService.Evaluate(LockType.Examine, target, viewer));

	public ValueTask<bool> CanInteract(AnySharpObject from, AnySharpObject to, IPermissionService.InteractType type)
		=> CanInteract(from, to, type, from);

	public async ValueTask<bool> CanInteract(AnySharpObject from, AnySharpObject to,
		IPermissionService.InteractType type, AnySharpObject hearingSource)
	{
		// can_interact (src/utils.c:832) compares the type, so the routing does too: only Hear
		// (and SharpMUSH's Page, which is a directed hearing) look from the receiver back at the
		// source. Presence, See and Match run in the sender's direction.
		var hear = type is IPermissionService.InteractType.Hear or IPermissionService.InteractType.Page;
		if (!await reality.CanPerceiveAsync((hear ? to : from).Object().DBRef, (hear ? hearingSource : to).Object().DBRef)) return false;
		if (from.Id() == to.Id() || from.IsRoom || to.IsRoom) return true;

		// src/utils.c:855 — `(type == INTERACT_HEAR)`, an equality test, not a bitmask.
		if (type == IPermissionService.InteractType.Hear && !await lockService.Evaluate(LockType.Interact, to, from))
			return false;

		return true;
	}

	public async ValueTask<bool> CanInteract(AnySharpObject interactor, AnySharpContent interactee,
		IPermissionService.InteractType type)
		=> await CanInteract(interactor, interactee.WithRoomOption(), type);

	/// <summary>
	/// PennMUSH's <c>first_visible</c> (src/predicat.c:292), as a per-candidate predicate. The single
	/// implementation behind <c>dbwalk</c>'s listings and <c>EMPTY</c>'s contents walk.
	/// </summary>
	/// <remarks>
	/// Penn's version is a loop with an <c>lck</c> latch, because it is called to skip forward over a
	/// contents list; the latch only avoids re-testing the location half while scanning past consecutive
	/// hidden objects, and <c>DOLIST_VISIBLE</c> calls it afresh (latch reset) for each item, so per
	/// candidate the two forms agree.
	/// <para>
	/// Penn documents its own bug here and keeps it, so this keeps it too: the <c>controls</c> escape
	/// means a DARK object <em>is</em> listed to someone who owns it. "The behavior is left as is because
	/// so many functions in fundb.c rely on the incorrect behavior to return expected values."
	/// </para>
	/// <para>
	/// <c>ldark</c> is <c>Opaque</c> for a player and <c>Dark</c> — not <c>DarkLegal</c> — for anything
	/// else, and the location half is asked about the container, not the candidate.
	/// </para>
	/// </remarks>
	public async ValueTask<bool> FirstVisible(AnySharpObject executor, AnySharpObject loc,
		AnySharpObject thing, bool locIsDark)
	{
		if (!await CanInteract(executor, thing, IPermissionService.InteractType.See))
		{
			return false;
		}

		var hidden = await thing.IsDarkLegal() || (locIsDark && !await thing.IsLight());
		if (!hidden) return true;

		return await executor.IsSee_All()
					 || loc.Object().DBRef == executor.Object().DBRef
					 || await Oversees(executor, loc)
					 || await Oversees(executor, thing);
	}

	public ValueTask<bool> IsHearer(AnySharpObject obj)
		=> obj.IsHearer(connectionService, attributeService.Value);

	/// <remarks>
	/// Every question here is a role (WIZARD, ROYALTY), so only the grants are read: the object's stored
	/// flags would be a database read whose answer nothing uses, and <c>u()</c> asks this on every call.
	/// </remarks>
	public static async ValueTask<bool> CanEval(AnySharpObject evaluator, AnySharpObject evaluationTarget)
	{
		var targetIsWizard = await evaluationTarget.IsWizard();
		if (!(targetIsWizard || await evaluationTarget.IsRoyalty()) || evaluator.IsGod())
		{
			return true;
		}

		return (await evaluator.IsWizard() || (await evaluator.IsRoyalty() && !targetIsWizard))
					 && !evaluationTarget.IsGod();
	}

	public static async ValueTask<bool> CanEvalAttr(
		AnySharpObject evaluator,
		AnySharpObject evaluationTarget,
		SharpAttribute attribute)
		=> await CanEval(evaluator, evaluationTarget)
			 || attribute.IsPublic();

	public static async ValueTask<bool> CanEvalAttr(
		AnySharpObject evaluator,
		AnySharpObject evaluationTarget,
		LazySharpAttribute attribute)
		=> await CanEval(evaluator, evaluationTarget)
			 || attribute.IsPublic();


	/// <summary>
	/// Checks against basic lock.
	/// </summary>
	/// <param name="who">Who wants to pass the lock.</param>
	/// <param name="thing">Against what thing?</param>
	/// <returns>Whether or not they pass te basic lock.</returns>
	public ValueTask<bool> CouldDoIt(AnySharpObject who, AnyOptionalSharpObject thing)
		=> thing switch
		{
			AnySharpObject found => PassesLock(who, found, LockType.Basic),
			None => ValueTask.FromResult(false)
		};

	/// <summary>
	/// PennMUSH <c>could_doit</c> (<c>src/predicat.c:75</c>) as <c>do_move</c> uses it
	/// (<c>src/move.c:446</c>): the exit's basic lock, evaluated against the mover, gated by the
	/// reality policy on both the exit itself and the room it leads to.
	/// </summary>
	public async ValueTask<bool> CanGoto(AnySharpObject who, SharpExit exit, AnySharpContainer destination)
	{
		if (!await reality.CanPerceiveAsync(who.Object().DBRef, exit.Object.DBRef)
				|| !await reality.CanPerceiveAsync(who.Object().DBRef, destination.Object().DBRef)) return false;
		return await PassesMovementLock(who, exit) || await lockService.Evaluate(LockType.Basic, exit, who);
	}

	/// <summary>PennMUSH <c>Chan_Ok_Type</c> — hdrs/extchat.h:196.</summary>
	public bool ChannelOkType(AnySharpObject target, SharpChannel channel)
		=> (target.IsPlayer && channel.HasPriv("Player"))
			 || (target.IsThing && channel.HasPriv("Object"));

	/// <summary>PennMUSH <c>Chan_Can</c> — hdrs/extchat.h:198. The DISABLED bit lives here, so it gates
	/// join, speak, see, hide and modify from one place.</summary>
	public async ValueTask<bool> ChannelStandardCan(AnySharpObject target, string[] channelType)
	{
		if (channelType.HasPriv("Disabled"))
		{
			return false;
		}

		var wizardOnly = channelType.HasPriv("Wizard");
		var adminOnly = channelType.HasPriv("Admin");
		if (!wizardOnly && !adminOnly)
		{
			return true;
		}

		// Wizard channels take chat.admin, the part of WIZARD that runs chat; Admin channels also let in
		// royalty and Chat_Privs, as PennMUSH's do.
		var chatAdmin = await target.Can(PortalPermission.ChatAdmin);
		return (!wizardOnly || chatAdmin)
					 && (!adminOnly
							 || chatAdmin
							 || await target.HasPower("CHAT_PRIVS")
							 || await target.IsPriv());
	}

	/// <summary>
	/// PennMUSH <c>Chan_Can_Priv(p, t) = Wizard(p) || Chan_Can(p, t)</c> — hdrs/extchat.h:203, "who can
	/// change channel privileges to type t". Note the argument is the type being SET, not the channel's
	/// current type.
	/// </summary>
	public async ValueTask<bool> ChannelCanPriv(AnySharpObject target, string[] channelType)
		=> await target.Can(PortalPermission.ChatAdmin)
			 || await ChannelStandardCan(target, channelType);

	public async ValueTask<bool> ChannelCanAccess(AnySharpObject target, SharpChannel channel)
		=> await ChannelStandardCan(target, channel.Privs);

	public async ValueTask<bool> ChannelCanJoin(AnySharpObject target, SharpChannel channel)
		=> await ChannelCanAccess(target, channel) && await lockService.Evaluate(channel.JoinLock, channel, target);

	public async ValueTask<bool> ChannelCanSpeak(AnySharpObject target, SharpChannel channel)
		=> await ChannelCanAccess(target, channel) && await lockService.Evaluate(channel.SpeakLock, channel, target);

	public async ValueTask<bool> ChannelCanCemit(AnySharpObject target, SharpChannel channel)
		=> !channel.HasPriv("NoCemit") && await ChannelCanSpeak(target, channel);

	/// <summary>
	/// PennMUSH <c>Chan_Can_Modify</c> — hdrs/extchat.h:210.
	///
	/// <para>The mod lock is only consulted when one is actually set. PennMUSH gets away with evaluating
	/// it unconditionally because it never leaves it unset: <c>do_chan_admin</c> stamps
	/// <c>=#&lt;creator&gt;</c> onto every channel as it is created (<c>src/extchat.c:1755-1763</c>).
	/// SharpMUSH's <c>CreateChannelCommand</c> writes no lock, and an empty lock string evaluates TRUE for
	/// everybody — so evaluating it here handed modify rights over every channel in the game to every
	/// non-guest, which is <c>@channel/privs</c>, <c>/rename</c>, <c>/wipe</c>, <c>/decompile</c> and
	/// <c>/mute</c>.</para>
	///
	/// <para>This is the same trap, and the same fix, as the control lock in <see cref="Controls"/> above:
	/// an unset lock must be skipped, not evaluated. Owner and wizard still pass, so the effective result
	/// matches PennMUSH for every channel PennMUSH would have created.</para>
	/// </summary>
	public async ValueTask<bool> ChannelCanModifyAsync(AnySharpObject target, SharpChannel channel) =>
		await target.Can(PortalPermission.ChatAdmin)
		|| (await channel.Owner.WithCancellation(CancellationToken.None)).Id == target.Id()
		|| (
			!await target.HasPower("guest")
			&& !string.IsNullOrWhiteSpace(channel.ModLock)
			&& await ChannelCanAccess(target, channel)
			&& await lockService.Evaluate(channel.ModLock, channel, target)
		);

	public async ValueTask<bool> ChannelCanSeeAsync(AnySharpObject target, SharpChannel channel)
		=> await target.IsSee_All()
			 || (
				 await ChannelCanAccess(target, channel)
				 && await lockService.Evaluate(channel.SeeLock, channel, target)
			 )
			 || (
				 await channel.Members.Value.AnyAsync(x => x.Member.Id() == target.Id())
				 && await ChannelCanSpeak(target, channel)
			 );

	/// <summary>
	/// PennMUSH <c>Chan_Can_Hide</c> — hdrs/extchat.h:216. The channel privilege is <c>Hide_Ok</c>
	/// (<c>CHANNEL_CANHIDE</c>, spelled <c>hide_ok</c> in <c>chan_privs</c>); this read
	/// <c>"CanHide"</c>, a name no channel has ever carried.
	/// </summary>
	public async ValueTask<bool> ChannelCanHide(AnySharpObject target, SharpChannel channel)
		=> await target.CanHide()
			 || (
				 channel.HasPriv("Hide_Ok")
				 && await ChannelCanAccess(target, channel)
				 && await lockService.Evaluate(channel.HideLock, channel, target)
			 );

	public async ValueTask<bool> ChannelCanNukeAsync(AnySharpObject target, SharpChannel channel)
		=> await target.Can(PortalPermission.ChatAdmin)
			 || (await channel.Owner.WithCancellation(CancellationToken.None)).Id ==
			 (await target.Object().Owner.WithCancellation(CancellationToken.None)).Id;

	public async ValueTask<bool> ChannelCanDecomposeAsync(AnySharpObject target, SharpChannel channel)
		=> await target.IsSee_All()
			 || (await channel.Owner.WithCancellation(CancellationToken.None)).Id == target.Id()
			 || await ChannelCanModifyAsync(target, channel);

	public async ValueTask<bool> CanNoSpoof(AnySharpObject executor)
		=> await executor.IsWizard() || await executor.HasPower("Can_Spoof");

	public async ValueTask<bool> CanSpoofAs(AnySharpObject executor, AnySharpObject enactor)
		=> await CanNoSpoof(executor) || await Oversees(executor, enactor);

	// IsSee_All covers Hasprivs, so it subsumes the Wizard half of Do_Quotas.
	public async ValueTask<bool> CanSeeQuota(AnySharpObject executor, AnySharpObject player)
		=> await executor.IsSee_All()
			|| await executor.HasPower("Quotas")
			|| await Oversees(executor, player);
}