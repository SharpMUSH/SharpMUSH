namespace SharpMUSH.Client.Components.Map;

/// <summary>The icons of the tools that draw rooms and terrain, each drawn in MudBlazor's 24-unit square.</summary>
public static class MapDrawIcons
{
	private static string Lines(string shapes) =>
		$"<g fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{shapes}</g>";

	/// <summary>Turns what is pasted: an arrow round a corner over a box.</summary>
	public static readonly string Turn = Lines("<path d=\"M4 13h8v8H4zM9 8.5V8a4 4 0 0 1 4-4h1a5 5 0 0 1 5 5v4M16 10.5l3 3 3-3\"/>");

	/// <summary>Flips it left to right: two triangles on either side of a line.</summary>
	public static readonly string FlipAcross = Lines("<path stroke-dasharray=\"2.6 3\" d=\"M12 3v18\"/><path d=\"M9 6v12H2.5z\"/><path fill=\"currentColor\" d=\"M15 6v12h6.5z\"/>");

	/// <summary>Flips it top to bottom.</summary>
	public static readonly string FlipDown = Lines("<path stroke-dasharray=\"2.6 3\" d=\"M3 12h18\"/><path d=\"M6 9h12V2.5z\"/><path fill=\"currentColor\" d=\"M6 15h12v6.5z\"/>");

	/// <summary>The icon of a tool; null is choosing and moving.</summary>
	public static string Shape(MapDrawShape? shape) => shape switch
	{
		null => MapWallIcons.Shape(null),
		// A dashed box around a room.
		MapDrawShape.Choose => Lines("<path stroke-dasharray=\"2.6 3\" d=\"M3.5 3.5h17v17h-17z\"/><path fill=\"currentColor\" d=\"M9 9h6v6H9z\"/>"),
		// Three rooms along a bend.
		MapDrawShape.Path => Lines("<path d=\"M3 14.5h6v6H3zM15 14.5h6v6h-6zM15 3.5h6v6h-6zM9 17.5h6M18 14.5v-5\"/>"),
		// Four rooms in a square, joined.
		MapDrawShape.Block => Lines("<path d=\"M3.5 3.5H9V9H3.5zM15 3.5h5.5V9H15zM3.5 15H9v5.5H3.5zM15 15h5.5v5.5H15zM9 6.2h6M9 17.8h6M6.2 9v6M17.8 9v6\"/>"),
		// Two rooms with an arrow both ways between them.
		MapDrawShape.Connect => Lines("<path d=\"M2.5 8.5H7v7H2.5zM17 8.5h4.5v7H17zM9 12h6M10.8 10 9 12l1.8 2M13.2 10l1.8 2-1.8 2\"/>"),
		MapDrawShape.Brush => Lines("<path d=\"M20 4 10.5 13.5M8 13.5c-2.5 0-3.5 1.8-3.5 3.5 0 1.5-.8 2.3-1.8 2.8 3.8.9 8.3 0 8.3-3.3 0-1.7-1.3-3-3-3z\"/>"),
		// A dashed box over the lines of a grid.
		MapDrawShape.Places => Lines("<path stroke-dasharray=\"2.6 3\" d=\"M3.5 3.5h17v17h-17z\"/><path fill=\"currentColor\" fill-opacity=\".3\" stroke-width=\"1.4\" d=\"M7.5 7.5h9v9h-9zM12 7.5v9M7.5 12h9\"/>"),
		MapDrawShape.Area => Lines("<path fill=\"currentColor\" fill-opacity=\".3\" d=\"M4 6h16v12H4z\"/>"),
		// A tilted bucket with a drop.
		_ => Lines("<path fill=\"currentColor\" fill-opacity=\".3\" d=\"M4 12.5 11.5 5l7 7-7.5 7.5a1.4 1.4 0 0 1-2 0l-5-5a1.4 1.4 0 0 1 0-2z\"/><path d=\"M9 2.5 11.5 5M20.5 15.5c1 1.5 1.5 2.3 1.5 3.2a1.5 1.5 0 0 1-3 0c0-.9.5-1.7 1.5-3.2z\"/>"),
	};
}
