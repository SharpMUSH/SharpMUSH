using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Reality;

/// <summary>The realities of a map someone may look at, and the one they look at.</summary>
/// <param name="Shown">The one drawn; null when reality is disabled or they share none with the map, and the ordinary land is.</param>
/// <param name="Perceived">Every one they perceive the map in, in the order <c>@reality/list</c> gives.</param>
public sealed record MapRealityChoice(string? Shown, IReadOnlyList<string> Perceived)
{
	/// <summary>The ordinary land alone.</summary>
	public static readonly MapRealityChoice Ordinary = new(null, []);

	/// <summary>
	/// The realities <paramref name="viewer"/> perceives <paramref name="map"/> in, and which of them is drawn:
	/// <paramref name="asked"/> when it is one of them, else the one they last chose, else the first they are present in,
	/// else the first.
	/// </summary>
	public static async ValueTask<MapRealityChoice> OfAsync(IRealityLayers layers, IAttributeService attributes, AnySharpObject viewer,
		AnySharpObject map, string? asked = null, CancellationToken ct = default)
	{
		var perceived = await layers.PerceivedAsync(viewer.Object().DBRef, map.Object().DBRef, ct);
		if (perceived.Count < 2) return perceived.Count == 0 ? Ordinary : new(perceived[0], perceived);
		return new(Of(asked) ?? Of(await ChosenAsync(attributes, viewer))
			?? (await layers.PresentAsync(viewer.Object().DBRef, map.Object().DBRef, ct)).FirstOrDefault(perceived.Contains) ?? perceived[0], perceived);

		string? Of(string? name) => perceived.FirstOrDefault(layer => string.Equals(layer, name?.Trim(), StringComparison.OrdinalIgnoreCase));
	}

	private static async ValueTask<string?> ChosenAsync(IAttributeService attributes, AnySharpObject viewer) =>
		await attributes.GetAttributeAsync(viewer, viewer, MapPreferences.RealityAttribute, IAttributeService.AttributeMode.Read, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
			? chain[^1].Value.ToPlainText()
			: null;
}
