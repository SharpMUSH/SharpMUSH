using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <c>@hearformat</c>: a line somebody says, poses or emits, as the reader's own attribute writes it. The first half
/// evaluates real attributes; the second is where the notifier applies them.
/// </summary>
public class HearFormatTests : ServerTestBase
{
	private const string Line = "Ann waves.";

	private IHearFormatService Formats => WebAppFactoryArg.Services.GetRequiredService<IHearFormatService>();

	private Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
		=> TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);

	private async Task<TestIsolationHelpers.TestPlayer> Reader(string? format)
	{
		var reader = await Player("HearReader");
		if (format is not null) await Cmd($"&HEARFORMAT {reader.DbRef}={format}");
		return reader;
	}

	private ValueTask<FormattedLine> Hear(DBRef reader, DBRef? speaker = null,
		INotifyService.NotificationType type = INotifyService.NotificationType.Pose)
		=> Formats.FormatAsync(reader, MString.Plain(Line), speaker, type);

	[Test]
	public async Task AReaderWithoutOne_KeepsTheLine()
		=> await Assert.That(await Hear((await Reader(null)).DbRef) is None).IsTrue();

	[Test]
	[Arguments(INotifyService.NotificationType.Say, "\"")]
	[Arguments(INotifyService.NotificationType.NSPose, ":")]
	[Arguments(INotifyService.NotificationType.SemiPose, ";")]
	[Arguments(INotifyService.NotificationType.Emit, "|")]
	public async Task GetsTheTypeTheLineAndTheSpeaker(INotifyService.NotificationType type, string token)
	{
		var reader = await Reader("<%0> <%<type>> <%1> <%<default>> <%2> <%<speaker>> <%:> <%!>");
		var speaker = await Player("HearSpeaker");
		var objid = speaker.DbRef.ToString();

		var heard = await Hear(reader.DbRef, speaker.DbRef, type);

		await Assert.That((heard is MString text ? text : MString.Empty).ToPlainText())
			.IsEqualTo($"<{token}> <{token}> <{Line}> <{Line}> <{objid}> <{objid}> <{objid}> <#{reader.DbRef.Number}>");
	}

	/// <summary>A no-spoof line does not name its sender, so the reader's code is not told either.</summary>
	[Test]
	public async Task ALineWithNoSpeaker_NamesNobodyButTheReader()
	{
		var reader = await Reader("<%<speaker>> <%#>");

		await Assert.That(await Hear(reader.DbRef, null, INotifyService.NotificationType.NSEmit) is MString text
			? text.ToPlainText() : null).IsEqualTo($"<> <#{reader.DbRef.Number}>");
	}

	[Test]
	public async Task AnEmptyResult_ShowsTheReaderNothing()
		=> await Assert.That(await Hear((await Reader("if(0,x)")).DbRef) is Suppressed).IsTrue();

	[Test]
	[Arguments("get(#1/HEARFORMAT_MISSING/X)")]
	[Arguments("[nosuchfunction(%0)]")]
	public async Task CodeThatFails_KeepsTheLine(string code)
		=> await Assert.That(await Hear((await Reader(code)).DbRef) is None).IsTrue();

	[Test]
	public async Task AnAnnouncement_IsNotSpeech()
		=> await Assert.That(await Hear((await Reader("changed")).DbRef, null, INotifyService.NotificationType.Announce) is None).IsTrue();

	/// <summary>A reader's code that never ends costs the speaker no more than half the time left, and the reader keeps the line.</summary>
	[Test]
	public async Task CodeThatRunsTooLong_KeepsTheLineAndLeavesTheSpeakerTime()
	{
		var reader = await Reader("iter(lnum(100000),iter(lnum(100000),sha0(%i0%i1)))");
		using var budget = new ExecutionBudget(TimeSpan.FromSeconds(30));
		using var scope = budget.Enter();

		await Assert.That(await Hear(reader.DbRef) is None).IsTrue();
		await Assert.That(budget.IsExceeded).IsFalse();
	}

	private static readonly DBRef Listener = new(7301, 1);
	private const long Handle = 31;

	private static (NotifyService Service, IMessageBus Bus, IHearFormatService Format) Notifier(FormattedLine answer)
	{
		var connections = Substitute.For<IConnectionService>();
		var connection = new IConnectionService.ConnectionData(Handle, Listener, IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string> { ["ConnectionType"] = "telnet" });
		connections.Get(Handle).Returns(connection);
		connections.Get(Listener).Returns(_ => new[] { connection }.ToAsyncEnumerable());
		var bus = Substitute.For<IMessageBus>();
		var format = Substitute.For<IHearFormatService>();
		format.FormatAsync(default, null!, default, default).ReturnsForAnyArgs(answer);
		return (new NotifyService(bus, connections, Substitute.For<ILocalizationService>(), DisabledRealityPolicy.Instance,
			null, null, null, null, null, null, null, format), bus, format);
	}

	private static string[] Shown(IMessageBus bus)
		=> [.. bus.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MarkupOutputMessage>()
			.Select(message => MarkupString.MarkupTextSerializer.Deserialize(message.Markup).ToPlainText())];

	private static AnySharpObject Speaker => new TestObjectFactory().CreatePlayer(7302, "Ann");

	[Test]
	public async Task TheReaderIsShownTheirOwnVersion()
	{
		var (service, bus, _) = Notifier(MString.Plain("mine"));
		await service.Notify(Listener, MString.Plain(Line), Speaker, INotifyService.NotificationType.Pose);
		await Assert.That(Shown(bus)).IsEquivalentTo(["mine"]);
	}

	[Test]
	public async Task ASuppressedLineIsNotSent()
	{
		var (service, bus, _) = Notifier(new Suppressed());
		await service.Notify(Listener, MString.Plain(Line), Speaker, INotifyService.NotificationType.Pose);
		await Assert.That(Shown(bus)).IsEmpty();
	}

	[Test]
	public async Task NoFormat_SendsTheLine()
	{
		var (service, bus, _) = Notifier(new None());
		await service.Notify(Listener, MString.Plain(Line), Speaker, INotifyService.NotificationType.Pose);
		await Assert.That(Shown(bus)).IsEquivalentTo([Line]);
	}

	/// <summary>Channel lines and pages have formats of their own, already applied; a line from the game has no speaker.</summary>
	[Test]
	public async Task ChannelsPagesAndTheGamesOwnLines_AreLeftAlone()
	{
		var (service, bus, format) = Notifier(MString.Plain("mine"));
		foreach (var comm in new[] { CommOutput.Channel, CommOutput.Page })
			await service.NotifyContextAsync(new NotificationContext(Listener, null, []) { Comm = comm }, MString.Plain(Line), Speaker,
				INotifyService.NotificationType.Say);
		await service.Notify(Listener, MString.Plain(Line), null, INotifyService.NotificationType.Say);

		await Assert.That(Shown(bus)).IsEquivalentTo([Line, Line, Line]);
		await Assert.That(format.ReceivedCalls()).IsEmpty();
	}
}
