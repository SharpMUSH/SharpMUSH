using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>map_layers:</c> block: kinds of layer for the World map (format 1.34).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>map_layers:</c>; below it the block is ignored.</summary>
	public static PackageFormatVersion MapLayersFormat { get; } = new(1, 34);

	/// <summary>The most kinds of map layer one package may bring.</summary>
	public const int MaxPackageMapLayers = 24;

	/// <summary>What is text whatever it looks like, so an id or a name of digits stays one.</summary>
	private static readonly IReadOnlySet<string> MapLayerTexts = Keys("id", "name", "file", "from", "draw", "type", "lies");

	/// <summary>
	/// Reads <c>map_layers:</c>, in a softcode or a tile map package. A picture one names is read later
	/// (<see cref="PackageThemeFiles"/>).
	/// </summary>
	private static IReadOnlyList<MapLayerKind> ReadMapLayers(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (doc.GetValueOrDefault("map_layers") is not { } node)
		{
			return [];
		}

		if (format.Major == MapLayersFormat.Major && format.Minor < MapLayersFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning("map_layers",
				$"'map_layers' needs format {MapLayersFormat} or later and is ignored; set format: \"{MapLayersFormat}\"."));
			return [];
		}

		if (kind is not (PackageKind.Softcode or PackageKind.TileMap))
		{
			issues.Add(PackageManifestIssue.Error("map_layers", "Only a softcode or a tile map package has 'map_layers'."));
			return [];
		}

		if (node is not List<object> { Count: > 0 and <= MaxPackageMapLayers } entries)
		{
			issues.Add(PackageManifestIssue.Error("map_layers", $"'map_layers' must be a list of 1 to {MaxPackageMapLayers} kinds of map layer."));
			return [];
		}

		var kinds = new List<MapLayerKind>();
		for (var index = 0; index < entries.Count; index++)
		{
			var path = $"map_layers[{index}]";
			if (Json(entries[index], null) is not JsonObject given)
			{
				issues.Add(PackageManifestIssue.Error(path, "Entry must be a mapping."));
				continue;
			}

			switch (MapLayerKindJson.Read(given))
			{
				case MapLayerKind read when Refused(read, kinds) is { } refused:
					issues.Add(PackageManifestIssue.Error(path, refused));
					break;
				case MapLayerKind read:
					kinds.Add(read with { Name = read.Name ?? read.Id });
					break;
				case Error<string> error:
					issues.Add(PackageManifestIssue.Error(path, error.Value));
					break;
			}
		}

		return kinds;
	}

	private static string? Refused(MapLayerKind kind, List<MapLayerKind> before) =>
		kind.Package is not null ? $"'id' is the kind's own name: on a map it is <package>/{kind.Id.Split('/')[^1]}."
		: before.Any(other => other.Id == kind.Id) ? $"The kind '{kind.Id}' is listed twice."
		: kind.Parts.Any(part => part.Drawing == MapDrawing.Script) ? "Only a plugin draws with a script, through the slot engine/map-effect."
		: kind.Parts.Select(part => part.Picture).OfType<MapPartPicture>().FirstOrDefault(picture => picture.Content is not null || !IsLayerPicture(picture.File)) is { } picture
			? $"'{picture.File}' is not the path of a PNG or WebP picture in the package."
		: null;

	private static bool IsLayerPicture(string file) => TilePictureEndings.Any(ending => file.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
		&& PackageFilePath.Normalize(file) == file && PackageThemeFiles.SafePath().IsMatch(file);

	/// <summary>A YAML node as the JSON it stands for: the parser gives every plain value as text.</summary>
	private static JsonNode? Json(object? node, string? key) => node switch
	{
		Dictionary<object, object> map => new JsonObject(map.Select(entry => KeyValuePair.Create(entry.Key.ToString() ?? "", Json(entry.Value, entry.Key.ToString())))),
		List<object> list => new JsonArray([.. list.Select(item => Json(item, key))]),
		null => null,
		_ when key is not null && MapLayerTexts.Contains(key) => JsonValue.Create(node.ToString()),
		_ => node.ToString() switch
		{
			"true" => JsonValue.Create(true),
			"false" => JsonValue.Create(false),
			{ } text when double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) => JsonValue.Create(number),
			var text => JsonValue.Create(text),
		},
	};
}
