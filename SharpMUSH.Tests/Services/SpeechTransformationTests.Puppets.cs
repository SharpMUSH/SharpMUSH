using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

public partial class SpeechTransformationTests
{
	[Test]
	[Arguments("puppet", false, false, false)]
	[Arguments("puppet", true, false, false)]
	[Arguments("puppet", false, true, false)]
	[Arguments("puppet", true, true, false)]
	[Arguments("owner", false, false, false)]
	[Arguments("owner", true, false, false)]
	[Arguments("puppet", true, false, true)]
	[Arguments("owner", true, false, true)]
	public async Task PuppetRelayUsesEffectiveFlagsAfterItsOwnPrefix(string flagSource, bool paranoid, bool self, bool noSpoof)
	{
		var owner = await Player();
		var speaker = self ? owner : await Player();
		var puppet = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "HeaderPuppet");
		await Admin($"@chown {puppet}={owner.DbRef}");
		await Flag(puppet, "PUPPET");
		var flagged = flagSource == "puppet" ? puppet : owner.DbRef;
		await Flag(flagged, "NOSPOOF");
		if (paranoid) await Flag(flagged, "PARANOID");
		var pipeline = await NotificationPipeline(owner.DbRef);
		var node = await Node(puppet);
		await pipeline.Notify.NotifyWithContextAsync(new NotificationContext(puppet, (await node.Where()).Object().DBRef, []),
			MarkupText.Plain("hello"), await Node(speaker.DbRef), noSpoof ? INotifyService.NotificationType.NSPrivateEmit : INotifyService.NotificationType.PrivateEmit);
		var header = noSpoof || self && !paranoid ? "" : paranoid ? $"[{speaker.Name}(#{speaker.DbRef.Number})] " : $"[{speaker.Name}:] ";
		await Assert.That(string.Join("|", Output(pipeline.Bus))).IsEqualTo($"{node.Object().Name}> {header}hello");
	}

	/// <summary>
	/// A puppet's relay always starts "Name> " (PennMUSH <c>notify.c:1405-1420</c>); <c>@prefix</c> is
	/// only for AUDIBLE propagation (<c>make_prefix_str</c>, <c>notify.c:604-625</c>).
	/// </summary>
	[Test]
	public async Task PuppetRelayIgnoresThePuppetsPrefix()
	{
		var owner = await Player();
		var speaker = await Player();
		var puppet = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "PrefixPuppet");
		await Admin($"@chown {puppet}={owner.DbRef}");
		await Flag(puppet, "PUPPET");
		await Admin($"@prefix {puppet}=Ears:");
		var pipeline = await NotificationPipeline(owner.DbRef);
		var node = await Node(puppet);
		await pipeline.Notify.NotifyWithContextAsync(new NotificationContext(puppet, (await node.Where()).Object().DBRef, []),
			MarkupText.Plain("hello"), await Node(speaker.DbRef), INotifyService.NotificationType.PrivateEmit);
		await Assert.That(string.Join("|", Output(pipeline.Bus))).IsEqualTo($"{node.Object().Name}> hello");
	}

	[Test]
	public async Task ParanoidHeaderNamesTheActualOwnerOfAThingSpeaker()
	{
		var owner = await Player();
		var recipient = await Player();
		var speaker = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "OwnedSpeaker");
		await Admin($"@chown {speaker}={owner.DbRef}");
		await Flag(recipient.DbRef, "NOSPOOF");
		await Flag(recipient.DbRef, "PARANOID");
		var node = await Node(speaker);
		var pipeline = await NotificationPipeline(recipient.DbRef);
		await pipeline.Notify.Notify(recipient.DbRef, "hello", node, INotifyService.NotificationType.Emit);
		await Assert.That(string.Join("|", Output(pipeline.Bus))).IsEqualTo($"[{owner.Name}(#{owner.DbRef.Number})'s {node.Object().Name}(#{speaker.Number})] hello");
	}

	/// <summary>
	/// What the server tells a puppet directly (command output, Huh?, a refusal) reaches its owner as
	/// "Name> ...", as PennMUSH's notify() does (<c>notify.c:1405-1440</c>), unless the two share a room.
	/// </summary>
	[Test]
	[Arguments(false, false, true)]
	[Arguments(true, false, false)]
	[Arguments(true, true, true)]
	public async Task PuppetRelaysWhatTheServerTellsIt(bool sameRoom, bool verbose, bool relayed)
	{
		var owner = await Player();
		var puppet = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "AnnouncePuppet");
		await Admin($"@chown {puppet}={owner.DbRef}");
		await Flag(puppet, "PUPPET");
		if (verbose) await Flag(puppet, "VERBOSE");
		var ownerRoom = await Room(owner);
		await Admin($"@tel {puppet}={(sameRoom ? ownerRoom : await Room())}");
		var pipeline = await NotificationPipeline(owner.DbRef);
		var node = await Node(puppet);
		var message = TestIsolationHelpers.GenerateUniqueName("Huh");
		await pipeline.Notify.NotifyWithContextAsync(new NotificationContext(puppet, (await node.Where()).Object().DBRef, []),
			MarkupText.Plain(message), node, INotifyService.NotificationType.Announce);
		await Assert.That(string.Join("|", Output(pipeline.Bus))).IsEqualTo(relayed ? $"{node.Object().Name}> {message}" : "");
	}

	/// <summary>
	/// A whisper reaches the owner even when the puppet is in the owner's room (PennMUSH's
	/// <c>notify_must_puppet</c>, <c>speech.c:454</c>); a plain say there does not.
	/// </summary>
	[Test]
	[Arguments(true, true)]
	[Arguments(false, false)]
	public async Task MustPuppetRelaysInTheOwnersRoom(bool mustPuppet, bool relayed)
	{
		var owner = await Player();
		var puppet = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "WhisperPuppet");
		await Admin($"@chown {puppet}={owner.DbRef}");
		await Flag(puppet, "PUPPET");
		var room = await Room(owner);
		await Admin($"@tel {puppet}={room}");
		var pipeline = await NotificationPipeline(owner.DbRef);
		var node = await Node(puppet);
		var message = TestIsolationHelpers.GenerateUniqueName("Whisper");
		await pipeline.Notify.NotifyWithContextAsync(new NotificationContext(puppet, room, []) { MustPuppet = mustPuppet },
			MarkupText.Plain(message), await Node(owner.DbRef), INotifyService.NotificationType.Say);
		await Assert.That(string.Join("|", Output(pipeline.Bus))).IsEqualTo(relayed ? $"{node.Object().Name}> {message}" : "");
	}
}
