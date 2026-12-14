using BenchmarkDotNet.Attributes;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Benchmarks;

/// <summary>The record helpers (FindRecord/Select, Records, UpdateRecord) against the inline code they replaced.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Lightning", "Record helpers")]
public class RecordHelperBenchmarks : LightningStoreBenchmark
{
	private static readonly byte[] Key = Keys.Str("bench-kind");
	private static readonly byte[] Prefix = Keys.Str("range-");
	private LightningStore _store = null!;
	private readonly int _id = 7;

	[GlobalSetup]
	public async Task Setup()
	{
		await OpenAsync();
		_store = Db.Store;
		await _store.WriteAsync(tx =>
		{
			tx.PutRecord(Tables.FeedKind, Key, new FeedKindRecord { Name = "Bench", Owner = "#1", Description = "A feed kind" });
			for (var i = 0; i < 1000; i++)
				tx.PutRecord(Tables.FeedKind, Keys.Str($"range-{i:D4}"), new FeedKindRecord { Name = $"K{i}", Owner = "#1" });
		});
	}

	private static string Map(FeedKindRecord record) => record.Name;
	private static string Map(int id, FeedKindRecord record) => record.Name + id;

	[Benchmark(Baseline = true)]
	public Found<string> PointInline()
		=> ValueTask.FromResult(_store.Read<Found<string>>(tx => tx.TryGetRecord<FeedKindRecord>(Tables.FeedKind, Key, out var record)
			? Map(record)
			: new NotFound())).Result;

	[Benchmark]
	public Found<string> PointFindSelect()
		=> ValueTask.FromResult(_store.Read(tx => tx.FindRecord<FeedKindRecord>(Tables.FeedKind, Key).Select(Map))).Result;

	[Benchmark]
	public Found<string> PointInlineCapturing()
		=> ValueTask.FromResult(_store.Read<Found<string>>(tx => tx.TryGetRecord<FeedKindRecord>(Tables.FeedKind, Key, out var record)
			? Map(_id, record)
			: new NotFound())).Result;

	[Benchmark]
	public Found<string> PointFindSelectCapturing()
		=> ValueTask.FromResult(_store.Read(tx => tx.FindRecord<FeedKindRecord>(Tables.FeedKind, Key).Select(record => Map(_id, record)))).Result;

	[Benchmark]
	public int RangeInline()
		=> _store.Read(tx => tx.Range(Tables.FeedKind, Prefix).Select(e => Map(Codec.Deserialize<FeedKindRecord>(e.Value))).Count());

	[Benchmark]
	public int RangeRecords()
		=> _store.Read(tx => tx.Records<FeedKindRecord>(Tables.FeedKind, Prefix).Select(Map).Count());

	[Benchmark]
	public Found<string> PointWhereInline()
		=> _store.Read<Found<string>>(tx => tx.TryGet(Tables.FeedKind, Key, out var bytes)
			&& Codec.Deserialize<FeedKindRecord>(bytes) is { } record && record.Owner == "#1"
				? Map(_id, record)
				: new NotFound());

	[Benchmark]
	public Found<string> PointWhereQuery()
		=> _store.Read(tx =>
			from record in tx.FindRecord<FeedKindRecord>(Tables.FeedKind, Key)
			where record.Owner == "#1"
			select Map(_id, record));

	[Benchmark]
	public int RangeEntriesInline()
		=> _store.Read(tx => tx.Range(Tables.FeedKind, Prefix).Select(e => e.Key.Length + Map(Codec.Deserialize<FeedKindRecord>(e.Value)).Length).Sum());

	[Benchmark]
	public int RangeEntriesRecords()
		=> _store.Read(tx => tx.RecordEntries<FeedKindRecord>(Tables.FeedKind, Prefix).Select(e => e.Key.Length + Map(e.Record).Length).Sum());
}
