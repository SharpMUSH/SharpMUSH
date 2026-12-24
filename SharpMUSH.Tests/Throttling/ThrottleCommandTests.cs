using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Tests.Throttling;

/// <summary><c>@throttle</c>, <c>@role/limit</c> and <c>throttle()</c> in a running game.</summary>
public class ThrottleCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory Factory { get; init; }

	private IConnectionService Connections => Factory.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => Factory.Services.GetRequiredService<IMediator>();

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix)
		=> await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Factory.Services, Mediator, Connections, prefix);

	private async Task<string> Run(string command, long handle = 1)
		=> (await Factory.CommandParser.CommandParse(handle, Connections, MarkupText.Plain(command))).Message.ToPlainText();

	private async Task<string> Read(string expression)
		=> (await Factory.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	private async Task<string> ThinkAs(TestIsolationHelpers.TestPlayer who, string code)
	{
		var before = Factory.Notifications.DeliveryCountFor(who.DbRef);
		await Run($"think {code}", who.Handle);
		return Factory.Notifications.DeliveriesFor(who.DbRef).Skip(before)
			.SingleOrDefault(delivery => delivery.Sender == who.DbRef)?.Message ?? "";
	}

	[Test]
	public async Task ALimitOnAPlayerAppliesToThatPlayerAlone_AndClears()
	{
		var player = await PlayerAsync("ThrottleOwn");

		await Run($"@throttle {player.DbRef}=output_limit 2048");
		await Assert.That(await Read($"throttle({player.DbRef},output_limit)")).IsEqualTo("2048");
		await Assert.That(await ThinkAs(player, "strlen(repeat(x,2049))")).StartsWith(ErrorMessages.Returns.OutputTooLarge);
		await Assert.That(await Read("strlen(repeat(x,2049))")).IsEqualTo("2049");

		await Run($"@throttle/clear {player.DbRef}");
		await Assert.That(await ThinkAs(player, "strlen(repeat(x,2049))")).IsEqualTo("2049");
	}

	[Test]
	public async Task AnObjectsCodeKeepsTheLimitOfWhoeverSetItOff()
	{
		var player = await PlayerAsync("ThrottleTrigger");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "ThrottleThing");
		await Run($"&BIG {thing}=strlen(repeat(x,2049))");
		await Run($"@set {thing}=VISUAL");
		await Run($"@throttle {player.DbRef}=output_limit 2048");

		await Assert.That(await ThinkAs(player, $"u({thing}/BIG)")).Contains(ErrorMessages.Returns.OutputTooLarge);
	}

	[Test]
	public async Task ARolesLimitAppliesToItsHolders_UntilThePlayersOwnReplacesIt()
	{
		var player = await PlayerAsync("ThrottleRole");
		var slug = TestIsolationHelpers.GenerateUniqueName("slow").ToLowerInvariant();
		await Run($"@role/create {slug}=Staff");
		await Assert.That(await Run($"@role/limit {slug}=input_rate 20")).Contains("20 lines a minute");
		await Run($"@role/assign {player.DbRef}={slug}");
		await Assert.That(await Read($"throttle({player.DbRef},input_rate)")).IsEqualTo("20");

		await Run($"@throttle {player.DbRef}=input_rate none");
		await Assert.That(await Read($"throttle({player.DbRef},input_rate)")).IsEqualTo("none");

		await Run($"@throttle/clear {player.DbRef}=input_rate");
		await Run($"@role/limit {slug}=input_rate clear");
		await Assert.That(await Read($"throttle({player.DbRef},input_rate)")).IsEqualTo("none").Because("input_rate is none by default");
		await Run($"@role/delete {slug}");
	}

	[Test]
	[Arguments("@role/limit everyone=input_rate 20", "@config")]
	[Arguments("@role/limit guest=speed 20", "No limit named")]
	[Arguments("@role/limit guest=input_limit 5", "128 to 5242880")]
	[Arguments("@role/limit guest=input_limit", "Usage")]
	public async Task ARoleLimitThatCannotBeSetSaysWhy(string command, string expected)
		=> await Assert.That(await Run(command)).Contains(expected);

	[Test]
	[Arguments("speed 20", "NO LIMIT NAMED")]
	[Arguments("input_limit 5", "128 TO 5242880")]
	[Arguments("input_rate", "USAGE")]
	public async Task APlayerLimitThatCannotBeSetSaysWhy(string setting, string expected)
	{
		var player = await PlayerAsync("ThrottleBad");

		await Assert.That(await Run($"@throttle {player.DbRef}={setting}")).Contains(expected);
	}

	[Test]
	public async Task OnlyStaffLimitOthers_AndOnlyThoseBelowThem()
	{
		var player = await PlayerAsync("ThrottlePlain");
		var moderator = await PlayerAsync("ThrottleMod");
		var wizard = await PlayerAsync("ThrottleWiz");
		await Run($"@role/assign {moderator.DbRef}=moderator");
		await Run($"@role/assign {wizard.DbRef}=wizard");

		await Assert.That(await Run($"@throttle {moderator.DbRef}=input_rate 5", player.Handle)).Contains("PERMISSION DENIED");
		await Assert.That(await Run($"@throttle {wizard.DbRef}=input_rate 5", moderator.Handle)).Contains("NOT RANKED BELOW YOU");
		await Assert.That(await Run($"@throttle {moderator.DbRef}=input_rate none", moderator.Handle)).Contains("NOT RANKED BELOW YOU");
		await Assert.That(await Run($"@throttle {player.DbRef}=input_rate 5", moderator.Handle)).Contains("5 lines a minute");
		await Assert.That(await Run("@throttle #1=input_rate 5")).Contains("HAS NO LIMITS");
		await Assert.That(await ThinkAs(player, "throttle(me,input_rate)")).IsEqualTo("5");
		await Assert.That(await ThinkAs(player, $"throttle({wizard.DbRef})")).Contains("PERMISSION DENIED");
	}

	[Test]
	public async Task SoftcodeNeitherSeesNorSetsTheStoredLimits()
	{
		var player = await PlayerAsync("ThrottleHidden");
		await Run($"@throttle {player.DbRef}=input_rate 5");

		await Assert.That(await Read($"get({player.DbRef}/THROTTLE)")).DoesNotContain("input_rate");
		await Run("&THROTTLE me=input_rate=none", player.Handle);
		await Assert.That(await Read($"throttle({player.DbRef},input_rate)")).IsEqualTo("5");
	}

	[Test]
	public async Task AFunctionOverTheLimitIsListedAsRecent()
	{
		var player = await PlayerAsync("ThrottleRecent");
		await Run($"@throttle {player.DbRef}=output_limit 1024");
		await ThinkAs(player, "strlen(repeat(x,2000))");

		var record = Factory.Services.GetRequiredService<IThrottleService>().Recent().Single(r => r.Player == player.DbRef);
		await Assert.That((record.Limit, record.Value)).IsEqualTo((ThrottleLimit.OutputLimit, 1024u));
	}
}
