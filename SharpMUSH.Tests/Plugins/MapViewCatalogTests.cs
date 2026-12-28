using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Server;

namespace SharpMUSH.Tests.Plugins;

/// <summary>
/// The World map views plugins add (the <c>engine/map-view</c> slot): the shipped 3D view, loaded from the server's own
/// build, and the same plugin installed by an administrator.
/// </summary>
public class MapViewCatalogTests
{
	private const string Assembly = "SharpMUSH.Plugins.Map3D.dll";

	private static string ShippedPlugin
	{
		get
		{
			// The server's build lays its plugins out; the test host's own folder has them removed.
			var output = new DirectoryInfo(AppContext.BaseDirectory);
			var repository = output.Parent!.Parent!.Parent!.Parent!.FullName;
			return Path.Combine(repository, "SharpMUSH.Server", "bin", output.Parent.Name, output.Name, "plugins", "map-3d");
		}
	}

	private readonly List<DirectoryInfo> _directories = [];

	[After(Test)]
	public void RemoveDirectories()
	{
		foreach (var directory in _directories) directory.Delete(recursive: true);
	}

	private DirectoryInfo NewDirectory()
	{
		var directory = Directory.CreateTempSubdirectory("sharpmush-map-view-");
		_directories.Add(directory);
		return directory;
	}

	private static MapViewCatalog Load(DirectoryInfo root, bool shipped, bool browserCode)
	{
		var (builtIn, installed) = (Path.Combine(root.FullName, "built-in"), Path.Combine(root.FullName, "installed"));
		var folder = Directory.CreateDirectory(Path.Combine(shipped ? builtIn : installed, "map-3d")).FullName;
		foreach (var file in Directory.EnumerateFiles(ShippedPlugin)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
		return Of(PluginCatalog.Build(new ServiceCollection(), new PluginDirectories(builtIn, installed), NullLogger.Instance), browserCode);
	}

	private static MapViewCatalog Of(PluginCatalog plugins, bool browserCode, params string[] installed)
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(asked => installed.Contains(asked.Arg<string>())
			? new InstalledPackageRecord(asked.Arg<string>(), "1.0.0", "bundled", null, "bundled", null, default, 1) : new NotFound());
		return new(plugins, registry, new TestSharpMushOptions.FixedWrapper(TestSharpMushOptions.Create(allowBrowserCode: browserCode)),
			NullLogger<MapViewCatalog>.Instance);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheShippedViewIsOfferedWhateverTheBrowserCodeSettingSays(bool browserCode)
	{
		var root = NewDirectory();
		var views = Load(root, shipped: true, browserCode);

		var view = views.Offered.Single();
		await Assert.That(view.Key).IsEqualTo("map-3d/levels");
		await Assert.That(view.Label).IsEqualTo("3D");
		await Assert.That(view.AssemblyUrl).IsEqualTo($"api/plugins/map-3d/ui/{Assembly}");
		await Assert.That(views.ShippedAssembly("map-3d", Assembly)).IsEqualTo(Path.Combine(root.FullName, "built-in", "map-3d", Assembly));
	}

	[Test]
	[Arguments("map-3d", "plugin.json")]
	[Arguments("map-3d", "../map-3d/" + Assembly)]
	[Arguments("world", Assembly)]
	public async Task OnlyTheAssemblyAShippedViewNamesIsHandedOut(string plugin, string file) =>
		await Assert.That(Load(NewDirectory(), shipped: true, browserCode: true).ShippedAssembly(plugin, file)).IsNull();

	[Test]
	public async Task AnInstalledPluginsViewWaitsForBrowserCodeAndIsServedByTheCheckedPathOnly()
	{
		await Assert.That(Load(NewDirectory(), shipped: false, browserCode: false).Offered).IsEmpty();

		var allowed = Load(NewDirectory(), shipped: false, browserCode: true);
		await Assert.That(allowed.Offered.Select(view => view.Key)).IsEquivalentTo(["map-3d/levels"]);
		await Assert.That(allowed.ShippedAssembly("map-3d", Assembly)).IsNull();
	}

	[Test]
	public async Task TheEntryTypeCrossesTheIsolationBoundaryAndIsLoadedOnce()
	{
		var loaded = PluginLoaderService.LoadOne(Path.Combine(ShippedPlugin, Assembly), NullLogger.Instance)!;
		try
		{
			await Assert.That(loaded.Plugin is IMapViewSource).IsTrue();
			await Assert.That(loaded.IsUnloadable).IsFalse();
		}
		finally
		{
			loaded.Loader.Dispose();
		}
	}

	[Test]
	public async Task APluginThatThrowsCostsOnlyItsOwnViews()
	{
		var views = Of(PluginCatalog.ForPlugins([new Broken(), new Working()]), browserCode: true);

		await Assert.That(views.Offered.Select(view => view.Key)).IsEquivalentTo(["working/plain"]);
	}

	[Test]
	public async Task AnOverlayIsDrawnOnlyWhileThePackageItNeedsIsInstalled()
	{
		var plugins = PluginCatalog.ForPlugins([new Drawing()]);
		await Assert.That((await Of(plugins, browserCode: true).OverlaysAsync()).Select(overlay => overlay.Key)).IsEquivalentTo(["drawing/always"]);

		var on = await Of(plugins, browserCode: true, "tokens").OverlaysAsync();
		await Assert.That(on.Select(overlay => overlay.Key)).IsEquivalentTo(["drawing/always", "drawing/tokens"]);
		await Assert.That(on.Single(overlay => overlay.Key == "drawing/tokens").Packages).IsEquivalentTo(["drawing.moved"]).Because("a name that is none is left out");
		await Assert.That(await Of(plugins, browserCode: false, "tokens").OverlaysAsync()).IsEmpty().Because("a plugin an administrator installed needs the setting for browser code");
	}

	private sealed class Drawing : PluginBase, IMapOverlaySource
	{
		public override string Id => "drawing";
		public override string Version => "1.0.0";
		public IEnumerable<MapOverlay> GetMapOverlays() =>
		[
			new("always", "Always", "Drawing.dll", "Drawing.Always"),
			new("tokens", "Tokens", "Drawing.dll", "Drawing.Tokens") { Requires = "tokens", Packages = ["drawing.moved", "no name"] },
		];
	}

	private sealed class Broken : PluginBase, IMapViewSource
	{
		public override string Id => "broken";
		public override string Version => "1.0.0";
		public IEnumerable<MapView> GetMapViews() => throw new InvalidOperationException("no views today");
	}

	private sealed class Working : PluginBase, IMapViewSource
	{
		public override string Id => "working";
		public override string Version => "1.0.0";
		public IEnumerable<MapView> GetMapViews() => [new("plain", "Plain", "Working.dll", "Working.View")];
	}
}
