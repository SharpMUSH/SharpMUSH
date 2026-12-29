using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <inheritdoc cref="IMemoStore"/>
public sealed class MemoStore(IOptionsWrapper<SharpMUSHOptions> options, TimeProvider time) : IMemoStore
{
	/// <summary>A read, and how many kept entries made it. It is kept, and counted toward the memory, once.</summary>
	private sealed class SharedRead(AttributeReadDependency read)
	{
		public KeptRead Kept { get; } = new(read);
		public int Entries { get; set; }
	}

	private sealed record Slot(string Key, MemoEntry Entry, long Size, DateTimeOffset? Expires);

	private readonly Lock _gate = new();
	private readonly Dictionary<string, LinkedListNode<Slot>> _slots = new(StringComparer.Ordinal);
	private readonly LinkedList<Slot> _recency = [];
	private readonly Dictionary<AttributeReadDependency, SharedRead> _reads = [];
	private long _bytes;

	/// <inheritdoc />
	public Found<MemoEntry> Find(string key)
	{
		lock (_gate)
		{
			if (!_slots.TryGetValue(key, out var node)) return new NotFound();
			if (node.Value.Expires is { } expires && time.GetUtcNow() >= expires)
			{
				Remove(node);
				return new NotFound();
			}

			_recency.Remove(node);
			_recency.AddFirst(node);
			return node.Value.Entry;
		}
	}

	/// <inheritdoc />
	public void Keep(string key, MemoEntry entry)
	{
		var limits = options.CurrentValue.Limit;
		var budget = (long)limits.MemoMaxBytes;
		var entries = (int)Math.Min(limits.MemoMaxEntries, int.MaxValue);
		var size = SizeOf(key, entry);
		if (size + entry.Reads.Sum(read => read.Size) > budget || entries == 0) return;

		var expires = limits.MemoWindow == 0 ? (DateTimeOffset?)null : time.GetUtcNow().AddSeconds(limits.MemoWindow);
		lock (_gate)
		{
			if (_slots.TryGetValue(key, out var existing)) Remove(existing);
			var added = _slots[key] = _recency.AddFirst(new Slot(key, Shared(entry), size, expires));
			_bytes += size;
			while ((_bytes > budget || _slots.Count > entries) && _recency.Last is { } oldest && oldest != added) Remove(oldest);
		}
	}

	/// <inheritdoc />
	public void Forget(string key)
	{
		lock (_gate)
		{
			if (_slots.TryGetValue(key, out var node)) Remove(node);
		}
	}

	/// <inheritdoc />
	public (int Count, long Bytes) Usage
	{
		get
		{
			lock (_gate) return (_slots.Count, _bytes);
		}
	}

	private void Remove(LinkedListNode<Slot> node)
	{
		_recency.Remove(node);
		_slots.Remove(node.Value.Key);
		_bytes -= node.Value.Size;
		foreach (var kept in node.Value.Entry.KeptReads)
		{
			var shared = _reads[kept.Read];
			if (--shared.Entries > 0) continue;
			_reads.Remove(kept.Read);
			_bytes -= kept.Read.Size;
		}
	}

	/// <summary><paramref name="entry"/> with each of its reads replaced by the one other entries already hold.</summary>
	private MemoEntry Shared(MemoEntry entry)
	{
		var kept = new KeptRead[entry.Reads.Count];
		for (var i = 0; i < kept.Length; i++)
		{
			var read = entry.Reads[i];
			if (!_reads.TryGetValue(read, out var shared))
			{
				_reads[read] = shared = new SharedRead(read);
				_bytes += read.Size;
			}

			shared.Entries++;
			kept[i] = shared.Kept;
		}

		return entry with { Reads = [.. kept.Select(read => read.Read)], KeptReads = kept };
	}

	/// <summary>
	/// An estimate of what an entry holds of its own: its key, its answer (markup runs at a flat rate) and its
	/// references to its reads.
	/// </summary>
	private static long SizeOf(string key, MemoEntry entry)
		=> 128 + 2L * key.Length + 2L * entry.Value.Text.Length + 64L * (entry.Value.Runs.IsDefaultOrEmpty ? 0 : entry.Value.Runs.Length)
			+ 16L * entry.Reads.Count + (long)ContentVersion.Size * entry.Contents.Count;
}
