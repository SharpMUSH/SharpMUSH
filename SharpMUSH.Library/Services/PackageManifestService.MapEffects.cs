using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>map_effects:</c> block: kinds of effect for the World map (format 1.34).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>map_effects:</c>; below it the block is ignored.</summary>
	public static PackageFormatVersion MapEffectsFormat { get; } = new(1, 34);

	/// <summary>The most kinds of map effect one package may bring.</summary>
	public const int MaxPackageMapEffects = 24;

	/// <summary>
	/// What is text whatever it looks like, so an id, a name or a colour of digits stays one. What <c>set</c> and
	/// <c>default</c> hold is read as the setting it is for.
	/// </summary>
	private static readonly IReadOnlySet<string> MapEffectTexts = Keys("id", "name", "file", "from", "draw", "type", "lies", "set", "default");

	/// <summary>
	/// Reads <c>map_effects:</c>, in a softcode or a tile map package. A picture one names is read later
	/// (<see cref="PackageThemeFiles"/>).
	/// </summary>
	private static IReadOnlyList<MapEffectKind> ReadMapEffects(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (doc.GetValueOrDefault("map_effects") is not { } node)
		{
			return [];
		}

		if (format.Major == MapEffectsFormat.Major && format.Minor < MapEffectsFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning("map_effects",
				$"'map_effects' needs format {MapEffectsFormat} or later and is ignored; set format: \"{MapEffectsFormat}\"."));
			return [];
		}

		if (kind is not (PackageKind.Softcode or PackageKind.TileMap))
		{
			issues.Add(PackageManifestIssue.Error("map_effects", "Only a softcode or a tile map package has 'map_effects'."));
			return [];
		}

		if (node is not List<object> { Count: > 0 and <= MaxPackageMapEffects } entries)
		{
			issues.Add(PackageManifestIssue.Error("map_effects", $"'map_effects' must be a list of 1 to {MaxPackageMapEffects} kinds of map effect."));
			return [];
		}

		var kinds = new List<MapEffectKind>();
		for (var index = 0; index < entries.Count; index++)
		{
			var path = $"map_effects[{index}]";
			if (Json(entries[index], null) is not JsonObject given)
			{
				issues.Add(PackageManifestIssue.Error(path, "Entry must be a mapping."));
				continue;
			}

			switch (MapEffectKindJson.Read(given))
			{
				case MapEffectKind read when Refused(read, kinds) is { } refused:
					issues.Add(PackageManifestIssue.Error(path, refused));
					break;
				case MapEffectKind read:
					kinds.Add(read with { Name = read.Name ?? read.Id });
					break;
				case Error<string> error:
					issues.Add(PackageManifestIssue.Error(path, error.Value));
					break;
			}
		}

		return kinds;
	}

	private static string? Refused(MapEffectKind kind, List<MapEffectKind> before) =>
		kind.Package is not null ? $"'id' is the kind's own name: on a map it is <package>/{kind.Id.Split('/')[^1]}."
		: before.Any(other => other.Id == kind.Id) ? $"The kind '{kind.Id}' is listed twice."
		: kind.Parts.Any(part => part.Drawing == MapDrawing.Script) ? "Only a plugin draws with a script, through the slot engine/map-effect-kind."
		: kind.Parts.Select(part => part.Picture).OfType<MapPartPicture>().FirstOrDefault(picture => picture.Content is not null || !IsEffectPicture(picture.File)) is { } picture
			? $"'{picture.File}' is not the path of a PNG or WebP picture in the package."
		: null;

	private static bool IsEffectPicture(string file) => TilePictureEndings.Any(ending => file.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
		&& PackageFilePath.Normalize(file) == file && PackageThemeFiles.SafePath().IsMatch(file);

	/// <summary>A YAML node as the JSON it stands for: the parser gives every plain value as text.</summary>
	private static JsonNode? Json(object? node, string? key) => node switch
	{
		Dictionary<object, object> map => new JsonObject(map.Select(entry => KeyValuePair.Create(entry.Key.ToString() ?? "", Json(entry.Value, key is "set" ? key : entry.Key.ToString())))),
		List<object> list => new JsonArray([.. list.Select(item => Json(item, key))]),
		null => null,
		_ when key is not null && MapEffectTexts.Contains(key) => JsonValue.Create(node.ToString()),
		_ => node.ToString() switch
		{
			"true" => JsonValue.Create(true),
			"false" => JsonValue.Create(false),
			{ } text when double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number) => JsonValue.Create(number),
			var text => JsonValue.Create(text),
		},
	};
}
