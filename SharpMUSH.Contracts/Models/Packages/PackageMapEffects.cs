using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>One kind of map effect's line in a plan (<c>map_effects:</c>, format 1.34).</summary>
/// <param name="Kind">The kind: the new version's, or the installed one's for a removal, without its pictures' bytes.</param>
/// <param name="Action">What the apply does with it.</param>
public sealed record PackageMapEffectChange(MapEffectKind Kind, PackageThemeAction Action)
{
	/// <summary>
	/// What going from the kinds <paramref name="before"/> to those in <paramref name="after"/> does: the new version's in
	/// its order, then those it no longer has.
	/// </summary>
	public static IReadOnlyList<PackageMapEffectChange> Compute(IReadOnlyList<MapEffectKind> before, IReadOnlyList<MapEffectKind> after) =>
	[
		.. after.Select(kind => new PackageMapEffectChange(kind.Bare(), before.Any(was => was.Id == kind.Id) ? PackageThemeAction.Update : PackageThemeAction.Add)),
		.. before.Where(was => after.All(kind => kind.Id != was.Id)).Select(was => new PackageMapEffectChange(was.Bare(), PackageThemeAction.Remove)),
	];
}

/// <summary>The stored form of the kinds of map effect a package brought, as a registry row keeps them.</summary>
public static class PackageMapEffectsJson
{
	public static string? ToJson(IReadOnlyList<MapEffectKind>? kinds) => kinds is not { Count: > 0 } ? null
		: new JsonArray([.. kinds.Select(kind => (JsonNode)MapEffectKindJson.Write(kind, pictures: true))]).ToJsonString();

	/// <summary>Reads what <see cref="ToJson"/> wrote, leaving out any kind this server cannot draw.</summary>
	public static IReadOnlyList<MapEffectKind> FromJson(string? json)
	{
		if (string.IsNullOrEmpty(json)) return [];
		try
		{
			return JsonNode.Parse(json) is JsonArray kinds
				? [.. kinds.OfType<JsonObject>().Select(kind => MapEffectKindJson.Read(kind) is MapEffectKind read ? read : null).OfType<MapEffectKind>()] : [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}
