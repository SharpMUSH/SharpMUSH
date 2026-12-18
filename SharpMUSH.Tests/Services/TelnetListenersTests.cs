using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Services;

/// <summary>The game's <c>port</c> and <c>ssl_port</c> follow where the connection server listens.</summary>
public class TelnetListenersTests
{
	private static NetOptions Net(uint port, uint sslPort) =>
		SharpMUSHOptions.Default().Net with { Port = port, SslPort = sslPort };

	[Test]
	public async Task OnlyAChangeCountsAsOne()
	{
		var listeners = new TelnetListeners();

		await Assert.That(listeners.Record(4201, 0)).IsTrue();
		await Assert.That(listeners.Record(4201, 0)).IsFalse();
		await Assert.That(listeners.Record(4201, 4203)).IsTrue();
		await Assert.That(listeners.Listening).IsEqualTo((4201u, 4203u));
	}

	[Test]
	public async Task ANonZeroPortNamesTheOutsidePortOfAMapping()
	{
		var listeners = new TelnetListeners();
		listeners.Record(4201, 4203);

		await Assert.That(listeners.Advertised(Net(31457, 31458))).IsEqualTo(new AdvertisedTelnetPorts(31457, 31458));
		await Assert.That(listeners.Advertised(Net(0, 0))).IsEqualTo(new AdvertisedTelnetPorts(4201, 4203));
	}

	[Test]
	public async Task ClosingTheTlsListenerStopsAdvertisingIt()
	{
		var listeners = new TelnetListeners();
		listeners.Record(4201, 4203);
		listeners.Record(4201, 0);

		await Assert.That(listeners.Advertised(Net(0, 4203)).Tls).IsNull();
	}
}
