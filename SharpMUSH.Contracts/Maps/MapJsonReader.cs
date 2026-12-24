using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>Reads the fields of a JSON object a builder writes on a map one by one, keeping the first mistake.</summary>
internal abstract class MapJsonReader
{
	// Read by people in an attribute: only what JSON itself needs is escaped.
	internal static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

	/// <summary>The first mistake; null while there is none.</summary>
	protected string? Problem { get; private set; }

	/// <param name="otherwise">What is wrong when the text is JSON but no object.</param>
	internal static Result<JsonObject> Parse(string text, string otherwise)
	{
		try
		{
			return JsonNode.Parse(text, documentOptions: Strict) is JsonObject given ? given : new Error<string>(otherwise);
		}
		catch (JsonException error)
		{
			// A field given twice is found by name, not by where it stands.
			return new Error<string>(error.LineNumber is null ? "This names a field twice." : $"This is not JSON (line {error.LineNumber + 1}, character {error.BytePositionInLine + 1}).");
		}
	}

	protected void Wrong(string problem) => Problem ??= problem;

	protected void Known(JsonObject given, string[] fields, string what)
	{
		if (given.Select(field => field.Key).FirstOrDefault(name => !fields.Contains(name)) is { } unknown)
			Wrong($"'{unknown}' is not part of {what}: it has {string.Join(", ", fields)}.");
	}

	protected string? Text(JsonObject given, string name, int longest)
	{
		if (given[name] is not { } node) return null;
		if (node is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 } said && said.Length <= longest) return said;
		Wrong($"'{name}' is 1 to {longest} characters of text.");
		return null;
	}

	protected int Number(JsonObject given, string name, int least, int most, int otherwise = 0)
	{
		if (given[name] is not { } node) return otherwise;
		if (node is JsonValue value && value.TryGetValue<double>(out var number) && number >= least && number <= most) return (int)Math.Round(number);
		Wrong(string.Create(CultureInfo.InvariantCulture, $"'{name}' is a number from {least} to {most}."));
		return otherwise;
	}

	protected int? Colour(JsonNode? node, string name)
	{
		if (node is null) return null;
		if (node is JsonValue value && value.TryGetValue<string>(out var text) && TileColours.Read(text) is { } colour) return colour;
		Wrong($"'{name}' needs a colour such as \"#3a5f8c\".");
		return null;
	}
}
