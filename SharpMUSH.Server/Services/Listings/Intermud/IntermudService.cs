using System.Globalization;
using System.Net.Sockets;
using Mediator;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services.Listings.Intermud;

/// <summary>
/// The game's place on Intermud-3: one TCP connection to <c>*i4</c>, held open once the admin has
/// joined, under the game's <c>mud_name</c>. The game says who it is (<c>startup-req-3</c>), keeps the password the router issues, reads
/// the mud list, and answers <c>who</c>. Nothing else: no channels, tells or finger.
/// </summary>
/// <remarks>
/// <para>
/// <b>Joining registers the name for good.</b> The first startup goes out with password 0 and the
/// router ties the name to the password it returns; mud lists keep a name after its mud is gone.
/// The password is kept as the secret <c>intermud.password</c>.
/// </para>
/// <para>
/// <b>A refusal waits for the admin.</b> When the router answers the startup with an error (the name
/// belongs to another password, usually) the service stops and shows the reason rather than knocking
/// again; joining again tries once more. A router that cannot be reached is retried, 30 seconds
/// first and doubling to an hour.
/// </para>
/// </remarks>
public sealed class IntermudService(
	IExpandedObjectDataService serverData,
	ISecretStore secrets,
	IOptionsWrapper<SharpMUSHOptions> options,
	IConnectionService connections,
	IMediator mediator,
	TimeProvider clock,
	TelnetListeners listeners,
	ILogger<IntermudService> logger) : BackgroundService
{
	private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan LastRetry = TimeSpan.FromHours(1);

	/// <summary>How long the router has to answer a startup before the attempt counts as failed.</summary>
	public static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

	private readonly Lock _gate = new();
	private readonly Dictionary<string, bool> _muds = new(StringComparer.OrdinalIgnoreCase);
	private CancellationTokenSource? _session;
	private TimeSpan _retry = FirstRetry;
	private IntermudConnectionState _state = IntermudConnectionState.Off;
	private DateTimeOffset? _since;
	private DateTimeOffset? _lastMudlistAt;
	private int _whoAnswered;
	private string? _problem;
	private IntermudListingData? _refusedFor;
	private uint? _sentPort;

	/// <summary>
	/// <c>mud_name</c> values a game starts with. A game still called one of these is not joined: the
	/// router would keep that name for it for good.
	/// </summary>
	public static readonly IReadOnlyList<string> DefaultNames =
		[SharpMUSHOptions.Default().Net.MudName, "PennMUSH Emulation by SharpMUSH"];

	/// <summary>The router the game joins: <c>*i4</c>, which mu*index also reads.</summary>
	public IntermudRouter Router { get; init; } = IntermudRouter.Default;

	/// <summary>The settings when nothing has been saved: not joined.</summary>
	public IntermudListingData Defaults() =>
		new(false, GameName(), Router.ToString(), 0);

	public async ValueTask<IntermudListingData> SettingsAsync() =>
		await serverData.GetExpandedServerDataAsync<IntermudListingData>() ?? Defaults();

	/// <summary>The game's <c>mud_name</c>, which is its name on the network.</summary>
	public string GameName() => options.CurrentValue.Net.MudName.Trim();

	public static bool IsDefaultName(string name) =>
		DefaultNames.Any(defaultName => string.Equals(defaultName, name, StringComparison.OrdinalIgnoreCase));

	public async ValueTask<IntermudStatus> StatusAsync()
	{
		var settings = await SettingsAsync();
		var registered = await secrets.GetAsync(SecretDefinition.IntermudPassword.Name) is string;
		var gameName = GameName();

		lock (_gate)
		{
			return new IntermudStatus(settings.Enabled, settings.Enabled ? _state : IntermudConnectionState.Off,
				settings.Enabled ? settings.MudName : gameName, gameName, IsDefaultName(gameName), registered, _since,
				_lastMudlistAt, _lastMudlistAt is null ? null : _muds.Count(mud => mud.Value), _whoAnswered, _problem);
		}
	}

	/// <summary>
	/// Joins the network under the game's <c>mud_name</c> through <c>*i4</c>, and stays joined. Joining
	/// again after <c>mud_name</c> changed registers the new name; the old name's password is cleared and
	/// the old name stays taken. A refused game tries again.
	/// </summary>
	public async ValueTask<Result<IntermudStatus>> JoinAsync()
	{
		var name = GameName();
		if (IsDefaultName(name))
		{
			return new Error<string>($"The game is still called \"{name}\". Set mud_name to the game's own name before joining.");
		}

		if (name.Length > 64 || name.Any(char.IsControl))
		{
			return new Error<string>("Intermud-3 takes a mud_name of up to 64 printable characters.");
		}

		var current = await SettingsAsync();
		var router = Router.ToString();
		var sameRegistration = string.Equals(name, current.MudName, StringComparison.Ordinal)
			&& string.Equals(router, current.Router, StringComparison.Ordinal);
		if (!sameRegistration)
		{
			await secrets.ClearAsync(SecretDefinition.IntermudPassword.Name);
		}

		await serverData.SetExpandedServerDataAsync(
			new IntermudListingData(true, name, router, sameRegistration ? current.MudlistId : 0));

		lock (_gate)
		{
			_refusedFor = null;
			_problem = null;
			_retry = FirstRetry;
			try
			{
				_session?.Cancel();
			}
			catch (ObjectDisposedException)
			{
				// Between sessions: the next one reads the new settings anyway.
			}
		}

		return await StatusAsync();
	}

	/// <summary>
	/// The connection server said where it listens. The router keeps the port the startup packet named, so a session
	/// that named another one starts again and names the new one: the game may have joined on the 4201 a <c>port</c> of 0
	/// stands for before the connection server reported, or the listener may have moved.
	/// </summary>
	public void ListenersChanged()
	{
		var port = listeners.Advertised(options.CurrentValue.Net).Telnet;
		lock (_gate)
		{
			if (_sentPort is not { } sent || sent == port)
			{
				return;
			}

			_sentPort = null;
			_retry = FirstRetry;
			try
			{
				_session?.Cancel();
			}
			catch (ObjectDisposedException)
			{
				// Between sessions: the next one reads the new port anyway.
			}
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			var settings = await SettingsAsync();
			using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
			bool idle;
			lock (_gate)
			{
				_session = session;
				idle = !settings.Enabled || _refusedFor == settings;
				if (!settings.Enabled)
				{
					Become(IntermudConnectionState.Off);
				}
			}

			if (idle)
			{
				await WaitAsync(Timeout.InfiniteTimeSpan, session.Token);
				continue;
			}

			await ConnectOnceAsync(settings, session.Token);

			TimeSpan wait;
			lock (_gate)
			{
				if (_refusedFor == settings || session.IsCancellationRequested)
				{
					continue;
				}

				Become(IntermudConnectionState.RouterDown);
				wait = _retry;
				_retry = TimeSpan.FromTicks(Math.Min(_retry.Ticks * 2, LastRetry.Ticks));
			}

			await WaitAsync(wait, session.Token);
		}
	}

	private async Task ConnectOnceAsync(IntermudListingData settings, CancellationToken cancellationToken)
	{
		var router = IntermudRouter.Parse(settings.Router) ?? IntermudRouter.Default;
		lock (_gate)
		{
			_sentPort = null;
			Become(IntermudConnectionState.Connecting);
		}

		try
		{
			using var tcp = new TcpClient();
			using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
			{
				connectTimeout.CancelAfter(TimeSpan.FromSeconds(15));
				await tcp.ConnectAsync(router.Host, router.Port, connectTimeout.Token);
			}

			await using var stream = tcp.GetStream();
			var identity = await IdentityAsync(settings);
			await stream.WriteAsync(MudMode.Frame(IntermudPackets.StartupRequest(identity, router)), cancellationToken);
			lock (_gate)
			{
				_sentPort = (uint)identity.PlayerPort;
			}

			// A report that arrived between reading the port and sending it found no port sent yet.
			ListenersChanged();

			await ReadAsync(stream, settings, router, cancellationToken);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			// Stopping, or the settings changed: the loop decides what comes next.
		}
		catch (Exception ex) when (ex is SocketException or IOException or InvalidDataException or OperationCanceledException)
		{
			logger.LogInformation("Intermud-3: {Router} could not be reached: {Reason}", router, ex.Message);
			lock (_gate)
			{
				_problem = $"{router.Name} could not be reached: {ex.Message}";
			}
		}
	}

	private async Task ReadAsync(Stream stream, IntermudListingData settings, IntermudRouter router,
		CancellationToken cancellationToken)
	{
		using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		startup.CancelAfter(StartupTimeout);
		var connected = false;

		while (true)
		{
			object? value;
			try
			{
				value = await MudMode.ReadPacketAsync(stream, connected ? cancellationToken : startup.Token);
			}
			catch (OperationCanceledException) when (!connected && !cancellationToken.IsCancellationRequested)
			{
				lock (_gate)
				{
					_problem = $"{router.Name} did not answer the startup within a minute. A router drops a startup it will not take without saying why.";
				}

				return;
			}

			if (value is null)
			{
				lock (_gate)
				{
					_problem ??= $"{router.Name} closed the connection.";
				}

				return;
			}

			switch (IntermudPackets.Parse(value))
			{
				case IntermudPacket.StartupReply reply:
					if (await KeepPasswordAsync(reply.Password) is Error<string> kept)
					{
						lock (_gate)
						{
							_problem = kept.Value;
						}

						return;
					}

					connected = true;
					lock (_gate)
					{
						_problem = null;
						_retry = FirstRetry;
						Become(IntermudConnectionState.Connected);
					}

					logger.LogInformation("Intermud-3: joined {Router} as {Name}", router, settings.MudName);
					break;

				case IntermudPacket.Mudlist list:
					lock (_gate)
					{
						foreach (var (name, up) in list.Muds)
						{
							_muds[name] = up;
						}

						_lastMudlistAt = clock.GetUtcNow();
					}

					// Only the list's id, and only while the saved settings are still the ones this session
					// connected with: an admin's change in the meantime is not overwritten.
					if (await SettingsAsync() == settings)
					{
						settings = settings with { MudlistId = list.Id };
						await serverData.SetExpandedServerDataAsync(settings);
					}

					break;

				case IntermudPacket.WhoRequest request:
					await stream.WriteAsync(
						MudMode.Frame(IntermudPackets.WhoReply(settings.MudName, request, await PlayersAsync())),
						cancellationToken);
					lock (_gate)
					{
						_whoAnswered++;
					}

					break;

				case IntermudPacket.Error error when !connected:
					logger.LogWarning("Intermud-3: {Router} refused {Name}: {Code} {Message}", router, settings.MudName,
						error.Code, error.Message);
					lock (_gate)
					{
						_refusedFor = settings;
						_problem = $"{router.Name} refused the game: {error.Message} ({error.Code})";
						Become(IntermudConnectionState.Refused);
					}

					return;

				case IntermudPacket.Error error:
					logger.LogDebug("Intermud-3: {Code} {Message}", error.Code, error.Message);
					break;
			}
		}
	}

	private async ValueTask<IntermudIdentity> IdentityAsync(IntermudListingData settings)
	{
		var password = await secrets.GetAsync(SecretDefinition.IntermudPassword.Name) switch
		{
			string text when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) => number,
			_ => 0L
		};

		var current = options.CurrentValue;
		var mssp = MsspCatalog.Normalize(current.Mssp.Variables, out _);
		var contact = mssp.TryGetValue("CONTACT", out var contacts) && contacts is [.., var address] ? address : "";

		return new IntermudIdentity(settings.MudName, password, password == 0 ? 0 : settings.MudlistId,
			(int)listeners.Advertised(current.Net).Telnet, $"SharpMUSH {Implementation.Generated.VersionInfo.SharpMUSHVersion}", "open", contact);
	}

	private async ValueTask<Result<long>> KeepPasswordAsync(long password)
	{
		if (password == 0)
		{
			return new Error<string>("The router accepted the game but sent no password.");
		}

		var text = password.ToString(CultureInfo.InvariantCulture);
		if (await secrets.GetAsync(SecretDefinition.IntermudPassword.Name) is string stored && stored == text)
		{
			return password;
		}

		return await secrets.SetAsync(SecretDefinition.IntermudPassword.Name, text,
				new SecretAuthor("intermud", "Intermud-3 router")) switch
		{
			Error<string> error => new Error<string>($"The router's password could not be kept: {error.Value}"),
			_ => password
		};
	}

	/// <summary>
	/// Who is on, as <c>WHO</c> shows it to someone at the login screen: connections not yet logged in,
	/// hidden connections and DARK players left out.
	/// </summary>
	private async ValueTask<List<(string Name, long IdleSeconds)>> PlayersAsync()
	{
		var players = new List<(string Name, long IdleSeconds)>();
		await foreach (var connection in connections.GetAll())
		{
			if (!connection.IsPresent || connection.IsHidden || connection.Ref is not { } reference
					|| await mediator.Send(new GetObjectNodeQuery(reference)) is not AnySharpObject player
					|| await player.HasFlag("DARK"))
			{
				continue;
			}

			players.Add((player.Object().Name, (long)(connection.Idle ?? TimeSpan.Zero).TotalSeconds));
		}

		return players;
	}

	private void Become(IntermudConnectionState state)
	{
		if (_state != state)
		{
			_state = state;
			_since = clock.GetUtcNow();
		}
	}

	private async Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
	{
		try
		{
			await Task.Delay(delay, clock, cancellationToken);
		}
		catch (OperationCanceledException)
		{
			// Woken early by a change of settings or by shutdown.
		}
	}
}
