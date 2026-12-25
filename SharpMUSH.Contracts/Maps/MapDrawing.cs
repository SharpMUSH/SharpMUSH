namespace SharpMUSH.Library.Maps;

/// <summary>
/// One of the ways a map view can draw over tile pictures, and the settings it takes. A <see cref="MapEffectKind"/> is made of
/// these, so a kind is data alone: a view that knows the drawings draws every kind there is.
/// </summary>
/// <param name="Id">What the views call it.</param>
/// <param name="Most">The most of it on one level.</param>
public sealed record MapDrawing(string Id, int Most, IReadOnlyList<MapField> Fields)
{
	/// <summary>How much of a drawing there is, 0 to 100: a drawing that has it takes an effect's own times its part's.</summary>
	public const string Strength = "strength";

	/// <summary>The most things one flock has in view at once.</summary>
	public const int MostInView = 60;

	/// <summary>The shapes one of many particles may have: a line along the way it goes, a hard grain, a soft flake, a light that darkness does not dim, or a slanting shaft of light, as long as it is high and leaning over by its length.</summary>
	public static readonly IReadOnlyList<string> Shapes = ["streak", "grain", "flake", "spark", "shaft"];

	/// <summary>Light that falls around places: how far it reaches, in places, and how much it wavers, as a flame does.</summary>
	public static MapDrawing Glow { get; } = new("glow", int.MaxValue,
		[MapField.Colour("colour", "#ffb45a"), Full(), MapField.Number("reach", 0.5, 20, 3, 0.5), MapField.Number("flicker", 0, 100, 0)]);

	/// <summary>Fog that lies on the ground, and how fast it moves.</summary>
	public static MapDrawing Haze { get; } = new("haze", 4, [MapField.Colour("colour", "#d4dde2"), Full(), MapField.Number("drift", 0, 100, 30)]);

	/// <summary>The land takes on a colour: darkness, which light opens, or the grey of rain.</summary>
	public static MapDrawing Tint { get; } = new("tint", 8, [MapField.Colour("colour", "#141830"), Full()]);

	/// <summary>Pictures of the tile set that cross the sky or come down, and how many are in view at the most.</summary>
	public static MapDrawing Flock { get; } = new("flock", int.MaxValue, [new("sprite", MapFieldType.Sprite), MapField.Number("count", 1, MostInView, 3), Full()]);

	/// <summary>
	/// Many small things in the air: sizes are in sixteenths of a tile, distances in tiles and speeds in tiles a second. One is
	/// <c>size</c> wide, a streak <c>length</c> long; it falls at <c>fall</c>, or rises when that is below 0, from or to
	/// <c>height</c> over the ground, swings <c>sway</c> far, and a full <c>wind</c> takes it <c>carry</c> fast. <c>count</c> of
	/// them are over 48 by 32 tiles, and with <c>splash</c> each leaves a ring where it lands.
	/// </summary>
	public static MapDrawing Particles { get; } = new("particles", 4,
	[
		new("shape", MapFieldType.Choice) { Choices = Shapes, Default = "flake" }, MapField.Colour("colour", "#ffffff"), Full(),
		MapField.Number("size", 0.2, 48, 2, 0.1), MapField.Number("length", 0, 40, 0, 0.5), MapField.Number("fall", -30, 30, 2, 0.05),
		MapField.Number("height", 0, 20, 6, 0.1), MapField.Number("sway", 0, 5, 0, 0.1), MapField.Number("carry", 0, 30, 0, 0.1),
		MapField.Number("wind", -100, 100, 0), MapField.Number("count", 1, 6000, 1000), new("splash", MapFieldType.Switch) { Default = false },
	]);

	/// <summary>
	/// Smoke or steam that rises from places: from <c>from</c> tiles over the ground, <c>rise</c> further, and <c>size</c> tiles
	/// wide by then. It leans with its own <c>wind</c> and with that of the weather over the level.
	/// </summary>
	public static MapDrawing Plume { get; } = new("plume", int.MaxValue,
	[
		MapField.Colour("colour", "#c8c4c0"), Full(), MapField.Number("size", 0.1, 5, 0.7, 0.05), MapField.Number("rise", 0.2, 10, 1.6, 0.1),
		MapField.Number("from", 0, 6, 0, 0.01), MapField.Number("wind", -100, 100, 20),
	]);

	/// <summary>Lightning over the whole view, once in a while.</summary>
	public static MapDrawing Flash { get; } = new("flash", 1, [Full()]);

	/// <summary>
	/// What shows behind the map, past its edge: two colours, one going over into the other from the top of the view down, and over
	/// them a picture as large as the view.
	/// </summary>
	public static MapDrawing Backdrop { get; } = new("backdrop", 1,
		[MapField.Colour("top", "#5f93c4"), MapField.Colour("bottom", "#cfdfe6"), new("picture", MapFieldType.Picture) { Default = "" }]);

	/// <summary>
	/// Ground in every place the map leaves empty, and <c>reach</c> places past its edge, which is then straight. It is drawn in the
	/// pictures themselves, so a view is not told of it.
	/// </summary>
	public static MapDrawing Ground { get; } = new("ground", 1, [new("ground", MapFieldType.Terrain), MapField.Number("reach", 0, 20, 1)]);

	/// <summary>
	/// Changes the level's palette towards the tile set's palette called <c>night</c>, in which windows and lamps are lit.
	/// <c>strength</c> is how far, and <c>warmth</c> how orange the light is. A view draws nothing for it: it shows the palette
	/// that <see cref="MapNight"/> gives. When a level has several, the last one counts.
	/// </summary>
	public static MapDrawing Night { get; } = new("night", int.MaxValue, [Full(), MapField.Number("warmth", 0, 100, 0)]);

	/// <summary>Whatever a plugin's own script draws. It is told every setting of the effect, whatever they are called.</summary>
	public static MapDrawing Script { get; } = new("script", 4, [Full()]);

	public static IReadOnlyList<MapDrawing> All { get; } = [Glow, Haze, Tint, Flock, Particles, Plume, Flash, Backdrop, Ground, Night, Script];

	/// <summary>The setting called <paramref name="id"/>, or null.</summary>
	public MapField? Field(string id) => Fields.FirstOrDefault(field => field.Id == id);

	private static MapField Full() => MapField.Number(Strength, 0, 100, 100);
}
