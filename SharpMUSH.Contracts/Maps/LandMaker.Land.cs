namespace SharpMUSH.Library.Maps;

public sealed partial class LandMaker
{
	/// <summary>The height of each place, as a rank among the places of the area, from 0 up to 1.</summary>
	private double[] _height = [];

	private double Sea => _recipe.Water / (double)LandRecipe.Full;

	/// <summary>The height at which mountains start, so that they cover the wanted share of the area. Never lower than the sea.</summary>
	private double Peaks => Math.Max(Sea, 1 - _recipe.High / (double)LandRecipe.Full);

	private void Land()
	{
		Heights();
		foreach (var at in _ground.Area) _role[at] = _height[at] < Sea ? LandRole.Water : _height[at] >= Peaks ? LandRole.Mountain : LandRole.Grass;
		Tidy(LandRole.Water, 4);
		Tidy(LandRole.Mountain, 2);
		if (_recipe.Shape != LandShapes.Islands) Sink(3);
		var down = Flow();
		Rivers(down);
		Rejoin();
		Cover();
		Towns();
		Roads();
		Farms();
	}

	/// <summary>
	/// Sets the height of each place from smooth noise with ridges, lower where the sea will be. Near painted land outside the area, the height
	/// moves towards that land's height. The heights are then turned into ranks.
	/// </summary>
	private void Heights()
	{
		_height = new double[_ground.Count];
		foreach (var at in _ground.Area)
		{
			// The coordinates are shifted by more noise. This gives winding coasts and hides the grid of the noise.
			var (x, y) = _ground.Middle(at);
			var (bendX, bendY) = (LandChance.Soft(_recipe.Seed, x / _period * 1.7, y / _period * 1.7, Bend) - 0.5, LandChance.Soft(_recipe.Seed, x / _period * 1.7, y / _period * 1.7, Bend + 4) - 0.5);
			var (across, up) = (x / _period + bendX * 0.9, y / _period + bendY * 0.9);
			var ridge = 1 - Math.Abs(2 * LandChance.Soft(_recipe.Seed, across * 0.8, up * 0.8, Ridge) - 1);
			_height[at] = LandChance.Soft(_recipe.Seed, across, up, Height) + 0.35 * ridge * ridge;
		}

		Press();
		Rank(_height, _ground.Area);
		var (said, left) = From(HeightOf);
		foreach (var at in _ground.Area) _height[at] = _height[at] * (1 - left[at]) + (said[at] + (Soft(at, 3, Height + 6) - 0.5) * 0.12) * left[at];
	}

	/// <summary>Lowers the ground towards the edges that will be sea, which are the edges with no painted land outside.</summary>
	private void Press()
	{
		if (_recipe.Shape == LandShapes.Coast)
		{
			// The seed picks one of eight directions for the sea.
			var side = (int)(LandChance.Of(_recipe.Seed, 0, 0, Side) * 8);
			var (east, north) = (((double, double)[])[(1, 0), (0.7, 0.7), (0, 1), (-0.7, 0.7), (-1, 0), (-0.7, -0.7), (0, -1), (0.7, -0.7)])[side];
			var along = _ground.Area.ToDictionary(at => at, at => _ground.Middle(at) is var (x, y) ? x * east + y * north : 0);
			var (least, most) = (along.Values.Min(), along.Values.Max());
			foreach (var at in _ground.Area) _height[at] += 1.3 * (1 - (along[at] - least) / Math.Max(1, most - least));
			return;
		}

		if (_recipe.Shape is not (LandShapes.Island or LandShapes.Islands)) return;
		if (_recipe.Shape == LandShapes.Islands) Part();
		var dome = Dome();
		foreach (var at in _ground.Area)
		{
			var fall = 1 - LandChance.Ease(Math.Min(1, dome[at] * (_recipe.Shape == LandShapes.Island ? 1.25 : 3)));
			// Places at the very edge are always sea.
			_height[at] -= fall * 0.75 + (dome[at] == 0 ? 2 : 0);
		}
	}

	/// <summary>Scatters points and lowers the ground halfway between neighbouring points, so that sea separates the islands.</summary>
	private void Part()
	{
		var across = Math.Max(5, _period * 1.5);
		foreach (var at in _ground.Area)
		{
			var (x, y) = _ground.Middle(at);
			var (left, bottom) = ((int)Math.Floor(x / across), (int)Math.Floor(y / across));
			var bend = (LandChance.Soft(_recipe.Seed, x / 5, y / 5, Bend + 8) - 0.5) * across * 0.5;
			var (nearest, second) = (double.MaxValue, double.MaxValue);
			for (var j = bottom - 1; j <= bottom + 1; j++)
				for (var i = left - 1; i <= left + 1; i++)
				{
					var (pointX, pointY) = ((i + 0.15 + LandChance.Of(_recipe.Seed, i, j, Isle) * 0.7) * across, (j + 0.15 + LandChance.Of(_recipe.Seed, i, j, Isle + 1) * 0.7) * across);
					var apart = Math.Sqrt((pointX - x - bend) * (pointX - x - bend) + (pointY - y + bend) * (pointY - y + bend));
					(nearest, second) = apart < nearest ? (apart, nearest) : (nearest, Math.Min(second, apart));
				}

			_height[at] += LandChance.Ease(Math.Min(1, (second - nearest) / (across * 0.55))) * 1.1;
		}
	}

	/// <summary>
	/// A measure of how far each place is from the edges that will be sea: 0 at the edge and up to 1 in the middle. Averaging each place with its
	/// neighbours many times keeps it smooth for an area of any shape.
	/// </summary>
	private double[] Dome()
	{
		var dome = new double[_ground.Count];
		var open = _ground.Area.Where(at => _ground.Around(at).Any(beside => !_ground.Inside[beside] && !_painted[beside])).ToHashSet();
		if (open.Count == 0)
		{
			foreach (var at in _ground.Area) dome[at] = 1;
			return dome;
		}

		var free = _ground.Area.Where(at => !open.Contains(at)).ToArray();
		var beside = _ground.Beside;
		// One pass moves the values only a few places, so a wider area needs more passes.
		var passes = Math.Min(160, 20 + (int)(Math.Sqrt(_ground.Area.Length) * 1.5));
		for (var pass = 0; pass < passes; pass++)
			foreach (var at in free)
			{
				var (sum, count) = (0d, 0);
				foreach (var step in beside)
					if (_ground.Inside[at + step]) (sum, count) = (sum + dome[at + step], count + 1);
				dome[at] += ((sum + 1) / count - dome[at]) * 1.8;
			}

		var most = free.Length == 0 ? 0 : free.Max(at => dome[at]);
		foreach (var at in free) dome[at] = most <= 0 ? 0 : Math.Max(0.0001, dome[at] / most);
		return dome;
	}

	/// <summary>The height given to a painted place outside the area, on the same scale of 0 to 1.</summary>
	private double? HeightOf(int at) => _role[at] switch
	{
		LandRole.Water when !Narrow(at) => Sea * 0.45,
		LandRole.Water or LandRole.River => Sea + (Peaks - Sea) * 0.2,
		LandRole.Sand => Sea + (Peaks - Sea) * 0.12,
		LandRole.Hills => Sea + (Peaks - Sea) * 0.9,
		LandRole.Mountain => (1 + Peaks) / 2,
		_ => Sea + (Peaks - Sea) * 0.5,
	};

	/// <summary>Whether painted water looks like a river: a line one place wide.</summary>
	private bool Narrow(int at) =>
		_ground.Beside.Select(step => at + step).Count(beside => beside >= 0 && beside < _ground.Count && !_ground.Inside[beside] && _role[beside] is LandRole.Water) <= 2;

	/// <summary>
	/// Turns groups of <paramref name="role"/> with fewer than <paramref name="least"/> places into grass, unless they continue outside the area.
	/// </summary>
	private void Tidy(LandRole role, int least)
	{
		foreach (var group in _ground.Groups(at => Is(at, role)))
		{
			if (group.Count >= least || group.Any(at => _ground.Around(at).Any(beside => _painted[beside] && Is(beside, role)))) continue;
			foreach (var at in group)
			{
				_role[at] = LandRole.Grass;
				_height[at] = role == LandRole.Water ? Sea + 0.001 : Peaks - 0.001;
			}
		}
	}

	/// <summary>Turns islands with fewer than <paramref name="least"/> places into water.</summary>
	private void Sink(int least)
	{
		foreach (var group in _ground.Groups(at => !Is(at, LandRole.Water)))
		{
			if (group.Count >= least || group.Any(at => _ground.Around(at).Any(beside => _painted[beside]))) continue;
			foreach (var at in group) (_role[at], _height[at]) = (LandRole.Water, Sea * 0.9);
		}
	}

	/// <summary>
	/// For each place of land, the neighbour its water flows to. Following these neighbours always leads to water or to the edge of the area. -1
	/// for a place where the flow ends.
	/// </summary>
	private int[] Flow()
	{
		var down = new int[_ground.Count];
		Array.Fill(down, -1);
		var seen = new bool[_ground.Count];
		var next = new PriorityQueue<int, (double, int)>();

		void Start(int at)
		{
			if (seen[at]) return;
			seen[at] = true;
			next.Enqueue(at, (_height[at], at));
		}

		foreach (var at in _ground.Area.Where(at => Is(at, LandRole.Water))) Start(at);
		// Water also flows out of the area into painted water, or over an edge with no painted land outside.
		foreach (var at in _ground.Area.Where(at => _ground.Around(at).Any(beside => !_ground.Inside[beside] && (!_painted[beside] || Wet(beside))))) Start(at);
		if (next.Count == 0) Start(Pond());
		while (next.TryDequeue(out var at, out var level))
		{
			foreach (var beside in _ground.Around(at))
			{
				if (!_ground.Inside[beside] || seen[beside]) continue;
				seen[beside] = true;
				down[beside] = at;
				next.Enqueue(beside, (Math.Max(level.Item1, _height[beside] + (Soft(beside, 3, Course + 5) - 0.5) * 0.3) + Chance(beside, Course) * 0.02, beside));
			}
		}

		return down;
	}

	/// <summary>When there is no water in the area or at its edge, makes a small lake at the lowest place for the rivers to flow into.</summary>
	private int Pond()
	{
		var lowest = _ground.Area.MinBy(at => _height[at]);
		if (_recipe.Rivers == 0 && _recipe.Water == 0) return lowest;
		foreach (var at in _ground.Area.Where(at => _ground.Apart(at, lowest) <= 1.5)) _role[at] = LandRole.Water;
		return lowest;
	}

	/// <summary>Adds up how much water flows through each place, and makes rivers of the places with the most.</summary>
	private void Rivers(int[] down)
	{
		if (_recipe.Rivers == 0) return;
		var land = _ground.Area.Where(at => !Is(at, LandRole.Water)).ToArray();
		if (land.Length == 0) return;
		var through = new double[_ground.Count];
		foreach (var at in land) through[at] = 0.4 + Soft(at, _period, Damp) + _height[at] * 0.6;
		var from = new int[_ground.Count];
		foreach (var at in land) if (down[at] >= 0) from[down[at]]++;
		var ready = new Queue<int>(land.Where(at => from[at] == 0));
		while (ready.TryDequeue(out var at))
		{
			if (down[at] is not (>= 0 and var to)) continue;
			through[to] += through[at];
			if (--from[to] == 0 && !Is(to, LandRole.Water)) ready.Enqueue(to);
		}

		var share = _recipe.Rivers / (double)LandRecipe.Full * 0.11;
		var enough = land.Select(at => through[at]).OrderDescending().ElementAt(Math.Min(land.Length - 1, (int)(land.Length * share)));
		var river = land.Where(at => through[at] > enough).ToHashSet();
		foreach (var at in river) _role[at] = LandRole.River;
		// Rivers of fewer than four places are removed.
		foreach (var group in _ground.Groups(at => river.Contains(at)).Where(group => group.Count < 4))
			foreach (var at in group) _role[at] = Before(at);
	}

	private LandRole Before(int at) => _height[at] >= Peaks ? LandRole.Mountain : LandRole.Grass;

	/// <summary>
	/// Connects the rivers that enter the area from outside to other water. A river counts if the area had water where the river enters, or was
	/// empty there.
	/// </summary>
	private void Rejoin()
	{
		var crossing = new HashSet<int>();
		foreach (var at in _ground.Area)
		{
			foreach (var beside in _ground.Around(at))
			{
				if (_ground.Inside[beside] || !_painted[beside] || !Alike(_role[beside])) continue;
				if (Narrow(beside) && (_was[at] is null || Alike(_was[at]))) crossing.Add(beside);
			}
		}

		foreach (var group in Joined(crossing))
		{
			// The new rivers may already connect it. A new river that touches it but does not lead to other water is continued from its end.
			var others = crossing.Except(group).ToHashSet();
			var river = new List<int>(group);
			var seen = river.ToHashSet();
			for (var i = 0; i < river.Count; i++)
				foreach (var step in _ground.Beside)
					if (Within(river[i] + step) && Alike(_role[river[i] + step]) && seen.Add(river[i] + step)) river.Add(river[i] + step);
			if (river.Any(at => _ground.Inside[at] && (Is(at, LandRole.Water) || _ground.Around(at).Any(others.Contains)))) continue;
			var way = _ground.Way(river, at => !seen.Contains(at) && (_ground.Inside[at] ? Alike(_role[at]) : others.Contains(at)), (_, _, to) => 1 + Math.Max(0, At(to) - Sea) * 7 + Chance(to, Course));
			if (way.Count == 0) way = Dead(river);
			foreach (var at in way.Where(at => _ground.Inside[at] && !Alike(_role[at]))) _role[at] = LandRole.River;
		}

		bool Alike(LandRole? what) => what is LandRole.Water or LandRole.River;
		double At(int at) => _ground.Inside[at] ? _height[at] : Sea;
	}

	private bool Within(int at) => at >= 0 && at < _ground.Count && _ground.Inside[at];

	/// <summary>Ends a river that can't reach other water in a small lake inside the area.</summary>
	private List<int> Dead(List<int> from)
	{
		var way = _ground.Way(from, at => _ground.Inside[at] && from.All(start => _ground.Apart(start, at) >= 4), (_, _, to) => 1 + (_ground.Inside[to] ? _height[to] : 0));
		if (way.Count == 0) return way;
		var end = way[^1];
		foreach (var at in _ground.Area.Where(at => _ground.Apart(at, end) <= 1.5)) _role[at] = LandRole.Water;
		return way;
	}

	/// <summary>Sorts <paramref name="places"/> into groups of neighbours.</summary>
	private List<List<int>> Joined(IEnumerable<int> places)
	{
		var left = new SortedSet<int>(places);
		var groups = new List<List<int>>();
		while (left.Count > 0)
		{
			var group = new List<int> { left.Min };
			left.Remove(left.Min);
			for (var i = 0; i < group.Count; i++)
				foreach (var step in _ground.Beside)
					if (left.Remove(group[i] + step)) group.Add(group[i] + step);
			groups.Add(group);
		}

		return groups;
	}

	/// <summary>Adds beaches, hills, woods, sand and marsh to the land that is still grass.</summary>
	private void Cover()
	{
		var sea = _ground.Groups(at => Is(at, LandRole.Water)).Where(group => group.Count >= 12).SelectMany(group => group).ToHashSet();
		bool ByTheSea(int at) => _ground.Around(at).Any(beside => sea.Contains(beside) || _painted[beside] && Is(beside, LandRole.Water) && !Narrow(beside));
		var land = _ground.Area.Where(at => Is(at, LandRole.Grass)).ToArray();
		if (land.Length == 0) return;

		var foot = Peaks - _recipe.High / (double)LandRecipe.Full * 0.7;
		if (_types[LandRole.Hills] is not null)
			foreach (var at in land) if (_height[at] >= foot && _height[at] > Sea + 0.02 && Soft(at, 4, Shore + 6) > 0.32) _role[at] = LandRole.Hills;

		// Woods grow on the dampest places and sand lies on the driest. Places near water are damper. The values are ranked again, so that the shares match the
		// settings.
		var fromWater = _ground.Steps(_ground.Area.Where(Wet));
		var damp = new double[_ground.Count];
		foreach (var at in land) damp[at] = Soft(at, Math.Max(3, _period * 0.65), Damp + 5) + Math.Max(0, 5 - Math.Min(5, fromWater[at])) * 0.012;
		Rank(damp, land);
		var (woods, dry) = (1 - _recipe.Woods / (double)LandRecipe.Full, _recipe.Dry / (double)LandRecipe.Full);
		var (said, left) = From(at => _role[at] switch
		{
			LandRole.Woods => Math.Min(1.1, woods + 0.25),
			LandRole.Sand when !_ground.Beside.Any(step => at + step >= 0 && at + step < _ground.Count && Is(at + step, LandRole.Water)) => Math.Min(dry - 0.1, 0),
			LandRole.Grass or LandRole.Farm => (Math.Min(1, woods) + dry) / 2,
			_ => null,
		});
		foreach (var at in land.Where(at => Is(at, LandRole.Grass)))
		{
			var here = damp[at] * (1 - left[at]) + (said[at] + (Soft(at, 2.5, Damp + 9) - 0.5) * 0.3) * left[at];
			_role[at] = here < dry ? LandRole.Sand : here >= woods ? LandRole.Woods : LandRole.Grass;
		}

		foreach (var at in land)
		{
			if (Is(at, LandRole.Hills) || !ByTheSea(at)) continue;
			if (Soft(at, 5, Shore) > 0.34) _role[at] = LandRole.Sand;
		}

		if (_types[LandRole.Marsh] is not null)
			foreach (var at in land)
				if (_role[at] is LandRole.Grass or LandRole.Woods && fromWater[at] <= 2 && _height[at] < Sea + (Peaks - Sea) * 0.3 && Soft(at, 6, Shore + 3) > 0.62) _role[at] = LandRole.Marsh;

		// Single places of grass in a wood, and single places of marsh or hills, are removed. A single place of woods in a field stays.
		foreach (var (role, into) in ((LandRole, LandRole)[])[(LandRole.Grass, LandRole.Woods), (LandRole.Marsh, LandRole.Grass), (LandRole.Hills, LandRole.Grass)])
			foreach (var at in land)
				if (Is(at, role) && !_ground.Around(at).Any(beside => Is(beside, role)) && (into != LandRole.Woods || _ground.Around(at).Count(beside => Is(beside, into)) > 2)) _role[at] = into;
	}
}
