using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <see cref="ConfigConflictService"/>: what a tighter <c>@config</c> value finds already in the world. The world
/// is shared, so each test makes the largest offender of its kind (the report keeps the largest) and finds it by
/// its unique name rather than by a total.
/// </summary>
public class ConfigConflictServiceTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory Factory { get; init; }

	private T Get<T>() where T : notnull => Factory.Services.GetRequiredService<T>();
	private IMediator Mediator => Get<IMediator>();
	private IConfigConflictService Conflicts => Get<IConfigConflictService>();
	private SharpMUSHOptions Current => Get<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue;

	private const string NameLength = "PlayerNameLen";
	private const string NameSpaces = "PlayerNameSpaces";
	private const string AttributeCount = "MaxAttributesPerObj";
	private const string ValueLength = "MaxAttributeValueLength";
	private const string PageRetention = "PageLogRetentionDays";

	/// <summary>A unique name padded to <paramref name="length"/>, longer than any name a player could choose.</summary>
	private static string LongName(string prefix, int length)
		=> TestIsolationHelpers.GenerateUniqueName(prefix).PadRight(length, 'x');

	private async Task<SharpPlayer> God() => (await Get<IObjectStore>().GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();

	private async Task<DBRef> ObjId(DBRef dbref)
		=> (await Get<IObjectStore>().GetObjectNodeAsync(dbref)).Expect<AnySharpObject>().Object().DBRef;

	private static string Label(DBRef dbref, string name) => $"{name}(#{dbref.Number})";

	[Test]
	public async Task PlayerNameLength_FindsTheLongerNames()
	{
		var name = LongName("CfgLen", 99);
		var player = await TestIsolationHelpers.CreateNamedTestPlayerAsync(Factory.Services, Mediator, name);
		var proposed = Current with { Limit = Current.Limit with { PlayerNameLen = 98 } };

		var report = (await Conflicts.MeasureAsync(NameLength, proposed)).Expect<ConfigConflictReport>();

		await Assert.That(report.Kind).IsEqualTo(ConfigConflictKind.PlayerNameLength);
		await Assert.That(report.Option).IsEqualTo("player_name_len");
		await Assert.That(report.Value).IsEqualTo("98");
		await Assert.That(report.Examples).Contains(new ConfigConflictExample(Label(player, name), null, 99));
	}

	[Test]
	public async Task PlayerNameSpaces_FindsNamesWithASpace_OnlyWhenTurnedOff()
	{
		var name = LongName("Cfg Spaced", 99);
		var player = await TestIsolationHelpers.CreateNamedTestPlayerAsync(Factory.Services, Mediator, name);
		var off = Current with { Cosmetic = Current.Cosmetic with { PlayerNameSpaces = false } };
		var on = Current with { Cosmetic = Current.Cosmetic with { PlayerNameSpaces = true } };

		var found = (await Conflicts.MeasureAsync(NameSpaces, off)).Expect<ConfigConflictReport>();
		var allowed = (await Conflicts.MeasureAsync(NameSpaces, on)).Expect<ConfigConflictReport>();

		await Assert.That(found.Examples.Select(example => example.Object)).Contains(Label(player, name));
		await Assert.That(allowed.Total).IsEqualTo(0);
	}

	[Test]
	public async Task FindAsync_ReportsOnlyOptionsMadeTighter()
	{
		var name = LongName("CfgTight", 99);
		await TestIsolationHelpers.CreateNamedTestPlayerAsync(Factory.Services, Mediator, name);
		var loose = Current with { Limit = Current.Limit with { PlayerNameLen = 100 } };
		var tight = Current with { Limit = Current.Limit with { PlayerNameLen = 98 } };

		var raised = await Conflicts.FindAsync(tight, loose);
		var unchanged = await Conflicts.FindAsync(tight, tight);
		var lowered = await Conflicts.FindAsync(loose, tight);

		await Assert.That(raised).IsEmpty();
		await Assert.That(unchanged).IsEmpty();
		await Assert.That(lowered.Select(report => report.Path)).Contains("Limit.PlayerNameLen");
	}

	[Test]
	public async Task AttributesPerObject_FindsTheMostCrowdedObject()
	{
		var god = await God();
		var name = TestIsolationHelpers.GenerateUniqueName("CfgCrowd");
		var room = await ObjId(await Mediator.Send(new CreateRoomCommand(name, god)));
		var floor = Current with { Limit = Current.Limit with { MaxAttributesPerObj = 10 } };
		var busiest = (await Conflicts.MeasureAsync(AttributeCount, floor)).Expect<ConfigConflictReport>()
			.Examples.Select(example => example.Measure).DefaultIfEmpty(10).Max();

		for (var i = 0; i <= busiest; i++)
			await Mediator.Send(new SetAttributeCommand(room, [$"CROWD{i}"], MarkupText.Plain("x"), god));
		var count = await Mediator.Send(new Library.Queries.Database.GetAttributeCountQuery(room));
		var proposed = Current with { Limit = Current.Limit with { MaxAttributesPerObj = (uint)busiest } };

		var report = (await Conflicts.MeasureAsync(AttributeCount, proposed)).Expect<ConfigConflictReport>();

		await Assert.That(report.Examples).Contains(new ConfigConflictExample(Label(room, name), null, count));
	}

	[Test]
	public async Task AttributesPerObject_LeavesOutAnObjectWithManyAttribs()
	{
		var god = await God();
		var name = TestIsolationHelpers.GenerateUniqueName("CfgMany");
		var room = await ObjId(await Mediator.Send(new CreateRoomCommand(name, god)));
		var floor = Current with { Limit = Current.Limit with { MaxAttributesPerObj = 10 } };
		var busiest = (await Conflicts.MeasureAsync(AttributeCount, floor)).Expect<ConfigConflictReport>()
			.Examples.Select(example => example.Measure).DefaultIfEmpty(10).Max();

		for (var i = 0; i <= busiest; i++)
			await Mediator.Send(new SetAttributeCommand(room, [$"CROWD{i}"], MarkupText.Plain("x"), god));
		await Factory.CommandParser.CommandParse(1, Get<IConnectionService>(),
			MarkupText.Plain($"@power #{room.Number}=MANY_ATTRIBS"));
		var proposed = Current with { Limit = Current.Limit with { MaxAttributesPerObj = (uint)busiest } };

		var report = (await Conflicts.MeasureAsync(AttributeCount, proposed)).Expect<ConfigConflictReport>();

		await Assert.That(report.Examples.Select(example => example.Object)).DoesNotContain(Label(room, name));
	}

	[Test]
	public async Task AttributeValueLength_FindsTheLongValue()
	{
		var god = await God();
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(Factory.Services, Mediator, "CfgValue");
		var node = (await Get<IObjectStore>().GetObjectNodeAsync(player)).Expect<AnySharpObject>().Object();
		var limit = (int)Current.Limit.MaxAttributeValueLength;
		await Mediator.Send(new SetAttributeCommand(node.DBRef, ["LONG"], MarkupText.Plain(new string('y', limit)), god));
		var proposed = Current with { Limit = Current.Limit with { MaxAttributeValueLength = (uint)limit - 1 } };

		var report = (await Conflicts.MeasureAsync(ValueLength, proposed)).Expect<ConfigConflictReport>();

		await Assert.That(report.Examples).Contains(new ConfigConflictExample(Label(node.DBRef, node.Name), "LONG", limit));
	}

	[Test]
	public async Task WizardAttributeValueLength_IsTheLimitForAWizardsObjects()
	{
		var god = await God();
		var room = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("CfgWizValue"), god));
		var node = (await Get<IObjectStore>().GetObjectNodeAsync(room)).Expect<AnySharpObject>().Object();
		const int length = 300_000;
		await Mediator.Send(new SetAttributeCommand(node.DBRef, ["LONG"], MarkupText.Plain(new string('y', length)), god));
		var expected = new ConfigConflictExample(Label(node.DBRef, node.Name), "LONG", length);
		var lowered = Current with { Limit = Current.Limit with { MaxWizardAttributeValueLength = length - 1 } };

		var found = (await Conflicts.MeasureAsync("MaxWizardAttributeValueLength", lowered)).Expect<ConfigConflictReport>();
		var fits = (await Conflicts.MeasureAsync(ValueLength, Current)).Expect<ConfigConflictReport>();

		await Assert.That(found.Option).IsEqualTo("max_wizard_attribute_value_length");
		await Assert.That(found.Examples).Contains(expected);
		await Assert.That(fits.Examples).DoesNotContain(expected);
	}

	[Test]
	public async Task PageLogRetention_CountsThePagesThePurgeWouldDelete_AndNamesNoOne()
	{
		var now = new DateTimeOffset(2001, 2, 1, 0, 0, 0, TimeSpan.Zero);
		var service = new ConfigConflictService(Mediator, new FixedTime(now));
		var alice = await ObjId(await TestIsolationHelpers.CreateTestPlayerAsync(Factory.Services, Mediator, "CfgPageA"));
		var bob = await ObjId(await TestIsolationHelpers.CreateTestPlayerAsync(Factory.Services, Mediator, "CfgPageB"));
		var tenDays = Current with { Chat = Current.Chat with { PageLogRetentionDays = 10 } };
		var forever = Current with { Chat = Current.Chat with { PageLogRetentionDays = PageLogService.KeepForever } };
		var before = (await service.MeasureAsync(PageRetention, tenDays)).Expect<ConfigConflictReport>().Total;

		// Two copies of a page sent a month before "now", and one sent yesterday that ten days keeps.
		var id = Random.Shared.NextInt64(1L << 40, 1L << 50);
		await Mediator.Send(new RecordPageCommand(
			new SharpPage(id, alice, "Alice", [bob], ["Bob"], "say", "old", now.AddDays(-31)), [alice, bob]));
		await Mediator.Send(new RecordPageCommand(
			new SharpPage(id + 1, alice, "Alice", [bob], ["Bob"], "say", "new", now.AddDays(-1)), [alice, bob]));

		var report = (await service.MeasureAsync(PageRetention, tenDays)).Expect<ConfigConflictReport>();
		var kept = (await service.MeasureAsync(PageRetention, forever)).Expect<ConfigConflictReport>();
		var lowered = await service.FindAsync(forever, tenDays);

		await Assert.That(report.Total - before).IsEqualTo(2);
		await Assert.That(report.Examples).IsEmpty();
		await Assert.That(kept.Total).IsEqualTo(0);
		await Assert.That(lowered.Select(found => found.Path)).Contains("Chat.PageLogRetentionDays");
	}

	[Test]
	public async Task MeasureAsync_AnOptionItDoesNotCheck_IsNotFound()
	{
		var result = await Conflicts.MeasureAsync("MaxAliases", Current);

		await Assert.That(result is NotFound).IsTrue();
	}

	private sealed class FixedTime(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}
}
