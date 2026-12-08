namespace SharpMUSH.Library.Services;

/// <summary>
/// One change to a page's members at a time, from its read to its write, whoever makes it: a reader through
/// <see cref="Interfaces.IWikiMembersService"/> or a package apply. Two changes then never write member lists made
/// from the same stale read (the engine runs in one process).
/// </summary>
public sealed class WikiMemberChanges
{
	private readonly SemaphoreSlim _gate = new(1, 1);

	/// <summary>Runs <paramref name="change"/> once no other member change is running.</summary>
	public async Task<T> RunAsync<T>(Func<Task<T>> change)
	{
		ArgumentNullException.ThrowIfNull(change);
		await _gate.WaitAsync();
		try
		{
			return await change();
		}
		finally
		{
			_gate.Release();
		}
	}
}
