using System.Buffers.Binary;
using LightningDB;

namespace SharpMUSH.Benchmarks;

/// <summary>
/// The LightningDB binding on its own, below the provider: the calls <c>LightningStore</c> makes, opened
/// with the flags it opens with, so a LightningDB upgrade can be measured apart from SharpMUSH's own code.
/// The environment uses <c>NoSync</c> (<c>SHARPMUSH_LIGHTNING_SYNC=periodic</c>) so the figures are the
/// binding's and LMDB's work, not the disk's fsync.
/// </summary>
[Config(typeof(AdaptiveBenchmarkConfig))]
[BenchmarkCategory("Lightning", "Engine")]
public class LightningEngineBenchmarks
{
	private const int Rows = 100_000;
	private const int ValueSize = 256;
	private const int DuplicatesPerKey = 64;

	private string _path = null!;
	private LightningEnvironment _env = null!;
	private LightningDatabase _table = null!;
	private LightningDatabase _dupTable = null!;
	private LightningDatabase _scratch = null!;
	private LightningTransaction _reader = null!;
	private readonly byte[] _value = new byte[ValueSize];
	private readonly byte[][] _probeKeys = new byte[1_000][];
	private int _nextWrite;

	[GlobalSetup]
	public void Setup()
	{
		_path = LightningBaseBenchmark.CreateDataDirectory();
		Directory.CreateDirectory(_path);
		_env = new LightningEnvironment(_path, new EnvironmentConfiguration { MapSize = 4L << 30, MaxDatabases = 8 });
		_env.Open(EnvironmentOpenFlags.NoThreadLocalStorage | EnvironmentOpenFlags.NoSync);
		Random.Shared.NextBytes(_value);

		using (var tx = _env.BeginTransaction())
		{
			_table = tx.OpenDatabase("rows", new DatabaseConfiguration { Flags = DatabaseOpenFlags.Create });
			_dupTable = tx.OpenDatabase("dups", new DatabaseConfiguration { Flags = DatabaseOpenFlags.Create | DatabaseOpenFlags.DuplicatesSort | DatabaseOpenFlags.DuplicatesFixed });
			_scratch = tx.OpenDatabase("scratch", new DatabaseConfiguration { Flags = DatabaseOpenFlags.Create });
			for (var i = 0; i < Rows; i++)
			{
				Check(tx.Put(_table, Key(i), _value));
			}

			for (var k = 0; k < Rows / DuplicatesPerKey; k++)
			{
				for (var d = 0; d < DuplicatesPerKey; d++)
				{
					Check(tx.Put(_dupTable, Key(k), Key(d)));
				}
			}

			Check(tx.Commit());
		}

		var random = new Random(1459);
		for (var i = 0; i < _probeKeys.Length; i++)
		{
			_probeKeys[i] = Key(random.Next(Rows));
		}

		_reader = _env.BeginTransaction(TransactionBeginFlags.ReadOnly);
		_reader.Reset();
	}

	[GlobalCleanup]
	public void Cleanup()
	{
		_reader.Dispose();
		_table.Dispose();
		_dupTable.Dispose();
		_scratch.Dispose();
		_env.Dispose();
		try
		{
			Directory.Delete(_path, recursive: true);
		}
		catch (IOException)
		{
			// Best-effort, as in LightningBaseBenchmark.
		}
	}

	/// <summary>A pooled read transaction renewed, 1,000 point reads copied out, and reset: one provider read.</summary>
	[Benchmark(OperationsPerInvoke = 1_000)]
	public int PointReads()
	{
		Check(_reader.Renew());
		var total = 0;
		foreach (var key in _probeKeys)
		{
			var (code, _, value) = _reader.Get(_table, key);
			Check(code);
			total += value.CopyToNewArray().Length;
		}

		_reader.Reset();
		return total;
	}

	/// <summary>Renew and reset of a pooled reader with no work between: the per-read fixed cost.</summary>
	[Benchmark]
	public void ReaderRenewReset()
	{
		Check(_reader.Renew());
		_reader.Reset();
	}

	/// <summary>A cursor walk over 10,000 rows from a seek, reading each entry in place.</summary>
	[Benchmark(OperationsPerInvoke = 10_000)]
	public long CursorRangeScan()
	{
		Check(_reader.Renew());
		long total = 0;
		using (var cursor = _reader.CreateCursor(_table))
		{
			Check(cursor.SetRange(Key(Rows / 2)));
			for (var i = 0; i < 10_000; i++)
			{
				var (code, key, _) = cursor.GetCurrent();
				Check(code);
				total += key.AsSpan()[^1];
				if (i < 9_999) Check(cursor.Next().resultCode);
			}
		}

		_reader.Reset();
		return total;
	}

	/// <summary>Every duplicate of one key in a sorted, fixed-size duplicate table (the index tables' shape).</summary>
	[Benchmark(OperationsPerInvoke = DuplicatesPerKey)]
	public int DuplicateScan()
	{
		Check(_reader.Renew());
		var count = 0;
		using (var cursor = _reader.CreateCursor(_dupTable))
		{
			Check(cursor.Set(Key(7)));
			MDBResultCode next;
			do
			{
				count++;
				next = cursor.NextDuplicate().resultCode;
			} while (next == MDBResultCode.Success);

			if (next != MDBResultCode.NotFound) Check(next);
		}

		_reader.Reset();
		if (count != DuplicatesPerKey) throw new InvalidOperationException($"Scanned {count} duplicates, expected {DuplicatesPerKey}.");
		return count;
	}

	/// <summary>One write transaction holding one put, committed: a lone write from the writer thread.</summary>
	[Benchmark]
	public void SinglePutCommit()
	{
		using var tx = _env.BeginTransaction();
		Check(tx.Put(_scratch, Key(_nextWrite++ % Rows), _value));
		Check(tx.Commit());
	}

	/// <summary>One write transaction holding 1,000 puts, committed: a group commit.</summary>
	[Benchmark(OperationsPerInvoke = 1_000)]
	public void BatchPutCommit()
	{
		using var tx = _env.BeginTransaction();
		for (var i = 0; i < 1_000; i++)
		{
			Check(tx.Put(_scratch, Key(_nextWrite++ % Rows), _value));
		}

		Check(tx.Commit());
	}

	private static byte[] Key(int i)
	{
		var key = new byte[8];
		BinaryPrimitives.WriteInt64BigEndian(key, i);
		return key;
	}

	private static void Check(MDBResultCode code)
	{
		if (code != MDBResultCode.Success) throw new InvalidOperationException($"LMDB returned {code}.");
	}
}
