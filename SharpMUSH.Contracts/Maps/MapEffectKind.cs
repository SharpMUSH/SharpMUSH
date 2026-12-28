using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace SharpMUSH.Library.Maps;

/// <summary>What an effect of a kind lies on.</summary>
public enum MapEffectGround
{
	/// <summary>The whole level, always.</summary>
	Level,

	/// <summary>The places it names, or the whole level when it names none.</summary>
	Anywhere,

	/// <summary>The places it names, and nothing when it names none.</summary>
	Places,
}

/// <summary>One thing a kind of effect draws.</summary>
/// <param name="Settings">What it sets of the drawing's settings. One it leaves out is the effect's setting of that name, else the drawing's own.</param>
public sealed record MapEffectPart(MapDrawing Drawing, IReadOnlyDictionary<string, MapSetting> Settings)
{
	public MapEffectPart(MapDrawing drawing) : this(drawing, new Dictionary<string, MapSetting>()) { }

	/// <summary>The drawing's settings that are the effect's under another name: which field each is from.</summary>
	public IReadOnlyDictionary<string, string> From { get; init; } = new Dictionary<string, string>();

	/// <summary>The picture a package brings for it; null for none.</summary>
	public MapPartPicture? Picture { get; init; }

	/// <summary>Where the game serves the script of a <see cref="MapDrawing.Script"/>, which the plugin that brings the kind names.</summary>
	public string? Script { get; init; }

	/// <summary>The field that <paramref name="setting"/> of the drawing is the effect's from, whether or not the kind has it; null when the part sets it.</summary>
	public string? Source(MapField setting) => From.TryGetValue(setting.Id, out var name) ? name : Settings.ContainsKey(setting.Id) && setting.Id != MapDrawing.Strength ? null : setting.Id;

	/// <summary>Every setting of the drawing as <paramref name="effect"/> has it. The effect's strength scales the part's own.</summary>
	public IReadOnlyDictionary<string, MapSetting> Of(MapEffectSpec effect) => Drawing.Fields.ToDictionary(field => field.Id, field =>
	{
		var own = Settings.TryGetValue(field.Id, out var set) ? set : (MapSetting?)null;
		if (field.Id == MapDrawing.Strength) return Math.Round((own?.Number ?? 100) * (effect.Value(From.GetValueOrDefault(field.Id, field.Id))?.Number ?? 100) / 100, 2);
		return own ?? effect.Value(From.GetValueOrDefault(field.Id, field.Id)) ?? field.Default ?? "";
	});
}

/// <summary>A picture a package brings for a part of a kind of effect: one of many particles, or what a backdrop shows.</summary>
/// <param name="File">Its path in the package.</param>
/// <param name="Frames">How many frames it has, one below another.</param>
public sealed record MapPartPicture(string File, int Frames = 1)
{
	public const double UsualSpeed = 6;

	/// <summary>Frames a second.</summary>
	public double Speed { get; init; } = UsualSpeed;

	/// <summary>Its bytes, once read from the package.</summary>
	public byte[]? Content { get; init; }
}

/// <summary>
/// A kind of effect, as data: what a builder may set on one and what it draws. The game's own are
/// <see cref="MapEffectKinds.BuiltIn"/>.
/// </summary>
/// <param name="Id">What an effect calls it (<c>kind</c>).</param>
/// <param name="Fields">What an effect of it may set, in the order the map settings list them.</param>
/// <param name="Parts">What it draws, from the ground up.</param>
[JsonConverter(typeof(MapEffectKindConverter))]
public sealed record MapEffectKind(string Id, MapEffectGround Ground, IReadOnlyList<MapField> Fields, IReadOnlyList<MapEffectPart> Parts)
{
	/// <summary>What the map settings call it; null for the portal's own word for <see cref="Id"/>.</summary>
	public string? Name { get; init; }

	/// <summary>The setting called <paramref name="id"/>, or null.</summary>
	public MapField? Field(string id) => Fields.FirstOrDefault(field => field.Id == id);

	/// <summary>The package that brings it, from its <c>package/id</c>; null for one of the game's own.</summary>
	public string? Package => Id.IndexOf('/') is > 0 and var end ? Id[..end] : null;

	/// <summary>The kind without the bytes of its pictures, as a browser is told of it.</summary>
	public MapEffectKind Bare() => this with { Parts = [.. Parts.Select(part => part.Picture is { } picture ? part with { Picture = picture with { Content = null } } : part)] };
}

/// <summary>The kinds of effect a map may use.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed class MapEffectKinds(IEnumerable<MapEffectKind> kinds)
{
	private readonly Dictionary<string, MapEffectKind> _byId = kinds.ToDictionary(kind => kind.Id, StringComparer.OrdinalIgnoreCase);

	/// <summary>Every kind, in the order they are offered.</summary>
	public IReadOnlyList<MapEffectKind> All => [.. _byId.Values];

	/// <summary>These kinds and <paramref name="more"/>, leaving out any whose id is taken.</summary>
	public MapEffectKinds With(IEnumerable<MapEffectKind> more) => new(All.Concat(more).DistinctBy(kind => kind.Id, StringComparer.OrdinalIgnoreCase));

	/// <summary>The kind called <paramref name="id"/>, or null.</summary>
	public MapEffectKind? Find(string? id) => id is not null && _byId.TryGetValue(id, out var kind) ? kind : null;

	private const string Colour = "colour", Wind = "wind";

	/// <summary>The kinds every game has.</summary>
	public static MapEffectKinds BuiltIn { get; } = new(
	[
		new("light", MapEffectGround.Places,
			[MapDrawing.Glow.Field(Colour)!, Strong(70), MapDrawing.Glow.Field("reach")!, MapDrawing.Glow.Field("flicker")!], [new(MapDrawing.Glow)]),
		new("dark", MapEffectGround.Anywhere, [MapDrawing.Tint.Field(Colour)!, Strong(70)], [new(MapDrawing.Tint)]),
		new("night", MapEffectGround.Level, MapDrawing.Night.Fields, [new(MapDrawing.Night)]),
		new("fog", MapEffectGround.Anywhere, [MapDrawing.Haze.Field(Colour)!, Strong(70), MapDrawing.Haze.Field("drift")!], [new(MapDrawing.Haze)]),
		new("sky", MapEffectGround.Level, [MapDrawing.Flock.Field("sprite")!, MapDrawing.Flock.Field("count")!], [new(MapDrawing.Flock)]),
		new("backdrop", MapEffectGround.Level, MapDrawing.Backdrop.Fields, [new(MapDrawing.Backdrop)]),
		new("edge", MapEffectGround.Level, MapDrawing.Ground.Fields, [new(MapDrawing.Ground)]),
		Weather("rain", "#cfe2f4", 15, Veil("#4a6076", 45),
			Many("streak", 1, 15, 9, 2200, new() { ["length"] = 11, ["carry"] = 10, ["splash"] = true })),
		Weather("storm", "#cfe2f4", 45, Veil("#2c3c54", 75),
			Many("streak", 1.1, 19, 10, 3400, new() { ["length"] = 15, ["carry"] = 12, ["splash"] = true }), new(MapDrawing.Flash)),
		Weather("snow", "#ffffff", 15, Veil("#c4d2e4", 40), Many("flake", 2.8, 1.7, 7, 2000, new() { ["sway"] = 0.5, ["carry"] = 6 })),
		Weather("hail", "#eef6ff", 10, Veil("#66788c", 45), Many("grain", 1.9, 17, 9, 1100, new() { ["carry"] = 8, ["splash"] = true })),
		Weather("sand", "#f2d8a0", 80, Veil("#d09a56", 60), Many("streak", 1.2, 0.6, 3, 2800, new() { ["length"] = 9, ["sway"] = 0.2, ["carry"] = 13 })),
		Weather("ash", "#b8b0aa", 20, Veil("#6e625c", 45), Many("flake", 2.4, 0.9, 6, 1200, new() { ["sway"] = 0.7, ["carry"] = 3 })),
		Weather("embers", "#ff8a3a", 20, Many("spark", 2.4, -1.3, 5, 480, new() { ["sway"] = 0.6, ["carry"] = 3 })),
		Weather("fireflies", "#d6ff7a", 0, Many("spark", 3, 0, 1.4, 320, new() { ["sway"] = 1.2, ["carry"] = 1 })),
		Weather("motes", "#a8e8dc", 0, Many("spark", 2, -0.35, 3, 450, new() { ["sway"] = 0.5, ["carry"] = 1 })),
	]);

	private static MapField Strong(int usual) => MapField.Number(MapDrawing.Strength, 0, 100, usual);

	/// <summary>Something in the air that an effect gives a colour and a wind.</summary>
	private static MapEffectKind Weather(string id, string colour, int wind, params MapEffectPart[] parts) =>
		new(id, MapEffectGround.Anywhere, [MapField.Colour(Colour, colour), Strong(70), MapField.Number(Wind, -100, 100, wind)], parts);

	private static MapEffectPart Veil(string colour, int strength) => new(MapDrawing.Tint, new Dictionary<string, MapSetting> { [Colour] = colour, [MapDrawing.Strength] = strength });

	private static MapEffectPart Many(string shape, double size, double fall, double height, int count, Dictionary<string, MapSetting> more) =>
		new(MapDrawing.Particles, new Dictionary<string, MapSetting>(more) { ["shape"] = shape, ["size"] = size, ["fall"] = fall, ["height"] = height, ["count"] = count });
}
