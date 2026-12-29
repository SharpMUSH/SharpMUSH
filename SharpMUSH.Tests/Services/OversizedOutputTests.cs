using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.Tests.Services;

/// <summary>A line larger than the message bus takes is replaced by a notice, so its reader knows there was one.</summary>
public class OversizedOutputTests
{
	private const int Limit = 1000;

	[ClassDataSource<NatsTestServer>(Shared = SharedType.PerTestSession)]
	public required NatsTestServer NatsTestServer { get; init; }

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task OversizedLineOrPromptBecomesANotice(bool prompt)
	{
		var (notify, sent) = Notifier();
		var text = new string('x', Limit * 2);

		await (prompt ? notify.Prompt(1L, text, null) : notify.Notify(1L, text, null));

		await Assert.That(sent).Count().IsEqualTo(1);
		await Assert.That(sent[0]).IsEqualTo($"[GAME] Error: {ErrorMessages.Notifications.OutputTooLarge}");
	}

	[Test]
	public async Task LineThatFitsIsSentAsItIs()
	{
		var (notify, sent) = Notifier();

		await notify.Notify(1L, "fits", null);

		await Assert.That(sent).IsEquivalentTo(["fits"]);
	}

	/// <summary>The broker's own limit and the stream's are reported alike.</summary>
	[Test]
	[Arguments(16 * 1024, 64 * 1024)]
	[Arguments(6 * 1024 * 1024, 7 * 1024 * 1024)]
	public async Task BusReportsAMessageOverTheStreamOrBrokerLimit(int streamLimit, int size)
	{
		var id = Guid.NewGuid().ToString("N")[..12];
		await using var bus = await NatsJetStreamMessageBus.CreateAsync(new NatsOptions
		{
			Url = $"nats://localhost:{NatsTestServer.Instance.GetMappedPublicPort(4222)}",
			StreamName = "OVERSIZED-" + id,
			SubjectPrefix = "oversized." + id,
			MaxMsgSize = streamLimit,
			// Long enough that a busy test machine reports the size, not a timeout.
			PublishTimeout = TimeSpan.FromSeconds(30),
		}, NullLogger<NatsJetStreamMessageBus>.Instance);
		// Random text, which the bus cannot compress under the limit.
		var bytes = new byte[size];
		new Random(1).NextBytes(bytes);

		await Assert.That(async () => await bus.HandlePublish(new MarkupOutputMessage(1, Convert.ToBase64String(bytes))))
			.Throws<MessageTooLargeException>();
	}

	private static (NotifyService Notify, List<string> Sent) Notifier()
	{
		var sent = new List<string>();
		var bus = Substitute.For<IMessageBus>();
		Task Take(string markup)
		{
			if (markup.Length > Limit) throw new MessageTooLargeException("too large", new InvalidOperationException());
			sent.Add(MarkupTextSerializer.Deserialize(markup).ToPlainText());
			return Task.CompletedTask;
		}
		bus.HandlePublish(Arg.Any<MarkupOutputMessage>(), Arg.Any<CancellationToken>())
			.Returns(call => Take(call.Arg<MarkupOutputMessage>().Markup));
		bus.HandlePublish(Arg.Any<MarkupPromptMessage>(), Arg.Any<CancellationToken>())
			.Returns(call => Take(call.Arg<MarkupPromptMessage>().Markup));
		return (new NotifyService(bus, Substitute.For<IConnectionService>(), new LocalizationService(), Substitute.For<IRealityPolicy>()), sent);
	}
}
