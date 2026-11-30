using System.Collections.Concurrent;
using System.Text;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Consumers;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// Pueblo and MXP are different dialects: Pueblo writes a command link as &lt;A XCH_CMD&gt; and MXP as
/// &lt;SEND HREF&gt;, and neither client understands the other's. So negotiating one must never report
/// the other — softcode that asks <c>pueblo()</c> and gets "1" for an MXP client writes it a tag it
/// cannot read.
/// </summary>
public class MarkupNegotiationConsumerTests
{
	private const long Handle = 1000077;

	private static async Task<ConnectionService> RegisteredAsync()
	{
		var service = new ConnectionService(Substitute.For<IPublisher>());
		await service.Register(Handle, "127.0.0.1", "localhost", "telnet",
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>());
		return service;
	}

	private static Task Mxp(ConnectionService service) =>
		new MxpNegotiatedConsumer(NullLogger<MxpNegotiatedConsumer>.Instance, service)
			.HandleAsync(new MxpNegotiatedMessage(Handle));

	private static Task Pueblo(ConnectionService service) =>
		new PuebloNegotiatedConsumer(NullLogger<PuebloNegotiatedConsumer>.Instance, service)
			.HandleAsync(new PuebloNegotiatedMessage(Handle, "PUEBLOCLIENT 2.50"));

	/// <summary>
	/// The handshake's start sequence ends with <c>&lt;xch_page clear=text&gt;</c>, but MUSHclient, BeipMU and
	/// SharpMUTerm ignore it, so a client that answered after it was shown the connect screen keeps that screen.
	/// Arriving at the login prompt again would show it a second time.
	/// </summary>
	[Test]
	public async Task Pueblo_DoesNotShowTheConnectScreenAgain()
	{
		var publisher = Substitute.For<IPublisher>();
		var service = new ConnectionService(publisher);
		await service.Register(Handle, "127.0.0.1", "localhost", "telnet",
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>());

		await Pueblo(service);

		await publisher.Received(1).Publish(
			Arg.Is<ConnectionStateChangeNotification>(n => n.NewState == IConnectionService.ConnectionState.Connected),
			Arg.Any<CancellationToken>());
		await Assert.That(service.Get(Handle)!.Metadata["PUEBLO"]).IsEqualTo("1");
	}

	/// <summary>
	/// The connect screen is evaluated when the connection registers, so a connection that was Pueblo from the
	/// start has to say so then: a connect message branching on <c>pueblo(%0)</c> is not evaluated again.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Registration_RecordsPuebloAnsweredBeforeIt(bool pueblo)
	{
		var service = new ConnectionService(Substitute.For<IPublisher>());
		var consumer = new ConnectionEstablishedConsumer(NullLogger<ConnectionEstablishedConsumer>.Instance, service,
			Substitute.For<SharpMUSH.Messaging.Abstractions.IMessageBus>());

		await consumer.HandleAsync(new ConnectionEstablishedMessage(Handle, "1.2.3.4", "host", "telnet",
			DateTimeOffset.UnixEpoch)
		{ Pueblo = pueblo });

		var metadata = service.Get(Handle)!.Metadata;
		await Assert.That(metadata.GetValueOrDefault("PUEBLO", "0")).IsEqualTo(pueblo ? "1" : "0");
		await Assert.That(metadata.GetValueOrDefault("OUTPUT_FORMAT", "ansi")).IsEqualTo(pueblo ? "pueblo" : "ansi");
	}

	[Test]
	public async Task Mxp_DoesNotClaimPueblo()
	{
		var service = await RegisteredAsync();

		await Mxp(service);

		var metadata = service.Get(Handle)!.Metadata;
		await Assert.That(metadata["OUTPUT_FORMAT"]).IsEqualTo("mxp");
		await Assert.That(metadata.GetValueOrDefault("PUEBLO", "0")).IsEqualTo("0")
			.Because("an MXP client cannot read <A XCH_CMD>, so pueblo() must not report it as a Pueblo client");
	}

	/// <summary>
	/// MUSHclient answers both by default, and the Pueblo start sequence it is sent makes it start a line only at
	/// <c>&lt;BR&gt;</c>, whichever it answered first.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task MxpAndPueblo_IsPueblo(bool puebloFirst)
	{
		var service = await RegisteredAsync();

		if (puebloFirst)
		{
			await Pueblo(service);
			await Mxp(service);
		}
		else
		{
			await Mxp(service);
			await Pueblo(service);
		}

		var metadata = service.Get(Handle)!.Metadata;
		await Assert.That(metadata["OUTPUT_FORMAT"]).IsEqualTo("pueblo")
			.Because("the socket server renders Pueblo for a client that answers both");
		await Assert.That(metadata["PUEBLO"]).IsEqualTo("1")
			.Because("the client did send the Pueblo handshake");
	}

	/// <summary>
	/// The two consumers run concurrently, so the Pueblo one decides from the value it writes rather than
	/// from one it read a moment earlier: a read, then a write, can put "pueblo" over an "mxp" that
	/// landed in between.
	/// </summary>
	[Test]
	public async Task TheFormatIsDecidedInTheWriteItself()
	{
		var service = await RegisteredAsync();
		var seen = new List<string?>();

		service.Update(Handle, "OUTPUT_FORMAT", current =>
		{
			seen.Add(current);
			return "mxp";
		});
		service.Update(Handle, "OUTPUT_FORMAT", current =>
		{
			seen.Add(current);
			return current == "mxp" ? "mxp" : "pueblo";
		});

		await Assert.That(seen).IsEquivalentTo(new string?[] { null, "mxp" })
			.Because("the change sees the value in place at the moment it writes");
		await Assert.That(service.Get(Handle)!.Metadata["OUTPUT_FORMAT"]).IsEqualTo("mxp");
	}

	[Test]
	[Arguments(OutputFormat.Ansi, OutputFormat.Pueblo, OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Ansi, OutputFormat.Mxp, OutputFormat.Mxp)]
	[Arguments(OutputFormat.Pueblo, OutputFormat.Mxp, OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Mxp, OutputFormat.Pueblo, OutputFormat.Pueblo)]
	public async Task SocketServerFormat_AgreesWithTheEngine(OutputFormat current, OutputFormat offered, OutputFormat expected)
	{
		await Assert.That(current.Negotiate(offered)).IsEqualTo(expected);
	}
}
