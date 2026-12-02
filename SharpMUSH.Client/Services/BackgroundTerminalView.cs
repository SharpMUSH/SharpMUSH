namespace SharpMUSH.Client.Services;

/// <summary>
/// Whether this tab shows its background terminal: the connection the portal keeps logged in behind every page,
/// where a command an application runs and its output arrive. Hidden unless someone turns it on from the command
/// palette, for an advanced user reading what that connection receives. Kept for this tab only, until it reloads.
/// </summary>
public sealed class BackgroundTerminalView
{
	/// <summary>Whether the background terminal is shown.</summary>
	public bool Shown { get; private set; }

	/// <summary>Raised when <see cref="Shown"/> changes.</summary>
	public event Action? Changed;

	/// <summary>Shows or hides the background terminal.</summary>
	public void Set(bool shown)
	{
		if (Shown == shown) return;
		Shown = shown;
		Changed?.Invoke();
	}
}
