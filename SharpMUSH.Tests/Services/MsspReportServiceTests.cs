using SharpMUSH.Library.Authorization;
using Mediator;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Server;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// The one MSSP report the telnet option and <c>MSSP-REQUEST</c> both send: the server's own
/// variables from where they are set, then the administrator's, in the specification's order.
/// </summary>
public class MsspReportServiceTests
{
	private static async Task<IReadOnlyList<MsspReportedVariable>> BuildAsync(
		Func<SharpMUSHOptions, SharpMUSHOptions> configure, DateTimeOffset? started = null,
		DateTimeOffset? worldCreated = null, bool onIntermud = false, (uint Telnet, uint Tls)? listening = null)
	{
		var listeners = new TelnetListeners();
		if (listening is { } ports)
		{
			listeners.Record(ports.Telnet, ports.Tls);
		}

		var options = new TestSharpMushOptions.FixedWrapper(configure(TestSharpMushOptions.Create()));
		var connections = Substitute.For<IConnectionService>();
		connections.GetAll().Returns(Array.Empty<IConnectionService.ConnectionData>().ToAsyncEnumerable());
		var serverData = Substitute.For<IExpandedObjectDataService>();
		serverData.GetExpandedServerDataAsync<UptimeData>().Returns(started is { } at
			? new UptimeData(at, at, 0, at, at)
			: null);

		serverData.GetExpandedServerDataAsync<IntermudListingData>().Returns(onIntermud
			? new IntermudListingData(true, "Test Game", "*i4", 0)
			: null);
		var mediator = Substitute.For<IMediator>();
		if (worldCreated is { } created)
		{
			var roomZero = new SharpRoom
			{
				Id = "0",
				Aliases = [],
				Object = new SharpObject
				{
					Key = 0,
					Name = "Room Zero",
					Type = "Room",
					CreationTime = created.ToUnixTimeMilliseconds(),
					Locks = System.Collections.Immutable.ImmutableDictionary<string, SharpLockData>.Empty,
					Owner = new(async _ => { await Task.CompletedTask; return null!; }),
					Grants = new(_ => Task.FromResult(ObjectGrants.None)),
					Powers = new(() => AsyncEnumerable.Empty<SharpPower>()),
					Attributes = new(() => AsyncEnumerable.Empty<SharpAttribute>()),
					LazyAttributes = new(() => AsyncEnumerable.Empty<LazySharpAttribute>()),
					AllAttributes = new(() => AsyncEnumerable.Empty<SharpAttribute>()),
					LazyAllAttributes = new(() => AsyncEnumerable.Empty<LazySharpAttribute>()),
					Flags = new(() => AsyncEnumerable.Empty<SharpObjectFlag>()),
					Parent = new(async _ => { await Task.CompletedTask; return new None(); }),
					Zone = new(async _ => { await Task.CompletedTask; return new None(); }),
					Children = new(() => AsyncEnumerable.Empty<SharpObject>())
				},
				Location = new(async _ => { await Task.CompletedTask; return new None(); })
			};
			mediator.Send(Arg.Is<GetObjectNodeQuery>(query => query.DBRef.Number == 0), Arg.Any<CancellationToken>())
				.Returns(new AnyOptionalSharpObject(new AnySharpObject(roomZero)));
		}

		return await new MsspReportService(options, connections, mediator, serverData, listeners).BuildAsync();
	}

	private static IReadOnlyList<string>? Values(IReadOnlyList<MsspReportedVariable> report, string name)
		=> report.FirstOrDefault(variable => variable.Name == name)?.Values;

	[Test]
	public async Task TheServerReportsWhatItKnows()
	{
		var started = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
		var report = await BuildAsync(o => o with { Net = o.Net with { MudName = "Test Game", Port = 4000, SslPort = 4001, MudUrl = "https://example.com", Pueblo = true } }, started,
			listening: (4201, 4203));

		await Assert.That(Values(report, "NAME")).IsEquivalentTo(new[] { "Test Game" });
		await Assert.That(Values(report, "PLAYERS")).IsEquivalentTo(new[] { "0" });
		await Assert.That(Values(report, "UPTIME")).IsEquivalentTo(new[] { started.ToUnixTimeSeconds().ToString() });
		await Assert.That(Values(report, "PORT")).IsEquivalentTo(new[] { "4000" });
		await Assert.That(Values(report, "SSL")).IsEquivalentTo(new[] { "4001" });
		await Assert.That(Values(report, "WEBSITE")).IsEquivalentTo(new[] { "https://example.com" });
		await Assert.That(Values(report, "WEBSOCKET")).IsEquivalentTo(new[] { "wss://example.com/telnet" });
		await Assert.That(Values(report, "PUEBLO")).IsEquivalentTo(new[] { "1" });
		await Assert.That(Values(report, "CHARSET")).IsEquivalentTo(new[] { "ISO-8859-1", "UTF-8" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(Values(report, "GMCP")).IsEquivalentTo(new[] { "1" });
		await Assert.That(Values(report, "FAMILY")).IsEquivalentTo(new[] { "TinyMUD" });
	}

	[Test]
	public async Task NoTlsPortAndNoWebsiteAreLeftOut()
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { SslPort = 0, MudUrl = null } }, listening: (4201, 0));

		await Assert.That(Values(report, "SSL")).IsNull();
		await Assert.That(Values(report, "WEBSITE")).IsNull();
		await Assert.That(Values(report, "WEBSOCKET")).IsNull();
	}

	/// <summary>While <c>port</c> and <c>ssl_port</c> are 0 they report where the connection server listens.</summary>
	[Test]
	public async Task PortsOfZeroFollowTheConnectionServer()
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { Port = 0, SslPort = 0 } }, listening: (4000, 4443));

		await Assert.That(Values(report, "PORT")).IsEquivalentTo(new[] { "4000" });
		await Assert.That(Values(report, "SSL")).IsEquivalentTo(new[] { "4443" });
	}

	/// <summary>An <c>ssl_port</c> is not reported while the connection server opens no TLS listener.</summary>
	[Test]
	public async Task NoTlsListenerReportsNoTlsPortWhateverSslPortSays()
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { SslPort = 4203 } }, listening: (4201, 0));

		await Assert.That(Values(report, "SSL")).IsNull();
	}

	/// <summary>
	/// Before a connection server has said where it listens, a <c>port</c> of 0 reports its default and no TLS port is
	/// reported, since none is known to be open.
	/// </summary>
	[Test]
	public async Task BeforeTheConnectionServerReportsItsDefaultPortStandsIn()
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { Port = 0, SslPort = 4203 } });

		await Assert.That(Values(report, "PORT")).IsEquivalentTo(new[] { "4201" });
		await Assert.That(Values(report, "SSL")).IsNull();
	}

	[Test]
	[Arguments("http://mush.example.com:8080/wiki", "ws://mush.example.com:8080/telnet")]
	[Arguments("https://mush.example.com/", "wss://mush.example.com/telnet")]
	[Arguments("mush.example.com", null)]
	public async Task TheWebSocketIsTelnetAtTheWebsitesAddress(string website, string? expected)
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { MudUrl = website } });

		await Assert.That(Values(report, "WEBSOCKET")?.SingleOrDefault()).IsEqualTo(expected);
	}

	/// <summary>
	/// The settings follow the catalog's order with the server's variables, names it does not hold go
	/// last, and a server-reported name in the settings (written by hand, or by an older import) is
	/// ignored rather than reported twice.
	/// </summary>
	[Test]
	public async Task TheSettingsAreReportedInTheSpecificationsOrder()
	{
		var report = await BuildAsync(o => o with
		{
			Net = o.Net with { MudName = "Real Name" },
			Mssp = new MsspOptions(new Dictionary<string, string[]>
			{
				["custom thing"] = ["yes"],
				["genre"] = ["Fantasy"],
				["contact"] = ["staff@example.com"],
				["NAME"] = ["Spoofed"]
			})
		});

		var names = report.Select(variable => variable.Name).ToList();
		await Assert.That(Values(report, "NAME")).IsEquivalentTo(new[] { "Real Name" });
		await Assert.That(names.Count(name => name == "NAME")).IsEqualTo(1);
		await Assert.That(names.IndexOf("CONTACT")).IsLessThan(names.IndexOf("GENRE"));
		await Assert.That(names[^1]).IsEqualTo("CUSTOM THING");
	}

	[Test]
	public async Task CreatedIsTheYearTheWorldWasCreatedUntilOneIsSet()
	{
		var created = new DateTimeOffset(1997, 6, 1, 0, 0, 0, TimeSpan.Zero);

		var report = await BuildAsync(o => o, worldCreated: created);
		await Assert.That(Values(report, "CREATED")).IsEquivalentTo(new[] { "1997" });

		var set = await BuildAsync(o => o with { Mssp = new MsspOptions(new() { ["CREATED"] = ["1992"] }) }, worldCreated: created);
		await Assert.That(Values(set, "CREATED")).IsEquivalentTo(new[] { "1992" });
	}

	[Test]
	public async Task WikiIsThePortalsWikiUntilOneIsSet()
	{
		var report = await BuildAsync(o => o with { Net = o.Net with { MudUrl = "https://mush.example.com/" } });
		await Assert.That(Values(report, "WIKI")).IsEquivalentTo(new[] { "https://mush.example.com/wiki" });

		var set = await BuildAsync(o => o with
		{
			Net = o.Net with { MudUrl = "https://mush.example.com/" },
			Mssp = new MsspOptions(new() { ["WIKI"] = ["https://wiki.example.org/"] })
		});
		await Assert.That(Values(set, "WIKI")).IsEquivalentTo(new[] { "https://wiki.example.org/" });

		var none = await BuildAsync(o => o with { Net = o.Net with { MudUrl = null } });
		await Assert.That(Values(none, "WIKI")).IsNull();
	}

	[Test]
	public async Task IntermudAddsI3OnceTheGameHasJoined()
	{
		await Assert.That(Values(await BuildAsync(o => o), "INTERMUD")).IsNull();
		await Assert.That(Values(await BuildAsync(o => o, onIntermud: true), "INTERMUD")).IsEquivalentTo(new[] { "I3" });

		var withOthers = await BuildAsync(o => o with { Mssp = new MsspOptions(new() { ["INTERMUD"] = ["IMC2", "i3"] }) }, onIntermud: true);
		await Assert.That(Values(withOthers, "INTERMUD")).IsEquivalentTo(new[] { "IMC2", "i3" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);

		var imc = await BuildAsync(o => o with { Mssp = new MsspOptions(new() { ["INTERMUD"] = ["IMC2"] }) }, onIntermud: true);
		await Assert.That(Values(imc, "INTERMUD")).IsEquivalentTo(new[] { "IMC2", "I3" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task DescriptionIsReportedWhenSet()
	{
		await Assert.That(Values(await BuildAsync(o => o), "DESCRIPTION")).IsNull();

		var report = await BuildAsync(o => o with { Mssp = new MsspOptions(new() { ["description"] = ["A gothic horror MUSH."] }) });
		await Assert.That(Values(report, "DESCRIPTION")).IsEquivalentTo(new[] { "A gothic horror MUSH." });
	}
}
