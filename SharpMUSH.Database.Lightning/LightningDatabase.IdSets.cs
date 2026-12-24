using System.Buffers.Binary;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="IIdSetStore"/>: one <see cref="Tables.IdSet"/> row per <see cref="IdBlock"/> that holds any id, keyed
/// dbref + 0x00 + set name + 0x00 + <see cref="IdBlockKey"/>, so a set is one range in id order. The rows are the object's content,
/// as its attributes are: they stay with it on the recover list and go when it is purged. A set's name has one <see cref="Tables.IdSetDefinition"/> row,
/// whatever holds a set of that name.
/// </summary>
public partial class LightningDatabase
{
	/// <summary>
	/// Changes no row: the <c>id.set</c> and <c>id.def</c> tables are new. The new world format makes an older server refuse the world, since
	/// it would free an object's number and leave its sets for the next object to take it.
	/// </summary>
	internal const string IdSetMigrationId = "0016_id_sets";

	/// <summary>The most rows one write may touch when it puts ids in, which a long thin box of points could otherwise pass.</summary>
	private const long MaxBlocksAdded = 16384;

	public async ValueTask<Result<IdSetChanged>> ChangeIdSetAsync(IdSetRef set, IdSelection ids, IdSetChange change,
		CancellationToken cancellationToken = default)
	{
		if (change is not IdSetChange.Remove && IsTooMany(ids)) return new Error<string>(IIdSetStore.TooManyIds);

		return await Store.WriteAsync<Result<IdSetChanged>>(tx =>
		{
			if (!HolderIsThere(tx, set.Holder)) return new Error<string>("#-1 NO SUCH OBJECT");

			var prefix = IdSetPrefix(set);
			return change switch
			{
				IdSetChange.Add => new IdSetChanged(AddIds(tx, prefix, ids), 0),
				IdSetChange.Remove => new IdSetChanged(0, RemoveIds(tx, prefix, ids, cancellationToken)),
				_ => ReplaceIds(tx, prefix, ids, cancellationToken)
			};
		}, cancellationToken);
	}

	/// <summary>Whether <paramref name="holder"/> may be written to: an account's holder, or an object that is still there.</summary>
	private static bool HolderIsThere(ITx tx, DBRef holder)
		=> holder.IsAccountHolder() || (tx.TryGet(Tables.ObjHeader, Keys.Dbref(holder.Number), out _) && !IsAnotherObject(tx, holder));

	/// <summary>
	/// Whether <paramref name="holder"/>'s number belongs to a later object, whose sets are not the ones asked for. One on
	/// the recover list keeps its number and its sets.
	/// </summary>
	private static bool IsAnotherObject(ITx tx, DBRef holder)
		=> !holder.IsAccountHolder()
			&& holder.CreationMilliseconds is { } created
			&& ReadObjectHeader(tx, holder.Number) is { } header
			&& header.CreationTime != created;

	public ValueTask<IReadOnlyList<IdSetDefinition>> GetIdSetDefinitionsAsync(CancellationToken cancellationToken = default)
		=> ReadValueTask<IReadOnlyList<IdSetDefinition>>(tx =>
			[.. tx.Range(Tables.IdSetDefinition, []).Select(row => ReadDefinition(Keys.ReadStr(row.Key), row.Value))]);

	public ValueTask<Found<IdSetDefinition>> GetIdSetDefinitionAsync(string name, CancellationToken cancellationToken = default)
		=> ReadValueTask<Found<IdSetDefinition>>(tx => tx.TryGet(Tables.IdSetDefinition, Keys.Str(name), out var stored)
			? ReadDefinition(name, stored)
			: new NotFound());

	public async ValueTask<Result<Success>> DefineIdSetAsync(string name, DBRef owner, CancellationToken cancellationToken = default)
		=> await Store.WriteAsync<Result<Success>>(tx =>
		{
			if (ReadObjectHeader(tx, owner.Number) is not { } header || IsAnotherObject(tx, owner)) return new Error<string>("#-1 NO SUCH OBJECT");

			// The owner's creation time goes with its number, so that a later object with the number is not taken for it.
			var value = new byte[16];
			BinaryPrimitives.WriteInt64BigEndian(value, owner.Number);
			BinaryPrimitives.WriteInt64BigEndian(value.AsSpan(8), header.CreationTime);
			tx.Put(Tables.IdSetDefinition, Keys.Str(name), value);
			return new Success();
		}, cancellationToken);

	public async ValueTask<bool> UndefineIdSetAsync(string name, CancellationToken cancellationToken = default)
		=> await Store.WriteAsync(tx =>
		{
			if (!tx.Delete(Tables.IdSetDefinition, Keys.Str(name))) return false;

			foreach (var holder in HoldersOf(tx, name))
			{
				byte[] set = [.. Keys.Attr(holder, name), 0];
				if (ReadRecover(tx, holder) is { } entry)
				{
					tx.PutRecord(Tables.Recover, Keys.Dbref(holder), entry with { Bytes = entry.Bytes - RowBytes(tx, Tables.IdSet, set) });
				}

				tx.DeletePrefix(Tables.IdSet, set);
			}

			return true;
		}, cancellationToken);

	private static IdSetDefinition ReadDefinition(string name, ReadOnlySpan<byte> stored)
		=> new(name, new DBRef((int)BinaryPrimitives.ReadInt64BigEndian(stored), BinaryPrimitives.ReadInt64BigEndian(stored[8..])));

	/// <summary>
	/// The numbers of the objects with a set called <paramref name="name"/>, found by seeking from one object's sets to the next, so
	/// the ids in other sets are not read. Numbers below zero, the accounts' holders, are the last in key order.
	/// </summary>
	private static List<long> HoldersOf(ITx tx, string name)
	{
		var holders = new List<long>();
		for (long? next = 0; next is { } from;)
		{
			next = null;
			var wanted = Keys.Attr(from, name);
			tx.Native().Scan(Tables.IdSet, default, wanted, (key, _) =>
			{
				var holder = Keys.ReadDbref(key);
				if (holder != from)
				{
					next = holder;
					return false;
				}

				if (key.StartsWith(wanted) && key[wanted.Length] == 0) holders.Add(holder);
				if (holder != -1) next = holder + 1;
				return false;
			});
		}

		return holders;
	}

	private static bool IsTooMany(IdSelection ids)
	{
		if (ids.Every) return true;

		long size = 0, blocks = 0;
		foreach (var box in ids.Boxes)
		{
			if (box.Size > IIdSetStore.MaxAdded) return true;
			size += box.Size;
			blocks += IdBlockKey.Reached(box);
		}

		return size > IIdSetStore.MaxAdded || blocks > MaxBlocksAdded;
	}

	private static long AddIds(ITx tx, byte[] prefix, IdSelection ids)
	{
		var added = 0L;
		foreach (var (number, asked) in AskedBlocks(ids))
		{
			var key = IdSetKey(prefix, number);
			var block = tx.Native().TryGetSpan(Tables.IdSet, key, out var stored) ? IdBlock.Decode(stored) : default;
			var before = block.Count;
			block.Or(asked);
			var gained = block.Count - before;
			if (gained == 0) continue;
			added += gained;
			PutBlock(tx, key, block);
		}

		return added;
	}

	private static long RemoveIds(ITx tx, byte[] prefix, IdSelection ids, CancellationToken ct)
	{
		var removed = 0L;
		foreach (var (number, asked) in StoredBlocks(tx, prefix, ids, ct))
		{
			// The ids asked for that are there, and the block without them.
			var key = IdSetKey(prefix, number);
			var block = tx.Native().TryGetSpan(Tables.IdSet, key, out var stored) ? IdBlock.Decode(stored) : default;
			removed += asked.Count;
			block.AndNot(asked);
			PutBlock(tx, key, block);
		}

		return removed;
	}

	private static IdSetChanged ReplaceIds(ITx tx, byte[] prefix, IdSelection ids, CancellationToken ct)
	{
		var before = StoredBlocks(tx, prefix, IdSelection.All, ct).ToDictionary(entry => entry.Key, entry => entry.Block);
		long added = 0, removed = 0;
		foreach (var (number, asked) in AskedBlocks(ids))
		{
			before.Remove(number, out var held);
			var (gained, lost) = (asked, held);
			gained.AndNot(held);
			lost.AndNot(asked);
			added += gained.Count;
			removed += lost.Count;
			if (gained.Count + lost.Count > 0) PutBlock(tx, IdSetKey(prefix, number), asked);
		}

		foreach (var (number, held) in before)
		{
			removed += held.Count;
			tx.Delete(Tables.IdSet, IdSetKey(prefix, number));
		}

		return new IdSetChanged(added, removed);
	}

	private static void PutBlock(ITx tx, byte[] key, in IdBlock block)
	{
		if (block.Count == 0)
		{
			tx.Delete(Tables.IdSet, key);
			return;
		}

		tx.Put(Tables.IdSet, key, block.Encode(stackalloc byte[IdBlock.MaxStored]));
	}

	public ValueTask<IdSetScanResult> ScanIdSetsAsync(IdSetScan scan, CancellationToken cancellationToken = default)
		=> ReadValueTask(tx =>
		{
			var others = scan.Others.Where(set => !IsAnotherObject(tx, set.Holder)).Select(IdSetPrefix).ToArray();
			var found = new IdBoxCollector(scan.MaxBoxes);
			foreach (var (number, held) in UnitedBlocks(tx, scan, cancellationToken))
			{
				cancellationToken.ThrowIfCancellationRequested();
				var block = held;
				var other = new IdBlock();
				foreach (var prefix in others)
				{
					if (tx.Native().TryGetSpan(Tables.IdSet, IdSetKey(prefix, number), out var stored)) other.Or(IdBlock.Decode(stored));
				}

				if (scan.Filter is IdSetFilter.With) block.And(other);
				else block.AndNot(other);
				found.Add(number, block);
			}

			return found.Result();
		});

	/// <summary>The blocks any of a scan's sets hold, in order; one set needs no gathering.</summary>
	private static IEnumerable<(IdBlockKey Key, IdBlock Block)> UnitedBlocks(ITx tx, IdSetScan scan, CancellationToken ct)
	{
		var sets = scan.Sets.Distinct().Where(set => !IsAnotherObject(tx, set.Holder)).ToList();
		if (sets.Count == 1) return StoredBlocks(tx, IdSetPrefix(sets[0]), scan.Within, ct);

		var united = new SortedDictionary<IdBlockKey, IdBlock>();
		foreach (var set in sets)
		{
			foreach (var (number, held) in StoredBlocks(tx, IdSetPrefix(set), scan.Within, ct))
			{
				var block = united.GetValueOrDefault(number);
				block.Or(held);
				united[number] = block;
			}
		}

		return united.Select(entry => (entry.Key, entry.Value));
	}

	public ValueTask<IReadOnlyList<IdSetSummary>> GetIdSetsAsync(DBRef holder, CancellationToken cancellationToken = default)
		=> ReadValueTask<IReadOnlyList<IdSetSummary>>(tx =>
		{
			var counts = new List<IdSetSummary>();
			if (IsAnotherObject(tx, holder)) return counts;

			tx.Native().Scan(Tables.IdSet, Keys.AttrPrefix(holder.Number), default, (key, value) =>
			{
				var name = Keys.ReadStr(key[(Keys.AttrPrefix(0).Length)..^(IdBlockKey.Bytes + 1)]);
				var count = IdBlock.Decode(value).Count;
				if (counts.Count > 0 && counts[^1].Name == name) counts[^1] = counts[^1] with { Count = counts[^1].Count + count };
				else counts.Add(new IdSetSummary(name, count));
				return true;
			});

			return counts;
		});

	/// <summary>The set's stored blocks cut down to <paramref name="within"/>, in order, those left with nothing skipped.</summary>
	private static IReadOnlyCollection<(IdBlockKey Key, IdBlock Block)> StoredBlocks(ITx tx, byte[] prefix, IdSelection within, CancellationToken ct)
	{
		if (within.Every)
		{
			var every = new List<(IdBlockKey, IdBlock)>();
			tx.Native().Scan(Tables.IdSet, prefix, default, (key, value) =>
			{
				every.Add((IdBlockKey.Read(key), IdBlock.Decode(value)));
				return true;
			});
			return every;
		}

		var held = new SortedDictionary<IdBlockKey, (IdBlock Stored, IdBlock Asked)>();
		foreach (var box in within.Boxes) ReadStoredBlocks(tx, prefix, box, held, ct);

		var blocks = new List<(IdBlockKey, IdBlock)>(held.Count);
		foreach (var (key, (stored, asked)) in held)
		{
			var block = stored;
			block.And(asked);
			if (block.Count > 0) blocks.Add((key, block));
		}

		return blocks;
	}

	/// <summary>
	/// Reads the stored blocks <paramref name="box"/> reaches that <paramref name="held"/> does not have yet, and marks the
	/// box's ids in each. A stored block outside the box ends that walk, and the next starts at the box's next block.
	/// </summary>
	private static void ReadStoredBlocks(ITx tx, byte[] prefix, IdBox box,
		SortedDictionary<IdBlockKey, (IdBlock Stored, IdBlock Asked)> held, CancellationToken ct)
	{
		for (var seek = IdBlockKey.NextIn(box, 0); seek is { } from;)
		{
			ct.ThrowIfCancellationRequested();
			IdBlockKey? resume = null;
			tx.Native().Scan(Tables.IdSet, prefix, IdSetKey(prefix, from), (stored, value) =>
			{
				var key = IdBlockKey.Read(stored);
				if (key.Axes != from.Axes) return false;
				if (IdBlockKey.NextIn(box, key.Number) is not { } next) return false;
				if (next != key)
				{
					resume = next;
					return false;
				}

				var entry = held.TryGetValue(key, out var known) ? known : (Stored: IdBlock.Decode(value), Asked: default);
				key.Fill(ref entry.Asked, box);
				held[key] = entry;
				return true;
			});
			seek = resume;
		}
	}

	/// <summary>Every block <paramref name="ids"/> names ids in, in order, with those ids.</summary>
	private static SortedDictionary<IdBlockKey, IdBlock> AskedBlocks(IdSelection ids)
	{
		var blocks = new SortedDictionary<IdBlockKey, IdBlock>();
		foreach (var box in ids.Boxes)
		{
			for (var next = IdBlockKey.NextIn(box, 0); next is { } key; next = IdBlockKey.NextIn(box, key.Number + 1))
			{
				var block = blocks.GetValueOrDefault(key);
				key.Fill(ref block, box);
				blocks[key] = block;
			}
		}

		return blocks;
	}

	private static byte[] IdSetPrefix(IdSetRef set) => [.. Keys.Attr(set.Holder.Number, set.Name), 0];

	private static byte[] IdSetKey(byte[] prefix, IdBlockKey block)
	{
		var key = new byte[prefix.Length + IdBlockKey.Bytes];
		prefix.CopyTo(key, 0);
		block.Write(key.AsSpan(prefix.Length));
		return key;
	}
}
