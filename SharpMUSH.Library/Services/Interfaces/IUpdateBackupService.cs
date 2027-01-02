using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Copies of the world taken before another version of the server opens it. A newer server may convert the world, and
/// an older one then refuses it, so the copy is the way back. A provider's <see cref="IWorldBackupService"/> implements
/// this too when it can take them.
/// </summary>
public interface IUpdateBackupService
{
	/// <summary>
	/// How many of these copies are kept, in a directory of their own so the scheduled copies never push them out. Zero
	/// means none is taken.
	/// </summary>
	int UpdateKeep { get; }

	/// <summary>
	/// Copies the world into the pre-update directory and records its format (<see cref="BackupProvenance.WorldFormat"/>).
	/// Reports a failure rather than throwing, apart from cancellation.
	/// </summary>
	ValueTask<Result<WorldBackup>> CreateBeforeUpdateAsync(BackupProvenance provenance, CancellationToken ct = default);

	/// <summary>The pre-update copies on disk, newest first.</summary>
	IReadOnlyList<WorldBackup> ListUpdateBackups();
}
