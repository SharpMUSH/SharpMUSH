using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A side of a place, as that place has it.</summary>
public readonly record struct MapSide(int X, int Y, string Side);

/// <summary>What a builder can draw on the sides of places. Each brush sets whether people can walk through a side and see through it.</summary>
/// <param name="Key">Its name: a side's state (<c>wall</c>, <c>door</c>, <c>secret</c>, <c>oneway</c>, <c>lock</c>, <c>open</c> or <see cref="MapPlan.OrdinarySide"/>), or <c>window</c> or <c>curtain</c>.</param>
/// <param name="State">The state it gives a side.</param>
/// <param name="Sight">Whether the side can be seen through; empty leaves it to the map's own setting, and null keeps what the side has.</param>
public sealed record MapWallBrush(string Key, string State, string? Sight)
{
	/// <summary>A wall that can be seen through.</summary>
	public static readonly MapWallBrush Window = new("window", "wall", MapSight.Clear);

	/// <summary>An open side that cannot be seen through.</summary>
	public static readonly MapWallBrush Curtain = new("curtain", "open", MapSight.Blocked);

	public static readonly MapWallBrush Wall = Plain("wall");

	public static readonly MapWallBrush OneWay = Plain("oneway");

	/// <summary>Takes away what is on a side.</summary>
	public static readonly MapWallBrush Erase = Plain("open");

	private static readonly MapWallBrush[] Every = [Wall, Window, Plain("door"), Plain("lock"), Plain("secret"), OneWay, Curtain, Erase];

	/// <summary>The brushes there are, with one that puts a side back as it ordinarily is when drawing for one reality.</summary>
	public static IReadOnlyList<MapWallBrush> For(string? reality) => reality is null ? Every : [.. Every, Plain(MapPlan.OrdinarySide)];

	/// <summary>Whether a refused mover is told why.</summary>
	public bool Refuses => State is "wall" or "secret" or "lock" or "oneway";

	private static MapWallBrush Plain(string state) => new(state, state, "");
}

/// <summary>What a press or a drag on the map does while the wall tools are in use.</summary>
public enum MapWallShape
{
	/// <summary>Draws along the lines between places that a drag follows, or the clicked line.</summary>
	Line,

	/// <summary>Draws around the places inside a dragged rectangle, or around the clicked place.</summary>
	Rectangle,

	/// <summary>Draws around the places inside an ellipse that fills the dragged box, or around the clicked place.</summary>
	Ellipse,

	/// <summary>Draws around the clicked place and all places of the same terrain joined to it.</summary>
	Terrain,

	/// <summary>Selects what is already drawn: the clicked line, or all lines inside a dragged box.</summary>
	Select,
}

/// <summary>What the wall tools over the map (<see cref="MapWallBar"/>) and the map share.</summary>
public sealed class MapWallTool
{
	private MapWallShape _drawn = MapWallShape.Line;

	/// <summary>What a press on the map does; null when the wall tools are not in use, and a click chooses a place.</summary>
	public MapWallShape? Shape { get; private set; }

	/// <summary>What is drawn.</summary>
	public MapWallBrush Brush { get; private set; } = MapWallBrush.Wall;

	public bool Selecting => Shape == MapWallShape.Select;

	/// <summary>One-way doors lead the other way.</summary>
	public bool Reverse { get; set; }

	/// <summary>What a mover refused at the sides drawn next is told.</summary>
	public string Reason { get; set; } = "";

	/// <summary>The sides selected, each on the place that owns it.</summary>
	public HashSet<MapSide> Selected { get; } = [];

	/// <summary>A drag is going on. Setting it to false ends the drag without drawing.</summary>
	public bool Dragging { get; set; }

	/// <summary>The outline last drawn stops where the loaded part of the map does.</summary>
	public bool Cut { get; set; }

	private (int Level, string? Reality) _sheet;

	/// <summary>Sets the level and reality the map shows. A change of either clears the selection.</summary>
	public MapWallTool On(int level, string? reality)
	{
		if (_sheet != (level, reality)) Selected.Clear();
		_sheet = (level, reality);
		return this;
	}

	/// <summary>Starts using <paramref name="shape"/>, or stops drawing when it is null.</summary>
	public void Use(MapWallShape? shape)
	{
		if (shape is { } drawn and not MapWallShape.Select) _drawn = drawn;
		Shape = shape;
		(Dragging, Cut) = (false, false);
		if (!Selecting) Selected.Clear();
	}

	/// <summary>Draws <paramref name="brush"/> from now on, with the shape last drawn with.</summary>
	public void Take(MapWallBrush brush)
	{
		Brush = brush;
		if (Shape is null or MapWallShape.Select) Use(_drawn);
	}

	/// <summary>
	/// Selects <paramref name="sides"/> in place of what was selected. With <paramref name="add"/> they are added to it, or taken
	/// out of it when all of them were selected already.
	/// </summary>
	public void Select(IReadOnlyList<MapSide> sides, bool add)
	{
		if (!add) Selected.Clear();
		if (add && sides.Count > 0 && sides.All(Selected.Contains)) Selected.ExceptWith(sides);
		else Selected.UnionWith(sides);
	}
}
