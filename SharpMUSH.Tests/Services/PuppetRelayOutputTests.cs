using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Reality;
using System.Runtime.CompilerServices;
using Mediator;
using NSubstitute;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.RenderingWorker.Services;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <see cref="PuppetRelay"/> publishes markup, never rendered bytes, so the ConnectionServer applies the
/// owner's negotiated format: on a Pueblo or MXP connection a <c>&lt;</c> or <c>&amp;</c> in what the
/// puppet heard is entity-encoded and the line is line-mode prefixed, never left in MXP's open mode.
/// It checks each binding again after its snapshot and honours the current cancellation.
/// </summary>
public class PuppetRelayOutputTests
{
	/// <summary>What a player would have to say to exploit the old path.</summary>
	private const string Heard = "Tom & <color red>Sue</color> said \"hi\"";

	private const long OwnerHandle = 42;

	[Test]
	public async Task PuppetRelay_PublishesMarkup_RatherThanPreRenderedBytes()
	{
		var (service, bus) = BuildRelay();

		await service.ProcessNotificationAsync(
			new NotificationContext(Target: PuppetRef, Location: RoomRef, ExcludedObjects: []),
			MarkupText.Plain(Heard),
			Speaker,
			INotifyService.NotificationType.Say);

		await bus.Received(1).HandlePublish(Arg.Any<MarkupOutputMessage>());
		await bus.DidNotReceive().Publish(Arg.Any<TelnetOutputMessage>(), Arg.Any<CancellationToken>());
	}

	/// <summary>
	/// The point of publishing markup rather than bytes: the ConnectionServer gets to apply the
	/// connection's negotiated format. Rendering the relay's own published markup through
	/// <see cref="MarkupOutputRenderer"/> is what the connection server does with it.
	/// </summary>
	[Test]
	public async Task PuppetRelay_ReachesAnMxpClientEncodedAndLinePrefixed()
	{
		var (service, bus) = BuildRelay();

		await service.ProcessNotificationAsync(
			new NotificationContext(Target: PuppetRef, Location: RoomRef, ExcludedObjects: []),
			MarkupText.Plain(Heard),
			Speaker,
			INotifyService.NotificationType.Say);

		var published = bus.ReceivedCalls()
			.Select(call => call.GetArguments().FirstOrDefault())
			.OfType<MarkupOutputMessage>()
			.Single();

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(published.Markup, MxpConnection()).Data);

		await Assert.That(published.Handle).IsEqualTo(OwnerHandle);
		await Assert.That(rendered).StartsWith(MxpSecureLineFramer.SecureLine);
		await Assert.That(rendered).Contains("&lt;color red&gt;");
		await Assert.That(rendered).DoesNotContain("<color red>");
		// The "<name>> " every puppet relay starts with (notify.c:1405-1420).
		await Assert.That(rendered).Contains("Fido&gt; ");
	}

	[Test]
	public async Task RelayTooLargeToSendBecomesANoticeInTheOwnersLanguage()
	{
		var (service, bus) = BuildRelay("french");
		var sent = new List<string>();
		bus.HandlePublish(Arg.Any<MarkupOutputMessage>(), Arg.Any<CancellationToken>()).Returns(call =>
		{
			var text = MarkupTextSerializer.Deserialize(call.Arg<MarkupOutputMessage>().Markup).ToPlainText();
			if (text.Contains(Heard)) throw new MessageTooLargeException("too large", new InvalidOperationException());
			sent.Add(text);
			return Task.CompletedTask;
		});

		await service.ProcessNotificationAsync(
			new NotificationContext(Target: PuppetRef, Location: RoomRef, ExcludedObjects: []),
			MarkupText.Plain(Heard),
			Speaker,
			INotifyService.NotificationType.Say);

		var french = new LocalizationService().Get(nameof(ErrorMessages.Notifications.OutputTooLarge), "fr");
		await Assert.That(french).IsNotEqualTo(ErrorMessages.Notifications.OutputTooLarge);
		await Assert.That(sent).Count().IsEqualTo(1);
		await Assert.That(sent[0]).EndsWith(french);
	}

	// ── Fixture ──────────────────────────────────────────────────────────────────

	private static readonly DBRef RoomRef = new(0, 0);
	private static readonly DBRef PuppetRef = new(3, 0);
	private static readonly DBRef OwnerRef = new(2, 0);

	private static readonly TestObjectFactory Factory = new();
	private static readonly AnySharpObject Speaker = Factory.CreatePlayer(9, "Speaker");

	private static ConnectionServerService.ConnectionData MxpConnection() =>
		new(
			Handle: OwnerHandle,
			PlayerDbRef: null,
			State: ConnectionServerService.ConnectionState.Connected,
			OutputFunction: _ => ValueTask.CompletedTask,
			PromptOutputFunction: _ => ValueTask.CompletedTask,
			EncodingFunction: () => Encoding.UTF8,
			DisconnectFunction: () => { },
			GMCPFunction: null,
			Capabilities: new ProtocolCapabilities(Format: OutputFormat.Mxp),
			Preferences: null,
			ConnectionType: "telnet");

	/// <summary>Runs <see cref="PuppetRelay"/> as <see cref="NotifyService"/> does once it has chosen the receiver.</summary>
	private sealed class Relay(IPuppetRelay relay)
	{
		private readonly HandlePublicationLane _lane = new();

		public ValueTask ProcessNotificationAsync(NotificationContext context, MString message, AnySharpObject? sender,
			INotifyService.NotificationType type) => relay.RelayAsync(context, message, sender, type, _lane);
	}

	private static (Relay Service, IMessageBus Bus) BuildRelay(string? change = null, Action<SharpPlayer, AnySharpObject>? configure = null, IRealityPolicy? policy = null)
	{
		var owner = OwnerPlayer();
		var puppet = Puppet(owner);
		configure?.Invoke(owner, puppet);

		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(new AnyOptionalSharpObject(puppet));

		var permissions = Substitute.For<IPermissionService>();
		permissions.CanInteract(
			Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), Arg.Any<IPermissionService.InteractType>())
			.Returns(true);

		// The binding changes once the relay has snapshotted the owner's connections, so the publish
		// has to look at the handle again.
		var current = Connection();
		async IAsyncEnumerable<IConnectionService.ConnectionData> SnapshotThenChange()
		{
			yield return Connection();
			await Task.CompletedTask;
			current = change switch
			{
				"character" => current with { Ref = Speaker.Object().DBRef },
				"stamp" => current with { Ref = new DBRef(OwnerRef.Number, 999) },
				"session" => current with { Metadata = new(new[] { KeyValuePair.Create("SessionId", "new-session") }) },
				"french" => current with { Metadata = new(current.Metadata.Append(KeyValuePair.Create("Locale", "fr"))) },
				"logout" => current with { State = IConnectionService.ConnectionState.Connected, Ref = null },
				_ => current
			};
		}

		var connections = Substitute.For<IConnectionService>();
		connections.Get(OwnerRef).Returns(_ => SnapshotThenChange());
		connections.Get(PuppetRef).Returns(_ => AsyncEnumerable.Empty<IConnectionService.ConnectionData>());
		connections.Get(OwnerHandle).Returns(_ => current);

		var bus = Substitute.For<IMessageBus>();

		var service = new Relay(new PuppetRelay(mediator, permissions, connections, bus, policy ?? DisabledRealityPolicy.Instance,
			null, new LocalizationService()));

		return (service, bus);
	}

	private static IConnectionService.ConnectionData Connection() => new(
		OwnerHandle, OwnerRef, IConnectionService.ConnectionState.LoggedIn,
		_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
		new ConcurrentDictionary<string, string>(new[] { KeyValuePair.Create("SessionId", "original") }));

	[Test]
	[Arguments("character")]
	[Arguments("stamp")]
	[Arguments("session")]
	[Arguments("logout")]
	[Arguments("unchanged")]
	public async Task PuppetRelayRechecksBindingAfterSnapshot(string change)
	{
		var (service, bus) = BuildRelay(change);
		await service.ProcessNotificationAsync(
			new NotificationContext(PuppetRef, RoomRef, []), MarkupText.Plain(Heard), Speaker,
			INotifyService.NotificationType.Say);
		var published = bus.ReceivedCalls().Count(call => call.GetArguments().FirstOrDefault() is MarkupOutputMessage);
		await Assert.That(published).IsEqualTo(change == "unchanged" ? 1 : 0);
	}

	[Test]
	// One flag read answers PUPPET and VERBOSE for the relay, so "puppet-flag" covers both.
	[Arguments("puppet-flag")]
	[Arguments("owner")]
	[Arguments("owner-location")]
	[Arguments("puppet-location")]
	[Arguments("speaker-policy")]
	[Arguments("puppet-policy")]
	public async Task PuppetRelayReadsHonorCurrentCancellation(string stage)
	{
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using var cleanup = new CancellationTokenSource();
		async Task Block(CancellationToken token)
		{
			entered.TrySetResult();
			using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cleanup.Token);
			await Task.Delay(Timeout.Infinite, linked.Token);
		}
		var policy = Substitute.For<IRealityPolicy>();
		var policyCalls = 0;
		async Task<bool> Perceive(CancellationToken token)
		{
			var call = Interlocked.Increment(ref policyCalls);
			if ((stage == "speaker-policy" && call == 1) || (stage == "puppet-policy" && call == 2)) await Block(token);
			return true;
		}
		policy.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>())
			.Returns(call => new ValueTask<bool>(Perceive(call.Arg<CancellationToken>())));
		var flagScans = 0;
		async IAsyncEnumerable<SharpObjectFlag> Flags([EnumeratorCancellation] CancellationToken token = default)
		{
			var scan = Interlocked.Increment(ref flagScans);
			if (stage == "puppet-flag" && scan == 1) await Block(token);
			yield return new SharpObjectFlag { Name = "PUPPET", Symbol = "p", System = false, SetPermissions = [], UnsetPermissions = [], TypeRestrictions = [] };
		}
		var (service, bus) = BuildRelay(configure: (owner, puppet) =>
		{
			if (stage.EndsWith("-flag", StringComparison.Ordinal)) puppet.Object().Flags = new(() => Flags());
			if (stage == "owner") puppet.Object().Owner = new(async token => { await Block(token); return owner; });
			if (stage == "owner-location") owner.Location = new(async token => { await Block(token); return new AnySharpContainer(Room()); });
			if (stage == "puppet-location") puppet.Expect<SharpThing>().Location = new(async token => { await Block(token); return new AnySharpContainer(Room(99)); });
		}, policy: policy);
		using var request = new CancellationTokenSource();
		using var budget = new ExecutionBudget(Timeout.InfiniteTimeSpan, request.Token);
		using var scope = budget.Enter();
		var pending = service.ProcessNotificationAsync(new(PuppetRef, RoomRef, []), MarkupText.Plain(Heard), Speaker, INotifyService.NotificationType.Say).AsTask();
		try
		{
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
			request.Cancel();
			await Assert.ThrowsAsync<OperationCanceledException>(async () => await pending.WaitAsync(TimeSpan.FromSeconds(1)));
			await Assert.That(bus.ReceivedCalls().Any(call => call.GetArguments().FirstOrDefault() is MarkupOutputMessage)).IsFalse();
		}
		finally
		{
			cleanup.Cancel();
			try { await pending; } catch (OperationCanceledException) { }
		}
	}

	[Test]
	[Arguments("character", false)]
	[Arguments("stamp", false)]
	[Arguments("session", false)]
	[Arguments("logout", false)]
	[Arguments("unchanged", false)]
	[Arguments("character", true)]
	[Arguments("stamp", true)]
	[Arguments("session", true)]
	[Arguments("logout", true)]
	[Arguments("unchanged", true)]
	public async Task PrivatePuppetRelayRetainsBindingGuards(string change, bool noSpoof)
	{
		var (service, bus) = BuildRelay(change);
		await service.ProcessNotificationAsync(new(PuppetRef, RoomRef, []), MarkupText.Plain(Heard), Speaker,
			noSpoof ? INotifyService.NotificationType.NSPrivateEmit : INotifyService.NotificationType.PrivateEmit);
		await Assert.That(bus.ReceivedCalls().Count(call => call.GetArguments().FirstOrDefault() is MarkupOutputMessage))
			.IsEqualTo(change == "unchanged" ? 1 : 0);
	}

	[Test]
	[Arguments(false, true)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task ForcedPrivatePuppetRelayStillRequiresOwnerReality(bool hearsSpeaker, bool seesPuppet)
	{
		var policy = Substitute.For<IRealityPolicy>();
		policy.CanPerceiveAsync(Arg.Any<DBRef>(), Arg.Any<DBRef>(), Arg.Any<CancellationToken>())
			.Returns(call => call.ArgAt<DBRef>(1) == PuppetRef ? seesPuppet : hearsSpeaker);
		var (service, bus) = BuildRelay(configure: (_, puppet) =>
			puppet.Expect<SharpThing>().Location = new(_ => Task.FromResult(new AnySharpContainer(Room()))), policy: policy);
		await service.ProcessNotificationAsync(new(PuppetRef, RoomRef, []), MarkupText.Plain(Heard), Speaker, INotifyService.NotificationType.PrivateEmit);
		await Assert.That(bus.ReceivedCalls().Count(call => call.GetArguments().FirstOrDefault() is MarkupOutputMessage))
			.IsEqualTo(hearsSpeaker && seesPuppet ? 1 : 0);
	}

	private static SharpPlayer OwnerPlayer()
	{
		var room = Room();
		var obj = BareObject(OwnerRef.Number, "Owner", "Player");
		var player = new SharpPlayer
		{
			Object = obj,
			Aliases = [],
			Location = new(_ => Task.FromResult(new AnySharpContainer(room))),
			Home = new(_ => Task.FromResult(new AnySharpContainer(room))),
			PasswordHash = string.Empty,
			PasswordSalt = null,
			Quota = 20
		};
		obj.Owner = new(_ => Task.FromResult(player));
		return player;
	}

	/// <summary>
	/// A PUPPET thing owned by <paramref name="owner"/>, and deliberately not in the owner's room —
	/// a puppet in the same room as its owner relays nothing unless it is VERBOSE.
	/// </summary>
	private static AnySharpObject Puppet(SharpPlayer owner)
	{
		var obj = BareObject(PuppetRef.Number, "Fido", "Thing");
		obj.Owner = new(_ => Task.FromResult(owner));
		obj.Flags = new(() => new[] { new SharpObjectFlag { Name = "PUPPET", Symbol = "p", System = false, SetPermissions = [], UnsetPermissions = [], TypeRestrictions = [] } }.ToAsyncEnumerable());

		var elsewhere = Room(99, "Elsewhere");
		return new AnySharpObject(new SharpThing
		{
			Object = obj,
			Location = new(_ => Task.FromResult(new AnySharpContainer(elsewhere))),
			Home = new(_ => Task.FromResult(new AnySharpContainer(elsewhere)))
		});
	}

	private static SharpRoom Room(int key = 0, string name = "Room Zero") =>
		new()
		{
			Id = $"test-room-{key}",
			Object = BareObject(key, name, "Room"),
			Location = new(_ => Task.FromResult<AnyOptionalSharpContainer>(new None()))
		};

	private static SharpObject BareObject(int key, string name, string type) =>
		new()
		{
			Key = key,
			CreationTime = 0L,
			Name = name,
			Type = type,
			Locks = ImmutableDictionary<string, SharpLockData>.Empty,
			Owner = new(_ => Task.FromResult<SharpPlayer>(null!)),
			Grants = new(_ => Task.FromResult(ObjectGrants.None)),
			Powers = new(AsyncEnumerable.Empty<SharpPower>),
			Attributes = new(AsyncEnumerable.Empty<SharpAttribute>),
			LazyAttributes = new(AsyncEnumerable.Empty<LazySharpAttribute>),
			AllAttributes = new(AsyncEnumerable.Empty<SharpAttribute>),
			LazyAllAttributes = new(AsyncEnumerable.Empty<LazySharpAttribute>),
			Flags = new(AsyncEnumerable.Empty<SharpObjectFlag>),
			Parent = new(_ => Task.FromResult<AnyOptionalSharpObject>(new None())),
			Zone = new(_ => Task.FromResult<AnyOptionalSharpObject>(new None())),
			Children = new(AsyncEnumerable.Empty<SharpObject>)
		};
}
