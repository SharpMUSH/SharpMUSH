using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Reality;

/// <param name="Aliases">
/// Other names for layers, each to the layer it names: an imported game's own name for a level the import made a
/// differently named layer, such as RhostMUSH's <c>Real</c> for <c>normal</c>. Null when there are none.
/// </param>
public sealed record RealityConfiguration(int Version, bool Enabled, string[] Layers, Dictionary<string, string>? Aliases = null)
{
	/// <summary>
	/// The attribute that describes things on a layer, each to its layer, as an imported game's levels named them
	/// (RhostMUSH's <c>rxdesc()</c> reads it). A layer with none uses <c>DESCRIBE</c>. Null when there are none.
	/// </summary>
	public Dictionary<string, string>? Descriptions { get; init; }

	public static RealityConfiguration Default => new(1, false, ["normal"]);

	/// <summary>The layer <paramref name="name"/> names, itself or through an alias, or null when it names none.</summary>
	public string? Layer(string name)
	{
		var lower = name.Trim().ToLowerInvariant();
		return Layers.Contains(lower) ? lower
			: Aliases?.GetValueOrDefault(lower) is { } aliased && Layers.Contains(aliased) ? aliased
			: null;
	}

	/// <summary>The attribute that describes things on <paramref name="layer"/>.</summary>
	public string DescriptionOf(string layer) => Descriptions?.GetValueOrDefault(layer) ?? "DESCRIBE";
}

public sealed record ObjectReality(int Version, DBRef Object, string[] Receive, string[] Transmit,
	Dictionary<string, string> Descriptions)
{
	public static ObjectReality Default(DBRef obj) => new(1, obj, ["normal"], ["normal"], []);
}

public interface IRealityPolicy
{
	ValueTask<bool> CanPerceiveAsync(DBRef receiver, DBRef target, CancellationToken ct = default);
	ValueTask<bool> IsEnabledAsync(CancellationToken ct = default);
	ValueTask<string?> DescriptionAttributeAsync(DBRef receiver, DBRef target, CancellationToken ct = default);
}

/// <summary>Which layers of reality there are, and which of them two objects share. Every list is in the order <c>@reality/list</c> gives.</summary>
public interface IRealityLayers
{
	/// <summary>The layer <paramref name="name"/> names, itself or through an alias.</summary>
	ValueTask<Found<string>> LayerAsync(string name, CancellationToken ct = default);

	/// <summary>The layers <paramref name="receiver"/> receives and <paramref name="target"/> transmits; none while reality is disabled.</summary>
	ValueTask<IReadOnlyList<string>> PerceivedAsync(DBRef receiver, DBRef target, CancellationToken ct = default);

	/// <summary>
	/// The layers of <see cref="PerceivedAsync"/> that <paramref name="receiver"/> also transmits: the realities of
	/// <paramref name="target"/> it is present in; none while reality is disabled.
	/// </summary>
	ValueTask<IReadOnlyList<string>> PresentAsync(DBRef receiver, DBRef target, CancellationToken ct = default);

	/// <summary>The layers <paramref name="target"/> transmits, whether or not reality is enabled.</summary>
	ValueTask<IReadOnlyList<string>> TransmittedAsync(DBRef target, CancellationToken ct = default);

	/// <summary>
	/// Makes <paramref name="target"/> transmit the layers <paramref name="source"/> does, only those among
	/// <paramref name="among"/> when it is given; what it receives stays.
	/// </summary>
	ValueTask TransmitAsAsync(DBRef target, DBRef source, IReadOnlyCollection<string>? among = null, CancellationToken ct = default);
}

/// <summary>Optional request-scoped observation support; implementations keep receiver state only for one scan.</summary>
public interface IRealityObservationProvider
{
	ValueTask<Func<DBRef, CancellationToken, ValueTask<bool>>> ObserveAsync(DBRef receiver, CancellationToken ct = default);
}
