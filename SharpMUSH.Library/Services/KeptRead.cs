using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// An attribute read that kept <c>memo()</c> answers depend on. Answers that made the same read and found the same thing
/// share one, so once it is checked for one of them it is checked for all.
/// </summary>
public sealed class KeptRead(AttributeReadDependency read)
{
	private sealed record Check(long Entry, long Epoch, SharpMUSHOptions Options);

	private Check? _last;

	/// <summary>The read, and what it found.</summary>
	public AttributeReadDependency Read => read;

	/// <summary>
	/// Whether this queue entry (<see cref="ExecutionBudget"/>) already made the read again and found the same, with
	/// nothing written to the game (<paramref name="epoch"/>) and no option changed since. Never outside a queue entry.
	/// </summary>
	public bool IsChecked(long epoch, SharpMUSHOptions options)
		=> ExecutionBudget.Current is { } entry
			&& Volatile.Read(ref _last) is { } last
			&& last.Entry == entry.Id
			&& last.Epoch == epoch
			// By reference: comparing every option by value would cost more than the read.
			&& ReferenceEquals(last.Options, options);

	/// <summary>
	/// Notes that the read was made again and found the same. <paramref name="epoch"/> and <paramref name="options"/> are
	/// taken before the read, so that a write during it is seen.
	/// </summary>
	public void MarkChecked(long epoch, SharpMUSHOptions options)
	{
		if (ExecutionBudget.Current is { } entry) Volatile.Write(ref _last, new Check(entry.Id, epoch, options));
	}
}
