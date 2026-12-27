namespace SharpMUSH.Library.Maps;

/// <summary>Where the buildings of a town go. Each free plot is rated for a building by how far it is from the square, what is near it, and the streets it is on.</summary>
public sealed partial class RoomMaker
{
	[Flags]
	private enum SiteWish
	{
		None = 0,

		/// <summary>Beside a main street.</summary>
		Main = 1,

		/// <summary>At the end of a street, so that it is seen from all along it.</summary>
		View = 2,

		/// <summary>Near where a main street comes into the town.</summary>
		Entry = 4,

		/// <summary>Beside water, when there is any.</summary>
		Water = 8,
	}

	/// <summary>Where a kind of building prefers to be.</summary>
	/// <param name="Distance">How far from the square: 0 beside it, 1 at the edge of the town.</param>
	/// <param name="Near">The buildings it wants to be near.</param>
	/// <param name="Far">The buildings it wants to be far from.</param>
	private sealed record Site(double Distance, SiteWish Wishes, string[] Near, string[] Far);

	private static readonly Dictionary<string, Site> Sites = new()
	{
		["hall"] = At(0, SiteWish.Main),
		["temple"] = At(0.15, SiteWish.View, far: "nightclub factory"),
		["inn"] = At(0.3, SiteWish.Main | SiteWish.Entry, "stable station harbour"),
		["shop"] = At(0.2, SiteWish.Main, "shop inn restaurant"),
		["library"] = At(0.35, SiteWish.None, "school temple hall", "smithy factory"),
		["smithy"] = At(0.6, SiteWish.None, "stable barracks", "temple library"),
		["stable"] = At(0.7, SiteWish.Entry, "inn smithy"),
		["tower"] = At(0.8, SiteWish.View),
		["barracks"] = At(0.8, SiteWish.Entry, "castle barracks prison"),
		["castle"] = At(1, SiteWish.View, "barracks", "factory graveyard"),
		["harbour"] = At(1, SiteWish.Water, "warehouse inn"),
		["prison"] = At(0.8, SiteWish.None, "barracks police castle", "temple school"),
		["school"] = At(0.4, SiteWish.None, "library", "nightclub factory prison"),
		["theatre"] = At(0.25, SiteWish.View, "restaurant inn"),
		["arena"] = At(0.7, SiteWish.Main),
		["graveyard"] = At(0.9, SiteWish.None, "temple", "inn shop restaurant"),
		["healer"] = At(0.5, SiteWish.None, "temple"),
		["mill"] = At(0.9, SiteWish.Water, "stable"),
		["camp"] = At(0.3, SiteWish.None, "camp"),
		["outpost"] = At(1, SiteWish.Entry),
		["hospital"] = At(0.5, SiteWish.Main, "", "factory scrapyard airport"),
		["police"] = At(0.35, SiteWish.Main, "hall prison"),
		["fire-station"] = At(0.5, SiteWish.Main, "factory", "police"),
		["office"] = At(0.1, SiteWish.Main, "office hall"),
		["restaurant"] = At(0.2, SiteWish.Main, "theatre office nightclub"),
		["nightclub"] = At(0.4, SiteWish.None, "nightclub restaurant", "temple school hospital"),
		["museum"] = At(0.3, SiteWish.View, "library theatre"),
		["factory"] = At(0.9, SiteWish.Water, "factory warehouse station", "hall temple school hospital"),
		["warehouse"] = At(0.8, SiteWish.Water, "harbour factory station spaceport warehouse"),
		["garage"] = At(0.7, SiteWish.Entry, "", "temple library"),
		["station"] = At(0.6, SiteWish.Entry | SiteWish.View, "office inn"),
		["airport"] = At(1, SiteWish.Entry, "warehouse", "hospital school"),
		["spaceport"] = At(1, SiteWish.Entry | SiteWish.View, "warehouse", "hospital school"),
		["laboratory"] = At(0.7, SiteWish.None, "school hospital greenhouse"),
		["greenhouse"] = At(0.8, SiteWish.None, "laboratory greenhouse", "factory"),
		["bunker"] = At(0.9, SiteWish.None, "barracks"),
		["scrapyard"] = At(1, SiteWish.Entry, "garage", "inn hospital"),
		["antenna"] = At(0.9, SiteWish.None, "laboratory office"),
	};

	/// <summary>The special buildings that have places in a town they prefer. Homes and shops have settings of their own.</summary>
	public static IReadOnlyList<string> TownBuildings { get; } = [.. Sites.Keys.Where(building => building != "shop")];

	/// <summary>For a building the list above does not have.</summary>
	private static readonly Site Anywhere = At(0.5, SiteWish.None);

	/// <summary>What nobody wants to live beside.</summary>
	private static readonly HashSet<string> Unwanted = ["factory", "scrapyard", "airport", "spaceport", "graveyard", "prison", "nightclub"];

	/// <summary>How many cells away another building still matters.</summary>
	private const int Neighbourhood = 5;

	private static Site At(double distance, SiteWish wishes, string near = "", string far = "") =>
		new(distance, wishes, near.Split(' ', StringSplitOptions.RemoveEmptyEntries), far.Split(' ', StringSplitOptions.RemoveEmptyEntries));

	/// <summary>A free cell beside a street.</summary>
	/// <param name="Distance">How far it is along the streets from the square: 0 beside it, 1 the furthest.</param>
	/// <param name="Suits">The wishes it fulfils.</param>
	/// <param name="South">Whether a street is south of it, where the front of a building's picture is.</param>
	private sealed record PlotOfLand((int X, int Y) At, double Distance, SiteWish Suits, bool South);

	/// <summary>The buildings of the town and the cell of each: the special ones first, then shops, then homes.</summary>
	/// <param name="main">The cells of the main streets.</param>
	private List<((int X, int Y) At, string Building)> Buildings((int X, int Y) square, IReadOnlySet<(int X, int Y)> main, int most)
	{
		var plots = Plots(square, main);
		var built = new List<((int X, int Y) At, string Building)>();
		var special = _recipe.Buildings.Where(building => building.Length > 0).Take(RoomRecipe.MostSpecial);
		foreach (var building in special.Concat(Enumerable.Repeat("shop", Math.Clamp(_recipe.Shops, 0, RoomRecipe.MostShops))))
		{
			if (built.Count >= most || plots.Count == 0) return built;
			var site = Sites.GetValueOrDefault(StandardTypes.Of(building)?.Name ?? building, Anywhere);
			Build(plots.MaxBy(plot => (Worth(plot, site), -plot.At.Y, -plot.At.X))!, building);
		}

		var homes = Math.Min(most - built.Count, (int)Math.Round(plots.Count * Math.Clamp(_recipe.Homes, 0, 100) / 100d));
		var pull = plots.ToDictionary(plot => plot.At, plot => Chance(plot.At.X, plot.At.Y, House) * 0.6 - plot.Distance * 0.5
			- built.Where(other => Unwanted.Contains(other.Building)).Sum(other => Closeness(plot.At, other.At)) * 0.4);
		for (var home = 0; home < homes; home++)
		{
			var plot = plots.MaxBy(plot => (pull[plot.At], -plot.At.Y, -plot.At.X))!;
			Build(plot, _recipe.Dwelling);
			// Homes stand together: each one makes the cells around it better for the next.
			for (var x = -1; x <= 1; x++)
				for (var y = -1; y <= 1; y++)
					if (pull.TryGetValue((plot.At.X + x, plot.At.Y + y), out var before)) pull[(plot.At.X + x, plot.At.Y + y)] = before + 0.12;
		}

		return built;

		void Build(PlotOfLand plot, string building)
		{
			plots.Remove(plot);
			built.Add((plot.At, building));
		}

		double Worth(PlotOfLand plot, Site site)
		{
			var suits = plot.Suits & site.Wishes;
			return Chance(plot.At.X, plot.At.Y, Plot) * 0.2 - Math.Abs(plot.Distance - site.Distance) + (plot.South ? 0.1 : 0)
				+ (suits.HasFlag(SiteWish.Main) ? 0.15 : 0) + (suits.HasFlag(SiteWish.View) ? 0.3 : 0) + (suits.HasFlag(SiteWish.Entry) ? 0.2 : 0) + (suits.HasFlag(SiteWish.Water) ? 10 : 0)
				+ Nearest(plot, site.Near) * 0.25 - Nearest(plot, site.Far) * 0.5;
		}

		double Nearest(PlotOfLand plot, string[] buildings) =>
			built.Where(other => buildings.Contains(StandardTypes.Of(other.Building)?.Name)).Select(other => Closeness(plot.At, other.At)).DefaultIfEmpty(0).Max();
	}

	/// <summary>How near two cells are: 1 for the same cell, 0 from <see cref="Neighbourhood"/> cells apart.</summary>
	private static double Closeness((int X, int Y) one, (int X, int Y) other) =>
		Math.Max(0, 1 - (Math.Abs(one.X - other.X) + Math.Abs(one.Y - other.Y)) / (double)Neighbourhood);

	/// <summary>The street cell a building opens on. The front is on the south side of its picture, so it is the one south of it when there is one.</summary>
	private (int X, int Y) Front((int X, int Y) building) => Beside(building).First(at => _streets.Contains(at) && !_ends.Contains(at));

	private List<PlotOfLand> Plots((int X, int Y) square, IReadOnlySet<(int X, int Y)> main)
	{
		var steps = Reach(square, _streets);
		var furthest = Math.Max(1, steps.Values.Max());
		// A main street comes into the town where it joins a street outside, or else where it reaches the edge of the area.
		var entries = _streets.Where(at => Beside(at).Any(to => _there.GetValueOrDefault((to.X, to.Y, _level)) is { Joinable: true, Street: true })).ToList();
		if (entries.Count == 0) entries = [.. main.Where(at => Beside(at).Any(to => !Inside(to)))];
		return
		[
			.. from at in _streets.SelectMany(Beside).Distinct()
				 where Free(at, _level) && !_streets.Contains(at) && (Within(at) || ByWater(at))
				 let streets = Beside(at).Where(street => _streets.Contains(street) && !_ends.Contains(street)).ToList()
				 where streets.Count > 0
				 let suits = (streets.Any(main.Contains) ? SiteWish.Main : 0) | (streets.Any(street => EndsAt(street, at)) ? SiteWish.View : 0)
					 | (entries.Any(entry => Math.Abs(entry.X - at.X) + Math.Abs(entry.Y - at.Y) <= 2) ? SiteWish.Entry : 0) | (ByWater(at) ? SiteWish.Water : 0)
				 select new PlotOfLand(at, streets.Min(street => steps[street]) / (double)furthest, suits, streets.Contains((at.X, at.Y - 1))),
		];

		// Whether a street of at least three cells runs straight to the plot.
		bool EndsAt((int X, int Y) street, (int X, int Y) at) => Enumerable.Range(1, 2).All(step => _streets.Contains((street.X + (street.X - at.X) * step, street.Y + (street.Y - at.Y) * step)));
	}

	/// <summary>
	/// Takes away the streets that lead to no building: the ends of lanes, in a grid also the blocks between two corners, and of a main street all but
	/// the first cell past its last building. The square and streets beside a room that can be joined stay.
	/// </summary>
	private void Prune((int X, int Y) square, IReadOnlySet<(int X, int Y)> main, IEnumerable<(int X, int Y)> built)
	{
		var used = built.Select(Front).Concat(_streets.Where(at => Beside(at).Any(to => _there.GetValueOrDefault((to.X, to.Y, _level)).Joinable))).Append(square).ToHashSet();
		if (_recipe.Shape == TownShapes.Grid)
			foreach (var block in Parts(_streets.Where(at => !used.Contains(at) && !main.Contains(at) && On(at).Count() == 2).ToHashSet()))
			{
				_streets.ExceptWith(block);
				if (Parts(_streets).Count > 1) _streets.UnionWith(block);
			}

		while (_streets.Where(at => !used.Contains(at) && On(at).ToList() is var on && on.Count < 2 && !(main.Contains(at) && on.Any(used.Contains))).ToList() is { Count: > 0 } ends)
			_streets.ExceptWith(ends);

		IEnumerable<(int X, int Y)> On((int X, int Y) at) => Beside(at).Where(_streets.Contains);
	}
}
