using SharpMUSH.Client.Models;

namespace SharpMUSH.Client.Services;

/// <summary>
/// A stable <see cref="ITerminalService"/> wrapping a swappable inner terminal, so the connection
/// can be torn down and rebuilt without any consumer re-resolving the service.
/// </summary>
/// <remarks>
/// A plain DI swap is not possible: every <c>@inject</c> resolves once at component init and holds
/// the reference for the component's lifetime, and <see cref="MushQueryService"/> constructor-captures
/// it for the app's lifetime with no re-injection path. Replacing the singleton would leave all of
/// them pointed at a dead instance. This facade keeps one object identity forever and moves the
/// churn behind it.
/// </remarks>
public class TerminalServiceHost : ITerminalFacade
{
	private readonly Func<ITerminalService> _factory;
	private readonly OobChannelStoreProxy _oob = new();
	private ITerminalService _inner;

	public TerminalServiceHost(Func<ITerminalService> factory)
	{
		_factory = factory;
		_inner = _factory();
		Attach(_inner);
	}

	public event Action<TerminalLine>? LineReceived;
	public event Action<bool>? ConnectionStateChanged;
	public event Action? PromptChanged;
	public event Action? StatusChanged;

	/// <summary>Raised once a new inner terminal is in place: a new session, whose screen starts empty.</summary>
	public event Action? Recreated;

	private string _draft = string.Empty;
	private TerminalIdentity? _draftOwner;

	/// <summary>
	/// Keeps the input line's unsent text while no terminal view is on the page (the player has gone to another
	/// page and will come back to Play). Kept in memory only: it can hold a typed <c>connect</c> line's password.
	/// </summary>
	public TerminalServiceHost DraftKeeper => this;

	public void KeepDraft(string text)
	{
		_draft = text;
		_draftOwner = Identity;
	}

	/// <summary>Forgets the kept draft when it is <paramref name="text"/>: that line has been sent.</summary>
	public void DropDraft(string text)
	{
		if (_draft != text) return;
		_draft = string.Empty;
		_draftOwner = null;
	}

	/// <summary>
	/// The kept draft, handed back once and only while the account and character that wrote it are connected or
	/// being connected again: after a sign-out or a character switch it is gone, so a line written by one player or
	/// character is never offered to another. A connection that dropped and is coming back as the same character
	/// keeps it: it is that player's own line.
	/// </summary>
	public string TakeDraft()
	{
		var text = (IsConnected || Status is { TakesInput: true }) && _draftOwner == Identity ? _draft : string.Empty;
		_draft = string.Empty;
		_draftOwner = null;
		return text;
	}

	/// <summary>
	/// Disposes the current inner terminal and builds a fresh one. Subscribers keep their
	/// subscriptions to this facade and are re-pointed transparently.
	/// </summary>
	/// <remarks>
	/// Detaching the old inner before disposing it means its own <c>ConnectionStateChanged(false)</c>
	/// (if it raises one on teardown) never reaches facade subscribers — so this announces the new
	/// inner's (genuinely disconnected) state explicitly once it is attached. A caller that goes on to
	/// connect the new inner (e.g. <c>ConnectWithOttAsync</c>) will raise its own <c>true</c>
	/// afterwards; that is a second, later, genuine event from the current inner, not a conflict with
	/// this one. A caller that never reconnects (the play terminal, today) leaves subscribers correctly
	/// reporting "disconnected" instead of caching a stale "connected" for a socket that is gone.
	/// </remarks>
	public async Task RecreateAsync()
	{
		Detach(_inner);
		await _inner.DisposeAsync();
		_draft = string.Empty;
		_draftOwner = null;

		_inner = _factory();
		Attach(_inner);

		OnConnectionState(false);
		OnStatusChanged();
		// The new inner has no prompt; anyone showing the old one's drops it.
		OnPromptChanged();
		Recreated?.Invoke();
	}

	private void Attach(ITerminalService inner)
	{
		inner.LineReceived += OnLine;
		inner.ConnectionStateChanged += OnConnectionState;
		inner.PromptChanged += OnPromptChanged;
		inner.StatusChanged += OnStatusChanged;
		_oob.SetInner(inner.OobChannels);
	}

	private void Detach(ITerminalService inner)
	{
		inner.LineReceived -= OnLine;
		inner.ConnectionStateChanged -= OnConnectionState;
		inner.PromptChanged -= OnPromptChanged;
		inner.StatusChanged -= OnStatusChanged;
	}

	private void OnLine(TerminalLine line) => LineReceived?.Invoke(line);
	private void OnConnectionState(bool connected) => ConnectionStateChanged?.Invoke(connected);
	private void OnPromptChanged() => PromptChanged?.Invoke();
	private void OnStatusChanged() => StatusChanged?.Invoke();

	public bool IsConnected => _inner.IsConnected;
	public ConnectionStatus Status => _inner.Status;
	public Task RetryNowAsync() => _inner.RetryNowAsync();
	public bool SharedWithOtherTabs => _inner.SharedWithOtherTabs;

	public string? ConnectedPlayerName
	{
		get => _inner.ConnectedPlayerName;
		set => _inner.ConnectedPlayerName = value;
	}

	public string? ServerUri => _inner.ServerUri;
	public TerminalIdentity? Identity => _inner.Identity;
	public bool IsGuest => _inner.IsGuest;
	public IReadOnlyList<TerminalLine> Lines => _inner.Lines;
	public TerminalPrompt? Prompt => _inner.Prompt;
	public IOobChannelStore OobChannels => _oob;

	public Task ConnectAsync(string serverUri) => _inner.ConnectAsync(serverUri);

	public Task ConnectWithOttAsync(string serverUri, string ott, TerminalIdentity? identity = null)
		=> _inner.ConnectWithOttAsync(serverUri, ott, identity);
	public Task ConnectAsGuestAsync(string serverUri) => _inner.ConnectAsGuestAsync(serverUri);
	public Task DisconnectAsync() => _inner.DisconnectAsync();
	public Task SendAsync(string command) => _inner.SendAsync(command);
	public Task<bool> SendControlAsync(string controlJson) => _inner.SendControlAsync(controlJson);
	public void MarkEarlier(IReadOnlyList<TerminalLine> lines) => _inner.MarkEarlier(lines);
	public Task<string[]> SendCommandAsync(string expression, int timeoutMs = 5000)
		=> _inner.SendCommandAsync(expression, timeoutMs);

	public async ValueTask DisposeAsync()
	{
		Detach(_inner);
		await _inner.DisposeAsync();
		GC.SuppressFinalize(this);
	}
}

/// <summary>
/// A terminal that stands for whichever connection is behind it, and says when that changes, so a reader of its
/// session (<see cref="Play.PlaySession"/>) starts again.
/// </summary>
public interface ITerminalFacade : ITerminalService
{
	/// <summary>Raised once another connection is behind it: a new session, or another character's.</summary>
	event Action? Recreated;

	/// <summary>
	/// The terminal that keeps the input line's unsent text for the connection behind this one now. A view takes it
	/// once, when it opens, and gives the line back to it when it closes: by then another character may be in front.
	/// </summary>
	TerminalServiceHost? DraftKeeper { get; }
}

/// <summary>The play-terminal facade. Same swap mechanics, distinct DI identity.</summary>
public sealed class PlayTerminalServiceHost(Func<IPlayTerminalService> factory)
	: TerminalServiceHost(factory), IPlayTerminalService;
