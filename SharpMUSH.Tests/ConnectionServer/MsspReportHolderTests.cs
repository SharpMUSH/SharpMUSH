using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.SocketServer.Configuration;
using SharpMUSH.SocketServer.Services;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>The connection server answers the MSSP telnet option with the report the main process sent.</summary>
public class MsspReportHolderTests
{
	private static readonly ConnectionServerOptions Listening = new() { TelnetPort = 4000, TelnetSslPort = 4443 };

	[Test]
	public async Task TheTelnetOptionReportsWhatTheMainProcessSent()
	{
		var holder = new MsspReportHolder();
		await new MSSPReportConsumer(holder).HandleAsync(new MSSPReportMessage(
		[
			new MSSPVariable("NAME", ["Test Game"]),
			new MSSPVariable("CHARSET", ["ISO-8859-1", "UTF-8"])
		]));

		var variables = holder.Current.Variables;
		await Assert.That(variables["NAME"]).IsEquivalentTo(new[] { "Test Game" });
		await Assert.That(variables["CHARSET"]).IsEquivalentTo(new[] { "ISO-8859-1", "UTF-8" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task UntilAReportArrivesTheNameIsStillReported()
	{
		var holder = new MsspReportHolder();

		await Assert.That(holder.Current.Name).IsEqualTo("SharpMUSH");

		holder.Replace([]);
		await Assert.That(holder.Current.Name).IsEqualTo("SharpMUSH");
	}

	/// <summary>
	/// The first request can be answered before this server's consumer exists, and an unchanged report is
	/// not sent again, so the request is repeated until a report arrives, and then no more.
	/// </summary>
	[Test]
	public async Task TheReportIsAskedForAgainUntilOneArrives()
	{
		var holder = new MsspReportHolder();
		var settings = new OutputSettingsHolder();
		var bus = Substitute.For<IMessageBus>();
		var asked = 0;
		bus.Publish(Arg.Any<MSSPReportRequestMessage>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				if (Interlocked.Increment(ref asked) == 2)
				{
					holder.Replace([new MSSPVariable("NAME", ["Test Game"])]);
					settings.Replace(new OutputSettingsMessage(new Dictionary<string, string> { ["·"] = "-" }));
				}

				return Task.CompletedTask;
			});
		using var service = new MsspReportRequestService(bus, holder, settings, Listening, NullLogger<MsspReportRequestService>.Instance);

		await service.StartAsync(CancellationToken.None);
		await holder.Received.WaitAsync(TimeSpan.FromSeconds(10));
		await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
		await service.StopAsync(CancellationToken.None);

		await Assert.That(asked).IsEqualTo(2);
		await Assert.That(holder.Current.Variables["NAME"]).IsEquivalentTo(new[] { "Test Game" });
		await bus.Received(2).Publish(new TelnetListenersMessage(4000, 4443), Arg.Any<CancellationToken>());
	}

	/// <summary>A TelnetSslPort below 0 opens no TLS listener, so it is told as 0.</summary>
	[Test]
	public async Task NoTlsListenerIsToldAsZero()
	{
		var listeners = MsspReportRequestService.Listeners(new ConnectionServerOptions { TelnetPort = 23, TelnetSslPort = -1 });

		await Assert.That(listeners).IsEqualTo(new TelnetListenersMessage(23, 0));
	}

	/// <summary>Behind a port mapping, the public ports are the ones players reach.</summary>
	[Test]
	public async Task PublicPortsAreToldInsteadOfTheListeners()
	{
		var listeners = MsspReportRequestService.Listeners(new ConnectionServerOptions
		{
			TelnetPort = 4201, TelnetPublicPort = 31457, TelnetSslPort = 4203, TelnetSslPublicPort = 31458
		});

		await Assert.That(listeners).IsEqualTo(new TelnetListenersMessage(31457, 31458));
	}

	/// <summary>A TLS public port without a TLS listener reaches nothing, so no TLS port is told.</summary>
	[Test]
	public async Task ATlsPublicPortWithoutAListenerIsToldAsZero()
	{
		var listeners = MsspReportRequestService.Listeners(new ConnectionServerOptions { TelnetPort = 4201, TelnetSslPublicPort = 31458 });

		await Assert.That(listeners).IsEqualTo(new TelnetListenersMessage(4201, 0));
	}

	/// <summary>
	/// The settings and the report reach this server through consumers of their own, so the report arriving
	/// first does not stop the asking while the settings are still missed.
	/// </summary>
	[Test]
	public async Task TheSettingsAreAskedForUntilTheyArriveToo()
	{
		var holder = new MsspReportHolder();
		var settings = new OutputSettingsHolder();
		var bus = Substitute.For<IMessageBus>();
		var asked = 0;
		bus.Publish(Arg.Any<MSSPReportRequestMessage>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				var count = Interlocked.Increment(ref asked);
				if (count == 1) holder.Replace([new MSSPVariable("NAME", ["Test Game"])]);
				if (count == 2) settings.Replace(new OutputSettingsMessage(new Dictionary<string, string> { ["·"] = "-" }));
				return Task.CompletedTask;
			});
		using var service = new MsspReportRequestService(bus, holder, settings, Listening, NullLogger<MsspReportRequestService>.Instance);

		await service.StartAsync(CancellationToken.None);
		await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
		await service.StopAsync(CancellationToken.None);

		await Assert.That(asked).IsEqualTo(2);
		await Assert.That(settings.AsciiTranslations["·"]).IsEqualTo("-");
	}
}
