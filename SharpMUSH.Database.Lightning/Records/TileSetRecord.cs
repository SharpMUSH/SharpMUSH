namespace SharpMUSH.Database.Lightning.Records;

/// <summary>An installed tile set. Keyed by its package and its id.</summary>
public sealed record TileSetRecord
{
	/// <summary>Where it stands among the installed sets.</summary>
	public int Order { get; init; }
	public string Name { get; init; } = "";

	/// <summary>The format of the package manifest it came from.</summary>
	public string Format { get; init; } = "";

	/// <summary>Its entry in the manifest, as JSON.</summary>
	public string Source { get; init; } = "";

	/// <summary>The hash of each picture, by its path in the package.</summary>
	public Dictionary<string, string> Pictures { get; init; } = [];
	public List<string>? Authors { get; init; }
	public string? License { get; init; }
	public string? Homepage { get; init; }
}
