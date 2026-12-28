using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

[Experimental(PluginContractDiagnostics.Maps)]
public sealed partial class LandMaker
{
	/// <summary>
	/// Makes a cave. It starts from random rock and floor, and turns each place several times into what most of its neighbours are, which leaves
	/// rounded chambers. Tunnels then connect all chambers, and the passages that enter the area from outside.
	/// </summary>
	private void Hollows()
	{
		var solid = new double[_ground.Count];
		foreach (var at in _ground.Area) solid[at] = Soft(at, Math.Max(2.5, _period * 0.55), Hollow) + (Chance(at, Hollow + 4) - 0.5) * 0.22;
		Rank(solid, _ground.Area);
		var (said, left) = From(at => _role[at] == LandRole.Rock ? 1 : _role[at] is null ? null : 0);
		var rock = _recipe.High / (double)LandRecipe.Full;
		foreach (var at in _ground.Area)
		{
			var here = solid[at] * (1 - left[at]) + said[at] * left[at];
			_role[at] = here >= 1 - rock || Edge(at) ? LandRole.Rock : LandRole.Floor;
		}

		for (var pass = 0; pass < 2; pass++)
		{
			var next = _ground.Area.Select(at => (At: at, Rock: _ground.Around(at).Count(beside => Is(beside, LandRole.Rock)))).ToArray();
			foreach (var (at, count) in next.Where(place => !Edge(place.At)))
				if (count > _ground.Beside.Length / 2) _role[at] = LandRole.Rock;
				else if (count < _ground.Beside.Length / 2) _role[at] = LandRole.Floor;
		}

		foreach (var group in _ground.Groups(at => Is(at, LandRole.Floor)).Where(group => group.Count < 4 && !group.Any(Way)))
			foreach (var at in group) _role[at] = LandRole.Rock;
		Pools();
		Tunnels();
		Growth();

		bool Edge(int at) => _ground.Around(at).Any(beside => !_ground.Inside[beside] && !_painted[beside]);
		bool Way(int at) => _ground.Around(at).Any(beside => _painted[beside] && _role[beside] != LandRole.Rock);
	}

	private void Pools()
	{
		if (_types[LandRole.Pool] is null || _recipe.Water == 0) return;
		var floor = _ground.Area.Where(at => Is(at, LandRole.Floor)).ToArray();
		var low = new double[_ground.Count];
		foreach (var at in floor) low[at] = Soft(at, Math.Max(2.5, _period * 0.4), Hollow + 7) - Math.Min(1, _ground.Around(at).Count(beside => Is(beside, LandRole.Rock)) * 0.04);
		Rank(low, floor);
		foreach (var at in floor.Where(at => low[at] >= 1 - _recipe.Water / (double)LandRecipe.Full)) _role[at] = LandRole.Pool;
		foreach (var group in _ground.Groups(at => Is(at, LandRole.Pool)).Where(group => group.Count < 3))
			foreach (var at in group) _role[at] = LandRole.Floor;
	}

	/// <summary>
	/// Digs a tunnel from each chamber to the nearest one already connected, so that every part of the floor can be reached on foot. A tunnel may
	/// cross water where that is shorter.
	/// </summary>
	private void Tunnels()
	{
		var chambers = _ground.Groups(at => Is(at, LandRole.Floor)).OrderByDescending(chamber => chamber.Count).ThenBy(chamber => chamber[0]).ToList();
		var doors = Enumerable.Range(0, _ground.Count).Where(at => _painted[at] && _role[at] is not (null or LandRole.Rock or LandRole.Pool or LandRole.Water)
			&& _ground.Beside.Any(step => Within(at + step) && _was[at + step] is not (null or LandRole.Rock)));
		chambers.AddRange(Joined(doors));
		if (chambers.Count == 0) return;
		var joined = new HashSet<int>(chambers[0]);
		foreach (var chamber in chambers.Skip(1))
		{
			if (chamber.Any(joined.Contains) || chamber.Any(at => _ground.Beside.Any(step => at + step >= 0 && joined.Contains(at + step)))) { joined.UnionWith(chamber); continue; }
			var way = _ground.Way(chamber, joined.Contains, (_, _, to) => (Is(to, LandRole.Rock) ? 1.5 : Is(to, LandRole.Pool) ? 2 : 0.3) + Chance(to, Course));
			foreach (var at in way.Where(at => _ground.Inside[at])) _role[at] = LandRole.Floor;
			joined.UnionWith(way);
			joined.UnionWith(chamber);
		}
	}

	/// <summary>Places mushrooms, crystals and rubble on the floor in patches, mostly along the walls.</summary>
	private void Growth()
	{
		// Tunnels stay empty, so that they can be recognised as passages.
		var floor = _ground.Area.Where(at => Is(at, LandRole.Floor) && _ground.Around(at).Count(beside => Is(beside, LandRole.Rock)) < _ground.Beside.Length - 1 - _ground.Beside.Length / 4).ToArray();
		var rich = new double[_ground.Count];
		foreach (var at in floor) rich[at] = Soft(at, 3.5, Grown) + _ground.Around(at).Count(beside => Is(beside, LandRole.Rock)) * 0.05 + Chance(at, Grown + 4) * 0.15;
		Rank(rich, floor);
		LandRole[] kinds = [.. ((LandRole[])[LandRole.Growth, LandRole.Rubble, LandRole.Crystal]).Where(role => _types[role] is not null)];
		if (kinds.Length == 0) return;
		foreach (var at in floor.Where(at => rich[at] >= 1 - _recipe.Woods / (double)LandRecipe.Full * 0.5))
			_role[at] = kinds[Math.Min(kinds.Length - 1, (int)(Soft(at, 6, Kind) * 1.6 * kinds.Length - 0.3 * kinds.Length) is var kind && kind < 0 ? 0 : kind)];
	}
}
