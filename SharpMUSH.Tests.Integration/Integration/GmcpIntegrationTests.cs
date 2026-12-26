using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Mudlet;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The gmcp package (Room, Comm, Char.Items and Char) and its gmcp-mudlet add-on, installed from the catalogue and driven the way a game drives them: a player walks through an
/// exit, speaks on a channel, picks something up, has a stat changed, or their client says something over
/// GMCP. What each telnet connection was sent is read off the NATS subject the connection server consumes
/// GMCP from, up to a probe God sends each watched connection afterwards, so "sent nothing" is an
/// observation, not a timeout.
///
/// <para>Each test installs what it needs and removes it again. Not in parallel: the packages attach to the
/// one event handler every test shares.</para>
/// </summary>
[NotInParallel]
public class GmcpIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private IEventService Events => WebAppFactoryArg.Services.GetRequiredService<IEventService>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();

	/// <summary>A player on a telnet connection that agreed to GMCP.</summary>
	private sealed record Client(DBRef DbRef, long Handle, string Name)
	{
		public string Number => $"#{DbRef.Number}";
	}

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message?.ToPlainText()?.Trim() ?? string.Empty;

	private Task<string> Think(string expression) => God($"think {expression}");

	private Task Run(Client who, string command) =>
		Parser.CommandParse(who.Handle, ConnectionService, MarkupText.Plain(command)).AsTask();

	/// <summary>What <paramref name="who"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(Client who, string command)
	{
		var before = Notifications.CountFor(who.DbRef);
		await Run(who, command);
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(who.DbRef).Skip(before));
	}

	private async Task<DBRef> Dig(string prefix) =>
		DBRef.Parse(await God($"@dig {TestIsolationHelpers.GenerateUniqueName(prefix)}"));

	/// <summary>
	/// A player made in <paramref name="room"/> and connected over telnet with GMCP agreed.
	/// <paramref name="supports"/> is the Core.Supports list its client sent, or null for one that sent none.
	/// </summary>
	private async Task<Client> ClientAsync(string prefix, DBRef room, string? supports = null, bool screenReader = false)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix);
		var options = WebAppFactoryArg.Services.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>();
		var player = await Mediator.Send(new CreatePlayerCommand(
			name, "TestPassword123", room, room, (int)options.CurrentValue.Limit.StartingQuota));
		var handle = await TestIsolationHelpers.ConnectTestHandleAsync(ConnectionService, player, "telnet",
			Metadata(supports, screenReader));
		return new Client(player, handle, name);
	}

	/// <summary>Another telnet connection, with GMCP agreed, for a player who already has one.</summary>
	private async Task<long> ConnectAgainAsync(Client who, string? supports = null) =>
		await TestIsolationHelpers.ConnectTestHandleAsync(ConnectionService, who.DbRef, "telnet", Metadata(supports, false));

	private static ConcurrentDictionary<string, string> Metadata(string? supports, bool screenReader)
	{
		// The times a real connection registers with; without them the player's idle time is unreadable and
		// +who, which every connected test player shows up in, prints an error for it.
		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
		var metadata = new ConcurrentDictionary<string, string>
		{
			["ConnectionStartTime"] = now,
			["LastConnectionSignal"] = now,
			["ConnectionType"] = "telnet",
			["GMCP"] = "1"
		};
		if (supports is not null) metadata[GmcpSupports.MetadataKey] = supports;
		if (screenReader) metadata[TerminalCapabilityReader.ScreenReaderKey] = "1";
		return metadata;
	}

	private async Task ApplyAsync(string package)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			Installer,
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Server.Services.PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Services.Interfaces.IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		// AINSTALL is queued after the apply.
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task UninstallAsync(params string[] packages)
	{
		foreach (var package in packages) await WebAppFactoryArg.Services.UninstallWithBridgesAsync(package);
	}

	/// <summary>
	/// Uninstalls gmcp and what its install left behind: it watches the default vitals with @attribute/watch, and
	/// uninstalling runs no softcode, so those watches would otherwise wait for the next change to clean up.
	/// </summary>
	private async Task UninstallGmcpAsync()
	{
		await UninstallAsync("gmcp");
		foreach (var attribute in new[] { "HP", "MAXHP", "MP", "MAXMP" })
		{
			await God($"@wipe #9/WATCH`{attribute}`GMCP");
			await God($"@attribute/watch {attribute}=");
			await God($"@attribute/delete {attribute}");
		}
	}

	private async Task<string> PackageObject(string package, string reference) =>
		(await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync(package))
		.First(o => o.Ref == reference).Objid;

	/// <summary>
	/// Watches the NATS subject GMCP output is published on. <see cref="SentWhile"/> runs an action, waits
	/// for the events it queued, and then has God send each watched connection a probe; one publisher's
	/// messages arrive in order, so a connection's probe arriving means everything sent to it before has too.
	/// </summary>
	private sealed class GmcpWatch : IAsyncDisposable
	{
		private readonly NatsConnection _nats;
		private readonly INatsSub<GMCPOutputMessage> _sub;
		private readonly GmcpIntegrationTests _test;

		private GmcpWatch(NatsConnection nats, INatsSub<GMCPOutputMessage> sub, GmcpIntegrationTests test)
		{
			_nats = nats;
			_sub = sub;
			_test = test;
		}

		public static async Task<GmcpWatch> OpenAsync(GmcpIntegrationTests test)
		{
			var factory = test.WebAppFactoryArg;
			// What the setup queued is sent before the watch starts.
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
			return new GmcpWatch(nats, sub, test);
		}

		/// <summary>The GMCP frames (module, body) each watched connection was sent while <paramref name="action"/> ran.</summary>
		public async Task<Dictionary<long, List<(string Module, JsonNode? Data)>>> SentWhile(Func<Task> action,
			params long[] handles)
		{
			// Whatever the test did since the last window (setting the attributes it then changes, say) is sent
			// and read off before the action, so it is not counted as the action's.
			await Collect(handles);
			await action();
			return await Collect(handles);
		}

		private async Task<Dictionary<long, List<(string Module, JsonNode? Data)>>> Collect(long[] handles)
		{
			await _test.WebAppFactoryArg.QueueBarrierAsync();

			var probe = $"Probe.P{Guid.NewGuid():N}";
			foreach (var handle in handles)
			{
				await _test.God($"think null(oob({handle},{probe}))");
			}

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

	/// <summary>
	/// The gmcp packages' frames among those sent: GMCP modules are capitalised (Room.Info). room-contents and
	/// comm-feed, installed at boot for the portal, send their own lower-case packages (room.contents,
	/// comm.message) to every GMCP connection too.
	/// </summary>
	private static List<(string Module, JsonNode? Data)> Kit(List<(string Module, JsonNode? Data)> sent) =>
		sent.Where(f => f.Module.Length > 0 && char.IsUpper(f.Module[0])).ToList();

	private static List<JsonNode?> Frames(List<(string Module, JsonNode? Data)> sent, string module) =>
		sent.Where(f => f.Module == module).Select(f => f.Data).ToList();

	private static JsonObject Single(List<(string Module, JsonNode? Data)> sent, string module) =>
		Frames(sent, module) is [JsonObject only]
			? only
			: throw new InvalidOperationException($"{module} was not sent once, as an object, among: {string.Join(' ', sent.Select(f => f.Module))}");

	private static string[] Names(JsonNode? players) =>
		players is JsonArray array ? array.Select(p => p!["name"]!.GetValue<string>()).ToArray() : [];

	#region Room

	[Test]
	public async Task GmcpRoom_AMoveSendsTheRoomAndTellsBothRooms()
	{
		try
		{
			await ApplyAsync("gmcp");
			var from = await Dig("GrFrom");
			var to = await Dig("GrTo");
			await God($"@open North;n={to},South;s,{from}");
			await God($"&AREA {to}=Harbour");
			await God($"&ENVIRONMENT {to}=docks");
			await God($"&MAP`COORDS`X {to}=3");
			await God($"&MAP`COORDS`Y {to}=-4");

			var mover = await ClientAsync("GrMover", from, "Room 1 Char 1");
			var left = await ClientAsync("GrLeft", from);
			var waiting = await ClientAsync("GrWaiting", to, "Room 1");
			var unlisted = await ClientAsync("GrUnlisted", to, "Char 1");
			await God($"&FULLNAME {waiting.Number}=Waiting In The Rain");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(() => Run(mover, "north"),
				mover.Handle, left.Handle, waiting.Handle, unlisted.Handle);

			var info = Single(sent[mover.Handle], "Room.Info");
			await Assert.That(info["num"]!.GetValue<int>()).IsEqualTo(to.Number);
			await Assert.That(info["name"]!.GetValue<string>()).StartsWith("GrTo");
			await Assert.That(info["area"]!.GetValue<string>()).IsEqualTo("Harbour");
			await Assert.That(info["environment"]!.GetValue<string>()).IsEqualTo("docks");
			await Assert.That(info["coords"]!.GetValue<string>()).IsEqualTo("3,-4,0")
				.Because("a missing coordinate is 0, and a room with any is sent all three");
			await Assert.That(info["exits"]!["South"]!.GetValue<int>()).IsEqualTo(from.Number)
				.Because("exits is exitmap(): each exit's name up to its first ; to the room it leads to");

			var players = Frames(sent[mover.Handle], "Room.Players").Single() as JsonArray;
			await Assert.That(Names(players)).Contains(mover.Name).And.Contains(waiting.Name).And.Contains(unlisted.Name)
				.And.DoesNotContain(left.Name);
			var waitingRow = players!.First(p => p!["name"]!.GetValue<string>() == waiting.Name)!;
			await Assert.That(waitingRow["fullname"]!.GetValue<string>()).IsEqualTo("Waiting In The Rain");

			var added = Single(sent[waiting.Handle], "Room.AddPlayer");
			await Assert.That(added["name"]!.GetValue<string>()).IsEqualTo(mover.Name);
			await Assert.That(added["fullname"]!.GetValue<string>()).IsEqualTo(mover.Name)
				.Because("a player without FULLNAME is shown in full by name");
			await Assert.That(Frames(sent[left.Handle], "Room.RemovePlayer").Single()!.GetValue<string>()).IsEqualTo(mover.Name)
				.Because("a client that listed nothing in Core.Supports is sent everything");

			await Assert.That(Kit(sent[unlisted.Handle])).IsEmpty()
				.Because("a client that listed modules without Room is sent no Room package");
			await Assert.That(Frames(sent[mover.Handle], "Room.AddPlayer")).IsEmpty()
				.Because("the mover is not told they arrived");
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	[Test]
	public async Task GmcpRoom_ADarkPlayerIsNotAnnounced_AndExitsFollowExitmap()
	{
		try
		{
			await ApplyAsync("gmcp");
			var from = await Dig("GdFrom");
			var to = await Dig("GdTo");
			await God($"@open East;e={to},West;w,{from}");
			var sneak = await ClientAsync("GdSneak", from);
			var mortal = await ClientAsync("GdMortal", to);
			await God($"@set {sneak.Number}=DARK");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(() => God($"@tel {sneak.Number}={to}"), sneak.Handle, mortal.Handle);

			await Assert.That(Frames(sent[mortal.Handle], "Room.AddPlayer")).IsEmpty()
				.Because("a DARK player arriving is not shown to a mortal");
			var info = Single(sent[sneak.Handle], "Room.Info");
			await Assert.That(info["exits"]!.AsObject().Select(e => e.Key)).Contains("West");
			await Assert.That(Names(Frames(sent[sneak.Handle], "Room.Players").Single())).Contains(sneak.Name)
				.Because("a player always sees themself");
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	[Test]
	public async Task GmcpRoom_ConnectingSendsTheRoomOnTheNewConnectionOnly()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GcRoom");
			var player = await ClientAsync("GcPlayer", room);
			var other = await ClientAsync("GcOther", room);
			var second = await ConnectAgainAsync(player);

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, player.DbRef, player.Number, "2", second.ToString()).AsTask(),
				player.Handle, second, other.Handle);

			await Assert.That(Single(sent[second], "Room.Info")["num"]!.GetValue<int>()).IsEqualTo(room.Number);
			await Assert.That(Frames(sent[second], "Room.Players")).Count().IsEqualTo(1);
			await Assert.That(Kit(sent[player.Handle])).IsEmpty().Because("the connection already open has the room");
			await Assert.That(Kit(sent[other.Handle])).IsEmpty().Because("a second connection is not an arrival");

			var disconnect = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerDisconnect, player.DbRef, player.Number, "0", "0", "quit",
					"127.0.0.1", second.ToString(), "1", "0", "0/0/0").AsTask(),
				other.Handle);
			await Assert.That(Frames(disconnect[other.Handle], "Room.RemovePlayer").Single()!.GetValue<string>())
				.IsEqualTo(player.Name);
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	#endregion

	#region Comm

	private async Task<string> ChannelAsync(string prefix, params Client[] members)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix).Replace("_", string.Empty);
		await God($"@channel/add {name}=player open");
		foreach (var member in members) await God($"@channel/on {name}={member.Number}");
		return name;
	}

	[Test]
	public async Task GmcpComm_AChannelLineReachesItsMembersAsTheyReadIt()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GmRoom");
			var speaker = await ClientAsync("GmSpeaker", room, "Comm.Channel 1");
			var reader = await ClientAsync("GmReader", room, screenReader: true);
			var outsider = await ClientAsync("GmOutsider", room);
			var mudlet = await ClientAsync("GmMudlet", room, "Char 1 Room 1");
			var channel = await ChannelAsync("GmChan", speaker, reader, mudlet);
			var marker = TestIsolationHelpers.GenerateUniqueName("line");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(() => Run(speaker, $"@chat {channel}=[ansi(r,{marker})], friends"),
				speaker.Handle, reader.Handle, outsider.Handle, mudlet.Handle);

			var heard = Single(sent[speaker.Handle], "Comm.Channel.Text");
			await Assert.That(heard["channel"]!.GetValue<string>()).IsEqualTo(channel);
			await Assert.That(heard["talker"]!.GetValue<string>()).IsEqualTo(speaker.Name);
			var text = heard["text"]!.GetValue<string>();
			await Assert.That(text).Contains("\u001b[").Because("Mudlet's chat window draws the line's ANSI colour");
			await Assert.That(text).Contains($"<{channel}> {speaker.Name} says, \"").And.Contains($"{marker}");

			var plain = Single(sent[reader.Handle], "Comm.Channel.Text")["text"]!.GetValue<string>();
			await Assert.That(plain).IsEqualTo($"<{channel}> {speaker.Name} says, \"{marker}, friends\"")
				.Because("a screen reader's copy is the line without colour");

			await Assert.That(Kit(sent[outsider.Handle])).IsEmpty().Because("someone not on the channel did not see the line");
			await Assert.That(Kit(sent[mudlet.Handle])).IsEmpty().Because("a client that listed modules without Comm is sent none");
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	[Test]
	public async Task GmcpComm_APageReachesBothEnds_AndJoiningSendsTheList()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GpRoom");
			var pager = await ClientAsync("GpPager", room);
			var paged = await ClientAsync("GpPaged", room);
			var channel = await ChannelAsync("GpChan");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(() => Run(pager, $"page {paged.Name}=Hello there, you."), pager.Handle, paged.Handle);

			var received = Single(sent[paged.Handle], "Comm.Channel.Text");
			await Assert.That(received["channel"]!.GetValue<string>()).IsEqualTo("page");
			await Assert.That(received["talker"]!.GetValue<string>()).IsEqualTo(pager.Name);
			await Assert.That(received["text"]!.GetValue<string>()).IsEqualTo($"{pager.Name} pages: Hello there, you.");
			await Assert.That(Single(sent[pager.Handle], "Comm.Channel.Text")["text"]!.GetValue<string>())
				.IsEqualTo($"You paged {paged.Name} with 'Hello there, you.'");

			var joined = await watch.SentWhile(() => Run(pager, $"@channel/on {channel}"), pager.Handle);
			var list = Frames(joined[pager.Handle], "Comm.Channel.List").Last() as JsonArray;
			var row = list!.Single(c => c!["name"]!.GetValue<string>() == channel)!;
			await Assert.That(row["command"]!.GetValue<string>()).IsEqualTo($"+{channel.ToLowerInvariant()}");

			await God("+config gmcp/pages=off");
			var quiet = await watch.SentWhile(() => Run(pager, $"page {paged.Name}=Again."), paged.Handle);
			await Assert.That(Kit(quiet[paged.Handle])).IsEmpty().Because("the pages setting is off");
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	#endregion

	#region Char.Items

	[Test]
	public async Task GmcpItems_ThingsComingAndGoingAreAddedAndRemoved()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GiRoom");
			var holder = await ClientAsync("GiHolder", room, "Char.Items 1");
			var looker = await ClientAsync("GiLooker", room);
			var lantern = DBRef.Parse(await Think($"create({TestIsolationHelpers.GenerateUniqueName("GiLantern")})"));
			var id = lantern.Number.ToString();

			await using var watch = await GmcpWatch.OpenAsync(this);
			var dropped = await watch.SentWhile(() => God($"@tel #{lantern.Number}={room}"), holder.Handle, looker.Handle);
			foreach (var handle in new[] { holder.Handle, looker.Handle })
			{
				var add = Single(dropped[handle], "Char.Items.Add");
				await Assert.That(add["location"]!.GetValue<string>()).IsEqualTo("room");
				await Assert.That(add["item"]!["id"]!.GetValue<string>()).IsEqualTo(id);
			}

			var taken = await watch.SentWhile(() => God($"@tel #{lantern.Number}={holder.Number}"), holder.Handle, looker.Handle);
			await Assert.That(Single(taken[looker.Handle], "Char.Items.Remove")["location"]!.GetValue<string>()).IsEqualTo("room");
			await Assert.That(Frames(taken[holder.Handle], "Char.Items.Add").Cast<JsonObject>()
				.Single(f => f["location"]!.GetValue<string>() == "inv")["item"]!["id"]!.GetValue<string>()).IsEqualTo(id);

			// The client asks for its inventory; the answer goes to the connection that asked.
			var asked = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, holder.DbRef, holder.Handle.ToString(), "Char.Items.Inv",
					string.Empty, holder.Number).AsTask(),
				holder.Handle);
			var inventory = Single(asked[holder.Handle], "Char.Items.List");
			await Assert.That(inventory["location"]!.GetValue<string>()).IsEqualTo("inv");
			await Assert.That(inventory["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>())).Contains(id);
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	#endregion

	#region Char

	[Test]
	public async Task GmcpChar_AWatchedStatSendsVitals_AndStatusFollowsItsSetting()
	{
		// MP is already in the table with a flag of its own, and MAXMP is watched by someone else.
		await God("@attribute/access MP=no_command");
		await God("@attribute/access MAXMP=none");
		await God("@attribute/watch MAXMP=WATCH`MAXMP`STAFF");
		try
		{
			await ApplyAsync("gmcp");
			var gmcpChar = await PackageObject("gmcp", "gmcp");
			await Assert.That(await Think("attrwatch(HP)")).IsEqualTo("WATCH`HP WATCH`HP`*")
				.Because("AINSTALL adds HP to the table and watches it with the default pattern");
			await Assert.That(await Think("hasattr(#9,WATCH`HP`GMCP)")).IsEqualTo("1");
			await Assert.That((await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetAttributeEntryQuery("MP")))!.DefaultFlags
				.Select(flag => flag.ToLowerInvariant())).Contains("no_command").Because("an entry the game already has keeps its flags");
			await Assert.That(await Think("attrwatch(MAXMP)")).IsEqualTo("WATCH`MAXMP`STAFF")
				.Because("a watch with another pattern belongs to someone else");
			await Assert.That(await Think("hasattr(#9,WATCH`MAXMP`GMCP)")).IsEqualTo("0");
			await Assert.That(await Think($"get({gmcpChar}/DATA`FOREIGN)")).IsEqualTo("MAXMP");

			var room = await Dig("GvRoom");
			var player = await ClientAsync("GvPlayer", room, "Char 1");
			await God($"&MAXHP {player.Number}=40");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var sent = await watch.SentWhile(() => God($"&HP {player.Number}=25"), player.Handle);
			var vitals = Single(sent[player.Handle], "Char.Vitals");
			await Assert.That(vitals["hp"]!.GetValue<int>()).IsEqualTo(25);
			await Assert.That(vitals["maxhp"]!.GetValue<int>()).IsEqualTo(40);
			await Assert.That(vitals.ContainsKey("mp")).IsFalse().Because("an attribute the player lacks is left out");

			await God("+config gmcp/status=LEVEL CLASS");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"get({gmcpChar}/DATA`CONFIG`STATUS)")).IsEqualTo("LEVEL CLASS");
			await Assert.That(await Think("attrwatch(LEVEL)")).IsEqualTo("WATCH`LEVEL WATCH`LEVEL`*");
			await God($"&CLASS {player.Number}=Wanderer");
			var status = await watch.SentWhile(() => God($"&LEVEL {player.Number}=3"), player.Handle);
			var body = Single(status[player.Handle], "Char.Status");
			await Assert.That(body["name"]!.GetValue<string>()).IsEqualTo(player.Name);
			await Assert.That(body["level"]!.GetValue<int>()).IsEqualTo(3);
			await Assert.That(body["class"]!.GetValue<string>()).IsEqualTo("Wanderer");
			await Assert.That(Frames(status[player.Handle], "Char.Vitals")).IsEmpty();

			// Only Char is on, so connecting sends no Char.Items, which a client listing Char also takes.
			await God("+config gmcp/modules=Char");
			var connected = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, player.DbRef, player.Number, "1", player.Handle.ToString()).AsTask(),
				player.Handle);
			await Assert.That(Kit(connected[player.Handle]).Select(f => f.Module))
				.IsEquivalentTo(new[] { "Char.Name", "Char.Vitals", "Char.Status" });
			await Assert.That(Single(connected[player.Handle], "Char.Name")["fullname"]!.GetValue<string>()).IsEqualTo(player.Name);

			// Dropping LEVEL and CLASS from status: CLASS has a handler of someone else's, so it stays watched.
			await God("&WATCH`CLASS`MINE #9=think");
			await God("+config gmcp/status=");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think("[hasattr(#9,WATCH`LEVEL`GMCP)] [hasattr(#9,WATCH`CLASS`GMCP)]")).IsEqualTo("0 0");
			await Assert.That(await Think("attrwatch(LEVEL)")).IsEqualTo(string.Empty)
				.Because("nothing else answers LEVEL's watch");
			await Assert.That(await Think("attrwatch(CLASS)")).IsEqualTo("WATCH`CLASS WATCH`CLASS`*")
				.Because("WATCH`CLASS`MINE still answers it");
			await Assert.That(await Think($"get({gmcpChar}/DATA`WATCHING)")).IsEqualTo("HP MAXHP MP");

			// Uninstalling runs no softcode; the next change to HP finds the package gone and cleans up.
			await UninstallAsync("gmcp");
			await God($"&HP {player.Number}=20");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think("hasattr(#9,WATCH`HP`GMCP)")).IsEqualTo("0");
			await Assert.That(await Think("attrwatch(HP)")).IsEqualTo(string.Empty);
		}
		finally
		{
			await UninstallAsync("gmcp");
			await God("&WATCH`CLASS`MINE #9");
			foreach (var attribute in new[] { "HP", "MAXHP", "MP", "MAXMP", "LEVEL", "CLASS" })
			{
				await God($"@wipe #9/WATCH`{attribute}`GMCP");
				await God($"@attribute/delete {attribute}");
			}
		}
	}

	/// <summary>
	/// A stat isnum() accepts but JSON does not write that way (<c>007</c>, <c>+40</c>, <c>.5</c>) still makes a
	/// valid Char.Vitals, as the number it is. Written raw, it made the whole object unreadable.
	/// </summary>
	[Test]
	public async Task GmcpChar_AStatWrittenOddlyIsStillANumber()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GvOddRoom");
			var player = await ClientAsync("GvOdd", room, "Char 1");
			await God($"&HP {player.Number}=007");
			await God($"&MAXHP {player.Number}=+40");
			await God($"&MP {player.Number}=.5");

			var vitals = await Think($"u(#9/FUN`GMCP`CHAR`VITALS,{player.Number})");
			var parsed = JsonNode.Parse(vitals)!.AsObject();
			await Assert.That(parsed["hp"]!.GetValue<decimal>()).IsEqualTo(7m).Because(vitals);
			await Assert.That(parsed["maxhp"]!.GetValue<decimal>()).IsEqualTo(40m).Because(vitals);
			await Assert.That(parsed["mp"]!.GetValue<decimal>()).IsEqualTo(0.5m).Because(vitals);
		}
		finally
		{
			await UninstallAsync("gmcp");
			foreach (var attribute in new[] { "HP", "MAXHP", "MP", "MAXMP" })
			{
				await God($"@wipe #9/WATCH`{attribute}`GMCP");
				await God($"@attribute/delete {attribute}");
			}
		}
	}

	#endregion

	#region gmcp-mudlet

	[Test]
	public async Task MudletClient_OffersTheMapOnHello_AndTheInterfaceToWhoeverWantsIt()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudlet");
			await God("+config gmcp-mudlet/gui-url=https://example.org/game.mpackage");
			await God("+config gmcp-mudlet/gui-version=2.1");
			await God("+config gmcp-mudlet/map-url=https://example.org/map.xml");
			await God("+config gmcp-mudlet/discord-invite=https://discord.gg/abcdef");
			var room = await Dig("MuRoom");
			var player = await ClientAsync("MuPlayer", room);
			var lobby = await TestIsolationHelpers.RegisterTestHandleAsync(ConnectionService, "telnet", Metadata(null, false));

			await using var watch = await GmcpWatch.OpenAsync(this);
			var hello = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, null, lobby.ToString(), "Core.Hello",
					"""{"client":"Mudlet","version":"4.19"}""", string.Empty).AsTask(),
				lobby);
			await Assert.That(Kit(hello[lobby]).Select(f => f.Module)).IsEquivalentTo(new[] { "Client.Map" })
				.Because("before login nobody's +gui choice is known, so the interface waits for the login");
			await Assert.That(Single(hello[lobby], "Client.Map")["url"]!.GetValue<string>()).IsEqualTo("https://example.org/map.xml");

			var discord = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, null, lobby.ToString(), "External.Discord.Hello",
					"""{"user":"wren"}""", string.Empty).AsTask(),
				lobby);
			await Assert.That(Single(discord[lobby], "External.Discord.Info")["inviteurl"]!.GetValue<string>())
				.IsEqualTo("https://discord.gg/abcdef");
			await Assert.That(Single(discord[lobby], "External.Discord.Info").ContainsKey("applicationid")).IsFalse();
			await Assert.That(Single(discord[lobby], "External.Discord.Status").ContainsKey("details")).IsFalse()
				.Because("before login the status names only the game");

			var connected = await watch.SentWhile(ConnectEvent, player.Handle);
			var gui = Single(connected[player.Handle], "Client.GUI");
			await Assert.That(gui["version"]!.GetValue<string>()).IsEqualTo("2.1");
			await Assert.That(gui["url"]!.GetValue<string>()).IsEqualTo("https://example.org/game.mpackage");
			await Assert.That(Single(connected[player.Handle], "External.Discord.Status")["details"]!.GetValue<string>())
				.IsEqualTo($"Playing {player.Name}");

			await Assert.That(await As(player, "+gui off")).Contains("will not be offered");
			await Assert.That(await Think($"words(lattr({await PackageObject("gmcp-mudlet", "client")}/DATA`GUI-OFF`*))")).IsEqualTo("1");
			var declined = await watch.SentWhile(ConnectEvent, player.Handle);
			await Assert.That(Frames(declined[player.Handle], "Client.GUI")).IsEmpty().Because("the player turned +gui off");

			var on = await watch.SentWhile(async () =>
				await Assert.That(await As(player, "+gui on")).Contains("It was offered just now."), player.Handle);
			await Assert.That(Frames(on[player.Handle], "Client.GUI")).Count().IsEqualTo(1);

			var stock = await ClientAsync("MuStock", room,
				"Char 1 Char.Skills 1 Char.Items 1 Room 1 IRE.Rift 1 IRE.Composer 1 External.Discord 1 Client.Media 1");
			var stockConnected = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, stock.DbRef, stock.Number, "1", stock.Handle.ToString()).AsTask(),
				stock.Handle);
			await Assert.That(Frames(stockConnected[stock.Handle], "Client.GUI")).Count().IsEqualTo(1)
				.Because("a stock Mudlet never lists Client, so the interface is offered without the filter");

			Task ConnectEvent() =>
				Events.TriggerEventAsync(SharpEvents.PlayerConnect, player.DbRef, player.Number, "1", player.Handle.ToString()).AsTask();
		}
		finally
		{
			await UninstallAsync("gmcp-mudlet");
			await UninstallGmcpAsync();
		}
	}

	[Test]
	public async Task MudletClient_GuiSpeaksPlainlyToAScreenReader()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudlet");
			var room = await Dig("MsRoom");
			var reader = await ClientAsync("MsReader", room, screenReader: true);
			var sighted = await ClientAsync("MsSighted", room);

			await Assert.That(await As(reader, "+gui")).Contains("no interface package")
				.Because("the harness sets no mud_url, so the interface the server ships has no address");
			await God("+config gmcp-mudlet/gui-url=https://example.org/ui.mpackage");

			var spoken = await As(reader, "+gui");
			await Assert.That(spoken).Contains("The game's interface for Mudlet is its own, version 1.0, at https://example.org/ui.mpackage.")
				.And.Contains("It is offered to you when you connect.");
			var drawn = await As(sighted, "+gui");
			await Assert.That(drawn).Contains("Mudlet interface").And.Contains("when you connect")
				.And.Contains("Package: https://example.org/ui.mpackage")
				.And.DoesNotContain("The game's interface for Mudlet is version");
			await Assert.That(await As(sighted, "+gui maybe")).Contains("+gui on offers you");
		}
		finally
		{
			await UninstallAsync("gmcp-mudlet");
			await UninstallGmcpAsync();
		}
	}

	[Test]
	public async Task MudletClient_OffersTheShippedInterfaceWhenTheGameNamesNone()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudlet");
			var client = await PackageObject("gmcp-mudlet", "client");

			// The harness sets no mud_url; the address joins the game's with one slash, however it is written.
			await Assert.That(await Think($"u({client}/FUN`GUI`SHIPPED`AT,https://game.example/)"))
				.IsEqualTo($"https://game.example{MudletInterface.Path}");
			await Assert.That(await Think($"u({client}/FUN`GUI`SHIPPED`AT,https://game.example)"))
				.IsEqualTo($"https://game.example{MudletInterface.Path}");
			await Assert.That(await Think($"u({client}/FUN`GUI`SHIPPED`AT,game.example)")).IsEqualTo(string.Empty)
				.Because("Mudlet can only download from a web address");

			await Assert.That(await Think($"u({client}/FUN`GUI`VERSION)")).IsEqualTo(MudletInterface.Version)
				.Because("Mudlet installs the shipped interface again only when the version it is sent changes");
			await Assert.That(await Think($"u({client}/FUN`GUI`SHIPPED)")).IsEqualTo("1");

			await God("+config gmcp-mudlet/gui-url=https://example.org/own.mpackage");
			await Assert.That(await Think($"u({client}/FUN`GUI`URL)")).IsEqualTo("https://example.org/own.mpackage");
			await Assert.That(await Think($"u({client}/FUN`GUI`VERSION)")).IsEqualTo("1.0");
			await God("+config gmcp-mudlet/gui=off");
			await Assert.That(await Think($"u({client}/FUN`GUI`URL)")).IsEqualTo(string.Empty)
				.Because("gui off offers no interface, the game's own included");
		}
		finally
		{
			await UninstallAsync("gmcp-mudlet");
			await UninstallGmcpAsync();
		}
	}

	#endregion

	#region One package

	[Test]
	public async Task Gmcp_OnePackageCarriesEveryModule_AndTheModulesSettingTurnsOneOff()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudlet");

			var room = await Dig("GoRoom");
			var reader = await ClientAsync("GoReader", room);
			var overview = await As(reader, "+help gmcp");
			await Assert.That(overview).Contains("GMCP").And.Contains("gmcp room").And.Contains("gmcpsupports(me)");
			await Assert.That(await As(reader, "+help gmcp room")).Contains("Room.Info");
			await Assert.That(await As(reader, "+help gmcp comm")).Contains("Comm.Channel.Text");
			await Assert.That(await As(reader, "+help gmcp items")).Contains("Char.Items.List");
			await Assert.That(await As(reader, "+help gmcp char")).Contains("Char.Vitals");
			await Assert.That(await As(reader, "+help gui")).Contains("+gui off");
			await Assert.That(await As(reader, "+config")).Contains("GMCP").And.Contains("Mudlet client");

			var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
			var managed = (await registry.GetManagedAttributesAsync("gmcp")).Select(m => m.Attribute).ToList();
			await Assert.That(managed).Contains("OBJECT`MOVE`GMCP").And.Contains("PLAYER`CONNECT`GMCP")
				.And.Contains("CHANNEL`MESSAGE`GMCP").And.Contains("SOCKET`GMCP`GMCP");

			var from = await Dig("GoFrom");
			var to = await Dig("GoTo");
			await God($"@open North;n={to},South;s,{from}");
			var mover = await ClientAsync("GoMover", from);
			await using var watch = await GmcpWatch.OpenAsync(this);
			var both = await watch.SentWhile(() => Run(mover, "north"), mover.Handle);
			await Assert.That(Kit(both[mover.Handle]).Select(f => f.Module)).Contains("Room.Info").And.Contains("Char.Items.List");

			await God("+config gmcp/modules=Items Char");
			var itemsOnly = await watch.SentWhile(() => Run(mover, "south"), mover.Handle);
			await Assert.That(Kit(itemsOnly[mover.Handle]).Select(f => f.Module)).IsEquivalentTo(new[] { "Char.Items.List" })
				.Because("Room is off, so a move sends only the new room's things");
		}
		finally
		{
			await UninstallAsync("gmcp-mudlet");
			await UninstallGmcpAsync();
		}
	}

	#endregion

	#region Commands

	/// <summary>
	/// Char.Commands: the list is context(), sent on connect and whenever the stack changes (a typed $-command, a
	/// push, a drop); the words are listcommands(2) as the player plus the master room's $-command words.
	/// </summary>
	[Test]
	public async Task GmcpCommands_TheListFollowsTheContextStack_AndConnectingSendsTheWords()
	{
		var masterWord = "+" + TestIsolationHelpers.GenerateUniqueName("gkword").ToLowerInvariant();
		var typed = "+" + TestIsolationHelpers.GenerateUniqueName("gktyped").ToLowerInvariant();
		var global = string.Empty;
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GkRoom");
			global = await Think($"create({TestIsolationHelpers.GenerateUniqueName("GkGlobal")})");
			await God($"@set {global}=!NO_COMMAND");
			await God($"&CMD`WORD {global}=${masterWord} *:think");
			await God($"@tel {global}=[config(master_room)]");
			var thing = await Think($"create({TestIsolationHelpers.GenerateUniqueName("GkThing")})");
			await God($"@set {thing}=!NO_COMMAND");
			await God($"@tel {thing}={room}");
			await SetAsync(thing, "CMD`TYPED", $"${typed}:@pemit %#=ran");
			await SetAsync(thing, "PALETTE`RUN", $$"""{"label":"Run it again","line":"{{typed}}"}""");
			await SetAsync(thing, "PALETTE`DUEL", """{"label":"Duel","line":"+duel <target>","when":["duel"]}""");
			var player = await ClientAsync("GkPlayer", room, "Char 1");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var connected = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, player.DbRef, player.Number, "1", player.Handle.ToString()).AsTask(),
				player.Handle);
			await Assert.That(Frames(connected[player.Handle], "Char.Commands.List").Single()).IsTypeOf<JsonArray>();
			var words = (Frames(connected[player.Handle], "Char.Commands.Words").Single() as JsonArray)!
				.Select(word => word!.GetValue<string>()).ToList();
			await Assert.That(words).Contains("look").And.Contains("think").And.Contains(masterWord)
				.And.DoesNotContain("@shutdown").Because("the words are what the player may run, and the master room's commands");

			var used = await watch.SentWhile(() => Run(player, typed), player.Handle);
			var afterUse = Frames(used[player.Handle], "Char.Commands.List").Single() as JsonArray;
			await Assert.That(afterUse!.Select(entry => entry!["line"]!.GetValue<string>())).Contains(typed)
				.Because("typing a $-command pushes its object, whose entries then come first");
			var again = await watch.SentWhile(() => Run(player, typed), player.Handle);
			await Assert.That(Frames(again[player.Handle], "Char.Commands.List")).IsEmpty()
				.Because("the same command again changes nothing on the stack");

			var pushed = await watch.SentWhile(
				() => Run(player, "@context/push me=duel,[json(object,target,json(string,Bob))],,Your rival waits."), player.Handle);
			var duel = (Frames(pushed[player.Handle], "Char.Commands.List").Single() as JsonArray)!
				.Single(entry => entry!["label"]!.GetValue<string>() == "Duel")!;
			await Assert.That(duel["line"]!.GetValue<string>()).IsEqualTo("+duel Bob");
			await Assert.That(duel["ready"]!.GetValue<bool>()).IsTrue();
			await Assert.That(duel["urgent"]!.GetValue<bool>()).IsFalse();
			await Assert.That(duel["info"]!.GetValue<string>()).IsEqualTo("Your rival waits.");

			var dropped = await watch.SentWhile(() => Run(player, "@context/drop me=duel"), player.Handle);
			await Assert.That((Frames(dropped[player.Handle], "Char.Commands.List").Single() as JsonArray)!
				.Select(entry => entry!["label"]!.GetValue<string>())).DoesNotContain("Duel");

			var asked = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, player.DbRef, player.Handle.ToString(), "Char.Commands.Get",
					string.Empty, player.Number).AsTask(),
				player.Handle);
			await Assert.That(Kit(asked[player.Handle]).Select(f => f.Module))
				.IsEquivalentTo(new[] { "Char.Commands.List", "Char.Commands.Words" });

			await God("+config gmcp/modules=Room Comm Items Char");
			var off = await watch.SentWhile(() => Run(player, "@context/push me=duel"), player.Handle);
			await Assert.That(Frames(off[player.Handle], "Char.Commands.List")).IsEmpty()
				.Because("the modules setting turned Commands off");
		}
		finally
		{
			if (global.Length > 0) await God($"@nuke {global}");
			await UninstallGmcpAsync();
		}
	}

	private async Task SetAsync(string target, string attribute, string value)
	{
		var god = (await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>();
		var obj = (await Mediator.Send(new SharpMUSH.Library.Queries.Database.GetObjectNodeQuery(DBRef.Parse(target)))).Expect<AnySharpObject>();
		var attributes = WebAppFactoryArg.Services.GetRequiredService<IAttributeService>();
		(await attributes.SetAttributeAsync(god, obj, attribute, MString.Plain(value))).Expect<Success>();
	}

	#endregion

	#region BeipMU

	/// <summary>
	/// gmcp-beip: a BeipMU connection gets each speaker's id riding on their lines and is told who an id is when it
	/// asks; gmcp's vitals reach it as a stat pane; and dock-url opens a page docked on connect.
	/// </summary>
	[Test]
	public async Task BeipClient_PortraitsStatsAndADockedPage()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-beip");
			await God("+config gmcp-beip/dock-url=https://example.org/wiki");
			var room = await Dig("BpRoom");
			var beip = await ClientAsync("BpBeip", room, "WebView 1 Beip.Stats 1 Beip.Tilemap 1 Beip.Id 1 Client.Media 1");
			var other = await ClientAsync("BpOther", room, "Room 1 Char 1");
			var speaker = await ClientAsync("BpSpeaker", room);
			await God($"&HP {beip.Number}=25");
			await God($"&MAXHP {beip.Number}=40");
			await God($"&IMAGE {speaker.Number}=https://example.org/wren.png");
			await God($"@set {speaker.Number}/IMAGE=visual");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var connected = await watch.SentWhile(async () =>
			{
				await Events.TriggerEventAsync(SharpEvents.PlayerConnect, beip.DbRef, beip.Number, "1", beip.Handle.ToString());
				await Events.TriggerEventAsync(SharpEvents.PlayerConnect, other.DbRef, other.Number, "1", other.Handle.ToString());
			}, beip.Handle, other.Handle);

			await Assert.That(ConnectionService.Get(beip.Handle)!.Metadata.GetValueOrDefault(NotifyService.SpeakerGmcpMetadata))
				.IsEqualTo("beip.line.id");
			await Assert.That(ConnectionService.Get(other.Handle)!.Metadata.ContainsKey(NotifyService.SpeakerGmcpMetadata)).IsFalse()
				.Because("a client that did not list Beip.Id is sent no ids");
			var hp = Single(connected[beip.Handle], "Beip.Stats")["Character"]!["values"]!["00_Hp"]!;
			await Assert.That(hp["prefix-length"]!.GetValue<int>()).IsEqualTo(3);
			await Assert.That(hp["range"]!["value"]!.GetValue<int>()).IsEqualTo(25);
			await Assert.That(hp["range"]!["max"]!.GetValue<int>()).IsEqualTo(40);
			var dock = Single(connected[beip.Handle], "WebView.Open");
			await Assert.That(dock["url"]!.GetValue<string>()).IsEqualTo("https://example.org/wiki");
			await Assert.That(dock["dock"]!.GetValue<string>()).IsEqualTo("right");
			await Assert.That(Frames(connected[other.Handle], "Beip.Stats")).IsEmpty();
			await Assert.That(Frames(connected[other.Handle], "WebView.Open")).IsEmpty();

			var changed = await watch.SentWhile(() => God($"&HP {beip.Number}=20"), beip.Handle);
			await Assert.That(Single(changed[beip.Handle], "Beip.Stats")["Character"]!["values"]!["00_Hp"]!["range"]!["value"]!
				.GetValue<int>()).IsEqualTo(20).Because("the pane follows gmcp's watched vitals");

			// A tree attribute's maximum sits in its branch, and rows the settings dropped are emptied first.
			await God("+config gmcp/vitals=STATS`HP STATS`MAXHP");
			await God($"&STATS`HP {beip.Number}=7");
			await God($"&STATS`MAXHP {beip.Number}=9");
			var tree = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, beip.DbRef, beip.Number, "1", beip.Handle.ToString()).AsTask(),
				beip.Handle);
			var panes = Frames(tree[beip.Handle], "Beip.Stats");
			await Assert.That(panes.Count).IsEqualTo(2);
			await Assert.That(panes[0]!["Character"]!.AsObject().ContainsKey("values")).IsTrue();
			await Assert.That(panes[0]!["Character"]!["values"]).IsNull().Because("the rows changed, so the pane is emptied first");
			var rows = panes[1]!["Character"]!["values"]!.AsObject();
			await Assert.That(rows.Select(row => row.Key)).IsEquivalentTo(["00_Hp"]);
			await Assert.That(rows["00_Hp"]!["range"]!["max"]!.GetValue<int>()).IsEqualTo(9);
			var again = await watch.SentWhile(() => God($"&STATS`HP {beip.Number}=8"), beip.Handle);
			await Assert.That(Frames(again[beip.Handle], "Beip.Stats").Count).IsEqualTo(1).Because("the same rows are not emptied again");

			await God("+config gmcp/vitals=STATS`MAXHP");
			var none = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, beip.DbRef, beip.Number, "1", beip.Handle.ToString()).AsTask(),
				beip.Handle);
			var emptied = Frames(none[beip.Handle], "Beip.Stats");
			await Assert.That(emptied.Count).IsEqualTo(1).Because("with no rows left, the pane is only emptied");
			await Assert.That(emptied[0]!["Character"]!["values"]).IsNull();
			await Assert.That(await Think($"lattr({beip.Number}/BEIP`ROWS`*)")).IsEmpty();
			await God("+config gmcp/vitals=STATS`HP STATS`MAXHP");
			await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, beip.DbRef, beip.Number, "1", beip.Handle.ToString()).AsTask(),
				beip.Handle);

			await Events.TriggerEventAsync(SharpEvents.PlayerDisconnect, beip.DbRef, beip.Number, "0", "0", "quit",
				"127.0.0.1", beip.Handle.ToString(), "1", "0", "0/0/0");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"lattr({beip.Number}/BEIP`ROWS`*)")).IsEmpty()
				.Because("what a connection was sent goes when it closes");

			var objid = await Think($"objid({speaker.Number})");
			var asked = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, beip.DbRef, beip.Handle.ToString(), "beip.id.request",
					$"\"{objid}\"", beip.Number).AsTask(),
				beip.Handle);
			var entry = Single(asked[beip.Handle], "beip.ids")[objid]!;
			await Assert.That(entry["url"]!.GetValue<string>()).IsEqualTo("https://example.org/wren.png");
			await Assert.That(entry["hover-text"]!.GetValue<string>()).IsEqualTo(speaker.Name);

			await God($"&IMAGE {speaker.Number}");
			var bare = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.SocketGmcp, beip.DbRef, beip.Handle.ToString(), "beip.id.request",
					$"\"{objid}\"", beip.Number).AsTask(),
				beip.Handle);
			await Assert.That(Single(bare[beip.Handle], "beip.ids")[objid]!.AsObject().ContainsKey("url")).IsFalse()
				.Because("someone without a portrait is sent their name alone");
		}
		finally
		{
			await God("+config gmcp/vitals=HP MAXHP MP MAXMP");
			await UninstallAsync("gmcp-beip");
			await UninstallGmcpAsync();
		}
	}

	#region MudForge

	/// <summary>What MudForge draws rooms by starts at 1, so Room Zero goes by the highest number, as a room and as an exit's end.</summary>
	[Test]
	public async Task GmcpRoom_RoomZeroHasANumberAMapperTakes()
	{
		try
		{
			await ApplyAsync("gmcp");
			var room = await Dig("GzRoom");
			await God($"@open Out;o=#0,,{room}");
			await God($"@open 0\":0;z={room},,{room}");
			var walker = await ClientAsync("GzWalker", room, "Room 1");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var arrived = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, walker.DbRef, walker.Number, "1", walker.Handle.ToString()).AsTask(),
				walker.Handle);
			var exits = Single(arrived[walker.Handle], "Room.Info")["exits"]!.AsObject();
			await Assert.That(exits["Out"]!.GetValue<int>()).IsEqualTo(int.MaxValue);
			await Assert.That(exits.Where(e => e.Key != "Out").Select(e => e.Value!.GetValue<int>())).IsEquivalentTo([room.Number])
				.Because("an exit whose name looks like the end of a value keeps its name and number");

			var moved = await watch.SentWhile(() => Run(walker, "out"), walker.Handle);
			await Assert.That(Single(moved[walker.Handle], "Room.Info")["num"]!.GetValue<int>()).IsEqualTo(int.MaxValue);
		}
		finally
		{
			await UninstallGmcpAsync();
		}
	}

	private Task RangeAsync(Client who, string range) =>
		Events.TriggerEventAsync(SharpEvents.SocketGmcp, who.DbRef, who.Handle.ToString(), "MudForge.Map.Range", range, who.Number).AsTask();

	private static List<(string Module, JsonNode? Data)> Map(List<(string Module, JsonNode? Data)> sent) =>
		sent.Where(f => f.Module.StartsWith("MudForge.Map.", StringComparison.Ordinal)).ToList();

	/// <summary>
	/// gmcp-mudforge: a connection is sent nothing until it asks, then everything around the player, then only what
	/// changes: who came, walked on or left, the doors of each room, and nothing again once it stops the map.
	/// </summary>
	[Test]
	public async Task MudForgeClient_IsSentTheMapItAskedFor_ThenOnlyWhatChanged()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudforge");
			var square = await Dig("MfSquare");
			var smithy = await Dig("MfSmithy");
			var vault = await Dig("MfVault");
			var elsewhere = await Dig("MfElsewhere");
			await God($"@open North;n={smithy},South;s,{square}");
			await God($"@open East;e={vault},West;w,{square}");
			await God($"@lock [filter(#lambda/strmatch\\(name\\(\\%0\\)\\,East\\),lexits({square}))]=#1");
			await God($"&ENVIRONMENT {smithy}=Blacksmith");
			await God($"&ENVIRONMENT {square}=docks");
			await God($"&WEATHER {smithy}=storm 4");
			await God($"&ICTIME {square}=12:00");
			await God($"&ICTIME {smithy}=12:00");
			await God("+config gmcp-mudforge/terrains=docks=ice|Old Road=field");
			var smith = (await Think($"create({TestIsolationHelpers.GenerateUniqueName("MfSmith")})")).Split(':')[0];
			await God($"&MUDFORGE`DRAW {smith}=humanoid");
			await God($"&MUDFORGE`MARKS {smith}=shop");
			await God($"@tel {smith}={smithy}");
			var hammer = (await Think($"create({TestIsolationHelpers.GenerateUniqueName("MfHammer")})")).Split(':')[0];
			await God($"@tel {hammer}={smithy}");

			var looker = await ClientAsync("MfLooker", square, "Char 1 Room 1 Comm 1 Group 1 Client.Media 1 Client.Package 1");
			var other = await ClientAsync("MfOther", smithy);
			await God($"&RACE {looker.Number}=Elf");
			await God($"&CLASS {looker.Number}=Mage");
			await God($"&RACE {other.Number}=Vampire");
			var smithId = int.Parse(smith[1..]);

			await using var watch = await GmcpWatch.OpenAsync(this);
			var connected = await watch.SentWhile(
				() => Events.TriggerEventAsync(SharpEvents.PlayerConnect, looker.DbRef, looker.Number, "1", looker.Handle.ToString()).AsTask(),
				looker.Handle);
			await Assert.That(Map(connected[looker.Handle])).IsEmpty().Because("nothing is sent before the client asks");
			var self = Single(connected[looker.Handle], "Char.Base");
			await Assert.That(self["race"]!.GetValue<string>()).IsEqualTo("elf");
			await Assert.That(self["class"]!.GetValue<string>()).IsEqualTo("mage");

			var asked = await watch.SentWhile(() => RangeAsync(looker, """{"x":40,"y":2}"""), looker.Handle, other.Handle);
			await Assert.That(Map(asked[other.Handle])).IsEmpty();
			var terrains = Single(asked[looker.Handle], "MudForge.Map.Terrains");
			await Assert.That(terrains["blacksmith"]!.GetValue<string>()).IsEqualTo("building");
			await Assert.That(terrains["Old Road"]!.GetValue<string>()).IsEqualTo("field");
			await Assert.That(terrains["docks"]!.GetValue<string>()).IsEqualTo("ice").Because("the game's own setting wins");
			await Assert.That(Single(asked[looker.Handle], "MudForge.Map.Env").ToJsonString()).IsEqualTo("""{"hour":12,"sky":0,"wind":1}""");
			var view = Single(asked[looker.Handle], "MudForge.Map.View");
			await Assert.That(view["range"]!.ToJsonString()).IsEqualTo("[6,2]").Because("the range setting is the most a client is given");
			await Assert.That(view["kinds"]!.ToJsonString()).IsEqualTo($"""[[{smithy.Number},"smithy"]]""");
			await Assert.That(view["doors"]!.ToJsonString()).IsEqualTo($"[[{square.Number},12]]").Because("the east exit refuses the player: 3 on the east side");
			var ents = view["ents"]!.AsArray().ToDictionary(e => e![0]!.GetValue<int>(), e => e!.AsArray());
			await Assert.That(ents.Keys).IsEquivalentTo([smithId, other.DbRef.Number])
				.Because("neither the player nor a thing without a drawing is on the map");
			await Assert.That(ents[smithId][2]!.GetValue<int>()).IsEqualTo(9);
			await Assert.That(ents[smithId][5]!.GetValue<string>()).IsEqualTo("humanoid");
			await Assert.That(ents[other.DbRef.Number].Count).IsEqualTo(5)
				.Because("a race the player may not read on someone is not sent");

			async Task<string> UpdateAsync(Func<Task> action)
			{
				var sent = await watch.SentWhile(action, looker.Handle);
				return string.Join("\n", Frames(sent[looker.Handle], "MudForge.Map.Update").Select(u => u!.ToJsonString()));
			}

			var id = other.DbRef.Number;
			await Assert.That(await UpdateAsync(() => Run(other, "south"))).IsEqualTo($$"""{"move":[[{{id}},{{square.Number}},32]]}""");
			await Assert.That(await UpdateAsync(() => God($"@tel {other.Number}={elsewhere}"))).IsEqualTo($$"""{"del":[{{id}}]}""");
			await Assert.That(await UpdateAsync(() => God($"@tel {other.Number}={smithy}"))).IsEqualTo($$"""{"add":[[{{id}},{{smithy.Number}},32,0,"{{other.Name}}"]]}""");
			await Assert.That(await UpdateAsync(async () =>
			{
				await God($"@set {other.Number}=UNFINDABLE");
				await Run(other, "south");
			})).IsEqualTo($$"""{"move":[[{{id}},{{square.Number}},32]]}""").Because("someone in the same room is seen there");
			await Assert.That(await UpdateAsync(() => Run(other, "north"))).IsEqualTo($$"""{"del":[{{id}}]}""")
				.Because("someone who cannot be found is not on the map of another room");
			await Assert.That(await UpdateAsync(() => God($"@tel {hammer}={square}"))).IsEmpty();

			// The player's own step: the hour and weather there, who that brings into sight, and the room's doors.
			var step = await watch.SentWhile(() => Run(looker, "north"), looker.Handle);
			var order = step[looker.Handle].Select(f => f.Module).Where(m => m is "Room.Info" or "MudForge.Map.Env" or "MudForge.Map.Update").ToList();
			await Assert.That(order).IsEquivalentTo(["Room.Info", "MudForge.Map.Env", "MudForge.Map.Update"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(Single(step[looker.Handle], "MudForge.Map.Env").ToJsonString()).IsEqualTo("""{"hour":12,"sky":3,"wind":4}""");
			await Assert.That(Single(step[looker.Handle], "MudForge.Map.Update").ToJsonString())
				.IsEqualTo($$"""{"add":[[{{id}},{{smithy.Number}},32,0,"{{other.Name}}"]],"doors":[[{{smithy.Number}},0]]}""");

			// A room's own time lights it, and changes the map at once.
			var night = await watch.SentWhile(() => God($"&ICTIME {smithy}=21:30"), looker.Handle);
			await Assert.That(Single(night[looker.Handle], "MudForge.Map.Env")["hour"]!.GetValue<int>()).IsEqualTo(21);

			var client = (await PackageObject("gmcp-mudforge", "client")).Split(':')[0];
			// The minute's look over the feeds sends what no event told.
			await God($"&ENVIRONMENT {smithy}");
			await God($"&MUDFORGE`DRAW {square}=hall");
			await Assert.That(await UpdateAsync(() => God($"@trigger #9/TRIG`MUDFORGE`LOOKOVER={looker.Handle}")))
				.IsEqualTo($$"""{"kinds":[[{{square.Number}},"hall"],[{{smithy.Number}},""]]}""");

			// A landmark is the building, whatever the terrain.
			await God($"&ENVIRONMENT {smithy}=snow");
			await God($"&MAP`LANDMARK {smithy}=Forge");
			await Assert.That(await UpdateAsync(() => God($"@trigger #9/TRIG`MUDFORGE`LOOKOVER={looker.Handle}")))
				.IsEqualTo($$"""{"kinds":[[{{smithy.Number}},"smithy"]]}""");

			await God($"&MUDFORGE`DRAW {smithy}=inn");
			await Assert.That(await UpdateAsync(() => God($"@trigger #9/TRIG`MUDFORGE`LOOKOVER={looker.Handle}")))
				.IsEqualTo($$"""{"kinds":[[{{smithy.Number}},"inn"]]}""").Because("what staff say a room is drawn as wins over its landmark");

			await God($"&MUDFORGE`DRAW {smithy}=*");
			await Assert.That(await UpdateAsync(() => God($"@trigger #9/TRIG`MUDFORGE`LOOKOVER={looker.Handle}")))
				.IsEqualTo($$"""{"kinds":[[{{smithy.Number}},""]]}""").Because("a wildcard is not a kind");
			await God($"&MUDFORGE`DRAW {smithy}");
			await God($"&MAP`LANDMARK {smithy}=f*");
			await Assert.That(await Think($"u({client}/FUN`MUDFORGE`KIND,{smithy})")).IsEqualTo(string.Empty);

			var stopped = await watch.SentWhile(async () =>
			{
				await RangeAsync(looker, """{"x":0,"y":0}""");
				await Run(other, "south");
				await Run(looker, "south");
			}, looker.Handle);
			await Assert.That(Map(stopped[looker.Handle])).IsEmpty();
			await Assert.That(await Think($"lattr({client}/FEED`**)")).IsEmpty();

			foreach (var nonsense in new[] { "\"x\"", "{\"x\":-3,\"y\":4}", "{\"x\":3}", "" })
			{
				var ignored = await watch.SentWhile(() => RangeAsync(looker, nonsense), looker.Handle);
				await Assert.That(Map(ignored[looker.Handle])).IsEmpty().Because($"{nonsense} asks for nothing");
			}

			// A connection that closes is forgotten.
			await RangeAsync(looker, """{"x":3,"y":3}""");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"lattr({client}/FEED`*)")).IsNotEmpty();
			await Events.TriggerEventAsync(SharpEvents.PlayerDisconnect, looker.DbRef, looker.Number, "0", "0", "quit",
				"127.0.0.1", looker.Handle.ToString(), "1", "0", "0/0/0");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"lattr({client}/FEED`**)")).IsEmpty();
		}
		finally
		{
			await God("+config gmcp-mudforge/terrains=");
			await UninstallAsync("gmcp-mudforge");
			await UninstallGmcpAsync();
		}
	}

	/// <summary>
	/// Each side of a room has space for one door, so two locked exits north are one locked door there and none east;
	/// staff turning the doors setting off takes the doors off a map that is open.
	/// </summary>
	[Test]
	public async Task MudForgeClient_ASideHasOneDoor_AndTurningDoorsOffClearsIt()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudforge");
			var client = (await PackageObject("gmcp-mudforge", "client")).Split(':')[0];
			var room = await Dig("MgRoom");
			var beyond = await Dig("MgBeyond");
			await God($"@tel me=#{room.Number}");
			await God($"@open Gate;n={beyond}");
			await God($"@open Shop;n={beyond}");
			await God("@lock Gate=#1");
			await God("@lock Shop=#1");
			await God("@tel me=#0");
			var looker = await ClientAsync("MgLooker", room, "Char 1 Room 1");
			var number = room.Number;

			await using var watch = await GmcpWatch.OpenAsync(this);
			var asked = await watch.SentWhile(() => RangeAsync(looker, """{"x":3,"y":3}"""), looker.Handle);
			await Assert.That(Single(asked[looker.Handle], "MudForge.Map.View")["doors"]!.ToJsonString()).IsEqualTo($"[[{number},3]]");

			await God($"&DATA`CONFIG`DOORS {client}=0");
			var off = await watch.SentWhile(() => God($"@trigger #9/TRIG`MUDFORGE`LOOKOVER={looker.Handle}"), looker.Handle);
			await Assert.That(Single(off[looker.Handle], "MudForge.Map.Update")["doors"]!.ToJsonString()).IsEqualTo($"[[{number},0]]");
		}
		finally
		{
			await UninstallAsync("gmcp-mudforge");
			await UninstallGmcpAsync();
		}
	}

	/// <summary>The people setting: here keeps other rooms' people off the map, and none keeps everyone off.</summary>
	[Test]
	public async Task MudForgeClient_ThePeopleSettingSaysWhoIsShown()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudforge");
			var client = (await PackageObject("gmcp-mudforge", "client")).Split(':')[0];
			var room = await Dig("MpRoom");
			var next = await Dig("MpNext");
			await God($"@open North;n={next},South;s,{room}");
			var looker = await ClientAsync("MpLooker", room, "Char 1 Room 1");
			var beside = await ClientAsync("MpBeside", room);
			var away = await ClientAsync("MpAway", next);
			await using var watch = await GmcpWatch.OpenAsync(this);
			foreach (var (people, shown) in new[]
			{
				("near", new[] { beside.DbRef.Number, away.DbRef.Number }),
				("here", [beside.DbRef.Number]),
				("none", [])
			})
			{
				await God($"&DATA`CONFIG`PEOPLE {client}={people}");
				var sent = await watch.SentWhile(() => RangeAsync(looker, """{"x":3,"y":3}"""), looker.Handle);
				await Assert.That(Single(sent[looker.Handle], "MudForge.Map.View")["ents"]!.AsArray().Select(e => e![0]!.GetValue<int>()))
					.IsEquivalentTo(shown).Because(people);
			}

			await Assert.That(await Think($"u({client}/CHECK`TERRAINS,docks=water|garden=field)")).IsEmpty();
			await Assert.That(await Think($"u({client}/CHECK`TERRAINS,docks=water|garden=lawn)")).Contains("no terrain 'lawn'");
			await Assert.That(await Think($"u({client}/CHECK`TERRAINS,docks)")).Contains("environment=terrain");
		}
		finally
		{
			await UninstallAsync("gmcp-mudforge");
			await UninstallGmcpAsync();
		}
	}

	#endregion

	/// <summary>The oob() help's editor example: opening Mudlet's editor marks the connection, and saving sets NOTES.</summary>
	[Test]
	public async Task MudletEditor_OpeningMarksTheConnection_AndSavingSetsTheAttribute()
	{
		var room = await Dig("EdRoom");
		var player = await ClientAsync("EdPlayer", room, "IRE.Composer 1 Char 1");
		await God($"&NOTES {player.Number}=Old notes");
		await God($"&SOCKET`GMCP`NOTES #9=@assert strmatch(%<package>,IRE.Composer.SetBuffer); &NOTES %<player>=[json_query(%<message>,unescape)]");
		try
		{
			await using var watch = await GmcpWatch.OpenAsync(this);
			var opened = await watch.SentWhile(() => God($"think oob({player.Number}, IRE.Composer.Edit, json(object, title, json(string, Notes), text, json(string, v(notes))), supported)"), player.Handle);
			await Assert.That(Single(opened[player.Handle], "IRE.Composer.Edit")["title"]!.GetValue<string>()).IsEqualTo("Notes");
			await Assert.That(ConnectionService.Get(player.Handle)!.Metadata.GetValueOrDefault(MudletComposer.MetadataKey)).IsEqualTo("open");

			await Events.TriggerEventAsync(SharpEvents.SocketGmcp, player.DbRef, player.Handle.ToString(), "IRE.Composer.SetBuffer",
				"\"New [notes], 100%\"", player.Number);
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"get({player.Number}/NOTES)")).IsEqualTo("New [notes], 100%")
				.Because("the saved text is stored as it was typed, never evaluated");
		}
		finally
		{
			await God("&SOCKET`GMCP`NOTES #9");
		}
	}

	/// <summary>+edit: Mudlet's editor on an attribute, read and written with the player's own rights.</summary>
	[Test]
	public async Task PlusEdit_OpensAsThePlayer_AndSavesWhatTheyWroteWithTheirOwnRights()
	{
		try
		{
			await ApplyAsync("gmcp");
			await ApplyAsync("gmcp-mudlet");
			var room = await Dig("PeRoom");
			var writer = await ClientAsync("PeWriter", room, "IRE.Composer 1 Char 1");
			var plain = await ClientAsync("PePlain", room, "Char 1");
			var other = await ClientAsync("PeOther", room);
			await God($"&NOTES {writer.Number}=Old notes");
			await God($"&SECRET {other.Number}=Not yours");

			await using var watch = await GmcpWatch.OpenAsync(this);
			var told = string.Empty;
			var opened = await watch.SentWhile(async () => told = await As(writer, "+edit me/notes"), writer.Handle);
			var edit = Single(opened[writer.Handle], "IRE.Composer.Edit");
			await Assert.That(edit["title"]!.GetValue<string>()).IsEqualTo($"{writer.Name}/NOTES");
			await Assert.That(edit["text"]!.GetValue<string>()).IsEqualTo("Old notes");
			await Assert.That(told).Contains("is open in Mudlet's editor");

			await Events.TriggerEventAsync(SharpEvents.SocketGmcp, writer.DbRef, writer.Handle.ToString(), "IRE.Composer.SetBuffer",
				"\"New [notes], 100%\"", writer.Number);
			// The handler queues the save on the editor, so the queue settles twice.
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"get({writer.Number}/NOTES)")).IsEqualTo("New [notes], 100%")
				.Because("the saved text is stored as it was typed, never evaluated");
			await Assert.That(await Think($"lattr({writer.Number}/MUDLET`EDIT`*)")).IsEmpty()
				.Because("a save closes what +edit opened");

			await Assert.That(await As(writer, $"+edit {other.Number}/secret")).Contains("Permission denied")
				.Because("+edit reads as the player, who cannot read another player's attribute");
			await Assert.That(await As(plain, "+edit me/notes")).Contains("None of your connections has Mudlet's editor");

			// A save is written as the player too: one aimed at something they may not set changes nothing.
			await God($"&MUDLET`EDIT`{writer.Handle} {writer.Number}={other.Number}/SECRET");
			var refused = await AsWhile(writer, () => Events.TriggerEventAsync(SharpEvents.SocketGmcp, writer.DbRef,
				writer.Handle.ToString(), "IRE.Composer.SetBuffer", "\"Mine now\"", writer.Number).AsTask());
			await Assert.That(refused).Contains("Not saved");
			await Assert.That(await Think($"get({other.Number}/SECRET)")).IsEqualTo("Not yours");

			// One editor at a time on a connection: a second +edit leaves the first where it is.
			await As(writer, "+edit me/notes");
			await Assert.That(await As(writer, "+edit me/desc")).Contains($"{writer.Name}/NOTES is still open in Mudlet's editor");
			await Assert.That(await Think($"get({writer.Number}/MUDLET`EDIT`{writer.Handle})")).EndsWith("/NOTES");

			// Closing the editor without saving lets go of what it opened, and +edit opens again.
			await Events.TriggerEventAsync(SharpEvents.SocketEditor, writer.DbRef, writer.Handle.ToString(), "cancelled", writer.Number);
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"lattr({writer.Number}/MUDLET`EDIT`*)")).IsEmpty();
			await Assert.That(await As(writer, "+edit me/notes")).Contains("is open in Mudlet's editor");

			// An empty save stores an empty value; it never stores an error.
			await Events.TriggerEventAsync(SharpEvents.SocketGmcp, writer.DbRef, writer.Handle.ToString(), "IRE.Composer.SetBuffer",
				string.Empty, writer.Number);
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"strlen(get({writer.Number}/NOTES))")).IsEqualTo("0");

			// +edit/cancel lets go of an editor closed from its title bar, which tells the game nothing.
			await As(writer, "+edit me/notes");
			await Assert.That(await As(writer, "+edit/cancel")).Contains($"{writer.Name}/NOTES is no longer open");
			await Assert.That(await Think($"lattr({writer.Number}/MUDLET`EDIT`*)")).IsEmpty();
			await Assert.That(await As(writer, "+edit/cancel")).Contains("Nothing is open in Mudlet's editor");

			// A connection that closes takes what +edit had open on it.
			await As(writer, "+edit me/notes");
			await Events.TriggerEventAsync(SharpEvents.PlayerDisconnect, writer.DbRef, writer.Number, "0", "0", "quit",
				"127.0.0.1", writer.Handle.ToString(), "1", "0", "0/0/0");
			await WebAppFactoryArg.QueueBarrierAsync();
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(await Think($"lattr({writer.Number}/MUDLET`EDIT`*)")).IsEmpty();
		}
		finally
		{
			await UninstallAsync("gmcp-mudlet");
			await UninstallGmcpAsync();
		}
	}

	/// <summary>What <paramref name="who"/> was told while <paramref name="action"/> ran and the queue settled.</summary>
	private async Task<string> AsWhile(Client who, Func<Task> action)
	{
		var before = Notifications.CountFor(who.DbRef);
		await action();
		await WebAppFactoryArg.QueueBarrierAsync();
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(who.DbRef).Skip(before));
	}

	#endregion
}
