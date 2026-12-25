using Mediator;
using NSubstitute;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Functions;

/// <summary><c>timeofday()</c>: a room's own time first, then the slot <c>engine/time-of-day</c>, then the real time.</summary>
public class TimeOfDayTests
{
	/// <summary>1 January 2026, 12:34 UTC.</summary>
	private const long Moment = 1767270840;

	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private async Task<string> Eval(string code)
		=> (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(code))).ToPlainText();

	/// <summary>A server two and a half hours ahead of UTC, at <see cref="Moment"/>.</summary>
	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Moment);
		public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("here", TimeSpan.FromHours(2.5), "here", "here");
	}

	/// <summary>The time in a room without an <c>ICTIME</c>, in a game where a package fills the slot with an attribute that gives <paramref name="gives"/>, or none does.</summary>
	private static async Task<(string Time, string? Asked)> InAsync(string? gives, long? seconds = null, bool gone = false)
	{
		var objects = new TestObjectFactory();
		var room = objects.CreateRoom(1, "Quay");
		AnySharpObject holder = objects.CreateThing(60, "Clock", room);
		var installed = new InstalledPackageRecord("days", "1.0.0", "https://example.org/repo", null, "abc", null, DateTimeOffset.UnixEpoch, 1)
		{
			Contributions = [new(TimeOfDayService.Slot, PackageSlotForm.Attribute, "clock", "SLOT`TIME")],
		};
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackagesAsync().Returns(Task.FromResult<IReadOnlyList<InstalledPackageRecord>>(gives is null ? [] : [installed]));
		registry.GetPackageRevisionAsync("days", 1).Returns(Task.FromResult<Found<PackageRevisionRecord>>(new PackageRevisionRecord(
			"days", 1, PackageRevisionKind.Install, "1.0.0", "abc",
			"""{"Version":"1.0.0","Objects":[{"Ref":"clock","Objid":"#60:1","Type":"THING","Relation":"Owned"}],"Attributes":[]}""", "{}", "{}", DateTimeOffset.UnixEpoch)));
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(ValueTask.FromResult<AnyOptionalSharpObject>(gone ? new None() : holder));
		var attributes = Substitute.For<IAttributeService>();
		attributes.GetAttributeAsync(Arg.Any<AnySharpObject>(), Arg.Any<AnySharpObject>(), TimeOfDayService.RoomAttribute, Arg.Any<IAttributeService.AttributeMode>(), Arg.Any<bool>())
			.Returns(ValueTask.FromResult<OptionalSharpAttributeOrError>(new None()));
		string? asked = null;
		attributes.EvaluateAttributeFunctionAsync(Arg.Any<IMUSHCodeParser>(), holder, holder, "SLOT`TIME", Arg.Any<Dictionary<string, CallState>>())
			.Returns(call =>
			{
				var given = call.ArgAt<Dictionary<string, CallState>>(4);
				asked = $"{given["0"].Message!.ToPlainText()} {given["1"].Message!.ToPlainText()}";
				return ValueTask.FromResult(MarkupText.Plain(gives!));
			});
		var time = await new TimeOfDayService(registry, mediator, attributes, new FixedClock())
			.InAsync(Substitute.For<IMUSHCodeParser>(), room, seconds is { } at ? DateTimeOffset.FromUnixTimeSeconds(at) : null);
		return ($"{time:HH\\:mm}", asked);
	}

	[Test]
	public async Task WithoutAPackageItIsTheRealTimeOnTheServer()
	{
		await Assert.That((await InAsync(null)).Time).IsEqualTo("15:04");
		await Assert.That((await InAsync(null, Moment + 10 * 3600)).Time).IsEqualTo("01:04").Because("a moment after midnight here");
	}

	[Test]
	[Arguments("22:30", "22:30")]
	[Arguments(" 6:05 ", "06:05")]
	[Arguments("", "15:04")]
	[Arguments("24:00", "15:04")]
	[Arguments("#-1 NO SUCH FUNCTION", "15:04")]
	public async Task APackageGivesTheTimeAndTheRealOneStandsInForAnythingElse(string gives, string time)
		=> await Assert.That((await InAsync(gives)).Time).IsEqualTo(time);

	[Test]
	public async Task ThePackageIsToldTheRoomAndTheMoment()
	{
		await Assert.That((await InAsync("22:30")).Asked).StartsWith("#1").And.EndsWith($" {Moment}");
		await Assert.That((await InAsync("22:30", 86400)).Asked).EndsWith(" 86400");
	}

	[Test]
	public async Task APackageWhoseObjectIsGoneGivesNoTime()
		=> await Assert.That((await InAsync("22:30", gone: true)).Time).IsEqualTo("15:04");

	/// <summary>A room's own time, or its parent's, comes first and does not follow the moment asked about.</summary>
	[Test]
	public async Task ARoomMayHaveATimeOfItsOwn()
	{
		var room = (await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("ClockRoom")})")).Split(' ')[0];
		var parent = (await Eval($"dig({TestIsolationHelpers.GenerateUniqueName("ClockParent")})")).Split(' ')[0];
		var real = $"{TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(Moment), TimeZoneInfo.Local):HH\\:mm}";

		await Assert.That(await Eval($"timeofday({room},{Moment})")).IsEqualTo(real);
		await Eval($"parent({room},{parent})");
		await Eval($"attrib_set({parent}/ICTIME,7:15)");
		await Assert.That(await Eval($"timeofday({room},{Moment})")).IsEqualTo("07:15");
		await Eval($"attrib_set({room}/ICTIME,22:30)");
		await Assert.That(await Eval($"timeofday({room})")).IsEqualTo("22:30");
		await Eval($"attrib_set({room}/ICTIME,late)");
		await Assert.That(await Eval($"timeofday({room},{Moment})")).IsEqualTo(real).Because("'late' is not a time");
	}

	[Test]
	public async Task OnlyARoomAndAMomentAreTaken()
	{
		await Assert.That(await Eval("timeofday()")).Matches("^[0-2][0-9]:[0-5][0-9]$");
		await Assert.That(await Eval("timeofday(#1)")).IsEqualTo("#-1 NOT A ROOM");
		await Assert.That(await Eval($"timeofday(#0,soon)")).IsEqualTo(await Eval("timefmt($H,soon)"));
	}
}
