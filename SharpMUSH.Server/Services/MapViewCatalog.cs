using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Play;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// What the plugins this start loaded add to <c>/map</c>: ways of drawing it (<see cref="IMapViewSource"/>) and what is drawn on
/// the flat map (<see cref="IMapOverlaySource"/>). A shipped plugin's component is the server's own code and is always
/// offered; an installed plugin's is offered while <c>allow_browser_code</c> is on, as its other browser components are.
/// </summary>
public sealed class MapViewCatalog(PluginCatalog plugins, IPackageRegistryService registry, IOptionsWrapper<SharpMUSHOptions> options, ILogger<MapViewCatalog> logger)
{
	/// <summary>A component of a plugin, in the file that holds it.</summary>
	/// <param name="Offer">What the browser is told of it.</param>
	/// <param name="Folder">The plugin's folder, which names it in the assembly's address.</param>
	/// <param name="ShippedFile">The assembly on disk, for a plugin the server ships; null for an installed one.</param>
	private sealed record Entry<T>(T Offer, string Folder, string Assembly, string? ShippedFile);

	private sealed record OfferedOverlay(MapOverlayDto Overlay, string? Requires);

	private readonly Lazy<IReadOnlyList<Entry<MapViewDto>>> _views = new(() => Read(plugins, logger, plugins.MapViewSources,
		source => source.GetMapViews(), view => view.Assembly,
		(plugin, view, address) => new MapViewDto($"{plugin}/{view.Key}", view.Label, address, view.ComponentType) { Overlays = view.Overlays }));

	private readonly Lazy<IReadOnlyList<Entry<OfferedOverlay>>> _overlays = new(() => Read(plugins, logger, plugins.MapOverlaySources,
		source => source.GetMapOverlays(), overlay => overlay.Assembly,
		(plugin, overlay, address) => new OfferedOverlay(new MapOverlayDto($"{plugin}/{overlay.Key}", overlay.Label, address, overlay.ComponentType,
			[.. overlay.Packages.Where(PlayPackageNames.IsPattern)]), overlay.Requires)));

	/// <summary>The views to offer a reader now.</summary>
	public IReadOnlyList<MapViewDto> Offered => OfferedOf(_views.Value);

	/// <summary>What to draw on a reader's flat map now: the overlays whose package, when they name one, is installed.</summary>
	public async Task<IReadOnlyList<MapOverlayDto>> OverlaysAsync()
	{
		var offered = new List<MapOverlayDto>();
		foreach (var (overlay, requires) in OfferedOf(_overlays.Value))
		{
			if (requires is null || await registry.GetInstalledPackageAsync(requires) is InstalledPackageRecord) offered.Add(overlay);
		}
		return offered;
	}

	/// <summary>The path of the assembly a shipped plugin's view or overlay names, or null when none names it.</summary>
	public string? ShippedAssembly(string plugin, string assembly) =>
		ShippedIn(_views.Value, plugin, assembly) ?? ShippedIn(_overlays.Value, plugin, assembly);

	private IReadOnlyList<T> OfferedOf<T>(IReadOnlyList<Entry<T>> entries) =>
		[.. entries.Where(entry => entry.ShippedFile is not null || options.CurrentValue.Database.AllowBrowserCode).Select(entry => entry.Offer)];

	private static string? ShippedIn<T>(IReadOnlyList<Entry<T>> entries, string plugin, string assembly) =>
		entries.FirstOrDefault(entry => entry.ShippedFile is not null
			&& string.Equals(entry.Folder, plugin, StringComparison.Ordinal)
			&& string.Equals(entry.Assembly, assembly, StringComparison.Ordinal))?.ShippedFile;

	private static IReadOnlyList<Entry<TOffer>> Read<TSource, TItem, TOffer>(PluginCatalog plugins, ILogger logger,
		IReadOnlyList<(IPlugin Plugin, TSource Source)> sources, Func<TSource, IEnumerable<TItem>> items, Func<TItem, string> assemblyOf,
		Func<string, TItem, string, TOffer> offer)
	{
		var entries = new List<Entry<TOffer>>();
		foreach (var (plugin, source) in sources)
		{
			try
			{
				entries.AddRange(items(source).Select(item => EntryOf(plugin, item)));
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "Plugin '{Id}' threw while giving what it adds to the World map; skipping it.", plugin.Id);
			}
		}

		return entries;

		Entry<TOffer> EntryOf(IPlugin plugin, TItem item)
		{
			var assembly = assemblyOf(item);
			var boot = plugins.Entries.FirstOrDefault(entry => string.Equals(entry.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));
			var folder = boot is { Directory.Length: > 0 }
				? Path.GetFileName(Path.TrimEndingDirectorySeparator(boot.Directory))
				: plugin.Id;
			// Only a file directly in the plugin's own folder: the name comes from the plugin.
			var file = boot is { Origin: PluginOrigin.BuiltIn, Directory.Length: > 0 } && Path.GetFileName(assembly) == assembly
				? Path.GetFullPath(Path.Combine(boot.Directory, assembly))
				: null;
			return new Entry<TOffer>(
				offer(plugin.Id, item, $"api/plugins/{Uri.EscapeDataString(folder)}/ui/{Uri.EscapeDataString(assembly)}"),
				folder, assembly, file);
		}
	}
}
