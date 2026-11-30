using System.Globalization;
using System.Net.Sockets;
using Mediator;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services.Listings.Intermud;

/// <summary>
/// The game's place on Intermud-3: one TCP connection to a router, held open while the admin has
/// joined. The game says who it is (<c>startup-req-3</c>), keeps the password the router issues, reads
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
/// again; a change of settings tries again. A router that cannot be reached is retried, 30 seconds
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

	/// <summary>The settings when nothing has been saved: off, under the game's name, through <c>*i4</c>.</summary>
	public IntermudListingData Defaults() =>
		new(false, options.CurrentValue.Net.MudName, IntermudRouter.Default.ToString(), 0);

	public async ValueTask<IntermudListingData> SettingsAsync() =>
		await serverData.GetExpandedServerDataAsync<IntermudListingData>() ?? Defaults();

	public async ValueTask<IntermudStatus> StatusAsync()
	{
		var settings = await SettingsAsync();
		var registered = await secrets.GetAsync(SecretDefinition.IntermudPassword.Name) is string;

		lock (_gate)
		{
			return new IntermudStatus(settings.Enabled, settings.Enabled ? _state : IntermudConnectionState.Off,
				settings.MudName, settings.Router, registered, _since, _lastMudlistAt,
				_lastMudlistAt is null ? null : _muds.Count(mud => mud.Value), _whoAnswered, _problem);
		}
	}

	/// <summary>
	/// Joins, leaves, or changes the name or router, and reconnects with the new settings. A new name is
	/// a new registration, so the old name's password is cleared.
	/// </summary>
	public async ValueTask<Result<IntermudStatus>> ApplyAsync(IntermudSettingsRequest request)
	{
		var current = await SettingsAsync();
		var name = string.IsNullOrWhiteSpace(request.MudName) ? current.MudName : request.MudName.Trim();
		if (name.Length is 0 or > 64 || name.Any(char.IsControl))
		{
			return new Error<string>("A mud name is 1 to 64 printable characters.");
		}

		var router = string.IsNullOrWhiteSpace(request.Router)
			? IntermudRouter.Parse(current.Router) ?? IntermudRouter.Default
			: IntermudRouter.Parse(request.Router);
		if (router is null)
		{
			return new Error<string>("Write the router as its name, host and port, such as *i4 204.209.44.3 8080.");
		}

		if (!string.Equals(name, current.MudName, StringComparison.Ordinal))
		{
			await secrets.ClearAsync(SecretDefinition.IntermudPassword.Name);
		}

		var next = new IntermudListingData(request.Enabled, name, router.ToString(),
			string.Equals(name, current.MudName, StringComparison.Ordinal) ? current.MudlistId : 0);
		await serverData.SetExpandedServerDataAsync(next);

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
			await stream.WriteAsync(MudMode.Frame(IntermudPackets.StartupRequest(await IdentityAsync(settings), router)),
				cancellationToken);

			await ReadAsync(stream, settings, router, cancellationToken);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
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
					await KeepPasswordAsync(reply.Password);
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

					settings = settings with { MudlistId = list.Id };
					await serverData.SetExpandedServerDataAsync(settings);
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
			(int)current.Net.Port, $"SharpMUSH {Implementation.Generated.VersionInfo.SharpMUSHVersion}", "open", contact);
	}

	private async ValueTask KeepPasswordAsync(long password)
	{
		var text = password.ToString(CultureInfo.InvariantCulture);
		if (await secrets.GetAsync(SecretDefinition.IntermudPassword.Name) is string stored && stored == text)
		{
			return;
		}

		await secrets.SetAsync(SecretDefinition.IntermudPassword.Name, text, new SecretAuthor("intermud", "Intermud-3 router"));
	}

	/// <summary>Who is on, as <c>WHO</c> shows it to someone at the login screen: hidden players left out.</summary>
	private async ValueTask<List<(string Name, long IdleSeconds)>> PlayersAsync()
	{
		var players = new List<(string Name, long IdleSeconds)>();
		await foreach (var connection in connections.GetAll())
		{
			if (connection.IsHidden || connection.Ref is not { } reference
					|| await mediator.Send(new GetObjectNodeQuery(reference)) is not AnySharpObject player)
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
		}
	}
}
