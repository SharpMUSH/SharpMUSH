using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// A palette a builder defines on a map (<c>MAP`PALETTES`&lt;NAME&gt;</c>, a JSON object): one of the tile set's palettes
/// with its colours changed, and the light over them. Empty, it is that palette as it is.
/// </summary>
public sealed record MapPaletteSpec
{
	/// <summary>The most palettes one map, with those around it, may define.</summary>
	public const int Most = 40;

	/// <summary>The most colours <see cref="Only"/> may list.</summary>
	public const int MostColours = 256;

	/// <summary>The longest <see cref="Name"/>.</summary>
	public const int LongestName = 60;

	/// <summary>What the map settings list it as (<c>name</c>); null for its id.</summary>
	public string? Name { get; init; }

	/// <summary>The palette of the tile set it starts from (<c>from</c>); null for the set's own colours.</summary>
	public string? From { get; init; }

	/// <summary>How much lighter, -100 to 100 (<c>brightness</c>).</summary>
	public int Brightness { get; init; }

	/// <summary>How much further apart light and dark are, -100 to 100 (<c>contrast</c>).</summary>
	public int Contrast { get; init; }

	/// <summary>How much stronger the colours are, -100, which is grey, to 100 (<c>saturation</c>).</summary>
	public int Saturation { get; init; }

	/// <summary>How far every hue is turned, -180 to 180 degrees (<c>hue</c>).</summary>
	public int Hue { get; init; }

	/// <summary>The colour dark parts lean to (<c>shadows</c>); null for none.</summary>
	public int? Shadows { get; init; }

	/// <summary>The colour light parts lean to (<c>highlights</c>); null for none.</summary>
	public int? Highlights { get; init; }

	/// <summary>How far they lean, 0 to 100 (<c>strength</c>).</summary>
	public int Strength { get; init; } = DefaultStrength;

	public const int DefaultStrength = 50;

	/// <summary>The only colours there are (<c>only</c>): each other becomes the nearest of these. Empty for any. A smooth set has every colour, and passes it over.</summary>
	public IReadOnlyList<int> Only { get; init; } = [];

	/// <summary>Single colours of the palette it starts from, and what each becomes (<c>swap</c>). Nothing else changes these. A smooth set passes it over.</summary>
	public IReadOnlyDictionary<int, int> Swap { get; init; } = new Dictionary<int, int>();

	/// <summary>The light over the pictures (<c>light</c>); null for that of the palette it starts from.</summary>
	public MapLightDto? Light { get; init; }

	/// <summary>Whether <paramref name="id"/> can name a palette: letters, digits, hyphens and underscores, at most 40.</summary>
	public static bool IsId(string id) => id.Length is > 0 and <= 40 && id.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_');

	/// <summary>The palette <paramref name="text"/> describes, or what is wrong with it.</summary>
	public static Result<MapPaletteSpec> Read(string text)
	{
		try
		{
			return JsonNode.Parse(text) is JsonObject given ? new Reader().Read(given) : new Error<string>("A palette is a JSON object, such as {\"brightness\":20}.");
		}
		catch (JsonException error)
		{
			return new Error<string>($"This is not JSON (line {error.LineNumber + 1}, character {error.BytePositionInLine + 1}).");
		}
	}

	/// <summary>The palette as <see cref="Read"/> takes it, on one line, naming only what it changes.</summary>
	public string Write()
	{
		var written = new JsonObject();
		void Put(string name, int value, int otherwise = 0)
		{
			if (value != otherwise) written[name] = value;
		}

		if (!string.IsNullOrWhiteSpace(Name)) written["name"] = Name.Trim();
		if (From is not null) written["from"] = From;
		Put("brightness", Brightness);
		Put("contrast", Contrast);
		Put("saturation", Saturation);
		Put("hue", Hue);
		if (Shadows is { } shadows) written["shadows"] = Hash(shadows);
		if (Highlights is { } highlights) written["highlights"] = Hash(highlights);
		if (Shadows is not null || Highlights is not null) Put("strength", Strength, DefaultStrength);
		if (Only.Count > 0) written["only"] = new JsonArray([.. Only.Select(colour => (JsonNode)Hash(colour))]);
		if (Swap.Count > 0)
			written["swap"] = new JsonObject(Swap.OrderBy(change => change.Key).Select(change => KeyValuePair.Create(Hash(change.Key), (JsonNode?)Hash(change.Value))));
		if (Light is { } light)
			written["light"] = new JsonObject { ["glow"] = light.Glow, ["clouds"] = light.Clouds, ["mist"] = light.Mist, ["blur"] = light.Blur };
		return written.ToJsonString(Plain);
	}

	/// <summary>This palette's colours by number.</summary>
	/// <param name="palettes">The tile set's palettes, its own first.</param>
	public MapPaletteDto Of(string id, IReadOnlyList<MapPaletteDto> palettes)
	{
		var from = palettes.FirstOrDefault(palette => string.Equals(palette.Id, From, StringComparison.OrdinalIgnoreCase)) ?? palettes[0];
		var before = TileColours.Split(from.Colours);
		var swaps = from.Smooth ? [] : Swaps(before);
		var nearest = Only.Count == 0 || from.Smooth ? null : Only.Select(colour => (Colour: colour, Lab: TileColours.Lab.Of(colour))).ToArray();
		int[] colours = [.. before.Select((colour, at) => at == 0 ? 0 : swaps.TryGetValue(colour, out var swapped) ? swapped : Changed(colour, nearest))];
		int[]? lit = from.Lit is null ? null : [.. TileColours.Split(from.Lit).Select((colour, at) =>
			at == 0 ? 0 : swaps.TryGetValue(before[at], out var swapped) ? Lit(swapped, before[at], colour) : Changed(colour, nearest))];
		return new(id, string.IsNullOrWhiteSpace(Name) ? id : Name.Trim(), TileColours.Join(colours), lit is null ? null : TileColours.Join(lit))
		{
			Light = Light ?? from.Light,
		};
	}

	/// <summary>What <paramref name="colour"/> becomes when it is no colour of <see cref="Swap"/> and <see cref="Only"/> is empty.</summary>
	public int Grade(int colour) => Graded(colour)?.ToColour() ?? colour;

	/// <summary><see cref="Swap"/>, with the shadow of each colour it names becoming the shadow of what that colour becomes.</summary>
	private Dictionary<int, int> Swaps(int[] before)
	{
		var swaps = new Dictionary<int, int>(Swap);
		foreach (var (from, to) in Swap) swaps.TryAdd(TileColours.Shaded(from), TileColours.Shaded(to));
		foreach (var key in swaps.Keys.Except(before).ToList()) swaps.Remove(key);
		return swaps;
	}

	/// <summary>A swapped colour beside a lamp: as much lighter and warmer as the lamp made the one it replaces.</summary>
	private static int Lit(int swapped, int dark, int lit)
	{
		var (now, from, to) = (TileColours.Lab.Of(swapped), TileColours.Lab.Of(dark), TileColours.Lab.Of(lit));
		return new TileColours.Lab(now.L + to.L - from.L, now.A + to.A - from.A, now.B + to.B - from.B).ToColour();
	}

	private int Changed(int colour, (int Colour, TileColours.Lab Lab)[]? nearest)
	{
		var lab = Graded(colour);
		return nearest is null ? lab is { } graded ? graded.ToColour() : colour
			: nearest.MinBy(one => one.Lab.Distance(lab ?? TileColours.Lab.Of(colour))).Colour;
	}

	/// <summary>The colour with every change but <see cref="Only"/> and <see cref="Swap"/> made; null when there is none to make.</summary>
	private TileColours.Lab? Graded(int colour)
	{
		if ((Brightness, Contrast, Saturation, Hue, Shadows, Highlights) == (0, 0, 0, 0, null, null)) return null;
		var (light, a, b) = TileColours.Lab.Of(colour);
		var stronger = 1 + Saturation / 100.0;
		var (sin, cos) = Math.SinCos(Hue * Math.PI / 180);
		(a, b) = ((a * cos - b * sin) * stronger, (a * sin + b * cos) * stronger);
		light = Math.Clamp((light - 0.5) * (1 + Contrast / 100.0 * 0.8) + 0.5, 0, 1);
		// Lighter goes part of the way to white and darker part of the way to black, so nothing is cut off.
		light += Brightness > 0 ? (1 - light) * Brightness / 100.0 * 0.7 : light * Brightness / 100.0 * 0.7;
		Lean(Shadows, Math.Min(1, 1.5 * (1 - light)));
		Lean(Highlights, Math.Min(1, 1.5 * light));
		return new(light, a, b);

		void Lean(int? towards, double part)
		{
			if (towards is not { } target) return;
			var to = TileColours.Lab.Of(target);
			var share = part * Strength / 100.0;
			(a, b) = (a + (to.A - a) * share, b + (to.B - b) * share);
		}
	}

	private static string Hash(int colour) => "#" + TileColours.Hex(colour);

	// Read by people in an attribute: only what JSON itself needs is escaped.
	private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	/// <summary>Reads the fields one by one, keeping the first mistake.</summary>
	private sealed class Reader
	{
		private static readonly string[] Fields =
			["name", "from", "brightness", "contrast", "saturation", "hue", "shadows", "highlights", "strength", "only", "swap", "light"];
		private static readonly string[] Lights = ["glow", "clouds", "mist", "blur"];
		private string? _problem;

		public Result<MapPaletteSpec> Read(JsonObject given)
		{
			Known(given, Fields, "a palette");
			var read = new MapPaletteSpec
			{
				Name = Text(given, "name", LongestName),
				From = Text(given, "from", 64)?.ToLowerInvariant(),
				Brightness = Number(given, "brightness", -100, 100),
				Contrast = Number(given, "contrast", -100, 100),
				Saturation = Number(given, "saturation", -100, 100),
				Hue = Number(given, "hue", -180, 180),
				Shadows = Colour(given["shadows"], "shadows"),
				Highlights = Colour(given["highlights"], "highlights"),
				Strength = Number(given, "strength", 0, 100, DefaultStrength),
				Only = Colours(given["only"]),
				Swap = Changes(given["swap"]),
				Light = Light(given["light"]),
			};
			return _problem is { } problem ? new Error<string>(problem) : read;
		}

		private void Wrong(string problem) => _problem ??= problem;

		private void Known(JsonObject given, string[] fields, string what)
		{
			if (given.Select(field => field.Key).FirstOrDefault(name => !fields.Contains(name)) is { } unknown)
				Wrong($"'{unknown}' is not part of {what}: it has {string.Join(", ", fields)}.");
		}

		private string? Text(JsonObject given, string name, int longest)
		{
			if (given[name] is not { } node) return null;
			if (node is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 } said && said.Length <= longest) return said;
			Wrong($"'{name}' is 1 to {longest} characters of text.");
			return null;
		}

		private int Number(JsonObject given, string name, int least, int most, int otherwise = 0)
		{
			if (given[name] is not { } node) return otherwise;
			if (node is JsonValue value && value.TryGetValue<double>(out var number) && number >= least && number <= most) return (int)Math.Round(number);
			Wrong(string.Create(CultureInfo.InvariantCulture, $"'{name}' is a number from {least} to {most}."));
			return otherwise;
		}

		private int? Colour(JsonNode? node, string name)
		{
			if (node is null) return null;
			if (node is JsonValue value && value.TryGetValue<string>(out var text) && TileColours.Read(text) is { } colour) return colour;
			Wrong($"'{name}' needs a colour such as \"#3a5f8c\".");
			return null;
		}

		private IReadOnlyList<int> Colours(JsonNode? node)
		{
			if (node is null) return [];
			if (node is JsonArray { Count: <= MostColours } list) return [.. list.Select(colour => Colour(colour, "only") ?? 0).Distinct()];
			Wrong($"'only' is a list of at most {MostColours} colours.");
			return [];
		}

		private Dictionary<int, int> Changes(JsonNode? node)
		{
			var changes = new Dictionary<int, int>();
			if (node is null) return changes;
			if (node is not JsonObject given)
			{
				Wrong("'swap' names colours and what each becomes, as {\"#48a048\":\"#a04878\"}.");
				return changes;
			}

			foreach (var (from, to) in given)
			{
				if (TileColours.Read(from) is { } colour) changes[colour] = Colour(to, "swap") ?? 0;
				else Wrong($"'{from}' in 'swap' is not a colour such as \"#3a5f8c\".");
			}

			return changes;
		}

		private MapLightDto? Light(JsonNode? node)
		{
			if (node is null) return null;
			if (node is not JsonObject given)
			{
				Wrong("'light' is an object, such as {\"glow\":60}.");
				return null;
			}

			Known(given, Lights, "'light'");
			return new(Number(given, "glow", 0, 100), Number(given, "clouds", 0, 100), Number(given, "mist", 0, 100), Number(given, "blur", 0, 100));
		}
	}
}
