using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Server;
using SharpMUSH.Tests.Shared;

namespace SharpMUSH.Tests.Configuration;

/// <summary>
/// The controller against a substituted store: what an import parses and returns, and what it hands
/// the store, without writing over the configuration the shared test server runs on.
/// <see cref="ServerConfigurationTests"/> covers the reload wiring the store write feeds.
/// </summary>
public class ConfigurationControllerTests
{
	private static (ConfigurationController Controller, IExpandedDataStore Store, ConfigurationReloadService Reload) Create()
		=> Create(Substitute.For<IConfigConflictService>());

	private static (ConfigurationController Controller, IExpandedDataStore Store, ConfigurationReloadService Reload) Create(
		IConfigConflictService conflicts)
	{
		var options = new TestSharpMushOptions.FixedWrapper(TestSharpMushOptions.Create());
		var store = Substitute.For<IExpandedDataStore>();
		var reload = new ConfigurationReloadService();

		var config = StoreConfigOptionWriter.Create(store, options, reload);
		return (new ConfigurationController(options, config, conflicts,
			new MushCnfImportService(config, store, Substitute.For<ISecretStore>(), NullLogger<MushCnfImportService>.Instance),
			Substitute.For<IAuditLog>(), new ConfigHelpTopicIndex(HelpResolver()), NullLogger<ConfigurationController>.Instance)
		{
			ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() }
		}, store, reload);
	}

	/// <summary>A help corpus of one topic that documents the port option.</summary>
	private static IHelpTopicResolver HelpResolver()
	{
		var resolver = Substitute.For<IHelpTopicResolver>();
		resolver.ListTopicsAsync("help").Returns(ValueTask.FromResult<IReadOnlyList<string>>(["@config net"]));
		resolver.GetExactAsync("help", "@config net").Returns(ValueTask.FromResult<HelpEntry?>(
			new HelpEntry("@config net", "- `port=<number>`: The port the game listens on.")));
		return resolver;
	}

	/// <summary>
	/// <c>POST api/configuration/conflicts</c> applies the unsaved updates to the stored options, the way
	/// <c>PATCH</c> would, hands both to the conflict check, and stores nothing.
	/// </summary>
	[Test]
	public async Task FindConflicts_ChecksTheUpdatesAgainstTheStoredOptions_AndStoresNothing()
	{
		var conflicts = Substitute.For<IConfigConflictService>();
		IReadOnlyList<ConfigConflictReport> found =
			[new ConfigConflictReport("player_name_len", "Limit.PlayerNameLen", ConfigConflictKind.PlayerNameLength, "10", 1, [])];
		conflicts.FindAsync(Arg.Any<SharpMUSHOptions>(), Arg.Any<SharpMUSHOptions>(), Arg.Any<CancellationToken>())
			.Returns(found);
		var (controller, store, _) = Create(conflicts);
		var updates = new Dictionary<string, System.Text.Json.JsonElement>
		{
			["Limit.PlayerNameLen"] = System.Text.Json.JsonDocument.Parse("10").RootElement
		};

		var result = await controller.FindConflicts(updates, CancellationToken.None);

		await Assert.That((result.Result as Microsoft.AspNetCore.Mvc.OkObjectResult)?.Value).IsEqualTo(found);
		await conflicts.Received(1).FindAsync(
			Arg.Is<SharpMUSHOptions>(current => current.Limit.PlayerNameLen != 10),
			Arg.Is<SharpMUSHOptions>(proposed => proposed.Limit.PlayerNameLen == 10),
			Arg.Any<CancellationToken>());
		await store.DidNotReceiveWithAnyArgs().SetExpandedServerData(default!, default!, default);
	}

	[Test]
	public async Task ImportConfiguration_ValidConfig_ReturnsCorrectValues()
	{
		var (controller, store, reload) = Create();
		var changeToken = reload.GetChangeToken();

		const string configContent = """
		# Test configuration
		mud_name Test MUSH API Return
		port 4207
		ssl_port 4206
		""";

		var result = await controller.ImportConfiguration(configContent);

		await Assert.That(result.Result).IsTypeOf<OkObjectResult>();

		var okResult = (OkObjectResult)result.Result!;
		var response = (ConfigurationResponse)okResult.Value!;

		await Assert.That(response.Configuration.Net.MudName).IsEqualTo("Test MUSH API Return");
		// Read-only: the connection server sets them, so the file's values are not taken.
		var running = TestSharpMushOptions.Create().Net;
		await Assert.That(response.Configuration.Net.Port).IsEqualTo(running.Port);
		await Assert.That(response.Configuration.Net.SslPort).IsEqualTo(running.SslPort);

		await store.Received(1).SetExpandedServerData(
			nameof(SharpMUSHOptions),
			Arg.Is<object>(o => o is SharpMUSHOptions && ((SharpMUSHOptions)o).Net.MudName == "Test MUSH API Return"),
			Arg.Any<CancellationToken>());
		await Assert.That(changeToken.HasChanged).IsTrue();
	}

	/// <summary>
	/// An uploaded configuration's <c>include</c> is not followed: it would name a file on the server,
	/// and whatever that file sets would be read into the configuration and sent back in the response.
	/// </summary>
	[Test]
	public async Task ImportConfiguration_DoesNotFollowAnIncludeToAServerFile()
	{
		var (controller, _, _) = Create();

		var serverFile = Path.Join(Path.GetTempPath(), $"sharpmush-server-{Guid.NewGuid():N}.cnf");
		await File.WriteAllLinesAsync(serverFile, ["mud_name Read From The Server", "restrict_command @dig nobody"]);
		try
		{
			var result = await controller.ImportConfiguration($"mud_name Test MUSH Uploaded\ninclude {serverFile}\n");

			await Assert.That(result.Result).IsTypeOf<OkObjectResult>();
			var response = (ConfigurationResponse)((OkObjectResult)result.Result!).Value!;
			await Assert.That(response.Configuration.Net.MudName).IsEqualTo("Test MUSH Uploaded");
		}
		finally
		{
			File.Delete(serverFile);
		}
	}

	/// <summary>
	/// The files uploaded beside the configuration are what its <c>include</c> lines read, matched by file name; a file
	/// of the same name on the server is never read.
	/// </summary>
	[Test]
	public async Task ImportConfiguration_ReadsAnIncludeFromTheUploadedFiles()
	{
		var (controller, _, _) = Create();

		var serverFile = Path.Join(Path.GetTempPath(), $"sharpmush-server-{Guid.NewGuid():N}.cnf");
		await File.WriteAllLinesAsync(serverFile, ["mud_name Read From The Server"]);
		try
		{
			var result = await controller.ImportConfiguration(new ConfigurationImportRequest(
				$"mud_name Test MUSH Uploaded\ninclude {serverFile}\n",
				new Dictionary<string, string> { [Path.GetFileName(serverFile)] = "mud_name Read From The Upload" }));

			await Assert.That(result.Result).IsTypeOf<OkObjectResult>();
			var response = (ConfigurationResponse)((OkObjectResult)result.Result!).Value!;
			await Assert.That(response.Configuration.Net.MudName).IsEqualTo("Read From The Upload");
		}
		finally
		{
			File.Delete(serverFile);
		}
	}

	[Test]
	public async Task ImportConfiguration_EmptyConfig_ReturnsOk()
	{
		var (controller, _, _) = Create();

		var result = await controller.ImportConfiguration("");

		await Assert.That(result.Result).IsTypeOf<OkObjectResult>();
	}

	[Test]
	public async Task GetConfiguration_ReturnsCurrentConfiguration()
	{
		var (controller, _, _) = Create();

		var result = await controller.GetConfiguration();

		await Assert.That(result.Result).IsTypeOf<OkObjectResult>();

		var okResult = (OkObjectResult)result.Result!;
		var response = (ConfigurationResponse)okResult.Value!;

		await Assert.That(response.Configuration).IsNotNull();
		await Assert.That(response.Metadata).IsNotNull();
	}

	/// <summary>The topics follow the help as it stands, so help that goes away takes its links with it.</summary>
	[Test]
	public async Task HelpTopicsFollowTheHelpAsItChanges()
	{
		var resolver = HelpResolver();
		var index = new ConfigHelpTopicIndex(resolver);
		await Assert.That((await index.TopicsAsync())["port"]).IsEqualTo("@config net");

		resolver.ListTopicsAsync("help").Returns(ValueTask.FromResult<IReadOnlyList<string>>([]));

		await Assert.That((await index.TopicsAsync()).ContainsKey("port")).IsFalse();
	}

	/// <summary>Each option carries the help topic that documents it, so the portal can link to it.</summary>
	[Test]
	public async Task GetConfiguration_NamesEachOptionsHelpTopic()
	{
		var (controller, _, _) = Create();

		var response = (ConfigurationResponse)((OkObjectResult)(await controller.GetConfiguration()).Result!).Value!;

		await Assert.That(response.Schema.Properties["Net.Port"].HelpTopic).IsEqualTo("@config net");
		await Assert.That(response.Schema.Properties["Net.MudName"].HelpTopic).IsNull();
	}
}
