using Microsoft.Extensions.Logging;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="IObjidListStore"/>: attributes that store object IDs only.
/// <para>
/// A copy's value is the objids themselves, separated by single spaces. <see cref="Tables.AttrObjid"/> holds each listed
/// object's number → the keys of the copies that list it, so the write that destroys an object finds its lists without a
/// scan and takes it out of them. Because of that every objid in a list names an object that exists, and a read checks
/// nothing. The rows are written in the same transaction as the value, at every place the provider writes one.
/// </para>
/// <para>
/// An object on the recover list does not exist: its objid is in no list, and the attributes it keeps have no rows.
/// Recovering it cleans its own lists and does not put it back in the lists of others.
/// </para>
/// </summary>
public partial class LightningDatabase : IObjidListStore
{
	/// <summary>
	/// Changes no row. An older server would neither keep <see cref="Tables.AttrObjid"/> nor clean the lists, so the new
	/// world format makes it refuse the world.
	/// </summary>
	internal const string ObjidListMigrationId = "0019_objid_lists";

	#region Values

	/// <summary>A list as it is stored, and the numbers of the objects in it.</summary>
	private readonly record struct ObjidListValue(string Text, HashSet<long> Members);

	/// <summary>The numbers in a list that is already stored, by objid.</summary>
	private static Dictionary<string, long> ListedIn(string stored)
	{
		var listed = new Dictionary<string, long>(StringComparer.Ordinal);
		foreach (var word in ObjidList.Words(stored))
		{
			if (ObjidList.TryRead(word, out var id)) listed[word] = id.Number;
		}

		return listed;
	}

	/// <summary>
	/// <paramref name="plain"/> as a list stores it: dbrefs become objids, and words that are not object IDs and objects
	/// that do not exist are left out. A word in <paramref name="listed"/> is in the stored list already, so its object
	/// exists and is not looked up.
	/// </summary>
	/// <param name="writtenAt">
	/// When the value was written, if it was not written now: a dbref names the object that had the number then, so one
	/// whose object was created later is left out.
	/// </param>
	private static ObjidListValue AsObjidList(ITx tx, string plain, IReadOnlyDictionary<string, long>? listed = null,
		long? writtenAt = null)
	{
		var words = ObjidList.Words(plain);
		var kept = new List<string>(words.Length);
		var members = new HashSet<long>(words.Length);
		foreach (var word in words)
		{
			if (listed?.TryGetValue(word, out var known) == true)
			{
				kept.Add(word);
				members.Add(known);
				continue;
			}

			if (!ObjidList.TryRead(word, out var id)) continue;

			if (ReadObjectHeader(tx, id.Number)?.CreationTime is not { } created
				|| (id.CreationMilliseconds ?? created) != created
				|| (!id.IsObjid && created > writtenAt))
			{
				continue;
			}

			kept.Add(new DBRef(id.Number, created).ToString());
			members.Add(id.Number);
		}

		return new ObjidListValue(string.Join(' ', kept), members);
	}

	#endregion

	#region Keeping the rows in step with values

	/// <summary>Moves one copy's rows from the objects it listed to those it lists, writing only the difference.</summary>
	private static void ListObjects(ITx tx, byte[] attrKey, IReadOnlyCollection<long> had, IReadOnlySet<long> now)
	{
		foreach (var member in had.Where(member => !now.Contains(member)))
		{
			tx.Delete(Tables.AttrObjid, Keys.Dbref(member), attrKey);
		}

		var before = had as IReadOnlySet<long> ?? had.ToHashSet();
		foreach (var member in now.Where(member => !before.Contains(member)))
		{
			tx.Put(Tables.AttrObjid, Keys.Dbref(member), attrKey);
		}
	}

	/// <summary>
	/// The value a write of <paramref name="value"/> to a copy of an object ID attribute stores, its rows moved to match.
	/// Answers <paramref name="value"/> itself when it is stored as given.
	/// </summary>
	private MString ListWrittenValue(ITx tx, byte[] attrKey, MString value)
	{
		var listed = ListedIn(StoredText(tx, attrKey));
		var plain = value.ToPlainText();
		var list = AsObjidList(tx, plain, listed);
		ListObjects(tx, attrKey, [.. listed.Values], list.Members);
		return list.Text == plain && value.Runs.Length == 0 ? value : MarkupText.Plain(list.Text);
	}

	private string StoredText(ITx tx, byte[] attrKey) => ReadPreviousValue(tx, attrKey).ToPlainText();

	/// <summary>Takes a copy's rows out before its value is emptied or deleted.</summary>
	private void UnlistCopy(ITx tx, byte[] attrKey)
		=> ListObjects(tx, attrKey, [.. ListedIn(StoredText(tx, attrKey)).Values], new HashSet<long>());

	/// <summary>The full names of the attributes that store object IDs only.</summary>
	private static List<string> ObjidListNames(ITx tx)
		=> [.. tx.Records(Tables.AttrEntry, []).Where(entry => entry.ObjidList).Select(entry => entry.Name.ToUpperInvariant())];

	/// <summary>
	/// Takes the rows of every list <paramref name="holder"/> has out, or of those at <paramref name="subtree"/> and below.
	/// The attribute table is read only when some list holds an object.
	/// </summary>
	private void UnlistCopies(ITx tx, long holder, string? subtree = null)
	{
		if (tx.Count(Tables.AttrObjid) == 0) return;

		foreach (var name in ObjidListNames(tx).Where(name => subtree is null || name == subtree
			|| name.StartsWith(subtree + "`", StringComparison.Ordinal)))
		{
			UnlistCopy(tx, Keys.Attr(holder, name));
		}
	}

	/// <summary>Takes every row of the lists named <paramref name="longName"/> out, when the attribute stops being one.</summary>
	private static void DropObjidListRows(ITx tx, string longName)
	{
		foreach (var (member, attrKey) in tx.Range(Tables.AttrObjid, [])
			.Where(row => Keys.ParseAttr(row.Value).LongName == longName).ToList())
		{
			tx.Delete(Tables.AttrObjid, member, attrKey);
		}
	}

	/// <summary>
	/// Stores a list the server changed: the value, the attribute's time and its index entries. The attribute's owner and
	/// flags stay, and the object does not count as modified.
	/// </summary>
	private ObjidListChange StoreChangedList(ITx tx, byte[] attrKey, AttrMetaRecord meta, string old, string text)
	{
		var (holder, longName) = Keys.ParseAttr(attrKey);
		var value = MarkupText.Plain(text);
		tx.Put(Tables.AttrVal, attrKey, EncodeValue(tx, AttributeValues, AttributeValueJson(value)));
		tx.PutRecord(Tables.AttrMeta, attrKey, meta with { Modified = NextModified(meta, NowUnixMs()) });
		var header = ReadObjectHeader(tx, holder);
		if (header is not null && ReadAttributeEntryRecord(tx, longName)?.Index is { } index)
		{
			IndexCopy(tx, holder, longName, index, header.Type, meta.Flags, text);
		}

		return new ObjidListChange(new DBRef((int)holder, header?.CreationTime), longName, MarkupText.Plain(old), value);
	}

	/// <summary>
	/// Makes one stored copy a list of the objects that exist now, its rows with it. Answers the change, or null when the
	/// value was one already.
	/// </summary>
	private ObjidListChange? ConvertCopy(ITx tx, byte[] attrKey)
	{
		if (tx.GetRecord(Tables.AttrMeta, attrKey) is not { } meta) return null;

		var old = StoredText(tx, attrKey);
		var list = AsObjidList(tx, old, writtenAt: meta.Modified);
		ListObjects(tx, attrKey, [], list.Members);
		return list.Text == old ? null : StoreChangedList(tx, attrKey, meta, old, list.Text);
	}

	#endregion

	#region Destroying and recovering

	/// <summary>
	/// Takes an object that is being destroyed out of every list, after its own lists have lost their rows
	/// (<see cref="UnlistCopies"/>).
	/// </summary>
	private List<ObjidListChange> TakeOutOfLists(ITx tx, long member)
	{
		var key = Keys.Dbref(member);
		var changes = new List<ObjidListChange>();
		foreach (var attrKey in tx.Dups(Tables.AttrObjid, key).ToList())
		{
			if (tx.GetRecord(Tables.AttrMeta, attrKey) is not { } meta) continue;

			var old = StoredText(tx, attrKey);
			var left = ObjidList.Words(old).Where(word => !ObjidList.TryRead(word, out var id) || id.Number != member);
			changes.Add(StoreChangedList(tx, attrKey, meta, old, string.Join(' ', left)));
		}

		tx.DeletePrefix(Tables.AttrObjid, key);
		return changes;
	}

	/// <summary>
	/// The lists an object has when it comes back from the recover list keep the objects that exist now. The object itself
	/// is not put back in the lists the destroy took it out of.
	/// </summary>
	private List<ObjidListChange> ConvertRecoveredLists(ITx tx, long holder)
		=> [.. ObjidListNames(tx).Select(name => ConvertCopy(tx, Keys.Attr(holder, name))).OfType<ObjidListChange>()];

	/// <summary>
	/// After an object's creation time changes (an import gives it the one its game recorded), every list names it by the
	/// new one.
	/// </summary>
	private List<ObjidListChange> RestampInLists(ITx tx, long member, long created)
	{
		var changes = new List<ObjidListChange>();
		var word = new DBRef((int)member, created).ToString();
		foreach (var attrKey in tx.Dups(Tables.AttrObjid, Keys.Dbref(member)).ToList())
		{
			if (tx.GetRecord(Tables.AttrMeta, attrKey) is not { } meta) continue;

			var old = StoredText(tx, attrKey);
			changes.Add(StoreChangedList(tx, attrKey, meta, old, string.Join(' ',
				ObjidList.Words(old).Select(had => ObjidList.TryRead(had, out var id) && id.Number == member ? word : had))));
		}

		return changes;
	}

	/// <summary>
	/// After accounts and their attributes come from another world: their lists keep the objects that exist in this one.
	/// </summary>
	private static void ConvertTransferredLists(ITx target, IReadOnlyCollection<byte[]> attributes)
	{
		foreach (var (member, attrKey) in target.Range(Tables.AttrObjid, [])
			.Where(row => Keys.ReadDbref(row.Value) < AccountHolders.Ceiling).ToList())
		{
			target.Delete(Tables.AttrObjid, member, attrKey);
		}

		var names = ObjidListNames(target);
		foreach (var attrKey in attributes.Where(key => names.Contains(Keys.ParseAttr(key).LongName)))
		{
			// Transferred values are stored uncompressed.
			if (!target.TryGet(Tables.AttrVal, attrKey, out var stored)) continue;
			var list = AsObjidList(target, DeserializeValue(stored).ToPlainText());
			ListObjects(target, attrKey, [], list.Members);
			target.Put(Tables.AttrVal, attrKey, AttributeValueJson(MarkupText.Plain(list.Text)));
		}
	}

	public ValueTask<Found<ObjidListChanges>> DeleteObjectFromListsAsync(DBRef dbref, CancellationToken cancellationToken = default)
		=> FreeObjectAsync(dbref, (tx, n, record) =>
		{
			var changes = TearDownObject(tx, n, record, keepContent: false);
			_logger.LogInformation("Deleted object #{DbRef} ({Name}) from the database", n, record.Name);
			return changes;
		}, cancellationToken);

	/// <summary>Runs <paramref name="free"/> on the object <paramref name="dbref"/> names; nothing when it names none.</summary>
	private async ValueTask<Found<ObjidListChanges>> FreeObjectAsync(DBRef dbref,
		Func<ITx, long, ObjectRecord, List<ObjidListChange>> free, CancellationToken cancellationToken)
		=> await WriteCredentialsAsync<Found<ObjidListChanges>>(tx =>
		{
			var n = (long)dbref.Number;
			if (ReadObject(tx, n) is not { } found
				|| (dbref.CreationMilliseconds is { } created && found.Record.CreationTime != created))
			{
				return new NotFound();
			}

			return new ObjidListChanges(free(tx, n, found.Record));
		}, cancellationToken, character: dbref);

	#endregion

	#region Turning it on and off

	/// <summary>
	/// Every object and account that holds a copy of <paramref name="longName"/>, as the copy's key. Objects on the recover
	/// list are left out: their copies are converted when they are recovered.
	/// </summary>
	private static List<byte[]> CopiesOf(ITx tx, string longName)
		=> [.. tx.Range(Tables.AttrCount, [])
			.Select(row => Keys.ReadDbref(row.Key))
			.Select(holder => (Holder: holder, Key: Keys.Attr(holder, longName)))
			.Where(copy => tx.TryGet(Tables.AttrMeta, copy.Key, out _)
				&& (copy.Holder < AccountHolders.Ceiling || tx.TryGet(Tables.Obj, Keys.Dbref(copy.Holder), out _)))
			.Select(copy => copy.Key)];

	private ObjidListConflicts ConflictsIn(ITx tx, IEnumerable<byte[]> copies)
	{
		var shown = new List<ObjidListConflict>();
		var total = 0;
		foreach (var attrKey in copies)
		{
			if (ObjidList.FirstOtherWord(StoredText(tx, attrKey)) is not { } word) continue;

			total++;
			if (shown.Count == ObjidListConflicts.Shown) continue;
			var holder = Keys.ReadDbref(attrKey);
			shown.Add(new ObjidListConflict(new DBRef((int)holder, ReadObjectHeader(tx, holder)?.CreationTime), word));
		}

		return new ObjidListConflicts(shown, total);
	}

	public ValueTask<ObjidListConflicts> FindObjidListConflictsAsync(string name, CancellationToken cancellationToken = default)
		=> new(Store.Read(tx => ConflictsIn(tx, CopiesOf(tx, name.ToUpperInvariant()))));

	public async ValueTask<ObjidListOutcome> SetAttributeObjidsAsync(string name, bool on, CancellationToken cancellationToken = default)
		=> await Store.WriteAsync<ObjidListOutcome>(tx =>
		{
			if (ReadAttributeEntryRecord(tx, name) is not { } record)
			{
				return new NotFound();
			}

			var longName = name.ToUpperInvariant();
			var updated = record with { ObjidList = on };
			if (record.ObjidList == on)
			{
				return new ObjidListSet(MapEntry(record), 0, 0);
			}

			if (!on)
			{
				DropObjidListRows(tx, longName);
				tx.PutRecord(Tables.AttrEntry, Keys.Upper(name), updated);
				return new ObjidListSet(MapEntry(updated), 0, 0);
			}

			var copies = CopiesOf(tx, longName);
			if (ConflictsIn(tx, copies) is { Total: > 0 } conflicts)
			{
				return conflicts;
			}

			tx.PutRecord(Tables.AttrEntry, Keys.Upper(name), updated);
			var changed = copies.Count(attrKey => ConvertCopy(tx, attrKey) is not null);
			return new ObjidListSet(MapEntry(updated), copies.Count, changed);
		}, cancellationToken);

	#endregion
}
