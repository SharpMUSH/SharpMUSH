using System.Globalization;
using System.Text.Json;

namespace SharpMUSH.Plugins.Map3D;

/// <summary>
/// The view's words in the reader's language, from the <c>strings.json</c> this assembly carries: the language itself,
/// else the one it is a kind of, else English.
/// </summary>
public static class ViewStrings
{
	private static readonly Lazy<JsonElement> _all = new(() =>
	{
		using var stream = typeof(ViewStrings).Assembly.GetManifestResourceStream("strings.json")!;
		using var document = JsonDocument.Parse(stream);
		return document.RootElement.Clone();
	});

	/// <summary>The words for <paramref name="culture"/>: a JSON object of text by name.</summary>
	public static JsonElement For(CultureInfo culture)
	{
		for (var at = culture; at.Name.Length > 0; at = at.Parent)
		{
			if (_all.Value.TryGetProperty(at.Name, out var words)) return words;
		}

		return _all.Value.GetProperty("en");
	}
}
