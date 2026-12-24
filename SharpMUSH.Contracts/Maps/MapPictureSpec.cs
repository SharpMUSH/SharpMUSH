using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// A picture a map brings itself, for places to have beside those of its tile sets: a file of the game's media library, as
/// <c>MAP`PICTURES`&lt;id&gt;</c> holds it. Places name it <c>own/&lt;id&gt;</c>.
/// </summary>
/// <param name="Asset">The file, as the media library serves it: <c>/api/wiki-assets/&lt;id&gt;/&lt;name&gt;</c>.</param>
/// <param name="Tiles">How many places wide it is.</param>
/// <param name="Name">What the list of pictures calls it; null for its id.</param>
/// <param name="Frames">How many pictures are under each other in it, shown in turn: 1, 2 or 4.</param>
public sealed record MapPictureSpec(string Asset, double Tiles = 1, string? Name = null, int Frames = 1)
{
	/// <summary>The most a map may have.</summary>
	public const int Most = 100;

	public const double LeastTiles = 0.25, MostTiles = 6;

	private const string Library = "/api/wiki-assets/";

	/// <summary>The id the media library has the file under.</summary>
	public string AssetId => Asset[Library.Length..].Split('/')[0];

	/// <summary>The picture <paramref name="text"/> describes: a JSON object, or only the file's address.</summary>
	public static Result<MapPictureSpec> Read(string text)
	{
		var given = text.Trim();
		if (!given.StartsWith('{')) return Checked(new(given));
		switch (MapJsonReader.Parse(given, "A picture is a JSON object, such as {\"picture\":\"/api/wiki-assets/...\",\"tiles\":2}."))
		{
			case Error<string> error: return error;
			case JsonObject read: return Read(read);
			default: return new Error<string>("A picture is a JSON object.");
		}
	}

	private static Result<MapPictureSpec> Read(JsonObject read)
	{
		if (read.Select(entry => entry.Key).FirstOrDefault(key => key is not ("picture" or "tiles" or "name" or "frames")) is { } unknown)
			return new Error<string>($"A picture has no '{unknown}': it takes picture, tiles, name and frames.");
		var asset = read["picture"] is JsonValue address && address.TryGetValue<string>(out var picture) ? picture.Trim() : "";
		var name = read["name"] is JsonValue called && called.TryGetValue<string>(out var label) && label.Trim().Length > 0 ? label.Trim() : null;
		return Number("tiles", 1) is not { } tiles || Number("frames", 1) is not { } frames
			? new Error<string>("'tiles' and 'frames' are numbers.")
			: Checked(new(asset, tiles, name, frames is 1 or 2 or 4 ? (int)frames : 0));

		double? Number(string key, double otherwise) => read[key] is not { } node ? otherwise : node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;
	}

	/// <summary>The picture as <see cref="Read"/> takes it, on one line.</summary>
	public string Write()
	{
		var written = new JsonObject { ["picture"] = Asset };
		if (Tiles != 1) written["tiles"] = Tiles;
		if (!string.IsNullOrWhiteSpace(Name)) written["name"] = Name.Trim();
		if (Frames != 1) written["frames"] = Frames;
		return written.ToJsonString(MapJsonReader.Plain);
	}

	private static Result<MapPictureSpec> Checked(MapPictureSpec spec) =>
		!spec.Asset.StartsWith(Library, StringComparison.Ordinal) || spec.AssetId.Length == 0 ? new Error<string>($"'picture' is a file of the media library, {Library}...")
		: spec.Tiles is not (>= LeastTiles and <= MostTiles) ? new Error<string>(string.Create(CultureInfo.InvariantCulture, $"'tiles' is from {LeastTiles} to {MostTiles}."))
		: spec.Frames is not (1 or 2 or 4) ? new Error<string>("'frames' is 1, 2 or 4.")
		: spec;
}
