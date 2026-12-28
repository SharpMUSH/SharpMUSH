using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// Where a map keeps what differs in one reality: a branch of its own attributes, <c>MAP`REALITY`&lt;layer&gt;</c>, that
/// repeats the map's tree. The branch's own value is what the reality is called in the World map's switch.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class MapRealities
{
	/// <summary>The attribute whose leaves are a map's realities.</summary>
	public const string Attribute = "MAP`REALITY";

	/// <summary>What a branch holds where the ordinary setting is not to count in the reality.</summary>
	public const string None = "none";

	/// <summary>What asks for the map as it is for every reality, the ordinary settings and places alone, where a reality is named. Only a builder is given it.</summary>
	public const string Every = "*";

	private const string Tree = "MAP`";

	/// <summary>The attribute that names <paramref name="reality"/> and holds its settings.</summary>
	public static string Of(string reality) => $"{Attribute}`{reality.ToUpperInvariant()}";

	/// <summary>Where <paramref name="name"/>, a setting under <c>MAP`</c>, is for <paramref name="reality"/>; the setting itself for null.</summary>
	public static string Branch(string? reality, string name) => reality is null ? name : $"{Of(reality)}`{name[Tree.Length..]}";

	/// <summary>The setting that <paramref name="own"/>, what follows <see cref="Of"/> in an attribute's name, takes the place of.</summary>
	public static string Setting(string own) => Tree + own;

	/// <summary>Whether <paramref name="value"/> takes the ordinary setting away.</summary>
	public static bool IsNone(string? value) => string.Equals(value?.Trim(), None, StringComparison.OrdinalIgnoreCase);
}
