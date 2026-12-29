using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Handlers.Database;

public class RenameAttributeEntryCommandHandler(IAttributeStore database, IAttributeIndexStore indexes, IAttributeLockStore locks,
	IObjidListStore objids)
	: ICommandHandler<RenameAttributeEntryCommand, SharpAttributeEntry?>
{
	public async ValueTask<SharpAttributeEntry?> Handle(RenameAttributeEntryCommand request, CancellationToken cancellationToken)
	{
		// Get the old entry to preserve its settings
		var oldEntry = await database.GetSharpAttributeEntry(request.OldName, cancellationToken);
		if (oldEntry == null)
		{
			return null;
		}

		await database.DeleteAttributeEntryAsync(request.OldName, cancellationToken);
		return await AttributeEntryCopy.WriteAsync(database, indexes, locks, objids, oldEntry, request.NewName, cancellationToken);
	}
}

public class CopyAttributeEntryCommandHandler(IAttributeStore database, IAttributeIndexStore indexes, IAttributeLockStore locks,
	IObjidListStore objids)
	: ICommandHandler<CopyAttributeEntryCommand, SharpAttributeEntry?>
{
	public async ValueTask<SharpAttributeEntry?> Handle(CopyAttributeEntryCommand request, CancellationToken cancellationToken)
		=> await database.GetSharpAttributeEntry(request.OldName, cancellationToken) is { } oldEntry
			? await AttributeEntryCopy.WriteAsync(database, indexes, locks, objids, oldEntry, request.NewName, cancellationToken)
			: null;
}

/// <summary>Writes an attribute table entry's settings under another name: what a rename or a copy of it keeps.</summary>
internal static class AttributeEntryCopy
{
	public static async ValueTask<SharpAttributeEntry?> WriteAsync(IAttributeStore database, IAttributeIndexStore indexes,
		IAttributeLockStore locks, IObjidListStore objids, SharpAttributeEntry oldEntry, string newName, CancellationToken cancellationToken)
	{
		var renamed = await database.CreateOrUpdateAttributeEntryAsync(
			newName,
			oldEntry.DefaultFlags,
			oldEntry.Limit,
			oldEntry.Enum,
			oldEntry.EnumDelimiter,
			cancellationToken);

		// The locks move with the entry, so the attributes it names are guarded as they were.
		foreach (var (kind, key) in new[] { (AttributeLockKind.Read, oldEntry.ReadLock), (AttributeLockKind.Write, oldEntry.WriteLock) })
		{
			if (renamed is not null && key is not null
				&& await locks.SetAttributeEntryLockAsync(newName, kind, key, cancellationToken) is SharpAttributeEntry locked)
			{
				renamed = locked;
			}
		}

		// A watch moves with the entry: copies of the new name are watched, under the same pattern.
		if (renamed is not null && oldEntry.Watch is { } watch
			&& await database.SetAttributeWatchAsync(newName, watch, cancellationToken) is SharpAttributeEntry watched)
		{
			renamed = watched;
		}

		// So does storing object IDs only, unless a copy of the new name holds something else. @attribute/rename refuses that first.
		if (renamed is not null && oldEntry.ObjidList
			&& await objids.SetAttributeObjidsAsync(newName, true, cancellationToken) is ObjidListSet listed)
		{
			renamed = listed.Entry;
		}

		// The index moves with the entry: its old entries went with the old name, so it builds again over the copies
		// of the new one. The caller starts the build.
		if (renamed is not null && oldEntry.Index is { } index)
		{
			return await indexes.SetAttributeIndexAsync(newName, index.Options, cancellationToken) switch
			{
				SharpAttributeEntry indexed => indexed,
				_ => renamed
			};
		}

		return renamed;
	}
}
