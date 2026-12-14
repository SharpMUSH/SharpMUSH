using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Migration;

/// <summary>
/// The <c>mig:&lt;id&gt;</c> rows in <see cref="Tables.Meta"/>: a migration that has run leaves one, and a migration
/// that finds its own does nothing.
/// </summary>
internal static class MigrationMarks
{
	public static byte[] Key(string id) => Keys.Str("mig:" + id);

	public static bool IsApplied(ITx tx, string id) => tx.TryGet(Tables.Meta, Key(id), out _);

	public static void Mark(ITx tx, string id)
		=> tx.PutRecord(Tables.Meta, Key(id), new MigrationRecord { Id = id, AppliedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });

	/// <summary>Removes the mark, so the migration runs again on the next start.</summary>
	public static void Clear(ITx tx, string id) => tx.Delete(Tables.Meta, Key(id));
}
