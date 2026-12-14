using System.Collections.Concurrent;
using LightningDB;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

public sealed partial class LightningStore
{
	private readonly ConcurrentDictionary<StreamSnapshot, byte> _streams = new();

	/// <summary>Streams holding a snapshot now.</summary>
	internal int OpenStreamSnapshots => _streams.Count;

	/// <summary>
	/// Takes the one read transaction a stream reads every page from, from the reader pool, so every page sees the world as it was
	/// when the stream began. The gate is taken only while a page is read, on whatever thread reads it, never
	/// across the consumer's awaits (it is thread-affine). <see cref="Close"/> ends every open snapshot under the
	/// gate's write lock; a page read after that throws rather than read a newer world.
	/// <para>
	/// Each open stream holds one of LMDB's <see cref="LightningStoreOptions.MaxReaders"/> slots. A stream never
	/// waits for one: streams nest (a listing per item of another listing), and a wait could leave every slot
	/// held by a stream waiting for another. Past the limit it fails as any read does, with <c>ReadersFull</c>.
	/// </para>
	/// </summary>
	private StreamSnapshot BeginStreamSnapshot()
	{
		EnterNative();
		try
		{
			var snapshot = new StreamSnapshot(this, RentReader(), _tableSnapshot);
			_streams[snapshot] = 0;
			return snapshot;
		}
		finally
		{
			_gate.ExitReadLock();
		}
	}

	/// <summary>Ends every open stream snapshot; called by <see cref="Close"/> under the gate's write lock, before
	/// the environment goes.</summary>
	private void EndStreamSnapshots()
	{
		foreach (var snapshot in _streams.Keys) snapshot.EndUnderWriteLock();
	}

	/// <summary>One stream's read transaction. A stream is read by one consumer at a time, so pages never overlap.</summary>
	private sealed class StreamSnapshot(LightningStore store, LightningTransaction tx, TableSnapshot tables) : IDisposable
	{
		private LightningTransaction? _tx = tx;
		private bool _released;

		/// <summary>Reads one page from the snapshot. The <see cref="ITx"/> handed to <paramref name="read"/> is
		/// good for this call only, like <see cref="LightningStore.Read{T}"/>'s.</summary>
		public T Read<T>(Func<ITx, T> read)
		{
			store.EnterNative();
			try
			{
				var live = _tx ?? throw new ObjectDisposedException(nameof(StreamSnapshot),
					"The world was closed while this stream was open, so its snapshot is gone.");
				var callback = new Tx(live, tables, live.Id);
				try { return read(callback); }
				finally { callback.EndReadCallback(); }
			}
			finally
			{
				store._gate.ExitReadLock();
			}
		}

		/// <summary>Aborts the transaction. Only <see cref="EndStreamSnapshots"/>, holding the write lock, calls this.</summary>
		internal void EndUnderWriteLock()
		{
			_tx?.Dispose();
			_tx = null;
		}

		public void Dispose()
		{
			if (_released) return;
			_released = true;
			store._gate.EnterReadLock();
			try
			{
				// Back to the pool, like a finished Read's: renewing it is cheaper than beginning a new one.
				if (_tx is { } live) store.ReturnReader(live);
				_tx = null;
			}
			finally
			{
				store._gate.ExitReadLock();
				store._streams.TryRemove(this, out _);
			}
		}
	}
}
