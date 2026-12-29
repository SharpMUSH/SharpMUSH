using System.Runtime.CompilerServices;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Behaviors;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The attribute reads <c>memo()</c> has already made again in this queue entry and found unchanged. Many kept answers
/// share the same reads: a list that calls <c>memo()</c> once per player reads the same helper attributes for each, and
/// each of those needs checking only once.
/// </summary>
/// <remarks>
/// A check counts for as long as the queue entry runs (<see cref="ExecutionBudget"/>), and only while nothing has been
/// written to the game (<see cref="ObjectVersions.Epoch"/>, which moves before and after every write) and the
/// configuration is the same. Outside a queue entry nothing is remembered.
/// </remarks>
public interface ICheckedMemoReads
{
	/// <summary>The state of the game as it is.</summary>
	CheckedMemoReads.Moment Now { get; }

	/// <summary>Whether <paramref name="read"/> was already found unchanged, with nothing written since.</summary>
	bool Holds(AttributeReadDependency read);

	/// <summary>Remembers that <paramref name="read"/> was made again at <paramref name="at"/> and found unchanged.</summary>
	void Add(AttributeReadDependency read, CheckedMemoReads.Moment at);
}

/// <inheritdoc cref="ICheckedMemoReads" />
public sealed class CheckedMemoReads(ObjectVersions versions, IOptionsWrapper<SharpMUSHOptions> options) : ICheckedMemoReads
{
	private sealed class Checked
	{
		public readonly Lock Gate = new();
		public readonly HashSet<AttributeReadDependency> Reads = [];
		public Moment At;
	}

	/// <summary>The state of the game a read was checked against: taken before the read, so a write during it is seen.</summary>
	public readonly record struct Moment(long Epoch, SharpMUSHOptions? Options);

	private readonly ConditionalWeakTable<ExecutionBudget, Checked> _entries = new();

	/// <inheritdoc />
	public Moment Now => new(versions.Epoch, options.CurrentValue);

	/// <inheritdoc />
	public bool Holds(AttributeReadDependency read)
	{
		if (ExecutionBudget.Current is not { } entry || !_entries.TryGetValue(entry, out var known)) return false;
		var now = Now;
		lock (known.Gate) return SameMoment(known.At, now) && known.Reads.Contains(read);
	}

	/// <inheritdoc />
	public void Add(AttributeReadDependency read, Moment at)
	{
		if (ExecutionBudget.Current is not { } entry) return;
		var known = _entries.GetOrCreateValue(entry);
		lock (known.Gate)
		{
			if (!SameMoment(known.At, at))
			{
				known.Reads.Clear();
				known.At = at;
			}

			known.Reads.Add(read);
		}
	}

	// By reference: comparing every option by value would cost more than the read.
	private static bool SameMoment(Moment left, Moment right)
		=> left.Epoch == right.Epoch && ReferenceEquals(left.Options, right.Options);
}
