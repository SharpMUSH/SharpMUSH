namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Keeps each installed package object's <c>privilege:</c> on the role it is under the game's staff roles
/// (<see cref="Authorization.StaffLevelSets"/>).
/// </summary>
public interface IPackagePrivilegeService
{
	/// <summary>
	/// Gives every installed package object with a <c>privilege:</c> the role that level is now, and takes off the role
	/// it was under the other set of staff roles. Returns a note for each change and each object skipped.
	/// </summary>
	Task<IReadOnlyList<string>> ReconcilePrivilegesAsync(CancellationToken cancellationToken = default);
}
