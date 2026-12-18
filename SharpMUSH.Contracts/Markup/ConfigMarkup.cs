using System.Text.Json;
using MarkupString;
using SharpMUSH.Configuration;

namespace SharpMUSH.Library.Markup;

/// <summary>
/// The stored text of a formatted configuration option (<c>SharpConfig Markup</c>), such as <c>wall_prefix</c>.
/// Text with no formatting is stored as itself, so <c>mush.cnf</c>, the options document and every value set before
/// an option took formatting read unchanged; formatted text is stored as a serialized <see cref="MarkupText"/>.
/// </summary>
public static class ConfigMarkup
{
	/// <summary>
	/// The text to store for <paramref name="text"/>: its plain text when it carries no formatting and reads back as
	/// itself, else its serialized form. Plain text that happens to read as a serialized value is serialized too, so
	/// it reads back as it was written.
	/// </summary>
	public static string Store(MarkupText text)
	{
		var plain = text.Text;
		return text.Runs.IsEmpty && Read(plain) is { Runs.IsEmpty: true } read && read.Text == plain
			? plain
			: MarkupTextSerializer.Serialize(text);
	}

	/// <summary>
	/// An option's value as <c>config()</c> and <c>@config</c> give it: a formatted option's text with its formatting,
	/// anything else as <see cref="ConfigValueDisplay.Format"/> writes it.
	/// </summary>
	public static MarkupText Display(object? value, SharpConfigAttribute option)
		=> option.Markup ? Read(value as string) : MarkupText.Plain(ConfigValueDisplay.Format(value, option));

	/// <summary>The formatted text stored as <paramref name="stored"/>; text that is not a serialized value, as written.</summary>
	public static MarkupText Read(string? stored)
	{
		if (string.IsNullOrEmpty(stored))
		{
			return MarkupText.Empty;
		}

		if (!stored.StartsWith('{'))
		{
			return MarkupText.Plain(stored);
		}

		try
		{
			return MarkupTextSerializer.Deserialize(stored);
		}
		// Not JSON (JsonException), or JSON that is not an object (InvalidOperationException).
		catch (Exception ex) when (ex is JsonException or InvalidOperationException)
		{
			return MarkupText.Plain(stored);
		}
	}
}
