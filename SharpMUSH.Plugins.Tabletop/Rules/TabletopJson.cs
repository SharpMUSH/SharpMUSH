using System.Globalization;
using System.Text.Json;

namespace SharpMUSH.Plugins.Tabletop.Rules;

/// <summary>
/// Reads the JSON softcode answers with. Softcode writes numbers as text as often as not, so <c>"12"</c> is 12, and what has no
/// name is left out. Anything that is no JSON throws a <see cref="JsonException"/>.
/// </summary>
public static class TabletopJson
{
	/// <summary>The most bars, conditions or buttons one answer gives.</summary>
	private const int Most = 24;

	/// <summary>The largest a token may be, in squares.</summary>
	public const int MostSize = 6;

	/// <summary><c>{"bars": [...], "conditions": [...], "size": 2, "picture": "..."}</c>, each of them optional.</summary>
	public static TabletopSheet Sheet(string text)
	{
		using var json = JsonDocument.Parse(text);
		var root = json.RootElement;
		if (root.ValueKind != JsonValueKind.Object) throw new JsonException("it is not an object.");
		return new TabletopSheet(
			[.. Items(root, "bars").Select(Bar).OfType<TabletopBar>().Take(Most)],
			[.. Items(root, "conditions").Select(Condition).OfType<TabletopCondition>().Take(Most)],
			Number(root, "size") is { } size ? (int)Math.Clamp(size, 1, MostSize) : null, Picture(Text(root, "picture")));
	}

	/// <summary><c>[{"label": "Attack", "command": "+attack &lt;targets&gt;", "icon": "sword", "target": 1}]</c>.</summary>
	public static IEnumerable<TabletopAction> Actions(string text)
	{
		using var json = JsonDocument.Parse(text);
		if (json.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("it is not a list.");
		return [.. json.RootElement.EnumerateArray().Select(item => Text(item, "label") is { } label && Text(item, "command") is { } command
			? new TabletopAction(label, command) { Icon = Text(item, "icon"), Tone = Text(item, "tone"), Hint = Text(item, "hint"), NeedsTarget = Text(item, "target") is "1" or "true" }
			: null).OfType<TabletopAction>().Take(Most)];
	}

	/// <summary>An address a picture may come from: this server, or one that is asked over https.</summary>
	public static string? Picture(string? address) =>
		address is not null && (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || (address.StartsWith('/') && !address.StartsWith("//"))) ? address : null;

	private static TabletopBar? Bar(JsonElement item) =>
		Text(item, "name") is { } name && Number(item, "value") is { } value && Number(item, "max") is { } max ? new TabletopBar(name, value, max, Text(item, "tone")) : null;

	/// <summary>A condition is its name alone, or an object with its name.</summary>
	private static TabletopCondition? Condition(JsonElement item) => item.ValueKind == JsonValueKind.String
		? item.GetString()?.Trim() is { Length: > 0 } only ? new TabletopCondition(only) : null
		: Text(item, "name") is { } name ? new TabletopCondition(name, Text(item, "icon"), Text(item, "tone")) : null;

	private static IEnumerable<JsonElement> Items(JsonElement from, string name) =>
		from.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : [];

	private static string? Text(JsonElement from, string name) =>
		from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value)
			? value.ValueKind switch
			{
				JsonValueKind.String => value.GetString() is { } text && text.Trim() is { Length: > 0 } trimmed ? trimmed : null,
				JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
				_ => null,
			}
			: null;

	private static double? Number(JsonElement from, string name) =>
		double.TryParse(Text(from, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
}
