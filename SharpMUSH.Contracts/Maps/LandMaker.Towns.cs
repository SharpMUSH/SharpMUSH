namespace SharpMUSH.Library.Maps;

public sealed partial class LandMaker
{
	private static bool Settled(LandRole? role) => role is LandRole.Village or LandRole.Town;

	/// <summary>Places the villages on open ground, near water and far from each other. The best place is taken first.</summary>
	private void Towns()
	{
		if (_recipe.Towns == 0) return;
		var fresh = _ground.Steps(_ground.Area.Where(at => Is(at, LandRole.River)));
		var salt = _ground.Steps(_ground.Area.Where(at => Is(at, LandRole.Water)));
		var open = _ground.Area.Where(at => _role[at] is LandRole.Grass or LandRole.Woods).ToArray();
		if (open.Length == 0) return;
		var worth = new double[_ground.Count];
		foreach (var at in open)
		{
			// A place scores higher with more open land around it and with fresh water one or two steps away.
			var room = _ground.Around(at).Count(beside => _role[beside] is LandRole.Grass or LandRole.Woods or LandRole.Sand) / (double)_ground.Beside.Length;
			var river = fresh[at] switch { <= 2 => 0.9, <= 4 => 0.4, _ => 0 };
			var sea = salt[at] is >= 1 and <= 3 ? 0.35 : 0;
			var woods = Is(at, LandRole.Woods) ? 0.3 : 0;
			worth[at] = room + river + sea - woods + Chance(at, Site) * 0.7;
		}

		var apart = Math.Max(4, Math.Sqrt(open.Length / (double)_recipe.Towns) * 0.95);
		var taken = Enumerable.Range(0, _ground.Count).Where(at => _painted[at] && Settled(_role[at])).ToList();
		foreach (var at in open.OrderByDescending(at => worth[at]).ThenBy(at => at))
		{
			if (_towns.Count == _recipe.Towns) break;
			if (taken.Any(other => _ground.Apart(other, at) < apart)) continue;
			taken.Add(at);
			_towns.Add(at);
		}

		for (var i = 0; i < _towns.Count; i++) Settle(_towns[i], i == 0 && _towns.Count > 1);
	}

	/// <summary>
	/// Makes a village of a few neighbouring places, never on water. The first of several villages is the largest, and is a town if the map has a
	/// type for towns.
	/// </summary>
	private void Settle(int middle, bool largest)
	{
		var role = largest && _types[LandRole.Town] is not null ? LandRole.Town : LandRole.Village;
		var wanted = largest ? 6 : 2 + (int)(Chance(middle, House) * 3);
		var places = new List<int> { middle };
		while (places.Count < wanted)
		{
			// The place nearest the middle is added next, which keeps the village round. A little randomness makes the villages differ.
			var next = places.SelectMany(at => _ground.Around(at)).Where(at => _ground.Inside[at] && !places.Contains(at) && _role[at] is LandRole.Grass or LandRole.Woods or LandRole.Sand)
				.Distinct().OrderBy(at => _ground.Apart(at, middle) + Chance(at, House)).ThenBy(at => at).Cast<int?>().FirstOrDefault();
			if (next is not { } found) break;
			places.Add(found);
		}

		foreach (var at in places) _role[at] = role;
	}

	/// <summary>Adds fields beside the villages if the map has a type for them.</summary>
	private void Farms()
	{
		if (_types[LandRole.Farm] is null) return;
		foreach (var at in _ground.Area.Where(at => Is(at, LandRole.Grass) && Chance(at, House + 40) < 0.6 && _ground.Around(at).Any(beside => _ground.Inside[beside] && Settled(_role[beside]))).ToArray())
			_role[at] = LandRole.Farm;
	}

	/// <summary>
	/// Builds roads that connect the villages with each other and with the roads and villages just outside the area. Roads prefer flat, open
	/// ground, cross rivers in a straight line and don't cross the sea.
	/// </summary>
	private void Roads()
	{
		if (_types[LandRole.Road] is null) return;
		var ends = new List<List<int>>();
		// Roads that enter the area are connected again even when new roads are turned off.
		var led = new HashSet<int>();
		foreach (var at in _ground.Area)
			foreach (var beside in _ground.Around(at))
				if (_painted[beside] && Is(beside, LandRole.Road) && (_was[at] is null or LandRole.Road || Settled(_was[at]))) led.Add(beside);
		ends.AddRange(Joined(led));
		if (_recipe.Roads)
		{
			ends.AddRange(_towns.Select(town => (List<int>)[.. Village(town)]));
			var near = Enumerable.Range(0, _ground.Count).Where(at => _painted[at] && Settled(_role[at]) && _ground.Beside.Any(step => Within(at + step)));
			ends.AddRange(Joined(near));
		}

		if (ends.Count < 2) return;
		var joined = new HashSet<int>(ends[0]);
		var laid = new HashSet<int>();
		var waiting = ends.Skip(1).ToList();
		while (waiting.Count > 0)
		{
			var next = waiting.MinBy(end => end.Min(at => joined.Min(other => _ground.Apart(at, other))))!;
			waiting.Remove(next);
			var way = _ground.Way(next, at => joined.Contains(at) || laid.Contains(at), Step);
			joined.UnionWith(next);
			foreach (var at in way.Where(at => _ground.Inside[at] && !Settled(_role[at])))
			{
				_role[at] = LandRole.Road;
				laid.Add(at);
			}
		}

		double Step(int before, int at, int to)
		{
			if (!_ground.Inside[to]) return 1;
			// A road may not turn on a river, so that bridges are straight.
			if (Is(at, LandRole.River) && before >= 0 && to - at != at - before) return double.PositiveInfinity;
			var ground = _role[to] switch
			{
				LandRole.Road => 0.3,
				LandRole.Village or LandRole.Town => 0.5,
				LandRole.Grass or LandRole.Farm => 1,
				LandRole.Sand => 1.3,
				LandRole.Woods => 1.8,
				LandRole.Hills => 2.6,
				LandRole.Marsh => 4,
				LandRole.River => 5,
				LandRole.Mountain => 8,
				_ => double.PositiveInfinity,
			};
			// Makes it expensive to run directly beside another road.
			var beside = ground > 0.5 && !Is(at, LandRole.Road) && _ground.Around(to).Any(other => other != at && Is(other, LandRole.Road)) ? 0.8 : 0;
			return ground + beside + Soft(to, 4, Way + 10) * 1.6 + Chance(to, Way) * 0.3;
		}
	}

	private IEnumerable<int> Village(int middle)
	{
		var role = _role[middle];
		var places = new List<int> { middle };
		for (var i = 0; i < places.Count; i++)
			places.AddRange(_ground.Around(places[i]).Where(at => _ground.Inside[at] && _role[at] == role && !places.Contains(at)).ToArray());
		return places;
	}
}
