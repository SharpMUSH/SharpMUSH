using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Consumers;
using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Tests.Server.Listings;

/// <summary>The ports a connection server reports become the game's read-only <c>port</c> and <c>ssl_port</c>.</summary>
public class TelnetListenersConsumerTests
{
	private sealed class Harness
	{
		public SharpMUSHOptions Stored = SharpMUSHOptions.Default() with
		{
			Net = SharpMUSHOptions.Default().Net with { Port = 4201, SslPort = 4203 }
		};

		public int Writes;
		public readonly TelnetListenersConsumer Consumer;

		public Harness()
		{
			var config = Substitute.For<IConfigOptionWriter>();
			config.UpdateAsync(Arg.Any<Func<SharpMUSHOptions, SharpMUSHOptions>>(), Arg.Any<CancellationToken>())
				.Returns(call =>
				{
					var updated = call.Arg<Func<SharpMUSHOptions, SharpMUSHOptions>>()(Stored);
					if (!ReferenceEquals(updated, Stored))
					{
						Writes++;
						Stored = updated;
					}

					return ValueTask.FromResult(Stored);
				});

			var wrapper = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
			wrapper.CurrentValue.Returns(_ => Stored);
			var intermud = new IntermudService(MemoryServerData.Create(), new MemorySecrets(), wrapper,
				Substitute.For<IConnectionService>(), Substitute.For<Mediator.IMediator>(), TimeProvider.System,
				NullLogger<IntermudService>.Instance);
			Consumer = new TelnetListenersConsumer(config, intermud);
		}
	}

	/// <summary>A game without a TLS listener stores ssl_port 0, so it stops advertising the 4203 it held.</summary>
	[Test]
	public async Task TheReportedPortsAreStored()
	{
		var harness = new Harness();

		await harness.Consumer.HandleAsync(new TelnetListenersMessage(31457, 0));

		await Assert.That(harness.Stored.Net.Port).IsEqualTo(31457u);
		await Assert.That(harness.Stored.Net.SslPort).IsEqualTo(0u);
	}

	/// <summary>The same ports again store nothing, so the options' readers are not told of a change.</summary>
	[Test]
	public async Task TheSamePortsAgainStoreNothing()
	{
		var harness = new Harness();

		await harness.Consumer.HandleAsync(new TelnetListenersMessage(4201, 4203));

		await Assert.That(harness.Writes).IsEqualTo(0);
	}
}
