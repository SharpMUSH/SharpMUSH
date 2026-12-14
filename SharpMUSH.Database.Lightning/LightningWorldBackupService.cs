using Microsoft.Extensions.Logging;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// World backup for the Lightning provider. <see cref="CreateAsync(CancellationToken)"/> writes incremental
/// restore points (<see cref="IncrementalWorldBackupWriter"/>) from LMDB's own uncompacted copy, streamed
/// through memory: the copy is the snapshot of the read transaction it opens, so writes keep landing while it
/// runs and every point is a point-in-time image by construction. Only the pages that changed since the last
/// point reach the disk.
///
/// <para>Reading a live <c>data.mdb</c> with an ordinary file copy is what this exists to replace: commits move
/// pages under the reader, and the result is not promised to open.</para>
///
/// <para>The copy taken before a portal package operation and the copy a remote backup job uploads are whole
/// environments instead (<see cref="WorldBackupWriter"/>), compacted unless told otherwise, because each is
/// read on its own: one to roll a failed operation back, the other by the upload worker.</para>
/// </summary>
public sealed class LightningWorldBackupService : IWorldBackupService
{
	private readonly IncrementalWorldBackupWriter _writer;
	private readonly Func<Guid, WorldBackupWriter> _remoteWriter;

	// Listing remains available when future package copies are disabled. Construction writes nothing.
	private readonly WorldBackupWriter _packageInventoryWriter;

	/// <summary>
	/// The copies taken before a portal package operation: the same copy routine, into
	/// <see cref="WorldBackupOptions.PackageOperationRoot"/> with its own retention. Null when
	/// <see cref="WorldBackupOptions.PackageOperationKeep"/> turns them off.
	/// </summary>
	private readonly WorldBackupWriter? _packageOperationWriter;

	/// <param name="database">The provider itself, which supplies the image, its page size and the size estimates.</param>
	/// <param name="options">Where the backups go, how many chains stay and how often one is taken.</param>
	/// <param name="compact">
	/// Whether the whole-environment copies (before a package operation, for a remote job) omit free pages. A
	/// compacted copy is smaller and slower to produce. Incremental points never are: an increment names pages by
	/// their place in the file.
	/// </param>
	/// <param name="logger">Where runs are logged.</param>
	public LightningWorldBackupService(LightningDatabase database, WorldBackupOptions options, bool compact,
		ILogger<LightningWorldBackupService> logger)
		: this(database, database.Store.ReadImageAsync, () => database.Store.PageSize, options, compact, logger,
			() => database.Store.Usage())
	{
	}

	/// <param name="accessor">Copies the whole environment for the package-operation and remote-job copies.</param>
	/// <param name="image">Streams the uncompacted image the incremental points are taken from.</param>
	/// <param name="pageSize">The image's page size.</param>
	/// <param name="options">Where the backups go, how many chains stay and how often one is taken.</param>
	/// <param name="compact">Whether the whole-environment copies omit free pages.</param>
	/// <param name="logger">Where runs are logged.</param>
	/// <param name="usage">The environment's size, for the free-space check before a run; null skips the check.</param>
	public LightningWorldBackupService(
		ILightningStorageAccessor accessor,
		WorldImageReader image,
		Func<int> pageSize,
		WorldBackupOptions options,
		bool compact,
		ILogger<LightningWorldBackupService> logger,
		Func<Store.LightningEnvironmentUsage>? usage = null)
	{
		Func<string, CancellationToken, ValueTask> copy = (directory, ct) => accessor.CopyToAsync(directory, compact, ct);
		// The copy's size is known before it is taken: LMDB writes the live pages for a compacting copy and the
		// file up to its last page otherwise, which is also the most an incremental point can write.
		Func<long>? estimate = usage is null ? null : () => usage().CopyBytes(compact);
		_writer = new IncrementalWorldBackupWriter(options, pageSize, image, logger, TimeProvider.System)
		{
			EstimateCopyBytes = usage is null ? null : () => usage().CopyBytes(compact: false)
		};
		_remoteWriter = id => new WorldBackupWriter(options with
		{
			Root = Path.Join(Path.GetFullPath(options.Root) + ".remote-jobs", id.ToString("N")),
			Keep = 1,
			Interval = TimeSpan.Zero
		}, copy, logger)
		{ EstimateCopyBytes = estimate };
		_packageInventoryWriter = new WorldBackupWriter(options with
		{
			Root = options.PackageOperationRoot,
			Keep = options.PackageOperationKeep,
			Interval = TimeSpan.Zero
		}, copy, logger)
		{ EstimateCopyBytes = estimate };
		_packageOperationWriter = options.PackageOperationKeep > 0 ? _packageInventoryWriter : null;
	}

	public bool IsSupported => true;

	public string UnavailableReason => string.Empty;

	public string Root => _writer.Root;

	public int Keep => _writer.Keep;

	public TimeSpan ScheduledInterval => _writer.ScheduledInterval;

	public ValueTask<Result<WorldBackup>> CreateAsync(CancellationToken ct = default)
		=> _writer.CreateAsync(new BackupProvenance("automatic safeguard"), ct);

	public ValueTask<Result<WorldBackup>> CreateAsync(BackupProvenance provenance, CancellationToken ct = default)
		=> _writer.CreateAsync(provenance, ct);

	public ValueTask<Result<WorldBackup>> CreateRemoteAsync(Guid jobId, CancellationToken ct = default)
		=> _remoteWriter(jobId).CreateAsync(new BackupProvenance("remote backup job", Operation: jobId.ToString("N")), ct);

	public IReadOnlyList<WorldBackup> List() => _writer.List();

	public ValueTask<Result<WorldBackupCheck>> CheckLatestAsync(CancellationToken ct = default)
		=> _writer.CheckLatestAsync<WorldBackupCheck>((backup, restored, token) =>
			LightningBackupCheck.Check(backup with { Path = restored }, token) switch
			{
				WorldBackupCheck check => check with { Backup = backup },
				Error<string> failed => failed
			}, ct);

	public int PackageOperationKeep => _packageOperationWriter?.Keep ?? 0;

	public ValueTask<Result<WorldBackup>> CreateBeforePackageOperationAsync(CancellationToken ct = default)
		=> _packageOperationWriter?.CreateAsync(new BackupProvenance("pre-package", Operation: "unknown"), ct)
			?? ValueTask.FromResult<Result<WorldBackup>>(new Error<string>("automatic backups before package operations are turned off"));

	public ValueTask<Result<WorldBackup>> CreateBeforePackageOperationAsync(BackupProvenance provenance, CancellationToken ct = default)
		=> _packageOperationWriter?.CreateAsync(provenance, ct)
			?? ValueTask.FromResult<Result<WorldBackup>>(new Error<string>("automatic backups before package operations are turned off"));

	public IReadOnlyList<WorldBackup> ListPackageOperationBackups() => _packageInventoryWriter.List();
}
