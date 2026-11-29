using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.DebugCapture;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// The portal's debug capture guide: what it turns on, that DEBUG output reaches the staff member through
/// DEBUGFORWARDLIST, and that every way a capture ends puts each flag and attribute back as it was.
/// </summary>
/// <remarks>
/// Each test builds its own service on a clock it moves by hand. They run one at a time because the record of what to
/// put back after a restart is one piece of server data, which a second service would overwrite.
/// </remarks>
[NotInParallel(nameof(DebugCaptureServiceTests))]
public class DebugCaptureServiceTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IMediator Mediator => Services.GetRequiredService<IMediator>();
	private IConnectionService ConnectionService => Services.GetRequiredService<IConnectionService>();
	private IPackageRegistryService Registry => Services.GetRequiredService<IPackageRegistryService>();
	private IMUSHCodeParser GodParser => WebAppFactoryArg.CommandParser;

	private sealed class ManualClock(DateTimeOffset start) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = start;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private DebugCaptureService Service(TimeProvider clock, CommandOutputCapture? watch = null) => new(
		Mediator,
		Services.GetRequiredService<IAttributeService>(),
		Services.GetRequiredService<IPermissionService>(),
		Registry,
		watch ?? new CommandOutputCapture(),
		Services.GetRequiredService<IExpandedObjectDataService>(),
		Services.GetRequiredService<IAuditLog>(),
		clock,
		NullLogger<DebugCaptureService>.Instance);

	private async Task<string> God(string expression)
		=> (await GodParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	private async Task<string> Objid(DBRef dbref) => await God($"[objid(#{dbref.Number})]");

	private async Task GodRuns(string command)
		=> await GodParser.CommandParse(1, ConnectionService, MarkupText.Plain(command));

	private async Task<SharpPlayer> PlayerAsync(DBRef dbref)
		=> await Mediator.Send(new GetObjectNodeQuery(dbref)) is AnySharpObject and SharpPlayer player
			? player
			: throw new InvalidOperationException($"{dbref} is not a player");

	/// <summary>A package with one thing, owned by an author who is not the staff member, so its DEBUG output reaches
	/// the staff member only through DEBUGFORWARDLIST.</summary>
	private async Task<(string PackageId, string Objid, TestIsolationHelpers.TestPlayer Author)> PackageAsync(string prefix)
	{
		var author = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, prefix + "Au");
		var name = TestIsolationHelpers.GenerateUniqueName(prefix + "Bot");
		await WebAppFactoryArg.CommandParserFor(author.DbRef, author.Handle)
			.CommandParse(author.Handle, ConnectionService, MarkupText.Plain($"@create {name}"));
		var objid = await God($"[objid(lsearch(all,name,{name}))]");
		var packageId = TestIsolationHelpers.GenerateUniqueName(prefix.ToLowerInvariant() + "-pkg");
		await Registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(packageId, "1.0.0", "test", null, "", null,
			DateTimeOffset.UnixEpoch, 1));
		await Registry.UpsertPackageObjectAsync(new PackageObjectRecord(packageId, "bot", objid, "thing"));
		return (packageId, objid, author);
	}

	private static StartDebugCaptureRequest Request(string packageId, string objid, bool hearing = false)
		=> new(packageId, [objid], Debug: true, Verbose: true, Hearing: hearing);

	[Test]
	public async Task Start_TurnsOnDebugAndVerbose_AndSendsTheOutputToTheStaffMember()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcOut");
		var (packageId, objid, _) = await PackageAsync("DcOut");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));

		var started = (await service.StartAsync(await PlayerAsync(staff.DbRef), Request(packageId, objid))).Expect<DebugCaptureDto>();

		await Assert.That(started.Objects.Single().Changes).IsEquivalentTo(["DEBUG", "VERBOSE", "DEBUGFORWARDLIST"]);
		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)]")).IsEqualTo("11");
		await Assert.That(await God($"[get({objid}/DEBUGFORWARDLIST)]")).IsEqualTo(await Objid(staff.DbRef));

		var marker = Random.Shared.Next(100000, 999999);
		await GodRuns($"@force/inline/noeval {objid}=think [add({marker},1)]");
		// The VERBOSE line names the command; the DEBUG line shows the expression with its result.
		await WebAppFactoryArg.Notifications.WaitForAsync(staff.DbRef, $"add({marker},1)] => {marker + 1}", TimeSpan.FromSeconds(10));

		await service.FinishAsync(await PlayerAsync(staff.DbRef), started.Id);
	}

	[Test]
	public async Task Finish_PutsBackAnObjectThatHadNothingSet()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcBack");
		var (packageId, objid, _) = await PackageAsync("DcBack");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(staff.DbRef);
		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();

		var finished = (await service.FinishAsync(player, started.Id)).Expect<DebugCaptureDto>();

		await Assert.That(finished.Finished).IsTrue();
		await Assert.That(finished.Problems).IsEmpty();
		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)][hasattr({objid},DEBUGFORWARDLIST)]"))
			.IsEqualTo("000");
	}

	[Test]
	public async Task Finish_LeavesWhatWasAlreadySet_AndPutsBackAnExistingList()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcKeep");
		var (packageId, objid, author) = await PackageAsync("DcKeep");
		await GodRuns($"@set {objid}=DEBUG");
		var authorObjid = await Objid(author.DbRef);
		// A thing does not control its owner; the owner lets their own objects forward to them.
		await WebAppFactoryArg.CommandParserFor(author.DbRef, author.Handle)
			.CommandParse(author.Handle, ConnectionService, MarkupText.Plain("@lock/forward me=$me"));
		await GodRuns($"&DEBUGFORWARDLIST {objid}={authorObjid}");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(staff.DbRef);

		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();
		await Assert.That(started.Objects.Single().Changes).IsEquivalentTo(["VERBOSE", "DEBUGFORWARDLIST"]);
		await Assert.That(await God($"[get({objid}/DEBUGFORWARDLIST)]")).IsEqualTo($"{authorObjid} {await Objid(staff.DbRef)}");

		await service.FinishAsync(player, started.Id);

		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)]")).IsEqualTo("10");
		await Assert.That(await God($"[get({objid}/DEBUGFORWARDLIST)]")).IsEqualTo(authorObjid);
	}

	[Test]
	public async Task Hearing_SetsAudibleAndForwardList_OnlyWhenTheThingMayForward()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcHear");
		var (packageId, objid, _) = await PackageAsync("DcHear");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(staff.DbRef);

		var refused = (await service.ListObjectsAsync(player, packageId)).Expect<IReadOnlyList<DebugCaptureObjectDto>>();
		await Assert.That(refused.Single().CanForwardHearing).IsFalse()
			.Because("the thing neither controls the staff member nor passes their @lock/forward");

		await WebAppFactoryArg.CommandParserFor(staff.DbRef, staff.Handle)
			.CommandParse(staff.Handle, ConnectionService, MarkupText.Plain($"@lock/forward me={objid}"));
		var allowed = (await service.ListObjectsAsync(player, packageId)).Expect<IReadOnlyList<DebugCaptureObjectDto>>();
		await Assert.That(allowed.Single().CanForwardHearing).IsTrue();

		var started = (await service.StartAsync(player, Request(packageId, objid, hearing: true))).Expect<DebugCaptureDto>();
		await Assert.That(started.Objects.Single().Changes).Contains("AUDIBLE").And.Contains("FORWARDLIST");
		await Assert.That(await God($"[hasflag({objid},AUDIBLE)][get({objid}/FORWARDLIST)]")).IsEqualTo($"1{await Objid(staff.DbRef)}");

		await service.FinishAsync(player, started.Id);
		await Assert.That(await God($"[hasflag({objid},AUDIBLE)][hasattr({objid},FORWARDLIST)]")).IsEqualTo("00");
	}

	[Test]
	public async Task ARoom_NeverGetsAudible()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcRoom");
		var room = await God($"[objid(dig({TestIsolationHelpers.GenerateUniqueName("DcRoom")}))]");
		var packageId = TestIsolationHelpers.GenerateUniqueName("dcroom-pkg");
		await Registry.UpsertInstalledPackageAsync(new InstalledPackageRecord(packageId, "1.0.0", "test", null, "", null,
			DateTimeOffset.UnixEpoch, 1));
		await Registry.UpsertPackageObjectAsync(new PackageObjectRecord(packageId, "room", room, "room"));
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(staff.DbRef);

		var started = (await service.StartAsync(player, Request(packageId, room, hearing: true))).Expect<DebugCaptureDto>();

		await Assert.That(started.Objects.Single().Changes).DoesNotContain("AUDIBLE");
		await Assert.That(await God($"[hasflag({room},AUDIBLE)]")).IsEqualTo("0");
		await service.FinishAsync(player, started.Id);
	}

	[Test]
	public async Task ACaptureNobodyAsksAbout_IsPutBackByTheSweep()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcIdle");
		var (packageId, objid, _) = await PackageAsync("DcIdle");
		var clock = new ManualClock(DateTimeOffset.UnixEpoch);
		var service = Service(clock);
		var player = await PlayerAsync(staff.DbRef);
		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();

		clock.Now += DebugCaptureLimits.Idle - TimeSpan.FromSeconds(1);
		await service.SweepAsync();
		await Assert.That(await God($"[hasflag({objid},DEBUG)]")).IsEqualTo("1").Because("it was asked about recently enough");

		clock.Now += TimeSpan.FromSeconds(2);
		await service.SweepAsync();

		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasattr({objid},DEBUGFORWARDLIST)]")).IsEqualTo("00");
		await Assert.That((await service.GetAsync(player, started.Id, 0)).Expect<DebugCaptureDto>().Finished).IsTrue();
	}

	[Test]
	public async Task ACaptureStillWatched_StopsAtItsTimeLimit()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcLong");
		var (packageId, objid, _) = await PackageAsync("DcLong");
		var clock = new ManualClock(DateTimeOffset.UnixEpoch);
		var service = Service(clock);
		var player = await PlayerAsync(staff.DbRef);
		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();

		for (var elapsed = TimeSpan.Zero; elapsed <= DebugCaptureLimits.Longest; elapsed += TimeSpan.FromSeconds(30))
		{
			clock.Now = DateTimeOffset.UnixEpoch + elapsed;
			await service.GetAsync(player, started.Id, 0);
			await service.SweepAsync();
		}

		await Assert.That(await God($"[hasflag({objid},VERBOSE)]")).IsEqualTo("0");
	}

	[Test]
	public async Task ACaptureARestartCutShort_IsPutBackAtTheNextStart()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcBoot");
		var (packageId, objid, _) = await PackageAsync("DcBoot");
		await Service(new ManualClock(DateTimeOffset.UnixEpoch))
			.StartAsync(await PlayerAsync(staff.DbRef), Request(packageId, objid));

		// A new service is what the server has after a restart: it knows nothing of the capture but what was written down.
		await Service(new ManualClock(DateTimeOffset.UnixEpoch)).RestoreLeftoversAsync();

		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)][hasattr({objid},DEBUGFORWARDLIST)]"))
			.IsEqualTo("000");
	}

	[Test]
	public async Task AStartBeforeTheRestartRestore_KeepsTheRecordOfTheCaptureCutShort()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcRace");
		var other = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcRaceB");
		var (packageId, objid, _) = await PackageAsync("DcRace");
		var (otherPackage, otherObjid, _) = await PackageAsync("DcRaceO");
		await Service(new ManualClock(DateTimeOffset.UnixEpoch))
			.StartAsync(await PlayerAsync(staff.DbRef), Request(packageId, objid));

		// After the restart, a capture starts and finishes before the leftovers are put back.
		var restarted = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var otherPlayer = await PlayerAsync(other.DbRef);
		var started = (await restarted.StartAsync(otherPlayer, Request(otherPackage, otherObjid))).Expect<DebugCaptureDto>();
		await restarted.FinishAsync(otherPlayer, started.Id);
		await restarted.RestoreLeftoversAsync();

		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)][hasattr({objid},DEBUGFORWARDLIST)]"))
			.IsEqualTo("000");
	}

	[Test]
	public async Task AListChangedDuringTheCapture_IsLeftAsItIs()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcEdit");
		var (packageId, objid, author) = await PackageAsync("DcEdit");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(staff.DbRef);
		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();
		var authorObjid = await Objid(author.DbRef);
		await WebAppFactoryArg.CommandParserFor(author.DbRef, author.Handle)
			.CommandParse(author.Handle, ConnectionService, MarkupText.Plain("@lock/forward me=$me"));
		await GodRuns($"&DEBUGFORWARDLIST {objid}={authorObjid}");

		var finished = (await service.FinishAsync(player, started.Id)).Expect<DebugCaptureDto>();

		await Assert.That(finished.Problems.Single()).Contains("was changed during the capture");
		await Assert.That(await God($"[get({objid}/DEBUGFORWARDLIST)]")).IsEqualTo(authorObjid);
		await Assert.That(await God($"[hasflag({objid},DEBUG)][hasflag({objid},VERBOSE)]")).IsEqualTo("00");
	}

	[Test]
	public async Task TheOwner_GetsNoForwardList_SinceDebugOutputReachesThemAlready()
	{
		var (packageId, objid, author) = await PackageAsync("DcOwn");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var player = await PlayerAsync(author.DbRef);

		var started = (await service.StartAsync(player, Request(packageId, objid))).Expect<DebugCaptureDto>();

		await Assert.That(started.Objects.Single().Changes).IsEquivalentTo(["DEBUG", "VERBOSE"]);
		await Assert.That(await God($"[hasattr({objid},DEBUGFORWARDLIST)]")).IsEqualTo("0");
		await service.FinishAsync(player, started.Id);
	}

	[Test]
	public async Task AnObjectInSomeoneElsesCapture_IsRefused()
	{
		var first = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcBusyA");
		var second = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcBusyB");
		var (packageId, objid, _) = await PackageAsync("DcBusy");
		var service = Service(new ManualClock(DateTimeOffset.UnixEpoch));
		var started = (await service.StartAsync(await PlayerAsync(first.DbRef), Request(packageId, objid))).Expect<DebugCaptureDto>();

		var refused = await service.StartAsync(await PlayerAsync(second.DbRef), Request(packageId, objid));

		await Assert.That(refused is DebugCaptureBusy).IsTrue();
		await service.FinishAsync(await PlayerAsync(first.DbRef), started.Id);
	}

	[Test]
	public async Task AnObjectFromAnotherPackage_IsRefused()
	{
		var staff = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, "DcOther");
		var (packageId, _, _) = await PackageAsync("DcOther");
		var (_, stranger, _) = await PackageAsync("DcOther2");

		var refused = await Service(new ManualClock(DateTimeOffset.UnixEpoch))
			.StartAsync(await PlayerAsync(staff.DbRef), Request(packageId, stranger));

		await Assert.That(refused is Error<string>).IsTrue();
		await Assert.That(await God($"[hasflag({stranger},DEBUG)]")).IsEqualTo("0");
	}

	[Test]
	public async Task TheWatch_KeepsWhatTheCharacterIsTold_UntilItStops()
	{
		var watch = new CommandOutputCapture();
		var transcript = new CommandTranscript(1024);

		using (watch.Watch(42, transcript))
		{
			await Assert.That(watch.Captures(42)).IsTrue();
			watch.Offer(42, "kept");
			watch.Offer(43, "someone else's");
		}

		watch.Offer(42, "after it stopped");
		await Assert.That(transcript.Lines).IsEquivalentTo(["kept"]);
		await Assert.That(watch.Captures(42)).IsFalse();
	}
}
