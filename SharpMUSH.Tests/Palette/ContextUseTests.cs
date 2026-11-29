using NSubstitute;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Palette;

/// <summary>
/// A typed line that runs a <c>$</c>-command pushes its system, and raises <c>PLAYER`CONTEXT</c> only when that
/// changes the stack: a new system, or one that was not on top. Typing the same command again refreshes it quietly.
/// </summary>
public class ContextUseTests
{
	private static readonly DBRef Bboards = new(7001, 1);
	private static readonly DBRef Jobs = new(7002, 1);

	private sealed class Systems : ISystemNames
	{
		public ValueTask<string> SystemOfAsync(DBRef obj, CancellationToken cancellationToken = default) =>
			ValueTask.FromResult(obj.Number == Bboards.Number ? "bboards" : "jobs");
	}

	private static (ContextUse Use, IEventService Events, AnySharpObject Player) Build()
	{
		var events = Substitute.For<IEventService>();
		var use = new ContextUse(new ContextStack(), new Systems(), new Lazy<IEventService>(() => events));
		var player = new TestObjectFactory().CreatePlayer(7000, "ContextUser");
		return (use, events, player);
	}

	[Test]
	public async ValueTask ANewSystem_RaisesTheEvent_AndTheSameOneAgainDoesNot()
	{
		var (use, events, player) = Build();
		var objid = player.Object().DBRef.ToString();

		await use.RecordAsync(player, [Bboards]);
		await use.RecordAsync(player, [Bboards]);

		await events.Received(1).TriggerEventAsync(SharpEvents.PlayerContext, player.Object().DBRef, objid, "use", "bboards");
	}

	[Test]
	public async ValueTask ASystemThatSankComingBackToTheTop_RaisesTheEvent()
	{
		var (use, events, player) = Build();

		await use.RecordAsync(player, [Bboards]);
		await use.RecordAsync(player, [Jobs]);
		await use.RecordAsync(player, [Bboards]);

		await events.Received(2).TriggerEventAsync(SharpEvents.PlayerContext, Arg.Any<DBRef?>(),
			Arg.Any<string>(), "use", "bboards");
		await events.Received(1).TriggerEventAsync(SharpEvents.PlayerContext, Arg.Any<DBRef?>(),
			Arg.Any<string>(), "use", "jobs");
	}

	[Test]
	public async ValueTask WithoutAnEventService_ItOnlyPushes()
	{
		var stack = new ContextStack();
		var use = new ContextUse(stack, new Systems());
		var player = new TestObjectFactory().CreatePlayer(7003, "QuietUser");

		await use.RecordAsync(player, [Jobs]);

		await Assert.That(stack.Read(player.Object().DBRef).Select(context => context.Name)).Contains("jobs");
	}
}
