using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The World map views the plugins this start loaded add to <c>/map</c> (<see cref="IMapViewSource"/>). A shipped
/// plugin's view is the server's own code and is always offered; an installed plugin's is offered while
/// <c>allow_browser_code</c> is on, as its other browser components are.
/// </summary>
public sealed class MapViewCatalog(PluginCatalog plugins, IOptionsWrapper<SharpMUSHOptions> options, ILogger<MapViewCatalog> logger)
{
	/// <param name="Folder">The plugin's folder, which names it in the assembly's address.</param>
	/// <param name="ShippedFile">The assembly on disk, for a plugin the server ships; null for an installed one.</param>
	private sealed record Entry(MapViewDto View, string Folder, string Assembly, string? ShippedFile);

	private readonly Lazy<IReadOnlyList<Entry>> _entries = new(() => Read(plugins, logger));

	/// <summary>The views to offer a reader now.</summary>
	public IReadOnlyList<MapViewDto> Offered =>
		[.. _entries.Value.Where(entry => entry.ShippedFile is not null || options.CurrentValue.Database.AllowBrowserCode).Select(entry => entry.View)];

	/// <summary>The path of the assembly a shipped plugin's view names, or null when no such view names it.</summary>
	public string? ShippedAssembly(string plugin, string assembly) =>
		_entries.Value.FirstOrDefault(entry => entry.ShippedFile is not null
			&& string.Equals(entry.Folder, plugin, StringComparison.Ordinal)
			&& string.Equals(entry.Assembly, assembly, StringComparison.Ordinal))?.ShippedFile;

	private static IReadOnlyList<Entry> Read(PluginCatalog plugins, ILogger logger)
	{
		var entries = new List<Entry>();
		foreach (var (plugin, source) in plugins.MapViewSources)
		{
			try
			{
				entries.AddRange(source.GetMapViews().Select(view => EntryOf(plugin, view)));
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "Plugin '{Id}' threw while giving its World map views; skipping them.", plugin.Id);
			}
		}

		return entries;

		Entry EntryOf(IPlugin plugin, MapView view)
		{
			var boot = plugins.Entries.FirstOrDefault(entry => string.Equals(entry.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));
			var folder = boot is { Directory.Length: > 0 }
				? Path.GetFileName(Path.TrimEndingDirectorySeparator(boot.Directory))
				: plugin.Id;
			// Only a file directly in the plugin's own folder: the name comes from the plugin.
			var file = boot is { Origin: PluginOrigin.BuiltIn, Directory.Length: > 0 } && Path.GetFileName(view.Assembly) == view.Assembly
				? Path.GetFullPath(Path.Combine(boot.Directory, view.Assembly))
				: null;
			return new Entry(
				new MapViewDto($"{plugin.Id}/{view.Key}", view.Label,
					$"api/plugins/{Uri.EscapeDataString(folder)}/ui/{Uri.EscapeDataString(view.Assembly)}", view.ComponentType),
				folder, view.Assembly, file);
		}
	}
}
