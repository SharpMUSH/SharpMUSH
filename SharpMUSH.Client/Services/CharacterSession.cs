using SharpMUSH.Client.Services.Typing;

namespace SharpMUSH.Client.Services;

/// <summary>
/// One character's play session in this tab: its play connection and what is read off it, the out-of-band
/// store, the channels and pages filed from it, and the channel member lists.
/// </summary>
/// <remarks>
/// <para>Play shows one, the tab's (<see cref="CharacterSessionRegistry.Focused"/>). On <c>/play</c> a character
/// switch rebuilds the terminal behind it (<see cref="TerminalServiceHost.RecreateAsync"/>) and the session object
/// stays; on <c>/client</c> each of the account's characters keeps a session of its own, connected, and a switch
/// focuses another. The command terminal is not part of a session: it is the tab's portal connection, whichever
/// character it acts as.</para>
/// <para>The longer log (<see cref="TerminalLog"/>) and resume points (<see cref="TerminalResumeStore"/>) stay
/// shared services: both are kept per <see cref="Identity"/> already.</para>
/// </remarks>
public sealed class CharacterSession(PlayTerminalServiceHost terminal, ICommFeed comms, IChannelWho channelWho,
	TypingRoster? typing = null) : IAsyncDisposable
{
	/// <summary>The character's play connection.</summary>
	public PlayTerminalServiceHost Terminal { get; } = terminal;

	/// <summary>The channels and conversations filed from <see cref="Terminal"/>'s out-of-band store.</summary>
	public ICommFeed Comms { get; } = comms;

	/// <summary>Channel member lists, from the same store.</summary>
	public IChannelWho ChannelWho { get; } = channelWho;

	/// <summary>Who in the room, and in the character's scene, is typing, from the same store.</summary>
	public TypingRoster Typing { get; } = typing ?? new TypingRoster(terminal.OobChannels, TimeProvider.System);

	/// <summary>The latest out-of-band payloads on <see cref="Terminal"/>, the room's among them.</summary>
	public IOobChannelStore Oob => Terminal.OobChannels;

	/// <summary>Who the connection plays as, when it logged in as an account's character; null for a guest or a typed login.</summary>
	public TerminalIdentity? Identity => Terminal.Identity;

	/// <summary>The character among <paramref name="characters"/> this session plays; null while it plays none of them.</summary>
	public AccountAuthService.CharacterSummary? CharacterIn(IReadOnlyList<AccountAuthService.CharacterSummary> characters) =>
		Identity is { } identity ? characters.FirstOrDefault(c => c.Objid == identity.Character) : null;

	/// <summary>Lines the terminal received while another session was in front, since this one last was.</summary>
	public int Unseen { get; private set; }

	internal void Heard() => Unseen++;

	internal void Seen() => Unseen = 0;

	/// <summary>A new play connection, not yet connected: what a session is built over.</summary>
	public static PlayTerminalServiceHost NewTerminal(IServiceProvider services)
	{
		PlayTerminalServiceHost? host = null;
		host = new PlayTerminalServiceHost(() => new PlayTerminalService(
			ActivatorUtilities.CreateInstance<PlayWebSocketClientService>(services),
			services.GetRequiredService<ILogger<TerminalService>>(),
			services.GetRequiredService<ITerminalLoginTokens>(),
			services.GetRequiredService<TerminalLog>(),
			// Its own, so one connection's frames claim alerts apart from another's; the rules are the account's. Read
			// on the first line, not here: the rules need the account (PlaySettings, AccountAuthService), whose sign-out
			// handler needs this terminal.
			services.GetService<IServiceProviderIsService>()?.IsService(typeof(HighlightRules)) is true
				? new TerminalHighlights(
					new Lazy<IHighlightMatcherSource>(services.GetRequiredService<HighlightRules>, LazyThreadSafetyMode.PublicationOnly),
					new Lazy<TerminalAlerts>(services.GetRequiredService<TerminalAlerts>, LazyThreadSafetyMode.PublicationOnly),
					new Lazy<INotificationSoundSource>(() => (INotificationSoundSource?)services.GetService<NotificationSounds>()
						?? new FixedSounds(NotificationSoundSettings.Default), LazyThreadSafetyMode.PublicationOnly),
					() => Shown(services, host),
					services.GetService<TimeProvider>(),
					services.GetService<IServiceProviderIsService>()?.IsService(typeof(TabBadge)) is true
						? new Lazy<ITabBadge>(services.GetRequiredService<TabBadge>, LazyThreadSafetyMode.PublicationOnly)
						: null)
				: null));
		return host;
	}

	/// <summary>
	/// Whether <paramref name="host"/> is the play connection the tab shows: on <c>/client</c>, a character in the
	/// background is out of sight though the tab is in front.
	/// </summary>
	private static bool Shown(IServiceProvider services, PlayTerminalServiceHost? host)
		=> services.GetService<CharacterSessionRegistry>() is not { } registry || ReferenceEquals(registry.Focused.Terminal, host);

	/// <summary>Sounds that never change, for a host with no account settings.</summary>
	private sealed class FixedSounds(NotificationSoundSettings settings) : INotificationSoundSource
	{
		public NotificationSoundSettings Current => settings;
	}

	/// <summary>A session over a new play connection: what <see cref="CharacterSessionRegistry"/> opens.</summary>
	public static CharacterSession Open(IServiceProvider services) => Over(NewTerminal(services), services);

	/// <summary>How long a channel line may wait to refresh the views of a session's comm feed.</summary>
	public static readonly TimeSpan ChannelRefresh = TimeSpan.FromMilliseconds(150);

	/// <summary>
	/// A session over <paramref name="terminal"/>, with its own feeds. They are built here, not on first use, so
	/// they listen before the connection carries anything (see
	/// <see cref="TerminalServiceCollectionExtensions.AttachPlayTerminalFeeds"/>). The server's history is read for
	/// the character <paramref name="terminal"/> plays, not the tab's, so a session in the background files its own.
	/// </summary>
	public static CharacterSession Over(PlayTerminalServiceHost terminal, IServiceProvider services)
	{
		var history = services.GetService<ICommHistory>() switch
		{
			CommHistoryService server => server.For(() => terminal.Identity?.Character),
			var other => other
		};
		var time = services.GetService<TimeProvider>() ?? TimeProvider.System;
		// The play connection too: a reconnect logs in again without replaying what was missed, so the feed pulls
		// it from the server. Channel lines refresh the views at most once a ChannelRefresh, so a busy channel does
		// not redraw Play once a line while the player types.
		var comms = new OobCommFeed(terminal.OobChannels, time, history, terminal, ChannelRefresh);
		var who = new ChannelWhoFeed(terminal.OobChannels, history, time);
		var typing = new TypingRoster(terminal.OobChannels, time);
		// A closed connection is told nothing more, so whoever it showed typing is gone with it.
		terminal.ConnectionStateChanged += connected =>
		{
			if (!connected) typing.Clear();
		};
		return new CharacterSession(terminal, comms, who, typing);
	}

	public async ValueTask DisposeAsync()
	{
		(Comms as IDisposable)?.Dispose();
		(ChannelWho as IDisposable)?.Dispose();
		Typing.Dispose();
		await Terminal.DisposeAsync();
	}
}
