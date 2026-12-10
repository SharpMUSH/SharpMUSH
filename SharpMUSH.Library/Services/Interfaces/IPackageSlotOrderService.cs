using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// The admin's order for a slot's fillers. A filler always runs after the fillers it needs; within that, where each
/// runs is the admin's choice, kept in the slot's list itself.
/// </summary>
public interface IPackageSlotOrderService
{
	/// <summary>
	/// Puts <paramref name="packages"/> first in <paramref name="slot"/>'s list, in that order, and the other fillers
	/// after them in the order they had. A filler named before a filler it needs runs after it instead, and a note says
	/// so. Refused for a slot that takes plugin classes, and for a name that does not fill the slot.
	/// </summary>
	Task<Result<PackageSlotOrderResult>> OrderSlotAsync(string slot, IReadOnlyList<string> packages,
		CancellationToken cancellationToken = default);
}
