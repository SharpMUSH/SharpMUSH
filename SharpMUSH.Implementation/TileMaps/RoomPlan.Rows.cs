namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The rows of joined houses along the streets of a town.</summary>
public sealed partial class RoomPlan
{
	/// <summary>The places of the rows.</summary>
	private readonly HashSet<(int X, int Y)> _rows = [];

	/// <summary>The type that draws a row; null for a town with none.</summary>
	private string? _row;

	/// <summary>
	/// Puts a house on every free place beside a street of the town. Houses side by side are one row, so those around a block close it,
	/// with a yard of open land in the middle where there is space for one. A place with no house beside it stays empty, and so
	/// does the land of a room beside the town.
	/// </summary>
	private void Rows()
	{
		if (_spec.Rows is null || Ground(ground => ground.Id == _spec.Rows) is not { } type) return;
		_row = type;
		_rows.UnionWith(_rooms.Where(room => room.Land == _built && !IsGate(room)).SelectMany(Plots).Distinct().SelectMany(plot => Block(plot.X, plot.Y))
			.Where(at => Free(at.X, at.Y) && Beside(at, _streets.Contains) && Near(at.X, at.Y).All(room => room.Land == _built)));
		_rows.RemoveWhere(at => !Beside(at, _rows.Contains));
		_taken.UnionWith(_rows);
		foreach (var at in _rooms.SelectMany(Plots).Distinct().SelectMany(plot => Block(plot.X, plot.Y)).Where(at => Free(at.X, at.Y) && Steps.All(step => IsClosed(at.X + step.X, at.Y + step.Y))))
			_yards[at] = _open;

		bool IsClosed(int x, int y) => _rows.Contains((x, y)) || _yards.ContainsKey((x, y));

		IEnumerable<(int X, int Y)> Block(int x, int y) =>
			from up in Enumerable.Range(1, _spacing - 1) from across in Enumerable.Range(1, _spacing - 1) select (x * _spacing + across, y * _spacing + up);

		static bool Beside((int X, int Y) at, Func<(int X, int Y), bool> holds) => Steps.Any(step => holds((at.X + step.X, at.Y + step.Y)));
	}
}
