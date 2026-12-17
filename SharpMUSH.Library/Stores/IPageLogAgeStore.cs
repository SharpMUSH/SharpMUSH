namespace SharpMUSH.Library;

/// <summary>
/// How old the page log is, without reading anyone's pages: what <c>@config</c> reports before
/// <c>page_log_retention_days</c> is lowered. Kept apart from <see cref="IPageLogStore"/>, which a plugin may
/// implement, so that interface does not grow.
/// </summary>
public interface IPageLogAgeStore
{
	/// <summary>How many logged copies, everyone's, were sent before <paramref name="before"/>.</summary>
	ValueTask<int> CountPageLogBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
}
