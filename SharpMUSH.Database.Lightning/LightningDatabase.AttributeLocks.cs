using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="IAttributeLockStore"/>: an attribute table entry's read and write keys sit on its table row.
/// </summary>
public partial class LightningDatabase : IAttributeLockStore
{
	/// <summary>
	/// Changes no row: entry rows gain two optional keys, which an older server would read past and so grant nobody what
	/// they grant. The new world format makes such a server refuse the world instead.
	/// </summary>
	internal const string AttributeLockMigrationId = "0013_attribute_locks";

	public async ValueTask<Found<SharpAttributeEntry>> SetAttributeEntryLockAsync(string name, AttributeLockKind kind,
		string? key, CancellationToken cancellationToken = default)
	{
		var stored = string.IsNullOrWhiteSpace(key) ? null : key;
		return await Store.WriteAsync<Found<SharpAttributeEntry>>(tx =>
		{
			if (ReadAttributeEntryRecord(tx, name) is not { } record)
			{
				return new NotFound();
			}

			var updated = kind is AttributeLockKind.Read ? record with { ReadLock = stored } : record with { WriteLock = stored };
			tx.PutRecord(Tables.AttrEntry, Keys.Upper(name), updated);
			return MapEntry(updated);
		}, cancellationToken);
	}
}
