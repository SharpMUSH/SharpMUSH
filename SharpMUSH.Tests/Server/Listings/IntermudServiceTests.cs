using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Tests.Server.Listings;

/// <summary>The Intermud-3 client against a router on the loopback interface that speaks MudMode.</summary>
public class IntermudServiceTests
{
	private sealed class Harness : IAsyncDisposable
	{
		public readonly TcpListener Router = new(IPAddress.Loopback, 0);
		public readonly MemorySecrets Secrets = new();
		public readonly IExpandedObjectDataService ServerData = MemoryServerData.Create();
		public readonly IntermudService Service;
		public SharpMUSHOptions Options;

		public Harness(string mudName = "Example MUSH")
		{
			Router.Start();
			Options = SharpMUSHOptions.Default();
			Options = Options with
			{
				Net = Options.Net with { MudName = mudName },
				Mssp = new MsspOptions(new Dictionary<string, string[]> { ["CONTACT"] = ["admin@example.org"] })
			};
			var wrapper = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
			wrapper.CurrentValue.Returns(_ => Options);
			var connections = Substitute.For<IConnectionService>();
			connections.GetAll().Returns(_ => AsyncEnumerable.Empty<IConnectionService.ConnectionData>());

			Service = new IntermudService(ServerData, Secrets, wrapper, connections, Substitute.For<Mediator.IMediator>(),
				TimeProvider.System, NullLogger<IntermudService>.Instance)
			{
				Router = new IntermudRouter("*test", "127.0.0.1", ((IPEndPoint)Router.LocalEndpoint).Port)
			};
		}

		public string RouterText => Service.Router.ToString();

		public void Rename(string mudName) => Options = Options with { Net = Options.Net with { MudName = mudName } };

		public async ValueTask DisposeAsync()
		{
			await Service.StopAsync(CancellationToken.None);
			Service.Dispose();
			Router.Stop();
		}
	}

	private static async Task<IntermudStatus> WaitForAsync(IntermudService service, Func<IntermudStatus, bool> done)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		while (true)
		{
			var status = await service.StatusAsync();
			if (done(status))
			{
				return status;
			}

			await Task.Delay(20, timeout.Token);
		}
	}

	private static async Task SendAsync(Stream stream, string lpc)
	{
		await stream.WriteAsync(MudMode.Frame(MudMode.Read(lpc)));
	}

	[Test]
	public async Task JoinsKeepsThePasswordReadsTheMudlistAndAnswersWho()
	{
		await using var harness = new Harness();
		await harness.Service.StartAsync(CancellationToken.None);

		var applied = await harness.Service.JoinAsync();
		await Assert.That(applied is IntermudStatus).IsTrue();

		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		using var client = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var stream = client.GetStream();

		var startup = (List<object?>)(await MudMode.ReadPacketAsync(stream, timeout.Token))!;
		await Assert.That(startup[0]).IsEqualTo("startup-req-3");
		await Assert.That(startup[2]).IsEqualTo("Example MUSH");
		await Assert.That(startup[4]).IsEqualTo("*test");
		await Assert.That(startup[6]).IsEqualTo(0L);
		await Assert.That(startup[9]).IsEqualTo(4201L);
		await Assert.That(startup[17]).IsEqualTo("admin@example.org");
		await Assert.That(((Dictionary<object, object?>)startup[18]!)["who"]).IsEqualTo(1L);

		await SendAsync(stream, "({\"startup-reply\",5,\"*test\",0,\"Example MUSH\",0,({({\"*test\",\"127.0.0.1 1\",}),}),987654,})");
		await SendAsync(stream, "({\"mudlist\",5,\"*test\",0,\"Example MUSH\",0,42,([\"Example MUSH\":({-1,}),\"Other\":({-1,}),\"Down\":({0,}),]),})");
		await SendAsync(stream, "({\"who-req\",5,\"Other\",\"wren\",\"Example MUSH\",0,})");

		var who = (List<object?>)(await MudMode.ReadPacketAsync(stream, timeout.Token))!;
		await Assert.That(who[0]).IsEqualTo("who-reply");
		await Assert.That(who[4]).IsEqualTo("Other");
		await Assert.That(who[5]).IsEqualTo("wren");

		var status = await WaitForAsync(harness.Service, s => s is { MudsOnNetwork: not null, WhoRequestsAnswered: 1 });
		await Assert.That(status.State).IsEqualTo(IntermudConnectionState.Connected);
		await Assert.That(status.Registered).IsTrue();
		await Assert.That(status.MudsOnNetwork).IsEqualTo(2);
		await Assert.That(harness.Secrets.Values[SecretDefinition.IntermudPassword.Name]).IsEqualTo("987654");
		await Assert.That((await harness.ServerData.GetExpandedServerDataAsync<IntermudListingData>())!.MudlistId).IsEqualTo(42L);
	}

	/// <summary>
	/// A game whose <c>port</c> changes after it joined (the connection server reported where players reach it) starts its
	/// session again, so the router lists the port players use. The same port again changes nothing.
	/// </summary>
	[Test]
	public async Task AChangedPortStartsTheSessionAgainWithTheNewPort()
	{
		await using var harness = new Harness();
		await harness.Service.StartAsync(CancellationToken.None);
		await harness.Service.JoinAsync();

		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		using var first = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var startup = (List<object?>)(await MudMode.ReadPacketAsync(first.GetStream(), timeout.Token))!;
		await Assert.That(startup[9]).IsEqualTo(4201L);

		harness.Service.PortChanged(4201);
		harness.Options = harness.Options with { Net = harness.Options.Net with { Port = 4000 } };
		harness.Service.PortChanged(4000);

		using var second = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var again = (List<object?>)(await MudMode.ReadPacketAsync(second.GetStream(), timeout.Token))!;
		await Assert.That(again[0]).IsEqualTo("startup-req-3");
		await Assert.That(again[9]).IsEqualTo(4000L);
	}

	[Test]
	public async Task ARefusedStartupStopsAndShowsTheRoutersReason()
	{
		await using var harness = new Harness("Taken Name");
		await harness.Service.StartAsync(CancellationToken.None);
		await harness.Service.JoinAsync();

		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		using var client = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var stream = client.GetStream();
		await MudMode.ReadPacketAsync(stream, timeout.Token);
		await SendAsync(stream,
			"({\"error\",5,\"*test\",0,\"Taken Name\",0,\"not-allowed\",\"Bad password for that name\",({\"startup-req-3\",}),})");

		var status = await WaitForAsync(harness.Service, s => s.State is IntermudConnectionState.Refused);

		await Assert.That(status.Problem).IsEqualTo("*test refused the game: Bad password for that name (not-allowed)");
		await Assert.That(status.Registered).IsFalse();
	}

	[Test]
	public async Task ANewNameClearsTheOldPassword()
	{
		await using var harness = new Harness("Old Name");
		harness.Secrets.Values[SecretDefinition.IntermudPassword.Name] = "111";
		await harness.ServerData.SetExpandedServerDataAsync(new IntermudListingData(true, "Old Name", harness.RouterText, 9));
		harness.Rename("New Name");

		var status = await harness.Service.StatusAsync();
		await Assert.That(status.MudName).IsEqualTo("Old Name");
		await Assert.That(status.GameName).IsEqualTo("New Name");

		await harness.Service.JoinAsync();

		await Assert.That(harness.Secrets.Values.ContainsKey(SecretDefinition.IntermudPassword.Name)).IsFalse();
		var saved = await harness.ServerData.GetExpandedServerDataAsync<IntermudListingData>();
		await Assert.That(saved).IsEqualTo(new IntermudListingData(true, "New Name", harness.RouterText, 0));
	}

	[Test]
	public async Task ANewRouterClearsTheOldPassword()
	{
		await using var harness = new Harness();
		harness.Secrets.Values[SecretDefinition.IntermudPassword.Name] = "111";
		await harness.ServerData.SetExpandedServerDataAsync(new IntermudListingData(true, "Example MUSH", "*dalet 97.107.133.86 8787", 9));

		await harness.Service.JoinAsync();

		await Assert.That(harness.Secrets.Values.ContainsKey(SecretDefinition.IntermudPassword.Name)).IsFalse();
		var saved = await harness.ServerData.GetExpandedServerDataAsync<IntermudListingData>();
		await Assert.That(saved).IsEqualTo(new IntermudListingData(true, "Example MUSH", harness.RouterText, 0));
	}

	/// <summary>
	/// A join that lands while the service is still reading the settings, as at server start, is acted on: the read
	/// here answers "not joined" only after the join was saved.
	/// </summary>
	[Test]
	public async Task AJoinWhileTheSettingsAreBeingReadIsNotMissed()
	{
		await using var harness = new Harness();
		IntermudListingData? saved = null;
		var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var firstRead = new TaskCompletionSource<IntermudListingData?>(TaskCreationOptions.RunContinuationsAsynchronously);
		harness.ServerData.SetExpandedServerDataAsync(Arg.Any<IntermudListingData>(), Arg.Any<bool>())
			.Returns(call =>
			{
				saved = call.Arg<IntermudListingData>();
				return ValueTask.CompletedTask;
			});
		harness.ServerData.GetExpandedServerDataAsync<IntermudListingData>().Returns(
			_ =>
			{
				reading.SetResult();
				return new ValueTask<IntermudListingData?>(firstRead.Task);
			},
			_ => ValueTask.FromResult(saved));

		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		await harness.Service.StartAsync(CancellationToken.None);
		await reading.Task.WaitAsync(timeout.Token);
		await harness.Service.JoinAsync();
		firstRead.SetResult(null);

		using var client = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var startup = (List<object?>)(await MudMode.ReadPacketAsync(client.GetStream(), timeout.Token))!;
		await Assert.That(startup[2]).IsEqualTo("Example MUSH");
	}

	[Test]
	public async Task AStartupReplyWithoutAPasswordIsNotAJoin()
	{
		await using var harness = new Harness();
		await harness.Service.StartAsync(CancellationToken.None);
		await harness.Service.JoinAsync();

		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		using var client = await harness.Router.AcceptTcpClientAsync(timeout.Token);
		var stream = client.GetStream();
		await MudMode.ReadPacketAsync(stream, timeout.Token);
		await SendAsync(stream, "({\"startup-reply\",5,\"*test\",0,\"Example MUSH\",0,({}),\"oops\",})");

		var status = await WaitForAsync(harness.Service, s => s.State is IntermudConnectionState.RouterDown);

		await Assert.That(status.Problem).IsEqualTo("The router accepted the game but sent no password.");
		await Assert.That(status.Registered).IsFalse();
	}

	[Test]
	[Arguments("SharpMUSH", "Set mud_name")]
	[Arguments("pennmush emulation by sharpmush", "Set mud_name")]
	[Arguments("A name that runs on for far longer than any router will take as the name of one game", "up to 64")]
	public async Task RefusesADefaultOrUnusableName(string name, string expected)
	{
		await using var harness = new Harness(name);

		var status = await harness.Service.StatusAsync();
		var result = await harness.Service.JoinAsync();

		await Assert.That(status.NameIsDefault).IsEqualTo(expected == "Set mud_name");
		await Assert.That(result is SharpMUSH.Library.DiscriminatedUnions.Error<string> error && error.Value.Contains(expected)).IsTrue();
		await Assert.That(await harness.ServerData.GetExpandedServerDataAsync<IntermudListingData>()).IsNull();
	}
}
