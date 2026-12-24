using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SharpMUSH.Library.Maps;

/// <summary>What one setting of an effect is set to: a number, a text (a colour is <c>#rrggbb</c>), or yes or no.</summary>
[JsonConverter(typeof(MapSettingConverter))]
public readonly union MapSetting(double, string, bool)
{
	/// <summary>The number it is; 0 for anything else.</summary>
	public double Number => this is double number ? number : 0;

	/// <summary>The text it is; empty for anything else.</summary>
	public string Text => this is string text ? text : "";

	/// <summary>The setting as JSON has it: a whole number without a point.</summary>
	public JsonNode Write() => this switch
	{
		double number when number == Math.Truncate(number) && Math.Abs(number) < int.MaxValue => JsonValue.Create((int)number),
		double number => JsonValue.Create(number),
		string text => JsonValue.Create(text),
		bool on => JsonValue.Create(on),
	};
}

/// <summary>Reads and writes a <see cref="MapSetting"/> as the plain JSON value it is.</summary>
public sealed class MapSettingConverter : JsonConverter<MapSetting>
{
	public override MapSetting Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
	{
		JsonTokenType.Number => reader.GetDouble(),
		JsonTokenType.String => reader.GetString()!,
		JsonTokenType.True => true,
		JsonTokenType.False => false,
		_ => throw new JsonException("A setting is a number, a text, true or false."),
	};

	public override void Write(Utf8JsonWriter writer, MapSetting value, JsonSerializerOptions options)
	{
		switch (value)
		{
			case double number: writer.WriteNumberValue(number); break;
			case string text: writer.WriteStringValue(text); break;
			case bool on: writer.WriteBooleanValue(on); break;
		}
	}
}
