# Lightning storage layers

`SharpMUSH.Database.Lightning` stores a world in one LMDB environment (one directory per world) through
LightningDB. It is built in layers; each one knows only the layer below it.

```
 Mediator handlers and services
        │  IObjectStore, IAttributeStore, IMailStore, ... (SharpMUSH.Library/Stores)
        ▼
 LightningDatabase partials          one file per storage area: Objects, Attributes, Mail, Wiki, ...
        │  Store.Read(tx => ...)  /  await Store.WriteAsync(tx => ...)
        ▼
 Records + Codec + RecordTx          JSON values (Records/), read and written by key
 MetaCounter, MigrationMarks         the id sequences and migration marks kept in the meta table
        │  ITx: TryGet, Put, Delete, Range, Dups, ...   INativeTx: spans over the mapped page
        ▼
 Tables + Keys                       the schema (Store/Tables.cs) and the byte layout of every key
        ▼
 LightningStore + LightningWriter    the LMDB environment, read snapshots, the single writer
```

## LightningStore and LightningWriter

`LightningStore` owns the environment and every table handle.

- `Read(tx => ...)` runs on the caller's thread in a read-only snapshot. Readers never block the writer or each other.
  LMDB allows `MaxReaders` (1024) at once, counting open streams.
- `WriteAsync(tx => ...)` hands the job to `LightningWriter`, which runs write jobs one at a time, in the order
  they were submitted. Jobs that queue while a commit is in flight are committed together, up to `MaxBatch` (64),
  each in a nested transaction so one that throws is rolled back alone. A job that finds nothing ahead of it runs
  on the caller's thread.
- Everything a job reads and writes is one transaction. A check and the write that depends on it (a free dbref and
  the object that takes it, a migration mark and the migration) belong in the same job.

`SHARPMUSH_LIGHTNING_SYNC` sets how hard a commit pushes on the disk (`LightningSyncMode`).

## Tables and Keys

`Store/Tables.cs` declares every core table. A table's name is what LMDB stores, so renaming one is a migration.

| Kind | Declared with | Holds |
|---|---|---|
| Node | `TableDef.Node("obj")` | key → one value |
| Index | `TableDef.Index("obj.name", duplicates: true)` | a lookup key → the key of a node row, kept in step with it |
| Edge | `TableDef.Edge("loc", ...)` | two tables, `e.loc` (from → to) and `r.loc` (to → from); the object-delete cascade walks every pair |

`Keys` (in `SharpMUSH.Library.Plugins.Storage.Lightning`, part of the plugin contract) builds key bytes: a dbref is
eight bytes big-endian so numeric order is key order, strings are UTF-8, and composites join parts with `0x00`.
Plugins open their own tables through `ILightningStorageAccessor`; those are not in `Tables`.

### Id sets

`id.set` holds named sets of ids and places on objects (`IIdSetStore`), a row per block of 1,024. Its key is
dbref, `0x00`, name, `0x00`, the number of axes and the block's number (`IdBlockKey`). A plain id's
block is `id / 1024`. A place's block is a 32 by 32 square of its first two axes at one value of each further axis, so
a view of a map reads a few rows. The value is `IdBlock`'s: a tag alone when every id is in, else a list, runs or 128
bytes of bits, whichever is shortest. Comparing sets is `AND` and `AND NOT` over blocks of the same key.

`id.def` has a row for each set name the game defines, with its owner's number and creation time. Control of that object is
the permission to use the sets of that name, on any holder (`IdSets.UsableAsync`), as control of a feed kind's owner is for
its feeds. Removing a name seeks from holder to holder to delete its rows without reading the other sets.

## Values: Records, Codec, RecordTable and RecordTx

A row's value is a JSON record from `Records/`, serialized by `Codec` through the source-generated
`LightningJsonContext`. Each table that holds records declares its record type in `Tables` as a `RecordTable<T>`,
with that type's generated metadata:

```csharp
public static readonly RecordTable<FeedRecord> Feed = TableDef.Node("feed").Holding(Codec.Types.FeedRecord);
```

The `RecordTx` helpers on `ITx` take only a `RecordTable<T>`, so the compiler infers the record type from the
table and refuses a read or write as any other type. A table holding rows of several kinds (`Meta`) stays a plain
`TableDef` and gets a typed view per kind (`MetaMigrations`, `MetaDictionaryStates`, `MetaDictionaryRuns`); so does a
partial read of a row (`ObjHeader` reads `Obj` as its header fields). A `RecordTable<T>` converts to its `TableDef`
for the byte-level calls (`Put`, `Delete`, `Range`, `Dups`).

| Helper | Gives |
|---|---|
| `FindRecord(table, key)` | the record or `NotFound`, as a `Found<T>` |
| `TryGetRecord(table, key, out record)` | the record, for code that goes on to write |
| `GetRecord(table, key)` | the record or `null`, for a default with `??` |
| `PutRecord(table, key, record)` | writes the record |
| `UpdateRecord(table, key, change)` | rewrites the record if there is one; `false` if not |
| `Records(table, prefix)` | every record under a key prefix, in key order (`[]` for the whole table) |
| `RecordEntries(table, prefix)` | the same, with each key |
| `RecordsReverse(table, prefix)` | the same, last key first |
| `DupRecords(table, key)` | every duplicate value under one key, as records |
| `tx.Range(table, prefix).ToList().AsRecords(table)` | a write job's scan of the table it changes: the list holds bytes, decoded one at a time |

A `Found<T>` is mapped, filtered and chained without unpacking it (`FoundQuery`: `Select`, `Where`, `SelectMany`,
so query syntax works too). A `NotFound` passes through every step:

```csharp
public ValueTask<Found<SharpFeed>> GetFeedAsync(string kind, string key, CancellationToken cancellationToken = default)
	=> ReadValueTask(tx => tx.FindRecord(Tables.Feed, FeedKey(kind, key)).Select(ToFeed));

from record in tx.FindRecord(Tables.FeedMember, MemberKey(kind, key, member.Number))
where record.CreationTime == creation
select ToMember(member.Number, record)

tx.UpdateRecord(Tables.Account, Keys.Str(key), record => WithNextCredentialEpoch(record) with { PasswordHash = newHash });

var state = tx.GetRecord(Tables.State, StateKey) ?? new ServerStateRecord();
```

A new record type gets a `[JsonSerializable]` line on `LightningJsonContext`, which is what gives `Codec.Types` its property. Null fields are left out of the JSON.

Attribute values, mail and feed lines are compressed with zstd dictionaries per kind
(`LightningDatabase.ValueCompression.cs`); those go through `EncodeValue` and their own readers.

## Reading from the mapped page

LMDB hands a read back as a span over the memory-mapped file, valid until the transaction ends or the next
write in it. `INativeTx` (`Store/LightningStore.Native.cs`, provider-internal; reach it with `tx.Native()`) exposes
those spans. It is not on `ITx`, because `ITx` is part of the plugin contract.

| Member | Does |
|---|---|
| `TryGetSpan(table, key, out value)` | one value, as a span; no copy |
| `Scan(table, prefix, from, visit)` | walks keys under a prefix from `from`, handing each key and value to `visit` as spans; `visit` returns `false` to stop |
| `DupDbrefs(table, key, into)` | every dbref under a key of a fixed-size duplicate table, a whole page per call (`MDB_GET_MULTIPLE`) |
| `PutInOrder(table, key, value)` | appends a row whose key sorts after every other (`MDB_APPEND`); a key out of order is put normally |

A span never leaves the callback or the statement that read it: decode it or copy it there. Nothing that holds
one may await or yield.

What uses them:

- `Dups` and the paged duplicate streams read fixed-size duplicate tables (`fixedDuplicates: true`, eight-byte dbrefs) a page at a
  time. Variable-size duplicates still walk value by value.
- `FindRecord`, `TryGetRecord`, `GetRecord` and `Records` on a table without duplicates decode JSON straight from the
  page. `Records` reads in chunks of 64 so the reader is never held across a `yield`.
- Attribute values are copied before they are decoded: a compressed one may need its dictionary read first, and
  that read ends the span's lifetime.
- Audit rows, recorded rolls and feed message ids take ids from a counter, so each new key sorts last; they are written
  with `PutRecordInOrder` / `PutInOrder`.

## Reads and async

LMDB has no asynchronous API: a read is a page fault on the mapped file, and a read transaction is cheap. The
environment is opened with `MDB_NOTLS`, so a read transaction may move between threads, but the store's gate
(`ReaderWriterLockSlim`) is thread-affine: it is never held across an await.

- A read is one `Read(tx => ...)` that returns before any await, and sees one moment.
- A stream (`RangeAsync`, `RangeMapAsync`, `DupsMapAsync`) takes one read transaction when it begins and reads
  every page from it, so the whole stream sees the world as it was at that moment, like one `Read`. A write
  that commits while it runs is in none of it; a write committed before it began is in all of it. Pages start
  at 16 entries and double, so a consumer that stops early reads little. The gate is taken per page, on
  whatever thread reads it (`LightningStore.StreamSnapshot.cs`).
- Closing the world (shutdown, `SwapDirectory`, `WipeDirectory`) ends every open stream's transaction first;
  the stream's next page throws `ObjectDisposedException` rather than read a different world.
- Each open stream holds one of the `MaxReaders` slots. A stream never waits for one, since streams nest and
  waiting could deadlock; past the limit it fails with `ReadersFull` like any read. While a stream is open, LMDB cannot reuse the pages it can still see, so a consumer should finish or dispose
  its stream promptly (`await foreach` does).

## Counters

Ids that only grow (`next_dbref`, `next_mail`, `next_wiki`, `next_roll`, `next_account_id`, `next_arrival`) are
`MetaCounter`s in `Counters`. `Take(tx)` hands out the next id inside the caller's write job; `Raise(tx, highest)`
moves a counter past ids found on disk, as `RecomputeCountersAsync` does after a staged world is promoted. Dbrefs
come from `AllocateDbref`, which takes a free number before the counter.

## Migrations and the world format

`LightningDatabase.CoreMigrations` lists every core migration in the order it runs, with the world format it brings
a world to. The world is stamped with the last one's format, and a server refuses a world stamped newer than its own.

- `CoreMigration.InOneWriteJob(format, id, body)` runs the body in one write job, skips it when its mark is
  there, and writes the mark in the same job.
- `CoreMigration.FormatOnly(format, id)` changes no row; it moves the format so an older server refuses a world
  that holds data it would misread.
- `MigrationMarks` reads and writes the `mig:<id>` rows. Clearing a mark makes its migration run again on the next start.

A change to what the provider stores is a new entry at the end of `CoreMigrations` with the next format.
`WorldFormatTests` and `UpgradePathTests` hold that rule.

## LightningDatabase

`LightningDatabase` is one partial class implementing every storage interface. Each `LightningDatabase.<Area>.cs`
file holds one area: its key layouts, its reads, and its write jobs. Rules every area follows:

- A read that never waits is handed back with `ReadTask` / `ReadValueTask` (`Store.Read` as a finished task).
- Every time the provider stamps comes from `NowUnixMs()`, the injected `TimeProvider`, never the machine clock.
- Work that must be atomic is one write job; helpers that take an `ITx` do their part inside the caller's job.
- Index rows are written and deleted in the same job as the row they point at.
- Object relations resolve through the host's `IObjectRelationLoader`, so an object handed back is the one the
  Mediator cache holds.
