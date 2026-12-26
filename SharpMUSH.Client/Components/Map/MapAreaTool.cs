using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>A form that makes something in an area of the map, which the builder can choose on the map: by two of its corners, or on a map of rooms by dragging over it.</summary>
public abstract class MapAreaTool(LandArea area)
{
	private (int X, int Y)? _corner;

	public bool Open { get; private set; }

	public LandArea Area { get; private protected set; } = area;

	/// <summary>Whether the builder is choosing the area on the map.</summary>
	public bool Picking { get; private set; }

	/// <summary>Whether the first corner has been chosen.</summary>
	public bool HasCorner => _corner is not null;

	/// <summary>The area to outline on the map. While it is being chosen, this is the first corner only.</summary>
	public virtual LandArea? Outline => !Open ? null : !Picking ? Area : _corner is { } corner ? LandArea.Between(Area.Space, corner, corner) : null;

	private protected void Show() => Open = true;

	public void Hide() => (Open, Picking, _corner) = (false, false, null);

	/// <summary>Sets another area. What was made in the old area stays in the plan, and what is made next is a new change.</summary>
	public void Move(LandArea area)
	{
		if (area == Area) return;
		Area = area;
		Forget();
	}

	/// <summary>Leaves what was made last in the plan as it is: what is made next does not replace it.</summary>
	private protected abstract void Forget();

	public void Pick() => (Picking, _corner) = (true, null);

	public void StopPicking() => (Picking, _corner) = (false, null);

	/// <summary>Uses a clicked place as the first corner, or as the second.</summary>
	public void Choose(int x, int y)
	{
		if (_corner is not { } corner)
		{
			_corner = (x, y);
			return;
		}

		Move(LandArea.Between(Area.Space, corner, (x, y)));
		StopPicking();
	}

	/// <summary>Uses the rectangle around the cells the builder drew over.</summary>
	public void Draw(IReadOnlyList<(int X, int Y)> cells)
	{
		if (cells.Count > 0) Move(LandArea.Between(Area.Space, (cells.Min(cell => cell.X), cells.Min(cell => cell.Y)), (cells.Max(cell => cell.X), cells.Max(cell => cell.Y))));
		StopPicking();
	}

	/// <summary>A random seed.</summary>
	public static int Next() => Random.Shared.Next(1, 100_000);
}
