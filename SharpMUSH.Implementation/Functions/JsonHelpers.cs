using MoreLinq;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using System.Text.Encodings.Web;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Implementation.Functions;

public static class JsonHelpers
{
	internal static readonly JsonSerializerOptions RelaxedJsonOptions = new()
	{
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	public static ValueTask<CallState> NullJSON(OrderedArguments args)
	{
		return ValueTask.FromResult(new CallState(args.Count switch
		{
			> 2 => ErrorMessages.Returns.WrongNumberOfArguments,
			2 when !args["1"].Message.ToPlainText().Equals("null", StringComparison.OrdinalIgnoreCase) => ErrorMessages.Returns.InvalidArgument,
			_ => "null"
		}));
	}

	public static ValueTask<CallState> BooleanJSON(OrderedArguments args)
	{
		if (args.Count != 2)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WrongNumberOfArguments));
		}

		var entry = args["1"].Message.ToPlainText();

		return entry switch
		{
			not "1" and not "0" and not "false" and not "true" => ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidValue)),
			_ => ValueTask.FromResult(new CallState(entry is "1" or "true" ? "true" : "false"))
		};
	}

	public static ValueTask<CallState> StringJSON(OrderedArguments args)
	{
		if (args.Count != 2)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WrongNumberOfArguments));
		}

		var entry = args["1"].Message;

		return ValueTask.FromResult(new CallState(JsonSerializer.Serialize(entry!.ToString(), RelaxedJsonOptions)));
	}

	/// <summary>
	/// <c>json(markupstring, &lt;text&gt;)</c>: the text with its colour and markup kept, as a JSON string holding
	/// the serialized MString a portal <c>mstring</c> field or timeline row draws. <c>json(string)</c> keeps only
	/// the plain text.
	/// </summary>
	public static ValueTask<CallState> MarkupStringJSON(OrderedArguments args)
	{
		if (args.Count != 2)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WrongNumberOfArguments));
		}

		var entry = args["1"].Message;

		return ValueTask.FromResult(new CallState(JsonSerializer.Serialize(MarkupTextSerializer.Serialize(entry), RelaxedJsonOptions)));
	}

	public static ValueTask<CallState> NumberJSON(OrderedArguments args)
	{
		if (args.Count != 2)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WrongNumberOfArguments));
		}

		var entry = args["1"].Message.ToPlainText();
		if (!decimal.TryParse(entry, out var value))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Number));
		}

		return ValueTask.FromResult(new CallState(JsonSerializer.Serialize(value)));
	}

	public static ValueTask<CallState> ArrayJSON(OrderedArguments args)
	{
		try
		{
			var elements = args
				.Skip(1)
				.Select(x => ParseElement(x.Value.Message.ToPlainText()));

			return ValueTask.FromResult(new CallState(JsonSerializer.Serialize(elements, RelaxedJsonOptions)));
		}
		catch (JsonException)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidValue));
		}
	}

	/// <summary>
	/// One JSON value, cloned out of its document so the document and its pooled buffer are returned
	/// as soon as it is read rather than when the finalizer gets to it.
	/// </summary>
	private static JsonElement ParseElement(string json)
	{
		using var document = JsonDocument.Parse(json);
		return document.RootElement.Clone();
	}

	public static ValueTask<CallState> ObjectJSON(OrderedArguments args)
	{
		if (args.Count % 2 == 0)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.WrongNumberOfArguments));
		}

		var pairs = args.Values.Select(x => x.Message).Skip(1).Chunk(2).ToList();
		var duplicateKeys = pairs.Select(x => x[0].ToPlainText()).Duplicates().ToList();

		if (duplicateKeys.Count > 0)
		{
			return ValueTask.FromResult(new CallState(string.Format(ErrorMessages.Returns.DuplicateKeysFormat, string.Join(", ", duplicateKeys))));
		}

		try
		{
			var dictionary = pairs.ToDictionary(x => x[0].ToPlainText(), x => ParseElement(x[1].ToString()));
			return ValueTask.FromResult(new CallState(JsonSerializer.Serialize(dictionary, RelaxedJsonOptions)));
		}
		catch (JsonException)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.InvalidValue));
		}
	}

	/// <summary>
	/// The value json_map() passes as %1, as SQLite's <c>json_each</c> gives it to PennMUSH: a string's text
	/// without its quotes or escapes, an array or object as compact JSON, anything else as written.
	/// </summary>
	public static string MapValue(JsonElement element) => element.ValueKind switch
	{
		JsonValueKind.String => element.GetString()!,
		JsonValueKind.Array or JsonValueKind.Object => JsonSerializer.Serialize(element, RelaxedJsonOptions),
		_ => element.GetRawText()
	};

	public static string GetJsonType(JsonElement element) => element.ValueKind switch
	{
		JsonValueKind.Object => "object",
		JsonValueKind.Array => "array",
		JsonValueKind.String => "string",
		JsonValueKind.Number => "number",
		JsonValueKind.True => "boolean",
		JsonValueKind.False => "boolean",
		JsonValueKind.Null => "null",
		_ => "unknown"
	};

	public static int GetJsonSize(JsonElement element) => element.ValueKind switch
	{
		JsonValueKind.Object => element.GetPropertyCount(),
		JsonValueKind.Array => element.GetArrayLength(),
		JsonValueKind.String => 1,
		JsonValueKind.Number => 1,
		JsonValueKind.True => 1,
		JsonValueKind.False => 1,
		JsonValueKind.Null => 0,
		_ => 0
	};

	/// <summary>
	/// Returns null if the root element is a scalar (not object/array) and a non-empty path is given.
	/// Returns true/false for path traversal success.
	/// </summary>
	public static bool? JsonExists(JsonElement element, string[] path)
	{
		// Scalars with a path → error
		if (path.Length > 0 && element.ValueKind != JsonValueKind.Object && element.ValueKind != JsonValueKind.Array)
			return null;

		foreach (var segment in path)
		{
			if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(segment, out var property))
			{
				element = property;
			}
			else if (element.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index) && index >= 0 && index < element.GetArrayLength())
			{
				element = element[index];
			}
			else
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Returns null to signal #-1 (scalar root with path, or invalid JSON),
	/// empty string for missing key/index, or raw JSON text of found element.
	/// </summary>
	public static string? JsonGet(JsonElement element, string[] path)
	{
		// Scalars with a path → error
		if (path.Length > 0 && element.ValueKind != JsonValueKind.Object && element.ValueKind != JsonValueKind.Array)
			return null;

		foreach (var segment in path)
		{
			if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(segment, out var property))
			{
				element = property;
			}
			else if (element.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index) && index >= 0 && index < element.GetArrayLength())
			{
				element = element[index];
			}
			else
			{
				// Missing key or out-of-bounds index → empty string (not error)
				return string.Empty;
			}
		}
		return element.GetRawText();
	}

	/// <summary>
	/// Evaluates a JSONPath expression (e.g. $.a, $.c[1]) against a JSON element.
	/// Returns the raw text of the result, empty string if path not found, or null on error.
	/// Special case: path "$" returns the entire element (as unquoted string for string values).
	/// </summary>
	public static string? JsonExtract(JsonElement element, string path)
	{
		// "$" alone means the root value itself; for strings, return unquoted value
		if (path == "$")
		{
			return element.ValueKind == JsonValueKind.String
				? element.GetString() ?? string.Empty
				: element.GetRawText();
		}

		try
		{
			var jsonPath = Json.Path.JsonPath.Parse(path);
			// Need to parse as JsonNode for Json.Path
			var jsonText = element.GetRawText();
			var jsonNode = System.Text.Json.Nodes.JsonNode.Parse(jsonText);
			var result = jsonPath.Evaluate(jsonNode);
			if (result.Matches == null || result.Matches.Count == 0)
				return string.Empty;
			var val = result.Matches[0].Value;
			if (val is null)
				return string.Empty;
			// For strings: return unquoted value; for others: return raw JSON
			if (val is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var strVal))
				return strVal;
			return val.ToJsonString();
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// json_fill()'s work: <paramref name="json"/> with each JSON Pointer in <paramref name="fills"/>
	/// given its value, typed by the value already there (see <see cref="FillValue"/>), or the error for
	/// the first fill that cannot be made. A pointer written <c>/hint?</c> takes the member or element out
	/// when its value is empty.
	/// </summary>
	/// <remarks>
	/// Everything taken out goes after the last fill, so every pointer names a place in the template as it
	/// was written, whatever the pointers before it took out.
	/// </remarks>
	public static Result<string> Fill(string json, IEnumerable<(string Pointer, string Value)> fills)
	{
		JsonNode? root;
		try
		{
			root = JsonNode.Parse(json);
		}
		catch (JsonException)
		{
			return new Error<string>(string.Format(ErrorMessages.Returns.BadArgumentFormat, "json_fill"));
		}

		var emptied = new List<JsonSlot>();
		foreach (var (written, value) in fills)
		{
			var pointer = written;
			if (written.EndsWith('?') && FindSlot(root, written) is not JsonSlot)
			{
				pointer = written[..^1];
				if (value.Length == 0)
				{
					switch (FindSlot(root, pointer))
					{
						case JsonSlot slot:
							emptied.Add(slot);
							continue;
						case Error<string> missing:
							return missing;
					}
				}
			}
			if (pointer.Length == 0)
			{
				// RFC 6901: the empty pointer names the whole document, so its fill replaces the root.
				switch (FillValue(root, pointer, value))
				{
					case JsonFill fill:
						root = fill.Node;
						continue;
					case Error<string> rootError:
						return rootError;
				}
			}
			if (FillOne(root, pointer, value) is Error<string> error) return error;
		}

		TakeOut(emptied);
		return root?.ToJsonString(RelaxedJsonOptions) ?? "null";
	}

	/// <summary>Removes each slot. An array's elements go from the last to the first, so an index stays right until it is used.</summary>
	private static void TakeOut(IEnumerable<JsonSlot> slots)
	{
		foreach (var slot in slots.DistinctBy(slot => (slot.Container, slot.Key)).OrderByDescending(slot => slot.Index))
			slot.Remove();
	}

	/// <summary>
	/// json_get()'s work: the value each JSON Pointer names in <paramref name="json"/>, as text. A string is
	/// its characters without quotes or escapes, an object or array is JSON, and null or a place that is not
	/// there is empty, as json_query()'s <c>extract</c> gives them.
	/// </summary>
	public static Result<ImmutableArray<string>> Read(string json, IReadOnlyList<string> pointers)
	{
		if (pointers.FirstOrDefault(pointer => pointer.Length > 0 && !pointer.StartsWith('/')) is { } wrong)
			return new Error<string>(string.Format(ErrorMessages.Returns.JsonPathNotFoundFormat, wrong));

		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			return pointers.Select(pointer => ReadOne(root, pointer)).ToImmutableArray();
		}
		catch (JsonException)
		{
			return new Error<string>(string.Format(ErrorMessages.Returns.BadArgumentFormat, "json_get"));
		}
	}

	private static string ReadOne(JsonElement root, string pointer)
	{
		var element = root;
		foreach (var segment in PointerSegments(pointer))
		{
			switch (element.ValueKind)
			{
				case JsonValueKind.Object when element.TryGetProperty(segment, out var member):
					element = member;
					break;
				case JsonValueKind.Array when ArrayIndex(element.GetArrayLength(), segment) is { } index:
					element = element[index];
					break;
				default:
					return string.Empty;
			}
		}
		return element.ValueKind == JsonValueKind.Null ? string.Empty : MapValue(element);
	}

	/// <summary>
	/// json_merge()'s work: one object with every member of <paramref name="documents"/>, each an object or an
	/// array of objects. The last value given to a name is the one kept, in the place the name first had.
	/// A blank document adds nothing.
	/// </summary>
	public static Result<string> Merge(IEnumerable<string> documents)
	{
		var merged = new JsonObject();
		try
		{
			foreach (var document in documents.Where(document => !string.IsNullOrWhiteSpace(document)))
			{
				var parsed = JsonNode.Parse(document);
				foreach (var source in parsed is JsonArray array ? array : [parsed])
				{
					if (source is not JsonObject members) return new Error<string>(ErrorMessages.Returns.NotAnObject);
					foreach (var (name, value) in members)
						merged[name] = value?.DeepClone();
				}
			}
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException)
		{
			// JsonNode reports a name written twice in one object as an ArgumentException, when it is first read.
			return new Error<string>(string.Format(ErrorMessages.Returns.BadArgumentFormat, "json_merge"));
		}
		return merged.ToJsonString(RelaxedJsonOptions);
	}

	private static Result<Success> FillOne(JsonNode? root, string pointer, string value)
		=> FindSlot(root, pointer) switch
		{
			JsonSlot slot => FillValue(slot.Current, pointer, value) switch
			{
				JsonFill fill => slot.Set(fill.Node),
				Error<string> error => error
			},
			Error<string> error => error
		};

	/// <summary>
	/// The member or element an RFC 6901 JSON Pointer names. It must already exist: json_fill fills a
	/// template, so a pointer that names nothing is a mistake in the pointer, not a request to add.
	/// </summary>
	private static Result<JsonSlot> FindSlot(JsonNode? root, string pointer)
	{
		var notFound = new Error<string>(string.Format(ErrorMessages.Returns.JsonPathNotFoundFormat, pointer));
		if (!pointer.StartsWith('/')) return notFound;

		var segments = PointerSegments(pointer);
		var container = root;
		foreach (var segment in segments[..^1])
		{
			if (Child(container, segment) is not JsonFill { Node: { } child }) return notFound;
			container = child;
		}

		return container is not null && Child(container, segments[^1]) is JsonFill last
			? new JsonSlot(container, segments[^1], last.Node)
			: notFound;
	}

	/// <summary>The steps of an RFC 6901 JSON Pointer; none for the empty pointer, which names the whole document.</summary>
	private static string[] PointerSegments(string pointer) => pointer.Length == 0
		? []
		: pointer[1..].Split('/').Select(segment => segment.Replace("~1", "/").Replace("~0", "~")).ToArray();

	/// <summary>The member or element <paramref name="segment"/> names, or null when there is none.</summary>
	private static JsonFill? Child(JsonNode? container, string segment) => container switch
	{
		JsonObject obj when obj.TryGetPropertyValue(segment, out var member) => new JsonFill(member),
		JsonArray array when ArrayIndex(array.Count, segment) is { } index => new JsonFill(array[index]),
		_ => null
	};

	private static int? ArrayIndex(int count, string segment)
		=> int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < count
			? index
			: null;

	/// <summary>
	/// <paramref name="value"/> as the JSON that replaces <paramref name="current"/>: a string where the
	/// template holds a string, a number where it holds a number, <c>true</c>/<c>false</c> (or 1/0) where it
	/// holds a boolean, and the value read as JSON where it holds an object, an array or null.
	/// </summary>
	private static Result<JsonFill> FillValue(JsonNode? current, string pointer, string value)
		=> current?.GetValueKind() switch
		{
			JsonValueKind.String => new JsonFill(JsonValue.Create(value)),
			JsonValueKind.Number => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
				? new JsonFill(JsonValue.Create(number))
				: new Error<string>(string.Format(ErrorMessages.Returns.JsonFillNumberFormat, pointer)),
			JsonValueKind.True or JsonValueKind.False => value switch
			{
				"1" or "true" => new JsonFill(JsonValue.Create(true)),
				"0" or "false" => new JsonFill(JsonValue.Create(false)),
				_ => new Error<string>(string.Format(ErrorMessages.Returns.JsonFillBooleanFormat, pointer))
			},
			_ => ParseFill(pointer, value)
		};

	private static Result<JsonFill> ParseFill(string pointer, string value)
	{
		try
		{
			return new JsonFill(JsonNode.Parse(value));
		}
		catch (JsonException)
		{
			return new Error<string>(string.Format(ErrorMessages.Returns.JsonFillJsonFormat, pointer));
		}
	}

	/// <summary>A JSON value to write, where null is JSON's <c>null</c>.</summary>
	private readonly record struct JsonFill(JsonNode? Node);

	/// <summary>Where json_fill writes one value: the object or array holding it, and its key or index.</summary>
	private readonly record struct JsonSlot(JsonNode Container, string Key, JsonNode? Current)
	{
		public Success Set(JsonNode? value)
		{
			if (Container is JsonArray array)
				array[Index] = value;
			else
				Container[Key] = value;
			return new Success();
		}

		/// <summary>The place of an array's element; 0 for an object's member.</summary>
		public int Index => Container is JsonArray ? int.Parse(Key, CultureInfo.InvariantCulture) : 0;

		public void Remove()
		{
			if (Container is JsonArray array)
				array.RemoveAt(Index);
			else
				((JsonObject)Container).Remove(Key);
		}
	}
}
