namespace SharpMUSH.Client.Components.Map;

/// <summary>The icons of the wall tools (<see cref="MapWallBar"/>), each drawn in MudBlazor's 24-unit square.</summary>
public static class MapWallIcons
{
	private const string Door = "<path d=\"M4 21h16M6.5 21V3h9v18\"/>";

	private static string Lines(string shapes) =>
		$"<g fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{shapes}</g>";

	/// <summary>The icon of a shape; null is choosing places.</summary>
	public static string Shape(MapWallShape? shape) => shape switch
	{
		// A pointer.
		null => Lines("<path d=\"M6 3l12 9-5.4 1 3 6-2.6 1.3-3-6L6 18z\"/>"),
		// Steps along the lines of a grid, with a dot at each end.
		MapWallShape.Line => Lines("<path d=\"M4 18h6v-6h5V6h5\"/><g fill=\"currentColor\"><circle cx=\"4\" cy=\"18\" r=\"1.4\"/><circle cx=\"20\" cy=\"6\" r=\"1.4\"/></g>"),
		MapWallShape.Rectangle => Lines("<path d=\"M4 6h16v12H4z\"/>"),
		MapWallShape.Ellipse => Lines("<ellipse cx=\"12\" cy=\"12\" rx=\"9\" ry=\"6.5\"/>"),
		// An uneven patch of land with a line around it.
		MapWallShape.Terrain => Lines("<path d=\"M4 9h4V4h8v4h4v7h-5v5H7v-5H4z\"/><path stroke=\"none\" fill=\"currentColor\" opacity=\".45\" d=\"M7 11.5h3.5V7h3v3.5H17v2h-4.5v5h-3v-5H7z\"/>"),
		// A dashed box with a line inside it.
		_ => Lines("<path stroke-dasharray=\"2.6 3\" d=\"M4 4h16v16H4z\"/><path stroke-width=\"2.6\" d=\"M8.5 15.5l7-7\"/>"),
	};

	/// <summary>The icon of what is drawn, by <see cref="MapWallBrush.Key"/>.</summary>
	public static string Brush(string key) => key switch
	{
		// Bricks.
		"wall" => Lines("<path d=\"M3 5h18v14H3zM3 9.7h18M3 14.3h18M9 5v4.7M15.5 5v4.7M6 9.7v4.6M12 9.7v4.6M18 9.7v4.6M9 14.3V19M15.5 14.3V19\"/>"),
		"window" => Lines("<path d=\"M5 3.5h14V19H5zM12 3.5V19M5 11.2h14M3 21h18\"/>"),
		"lock" => Lines("<path d=\"M5 11h14v9.5H5zM8 11V7.5a4 4 0 0 1 8 0V11M12 14.5v2.5\"/>"),
		"door" => Lines($"{Door}<path d=\"M13 12v1.5\"/>"),
		// Bricks with the outline of a door in them.
		"secret" => Lines("<path d=\"M3 5h18v14H3zM3 9.7h5M16 9.7h5M3 14.3h5M16 14.3h5\"/><path stroke-dasharray=\"2 2.4\" d=\"M8 19V7.5h8V19\"/>"),
		"oneway" => Lines($"{Door}<path d=\"M10 12h11M18 9l3 3-3 3\"/>"),
		"curtain" => Lines("<path d=\"M3 4h18M5 4v16M19 4v16M5 20c3-2 5-7 5-16M19 20c-3-2-5-7-5-16\"/>"),
		"open" => Lines("<path d=\"M8.5 19.5 3.8 14.8a1.5 1.5 0 0 1 0-2.1l8.4-8.4a1.5 1.5 0 0 1 2.1 0l5.4 5.4a1.5 1.5 0 0 1 0 2.1l-7.7 7.7zM8 8.5l7.5 7.5M8.5 19.5H20\"/>"),
		// Two layers, one like the other.
		_ => Lines("<path d=\"M12 3.5l8.5 4.7-8.5 4.7-8.5-4.7zM3.5 12.5l8.5 4.7 8.5-4.7M3.5 16.5l8.5 4.7 8.5-4.7\"/>"),
	};

	/// <summary>Turns a one-way door around.</summary>
	public static readonly string Turn = Lines("<path d=\"M4 8h15M15.5 4.5 19 8l-3.5 3.5M20 16H5M8.5 12.5 5 16l3.5 3.5\"/>");
}
