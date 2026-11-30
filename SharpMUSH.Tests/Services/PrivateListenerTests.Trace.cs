using NSubstitute;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Tests.Services;

public partial class PrivateListenerTests
{
	/// <summary>What reached <paramref name="handle"/>, each delivery inside the connection's OutputPrefix and OutputSuffix.</summary>
	private static string[] Delivered(Pipeline pipeline, long handle) =>
	[
		.. pipeline.Bus.ReceivedCalls().SelectMany(call => call.GetArguments().OfType<MarkupOutputMessage>())
			.Where(message => message.Handle == handle)
			.Select(message => MarkupTextSerializer.Deserialize(message.Markup).ToPlainText())
	];

	/// <summary><c>dbg/puppet</c>: an object the watcher controls passes on what it hears, with no PUPPET flag set.</summary>
	[Test]
	public async Task ATracedObjectTheWatcherControlsRelaysWhatItHears()
	{
		var actor = await Player();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "TracedEar");
		await Admin($"@chown {thing}={actor.DbRef}");
		var pipeline = await Build(actor, actor.DbRef);
		var trace = new DebugTrace(await Node(actor.DbRef), verbose: false, puppet: true);
		trace.Track(1);

		using (DebugTrace.Begin(trace))
		{
			await pipeline.Parser.CommandParse(actor.Handle, Connections, MarkupText.Plain($"@pemit/silent {thing}=Heard7600"));
		}

		await Assert.That(Delivered(pipeline, 901)).Contains(line => line.Contains("> Heard7600"));
	}

	[Test]
	public async Task WithoutPuppetTheTraceRelaysNothing()
	{
		var actor = await Player();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "TracedDeaf");
		await Admin($"@chown {thing}={actor.DbRef}");
		var pipeline = await Build(actor, actor.DbRef);
		var trace = new DebugTrace(await Node(actor.DbRef), verbose: false, puppet: false);
		trace.Track(1);

		using (DebugTrace.Begin(trace))
		{
			await pipeline.Parser.CommandParse(actor.Handle, Connections, MarkupText.Plain($"@pemit/silent {thing}=Heard7601"));
		}

		await Assert.That(Delivered(pipeline, 901)).DoesNotContain(line => line.Contains("> Heard7601"));
	}

	[Test]
	public async Task ATracedObjectTheWatcherDoesNotControlRelaysNothing()
	{
		var actor = await Player();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "UntracedEar");
		var pipeline = await Build(actor, actor.DbRef);
		var trace = new DebugTrace(await Node(actor.DbRef), verbose: false, puppet: true);
		trace.Track(1);

		using (DebugTrace.Begin(trace))
		{
			await pipeline.Parser.CommandParse(actor.Handle, Connections, MarkupText.Plain($"@pemit/silent {thing}=Heard7602"));
		}

		await Assert.That(Delivered(pipeline, 901)).DoesNotContain(line => line.Contains("> Heard7602"));
	}
}
