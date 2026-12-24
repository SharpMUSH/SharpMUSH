namespace SharpMUSH.Library.Maps;

/// <summary>What a layer of a kind lies on.</summary>
public enum MapLayerGround
{
	/// <summary>The whole level, always.</summary>
	Level,

	/// <summary>The places it names, or the whole level when it names none.</summary>
	Anywhere,

	/// <summary>The places it names, and nothing when it names none.</summary>
	Places,
}

/// <summary>One thing a kind of layer draws.</summary>
/// <param name="Settings">What it sets of the drawing's settings. One it leaves out is the layer's setting of that name, else the drawing's own.</param>
public sealed record MapLayerPart(MapDrawing Drawing, IReadOnlyDictionary<string, MapSetting> Settings)
{
	public MapLayerPart(MapDrawing drawing) : this(drawing, new Dictionary<string, MapSetting>()) { }

	/// <summary>Every setting of the drawing as <paramref name="layer"/> has it. The layer's strength scales the part's own.</summary>
	public IReadOnlyDictionary<string, MapSetting> Of(MapLayerSpec layer) => Drawing.Fields.ToDictionary(field => field.Id, field =>
	{
		var own = Settings.TryGetValue(field.Id, out var set) ? set : (MapSetting?)null;
		if (field.Id == MapDrawing.Strength) return Math.Round((own?.Number ?? 100) * (layer.Value(field.Id)?.Number ?? 100) / 100, 2);
		return own ?? layer.Value(field.Id) ?? field.Default ?? "";
	});
}

/// <summary>
/// A kind of layer, as data: what a builder may set on one and what it draws. The game's own are
/// <see cref="MapLayerKinds.BuiltIn"/>.
/// </summary>
/// <param name="Id">What a layer calls it (<c>kind</c>).</param>
/// <param name="Fields">What a layer of it may set, in the order the map settings list them.</param>
/// <param name="Parts">What it draws, from the ground up.</param>
public sealed record MapLayerKind(string Id, MapLayerGround Ground, IReadOnlyList<MapField> Fields, IReadOnlyList<MapLayerPart> Parts)
{
	/// <summary>What the map settings call it; null for the portal's own word for <see cref="Id"/>.</summary>
	public string? Name { get; init; }

	/// <summary>The setting called <paramref name="id"/>, or null.</summary>
	public MapField? Field(string id) => Fields.FirstOrDefault(field => field.Id == id);
}

/// <summary>The kinds of layer a map may use.</summary>
public sealed class MapLayerKinds(IEnumerable<MapLayerKind> kinds)
{
	private readonly Dictionary<string, MapLayerKind> _byId = kinds.ToDictionary(kind => kind.Id, StringComparer.OrdinalIgnoreCase);

	/// <summary>Every kind, in the order they are offered.</summary>
	public IReadOnlyList<MapLayerKind> All => [.. _byId.Values];

	public MapLayerKind? Find(string? id) => id is not null && _byId.TryGetValue(id, out var kind) ? kind : null;

	private const string Colour = "colour", Wind = "wind";

	/// <summary>The kinds every game has.</summary>
	public static MapLayerKinds BuiltIn { get; } = new(
	[
		new("light", MapLayerGround.Places,
			[MapDrawing.Glow.Field(Colour)!, Strong(70), MapDrawing.Glow.Field("reach")!, MapDrawing.Glow.Field("flicker")!], [new(MapDrawing.Glow)]),
		new("dark", MapLayerGround.Anywhere, [MapDrawing.Tint.Field(Colour)!, Strong(70)], [new(MapDrawing.Tint)]),
		new("fog", MapLayerGround.Anywhere, [MapDrawing.Haze.Field(Colour)!, Strong(70), MapDrawing.Haze.Field("drift")!], [new(MapDrawing.Haze)]),
		new("sky", MapLayerGround.Level, [MapDrawing.Flock.Field("sprite")!, MapDrawing.Flock.Field("count")!], [new(MapDrawing.Flock)]),
		new("backdrop", MapLayerGround.Level, MapDrawing.Backdrop.Fields, [new(MapDrawing.Backdrop)]),
		new("edge", MapLayerGround.Level, MapDrawing.Ground.Fields, [new(MapDrawing.Ground)]),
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

	/// <summary>Something in the air that a layer gives a colour and a wind.</summary>
	private static MapLayerKind Weather(string id, string colour, int wind, params MapLayerPart[] parts) =>
		new(id, MapLayerGround.Anywhere, [MapField.Colour(Colour, colour), Strong(70), MapField.Number(Wind, -100, 100, wind)], parts);

	private static MapLayerPart Veil(string colour, int strength) => new(MapDrawing.Tint, new Dictionary<string, MapSetting> { [Colour] = colour, [MapDrawing.Strength] = strength });

	private static MapLayerPart Many(string shape, double size, double fall, double height, int count, Dictionary<string, MapSetting> more) =>
		new(MapDrawing.Particles, new Dictionary<string, MapSetting>(more) { ["shape"] = shape, ["size"] = size, ["fall"] = fall, ["height"] = height, ["count"] = count });
}
