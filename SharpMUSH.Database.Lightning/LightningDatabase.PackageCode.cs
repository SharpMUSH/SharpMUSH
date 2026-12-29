using System.Collections.Frozen;
using System.Text;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Database.Lightning;

public partial class LightningDatabase : IPackageCode
{
	/// <param name="Created">The objects packages created, by number.</param>
	/// <param name="Placed">The attributes packages put on objects, as objid and upper-case name.</param>
	private sealed record PackageCodeSet(long Epoch, long Version, FrozenDictionary<int, DBRef> Created,
		FrozenSet<(string Objid, string Attribute)> Placed);

	/// <summary>Moves with every write to <c>Tables.PkgObj</c> or <c>Tables.PkgAttr</c>, after it is committed.</summary>
	private long _packageCodeVersion;

	private volatile PackageCodeSet? _packageCode;

	public bool Includes(DBRef obj, string attribute)
	{
		// Both are read before the records, so a set read while a package changes is read again the next time.
		var epoch = Store.Epoch;
		var version = Interlocked.Read(ref _packageCodeVersion);
		if (_packageCode is not { } known || known.Epoch != epoch || known.Version != version)
		{
			_packageCode = known = ReadPackageCode(epoch, version);
		}

		return (known.Created.TryGetValue(obj.Number, out var created) && created.SameObjectAs(obj))
			|| known.Placed.Contains((obj.ToString(), attribute.ToUpperInvariant()));
	}

	private PackageCodeSet ReadPackageCode(long epoch, long version) => Store.Read(tx =>
	{
		var created = new Dictionary<int, DBRef>();
		foreach (var record in tx.Records(Tables.PkgObj, []))
		{
			if (DBRef.TryParse(record.Objid, out var objid) && objid is { } made) created[made.Number] = made;
		}

		var placed = new HashSet<(string, string)>();
		foreach (var (key, _) in tx.Range(Tables.PkgAttr, []))
		{
			// The key names the package, the objid and the attribute; the record holds the whole baseline value too.
			if (Encoding.UTF8.GetString(key).Split((char)Keys.Sep[0]) is [_, var objid, var name]
				&& !(DBRef.TryParse(objid, out var on) && on is { } held && created.ContainsKey(held.Number)))
			{
				placed.Add((objid, name.ToUpperInvariant()));
			}
		}

		return new PackageCodeSet(epoch, version, created.ToFrozenDictionary(), placed.ToFrozenSet());
	});

	private async Task WritePackageCodeAsync(Action<ITx> write)
	{
		await Store.WriteAsync(write);
		Interlocked.Increment(ref _packageCodeVersion);
	}
}
