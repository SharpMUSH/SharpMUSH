using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="IObjectStore"/>: object identity and structure.
/// </summary>
public partial class LightningDatabase
{
	#region Object CRUD

	/// <summary>
	/// Resolves the optional creation/modification stamps an importer may supply: absent means now,
	/// and an absent modification time matches the creation time, which is what every freshly created
	/// object has anyway. No object is created at <see cref="GoneCreationTime"/> or before it, so a lock
	/// naming a gone object never matches the next holder of its number.
	/// </summary>
	private (long Created, long Modified) Timestamps(long? creationTime, long? modifiedTime)
	{
		var created = creationTime is > GoneCreationTime ? creationTime.Value : NowUnixMs();
		return (created, modifiedTime ?? created);
	}

	public async ValueTask<DBRef> CreatePlayerAsync(string name, string password, DBRef location, DBRef home, int quota,
		string? salt = null, long? creationTime = null, long? modifiedTime = null, int? requestedDbref = null,
		CancellationToken cancellationToken = default)
	{
		var (created, modified) = Timestamps(creationTime, modifiedTime);
		// Hashed before the write: PBKDF2 costs tens of milliseconds, and every other write in the game
		// waits on the writer for as long as a transaction is open.
		var hashedPassword = salt != null ? password : _passwordService.HashPassword(password);

		return await Store.WriteAsync(tx =>
		{
			var dbref = AllocateDbrefFor(tx, requestedDbref);

			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), new ObjectRecord
			{
				Name = name,
				Type = DatabaseConstants.TypePlayer,
				Aliases = [],
				CreationTime = created,
				ModifiedTime = modified,
				PasswordHash = hashedPassword,
				PasswordSalt = salt ?? "",
				Quota = quota,
				Warnings = null,
				Locks = new Dictionary<string, LockRecord>()
			});
			tx.Put(Tables.ObjName, Keys.Lower(name), Keys.Dbref(dbref));
			IndexObjectType(tx, DatabaseConstants.TypePlayer, dbref);

			// A player owns itself, as in the migration seed.
			SetSingleEdge(tx, Tables.Owner, dbref, dbref);
			SetLocation(tx, dbref, location.Number);
			SetSingleEdge(tx, Tables.Home, dbref, home.Number);

			return new DBRef((int)dbref, created);
		}, cancellationToken);
	}

	public async ValueTask<DBRef> CreateRoomAsync(string name, SharpPlayer creator, long? creationTime = null,
		long? modifiedTime = null, int? requestedDbref = null, CancellationToken cancellationToken = default)
	{
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(creationTime, modifiedTime);

		return await Store.WriteAsync(tx => WriteRoom(tx, AllocateDbrefFor(tx, requestedDbref), name, ownerKey, now, modified),
			cancellationToken);
	}

	/// <summary>
	/// As <see cref="CreateRoomAsync"/>, but into the dbref the caller names rather than the next one
	/// the counter hands out. See <see cref="AllocateDbrefAt"/> for which ids are free to take;
	/// allocation and object write share the one transaction, so two callers racing for the same hole
	/// cannot both be told they got it.
	/// </summary>
	public async ValueTask<Result<DBRef>> CreateRoomAtAsync(DBRef requested, string name, SharpPlayer creator,
		long? modifiedTime = null, CancellationToken cancellationToken = default)
	{
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(null, modifiedTime);

		return await Store.WriteAsync<Result<DBRef>>(tx =>
		{
			if (AllocateDbrefAt(tx, requested.Number) is not { } dbref)
			{
				return new Error<string>(ErrorMessages.Returns.InvalidDbref);
			}

			return WriteRoom(tx, dbref, name, ownerKey, now, modified);
		}, cancellationToken);
	}

	/// <inheritdoc />
	public ValueTask<bool> IsDbrefAvailableAsync(DBRef requested, CancellationToken cancellationToken = default)
		=> ValueTask.FromResult(Store.Read(tx => MayTake(tx, requested.Number)));

	/// <summary>The room rows themselves, once a dbref has been settled on.</summary>
	private static DBRef WriteRoom(ITx tx, long dbref, string name, long ownerKey, long now, long modified)
	{
		tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), new ObjectRecord
		{
			Name = name,
			Type = DatabaseConstants.TypeRoom,
			Aliases = [],
			CreationTime = now,
			ModifiedTime = modified,
			Quota = 0,
			Warnings = null,
			Locks = new Dictionary<string, LockRecord>()
		});
		tx.Put(Tables.ObjName, Keys.Lower(name), Keys.Dbref(dbref));
		IndexObjectType(tx, DatabaseConstants.TypeRoom, dbref);

		// Rooms carry no location/home edge of their own; LinkRoomAsync sets a drop-to later.
		SetSingleEdge(tx, Tables.Owner, dbref, ownerKey);

		return new DBRef((int)dbref, now);
	}

	public async ValueTask<DBRef> CreateThingAsync(string name, AnySharpContainer location, SharpPlayer creator,
		AnySharpContainer home, long? creationTime = null, long? modifiedTime = null, int? requestedDbref = null,
		CancellationToken cancellationToken = default)
	{
		var locKey = (long)location.Object().Key;
		var homeKey = (long)home.Object().Key;
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(creationTime, modifiedTime);

		return await Store.WriteAsync(
			tx => WriteThing(tx, AllocateDbrefFor(tx, requestedDbref), name, locKey, homeKey, ownerKey, now, modified),
			cancellationToken);
	}

	/// <summary>
	/// As <see cref="CreateThingAsync"/>, but into the dbref the caller names rather than the next one
	/// the counter hands out. The id must be free to take — see <see cref="AllocateDbrefAt"/> for what
	/// that means here and how it relates to PennMUSH's free list — and when it is not, nothing at all
	/// is written and the error says so. Allocation and object write share the one transaction, so two
	/// callers racing for the same hole cannot both be told they got it.
	/// </summary>
	public async ValueTask<Result<DBRef>> CreateThingAtAsync(DBRef requested, string name, AnySharpContainer location,
		SharpPlayer creator, AnySharpContainer home, long? modifiedTime = null,
		CancellationToken cancellationToken = default)
	{
		var locKey = (long)location.Object().Key;
		var homeKey = (long)home.Object().Key;
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(null, modifiedTime);

		return await Store.WriteAsync<Result<DBRef>>(tx =>
		{
			if (AllocateDbrefAt(tx, requested.Number) is not { } dbref)
			{
				return new Error<string>(ErrorMessages.Returns.InvalidDbref);
			}

			return WriteThing(tx, dbref, name, locKey, homeKey, ownerKey, now, modified);
		}, cancellationToken);
	}

	/// <summary>The thing rows themselves, once a dbref has been settled on.</summary>
	private static DBRef WriteThing(ITx tx, long dbref, string name, long locKey, long homeKey, long ownerKey,
		long now, long modified)
	{
		tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), new ObjectRecord
		{
			Name = name,
			Type = DatabaseConstants.TypeThing,
			Aliases = [],
			CreationTime = now,
			ModifiedTime = modified,
			Quota = 0,
			Warnings = null,
			Locks = new Dictionary<string, LockRecord>()
		});
		tx.Put(Tables.ObjName, Keys.Lower(name), Keys.Dbref(dbref));
		IndexObjectType(tx, DatabaseConstants.TypeThing, dbref);

		SetLocation(tx, dbref, locKey);
		SetSingleEdge(tx, Tables.Home, dbref, homeKey);
		SetSingleEdge(tx, Tables.Owner, dbref, ownerKey);

		return new DBRef((int)dbref, now);
	}

	public async ValueTask<DBRef> CreateExitAsync(string name, string[] aliases, AnySharpContainer location,
		SharpPlayer creator, long? creationTime = null, long? modifiedTime = null, int? requestedDbref = null,
		CancellationToken cancellationToken = default)
	{
		var locKey = (long)location.Object().Key;
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(creationTime, modifiedTime);

		return await Store.WriteAsync(
			tx => WriteExit(tx, AllocateDbrefFor(tx, requestedDbref), name, aliases, locKey, ownerKey, now, modified),
			cancellationToken);
	}

	/// <summary>
	/// As <see cref="CreateExitAsync"/>, but into the dbref the caller names rather than the next one
	/// the counter hands out. See <see cref="AllocateDbrefAt"/> for which ids are free to take;
	/// allocation and object write share the one transaction, so two callers racing for the same hole
	/// cannot both be told they got it.
	/// </summary>
	public async ValueTask<Result<DBRef>> CreateExitAtAsync(DBRef requested, string name, string[] aliases,
		AnySharpContainer location, SharpPlayer creator, long? modifiedTime = null,
		CancellationToken cancellationToken = default)
	{
		var locKey = (long)location.Object().Key;
		var ownerKey = (long)creator.Object.Key;
		var (now, modified) = Timestamps(null, modifiedTime);

		return await Store.WriteAsync<Result<DBRef>>(tx =>
		{
			if (AllocateDbrefAt(tx, requested.Number) is not { } dbref)
			{
				return new Error<string>(ErrorMessages.Returns.InvalidDbref);
			}

			return WriteExit(tx, dbref, name, aliases, locKey, ownerKey, now, modified);
		}, cancellationToken);
	}

	/// <summary>The exit rows themselves, once a dbref has been settled on.</summary>
	private DBRef WriteExit(ITx tx, long dbref, string name, string[] aliases, long locKey, long ownerKey,
		long now, long modified)
	{
		// The list as SyncAliases would read it back from ALIAS.
		aliases = PlayerAliases.Split(string.Join(PlayerAliases.Delimiter, aliases));
		tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), new ObjectRecord
		{
			Name = name,
			Type = DatabaseConstants.TypeExit,
			Aliases = aliases,
			CreationTime = now,
			ModifiedTime = modified,
			Quota = 0,
			Warnings = null,
			Locks = new Dictionary<string, LockRecord>()
		});
		tx.Put(Tables.ObjName, Keys.Lower(name), Keys.Dbref(dbref));
		IndexObjectType(tx, DatabaseConstants.TypeExit, dbref);
		foreach (var alias in aliases)
		{
			tx.Put(Tables.ObjName, Keys.Lower(alias), Keys.Dbref(dbref));
		}

		// create.c:151-153: the aliases are the exit's ALIAS attribute, which every later write keeps the
		// record in step with (SyncAliases).
		if (aliases.Length > 0)
		{
			var list = MString.Plain(string.Join(PlayerAliases.Delimiter, aliases));
			WriteAttributePath(tx, dbref, DatabaseConstants.TypeExit, new PreparedAttributeWrite(
				[PlayerAliases.AttributeName], Keys.Str(MarkupTextSerializer.Serialize(list)), ownerKey, [], list),
				WatchedAttributes.None.Names, out _);
		}

		// The exit's own location is its source room (at_location, same table Location() reads).
		// The room->exit direction is a second, dedicated edge (Tables.Exit) so "exits at this
		// room" is a cheap point lookup instead of a type-filtered scan of every reverse-location
		// entry, which a flat key-value store cannot afford.
		SetLocation(tx, dbref, locKey);
		PutEdge(tx, Tables.Exit, locKey, dbref);
		SetSingleEdge(tx, Tables.Owner, dbref, ownerKey);

		return new DBRef((int)dbref, now);
	}

	#endregion

	#region Links, Locks, Player Operations

	public async ValueTask<bool> LinkExitAsync(SharpExit exit, AnySharpContainer location, CancellationToken cancellationToken = default)
	{
		var dbref = (long)exit.Object.Key;
		var destKey = (long)location.Object().Key;
		await Store.WriteAsync(tx => SetSingleEdge(tx, Tables.Home, dbref, destKey), cancellationToken);
		return true;
	}

	public async ValueTask<bool> UnlinkExitAsync(SharpExit exit, CancellationToken cancellationToken = default)
	{
		var dbref = (long)exit.Object.Key;
		return await Store.WriteAsync(tx =>
		{
			var existed = GetSingleEdge(tx, Tables.Home.Forward, dbref) is not null;
			SetSingleEdge(tx, Tables.Home, dbref, null);
			return existed;
		}, cancellationToken);
	}

	public async ValueTask<bool> LinkRoomAsync(SharpRoom room, AnyOptionalSharpContainer location, CancellationToken cancellationToken = default)
	{
		if (location is not AnySharpContainer destination)
		{
			return await UnlinkRoomAsync(room, cancellationToken);
		}

		var dbref = (long)room.Object.Key;
		var destKey = (long)destination.Object().Key;
		await Store.WriteAsync(tx => SetSingleEdge(tx, Tables.Home, dbref, destKey), cancellationToken);
		return true;
	}

	public async ValueTask<bool> UnlinkRoomAsync(SharpRoom room, CancellationToken cancellationToken = default)
	{
		var dbref = (long)room.Object.Key;
		return await Store.WriteAsync(tx =>
		{
			var existed = GetSingleEdge(tx, Tables.Home.Forward, dbref) is not null;
			SetSingleEdge(tx, Tables.Home, dbref, null);
			return existed;
		}, cancellationToken);
	}

	public async ValueTask SetLockAsync(SharpObject target, string lockName, SharpLockData lockData, CancellationToken cancellationToken = default)
	{
		var dbref = (long)target.Key;
		await Store.WriteAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			// Fold rather than copy: the row may predate canonical lock names, and a plain
			// case-insensitive copy constructor would throw on the two spellings of one lock it can
			// still hold. Writing the folded map back is what retires the old spelling on disk.
			var locks = LockNames.Fold(found.Record.Locks);
			locks[LockNames.Canonical(lockName)] =
				new LockRecord { LockString = StampLockKey(tx, lockData.LockString), Flags = lockData.Flags.ToString(), Creator = lockData.Creator?.ToString() };
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with { Locks = locks });
		}, cancellationToken);
	}

	public async ValueTask UnsetLockAsync(SharpObject target, string lockName, CancellationToken cancellationToken = default)
	{
		var dbref = (long)target.Key;
		await Store.WriteAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			// Folding first is what makes @unlock able to clear a lock stored under an old spelling.
			var locks = LockNames.Fold(found.Record.Locks);
			locks.Remove(LockNames.Canonical(lockName));
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with { Locks = locks });
		}, cancellationToken);
	}

	public async ValueTask SetPlayerPasswordAsync(SharpPlayer player, string password, string? salt = null, CancellationToken cancellationToken = default)
	{
		var dbref = (long)player.Object.Key;
		await WriteCredentialsAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			if (found.Record.Type != DatabaseConstants.TypePlayer || found.Record.CreationTime != player.Object.CreationTime)
				throw new InvalidOperationException("The player identity changed before the password write.");
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with
			{
				PasswordHash = password,
				PasswordSalt = salt ?? "",
				PasswordCredentialEpoch = checked(found.Record.PasswordCredentialEpoch + 1)
			});
		}, cancellationToken, character: player.Object.DBRef);
	}

	public async ValueTask SetPlayerQuotaAsync(SharpPlayer player, int quota, CancellationToken cancellationToken = default)
	{
		var dbref = (long)player.Object.Key;
		await Store.WriteAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with { Quota = quota });
		}, cancellationToken);
	}

	public ValueTask<int> GetOwnedObjectCountAsync(SharpPlayer player, CancellationToken cancellationToken = default)
	{
		var count = Store.Read(tx => tx.CountDups(Tables.Owner.Reverse, Keys.Dbref(player.Object.Key)));
		return ValueTask.FromResult(count switch
		{
			// PennMUSH do_quota starts the count at -1 — "a player is never included in his own
			// quota" (src/wiz.c:185-186) — and fun_quota and can_pay_fees measure against the same
			// number. Every player owns itself here (CreatePlayerAsync writes that edge, as the
			// migration seed does), so the self edge is always present and always the one dropped.
			long owned => (int)owned - 1,
			Error<string> error => throw new InvalidOperationException($"Owned-object count for #{player.Object.Key} failed: {error.Value}")
		});
	}

	public ValueTask<int> GetObjectCountAsync(CancellationToken cancellationToken = default)
		=> ValueTask.FromResult((int)Store.Count(Tables.Obj));

	public ValueTask<int> GetChildCountAsync(DBRef parent, CancellationToken cancellationToken = default)
		=> ValueTask.FromResult(CountEdges(Tables.Parent.Reverse, Keys.Dbref(parent.Number), $"Child count for {parent}"));

	public async ValueTask<ObjectTypeCounts> GetObjectTypeCountsAsync(DBRef? owner, CancellationToken cancellationToken = default)
	{
		if (owner is not { } ownerRef)
		{
			// The type index holds one entry per object under its type, so each figure is one duplicate count.
			return Store.Read(tx =>
			{
				int Count(string type) => CountEdges(tx, Tables.ObjType, ObjTypeKey(type), $"{type} count");
				return new ObjectTypeCounts(Count(DatabaseConstants.TypeRoom), Count(DatabaseConstants.TypeExit),
					Count(DatabaseConstants.TypeThing), Count(DatabaseConstants.TypePlayer));
			});
		}

		// One owner's objects come from the owner index, each checked against its forward edge as the owner
		// search filter does, and paged like it.
		var ownerNumber = (long)ownerRef.Number;
		int rooms = 0, exits = 0, things = 0, players = 0;
		await foreach (var (_, record) in IndexedObjectsAsync(Tables.Owner.Reverse, Keys.Dbref(ownerNumber), null, null,
			(tx, dbref, _) => GetSingleEdge(tx, Tables.Owner.Forward, dbref) == ownerNumber, cancellationToken))
		{
			switch (record.Type)
			{
				case DatabaseConstants.TypeRoom: rooms++; break;
				case DatabaseConstants.TypeExit: exits++; break;
				case DatabaseConstants.TypeThing: things++; break;
				case DatabaseConstants.TypePlayer: players++; break;
			}
		}

		return new ObjectTypeCounts(rooms, exits, things, players);
	}

	public ValueTask<int> GetNextDbrefAsync(CancellationToken cancellationToken = default)
		=> ValueTask.FromResult((int)Store.Read(tx => DueFreeNumber(tx) ?? ReadNextDbref(tx)));

	private int CountEdges(TableDef table, byte[] key, string what) => Store.Read(tx => CountEdges(tx, table, key, what));

	/// <summary>A duplicate count, or the failure LMDB reported, thrown: a count that could not be taken is not zero.</summary>
	private static int CountEdges(ITx tx, TableDef table, byte[] key, string what) => tx.CountDups(table, key) switch
	{
		long count => (int)count,
		Error<string> error => throw new InvalidOperationException($"{what} failed: {error.Value}")
	};

	#endregion

	#region Object Retrieval

	public ValueTask<AnyOptionalSharpObject> GetObjectNodeAsync(DBRef dbref, CancellationToken cancellationToken = default)
	{
		var result = Store.Read<AnyOptionalSharpObject>(tx =>
		{
			var found = ReadObject(tx, dbref.Number);
			if (found is null)
			{
				return new None();
			}

			if (dbref.CreationMilliseconds is not null && found.Value.Record.CreationTime != dbref.CreationMilliseconds)
			{
				return new None();
			}

			return Hydrate(found.Value.Dbref, found.Value.Record).WithNoneOption();
		});
		return ValueTask.FromResult(result);
	}

	public ValueTask<SharpObject?> GetBaseObjectNodeAsync(DBRef dbref, CancellationToken cancellationToken = default)
	{
		var result = Store.Read<SharpObject?>(tx =>
		{
			var found = ReadObject(tx, dbref.Number);
			if (found is null)
			{
				return null;
			}

			if (dbref.CreationMilliseconds is not null && found.Value.Record.CreationTime != dbref.CreationMilliseconds)
			{
				return null;
			}

			return MapToSharpObject(found.Value.Dbref, found.Value.Record);
		});
		return ValueTask.FromResult(result);
	}

	public IAsyncEnumerable<SharpPlayer> GetPlayerByNameOrAliasAsync(string name, CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<SharpPlayer>(ct => GetPlayerByNameOrAliasCoreAsync(name, ct));

	/// <summary>Every object filed under <paramref name="name"/> in the name index, read a page of dbrefs at a time.</summary>
	private static List<long> NamedDbrefs(ITx tx, string name)
	{
		var dbrefs = new List<long>();
		tx.Native().DupDbrefs(Tables.ObjName, Keys.Lower(name), dbrefs);
		return dbrefs;
	}

	private async IAsyncEnumerable<SharpPlayer> GetPlayerByNameOrAliasCoreAsync(string name, [EnumeratorCancellation] CancellationToken ct)
	{
		var players = Store.Read(tx => NamedDbrefs(tx, name)
			.Select(dbref => ReadObject(tx, dbref))
			.Where(found => found is not null && found.Value.Record.Type == DatabaseConstants.TypePlayer)
			.Select(found => HydratePlayer(found!.Value.Dbref, found.Value.Record))
			.ToList());

		foreach (var player in players)
		{
			ct.ThrowIfCancellationRequested();
			yield return player;
		}
	}

	public IAsyncEnumerable<DBRef> GetPlayerRefsByNameOrAliasAsync(string name, CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<DBRef>(ct => Store.DupsMapValuesAsync(Tables.ObjName, Keys.Lower(name), (tx, value) =>
		{
			var dbref = Keys.ReadDbref(value);
			return ReadObjectHeader(tx, dbref) is { } header && header.Type == DatabaseConstants.TypePlayer
				? new DBRef((int)dbref, header.CreationTime)
				: (DBRef?)null;
		}, ct: ct));

	public IAsyncEnumerable<SharpObject> GetAllObjectsAsync(CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<SharpObject>(ct => GetAllObjectsCoreAsync(ct));

	private async IAsyncEnumerable<SharpObject> GetAllObjectsCoreAsync([EnumeratorCancellation] CancellationToken ct)
	{
		await foreach (var (key, value) in Store.RangeAsync(Tables.Obj, [], ct: ct))
		{
			yield return MapToSharpObject(Keys.ReadDbref(key), Codec.Deserialize<ObjectRecord>(value));
		}
	}

	public IAsyncEnumerable<AnySharpObject> GetAllTypedObjectsAsync(CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<AnySharpObject>(ct => GetAllTypedObjectsCoreAsync(ct));

	private async IAsyncEnumerable<AnySharpObject> GetAllTypedObjectsCoreAsync([EnumeratorCancellation] CancellationToken ct)
	{
		await foreach (var (key, value) in Store.RangeAsync(Tables.Obj, [], ct: ct))
		{
			var dbref = Keys.ReadDbref(key);
			var record = Codec.Deserialize<ObjectRecord>(value);
			yield return Hydrate(dbref, record);
		}
	}

	public IAsyncEnumerable<SharpObject> GetFilteredObjectsAsync(ObjectSearchFilter filter, CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<SharpObject>(ct => GetFilteredObjectsCoreAsync(filter, ct));

	private async IAsyncEnumerable<SharpObject> GetFilteredObjectsCoreAsync(ObjectSearchFilter filter,
		[EnumeratorCancellation] CancellationToken ct)
	{
		var skip = filter.Skip ?? 0;
		var skipped = 0;
		var yielded = 0;

		await foreach (var (dbref, record) in FilteredCandidatesAsync(filter, ct).WithCancellation(ct))
		{
			if (skipped < skip)
			{
				skipped++;
				continue;
			}

			if (filter.Limit.HasValue && yielded >= filter.Limit.Value)
			{
				yield break;
			}

			yielded++;
			yield return MapToSharpObject(dbref, record);
		}
	}

	/// <summary>
	/// Every object <paramref name="filter"/> matches, in ascending dbref order, inside its dbref bounds.
	/// When the filter names an owner, zone or parent, or exactly one type, the candidates come from the
	/// matching reverse index (<see cref="Tables.Owner"/>, <see cref="Tables.Zone"/>,
	/// <see cref="Tables.Parent"/> reversed, or <see cref="Tables.ObjType"/>) — the smallest of them — so the
	/// work follows that relationship's size rather than the world's. The name pattern, flag and power
	/// predicates have no index; they are tested on each candidate, and a filter with nothing else scans
	/// <see cref="Tables.Obj"/> in its key range as before. Every candidate is tested against the whole
	/// filter, the seeding predicate included, so the seed only narrows where to look.
	/// </summary>
	private IAsyncEnumerable<(long Dbref, ObjectRecord Record)> FilteredCandidatesAsync(ObjectSearchFilter filter,
		CancellationToken ct)
	{
		var needsEdges = NeedsEdgePredicates(filter);
		bool Matches(ITx tx, long dbref, ObjectRecord record)
			=> MatchesRecord(record, filter) && (!needsEdges || MatchesEdges(tx, dbref, record, filter));

		return Store.Read(tx => ChooseFilterSeed(tx, filter)) is { } seed
			? IndexedObjectsAsync(seed.Table, seed.Key, filter.MinDbRef, filter.MaxDbRef, Matches, ct)
			: ScannedObjectsAsync(filter, ct);
	}

	/// <summary>The reverse index with the fewest entries among those the filter's predicates can seed from;
	/// null when none of them applies.</summary>
	private (TableDef Table, byte[] Key)? ChooseFilterSeed(ITx tx, ObjectSearchFilter filter)
	{
		var seeds = new List<(TableDef Table, byte[] Key)>();
		if (filter.Owner is { } owner) seeds.Add((Tables.Owner.Reverse, Keys.Dbref(owner.Number)));
		// An object in the zone as a further zone of its own is not under the zone edge, so the edge seeds only a zone no
		// object holds that way.
		if (filter.Zone is { } zone && !tx.Dups(Tables.ZoneMoreReverse, Keys.Dbref(zone.Number)).Any())
		{
			seeds.Add((Tables.Zone.Reverse, Keys.Dbref(zone.Number)));
		}
		if (filter.Parent is { } parent) seeds.Add((Tables.Parent.Reverse, Keys.Dbref(parent.Number)));
		if (filter.Types is [var type]) seeds.Add((Tables.ObjType, ObjTypeKey(type)));
		if (FlagIndexSeed(tx, filter.HasFlag) is { } flagKey) seeds.Add((Tables.ObjFlag.Reverse, flagKey));
		if (PowerIndexSeed(tx, filter.HasPower) is { } powerKey) seeds.Add((Tables.ObjPower.Reverse, powerKey));
		if (filter.AttributeValue is { } probe && AttributeIndexSeed(tx, probe) is { } indexKey) seeds.Add((Tables.AttrIdx, indexKey));
		if (seeds.Count == 0) return null;

		return seeds.MinBy(seed => tx.CountDups(seed.Table, seed.Key) switch
		{
			long count => count,
			Error<string> => long.MaxValue
		});
	}

	/// <summary>
	/// The <see cref="Tables.ObjFlag"/> reverse key a <c>HasFlag</c> predicate can seed from: the one definition
	/// whose name or alias it is, or — when no definition answers to it — the name itself, under which no current
	/// flag is filed. Null (no seed) when the predicate is absent, when it names an object type (the type-named
	/// flag every object carries is not an edge), or when several definitions answer to it.
	/// </summary>
	private byte[]? FlagIndexSeed(ITx tx, string? hasFlag)
	{
		if (string.IsNullOrEmpty(hasFlag) || IsObjectTypeName(hasFlag))
		{
			return null;
		}

		var answering = FlagDefinitions(tx).Ordered
			.Where(flag => string.Equals(flag.Name, hasFlag, StringComparison.OrdinalIgnoreCase)
				|| flag.Aliases.Any(alias => string.Equals(alias, hasFlag, StringComparison.OrdinalIgnoreCase)))
			.Take(2)
			.ToList();
		return answering switch
		{
			[] => Keys.Upper(hasFlag),
			[var only] => Keys.Upper(only.Name),
			_ => null
		};
	}

	private static bool IsObjectTypeName(string name)
		=> name.Equals(DatabaseConstants.TypePlayer, StringComparison.OrdinalIgnoreCase)
			|| name.Equals(DatabaseConstants.TypeRoom, StringComparison.OrdinalIgnoreCase)
			|| name.Equals(DatabaseConstants.TypeThing, StringComparison.OrdinalIgnoreCase)
			|| name.Equals(DatabaseConstants.TypeExit, StringComparison.OrdinalIgnoreCase);

	/// <summary>As <see cref="FlagIndexSeed"/>, for <c>HasPower</c> over <see cref="Tables.ObjPower"/>.</summary>
	private byte[]? PowerIndexSeed(ITx tx, string? hasPower)
	{
		if (string.IsNullOrEmpty(hasPower))
		{
			return null;
		}

		var answering = PowerDefinitions(tx).Ordered
			.Where(power => string.Equals(power.Name, hasPower, StringComparison.OrdinalIgnoreCase)
				|| power.AllAliases.Any(alias => string.Equals(alias, hasPower, StringComparison.OrdinalIgnoreCase)))
			.Take(2)
			.ToList();
		return answering switch
		{
			[] => Keys.Upper(hasPower),
			[var only] => Keys.Upper(only.Name),
			_ => null
		};
	}

	/// <summary>
	/// The unseeded path: <see cref="Tables.Obj"/> from <c>MinDbRef</c> to <c>MaxDbRef</c>, a page of rows per read
	/// transaction. Each row is decoded, and its type and edge predicates tested, inside the page's transaction;
	/// the name predicate — softcode text, possibly a regex — is tested when the consumer reaches the row, so it
	/// answers to the evaluation's budget at that moment and never runs inside a transaction. Pages are separate
	/// snapshots, as in <see cref="IndexedObjectsAsync"/>.
	/// </summary>
	private async IAsyncEnumerable<(long Dbref, ObjectRecord Record)> ScannedObjectsAsync(ObjectSearchFilter filter,
		[EnumeratorCancellation] CancellationToken ct)
	{
		const int pageSize = 256;
		var needsEdges = NeedsEdgePredicates(filter);
		byte[]? after = null;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			var resume = after;
			var (page, last, read, pastMax) = Store.Read(tx =>
			{
				var found = new List<(long Dbref, ObjectRecord Record)>();
				byte[]? lastKey = null;
				var count = 0;
				var entries = resume is not null
					? tx.RangeFrom(Tables.Obj, [], resume, null)
					: filter.MinDbRef is { } min
						? tx.RangeFromKey(Tables.Obj, Keys.Dbref(min))
						: tx.Range(Tables.Obj, []);
				foreach (var (key, value) in entries.Take(pageSize))
				{
					count++;
					lastKey = key;
					var dbref = Keys.ReadDbref(key);
					if (filter.MaxDbRef.HasValue && dbref > filter.MaxDbRef.Value) return (found, lastKey, count, true);
					var record = Codec.Deserialize<ObjectRecord>(value);
					if (MatchesType(record, filter) && (!needsEdges || MatchesEdges(tx, dbref, record, filter))) found.Add((dbref, record));
				}

				return (found, lastKey, count, false);
			});

			foreach (var (dbref, record) in page.Where(entry => MatchesName(entry.Record, filter)))
			{
				yield return (dbref, record);
			}

			if (pastMax || read < pageSize || last is null) yield break;
			after = last;
		}
	}

	/// <summary>
	/// The objects a duplicate index lists under <paramref name="indexKey"/>, ascending, inside
	/// [<paramref name="min"/>, <paramref name="max"/>], that <paramref name="matches"/> admits. Paged like
	/// <see cref="LightningStore.RangeAsync"/>: each page of index entries is read, with the rows it names, in
	/// one transaction, and the next page resumes after the last entry, so no transaction is held across the
	/// consumer's awaits. An index entry whose object is gone is skipped.
	/// </summary>
	internal async IAsyncEnumerable<(long Dbref, ObjectRecord Record)> IndexedObjectsAsync(TableDef index, byte[] indexKey,
		long? min, long? max, Func<ITx, long, ObjectRecord, bool> matches, [EnumeratorCancellation] CancellationToken ct)
	{
		const int pageSize = 256;
		// A negative lower bound encodes above every dbref, which is where the table scan starts too.
		if (min is < 0)
		{
			yield break;
		}

		var after = min is > 0 ? Keys.Dbref(min.Value - 1) : null;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			var (page, last, read, pastMax) = Store.Read(tx =>
			{
				var found = new List<(long, ObjectRecord)>();
				byte[]? lastValue = null;
				var count = 0;
				var entries = after is null ? tx.Range(index, indexKey) : tx.RangeFrom(index, indexKey, indexKey, after);
				foreach (var (key, value) in entries.Take(pageSize))
				{
					// Range matches keys by prefix; only this exact key's duplicates are the seed.
					if (!key.AsSpan().SequenceEqual(indexKey)) return (found, lastValue, count, true);
					count++;
					lastValue = value;
					var dbref = Keys.ReadDbref(value);
					if (max.HasValue && dbref > max.Value) return (found, lastValue, count, true);
					if (ReadObject(tx, dbref) is { } row && matches(tx, dbref, row.Record)) found.Add((dbref, row.Record));
				}

				return (found, lastValue, count, false);
			});

			foreach (var entry in page) yield return entry;
			if (pastMax || read < pageSize || last is null) yield break;
			after = last;
		}
	}

	/// <summary>
	/// The predicates of <paramref name="filter"/> that one already-decoded row answers on its own — type and
	/// name — inside <c>GetFilteredObjectsAsync</c> predicate-for-predicate; see that method and the doc
	/// comment on <c>IObjectStore.GetFilteredObjectsAsync</c> for why each predicate means what it means.
	/// </summary>
	private static bool MatchesRecord(ObjectRecord record, ObjectSearchFilter filter)
		=> MatchesType(record, filter) && MatchesName(record, filter);

	/// <summary>The type predicate of <see cref="MatchesRecord"/>.</summary>
	private static bool MatchesType(ObjectRecord record, ObjectSearchFilter filter)
		=> filter.Types is not { Length: > 0 } types || types.Contains(record.Type);

	/// <summary>The name predicate of <see cref="MatchesRecord"/>.</summary>
	private static bool MatchesName(ObjectRecord record, ObjectSearchFilter filter)
	{
		if (string.IsNullOrEmpty(filter.NamePattern))
		{
			return true;
		}

		return filter.UseRegex
			? RegexNameMatches(record.Name, filter.NamePattern)
			: record.Name.Contains(filter.NamePattern, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// A regex name search's predicate for one row. The pattern is softcode text, so it is built through
	/// <see cref="SharpMUSH.Library.Utilities.SoftcodeRegex"/> — compiled once and shared by every row (and every later search with the
	/// same text), each match bounded by <see cref="SharpMUSH.Library.Utilities.SoftcodeRegex.MatchTimeout"/> — and every row first
	/// checks what is left of the ambient <see cref="SharpMUSH.Library.ParserInterfaces.ExecutionBudget"/>, so a pattern slow on every name
	/// ends the scan when the evaluation's time is up rather than after a fresh timeout per row. An invalid
	/// pattern throws <see cref="RegexParseException"/>, a match that times out
	/// <see cref="RegexMatchTimeoutException"/>; <c>lsearchr()</c> and <c>@search</c> report both.
	/// </summary>
	private static bool RegexNameMatches(string name, string pattern)
	{
		SharpMUSH.Library.ParserInterfaces.ExecutionBudget.Current?.ThrowIfExceeded();
		return SharpMUSH.Library.Utilities.SoftcodeRegex.Create(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).IsMatch(name);
	}

	private static bool NeedsEdgePredicates(ObjectSearchFilter filter)
		=> filter.Owner.HasValue || filter.Zone.HasValue || filter.Parent.HasValue || filter.NoParent
			|| !string.IsNullOrEmpty(filter.HasFlag) || !string.IsNullOrEmpty(filter.HasPower)
			|| filter.AttributeValue is not null;

	/// <summary>The remaining predicates — owner, zone, parent, flag, power — each of which reads an edge table.</summary>
	private bool MatchesEdges(ITx tx, long dbref, ObjectRecord record, ObjectSearchFilter filter)
	{
		if (filter.Owner.HasValue && GetSingleEdge(tx, Tables.Owner.Forward, dbref) != filter.Owner.Value.Number)
		{
			return false;
		}

		if (filter.Zone.HasValue && !ZoneList(tx, dbref).Contains(filter.Zone.Value.Number))
		{
			return false;
		}

		if (filter.Parent.HasValue && GetSingleEdge(tx, Tables.Parent.Forward, dbref) != filter.Parent.Value.Number)
		{
			return false;
		}

		if (filter.NoParent && GetSingleEdge(tx, Tables.Parent.Forward, dbref) is not null)
		{
			return false;
		}

		if (!string.IsNullOrEmpty(filter.HasFlag))
		{
			var hasFlag = string.Equals(record.Type, filter.HasFlag, StringComparison.OrdinalIgnoreCase)
				|| ReadObjectFlags(tx, dbref).Any(flag =>
					string.Equals(flag.Name, filter.HasFlag, StringComparison.OrdinalIgnoreCase)
					|| (flag.Aliases?.Any(alias => string.Equals(alias, filter.HasFlag, StringComparison.OrdinalIgnoreCase)) ?? false));
			if (!hasFlag)
			{
				return false;
			}
		}

		if (!string.IsNullOrEmpty(filter.HasPower))
		{
			var hasPower = ReadObjectPowers(tx, dbref).Any(power => power.AnswersTo(filter.HasPower));
			if (!hasPower)
			{
				return false;
			}
		}

		if (filter.AttributeValue is { } probe && !IndexListsCopy(tx, dbref, probe))
		{
			return false;
		}

		return true;
	}

	public IAsyncEnumerable<SharpPlayer> GetAllPlayersAsync(CancellationToken cancellationToken = default)
		=> new FreshAsyncEnumerable<SharpPlayer>(ct => GetAllPlayersCoreAsync(ct));

	private async IAsyncEnumerable<SharpPlayer> GetAllPlayersCoreAsync([EnumeratorCancellation] CancellationToken ct)
	{
		// The type index lists exactly the players; the row is still checked, so a stale entry yields nothing.
		await foreach (var (dbref, record) in IndexedObjectsAsync(Tables.ObjType, ObjTypeKey(DatabaseConstants.TypePlayer),
			null, null, (_, _, record) => record.Type == DatabaseConstants.TypePlayer, ct).WithCancellation(ct))
		{
			yield return HydratePlayer(dbref, record);
		}
	}

	/// <summary>The <see cref="Tables.ObjType"/> key for one type: the type name and a separator, so no type's
	/// key is a prefix of another's.</summary>
	internal static byte[] ObjTypeKey(string type) => Keys.Concat(Keys.Str(type), Keys.Sep);

	internal static void IndexObjectType(ITx tx, string type, long dbref) => tx.Put(Tables.ObjType, ObjTypeKey(type), Keys.Dbref(dbref));

	#endregion

	#region Object Properties

	public async ValueTask SetObjectName(AnySharpObject obj, MString value, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		var plain = value.ToPlainText();
		await Store.WriteAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			// A player renamed away from a name it also holds as an alias still answers to it: one index
			// row serves both (reset_player_list re-adds the aliases after the name).
			if (!found.Record.Aliases.Contains(found.Record.Name, StringComparer.OrdinalIgnoreCase))
			{
				tx.Delete(Tables.ObjName, Keys.Lower(found.Record.Name), Keys.Dbref(dbref));
			}

			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with { Name = plain });
			tx.Put(Tables.ObjName, Keys.Lower(plain), Keys.Dbref(dbref));
		}, cancellationToken);
	}

	public async ValueTask SetObjectTimestampsAsync(DBRef target, long creationTime, long? modifiedTime = null,
		CancellationToken cancellationToken = default)
		=> await SetObjectTimestampsInListsAsync(target, creationTime, modifiedTime, cancellationToken);

	public async ValueTask<ObjidListChanges> SetObjectTimestampsInListsAsync(DBRef target, long creationTime, long? modifiedTime = null,
		CancellationToken cancellationToken = default)
	{
		var dbref = (long)target.Number;

		return await WriteCredentialsAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			// A stamp at or before GoneCreationTime keeps the one the object has, as Timestamps refuses it.
			var created = creationTime > GoneCreationTime ? creationTime : found.Record.CreationTime;
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref),
				found.Record with { CreationTime = created, ModifiedTime = modifiedTime ?? created });
			return new ObjidListChanges(created == found.Record.CreationTime ? [] : RestampInLists(tx, dbref, created));
		}, cancellationToken, character: target);
	}

	public async ValueTask SetContentHome(AnySharpContent obj, AnySharpContainer home, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		var homeKey = (long)home.Object().Key;
		await Store.WriteAsync(tx => SetSingleEdge(tx, Tables.Home, dbref, homeKey), cancellationToken);
	}

	public ValueTask SetContentLocation(AnySharpContent obj, AnySharpContainer location, CancellationToken cancellationToken = default)
		=> WriteContentLocationAsync(obj, location, cancellationToken);

	public async ValueTask SetObjectParent(AnySharpObject obj, AnySharpObject? parent, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		long? parentKey = parent is null ? null : parent.Object().Key;
		await Store.WriteAsync(tx => SetSingleEdge(tx, Tables.Parent, dbref, parentKey), cancellationToken);
	}

	public ValueTask UnsetObjectParent(AnySharpObject obj, CancellationToken cancellationToken = default)
		=> SetObjectParent(obj, null, cancellationToken);

	public async ValueTask SetObjectZone(AnySharpObject obj, AnySharpObject? zone, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		long? zoneKey = zone is null ? null : zone.Object().Key;
		// The zone named is then its only one, as @chzone leaves it.
		await Store.WriteAsync(tx => SetZoneList(tx, dbref, zoneKey is { } z ? [z] : []), cancellationToken);
	}

	public ValueTask UnsetObjectZone(AnySharpObject obj, CancellationToken cancellationToken = default)
		=> SetObjectZone(obj, null, cancellationToken);

	public async ValueTask SetObjectOwner(AnySharpObject obj, SharpPlayer owner, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		var ownerKey = (long)owner.Object.Key;
		await Store.WriteAsync(tx => SetSingleEdge(tx, Tables.Owner, dbref, ownerKey), cancellationToken);
	}

	public async ValueTask SetObjectWarnings(AnySharpObject obj, WarningType warnings, CancellationToken cancellationToken = default)
	{
		var dbref = (long)obj.Object().Key;
		await Store.WriteAsync(tx =>
		{
			var found = ReadObject(tx, dbref) ?? throw new InvalidOperationException($"Object #{dbref} not found");
			tx.PutRecord(Tables.Obj, Keys.Dbref(dbref), found.Record with { Warnings = ((uint)warnings).ToString() });
		}, cancellationToken);
	}

	#endregion

	#region Object Deletion

	public async ValueTask<bool> DeleteObjectAsync(DBRef dbref, CancellationToken cancellationToken = default)
		=> await DeleteObjectFromListsAsync(dbref, cancellationToken) is ObjidListChanges;

	/// <summary>
	/// Everything a destroy removes: the object's row, its name and type index entries, every edge to or from it, its
	/// mail, page log, memberships and counts. With <paramref name="keepContent"/> its attributes and expanded data
	/// stay under its number, for the recover list; they leave every index all the same.
	/// Its objid leaves every list of object IDs; the answer is those lists.
	/// </summary>
	private List<ObjidListChange> TearDownObject(ITx tx, long n, ObjectRecord record, bool keepContent)
	{
		var key = Keys.Dbref(n);
		if (tx.TryGet(Tables.AccountChar.Reverse, key, out var heldBy))
			AdvanceAccountCredentialEpoch(tx, Keys.ReadStr(heldBy));

		// obj.name: the object's own name and every alias.
		tx.Delete(Tables.ObjName, Keys.Lower(record.Name), key);
		foreach (var alias in record.Aliases)
		{
			tx.Delete(Tables.ObjName, Keys.Lower(alias), key);
		}

		// Attributes: metadata and values live under the same dbref-prefixed key range, and so do their index entries.
		// A retired object keeps its attributes and expanded data under its number, out of every index.
		UnindexCopies(tx, n, Keys.AttrPrefix(n));
		UnlistCopies(tx, n);
		var lists = TakeOutOfLists(tx, n);
		if (!keepContent)
		{
			DeleteObjectContent(tx, n);
		}

		// Permission overrides set on it; its role assignments are an edge pair, cleared below.
		tx.Delete(Tables.ObjPermission, key);
		tx.Delete(Tables.ObjPermissionReach, key);

		// A character's read markers (dbref + 0x00 + scope).
		tx.DeletePrefix(Tables.ReadMarker, Keys.Composite(n, ""));

		// Their copies of logged pages and their page conversations; the other participants keep theirs.
		DeletePageLog(tx, n);

		// Its feed memberships and the taps on its attributes; feeds it owns stay, ownerless, for feed.admin.
		DeleteFeedMemberships(tx, n);

		// Its pose counts.
		DeleteActivitySubject(tx, n);

		// Mail received by this object dies with it (PennMUSH clear_player -> do_mail_purge): the
		// mail row, its sent-index entry (found directly via the row's own Sender field rather than
		// a full-table scan), and the box entry itself. Mail it sent to others survives with a
		// dangling sender (MapRecordToMail resolves that to None), so only that mail's now-meaningless
		// "sent by n" index rows are dropped, not the mail row or the recipient's box entry.
		foreach (var (mailBoxKey, _) in tx.Range(Tables.MailBox, key).ToList())
		{
			var mailId = Keys.ReadDbref(mailBoxKey.AsSpan(mailBoxKey.Length - 8, 8));
			var mailIdKey = Keys.Dbref(mailId);

			if (tx.TryGet(Tables.Mail, mailIdKey, out var mailBytes))
			{
				var mailRecord = ReadMail(tx, mailBytes);
				tx.Delete(Tables.MailSent, MailSentKey(mailRecord.Sender, mailId));
				tx.Delete(Tables.MailSentTo, MailSentToKey(mailRecord.Sender, n, mailId));
				DeleteMailThreadEntry(tx, mailRecord, mailId);
			}

			tx.Delete(Tables.Mail, mailIdKey);
			tx.Delete(Tables.MailBox, mailBoxKey);
		}

		tx.DeletePrefix(Tables.MailSent, key);
		tx.DeletePrefix(Tables.MailSentTo, key);
		tx.DeletePrefix(Tables.MailFolder, key);
		tx.DeletePrefix(Tables.MailCount, key);

		// Channel membership.
		foreach (var (_, chanNameBytes) in tx.Range(Tables.RevChanMember, key).ToList())
		{
			var chanName = Keys.ReadStr(chanNameBytes);
			tx.Delete(Tables.ChanMember, Keys.Composite(chanName, n));
			tx.Delete(Tables.RevChanMember, key, chanNameBytes);
		}

		// Every edge table, both directions: the object's own outbound edges (and their paired
		// inbound counterpart on the other side), plus every inbound edge some other object still
		// holds toward it (and that edge's paired outbound counterpart) — the graph-shaped
		// equivalent of PennMUSH's free_object() db_top sweep that nulls out dangling
		// Zone/Parent/Home/Location references.
		// Location's values carry the arrival order as well as the dbref, so it has its own sweep.
		DeleteLocationEdges(tx, n);
		DeleteZoneListEntries(tx, n);
		foreach (var (forward, reverse) in Tables.EdgePairs.Where(pair => pair != Tables.Location))
		{
			foreach (var to in tx.Dups(forward, key).ToList())
			{
				tx.Delete(reverse, to, key);
			}
			tx.DeletePrefix(forward, key);

			foreach (var from in tx.Dups(reverse, key).ToList())
			{
				tx.Delete(forward, from, key);
			}
			tx.DeletePrefix(reverse, key);
		}

		tx.Delete(Tables.ObjType, ObjTypeKey(record.Type), key);
		tx.Delete(Tables.Obj, key);
		return lists;
	}

	/// <summary>An object's attributes, their count and its expanded data (dbref + 0x00 + type).</summary>
	private static void DeleteObjectContent(ITx tx, long n)
	{
		tx.DeletePrefix(Tables.AttrMeta, Keys.AttrPrefix(n));
		tx.DeletePrefix(Tables.AttrVal, Keys.AttrPrefix(n));
		tx.Delete(Tables.AttrCount, Keys.Dbref(n));
		tx.DeletePrefix(Tables.ExpandedObj, Keys.Composite(n, ""));
		tx.DeletePrefix(Tables.IdSet, Keys.AttrPrefix(n));
	}

	#endregion

	#region Reachability

	public ValueTask<bool> IsReachableViaParentOrZoneAsync(AnySharpObject startObject, AnySharpObject targetObject,
		int maxDepth = 100, CancellationToken cancellationToken = default)
	{
		var start = (long)startObject.Object().Key;
		var target = (long)targetObject.Object().Key;

		var result = Store.Read(tx =>
		{
			// maxDepth <= 0 leaves no traversal budget, not even the zero-hop start == target
			// check below.
			if (maxDepth <= 0)
			{
				return false;
			}

			// reference traversal (`uniqueVertices: 'global', order: 'bfs'` over has_parent and
			// has_zone). A single-path parent-precedence walk can dead-end down the parent chain
			// and miss a target that's only reachable by branching through a zone somewhere
			// along the way.
			var visited = new HashSet<long> { start };
			var queue = new Queue<(long Key, int Depth)>();
			queue.Enqueue((start, 0));

			while (queue.Count > 0)
			{
				var (current, depth) = queue.Dequeue();

				if (current == target)
				{
					return true;
				}

				if (depth >= maxDepth)
				{
					continue;
				}

				var parentKey = GetSingleEdge(tx, Tables.Parent.Forward, current);

				if (parentKey is long p && visited.Add(p))
				{
					queue.Enqueue((p, depth + 1));
				}

				foreach (var z in ZoneList(tx, current).Where(visited.Add))
				{
					queue.Enqueue((z, depth + 1));
				}
			}

			return false;
		});

		return ValueTask.FromResult(result);
	}

	#endregion

	#region Hydration

	/// <summary>Point read of an object's row. Returns <see langword="null"/> when no such dbref exists.</summary>
	internal (long Dbref, ObjectRecord Record)? ReadObject(ITx tx, long dbref)
		=> tx.TryGetRecord<ObjectRecord>(Tables.Obj, Keys.Dbref(dbref), out var record) ? (dbref, record) : null;

	/// <summary>
	/// Sets <paramref name="dbref"/>'s modification time to now, inside the write that modified it: PennMUSH's
	/// <c>ModTime(thing) = mudtime</c> in <c>atr_add</c>, <c>atr_clear</c> (<c>src/attrib.c</c>) and the lock
	/// commands (<c>src/lock.c</c>). A player keeps the one it has, as there.
	/// </summary>
	private void StampModified(ITx tx, long dbref)
	{
		if (ReadObject(tx, dbref) is not { } found || found.Record.Type == DatabaseConstants.TypePlayer)
		{
			return;
		}

		tx.PutRecord(Tables.Obj, Keys.Dbref(dbref),
			found.Record with { ModifiedTime = NowUnixMs() });
	}

	/// <summary>
	/// Point read of an object's row decoding only its <see cref="ObjectHeaderRecord"/> (type and creation
	/// time), for a ref projection that needs no object. Null when no such dbref exists.
	/// </summary>
	internal static ObjectHeaderRecord? ReadObjectHeader(ITx tx, long dbref)
		=> tx.GetRecord(Tables.ObjHeader, Keys.Dbref(dbref));

	/// <summary>The full object id (number and creation time) of <paramref name="dbref"/>, or null when it is gone.</summary>
	internal static DBRef? HeaderRef(ITx tx, long dbref)
		=> ReadObjectHeader(tx, dbref) is { } header ? new DBRef((int)dbref, header.CreationTime) : null;

	/// <summary>
	/// Whether <paramref name="subject"/> still names the stored object: always for a bare number, and for a
	/// full object id only while the stored creation time matches it, so a recycled number reads as gone.
	/// </summary>
	private static bool IsSubject(ITx tx, DBRef subject)
		=> subject.CreationMilliseconds is null
			|| ReadObjectHeader(tx, subject.Number)?.CreationTime == subject.CreationMilliseconds;

	/// <summary>
	/// Builds the typed Library model for an object already read from <see cref="Tables.Obj"/>. Every
	/// relation to another object (owner, location, home, parent, zone, flags, powers, children) is a
	/// lazy loader that opens its own <see cref="LightningStore.Read{T}"/> when a caller actually asks
	/// for it. Nothing here reads the store, so this takes no transaction: a caller already holding one
	/// passes nothing, and a scan hydrating row by row needs to open none.
	/// </summary>
	internal AnySharpObject Hydrate(long dbref, ObjectRecord record)
	{
		var sharpObj = MapToSharpObject(dbref, record);

		return record.Type.ToUpperInvariant() switch
		{
			DatabaseConstants.TypePlayer => BuildPlayer(dbref, record, sharpObj),
			DatabaseConstants.TypeRoom => BuildRoom(dbref, sharpObj),
			DatabaseConstants.TypeThing => BuildThing(dbref, sharpObj),
			DatabaseConstants.TypeExit => BuildExit(dbref, record, sharpObj),
			_ => throw new ArgumentException($"Invalid Object Type: '{record.Type}'")
		};
	}

	/// <summary>
	/// <see cref="Hydrate"/> for a record the caller has already checked is a player, typed as one.
	/// </summary>
	internal SharpPlayer HydratePlayer(long dbref, ObjectRecord record)
		=> BuildPlayer(dbref, record, MapToSharpObject(dbref, record));

	/// <summary>
	/// <see cref="Hydrate"/> for a record the caller has already checked is an exit, typed as one.
	/// </summary>
	internal SharpExit HydrateExit(long dbref, ObjectRecord record)
		=> BuildExit(dbref, record, MapToSharpObject(dbref, record));

	private SharpObject MapToSharpObject(long dbref, ObjectRecord record)
	{
		// Every hydration path (Hydrate, HydratePlayer, HydrateExit, the base-object reads) builds its
		// SharpObject here, so this is the one place a full hydration is counted.
		ObjectStats.Hydrated(dbref);
		var type = record.Type;

		return new SharpObject
		{
			Id = dbref.ToString(),
			Key = (int)dbref,
			Name = record.Name,
			Type = type,
			CreationTime = record.CreationTime,
			ModifiedTime = record.ModifiedTime,
			Warnings = ParseWarnings(record.Warnings),
			Locks = MapLocks(record.Locks),
			Flags = FlagsOf(dbref, type),
			Powers = PowersOf(dbref),
			Grants = new(ct => GrantsRelation(dbref, type, ct)),
			// Attributes: the object's own top level, and the whole tree, both streamed from the
			// dbref-prefixed attr.meta range (see LightningDatabase.Attributes.cs).
			Attributes = new(() => new FreshAsyncEnumerable<SharpAttribute>(ct => TopLevelAttributesCoreAsync(dbref, ct))),
			LazyAttributes = new(() => new FreshAsyncEnumerable<LazySharpAttribute>(ct => TopLevelLazyAttributesCoreAsync(dbref, ct))),
			AllAttributes = new(() => new FreshAsyncEnumerable<SharpAttribute>(ct => AllAttributesCoreAsync(dbref, ct))),
			LazyAllAttributes = new(() => new FreshAsyncEnumerable<LazySharpAttribute>(ct => AllLazyAttributesCoreAsync(dbref, ct))),
			Owner = new(ct => OwnerRelation(dbref, ct)),
			Parent = new(ct => ParentRelation(dbref, ct)),
			Zone = new(ct => ZoneRelation(dbref, ct)),
			Children = new(() => new FreshAsyncEnumerable<SharpObject>(ct => GetChildrenCoreAsync(dbref, ct)))
		};
	}

	private SharpPlayer BuildPlayer(long dbref, ObjectRecord record, SharpObject sharpObj) => new()
	{
		Id = dbref.ToString(),
		Object = sharpObj,
		Aliases = record.Aliases,
		PasswordHash = record.PasswordHash ?? "",
		PasswordCredentialEpoch = record.PasswordCredentialEpoch,
		PasswordSalt = record.PasswordSalt,
		Quota = (int)record.Quota,
		Location = new(ct => LocationRelation(dbref, ct)),
		Home = new(ct => HomeRelation(dbref, ct))
	};

	private SharpRoom BuildRoom(long dbref, SharpObject sharpObj) => new()
	{
		Id = dbref.ToString(),
		Object = sharpObj,
		// A room's "Location" is its drop-to, which reuses the home edge — there is no distinct
		// drop-to table.
		Location = new(ct => DropToRelation(dbref, ct))
	};

	private SharpThing BuildThing(long dbref, SharpObject sharpObj) => new()
	{
		Id = dbref.ToString(),
		Object = sharpObj,
		Location = new(ct => LocationRelation(dbref, ct)),
		Home = new(ct => HomeRelation(dbref, ct))
	};

	private SharpExit BuildExit(long dbref, ObjectRecord record, SharpObject sharpObj) => new()
	{
		Id = dbref.ToString(),
		Object = sharpObj,
		Aliases = record.Aliases,
		// Source room: the at_location edge, same as a player/thing's Location.
		Location = new(ct => LocationRelation(dbref, ct)),
		// Destination: the has_home edge, absent on a freshly @open'd or @unlink'd exit — reused
		// rather than a dedicated destination table.
		Home = new(ct => ExitDestinationRelation(dbref, ct))
	};

	/// <summary>
	/// The container an object sits in, through <see cref="IObjectRelationLoader"/> when the host supplied
	/// one so the answer comes from the object cache rather than a fresh hydration, and straight off the
	/// location edge otherwise (a staging world, which has no host cache to answer from).
	/// </summary>
	private Task<AnySharpContainer> LocationRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.LocationOf(dbref.ToString(), dbref.ToString(), ct)
			: Task.FromResult(GetRequiredContainerRelation(Tables.Location.Forward, dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for the home edge.</summary>
	private Task<AnySharpContainer> HomeRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.HomeOf(dbref.ToString(), dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetRequiredContainerRelation(Tables.Home.Forward, dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for the object's grants.</summary>
	private Task<Library.Authorization.ObjectGrants> GrantsRelation(long dbref, string type, CancellationToken ct)
	{
		var isPlayer = string.Equals(type, DatabaseConstants.TypePlayer, StringComparison.OrdinalIgnoreCase);
		return _relations is { } r
			? r.GrantsOf((int)dbref, isPlayer, ct)
			: Library.Authorization.ObjectGrantsReader.ReadAsync(this, this, (int)dbref, isPlayer, ct);
	}

	/// <summary>Same routing as <see cref="LocationRelation"/>, for the owner edge.</summary>
	private Task<SharpPlayer> OwnerRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.OwnerOf(dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetOwnerCore(dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for the parent edge.</summary>
	private Task<AnyOptionalSharpObject> ParentRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.ParentOf(dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetOptionalRelatedCore(Tables.Parent.Forward, dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for the zone edge.</summary>
	private Task<AnyOptionalSharpObject> ZoneRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.ZoneOf(dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetOptionalRelatedCore(Tables.Zone.Forward, dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for a room's drop-to (reuses the home edge).</summary>
	private Task<AnyOptionalSharpContainer> DropToRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.DropToOf(dbref.ToString(), dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetOptionalContainerRelation(Tables.Home.Forward, dbref));

	/// <summary>Same routing as <see cref="LocationRelation"/>, for an exit's destination (reuses the home edge).</summary>
	private Task<AnyOptionalSharpContainer> ExitDestinationRelation(long dbref, CancellationToken ct)
		=> _relations is { } r
			? r.ExitDestinationOf(dbref.ToString(), dbref.ToString(), (int)dbref, ct)
			: Task.FromResult(GetOptionalContainerRelation(Tables.Home.Forward, dbref));

	private SharpPlayer GetOwnerCore(long dbref) => Store.Read(tx =>
	{
		var ownerDbref = GetSingleEdge(tx, Tables.Owner.Forward, dbref)
			?? throw new InvalidOperationException($"No owner found for #{dbref}");
		var found = ReadObject(tx, ownerDbref)
			?? throw new InvalidOperationException($"No object record found for owner of #{dbref}");
		return Hydrate(found.Dbref, found.Record) is SharpPlayer owner
			? owner
			: throw new InvalidOperationException($"The owner of #{dbref} is not a player");
	});

	private AnyOptionalSharpObject GetOptionalRelatedCore(TableDef forward, long dbref) => Store.Read<AnyOptionalSharpObject>(tx =>
	{
		var relatedDbref = GetSingleEdge(tx, forward, dbref);
		if (relatedDbref is null)
		{
			return new None();
		}

		var found = ReadObject(tx, relatedDbref.Value);
		return found is null
			? new None()
			: Hydrate(found.Value.Dbref, found.Value.Record).WithNoneOption();
	});

	private AnySharpContainer GetRequiredContainerRelation(TableDef forward, long dbref) => Store.Read(tx =>
	{
		var destDbref = GetSingleEdge(tx, forward, dbref)
			?? throw new InvalidOperationException($"No location found for #{dbref}");
		var found = ReadObject(tx, destDbref)
			?? throw new InvalidOperationException($"No object record found for #{destDbref}");
		return RelatedContainer(Hydrate(found.Dbref, found.Record));
	});

	private AnyOptionalSharpContainer GetOptionalContainerRelation(TableDef forward, long dbref) => Store.Read<AnyOptionalSharpContainer>(tx =>
	{
		var destDbref = GetSingleEdge(tx, forward, dbref);
		if (destDbref is null)
		{
			return new None();
		}

		var found = ReadObject(tx, destDbref.Value);
		return found is null
			? new None()
			: RelatedContainer(Hydrate(found.Value.Dbref, found.Value.Record)).WithNoneOption();
	});

	/// <summary>A location or home edge never points at an exit; one that does is a corrupt edge.</summary>
	private static AnySharpContainer RelatedContainer(AnySharpObject related) => related.AsOptionalContainer switch
	{
		AnySharpContainer container => container,
		None => throw new InvalidOperationException($"#{related.Object().DBRef.Number} is an exit, not a container")
	};

	private IAsyncEnumerable<SharpObject> GetChildrenCoreAsync(long dbref, CancellationToken ct)
		=> Store.DupsMapAsync(Tables.Parent.Reverse, Keys.Dbref(dbref), ReadSharpObject, ct: ct);

	/// <summary>Through <see cref="IObjectRelationLoader"/> when the host supplied one, which may keep the read.</summary>
	private Lazy<IAsyncEnumerable<SharpObjectFlag>> FlagsOf(long dbref, string type) => new(() =>
	{
		// One reader per object, not one per flag question.
		Func<SharpObjectFlag[]> read = () => ReadFlagsNow(dbref, type);
		return new FreshAsyncList<SharpObjectFlag>(_relations is { } r ? () => r.FlagsOf((int)dbref, type, read) : read);
	});

	/// <summary>The object's stored flags, then the one for its type, in one read.</summary>
	private SharpObjectFlag[] ReadFlagsNow(long dbref, string type)
	{
		var flags = Store.Read(tx =>
		{
			// ReadObjectFlags without its iterator chain; this runs for every flag question asked.
			var definitions = FlagDefinitions(tx);
			var read = new List<SharpObjectFlag>();
			foreach (var stored in tx.Dups(Tables.ObjFlag.Forward, Keys.Dbref(dbref)))
			{
				if (definitions.ByStoredName(Keys.ReadStr(stored).ToUpperInvariant()) is { } record) read.Add(SharedFlag(record));
			}
			return read;
		});
		var all = new SharpObjectFlag[flags.Count + 1];
		flags.CopyTo(all);
		all[^1] = ObjectTypeFlag.For(type);
		return all;
	}

	private Lazy<IAsyncEnumerable<SharpPower>> PowersOf(long dbref) => new(()
		=> new FreshAsyncEnumerable<SharpPower>(ct => GetPowersCoreAsync(dbref, ct)));

	private async IAsyncEnumerable<SharpPower> GetPowersCoreAsync(long dbref, [EnumeratorCancellation] CancellationToken ct)
	{
		var powers = Store.Read(tx => ReadObjectPowers(tx, dbref).ToList());

		foreach (var power in powers)
		{
			ct.ThrowIfCancellationRequested();
			yield return power;
		}
	}

	/// <summary>
	/// Canonicalises the stored lock names and folds any collision, so a world written before the
	/// names were canonical loads with one entry per lock under the spelling the gates read. See
	/// <see cref="LockNames.Fold{TValue}"/> for which entry survives a collision.
	/// </summary>
	/// <remarks>Most objects carry no lock; they share one empty map (with the canonical comparer) rather than
	/// each building its own.</remarks>
	internal static IImmutableDictionary<string, SharpLockData> MapLocks(Dictionary<string, LockRecord> locks)
		=> locks.Count == 0 ? NoLocks : FoldLocks(locks);

	private static readonly IImmutableDictionary<string, SharpLockData> NoLocks = FoldLocks([]);

	private static IImmutableDictionary<string, SharpLockData> FoldLocks(Dictionary<string, LockRecord> locks)
		=> LockNames.FoldToImmutable(locks,
			record => new SharpLockData(record.LockString,
				Enum.TryParse<LockService.LockFlags>(record.Flags, out var parsed) ? parsed : LockService.LockFlags.Default,
				DBRef.TryParse(record.Creator, out var creator) ? creator : null));

	private static WarningType ParseWarnings(string? raw)
		=> raw is not null && uint.TryParse(raw, out var value) ? (WarningType)value : WarningType.None;

	#endregion
}
