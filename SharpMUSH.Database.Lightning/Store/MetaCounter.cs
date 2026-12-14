using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// A sequence kept in <see cref="Tables.Meta"/> under its name: the id the next <see cref="Take"/> hands out, as a
/// big-endian <see cref="Keys.Dbref"/>. A take runs inside a write job, which is what keeps two takes from sharing an id.
/// </summary>
internal sealed class MetaCounter(string name, long first = 0)
{
	private readonly byte[] _key = Keys.Str(name);

	/// <summary>The id the next <see cref="Take"/> hands out, without taking it.</summary>
	public long Peek(ITx tx) => tx.TryGet(Tables.Meta, _key, out var value) ? Keys.ReadDbref(value) : first;

	public long Take(ITx tx)
	{
		var next = Peek(tx);
		Set(tx, next + 1);
		return next;
	}

	public void Set(ITx tx, long next) => tx.Put(Tables.Meta, _key, Keys.Dbref(next));

	/// <summary>Moves the counter past <paramref name="highestUsedId"/> when it is not already: a floor, never a ceiling this lowers.</summary>
	public void Raise(ITx tx, long highestUsedId)
	{
		if (highestUsedId + 1 > Peek(tx)) Set(tx, highestUsedId + 1);
	}

	public void Reset(ITx tx) => tx.Delete(Tables.Meta, _key);
}

/// <summary>Every <see cref="MetaCounter"/> the provider keeps.</summary>
internal static class Counters
{
	public static readonly MetaCounter Dbref = new("next_dbref");

	/// <summary>The order objects arrive in their containers; see <c>LightningDatabase.SetLocation</c>.</summary>
	public static readonly MetaCounter Arrival = new("next_arrival");

	public static readonly MetaCounter Account = new("next_account_id");
	public static readonly MetaCounter Mail = new("next_mail");
	public static readonly MetaCounter Wiki = new("next_wiki");

	/// <summary>Starts at 1, so "roll 0" is never a real one.</summary>
	public static readonly MetaCounter Roll = new("next_roll", first: 1);
}
