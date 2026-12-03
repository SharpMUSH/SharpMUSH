using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MySqlConnector;
using NSubstitute;
using Quartz;
using Serilog;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.SocketServer.ProtocolHandlers;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Library;
using SharpMUSH.Library.Models.RecurringJobs;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Services.RecurringJobs;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using TUnit.AspNetCore;
using TUnit.Core.Interfaces;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// TestWebApplicationFactory variant that configures the SharpMUSH Server
/// for integration testing without mocking <see cref="INotifyService"/>.
/// This allows the real notification path (connect.txt → NATS → TCP) to function.
/// </summary>
/// <param name="sqlConnectionString">MySQL connection string for the test database.</param>
/// <param name="configFile">Path to the mushcnf.dst test configuration file.</param>
/// <param name="natsUrl">
/// NATS URL of the shared test NATS server.  Set via
/// <see cref="Environment.SetEnvironmentVariable"/> inside
/// <see cref="ConfigureWebHost"/> so it is guaranteed to be in place before
/// <c>Program.Main()</c> calls <c>NatsStrategyProvider.GetStrategy()</c>.
/// </param>
/// <param name="worldPath">The host's own Lightning world, never the session's.</param>
internal class TelnetIntegrationServerBuilderFactory<TProgram>(
	string sqlConnectionString,
	string configFile,
	string natsUrl,
	string worldPath) :
	TestWebApplicationFactory<TProgram> where TProgram : class
{
	/// <summary>
	/// Stops the hosted services cleanly via <see cref="IHostApplicationLifetime"/>
	/// without calling the base <see cref="WebApplicationFactory{TEntryPoint}.DisposeAsync"/>.
	/// Calling base disposal can trigger global OpenTelemetry / MemoryCache teardown that
	/// interferes with the session-level <see cref="ServerWebAppFactory"/>, causing
	/// <see cref="ObjectDisposedException"/> in FusionCache while other tests are still running.
	/// </summary>
	public new async ValueTask DisposeAsync()
	{
		try
		{
			var lifetime = Services.GetService<IHostApplicationLifetime>();
			lifetime?.StopApplication();
			await Task.Delay(500);
		}
		catch { /* best-effort */ }

		GC.SuppressFinalize(this);
	}

	protected override void ConfigureWebHost(IWebHostBuilder builder)
	{
		Log.Logger = TestDiagnostics.CreateLogger();
		TestDiagnostics.ConfigureHost(builder);

		// Point the Server at the shared NATS instance.
		// Setting the env var here (inside ConfigureWebHost) ensures the value is in place
		// before Program.Main() calls NatsStrategyProvider.GetStrategy(), which reads it.
		Environment.SetEnvironmentVariable("NATS_URL", natsUrl);

		// Ensure colors.json exists in the test output directory (required by Server startup)
		var colorFile = Path.Join(AppContext.BaseDirectory, "colors.json");
		if (!File.Exists(colorFile))
		{
			var temp = Path.Join(Path.GetTempPath(), "colors.json");
			File.WriteAllText(temp, "{}");
			try { File.Copy(temp, colorFile, true); } catch { /* best-effort */ }
		}

		builder.ConfigureTestServices(services =>
		{
			TestHostServices.RemoveRecurringJobRunner(services);
			TestHostServices.RecordServerRestarts(services);
			// SHARPMUSH_LIGHTNING_PATH names the primary host's world when one is running in this process.
			services.RemoveAll<LightningWorldPath>();
			services.AddSingleton(new LightningWorldPath(worldPath));
		});

		builder.ConfigureServices(sc =>
		{
			var optionsSubstitute = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
			var optionsMonitor = Substitute.For<IOptionsMonitor<SharpMUSHOptions>>();
			var config = ReadPennMushConfig.Create(configFile);

			var csb = new MySqlConnectionStringBuilder(sqlConnectionString);
			var sqlHost = csb.Port > 0 ? $"{csb.Server}:{csb.Port}" : (csb.Server ?? "localhost");
			var sqlConfigOverride = config with
			{
				Net = config.Net with
				{
					SqlHost = sqlHost,
					SqlDatabase = csb.Database ?? "",
					SqlUsername = csb.UserID ?? "",
					SqlPlatform = "mysql"
				}
			};

			optionsSubstitute.CurrentValue.Returns(config);
			optionsMonitor.CurrentValue.Returns(sqlConfigOverride);

			sc.RemoveAll<IOptionsWrapper<SharpMUSHOptions>>();
			sc.AddSingleton(optionsSubstitute);

			sc.RemoveAll<ISqlService>();
			sc.AddSingleton<ISqlService>(new SqlService(optionsMonitor, FixedSecrets.With(SecretDefinition.SqlPassword.Name, csb.Password ?? "")));

			// INotifyService is intentionally NOT overridden here so the real
			// NotifyService (registered by Startup.cs) is used.  This allows
			// connect.txt content to flow via NATS to the TCP connection.
		});
	}
}

/// <summary>
/// Combined integration fixture that starts both the SharpMUSH Server and the
/// ConnectionServer, sharing the session-wide NATS instance so that the
/// two services can communicate without additional container overhead.
/// </summary>
public class TelnetIntegrationFixture : IAsyncInitializer, IAsyncDisposable
{
	/// <summary>Session-wide NATS shared with all other tests.</summary>
	[ClassDataSource<NatsTestServer>(Shared = SharedType.PerTestSession)]
	public required NatsTestServer NatsTestServer { get; init; }

	/// <summary>
	/// The session's MySQL: the host needs a connection string, but no telnet test runs SQL, so a
	/// container of its own would only add a start-up.
	/// </summary>
	[ClassDataSource<MySqlTestServer>(Shared = SharedType.PerTestSession)]
	public required MySqlTestServer MySqlTestServer { get; init; }

	/// <summary>Telnet port assigned to the ConnectionServer during initialisation.</summary>
	public int TelnetPort { get; private set; }

	public IServiceProvider ConnectionServerServices => _connectionServerApp!.Services;
	public IServiceProvider ServerServices => _serverFactory!.Services;

	private TelnetIntegrationServerBuilderFactory<SharpMUSH.Server.Program>? _serverFactory;
	private WebApplication? _connectionServerApp;
	private WebApplication? _renderingWorkerApp;
	private readonly string _renderingDirectory = Path.Join(Path.GetTempPath(), "sm-integration-" + Guid.NewGuid().ToString("N"));
	private readonly string _worldPath = Path.Join(Path.GetTempPath(), "sm-integration-world-" + Guid.NewGuid().ToString("N"));

	public async Task InitializeAsync()
	{
		var natsPort = NatsTestServer.Instance.GetMappedPublicPort(4222);
		var natsUrl = $"nats://localhost:{natsPort}";

		// natsUrl is passed to the factory so it can be set inside ConfigureWebHost,
		// which runs immediately before Program.Main().
		var configFile = Path.Join(AppContext.BaseDirectory, "Configuration", "Testfile", "mushcnf.dst");
		_serverFactory = new TelnetIntegrationServerBuilderFactory<SharpMUSH.Server.Program>(
			MySqlTestServer.Instance.GetConnectionString(),
			configFile,
			natsUrl,
			_worldPath);

		// Accessing Services triggers the host build, which starts all hosted services
		// (including NatsJetStreamConsumerService that listens for ConnectionEstablishedMessage).
		var serverServices = _serverFactory.Services;

		var schedulerFactory = serverServices.GetRequiredService<ISchedulerFactory>();
		var scheduler = await schedulerFactory.GetScheduler();
		if (scheduler.Status == SchedulerStatus.Created) await scheduler.Start();

		TelnetPort = FindFreePort();
		var httpPort = FindFreePort();
		var renderingSocket = Path.Join(_renderingDirectory, "render.sock");
		_renderingWorkerApp = SharpMUSH.RenderingWorker.Program.CreateApplication(TestDiagnostics.HostArguments, renderingSocket);
		await _renderingWorkerApp.StartAsync();

		var csArgs = new[]
		{
			$"--ConnectionServer:TelnetPort={TelnetPort}",
			$"--ConnectionServer:HttpPort={httpPort}",
			"--ConnectionServer:MxpEnabled=true",
			"--Rendering:SocketPath=" + renderingSocket
		};

		// Integration tests exercise the production Unix-socket rendering path, including Pueblo/MXP.
		_connectionServerApp = await SharpMUSH.SocketServer.Program.CreateHostBuilderAsync([.. csArgs, .. TestDiagnostics.HostArguments], natsUrl);

		_connectionServerApp.UseWebSockets();
		var wsHandler = _connectionServerApp.Services.GetRequiredService<WebSocketServer>();
		_connectionServerApp.Map("/ws", wsHandler.HandleWebSocketAsync);
		_connectionServerApp.MapControllers();
		_connectionServerApp.MapGet("/", () => "SharpMUSH Connection Server");
		_connectionServerApp.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
		_connectionServerApp.MapGet("/ready", () => Results.Ok(new { status = "ready" }));
		_connectionServerApp.MapPrometheusScrapingEndpoint();

		await _connectionServerApp.StartAsync();

		// Allow NATS consumer subscriptions to settle before the test connects
		await Task.Delay(TimeSpan.FromSeconds(3));
	}

	public async ValueTask DisposeAsync()
	{
		if (_connectionServerApp != null)
		{
			await _connectionServerApp.StopAsync();
			await _connectionServerApp.DisposeAsync();
		}

		if (_renderingWorkerApp != null)
		{
			await _renderingWorkerApp.StopAsync();
			await _renderingWorkerApp.DisposeAsync();
		}
		if (Directory.Exists(_renderingDirectory)) Directory.Delete(_renderingDirectory, recursive: true);

		if (_serverFactory != null)
		{
			var schedulerFactory = _serverFactory.Services.GetService<ISchedulerFactory>();
			if (schedulerFactory != null)
			{
				var scheduler = await schedulerFactory.GetScheduler();
				if (scheduler.Status is not (SchedulerStatus.Created or SchedulerStatus.Shutdown or SchedulerStatus.ShuttingDown))
				{
					using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
					try { await scheduler.Shutdown(waitForJobsToComplete: false, cts.Token); }
					catch (OperationCanceledException) { /* timeout during shutdown is OK */ }
				}
			}

			await _serverFactory.DisposeAsync();
		}
		TestWorldFiles.Delete(_worldPath);

		GC.SuppressFinalize(this);
	}

	private static int FindFreePort()
	{
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();
		return port;
	}
}

/// <summary>
/// Full end-to-end integration tests for the telnet connection path.
/// These tests are marked <see cref="ExplicitAttribute"/> because they require
/// a fully running NATS server and MySQL database, and involve real TCP connections
/// with multi-second timeouts that are not suitable for the standard CI test pass.
/// Run with: --treenode-filter "/*/*/TelnetIntegrationTests/*"
/// </summary>
[Category("NeedsSetup")]
[Explicit]
[NotInParallel]
public class TelnetIntegrationTests
{
	private const int ReceiveTimeoutMs = 20_000;
	private const int PollingIntervalMs = 200;

	// The connect screen styles its text ("Welcome to \e[1mSharpMUSH\e[0m!"), so the reads compare it
	// without the escape sequences.
	private static readonly Regex AnsiEscape = new(@"\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

	[ClassDataSource<TelnetIntegrationFixture>(Shared = SharedType.PerClass)]
	public required TelnetIntegrationFixture Fixture { get; init; }

	/// <summary>
	/// Verifies that a newly opened TCP connection to the telnet port receives the
	/// SharpMUSH login screen (the content of connect.txt) within a reasonable timeout.
	/// </summary>
	[Test]
	[Timeout(60_000)]
	public async Task TelnetConnection_ReceivesLoginScreen(CancellationToken cancellationToken)
	{
		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, Fixture.TelnetPort);
		client.ReceiveTimeout = ReceiveTimeoutMs;

		await using var stream = client.GetStream();
		var received = await ReadUntilAsync(stream, s => s.Contains("Welcome to SharpMUSH"), cancellationToken);

		await Assert.That(received).Contains("Welcome to SharpMUSH")
			.Because("A new telnet connection must receive the connect.txt login screen");
	}

	/// <summary>
	/// Verifies that a player can log in as God (empty password) via the telnet connection
	/// and that after login the first room description ("Room Zero") is sent automatically.
	/// This exercises the full end-to-end path:
	///   TCP → TelnetInputMessage → NATS → Server connect command → look → NATS → TCP.
	/// </summary>
	[Test]
	[Timeout(120_000)]
	public async Task TelnetConnection_CanLogin_AndSeesFirstRoom(CancellationToken cancellationToken)
	{
		using var client = new TcpClient();
		await client.ConnectAsync(IPAddress.Loopback, Fixture.TelnetPort);
		client.ReceiveTimeout = ReceiveTimeoutMs;

		await using var stream = client.GetStream();

		var loginScreen = await ReadUntilAsync(stream, s => s.Contains("Welcome to SharpMUSH"), cancellationToken);
		await Assert.That(loginScreen).Contains("Welcome to SharpMUSH")
			.Because("Login screen must appear before we can log in");

		await SendLineAsync(stream, "connect God", cancellationToken);

		var postLogin = await ReadUntilAsync(stream, s => s.Contains("Room Zero"), cancellationToken);

		await Assert.That(postLogin).Contains("Room Zero")
			.Because("After logging in as God, the auto-look should show Room Zero");
	}

	/// <summary>
	/// The session's primary host opens the world <c>SHARPMUSH_LIGHTNING_PATH</c> names, and a second LMDB
	/// environment on one path in one process is unsafe. Run alone, the variable is unset and the default is
	/// a relative directory that outlives the run. The engine host must own a temporary world instead.
	/// </summary>
	[Test]
	public async Task EngineHostOwnsAPrivateWorld()
	{
		var path = Fixture.ServerServices.GetRequiredService<LightningDatabase>().Store.Path;
		await Assert.That(path).IsNotEqualTo(Environment.GetEnvironmentVariable("SHARPMUSH_LIGHTNING_PATH"));
		await Assert.That(path).StartsWith(Path.GetTempPath());
	}

	/// <summary>
	/// A job runner in this engine host would fire the recurring-job tests' jobs on the real clock whenever
	/// it shares their world. An overdue job must read back untouched.
	/// </summary>
	[Test]
	[Timeout(60_000)]
	public async Task EngineHostRunsNoRecurringJobs(CancellationToken cancellationToken)
	{
		var store = Fixture.ServerServices.GetRequiredService<IExpandedDataStore>();
		var job = new RecurringJob(Guid.NewGuid().ToString("N"), "no-account", "#1:0", "#1:0", "RUN",
			"* * * * *", "UTC", "", true, 1, 0, null, null, "scheduled", null);
		await store.SetExpandedServerData(RecurringJobService.StorageKey, new RecurringJobDocument([job]), cancellationToken);
		try
		{
			// The runner polls every second; two ticks would have claimed the job.
			await Task.Delay(TimeSpan.FromSeconds(2.5), cancellationToken);
			var seen = await store.GetExpandedServerData<RecurringJobDocument>(RecurringJobService.StorageKey, cancellationToken);
			await Assert.That(seen!.Jobs.Single()).IsEqualTo(job);
		}
		finally
		{
			await store.SetExpandedServerData(RecurringJobService.StorageKey, new RecurringJobDocument([]), CancellationToken.None);
		}
	}

	/// <summary>
	/// Reads from <paramref name="stream"/> polling every <see cref="PollingIntervalMs"/> ms,
	/// accumulating text with telnet negotiation and ANSI escapes stripped, until <paramref name="stopCondition"/> returns true or the
	/// cancellation token fires.
	/// </summary>
	private static async Task<string> ReadUntilAsync(
		NetworkStream stream,
		Func<string, bool> stopCondition,
		CancellationToken cancellationToken)
	{
		var buffer = new byte[4096];
		var received = new StringBuilder();

		while (!cancellationToken.IsCancellationRequested)
		{
			if (stream.DataAvailable)
			{
				var bytesRead = await stream.ReadAsync(buffer, cancellationToken);
				if (bytesRead > 0)
				{
					received.Append(StripTelnetControlBytes(buffer, bytesRead));
					if (stopCondition(AnsiEscape.Replace(received.ToString(), "")))
						break;
				}
			}
			else
			{
				try { await Task.Delay(PollingIntervalMs, cancellationToken); }
				catch (OperationCanceledException) { break; }
			}
		}

		return AnsiEscape.Replace(received.ToString(), "");
	}

	/// <summary>
	/// Writes a text line (appending CRLF) to the telnet stream.
	/// </summary>
	private static async Task SendLineAsync(NetworkStream stream, string line, CancellationToken cancellationToken)
	{
		var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
		await stream.WriteAsync(bytes, cancellationToken);
		await stream.FlushAsync(cancellationToken);
	}

	/// <summary>
	/// Strips IAC telnet negotiation sequences from a raw byte buffer and returns
	/// the resulting printable text.
	/// </summary>
	private static string StripTelnetControlBytes(byte[] data, int length)
	{
		var result = new List<byte>(length);
		for (var i = 0; i < length; i++)
		{
			if (data[i] != 0xFF) // not IAC
			{
				result.Add(data[i]);
				continue;
			}

			// IAC — consume the command sequence without emitting bytes
			if (i + 1 >= length) break;
			var cmd = data[i + 1];

			if (cmd is 0xFB or 0xFC or 0xFD or 0xFE) // WILL / WONT / DO / DONT + option byte
			{
				i += 2;
			}
			else if (cmd == 0xFF) // escaped IAC (0xFF 0xFF → literal 0xFF)
			{
				result.Add(0xFF);
				i++;
			}
			else
			{
				i++; // 2-byte sequence: IAC + sub-command
			}
		}

		return Encoding.UTF8.GetString(result.ToArray());
	}
}
