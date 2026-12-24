using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>What a <see cref="MapField"/> takes, and so which control sets it.</summary>
public enum MapFieldType
{
	/// <summary>A number between <see cref="MapField.Least"/> and <see cref="MapField.Most"/>.</summary>
	Number,

	/// <summary>A colour, <c>#rrggbb</c>.</summary>
	Colour,

	/// <summary>True or false.</summary>
	Switch,

	/// <summary>One of <see cref="MapField.Choices"/>.</summary>
	Choice,

	/// <summary>The id of one of the tile set's <c>sky</c> pictures.</summary>
	Sprite,

	/// <summary>A terrain type, or a ground or way of the tile set.</summary>
	Terrain,

	/// <summary>The address of a picture: <c>https://…</c>, or one the game serves, from <c>/</c>. Empty for none.</summary>
	Picture,
}

/// <summary>One setting a drawing takes or an effect offers: what may be written for it, and what it is when nothing is.</summary>
/// <param name="Id">What JSON calls it, in lower case.</param>
public sealed record MapField(string Id, MapFieldType Type)
{
	/// <summary>What it is when it is left out; null when it has to be given.</summary>
	public MapSetting? Default { get; init; }

	/// <summary>What the map settings call it; null for the portal's own word for <see cref="Id"/>.</summary>
	public string? Name { get; init; }

	/// <summary>The least and the most a number may be, and how far one step of its slider goes. A whole step rounds it to a whole number.</summary>
	public double Least { get; init; }
	public double Most { get; init; } = 100;
	public double Step { get; init; } = 1;

	public IReadOnlyList<string> Choices { get; init; } = [];

	/// <summary>A number, <paramref name="usual"/> when it is left out.</summary>
	public static MapField Number(string id, double least, double most, double usual, double step = 1) =>
		new(id, MapFieldType.Number) { Least = least, Most = most, Step = step, Default = usual };

	/// <summary>A colour, <paramref name="usual"/> when it is left out.</summary>
	public static MapField Colour(string id, string usual) => new(id, MapFieldType.Colour) { Default = usual };

	private static double? NumberOf(JsonValue? value) => value?.GetValueKind() switch
	{
		// A number made here rather than read from text may be a whole one, which JsonValue does not give as a double.
		JsonValueKind.Number => double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
		JsonValueKind.String when double.TryParse(value.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) => number,
		_ => null,
	};

	private static bool? SwitchOf(JsonValue? value) => value is null ? null
		: value.TryGetValue<bool>(out var on) || value.TryGetValue<string>(out var text) && bool.TryParse(text, out on) ? on : null;

	/// <summary>Whether a browser may be told to show the picture at <paramref name="address"/>, or it is empty.</summary>
	private static bool IsPicture(string address) => address.Length == 0 || address.Length <= 500 && !address.Any(letter => char.IsControl(letter) || char.IsWhiteSpace(letter) || letter is '\\' or '"')
		&& (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || address.StartsWith('/') && !address.StartsWith("//", StringComparison.Ordinal));

	/// <summary>What <paramref name="node"/> sets it to, or what is wrong with that. A number or a switch may be written as text, as it is in YAML.</summary>
	public Result<MapSetting> Read(JsonNode? node)
	{
		var value = node as JsonValue;
		switch (Type)
		{
			case MapFieldType.Number when NumberOf(value) is { } number && number >= Least && number <= Most:
				return (MapSetting)Math.Clamp(Step == Math.Truncate(Step) ? Math.Round(number) : Math.Round(number, 2), Least, Most);
			case MapFieldType.Colour when value is not null && value.TryGetValue<string>(out var text) && TileColours.Read(text) is { } colour:
				return (MapSetting)("#" + TileColours.Hex(colour));
			case MapFieldType.Switch when SwitchOf(value) is { } on:
				return (MapSetting)on;
			case MapFieldType.Choice when value is not null && value.TryGetValue<string>(out var text) && Choices.Contains(text.Trim().ToLowerInvariant()):
				return (MapSetting)text.Trim().ToLowerInvariant();
			case MapFieldType.Sprite when value is not null && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 and <= 64 } id:
				return (MapSetting)id.ToLowerInvariant();
			case MapFieldType.Terrain when value is not null && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 and <= 64 } type:
				return (MapSetting)type.ToLowerInvariant();
			case MapFieldType.Picture when value is not null && value.TryGetValue<string>(out var text) && IsPicture(text.Trim()):
				return (MapSetting)text.Trim();
			default:
				return new Error<string>(Type switch
				{
					MapFieldType.Number => string.Create(CultureInfo.InvariantCulture, $"'{Id}' is a number from {Least} to {Most}."),
					MapFieldType.Colour => $"'{Id}' needs a colour such as \"#3a5f8c\".",
					MapFieldType.Switch => $"'{Id}' is true or false.",
					MapFieldType.Choice => $"'{Id}' is one of {string.Join(", ", Choices)}.",
					MapFieldType.Terrain => $"'{Id}' names a terrain type, such as \"water\".",
					MapFieldType.Picture => $"'{Id}' is the address of a picture, such as \"https://example.com/sky.webp\".",
					_ => $"'{Id}' names one of the tile set's sky pictures.",
				});
		}
	}
}
