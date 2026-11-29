using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The typing package and its typing-scene bridge, both installed at first boot, driven the way a client drives
/// them: a <c>Client.Typing</c> message arrives as <c>SOCKET`GMCP</c>, a player walks out, a connection closes.
/// What each connection was sent is read off the NATS subject the connection server consumes out-of-band output
/// from, up to a probe God sends each watched connection afterwards, so "sent nothing" is an observation.
/// </summary>
[NotInParallel]
public class TypingIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private const string Local = "Client.Typing.Local";
	private const string Scene = "Client.Typing.CurrentScene";

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IEventService Events => WebAppFactoryArg.Services.GetRequiredService<IEventService>();

	private sealed record Client(DBRef DbRef, long Handle, string Name)
	{
		public string Number => $"#{DbRef.Number}";
	}

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message?.ToPlainText()?.Trim() ?? string.Empty;

	private Task<string> Think(string expression) => God($"think {expression}");

	private Task Run(Client who, string command) =>
		Parser.CommandParse(who.Handle, ConnectionService, MarkupText.Plain(command)).AsTask();

	private async Task<DBRef> Dig(string prefix) =>
		DBRef.Parse(await God($"@dig {TestIsolationHelpers.GenerateUniqueName(prefix)}"));

	/// <summary>A player made in <paramref name="room"/> and connected over telnet with GMCP agreed.</summary>
	private async Task<Client> ClientAsync(string prefix, DBRef room)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix);
		var options = WebAppFactoryArg.Services.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>();
		var player = await Mediator.Send(new CreatePlayerCommand(
			name, "TestPassword123", room, room, (int)options.CurrentValue.Limit.StartingQuota));
		var handle = await ConnectAsync(player);
		return new Client(player, handle, name);
	}

	private async Task<long> ConnectAsync(DBRef player)
	{
		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
		return await TestIsolationHelpers.ConnectTestHandleAsync(ConnectionService, player, "telnet",
			new ConcurrentDictionary<string, string>
			{
				["ConnectionStartTime"] = now,
				["LastConnectionSignal"] = now,
				["ConnectionType"] = "telnet",
				["GMCP"] = "1"
			});
	}

	/// <summary><paramref name="who"/>'s client says, on <paramref name="handle"/>, <paramref name="message"/>.</summary>
	private Task Says(Client who, long handle, string message) =>
		Events.TriggerEventAsync(SharpEvents.SocketGmcp, who.DbRef, handle.ToString(), "Client.Typing", message,
			who.Number).AsTask();

	/// <summary>The game's clock, in milliseconds since 1970 UTC.</summary>
	private async Task<long> ServerNowAsync() => long.Parse(await Think("secs(utc)")) * 1000;

	private static List<JsonObject> Entries(List<(string Package, JsonNode? Data)> sent, string package) =>
		sent.Where(f => f.Package == package)
			.SelectMany(f => f.Data as JsonArray ?? throw new InvalidOperationException($"{package} was not a list"))
			.Cast<JsonObject>()
			.ToList();

	private static List<(string Package, JsonNode? Data)> Typing(List<(string Package, JsonNode? Data)> sent) =>
		sent.Where(f => f.Package.StartsWith("Client.Typing", StringComparison.Ordinal)).ToList();

	[Test]
	public async Task TypingTellsTheRoom_WithWhenItStarted_AndStoppingSaysSo()
	{
		var room = await Dig("TyRoom");
		var typer = await ClientAsync("TyTyper", room);
		var watcher = await ClientAsync("TyWatcher", room);
		var since = await ServerNowAsync() - 5000;

		await using var watch = await OobWatch.OpenAsync(this);
		var started = await watch.SentWhile(() => Says(typer, typer.Handle, $$"""{"is":true,"since":{{since}}}"""),
			typer.Handle, watcher.Handle);

		var entry = Entries(started[watcher.Handle], Local).Single();
		await Assert.That(entry["name"]!.GetValue<string>()).IsEqualTo(typer.Name);
		await Assert.That(entry["id"]!.GetValue<string>()).StartsWith($"{typer.Number}:");
		await Assert.That(entry["session"]!.GetValue<string>()).Length().IsEqualTo(16);
		await Assert.That(entry["is"]!.GetValue<bool>()).IsTrue();
		await Assert.That(entry["since"]!.GetValue<long>()).IsEqualTo(since);
		await Assert.That(entry["ttl"]!.GetValue<int>()).IsEqualTo(30);
		await Assert.That(Typing(started[typer.Handle])).IsEmpty().Because("a typer is not told about themself");

		var stopped = await watch.SentWhile(() => Says(typer, typer.Handle, """{"is":false}"""), watcher.Handle);
		var stop = Entries(stopped[watcher.Handle], Local).Single();
		await Assert.That(stop["is"]!.GetValue<bool>()).IsFalse();
		await Assert.That(stop["session"]!.GetValue<string>()).IsEqualTo(entry["session"]!.GetValue<string>());
		await Assert.That(stop.ContainsKey("since")).IsFalse();
		await Assert.That(stop.ContainsKey("ttl")).IsFalse();
	}

	[Test]
	public async Task ASinceFromTheFutureOrLongAgo_IsTheMomentItArrived()
	{
		var room = await Dig("TsRoom");
		var typer = await ClientAsync("TsTyper", room);
		var watcher = await ClientAsync("TsWatcher", room);
		var before = await ServerNowAsync();

		await using var watch = await OobWatch.OpenAsync(this);
		foreach (var since in new[] { (before + 3_600_000).ToString(), "1", "\"soon\"" })
		{
			var sent = await watch.SentWhile(() => Says(typer, typer.Handle, $$"""{"is":true,"since":{{since}}}"""),
				watcher.Handle);
			var at = Entries(sent[watcher.Handle], Local).Single()["since"]!.GetValue<long>();
			await Assert.That(at).IsGreaterThanOrEqualTo(before).Because($"since {since} is not believed");
			await Assert.That(at).IsLessThanOrEqualTo(await ServerNowAsync() + 1000);
		}
	}

	[Test]
	public async Task EachConnectionIsItsOwnSession()
	{
		var room = await Dig("TcRoom");
		var typer = await ClientAsync("TcTyper", room);
		var watcher = await ClientAsync("TcWatcher", room);
		var second = await ConnectAsync(typer.DbRef);

		await using var watch = await OobWatch.OpenAsync(this);
		var first = await watch.SentWhile(() => Says(typer, typer.Handle, """{"is":true}"""), watcher.Handle);
		var again = await watch.SentWhile(() => Says(typer, typer.Handle, """{"is":true}"""), watcher.Handle);
		var other = await watch.SentWhile(() => Says(typer, second, """{"is":true}"""), watcher.Handle);

		var session = Entries(first[watcher.Handle], Local).Single()["session"]!.GetValue<string>();
		await Assert.That(Entries(again[watcher.Handle], Local).Single()["session"]!.GetValue<string>()).IsEqualTo(session);
		await Assert.That(Entries(other[watcher.Handle], Local).Single()["session"]!.GetValue<string>()).IsNotEqualTo(session);
		await Assert.That(session).DoesNotContain(typer.Handle.ToString());
	}

	[Test]
	public async Task ADarkTyperIsNotShownToAMortal()
	{
		var room = await Dig("TdRoom");
		var sneak = await ClientAsync("TdSneak", room);
		var mortal = await ClientAsync("TdMortal", room);
		await God($"@set {sneak.Number}=DARK");

		await using var watch = await OobWatch.OpenAsync(this);
		var sent = await watch.SentWhile(() => Says(sneak, sneak.Handle, """{"is":true}"""), mortal.Handle);

		await Assert.That(Typing(sent[mortal.Handle])).IsEmpty();
	}

	[Test]
	public async Task WalkingOutOrDisconnecting_StopsTheTyper()
	{
		var from = await Dig("TmFrom");
		var to = await Dig("TmTo");
		await God($"@open Onward;o={to},Back;b,{from}");
		var typer = await ClientAsync("TmTyper", from);
		var left = await ClientAsync("TmLeft", from);
		var met = await ClientAsync("TmMet", to);

		await using var watch = await OobWatch.OpenAsync(this);
		var started = await watch.SentWhile(() => Says(typer, typer.Handle, """{"is":true}"""), left.Handle);
		var session = Entries(started[left.Handle], Local).Single()["session"]!.GetValue<string>();

		var moved = await watch.SentWhile(() => Run(typer, "onward"), left.Handle, met.Handle);
		var stop = Entries(moved[left.Handle], Local).Single();
		await Assert.That(stop["session"]!.GetValue<string>()).IsEqualTo(session);
		await Assert.That(stop["is"]!.GetValue<bool>()).IsFalse();
		await Assert.That(Typing(moved[met.Handle])).IsEmpty().Because("the new room is told only when the client speaks");

		var closed = await watch.SentWhile(
			() => Events.TriggerEventAsync(SharpEvents.PlayerDisconnect, typer.DbRef, typer.Number, "0", "0", "quit",
				"127.0.0.1", typer.Handle.ToString(), "1", "0", "0/0/0").AsTask(),
			met.Handle);
		var gone = Entries(closed[met.Handle], Local).Single();
		await Assert.That(gone["session"]!.GetValue<string>()).IsEqualTo(session);
		await Assert.That(gone["is"]!.GetValue<bool>()).IsFalse();
	}

	[Test]
	public async Task ASceneHearsItsFocusedMembers_WhereverTheyStand()
	{
		await God("@set #1=WIZARD");
		var room = await Dig("TxRoom");
		var away = await Dig("TxAway");
		var writer = await ClientAsync("TxWriter", room);
		var member = await ClientAsync("TxMember", room);
		var bystander = await ClientAsync("TxBystander", room);
		foreach (var player in new[] { writer, member }) await God($"@role/assign {player.Number}=approved");

		await Run(writer, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("TxScene")}");
		await WebAppFactoryArg.QueueBarrierAsync();
		var scene = await Think($"scenefocus({writer.Number})");
		await Assert.That(scene).DoesNotStartWith("#-1").Because("+scene/create focuses its creator on the new scene");
		await Run(member, $"+scene/join {scene}");
		await WebAppFactoryArg.QueueBarrierAsync();
		await God($"@tel {member.Number}={away}");

		await using var watch = await OobWatch.OpenAsync(this);
		var sent = await watch.SentWhile(() => Says(writer, writer.Handle, """{"is":true}"""),
			member.Handle, bystander.Handle);

		var entry = Entries(sent[member.Handle], Scene).Single();
		await Assert.That(entry["scene"]!.GetValue<string>()).IsEqualTo(scene);
		await Assert.That(entry["is"]!.GetValue<bool>()).IsTrue();
		await Assert.That(Entries(sent[member.Handle], Local)).IsEmpty().Because("the member stands elsewhere");
		await Assert.That(Entries(sent[bystander.Handle], Local)).Count().IsEqualTo(1);
		await Assert.That(Entries(sent[bystander.Handle], Scene)).IsEmpty().Because("the bystander is not in the scene");
	}

	/// <summary>Puts <paramref name="who"/> on an account of their own and sets a typing preference there.</summary>
	private async Task PreferAsync(Client who, string key, string value)
	{
		var accounts = WebAppFactoryArg.Services.GetRequiredService<IAccountService>();
		var identity = (await Mediator.Send(new GetObjectNodeQuery(who.DbRef))).Expect<SharpPlayer>().Object.DBRef;
		var account = (await accounts.CreateAccountAsync("typing_" + Guid.NewGuid().ToString("N"), null, "TestPassword123!"))
			.Expect<SharpAccount>();
		await accounts.LinkCharacterAsync(account.Id!, identity);
		var holder = await Think($"account({who.Number})");
		await Assert.That(holder).StartsWith("#acct:");
		await God($"&PREF`TYPING`INDICATOR`{key} {holder}={value}");
	}

	[Test]
	public async Task ThePreferences_KeepTypingPrivate_AndHideOthers()
	{
		var room = await Dig("TpRoom");
		var shy = await ClientAsync("TpShy", room);
		var busy = await ClientAsync("TpBusy", room);
		var watcher = await ClientAsync("TpWatcher", room);
		await PreferAsync(shy, "SHARE", "0");
		await PreferAsync(busy, "SHOW", "0");

		await using var watch = await OobWatch.OpenAsync(this);
		var hidden = await watch.SentWhile(() => Says(shy, shy.Handle, """{"is":true}"""), watcher.Handle, busy.Handle);
		await Assert.That(Typing(hidden[watcher.Handle])).IsEmpty().Because("a typer who shares nothing is not shown");
		var stopped = await watch.SentWhile(() => Says(shy, shy.Handle, """{"is":false}"""), watcher.Handle);
		await Assert.That(Entries(stopped[watcher.Handle], Local).Single()["is"]!.GetValue<bool>()).IsFalse()
			.Because("a stop is always passed on, in case they were shown before turning sharing off");

		var shown = await watch.SentWhile(() => Says(watcher, watcher.Handle, """{"is":true}"""), busy.Handle, shy.Handle);
		await Assert.That(Typing(shown[busy.Handle])).IsEmpty().Because("a player who turned showing off is told nothing");
		await Assert.That(Entries(shown[shy.Handle], Local)).Count().IsEqualTo(1);
	}

	/// <summary>
	/// Watches the NATS subject out-of-band output is published on. <see cref="SentWhile"/> runs an action, waits
	/// for the events it queued, and then has God send each watched connection a probe; one publisher's messages
	/// arrive in order, so a connection's probe arriving means everything sent to it before has too.
	/// </summary>
	private sealed class OobWatch : IAsyncDisposable
	{
		private readonly NatsConnection _nats;
		private readonly INatsSub<GMCPOutputMessage> _sub;
		private readonly TypingIntegrationTests _test;

		private OobWatch(NatsConnection nats, INatsSub<GMCPOutputMessage> sub, TypingIntegrationTests test)
		{
			_nats = nats;
			_sub = sub;
			_test = test;
		}

		public static async Task<OobWatch> OpenAsync(TypingIntegrationTests test)
		{
			var factory = test.WebAppFactoryArg;
			await factory.QueueBarrierAsync();
			var nats = new NatsConnection(new NatsOpts
			{
				Url = $"nats://localhost:{factory.NatsTestServer.Instance.GetMappedPublicPort(4222)}"
			});
			var subject = NatsSubjects.For(typeof(GMCPOutputMessage),
				factory.Services.GetRequiredService<NatsOptions>().SubjectPrefix);
			var sub = await nats.SubscribeCoreAsync(subject,
				serializer: CompressingNatsSerializer<GMCPOutputMessage>.Default);
			await nats.PingAsync();
			return new OobWatch(nats, sub, test);
		}

		public async Task<Dictionary<long, List<(string Package, JsonNode? Data)>>> SentWhile(Func<Task> action,
			params long[] handles)
		{
			await Collect(handles);
			await action();
			return await Collect(handles);
		}

		private async Task<Dictionary<long, List<(string Package, JsonNode? Data)>>> Collect(long[] handles)
		{
			await _test.WebAppFactoryArg.QueueBarrierAsync();

			var probe = $"Probe.P{Guid.NewGuid():N}";
			foreach (var handle in handles) await _test.God($"think null(oob({handle},{probe}))");

			var watched = handles.ToHashSet();
			var sent = handles.ToDictionary(h => h, _ => new List<(string, JsonNode?)>());
			var probed = new HashSet<long>();
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
			await foreach (var message in _sub.Msgs.ReadAllAsync(timeout.Token))
			{
				if (message.Data is not { } output || !watched.Contains(output.Handle)) continue;
				if (output.Module == probe)
				{
					probed.Add(output.Handle);
					if (probed.Count == watched.Count) break;
					continue;
				}

				sent[output.Handle].Add((output.Module,
					string.IsNullOrEmpty(output.Message) ? null : JsonNode.Parse(output.Message)));
			}

			return sent;
		}

		public async ValueTask DisposeAsync()
		{
			await _sub.DisposeAsync();
			await _nats.DisposeAsync();
		}
	}
}
