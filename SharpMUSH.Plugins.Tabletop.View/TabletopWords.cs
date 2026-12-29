using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>
/// The files this assembly carries, since the plugin serves none of its own: the overlay's words in the reader's language, its style and
/// its script.
/// </summary>
public static class TabletopWords
{
	private static readonly Lazy<JsonElement> All = new(() =>
	{
		using var document = JsonDocument.Parse(File("strings.json"));
		return document.RootElement.Clone();
	});

	public static string Style { get; } = File("tabletop.css");

	/// <summary>The script as an address a module can be imported from.</summary>
	public static string Script { get; } = "data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(File("tabletop.js")));

	/// <summary>The words for <paramref name="culture"/>, the language it is a kind of, or English: a JSON object of text by name.</summary>
	public static JsonElement For(CultureInfo culture)
	{
		for (var at = culture; at.Name.Length > 0; at = at.Parent)
		{
			if (All.Value.TryGetProperty(at.Name, out var words)) return words;
		}
		return All.Value.GetProperty("en");
	}

	/// <summary>A text by its name, with what it is given put in.</summary>
	public static string Text(JsonElement words, string name, params object[] given) => string.Format(CultureInfo.CurrentCulture, words.GetProperty(name).GetString()!, given);

	private static string File(string name)
	{
		using var stream = typeof(TabletopWords).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"This assembly was built without {name}.");
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}
}
