namespace SharpMUSH.Client.Components.Map;

/// <summary>What a press or a drag on the map does while one of the drawing tools is in use.</summary>
public enum MapDrawShape
{
	/// <summary>Chooses the rooms or joined places inside a dragged box, or the clicked one.</summary>
	Choose,

	/// <summary>
	/// Digs a room on each cell a drag passes, each joined to the one before it. On a picture, digs one room where it ends. On a map of joined
	/// places, adds places along the drag.
	/// </summary>
	Path,

	/// <summary>Digs a room on each cell of a dragged box, or adds places to it, each joined to those beside it.</summary>
	Block,

	/// <summary>Chooses a rectangle of cells, of any size.</summary>
	Frame,

	/// <summary>Joins the rooms or places a drag passes, each to the next.</summary>
	Connect,

	/// <summary>Paints the places a drag passes.</summary>
	Brush,

	/// <summary>Paints the places of a dragged box.</summary>
	Area,

	/// <summary>Paints the clicked place and all places of the same terrain joined to it.</summary>
	Fill,
}

/// <summary>What the drawing tools for rooms and terrain, the map and the page share.</summary>
public sealed class MapDrawTool
{
	/// <summary>What a press on the map does; null when no drawing tool is in use, and a click chooses.</summary>
	public MapDrawShape? Shape { get; private set; }

	/// <summary>What new rooms are called; see <see cref="MapPlan.NewNames"/>. Empty uses a name in the reader's language.</summary>
	public string Pattern { get; set; } = "";

	/// <summary>The exits made lead one way only.</summary>
	public bool OneWay { get; set; }

	/// <summary>The terrain type of the places added to a map of joined places.</summary>
	public string Terrain { get; set; } = "";

	/// <summary>How many cells apart the places are that a drag adds to a map of joined places: side by side, no way shows between them.</summary>
	public int Apart { get; set; } = 2;

	/// <summary>How many places wide the brush is.</summary>
	public int Size { get; set; } = 1;

	/// <summary>A drag is going on. Setting it to false ends the drag without drawing.</summary>
	public bool Dragging { get; set; }

	public bool Paints => Shape is MapDrawShape.Brush or MapDrawShape.Area or MapDrawShape.Fill;

	/// <summary>The map shows free cells past its rooms to draw on.</summary>
	public bool Digs => Shape is MapDrawShape.Path or MapDrawShape.Block or MapDrawShape.Frame;

	/// <summary>Starts using <paramref name="shape"/>, or stops drawing when it is null.</summary>
	public void Use(MapDrawShape? shape) => (Shape, Dragging) = (shape, false);
}

/// <summary>What was drawn with a drawing tool.</summary>
/// <param name="Cells">The cells or places drawn over, in order; empty for rooms alone and on a picture. For a <see cref="MapDrawShape.Frame"/>, two opposite corners.</param>
/// <param name="Rooms">The rooms chosen or passed, in order.</param>
/// <param name="Point">On a picture, where a new room goes; null when the drag ended on a room.</param>
/// <param name="Add">Shift was held: rooms are added to those chosen.</param>
/// <param name="Mouse">It was drawn with a mouse, so there is a keyboard to type a name with.</param>
public sealed record MapDrawn(MapDrawShape Shape, IReadOnlyList<(int X, int Y)> Cells, IReadOnlyList<string> Rooms, (double X, double Y)? Point, bool Add, bool Mouse);
