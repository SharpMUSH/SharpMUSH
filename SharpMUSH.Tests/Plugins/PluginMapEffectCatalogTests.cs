using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Maps;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Server;

namespace SharpMUSH.Tests.Plugins;

/// <summary>The map effects plugins add (the <c>engine/map-effect-kind</c> slot), with <c>examples/plugins/map-aurora</c> loaded from disk as the server does.</summary>
public class PluginMapEffectCatalogTests
{
	private readonly List<DirectoryInfo> _directories = [];

	[After(Test)]
	public void RemoveDirectories()
	{
		foreach (var directory in _directories) directory.Delete(recursive: true);
	}

	private PluginMapEffectCatalog Load(bool shipped, bool browserCode)
	{
		var root = Directory.CreateTempSubdirectory("sharpmush-map-effect-");
		_directories.Add(root);
		var (builtIn, installed) = (Path.Combine(root.FullName, "built-in"), Path.Combine(root.FullName, "installed"));
		var folder = Directory.CreateDirectory(Path.Combine(shipped ? builtIn : installed, "map-aurora")).FullName;
		foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "plugins-unit", "map-aurora"))) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
		return new(PluginCatalog.Build(new ServiceCollection(), new PluginDirectories(builtIn, installed), NullLogger.Instance), Options(browserCode), NullLogger<PluginMapEffectCatalog>.Instance);
	}

	private static TestSharpMushOptions.FixedWrapper Options(bool browserCode) => new(TestSharpMushOptions.Create(allowBrowserCode: browserCode));

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AShippedPluginsEffectIsOfferedWhateverTheBrowserCodeSettingSays(bool browserCode)
	{
		var effects = Load(shipped: true, browserCode);

		var lights = effects.Offered.Single();
		await Assert.That((lights.Id, lights.Name)).IsEqualTo(("map-aurora/lights", "Northern lights"));
		await Assert.That(lights.Fields.Select(field => field.Id).ToArray()).IsEquivalentTo(["colour", "strength", "pace"]);
		await Assert.That(lights.Parts.Single(part => part.Drawing == MapDrawing.Script).Script).IsEqualTo("/api/plugins/map-aurora/map/aurora.js?v=1.0.0");
		await Assert.That(File.Exists(effects.ShippedScript("map-aurora", "aurora.js"))).IsTrue();
		await Assert.That(effects.ShippedScript("map-aurora", "plugin.json")).IsNull();
	}

	[Test]
	public async Task AnInstalledPluginsEffectWaitsForBrowserCodeAndItsScriptIsServedByTheCheckedPathOnly()
	{
		await Assert.That(Load(shipped: false, browserCode: false).Offered).IsEmpty();
		var effects = Load(shipped: false, browserCode: true);
		await Assert.That(effects.Offered.Count).IsEqualTo(1);
		await Assert.That(effects.ShippedScript("map-aurora", "aurora.js")).IsNull();

		var checkedFiles = Substitute.For<IPluginUiAssemblyProvider>();
		PluginsUiController Controller(bool browserCode) => new(checkedFiles, null!, effects, Options(browserCode)) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };

		await Assert.That(await Controller(false).GetMapScript("map-aurora", "aurora.js", default) is NotFoundResult).IsTrue();
		await Assert.That(await Controller(true).GetMapScript("map-aurora", "aurora.js", default) is NotFoundResult).IsTrue().Because("a file that does not have the hash it was installed with is not given");
		await Assert.That(await Controller(true).GetMapScript("map-aurora", "MapAuroraPlugin.dll", default) is NotFoundResult).IsTrue();
	}
}
