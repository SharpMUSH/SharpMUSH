using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@config/preview</c> and the conflict callout after <c>@config/set</c>: a tighter value for a name rule, a limit or
/// the page log's retention lists what is already in the world that breaks it. What each check finds is covered by
/// <see cref="Services.ConfigConflictServiceTests"/>; these cover the command around it.
/// </summary>
/// <remarks>
/// <see cref="NotInParallelAttribute"/>: the <c>/set</c> test rewrites the options document, as
/// <see cref="ConfigSetCommandTests"/> does, and restores what it found. It only ever moves
/// <c>player_name_len</c> between values above its default, so no other test's names are refused meanwhile.
/// </remarks>
[NotInParallel]
public class ConfigConflictCommandTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private ISharpDatabase Database => WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
	private ConfigurationReloadService ConfigReloadService => WebAppFactoryArg.Services.GetRequiredService<ConfigurationReloadService>();
	private IOptionsMonitor<SharpMUSHOptions> Configuration => WebAppFactoryArg.Services.GetRequiredService<IOptionsMonitor<SharpMUSHOptions>>();
	private DBRef God => WebAppFactoryArg.ExecutorDBRef;

	private async Task<(List<string> Messages, string Result)> AsGod(string command)
	{
		var before = WebAppFactoryArg.Notifications.CountFor(God);
		var result = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		return ([.. WebAppFactoryArg.Notifications.For(God).Skip(before)], result.Message?.ToPlainText() ?? "");
	}

	private async Task Restoring(Func<Task> test)
	{
		var original = await Database.GetExpandedServerData<SharpMUSHOptions>(nameof(SharpMUSHOptions));
		try
		{
			await test();
		}
		finally
		{
			await Database.SetExpandedServerData(nameof(SharpMUSHOptions), original!);
			ConfigReloadService.SignalChange();
		}
	}

	/// <summary>A player whose name is longer than any a player could choose, so a limit of 98 finds it.</summary>
	private Task<DBRef> LongNamedPlayer()
		=> TestIsolationHelpers.CreateNamedTestPlayerAsync(WebAppFactoryArg.Services, Mediator,
			TestIsolationHelpers.GenerateUniqueName("CfgCmd").PadRight(99, 'x'));

	[Test]
	public async ValueTask Preview_ListsWhatConflicts_AndSetsNothing()
	{
		await LongNamedPlayer();
		var limit = Configuration.CurrentValue.Limit.PlayerNameLen;

		var (messages, result) = await AsGod("@config/preview player_name_len=98");

		await Assert.That(messages.Any(line => line.StartsWith("Players with names longer than 98 characters: "))).IsTrue();
		await Assert.That(int.Parse(result)).IsGreaterThanOrEqualTo(1);
		await Assert.That(Configuration.CurrentValue.Limit.PlayerNameLen).IsEqualTo(limit);
	}

	[Test]
	public async ValueTask Preview_WithNothingInTheWay_SaysSo()
	{
		var (messages, result) = await AsGod("@config/preview player_name_len=100");

		await Assert.That(messages).Contains("Nothing already in the game conflicts with player_name_len=100.");
		await Assert.That(result).IsEqualTo("0");
	}

	[Test]
	public async ValueTask Preview_AnOptionWithNothingToCheck_SaysSo()
	{
		var (messages, _) = await AsGod("@config/preview max_aliases=3");

		await Assert.That(messages).Contains("max_aliases has nothing to check: a tighter value finds nothing already stored.");
	}

	[Test]
	public async ValueTask Preview_AnInvalidValue_IsRefused()
	{
		var (messages, _) = await AsGod("@config/preview player_name_len=many");

		await Assert.That(messages).Contains("'many' is not a valid value for player_name_len.");
	}

	[Test]
	public async ValueTask Preview_AValueOutsideTheRange_SaysWhatSetWouldUse()
	{
		var (messages, _) = await AsGod("@config/preview player_name_len=2");

		await Assert.That(messages).Contains("'2' is not a valid value for player_name_len.");
		await Assert.That(messages).Contains("2 is below its minimum of 3; @config/set would use 3.");
		await Assert.That(messages.Any(line => line.Contains("was used instead"))).IsFalse();
	}

	[Test]
	public async ValueTask Preview_AnUnknownOption_SaysThereIsNone()
	{
		var (messages, _) = await AsGod("@config/preview no_such_option_here=1");

		await Assert.That(messages).Contains("No configuration option named 'no_such_option_here'.");
	}

	[Test]
	public async ValueTask Preview_RestrictCommand_HasNothingToCheck()
	{
		var (messages, _) = await AsGod("@config/preview restrict_command=look wizard");

		await Assert.That(messages).Contains("restrict_command has nothing to check: a tighter value finds nothing already stored.");
	}

	[Test]
	public async ValueTask Preview_NeedsConfigAdmin()
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, "CfgPrevMortal");
		var before = WebAppFactoryArg.Notifications.CountFor(player.DbRef);

		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain("@config/preview player_name_len=98"));

		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef).Skip(before))
			.Contains("You can't remake the world in your image.");
	}

	[Test]
	public async ValueTask Set_Tighter_SetsThenCallsOutTheConflicts()
		=> await Restoring(async () =>
		{
			await LongNamedPlayer();
			await AsGod("@config/set player_name_len=100");

			var (messages, _) = await AsGod("@config/set player_name_len=98");

			await Assert.That(Configuration.CurrentValue.Limit.PlayerNameLen).IsEqualTo(98u);
			var set = messages.IndexOf("Option set.");
			var callout = messages.FindIndex(line => line.StartsWith("Players with names longer than 98 characters: "));
			await Assert.That(set).IsGreaterThanOrEqualTo(0);
			await Assert.That(callout).IsGreaterThan(set);
		});

	[Test]
	public async ValueTask Set_Looser_CallsOutNothing()
		=> await Restoring(async () =>
		{
			await LongNamedPlayer();
			await AsGod("@config/set player_name_len=98");

			var (messages, _) = await AsGod("@config/set player_name_len=100");

			await Assert.That(messages).Contains("Option set.");
			await Assert.That(messages.Any(line => line.StartsWith("Players with names longer than"))).IsFalse();
		});
}
