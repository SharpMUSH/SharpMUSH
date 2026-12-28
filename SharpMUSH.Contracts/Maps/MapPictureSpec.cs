using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Nodes;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// A picture that staff uploaded for one map: a file in the game's media library. It is stored in
/// <c>MAP`PICTURES`&lt;id&gt;</c> on the map, and places use it by the name <c>own/&lt;id&gt;</c>.
/// </summary>
/// <param name="Asset">The file, as the media library serves it: <c>/api/wiki-assets/&lt;id&gt;/&lt;name&gt;</c>.</param>
/// <param name="Tiles">How many places wide it is.</param>
/// <param name="Name">What the list of pictures calls it; null for its id.</param>
/// <param name="Frames">How many pictures are under each other in it, shown in turn: 1, 2 or 4.</param>
/// <param name="Depth">How many tiles deep it is in the 2.5D and 3D views; 0 for a flat picture.</param>
/// <param name="DepthAsset">
/// A file of the media library that says how far back each part of the picture is: black is at the front, and white is
/// <paramref name="Depth"/> tiles back. Null for a building with a front wall and a flat roof.
/// </param>
/// <param name="Float">How many tiles above the ground it is.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapPictureSpec(string Asset, double Tiles = 1, string? Name = null, int Frames = 1, double Depth = 0, string? DepthAsset = null, double Float = 0)
{
	/// <summary>
	/// For a house seen from the front, how many tiles high its front wall is; 0 for any other picture. The rest of the picture is its roof, with a ridge
	/// along the middle.
	/// </summary>
	public double Roof { get; init; }

	/// <summary>What kind of thing it is, one of <see cref="TileCategories.Named"/>; null when nobody said.</summary>
	public string? Category { get; init; }

	/// <summary>Words a builder may find it by, besides its name.</summary>
	public IReadOnlyList<string> Tags { get; init; } = [];

	/// <summary>The picture without its category and tags, which change nothing on the map: two pictures that are drawn alike are then equal.</summary>
	public MapPictureSpec Drawn => this with { Category = null, Tags = [] };

	/// <summary>The most a map may have.</summary>
	public const int Most = 100;

	public const double LeastTiles = 0.25, MostTiles = 6, MostDepth = 3, MostFloat = 4, MostRoof = 6;

	private const string Library = "/api/wiki-assets/";

	/// <summary>The id the media library has the file under.</summary>
	public string AssetId => IdOf(Asset);

	/// <summary>The media library's id of the depth picture. Null when there is none.</summary>
	public string? DepthAssetId => DepthAsset is null ? null : IdOf(DepthAsset);

	private static string IdOf(string asset) => asset[Library.Length..].Split('/')[0];

	private static bool InLibrary(string asset) => asset.StartsWith(Library, StringComparison.Ordinal) && IdOf(asset).Length > 0;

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
		if (read.Select(entry => entry.Key).FirstOrDefault(key => key is not ("picture" or "tiles" or "name" or "frames" or "depth" or "depth_picture" or "roof" or "float" or "category" or "tags")) is { } unknown)
			return new Error<string>($"A picture has no '{unknown}': it takes picture, tiles, name, category, tags, frames, depth, depth_picture, roof and float.");
		var back = Text("depth_picture");
		if (Words() is not { } tags) return new Error<string>("'tags' is a list of words, such as [\"boat\",\"wooden\"].");
		return Number("tiles", 1) is not { } tiles || Number("frames", 1) is not { } frames || Number("depth", back is null ? 0 : 1) is not { } depth || Number("float", 0) is not { } above || Number("roof", 0) is not { } walls
			? new Error<string>("'tiles', 'frames', 'depth', 'roof' and 'float' are numbers.")
			: Checked(new(Text("picture") ?? "", tiles, Text("name"), frames is 1 or 2 or 4 ? (int)frames : 0, depth, back, above) { Roof = walls, Category = Text("category")?.ToLowerInvariant(), Tags = tags });

		string? Text(string key) => read[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim().Length > 0 ? text.Trim() : null;

		List<string>? Words() => read["tags"] switch
		{
			null => [],
			JsonArray list when list.All(tag => tag is JsonValue value && value.TryGetValue<string>(out _)) =>
				[.. list.Select(tag => tag!.GetValue<string>().Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal)],
			_ => null,
		};

		double? Number(string key, double otherwise) => read[key] is not { } node ? otherwise : node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;
	}

	/// <summary>The picture as <see cref="Read"/> takes it, on one line.</summary>
	public string Write()
	{
		var written = new JsonObject { ["picture"] = Asset };
		if (Tiles != 1) written["tiles"] = Tiles;
		if (!string.IsNullOrWhiteSpace(Name)) written["name"] = Name.Trim();
		if (Category is not null) written["category"] = Category;
		if (Tags.Count > 0) written["tags"] = new JsonArray([.. Tags.Select(tag => JsonValue.Create(tag))]);
		if (Frames != 1) written["frames"] = Frames;
		if (Depth != 0 && (Depth != 1 || DepthAsset is null)) written["depth"] = Depth;
		if (Depth != 0 && DepthAsset is not null) written["depth_picture"] = DepthAsset;
		if (Roof != 0) written["roof"] = Roof;
		if (Float != 0) written["float"] = Float;
		return written.ToJsonString(MapJsonReader.Plain);
	}

	private static Result<MapPictureSpec> Checked(MapPictureSpec spec) =>
		!InLibrary(spec.Asset) ? new Error<string>($"'picture' is a file of the media library, {Library}...")
		: spec.Tiles is not (>= LeastTiles and <= MostTiles) ? new Error<string>(string.Create(CultureInfo.InvariantCulture, $"'tiles' is from {LeastTiles} to {MostTiles}."))
		: spec.Frames is not (1 or 2 or 4) ? new Error<string>("'frames' is 1, 2 or 4.")
		: spec.Depth is not (>= 0 and <= MostDepth) ? new Error<string>($"'depth' is from 0 to {MostDepth} tiles.")
		: spec.DepthAsset is { } depth && !InLibrary(depth) ? new Error<string>($"'depth_picture' is a file of the media library, {Library}...")
		: spec.Category is { } category && !TileCategories.Named.Contains(category) ? new Error<string>($"'category' is one of {string.Join(", ", TileCategories.Named)}.")
		: spec.Tags.FirstOrDefault(tag => !TileCategories.IsTag(tag)) is { } bad ? new Error<string>($"'{bad}' is not a tag: letters, digits and hyphens, at most {TileCategories.TagLength} long.")
		: spec.Tags.Count > TileCategories.MostTags ? new Error<string>($"'tags' has at most {TileCategories.MostTags} tags.")
		: spec.Float is not (>= 0 and <= MostFloat) ? new Error<string>($"'float' is from 0 to {MostFloat} tiles.")
		: spec.Roof is not (>= 0 and <= MostRoof) ? new Error<string>($"'roof' is from 0 to {MostRoof} tiles.")
		: spec.Roof > 0 && (spec.Depth > 0 || spec.Float > 0) ? new Error<string>("A picture with a 'roof' has no 'depth', 'depth_picture' or 'float'.")
		: spec;
}
