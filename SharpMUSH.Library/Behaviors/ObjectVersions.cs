using System.Collections.Concurrent;

namespace SharpMUSH.Library.Behaviors;

/// <summary>
/// Process-local monotonic invalidation counts and epochs for object keys and tags.
/// Entries retain the factory-start epoch so even a late tag-marker store cannot revive a stale fill.
/// </summary>
public sealed class ObjectVersions
{
	/// <param name="Count">Changes so far.</param>
	/// <param name="LastChange">The epoch of the last one.</param>
	/// <param name="Facts">Changes so far that moved <see cref="FactsOf"/>.</param>
	private readonly record struct Stamp(long Count, long LastChange, long Facts = 0);
	private readonly ConcurrentDictionary<int, Stamp> _versions = new();
	private readonly ConcurrentDictionary<string, Stamp> _tagVersions = new(StringComparer.Ordinal);
	private long _epoch;

	public long Epoch => Volatile.Read(ref _epoch);
	public long Of(int number) => _versions.GetValueOrDefault(number).Count;

	/// <summary>
	/// The version of everything about the object but its attributes: its name, flags, roles, powers, locks, owner,
	/// location, parent, zone and home.
	/// </summary>
	public long FactsOf(int number) => _versions.GetValueOrDefault(number).Facts;

	public long OfTag(string tag) => _tagVersions.GetValueOrDefault(tag).Count;

	public void Bump(int number) => Bump(number, facts: 1);

	/// <summary><see cref="Bump(int)"/> for a write that leaves <see cref="FactsOf"/> as it was.</summary>
	public void BumpPartly(int number) => Bump(number, facts: 0);

	private void Bump(int number, int facts)
	{
		var epoch = Interlocked.Increment(ref _epoch);
		_versions.AddOrUpdate(number, new Stamp(1, epoch, facts), (_, previous) =>
			new Stamp(previous.Count + 1, Math.Max(previous.LastChange, epoch), previous.Facts + facts));
	}

	public void BumpTag(string tag)
	{
		var epoch = Interlocked.Increment(ref _epoch);
		_tagVersions.AddOrUpdate(tag, new Stamp(1, epoch), (_, previous) =>
			new Stamp(previous.Count + 1, Math.Max(previous.LastChange, epoch)));
	}

	/// <summary>Tests the effective tag against both explicit tag removal and object-key removal.</summary>
	public bool ChangedAfter(string tag, long epoch)
	{
		if (_tagVersions.GetValueOrDefault(tag).LastChange > epoch) return true;
		return tag.StartsWith("obj:#", StringComparison.Ordinal)
			&& int.TryParse(tag.AsSpan("obj:#".Length), out var number)
			&& _versions.GetValueOrDefault(number).LastChange > epoch;
	}
}
