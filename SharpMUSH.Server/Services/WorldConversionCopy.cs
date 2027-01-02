using Microsoft.Extensions.Logging;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Copies the world before this server converts it to a newer format. It covers the updates the portal did not start:
/// Watchtower, <c>docker compose pull</c>, a new build.
/// </summary>
public static class WorldConversionCopy
{
	/// <summary>
	/// A copy this recent of a world in the same format, taken when the portal started the update, is the one to go back
	/// to. One of another format is from before an earlier conversion, and does not hold what happened since.
	/// </summary>
	public static readonly TimeSpan RecentEnough = TimeSpan.FromHours(1);

	/// <summary>
	/// Takes the copy when one is due. A failed one is logged and the server starts all the same: the update may have
	/// run with nobody there to free the disk space it needs.
	/// </summary>
	public static async ValueTask TakeAsync(LightningDatabase world, IUpdateBackupService backups, TimeProvider time, ILogger logger)
	{
		if (backups.UpdateKeep == 0 || !world.ConvertsWorld()) return;
		if (HasRecentCopy(world.StoredWorldFormat(), backups, time, logger)) return;
		switch (await backups.CreateBeforeUpdateAsync(new BackupProvenance("pre-update", Operation: "world conversion")))
		{
			case WorldBackup copy:
				logger.LogInformation("This server converts the world to a newer format. The world as it was is in {Path}.", copy.Path);
				break;
			case Error<string> error:
				logger.LogError("The world is being converted to a newer format without a copy of it as it was: {Reason}", error.Value);
				break;
		}
	}

	/// <summary>
	/// A copy that does not say its format does not count. Nor does a backup folder that cannot be read, which must not
	/// stop the server.
	/// </summary>
	private static bool HasRecentCopy(int? format, IUpdateBackupService backups, TimeProvider time, ILogger logger)
	{
		try
		{
			return backups.ListUpdateBackups().Any(copy => copy.IsRecoverable
				&& copy.Provenance?.WorldFormat is { } copied && copied == format
				// A copy from the future, after the clock was set back, says nothing about its age.
				&& time.GetUtcNow() - copy.CreatedAt is var age && age >= TimeSpan.Zero && age <= RecentEnough);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			logger.LogWarning(ex, "The copies of the world made before earlier updates cannot be read");
			return false;
		}
	}
}
