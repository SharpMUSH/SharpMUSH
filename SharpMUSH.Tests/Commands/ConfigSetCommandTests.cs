using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@config/set</c>, <c>@config/save</c>, <c>@enable</c> and <c>@disable</c> — PennMUSH's
/// <c>cmd_config</c> (<c>src/cmds.c:314</c>), <c>config_set</c> (<c>src/conf.c:856</c>) and
/// <c>do_enable</c> (<c>src/conf.c:1780</c>). SharpMUSH's effective configuration is the one persisted
/// options document the portal also edits, so a change is observed the way
/// <see cref="SitelockCommandTests"/> observes one: through <see cref="IOptionsMonitor{TOptions}"/>,
/// which reloads it, and through the stored document a restart reads back.
/// </summary>
/// <remarks>
/// <see cref="NotInParallelAttribute"/>: every test here rewrites the whole options document, as
/// <see cref="SitelockCommandTests"/> does, and each restores what it found.
/// </remarks>
[NotInParallel]
public class ConfigSetCommandTests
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

	private async Task<List<string>> MessagesWhile(DBRef who, Func<Task> action)
	{
		var before = WebAppFactoryArg.Notifications.CountFor(who);
		await action();
		return [.. WebAppFactoryArg.Notifications.For(who).Skip(before)];
	}

	private Task<List<string>> AsGod(string command)
		=> MessagesWhile(God, async () => await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command)));

	private Task<List<string>> As(TestIsolationHelpers.TestPlayer player, string command)
		=> MessagesWhile(player.DbRef, async () => await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command)));

	private Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
		=> TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);

	private async Task<TestIsolationHelpers.TestPlayer> Wizard()
	{
		var wizard = await Player("CfgWiz");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {wizard.DbRef}=WIZARD"));
		return wizard;
	}

	private async Task<string> StoredJson()
		=> System.Text.Json.JsonSerializer.Serialize(await Database.GetExpandedServerData<SharpMUSHOptions>(nameof(SharpMUSHOptions)));

	/// <summary>What a restart builds: the options factory reading the stored document afresh.</summary>
	private SharpMUSHOptions AfterRestart()
		=> new OptionsService(
				WebAppFactoryArg.Services.GetRequiredService<IExpandedDataStore>(),
				WebAppFactoryArg.Services.GetServices<IValidateOptions<SharpMUSHOptions>>())
			.Create(Options.DefaultName);

	/// <summary>Runs <paramref name="test"/>, then puts the stored configuration back as it was.</summary>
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

	[Test]
	public async ValueTask Set_ChangesTheLiveValueAndTheStoredOne()
		=> await Restoring(async () =>
		{
			var url = $"https://{Guid.NewGuid():N}.test/";

			var messages = await AsGod($"@config/set mud_url={url}");

			await Assert.That(messages).Contains("Option set.");
			await Assert.That(Configuration.CurrentValue.Net.MudUrl).IsEqualTo(url);
			await Assert.That(AfterRestart().Net.MudUrl).IsEqualTo(url).Because("the stored document is what a restart reads");
		});

	/// <summary>
	/// A formatted option (<c>wall_prefix</c>) keeps the colours it is set with: the stored value reads back
	/// formatted, <c>config()</c> gives it formatted, and <c>@wall</c> shows it. The engine reads the session's
	/// fixed options, so the stored value is handed to it through <see cref="TestOptionsOverride"/>.
	/// </summary>
	[Test]
	public async ValueTask Set_FormattedOptionKeepsItsFormatting()
		=> await Restoring(async () =>
		{
			var token = TestIsolationHelpers.GenerateUniqueName("FmtWall");

			await AsGod("@config/set wall_prefix=[ansi(hr,Notice:)]");
			var stored = Configuration.CurrentValue.Cosmetic.WallPrefix;

			await Assert.That(stored).IsNotEqualTo("Notice:").Because("formatted text is stored serialized");
			await Assert.That(ConfigMarkup.Read(stored).ToPlainText()).IsEqualTo("Notice:");
			await Assert.That(ConfigMarkup.Read(AfterRestart().Cosmetic.WallPrefix).Runs.IsEmpty).IsFalse();

			using var _ = TestOptionsOverride.Scope(options => options with { Cosmetic = options.Cosmetic with { WallPrefix = stored } });
			var config = (await WebAppFactoryArg.FunctionParser.FunctionParse(MarkupText.Plain("config(wall_prefix)")))!.Message!;
			var wall = (await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@wall/emit {token}"))).Message!;
			var shout = (await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@wall {token}"))).Message!;

			await Assert.That(config.ToPlainText()).IsEqualTo("Notice:");
			await Assert.That(config.Runs.IsEmpty).IsFalse();
			await Assert.That(shout.ToPlainText()).IsEqualTo($"Notice: {token}");
			await Assert.That(shout.Render(MarkupFormat.Ansi)).StartsWith(ConfigMarkup.Read(stored).Render(MarkupFormat.Ansi));
			await Assert.That(wall.ToPlainText()).IsEqualTo(token);
		});

	/// <summary>Unformatted text in a formatted option is stored as typed, and an unformatted option drops formatting.</summary>
	[Test]
	public async ValueTask Set_UnformattedTextIsStoredAsTyped()
		=> await Restoring(async () =>
		{
			var url = $"https://{Guid.NewGuid():N}.test/";

			await AsGod("@config/set wall_prefix=Announcement:");
			await AsGod($"@config/set mud_url=[ansi(hr,{url})]");

			await Assert.That(Configuration.CurrentValue.Cosmetic.WallPrefix).IsEqualTo("Announcement:");
			await Assert.That(Configuration.CurrentValue.Net.MudUrl).IsEqualTo(url);
		});

	/// <summary>A value outside the option's range is stored at the bound, and the command answers with what was stored.</summary>
	[Test]
	public async ValueTask Set_AnswersWithTheClampedValue()
		=> await Restoring(async () =>
		{
			var result = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain("@config/set player_queue_limit=0"));

			await Assert.That(result.Message.ToPlainText()).IsEqualTo("1");
			await Assert.That(Configuration.CurrentValue.Limit.PlayerQueueLimit).IsEqualTo(1u);
		});

	/// <summary><c>cf_bool</c> takes yes/no, true/false and 1/0, caselessly.</summary>
	[Test]
	[Arguments("no", false)]
	[Arguments("YES", true)]
	[Arguments("0", false)]
	[Arguments("true", true)]
	public async ValueTask Set_ParsesBooleansAsCfBoolDoes(string text, bool expected)
		=> await Restoring(async () =>
		{
			await AsGod($"@config/set noisy_whisper={!expected}");
			var messages = await AsGod($"@config/set noisy_whisper={text}");

			await Assert.That(messages).Contains("Option set.");
			await Assert.That(Configuration.CurrentValue.Command.NoisyWhisper).IsEqualTo(expected);
		});

	/// <summary>A dbref option takes an objid, as <c>cf_dbref</c> does: <c>@config/set http_handler=[objid(#8)]</c>.</summary>
	[Test]
	public async ValueTask Set_TakesAnObjidForADbrefOption()
		=> await Restoring(async () =>
		{
			var messages = await AsGod("@config/set http_handler=[objid(#8)]");

			await Assert.That(messages).Contains("Option set.");
			await Assert.That(Configuration.CurrentValue.Database.HttpHandler).IsEqualTo(8u);
		});

	/// <summary>A value that does not parse for the option's type is refused, and nothing changes.</summary>
	[Test]
	[Arguments("noisy_whisper", "maybe")]
	[Arguments("max_channels", "lots")]
	[Arguments("max_channels", "-3")]
	public async ValueTask Set_RefusesAValueOfTheWrongType(string option, string value)
		=> await Restoring(async () =>
		{
			var before = await StoredJson();

			var messages = await AsGod($"@config/set {option}={value}");

			await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.ConfigInvalidValueFormat, option, value));
			await Assert.That(await StoredJson()).IsEqualTo(before);
		});

	/// <summary>
	/// <c>config_set</c> skips, for a command, every option in the <c>files</c> group and every
	/// CP_GODONLY one — "@config/set output_data=../../.bashrc? Ouch."
	/// </summary>
	[Test]
	[Arguments("names_file")]
	[Arguments("sql_username")]
	public async ValueTask Set_RefusesOptionsPennKeepsOutOfReach(string option)
		=> await Restoring(async () =>
		{
			var before = await StoredJson();

			var messages = await AsGod($"@config/set {option}=../../x");

			await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.ConfigOptionNotSettableFormat, option));
			await Assert.That(await StoredJson()).IsEqualTo(before);
		});

	/// <summary><c>port</c> and <c>ssl_port</c> are read-only: the connection server sets them, and the refusal says where.</summary>
	[Test]
	[Arguments("port")]
	[Arguments("ssl_port")]
	public async ValueTask Set_RefusesAReadOnlyOptionAndNamesWhereItIsSet(string option)
		=> await Restoring(async () =>
		{
			var before = await StoredJson();

			var messages = await AsGod($"@config/set {option}=4000");

			await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.ConfigOptionNotSettableFormat, option));
			await Assert.That(messages.Any(message => message.Contains("help @config net ports"))).IsTrue();
			await Assert.That(await StoredJson()).IsEqualTo(before);
		});

	/// <summary><c>attribute_tree_separators</c> renames stored attributes, so <c>@dbconfig/set</c> changes it.</summary>
	[Test]
	public async ValueTask Set_RefusesADatabaseSettingAndNamesDbConfig()
		=> await Restoring(async () =>
		{
			var before = await StoredJson();

			var messages = await AsGod("@config/set attribute_tree_separators=.");

			await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.ConfigOptionIsDatabaseSettingFormat,
				"attribute_tree_separators"));
			await Assert.That(await StoredJson()).IsEqualTo(before);
		});

	[Test]
	public async ValueTask Set_UnknownOptionCannotBeSet()
	{
		var messages = await AsGod("@config/set no_such_option_zz=1");

		await Assert.That(messages).Contains("Couldn't set that option.");
	}

	[Test]
	public async ValueTask Set_WithNoOptionAsksWhatToSet()
	{
		var messages = await AsGod("@config/set");

		await Assert.That(messages).Contains("What did you want to set?");
	}

	/// <summary><c>if (!Wizard(executor)) "You can't remake the world in your image."</c></summary>
	[Test]
	public async ValueTask Set_MortalIsRefusedAndNothingChanges()
		=> await Restoring(async () =>
		{
			var mortal = await Player("CfgMortal");
			var url = $"https://{Guid.NewGuid():N}.test/";

			var messages = await As(mortal, $"@config/set mud_url={url}");

			await Assert.That(messages).Contains("You can't remake the world in your image.");
			await Assert.That(Configuration.CurrentValue.Net.MudUrl).IsNotEqualTo(url);
		});

	[Test]
	public async ValueTask Set_WizardMaySet()
		=> await Restoring(async () =>
		{
			var wizard = await Wizard();
			var url = $"https://{Guid.NewGuid():N}.test/";

			var messages = await As(wizard, $"@config/set mud_url={url}");

			await Assert.That(messages).Contains("Option set.");
			await Assert.That(Configuration.CurrentValue.Net.MudUrl).IsEqualTo(url);
		});

	/// <summary>Only God alters the saved configuration: <c>/save</c> refuses a mere wizard.</summary>
	[Test]
	public async ValueTask Save_WizardIsRefused()
		=> await Restoring(async () =>
		{
			var wizard = await Wizard();
			var url = $"https://{Guid.NewGuid():N}.test/";

			var messages = await As(wizard, $"@config/save mud_url={url}");

			await Assert.That(messages).Contains("You can't remake the world in your image.");
			await Assert.That(Configuration.CurrentValue.Net.MudUrl).IsNotEqualTo(url);
		});

	[Test]
	public async ValueTask Save_GodSetsAndSaves()
		=> await Restoring(async () =>
		{
			var url = $"https://{Guid.NewGuid():N}.test/";

			var messages = await AsGod($"@config/save mud_url={url}");

			await Assert.That(messages).Contains("Option set and saved.");
			await Assert.That(AfterRestart().Net.MudUrl).IsEqualTo(url);
		});

	/// <summary><c>do_enable</c> sets a boolean option through the same path as <c>@config/set</c>.</summary>
	[Test]
	public async ValueTask EnableAndDisable_ToggleABooleanOption()
		=> await Restoring(async () =>
		{
			var disabled = await AsGod("@disable noisy_whisper");
			await Assert.That(disabled).Contains("Disabled.");
			await Assert.That(Configuration.CurrentValue.Command.NoisyWhisper).IsFalse();
			await Assert.That(AfterRestart().Command.NoisyWhisper).IsFalse();

			var enabled = await AsGod("@enable noisy_whisper");
			await Assert.That(enabled).Contains("Enabled.");
			await Assert.That(Configuration.CurrentValue.Command.NoisyWhisper).IsTrue();
		});

	/// <summary><c>do_enable</c>: a CP_GODONLY option "cannot be altered".</summary>
	[Test]
	public async ValueTask Enable_RefusesAnOptionPennKeepsOutOfReach()
	{
		var messages = await AsGod("@enable sql_username");

		await Assert.That(messages).Contains(string.Format(ErrorMessages.Notifications.ConfigOptionNotSettableFormat, "sql_username"));
	}

	[Test]
	public async ValueTask Disable_MortalIsRefused()
		=> await Restoring(async () =>
		{
			await AsGod("@enable noisy_whisper");
			var mortal = await Player("CfgDisable");

			await As(mortal, "@disable noisy_whisper");

			await Assert.That(Configuration.CurrentValue.Command.NoisyWhisper).IsTrue();
		});

	/// <summary>
	/// <c>can_view_config_option</c>: a CP_GODONLY option is hidden from everyone but God — the SQL
	/// credentials.
	/// </summary>
	[Test]
	public async ValueTask GodOnlyOptions_AreHiddenFromEveryoneButGod()
	{
		var wizard = await Wizard();

		var direct = await As(wizard, "@config sql_username");
		var category = await As(wizard, "@config net");

		await Assert.That(direct.Any(m => m.Contains("sql_username", StringComparison.OrdinalIgnoreCase) && m.Contains(':'))).IsFalse();
		await Assert.That(category.Any(m => m.Contains("sql_username", StringComparison.OrdinalIgnoreCase))).IsFalse();
		await Assert.That(category.Any(m => m.Contains("mud_name", StringComparison.OrdinalIgnoreCase))).IsTrue();
	}

	/// <summary>
	/// <c>@config compatibility</c> lists the compatibility options as one table: value, the servers each
	/// emulates and the imports that set it, each name linking to its help.
	/// </summary>
	[Test]
	public async ValueTask CompatibilityCategory_ListsWhatEachOptionEmulatesAndWhichImportsSetIt()
	{
		var wizard = await Wizard();

		var listing = string.Join("\n", await As(wizard, "@config compatibility"));

		await Assert.That(listing).Contains("Emulates");
		await Assert.That(listing).Contains("mux_function_caller");
		await Assert.That(listing).Contains("RhostMUSH");
		await Assert.That(listing).Contains("help <option>");
	}
}
