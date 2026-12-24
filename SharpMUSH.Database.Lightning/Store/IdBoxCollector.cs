using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// Turns blocks, handed over in <see cref="IdBlockKey"/> order, back into ranges and boxes, joined across the blocks they
/// were cut into, and counts every id. Keeps the first <paramref name="most"/> of them, by their lowest corners.
/// </summary>
internal sealed class IdBoxCollector(int most)
{
	private readonly SortedSet<IdBox> _boxes = new(Comparer<IdBox>.Create(ByCorner));
	private readonly List<(IdBlockKey Key, IdBlock Block)> _band = [];
	private readonly Dictionary<IdRange, long> _tall = [];
	private IdRange? _run;
	private IdRange[] _further = [];
	private long _row;
	private long _count;
	private IdBox? _first;
	private IdBox? _last;
	private bool _truncated;

	public void Add(IdBlockKey key, in IdBlock block)
	{
		var count = block.Count;
		if (count == 0) return;
		_count += count;

		if (key.Axes == 1)
		{
			for (var from = 0; block.NextRun(from, out var first, out var last); from = last + 1) AddRun(new IdRange(key.Start(0) + first, key.Start(0) + last));
			return;
		}

		// A band is the squares beside each other: same axes, same further axes, same row of squares.
		if (_band.Count > 0 && !SameBand(_band[0].Key, key)) CloseBand();
		_band.Add((key, block));
	}

	public IdSetScanResult Result()
	{
		CloseRun();
		CloseBand();
		CloseLevel();
		return new IdSetScanResult([.. _boxes], _count, _first, _last, _truncated);
	}

	/// <summary>Ids before points, fewer axes before more, then by the lowest corner, the last axis counting most.</summary>
	private static int ByCorner(IdBox one, IdBox other)
	{
		var order = one.Axes.Count.CompareTo(other.Axes.Count);
		for (var axis = one.Axes.Count - 1; axis >= 0 && order == 0; axis--) order = one.Axes[axis].First.CompareTo(other.Axes[axis].First);
		return order;
	}

	private void AddRun(IdRange range)
	{
		if (_run is { } run && run.Last + 1 == range.First)
		{
			_run = run with { Last = range.Last };
			return;
		}

		CloseRun();
		_run = range;
	}

	private void CloseRun()
	{
		if (_run is not { } run) return;
		_run = null;
		Keep(new IdBox(run));
		_first ??= new IdBox(new IdRange(run.First, run.First));
		_last = new IdBox(new IdRange(run.Last, run.Last));
	}

	private static bool SameBand(IdBlockKey one, IdBlockKey other)
		=> one.Axes == other.Axes && Enumerable.Range(1, one.Axes - 1).All(axis => one.Start(axis) == other.Start(axis));

	private void CloseBand()
	{
		if (_band.Count == 0) return;
		CloseRun();

		var key = _band[0].Key;
		var further = Enumerable.Range(2, key.Axes - 2).Select(axis => new IdRange(key.Start(axis), key.Start(axis))).ToArray();
		if (_band[0].Key.Axes - 2 != _further.Length || !further.SequenceEqual(_further)) CloseLevel();
		_further = further;

		for (var row = 0; row < IdBlockKey.Side; row++)
		{
			var runs = RowRuns(row);
			var y = key.Start(1) + row;
			if (_tall.Count > 0)
			{
				var goesOn = y == _row + 1 ? runs.ToHashSet() : [];
				CloseTall(run => !goesOn.Contains(run));
			}

			if (runs.Count == 0) continue;

			foreach (var run in runs) _tall.TryAdd(run, y);
			_row = y;
			_first ??= new IdBox([new IdRange(runs[0].First, runs[0].First), new IdRange(y, y), .. further]);
			_last = new IdBox([new IdRange(runs[^1].Last, runs[^1].Last), new IdRange(y, y), .. further]);
		}

		_band.Clear();
	}

	/// <summary>The runs of x in one row of the band, joined across its squares.</summary>
	private List<IdRange> RowRuns(int row)
	{
		var runs = new List<IdRange>();
		foreach (var (key, block) in _band)
		{
			var end = (row + 1) * IdBlockKey.Side;
			for (var from = row * IdBlockKey.Side; from < end && block.NextRun(from, out var first, out var last) && first < end; from = last + 1)
			{
				last = Math.Min(last, end - 1);
				var start = key.Start(0) - row * IdBlockKey.Side;
				var run = new IdRange(start + first, start + last);
				if (runs.Count > 0 && runs[^1].Last + 1 == run.First) runs[^1] = runs[^1] with { Last = run.Last };
				else runs.Add(run);
			}
		}

		return runs;
	}

	private void CloseLevel() => CloseTall(_ => true);

	/// <summary>Writes out the boxes that <paramref name="ended"/> says do not go on into this row, lowest and leftmost first.</summary>
	private void CloseTall(Func<IdRange, bool> ended)
	{
		foreach (var (run, bottom) in _tall.Where(open => ended(open.Key)).OrderBy(open => open.Value).ThenBy(open => open.Key.First).ToList())
		{
			_tall.Remove(run);
			Keep(new IdBox([run, new IdRange(bottom, _row), .. _further]));
		}
	}

	/// <summary>A tall box closes after shorter ones that start above it, so a full collection gives up its last box for an earlier one.</summary>
	private void Keep(IdBox box)
	{
		_boxes.Add(box);
		if (_boxes.Count <= most) return;
		_boxes.Remove(_boxes.Max);
		_truncated = true;
	}
}
