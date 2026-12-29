using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// Who may be told which roles, overrides and permissions an object holds: the object itself, whoever controls it, and staff
/// who see every object (See_All, <c>players.view</c>) or manage roles (<c>roles.admin</c>). An object may be told what its owner
/// may, so a door staff built can ask about whoever uses it. Everyone else is refused, whatever the answer would have been.
/// </summary>
internal static class RoleSight
{
	public static async ValueTask<bool> SeesAsync(IPermissionService permissions, AnySharpObject viewer, AnySharpObject target)
	{
		if (await SeesItselfAsync(permissions, viewer, target)) return true;
		if (viewer.IsPlayer) return false;

		var owner = await viewer.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
		return await SeesItselfAsync(permissions, owner, target);
	}

	private static async ValueTask<bool> SeesItselfAsync(IPermissionService permissions, AnySharpObject viewer, AnySharpObject target)
		=> viewer.Object().DBRef.Equals(target.Object().DBRef)
			|| await viewer.IsSee_All()
			|| await viewer.Can(PortalPermission.PlayersView)
			|| await viewer.Can(PortalPermission.RolesAdmin)
			|| await permissions.Oversees(viewer, target);

	/// <summary>The refusal of whoever <see cref="SeesAsync"/> turns away.</summary>
	public static PermissionRefusal Refusal(AnySharpObject target)
		=> PermissionRefusal.NotControlled(target, PortalPermission.PlayersView);
}

/// <summary>
/// A lock being tried on somebody by someone else, as <c>testlock()</c> does, rather than by the one it stops. A
/// <c>role^</c> or <c>perm^</c> key would then tell the asker what the other one holds, so it is only read for an asker
/// <see cref="RoleSight"/> lets see that; otherwise the key fails and the whole question is <see cref="Refused"/>.
/// </summary>
internal sealed class LockQuestion
{
	private static readonly AsyncLocal<LockQuestion?> Current = new();

	private readonly IPermissionService _permissions;
	private readonly AnySharpObject _asker;
	private readonly AnySharpObject _victim;
	private bool? _sees;

	private LockQuestion(IPermissionService permissions, AnySharpObject asker, AnySharpObject victim)
		=> (_permissions, _asker, _victim) = (permissions, asker, victim);

	private bool Refused { get; set; }

	/// <summary>
	/// What <paramref name="evaluate"/> answers when <paramref name="asker"/> tries a lock on <paramref name="victim"/>, or the
	/// refusal when the lock asks for a role or permission the asker may not know about.
	/// </summary>
	public static async ValueTask<LockAnswer> AskAsync(IPermissionService permissions, AnySharpObject asker, AnySharpObject victim,
		Func<ValueTask<bool>> evaluate)
	{
		var question = new LockQuestion(permissions, asker, victim);
		// Set inside this async method, so it is gone again for the caller.
		Current.Value = question;
		var passes = await evaluate();
		return question.Refused ? RoleSight.Refusal(victim) : passes;
	}

	/// <summary>Whether a <c>role^</c> or <c>perm^</c> key may read what <paramref name="unlocker"/> holds.</summary>
	public static async ValueTask<bool> MayReadGrantsAsync(AnySharpObject unlocker)
	{
		if (Current.Value is not { } question || !question._victim.Object().DBRef.Equals(unlocker.Object().DBRef)) return true;

		var sees = question._sees ??= await RoleSight.SeesAsync(question._permissions, question._asker, unlocker);
		question.Refused |= !sees;
		return sees;
	}
}

/// <summary>Whether a lock lets somebody through, or why the asker may not know.</summary>
internal union LockAnswer(bool, PermissionRefusal);
