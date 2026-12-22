namespace SharpMUSH.Plugins.World.Common;

/// <summary>
/// The fields a <c>world…</c> function was asked for: names of <typeparamref name="T"/>'s members in any case, with spaces
/// between, no more of them than there are fields. The word <c>json</c> among them asks for them as JSON, and alone, for
/// every field in <c>all</c>.
/// </summary>
public sealed record WorldFieldList<T>(IReadOnlyList<T> Fields, bool Json) where T : struct, Enum
{
	private const string JsonWord = "json";

	private static readonly Dictionary<string, T> ByName =
		Enum.GetValues<T>().ToDictionary(field => field.ToString().ToLowerInvariant(), StringComparer.OrdinalIgnoreCase);

	/// <summary>A field as a caller names it.</summary>
	public static string Name(T field) => field.ToString().ToLowerInvariant();

	/// <summary>The fields <paramref name="text"/> names, or <paramref name="fallback"/> for no text; null when one names none, or there are too many.</summary>
	public static WorldFieldList<T>? Parse(string text, T fallback, IReadOnlyList<T> all)
	{
		var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		var names = words.Where(word => !word.Equals(JsonWord, StringComparison.OrdinalIgnoreCase)).ToArray();
		if (names.Length > ByName.Count || !names.All(ByName.ContainsKey)) return null;
		var json = names.Length < words.Length;
		return names.Length > 0
			? new WorldFieldList<T>([.. names.Select(name => ByName[name])], json)
			: new WorldFieldList<T>(json ? all : [fallback], json);
	}

	/// <summary>The fields <paramref name="text"/> names, where <c>json</c> alone means every one there is.</summary>
	public static WorldFieldList<T>? Parse(string text, T fallback) => Parse(text, fallback, Enum.GetValues<T>());
}
