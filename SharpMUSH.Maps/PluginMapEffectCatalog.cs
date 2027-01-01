using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Maps;

/// <summary>
/// The kinds of map effect that plugins of this start draw with a script of their own (<see cref="IMapEffectKindSource"/>). A
/// shipped plugin's are always offered; an installed plugin's while <c>allow_browser_code</c> is on.
/// </summary>
public sealed class PluginMapEffectCatalog(PluginCatalog plugins, IOptionsWrapper<SharpMUSHOptions> options, ILogger<PluginMapEffectCatalog> logger)
{
	/// <param name="Folder">The plugin's folder, which names it in the script's address.</param>
	/// <param name="ShippedFile">The script on disk, for a plugin the server ships; null for an installed one.</param>
	private sealed record Entry(MapEffectKind Kind, string Folder, string Script, string? ShippedFile);

	private readonly Lazy<IReadOnlyList<Entry>> _entries = new(() => Read(plugins, logger));

	/// <summary>The kinds to offer now, each as <c>plugin/kind</c>, their scripts' addresses set.</summary>
	public IReadOnlyList<MapEffectKind> Offered =>
		[.. _entries.Value.Where(entry => entry.ShippedFile is not null || options.CurrentValue.Database.AllowBrowserCode).Select(entry => entry.Kind)];

	/// <summary>The path of the script a shipped plugin's effect names, or null when none names it.</summary>
	public string? ShippedScript(string plugin, string script) =>
		_entries.Value.FirstOrDefault(entry => entry.ShippedFile is not null && string.Equals(entry.Folder, plugin, StringComparison.Ordinal)
			&& string.Equals(entry.Script, script, StringComparison.Ordinal))?.ShippedFile;

	private static IReadOnlyList<Entry> Read(PluginCatalog plugins, ILogger logger)
	{
		var entries = new List<Entry>();
		foreach (var (plugin, source) in plugins.MapEffectKindSources)
		{
			try
			{
				foreach (var effect in source.GetMapEffects())
				{
					switch (EntryOf(plugin, effect))
					{
						case Entry entry when entries.All(other => other.Kind.Id != entry.Kind.Id): entries.Add(entry); break;
						case Entry entry: logger.LogWarning("Plugin '{Id}' gives the map effect '{Effect}' twice; the first is used.", plugin.Id, entry.Kind.Id); break;
						case Error<string> error: logger.LogWarning("Plugin '{Id}' gives the map effect '{Effect}', which cannot be used: {Problem}", plugin.Id, effect.Kind.Id, error.Value); break;
					}
				}
			}
			catch (Exception ex)
			{
				logger.LogWarning(ex, "Plugin '{Id}' threw while giving its map effects; skipping the rest.", plugin.Id);
			}
		}

		return entries;

		Result<Entry> EntryOf(IPlugin plugin, MapEffect effect)
		{
			if (Path.GetFileName(effect.Script) != effect.Script || !effect.Script.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
				return new Error<string>($"'{effect.Script}' is not the name of a .js file in the plugin's own folder.");
			// Held to what a package's kinds are, so no view is asked for more than it can draw.
			var written = MapEffectKindJson.Write(effect.Kind with { Id = $"{plugin.Id}/{effect.Kind.Id}" }, pictures: true).ToJsonString();
			return MapEffectKindJson.Read(JsonNode.Parse(written)!.AsObject()) switch
			{
				MapEffectKind kind when kind.Parts.Any(part => part.Drawing == MapDrawing.Script) => Placed(plugin, effect, kind),
				MapEffectKind => new Error<string>("None of its parts is drawn by the script."),
				Error<string> error => error,
			};
		}

		Entry Placed(IPlugin plugin, MapEffect effect, MapEffectKind kind)
		{
			var boot = plugins.Entries.FirstOrDefault(entry => entry.Status == PluginBootStatus.Loaded && string.Equals(entry.Id, plugin.Id, StringComparison.OrdinalIgnoreCase));
			var folder = boot is { Directory.Length: > 0 } ? Path.GetFileName(Path.TrimEndingDirectorySeparator(boot.Directory)) : plugin.Id;
			var file = boot is { Origin: PluginOrigin.BuiltIn, Directory.Length: > 0 } ? Path.GetFullPath(Path.Combine(boot.Directory, effect.Script)) : null;
			// A new version of the plugin has a new address, so no browser keeps the last one's script.
			var address = $"/api/plugins/{Uri.EscapeDataString(folder)}/map/{Uri.EscapeDataString(effect.Script)}?v={Uri.EscapeDataString(plugin.Version)}";
			return new Entry(kind with
			{
				Name = kind.Name ?? effect.Kind.Id,
				Parts = [.. kind.Parts.Select(part => part.Drawing == MapDrawing.Script ? part with { Script = address } : part)],
			}, folder, effect.Script, file);
		}
	}
}
