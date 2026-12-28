using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// Reads and writes a <see cref="MapEffectKind"/> as JSON: the entries of a package's <c>map_effects:</c>, what the game stores
/// of them, and what a browser is told. <c>id</c>, <c>name</c>, <c>lies</c> (<c>level</c>, <c>anywhere</c> or <c>places</c>),
/// <c>fields</c> and <c>parts</c>.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static partial class MapEffectKindJson
{
	/// <summary>The most settings one kind may offer, and the most parts it may draw.</summary>
	public const int MostFields = 16, MostParts = 8;

	/// <summary>The most frames a part's picture may have, and the most of them a second.</summary>
	public const int MostFrames = 16, MostFramesASecond = 30;

	/// <summary>The settings every effect has, which no field may be called.</summary>
	private static readonly string[] Taken = ["kind", "name", "levels", "on", "at", "area"];

	/// <summary>An id: a word, or one after the package that brings it.</summary>
	[GeneratedRegex("^[a-z][a-z0-9-]{0,63}(/[a-z][a-z0-9-]{0,63})?$", RegexOptions.CultureInvariant)]
	private static partial Regex Id();

	[GeneratedRegex("^[a-z][a-z0-9_]{0,31}$", RegexOptions.CultureInvariant)]
	private static partial Regex FieldId();

	/// <summary>Whether a drawing takes a picture that a package brings, beside its own settings.</summary>
	public static bool TakesPicture(MapDrawing drawing) => drawing == MapDrawing.Particles || drawing == MapDrawing.Backdrop;

	/// <summary>The kind <paramref name="given"/> describes, or the first thing wrong with it.</summary>
	public static Result<MapEffectKind> Read(JsonObject given) => new Reader().Read(given);

	/// <param name="pictures">Whether a picture's bytes are written too.</param>
	public static JsonObject Write(MapEffectKind kind, bool pictures)
	{
		var written = new JsonObject { ["id"] = kind.Id };
		if (kind.Name is { } name) written["name"] = name;
		written["lies"] = Word(kind.Ground);
		written["fields"] = new JsonArray([.. kind.Fields.Select(Field)]);
		written["parts"] = new JsonArray([.. kind.Parts.Select(part => Part(part, pictures))]);
		return written;
	}

	private static JsonNode Field(MapField field)
	{
		var written = new JsonObject { ["id"] = field.Id, ["type"] = Word(field.Type) };
		if (field.Name is { } name) written["name"] = name;
		if (field.Default is { } usual) written["default"] = usual.Write();
		if (field.Type is MapFieldType.Number)
		{
			written["least"] = ((MapSetting)field.Least).Write();
			written["most"] = ((MapSetting)field.Most).Write();
			written["step"] = ((MapSetting)field.Step).Write();
		}

		if (field.Choices.Count > 0) written["choices"] = new JsonArray([.. field.Choices.Select(choice => (JsonNode)choice)]);
		return written;
	}

	private static JsonNode Part(MapEffectPart part, bool pictures)
	{
		var written = new JsonObject { ["draw"] = part.Drawing.Id };
		if (part.Picture is { } picture)
		{
			var file = new JsonObject { ["file"] = picture.File };
			if (picture.Frames != 1) file["frames"] = picture.Frames;
			if (picture.Speed != MapPartPicture.UsualSpeed) file["speed"] = ((MapSetting)picture.Speed).Write();
			if (pictures && picture.Content is { } bytes) file["content"] = Convert.ToBase64String(bytes);
			written["picture"] = file;
		}

		if (part.Settings.Count + part.From.Count == 0) return written;
		var set = new JsonObject();
		foreach (var (id, setting) in part.Settings) set[id] = setting.Write();
		foreach (var (id, field) in part.From) set[id] = new JsonObject { ["from"] = field };
		written["set"] = set;
		return written;
	}

	private static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

	private sealed class Reader : MapJsonReader
	{
		public Result<MapEffectKind> Read(JsonObject given)
		{
			Known(given, ["id", "name", "lies", "fields", "parts"], "a kind of effect");
			var id = Text(given, "id", 129) ?? "";
			if (!Id().IsMatch(id)) Wrong("'id' is lower-case letters, digits and hyphens, from a letter, such as petals.");
			var name = Text(given, "name", MapEffectSpec.LongestName);
			var ground = One(given, "lies", MapEffectGround.Anywhere);
			// A field may take after what the first drawing with a setting of its name has.
			var drawings = List(given, "parts", MostParts).Select(part => Drawing(part as JsonObject)).OfType<MapDrawing>().ToList();
			if (Problem is null && drawings.Count == 0) Wrong("'parts' lists at least one thing to draw, such as { draw: tint }.");
			var fields = new List<MapField>();
			foreach (var node in List(given, "fields", MostFields))
			{
				if (Field(node, drawings) is not { } field) continue;
				if (fields.Any(other => other.Id == field.Id)) Wrong($"The field '{field.Id}' is listed twice.");
				fields.Add(field);
			}

			var parts = List(given, "parts", MostParts).OfType<JsonObject>().Select(part => Part(part, fields)).OfType<MapEffectPart>().ToList();
			if (Problem is null) Check(ground, fields, parts);
			return Problem is { } problem ? new Error<string>(problem) : new MapEffectKind(id, ground, fields, parts) { Name = name };
		}

		/// <summary>What fits together only as a whole.</summary>
		private void Check(MapEffectGround ground, List<MapField> fields, List<MapEffectPart> parts)
		{
			if (ground is not MapEffectGround.Level && parts.Any(part => part.Drawing == MapDrawing.Ground || part.Drawing == MapDrawing.Backdrop || part.Drawing == MapDrawing.Night))
				Wrong("A kind that draws ground, a backdrop or night has 'lies: level'.");
			if (ground is not MapEffectGround.Places && parts.All(part => part.Drawing == MapDrawing.Glow)) Wrong("A kind that only glows has 'lies: places': light comes from places.");
			foreach (var alike in parts.GroupBy(part => part.Drawing).Where(alike => alike.Count() > alike.Key.Most))
				Wrong($"A level draws '{alike.Key.Id}' at most {alike.Key.Most} times.");
			// A script is told every setting there is.
			if (parts.Any(part => part.Drawing == MapDrawing.Script)) return;
			if (fields.FirstOrDefault(field => parts.All(part => part.Drawing.Fields.All(setting => part.Source(setting) != field.Id))) is { } idle)
				Wrong($"The field '{idle.Id}' sets nothing: no part has a setting of that name, or takes one from it.");
		}

		private MapDrawing? Drawing(JsonObject? part)
		{
			if (part is null)
			{
				Wrong("A part is a mapping, such as { draw: tint }.");
				return null;
			}

			var id = Text(part, "draw", 32);
			if (MapDrawing.All.FirstOrDefault(drawing => drawing.Id == id) is { } drawing) return drawing;
			Wrong($"'draw' is one of {string.Join(", ", MapDrawing.All.Where(known => known != MapDrawing.Script).Select(known => known.Id))}.");
			return null;
		}

		private MapField? Field(JsonNode? node, List<MapDrawing> drawings)
		{
			var given = node as JsonObject;
			var id = given is null ? node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "" : Text(given, "id", 32) ?? "";
			if (!FieldId().IsMatch(id) || Taken.Contains(id))
			{
				Wrong($"A field needs an 'id' of lower-case letters, digits and underscores that is none of {string.Join(", ", Taken)}.");
				return null;
			}

			var like = drawings.Select(drawing => drawing.Field(id)).FirstOrDefault(field => field is not null);
			if (given is null || !given.ContainsKey("type"))
			{
				if (like is null)
				{
					Wrong($"The field '{id}' needs a 'type': none of the parts has a setting of that name.");
					return null;
				}

				if (given is null) return like;
			}

			Known(given, ["id", "type", "name", "default", "least", "most", "step", "choices"], $"the field '{id}'");
			var type = One(given, "type", like?.Type ?? MapFieldType.Number);
			var basis = like?.Type == type ? like : new MapField(id, type);
			var field = basis with
			{
				Name = Text(given, "name", MapEffectSpec.LongestName),
				Least = Amount(given, "least", basis.Least),
				Most = Amount(given, "most", basis.Most),
				Step = Amount(given, "step", basis.Step),
				Choices = given.ContainsKey("choices") ? [.. List(given, "choices", 24).Select(choice => choice?.ToString().Trim().ToLowerInvariant() ?? "")] : basis.Choices,
			};
			if (field.Type is MapFieldType.Number && (field.Least >= field.Most || field.Step <= 0)) Wrong($"The field '{id}' needs a 'least' below its 'most', and a 'step' over 0.");
			if (field.Type is MapFieldType.Choice && field.Choices.Count == 0) Wrong($"The field '{id}' needs 'choices'.");
			if (!given.ContainsKey("default"))
			{
				// What a view draws with is never left open, save what only a builder can say.
				if (field.Default is null && type is not (MapFieldType.Sprite or MapFieldType.Terrain)) Wrong($"The field '{id}' needs a 'default'.");
				// What the drawing has when nothing is said may be outside what this field takes.
				if (field.Default is { } drawn && field.Read(drawn.Write()) is Error<string> outside) Wrong($"The field '{id}' needs a 'default' of its own: {outside.Value}");
				return field;
			}

			switch (field.Read(given["default"]))
			{
				case MapSetting usual: return field with { Default = usual };
				case Error<string> error:
					Wrong($"The default of a field is wrong: {error.Value}");
					return field;
				default: return field;
			}
		}

		private MapEffectPart? Part(JsonObject given, List<MapField> fields)
		{
			if (Drawing(given) is not { } drawing) return null;
			Known(given, ["draw", "set", "picture"], $"a '{drawing.Id}' part");
			var picture = Picture(given, drawing);
			var (settings, from) = (new Dictionary<string, MapSetting>(), new Dictionary<string, string>());
			if (given["set"] is { } node)
			{
				if (node is not JsonObject set) Wrong("'set' is a mapping of the drawing's settings.");
				else foreach (var (id, value) in set)
				{
					if (drawing.Field(id) is not { } setting) Wrong($"'{id}' is not part of a '{drawing.Id}': it has {string.Join(", ", drawing.Fields.Select(field => field.Id))}.");
					else if (value is JsonObject source && Text(source, "from", 32) is { } name) from[id] = name;
					else if (setting.Read(value) is MapSetting read) settings[id] = read;
					else if (setting.Read(value) is Error<string> error) Wrong(error.Value);
				}
			}

			var part = new MapEffectPart(drawing, settings) { From = from, Picture = picture };
			foreach (var setting in drawing.Fields)
			{
				if (part.Source(setting) is not { } name) continue;
				var field = fields.FirstOrDefault(field => field.Id == name);
				if (field is null)
				{
					if (from.ContainsKey(setting.Id)) Wrong($"'{setting.Id}' is from '{name}', which is no field of this kind.");
					else if (setting.Default is null) Wrong($"A '{drawing.Id}' needs '{setting.Id}': set it, or list it in 'fields'.");
				}
				else if (!Fits(field, setting)) Wrong($"The field '{field.Id}' does not fit '{setting.Id}' of '{drawing.Id}': {Takes(setting)}");
			}

			return part;
		}

		/// <summary>Whether everything <paramref name="field"/> may be set to is something <paramref name="setting"/> takes.</summary>
		private static bool Fits(MapField field, MapField setting) => field.Type == setting.Type
			&& (setting.Type is not MapFieldType.Number || field.Least >= setting.Least && field.Most <= setting.Most)
			&& (setting.Type is not MapFieldType.Choice || field.Choices.All(setting.Choices.Contains));

		private static string Takes(MapField setting) => setting.Read(null) is Error<string> error ? error.Value : "";

		private MapPartPicture? Picture(JsonObject part, MapDrawing drawing)
		{
			if (part["picture"] is not { } node) return null;
			if (!TakesPicture(drawing))
			{
				Wrong($"A '{drawing.Id}' takes no picture: particles and a backdrop do.");
				return null;
			}

			// A picture that does not move is its path alone.
			var given = node as JsonObject ?? new JsonObject { ["file"] = node.DeepClone() };
			Known(given, ["file", "frames", "speed", "content"], "a picture");
			if (Text(given, "file", 200) is not { } file)
			{
				Wrong("A picture needs a 'file', its path in the package.");
				return null;
			}

			var frames = Number(given, "frames", 1, drawing == MapDrawing.Particles ? MostFrames : 1, 1);
			var speed = Amount(given, "speed", MapPartPicture.UsualSpeed);
			if (speed is < 0.1 or > MostFramesASecond) Wrong($"'speed' is the frames a second, from 0.1 to {MostFramesASecond}.");
			return new MapPartPicture(file, frames) { Speed = speed, Content = Bytes(given["content"]) };
		}

		private byte[]? Bytes(JsonNode? node)
		{
			if (node is null) return null;
			if (node is JsonValue value && value.TryGetValue<string>(out var text))
			{
				var bytes = new byte[text.Length];
				if (Convert.TryFromBase64String(text, bytes, out var written)) return bytes[..written];
			}

			Wrong("A picture's 'content' is not whole.");
			return null;
		}

		private double Amount(JsonObject given, string name, double otherwise)
		{
			if (given[name] is not { } node) return otherwise;
			if (node is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) && Math.Abs(number) <= 1e6) return number;
			Wrong($"'{name}' is a number.");
			return otherwise;
		}

		private T One<T>(JsonObject given, string name, T otherwise) where T : struct, Enum
		{
			if (!given.ContainsKey(name)) return otherwise;
			var words = Enum.GetValues<T>().ToDictionary(Word);
			if (Text(given, name, 32) is { } text && words.TryGetValue(text.Trim().ToLowerInvariant(), out var value)) return value;
			Wrong($"'{name}' is one of {string.Join(", ", words.Keys)}.");
			return otherwise;
		}

		private IReadOnlyList<JsonNode?> List(JsonObject given, string name, int most)
		{
			if (given[name] is not { } node) return [];
			if (node is JsonArray list && list.Count <= most) return [.. list];
			Wrong($"'{name}' is a list of at most {most}.");
			return [];
		}
	}
}

/// <summary>Reads and writes a <see cref="MapEffectKind"/> as <see cref="MapEffectKindJson"/> has it, with the pictures it holds.</summary>
public sealed class MapEffectKindConverter : JsonConverter<MapEffectKind>
{
	public override MapEffectKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		JsonNode.Parse(ref reader) is not JsonObject given ? throw new JsonException("A kind of effect is an object.") : MapEffectKindJson.Read(given) switch
		{
			MapEffectKind kind => kind,
			Error<string> error => throw new JsonException(error.Value),
		};

	public override void Write(Utf8JsonWriter writer, MapEffectKind value, JsonSerializerOptions options) => MapEffectKindJson.Write(value, pictures: true).WriteTo(writer);
}
