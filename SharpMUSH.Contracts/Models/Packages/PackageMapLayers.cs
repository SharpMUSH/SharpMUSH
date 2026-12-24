using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>One kind of map layer's line in a plan (<c>map_layers:</c>, format 1.34).</summary>
/// <param name="Kind">The kind: the new version's, or the installed one's for a removal, without its pictures' bytes.</param>
/// <param name="Action">What the apply does with it.</param>
public sealed record PackageMapLayerChange(MapLayerKind Kind, PackageThemeAction Action)
{
	/// <summary>
	/// What going from the kinds <paramref name="before"/> to those in <paramref name="after"/> does: the new version's in
	/// its order, then those it no longer has.
	/// </summary>
	public static IReadOnlyList<PackageMapLayerChange> Compute(IReadOnlyList<MapLayerKind> before, IReadOnlyList<MapLayerKind> after) =>
	[
		.. after.Select(kind => new PackageMapLayerChange(kind.Bare(), before.Any(was => was.Id == kind.Id) ? PackageThemeAction.Update : PackageThemeAction.Add)),
		.. before.Where(was => after.All(kind => kind.Id != was.Id)).Select(was => new PackageMapLayerChange(was.Bare(), PackageThemeAction.Remove)),
	];
}

/// <summary>The stored form of the kinds of map layer a package brought, as a registry row keeps them.</summary>
public static class PackageMapLayersJson
{
	public static string? ToJson(IReadOnlyList<MapLayerKind>? kinds) => kinds is not { Count: > 0 } ? null
		: new JsonArray([.. kinds.Select(kind => (JsonNode)MapLayerKindJson.Write(kind, pictures: true))]).ToJsonString();

	/// <summary>Reads what <see cref="ToJson"/> wrote, leaving out any kind this server cannot draw.</summary>
	public static IReadOnlyList<MapLayerKind> FromJson(string? json)
	{
		if (string.IsNullOrEmpty(json)) return [];
		try
		{
			return JsonNode.Parse(json) is JsonArray kinds
				? [.. kinds.OfType<JsonObject>().Select(kind => MapLayerKindJson.Read(kind) is MapLayerKind read ? read : null).OfType<MapLayerKind>()] : [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}
