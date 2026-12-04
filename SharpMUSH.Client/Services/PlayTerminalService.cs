namespace SharpMUSH.Client.Services;

// Two independent, persistent (singleton) MUSH connections exist side by side:
//
//   • ITerminalService      — the "command" terminal (docked drawer). Used by the softcode editor,
//                             MushQueryService, object browser, etc. for tooling/admin commands.
//   • IPlayTerminalService  — the "play" terminal (the /play page). A separate connection aimed at
//                             the player's in-character interactions.
//
// They are distinct WebSocket connections so command/tooling traffic never interleaves with the
// player's roleplay session. Both are singletons, so each connection survives page navigation. A
// character's connection of each kind is one socket however many of the browser's tabs show it
// (SharedTerminalSocket): another tab joins the session rather than logging the character in again.

/// <summary>Marker interface for the dedicated play-session WebSocket client.</summary>
public interface IPlayWebSocketClientService : IWebSocketClientService;

/// <summary>A second WebSocket client instance, independent of the command terminal's.</summary>
public sealed class PlayWebSocketClientService(ILogger<WebSocketClientService> logger, TerminalResumeStore resumeStore,
	ScreenReaderMode? screenReader = null, ITerminalSocketFactory? sockets = null, IPageLifecycle? page = null,
	TimeProvider? time = null)
	: WebSocketClientService(logger, resumeStore, screenReader, sockets, page, time), IPlayWebSocketClientService;

/// <summary>Marker interface for the play-session terminal (the /play page connection).</summary>
public interface IPlayTerminalService : ITerminalService;

/// <summary>
/// The play-session terminal. Identical behaviour to <see cref="TerminalService"/> but backed by its
/// own <see cref="IPlayWebSocketClientService"/>, giving the player a connection separate from the
/// command/softcode terminal.
/// </summary>
public sealed class PlayTerminalService(IPlayWebSocketClientService wsService, ILogger<TerminalService> logger,
	ITerminalLoginTokens? loginTokens = null, TerminalLog? log = null, TerminalHighlights? highlights = null)
	: TerminalService(wsService, logger, loginTokens, log, highlights), IPlayTerminalService;
