using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The World map's pictures: which cover a window of a map for a viewer, and each one drawn when it is first asked for. A
/// picture is made only from the places as that viewer may see them, so two viewers who see the same land share one, and
/// one who sees less is sent another.
/// </summary>
public sealed class MapPictureService(
	TileMapService tiles,
	MapPictureStore store,
	IAttributeService attributes,
	Lazy<IMUSHCodeParser> parser,
	IOptionsWrapper<SharpMUSHOptions> options,
	ILogger<MapPictureService> logger)
{
	/// <summary>The width and height of a picture's frame, in pixels.</summary>
	public const int Side = MapPicturesDto.PictureSide;

	/// <summary>Raised when the same places would be drawn differently, so pictures kept from before are not used.</summary>
	private const int DrawingVersion = 1;

	/// <summary>How many listed pictures are remembered for the browser to ask for; past it, the oldest are listed again.</summary>
	private const int MaxRecipes = 4096;

	private readonly ConcurrentDictionary<string, Func<byte[]>> _recipes = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _listed = new();

	private sealed record Recipe(TileSet Set, TileLattice Lattice, TileGrid Grid, int Seed, int X, int Y, bool Apart)
	{
		public TilePicture Draw() => TileDrawing.Draw(Set, Lattice, Grid, Seed, X * Side, Y * Side, Side, Side, Apart);
	}

	/// <summary>
	/// The pictures that hold any place of <paramref name="window"/> on map <paramref name="number"/>, leaving out those with
	/// nothing to draw. NotFound when it is no map of places <paramref name="viewer"/> may see, or no installed tile set
	/// draws it.
	/// </summary>
	/// <param name="detail">
	/// How many pixels of the viewer's screen a place takes: the set is drawn at the smallest size that is at least as large,
	/// or a smaller one when the window would take more than <see cref="MapPicturesDto.MaxPictures"/>. 0 for the smallest.
	/// </param>
	/// <param name="look">What a builder is trying on the map before setting it.</param>
	/// <param name="apart">Lists what stands on the ground beside the pictures, instead of drawing it in them.</param>
	public async Task<Found<MapPicturesDto>> ListAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapWindow window, int detail,
		MapLook look, bool apart, CancellationToken ct)
	{
		if (await reader.TiledAsync(viewer, number, look, ct) is not TiledMap map || await tiles.FindAsync(map.Set) is not TileSet found
			|| Fitted(found, map.Space.Kind, window, detail) is not var (set, lattice, box)) return new NotFound();

		var pictures = new List<MapPictureDto>();
		var types = new HashSet<string>(StringComparer.Ordinal);
		var things = new List<TileThing>();
		var land = await LandAsync(map, set, lattice, viewer, window.Level, box, types, ct);
		for (var y = box.Top; land is not null && y <= box.Bottom; y++)
		{
			for (var x = box.Left; x <= box.Right; x++)
			{
				if (Part(land, set, lattice, x, y) is not { } grid) continue;
				var recipe = new Recipe(set, lattice, grid, map.Seed, x, y, apart);
				pictures.Add(new(x, y, List(Contents(recipe), () => tiles.Write(recipe.Draw(), set.Smooth))));
				if (apart) things.AddRange(TileDrawing.Things(set, lattice, grid, map.Seed, x * Side, y * Side, Side, Side));
			}
		}

		while (_listed.Count > MaxRecipes && _listed.TryDequeue(out var oldest)) _recipes.TryRemove(oldest, out _);
		var palettes = Palettes(map, set);
		return new MapPicturesDto(map.Set, window.Level, Side, set.Frames, palettes, await PaletteAsync(map, palettes, viewer),
			[.. types.Order(StringComparer.Ordinal)], pictures)
		{
			Size = set.Side,
			Smooth = set.Smooth,
			Standing = apart && things.Count > 0 ? Standing(set, things) : null,
		};
	}

	/// <summary>Remembers how the picture with these <paramref name="contents"/> is drawn, and gives the address it is served at.</summary>
	private string List(byte[] contents, Func<byte[]> draw)
	{
		var name = store.Name(contents);
		if (_recipes.TryAdd(name, draw)) _listed.Enqueue(name);
		return $"/api/map-pictures/{name}.webp";
	}

	private MapStandingDto Standing(TileSet set, List<TileThing> things)
	{
		things.Sort((a, b) => (a.Y, a.X).CompareTo((b.Y, b.X)));
		return new(List(Encoding.UTF8.GetBytes($"{DrawingVersion}|{set.Version}|standing"), () => tiles.Write(set.Sheet.Draw(set.Smooth), set.Smooth)), set.Sheet.Cuts,
			[.. things.SelectMany(thing => (int[])[thing.Cut, thing.Variant, thing.X, thing.Y, thing.Light * 4 + thing.Phase])]);
	}

	/// <summary>The set's palettes, then those the map defines. One of the map's takes the place of the set's of the same name.</summary>
	private static List<MapPaletteDto> Palettes(TiledMap map, TileSet set)
	{
		var given = set.Palettes.Select(Palette).ToList();
		var palettes = new List<MapPaletteDto>(given);
		foreach (var (id, spec) in map.Palettes)
		{
			var defined = spec.Of(id, given) with { Defined = true };
			var at = palettes.FindIndex(palette => palette.Id == id);
			if (at < 0) palettes.Add(defined);
			else palettes[at] = defined;
		}

		return palettes;
	}

	/// <summary>
	/// The picture named <paramref name="name"/>, as WebP. NotFound when it was never listed, or was so long ago that it has
	/// been dropped: the map's list then gives a new name for it.
	/// </summary>
	public async Task<Found<byte[]>> PictureAsync(string name, CancellationToken ct)
	{
		if (!MapPictureStore.IsName(name)) return new NotFound();
		if (_recipes.TryGetValue(name, out var draw)) return await store.GetAsync(name, draw, ct);
		return await store.ReadAsync(name, ct) is { } bytes ? bytes : new NotFound();
	}

	/// <summary>The set at the size to draw it, where its places fall, and the pictures over a window; null when the map's places do not touch.</summary>
	private static (TileSet Set, TileLattice Lattice, (int Left, int Top, int Right, int Bottom) Box)? Fitted(TileSet found, string kind, MapWindow window, int detail)
	{
		for (var set = found.At(detail); TileLattice.For(kind, set.Side) is { } lattice;)
		{
			var box = lattice.Pictures(window, Side);
			var smaller = set.At(set.Side / 2);
			if (((long)box.Right - box.Left + 1) * ((long)box.Bottom - box.Top + 1) <= MapPicturesDto.MaxPictures || smaller == set) return (set, lattice, box);
			set = smaller;
		}

		return null;
	}

	/// <summary>What each place in and near a box of pictures is drawn as, for <paramref name="viewer"/>; null when the map has none there.</summary>
	private static async Task<TileGrid?> LandAsync(TiledMap map, TileSet set, TileLattice lattice, AnySharpObject viewer, int level,
		(int Left, int Top, int Right, int Bottom) box, HashSet<string> types, CancellationToken ct)
	{
		var space = map.Space;
		var (left, bottom, right, top) = lattice.Near(set, box.Left * Side, box.Top * Side, (box.Right - box.Left + 1) * Side, (box.Bottom - box.Top + 1) * Side);
		var window = new MapWindow(level, Math.Max(left, space.Left), Math.Max(bottom, space.Bottom), Math.Min(right, space.Right), Math.Min(top, space.Top));
		if (window.Right < window.Left || window.Top < window.Bottom || !space.Levels.Contains(level)) return null;

		var grid = TileGrid.Empty(window.Left, window.Bottom, window.Right, window.Top);
		foreach (var place in (await map.Source.CellsAsync(viewer, map.Map, window, ct)).Cells)
		{
			var code = set.Code(place.Type, map.Legend.GetValueOrDefault(place.Type));
			if (code < 0) continue;
			types.Add(place.Type);
			grid[place.X, place.Y] = code;
		}

		return grid;
	}

	/// <summary>The part of <paramref name="land"/> in and near one picture; null when nothing reaches into it.</summary>
	private static TileGrid? Part(TileGrid land, TileSet set, TileLattice lattice, int pictureX, int pictureY)
	{
		var (left, top) = (pictureX * Side, pictureY * Side);
		var grid = TileGrid.Around(set, lattice, left, top, Side, Side);
		var any = false;
		for (var placeY = Math.Max(grid.Bottom, land.Bottom); placeY < Math.Min(grid.Bottom + grid.Height, land.Bottom + land.Height); placeY++)
		{
			for (var placeX = Math.Max(grid.Left, land.Left); placeX < Math.Min(grid.Left + grid.Width, land.Left + land.Width); placeX++)
			{
				var code = land[placeX, placeY];
				if (code < 0) continue;
				grid[placeX, placeY] = code;
				var (x, y) = lattice.Centre(placeX, placeY);
				any |= x > left - set.Reach && x < left + Side + set.Reach && y > top - set.Reach && y < top + Side + set.Reach;
			}
		}

		return any ? grid : null;
	}

	/// <summary>Everything that decides how a picture comes out, as bytes.</summary>
	private static byte[] Contents(Recipe recipe)
	{
		var head = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"{DrawingVersion}|{recipe.Set.Version}|{recipe.Lattice}|{recipe.Seed}|{recipe.X},{recipe.Y}|{recipe.Grid.Left},{recipe.Grid.Bottom},{recipe.Grid.Width}|{(recipe.Apart ? "ground|" : "")}"));
		return [.. head, .. MemoryMarshal.AsBytes<short>(recipe.Grid.Codes)];
	}

	private static MapPaletteDto Palette(TilePalette palette) =>
		new(palette.Id, palette.Name, TileColours.Join(palette.Colours), palette.Lit is null ? null : TileColours.Join(palette.Lit)) { Light = palette.Light };

	/// <summary>
	/// The palette the map asks for: what its <c>MAP`PALETTE</c> gives, run as the map that sets it with the viewer as the
	/// enactor. The set's own when it names none there is, fails, or runs out of time.
	/// </summary>
	private async Task<string> PaletteAsync(TiledMap map, List<MapPaletteDto> palettes, AnySharpObject viewer)
	{
		if (map.PaletteFrom is not { } holder) return palettes[0].Id;
		var asked = await EvaluateAsync(holder, viewer);
		return palettes.FirstOrDefault(palette => string.Equals(palette.Id, asked, StringComparison.OrdinalIgnoreCase))?.Id ?? palettes[0].Id;
	}

	private async Task<string?> EvaluateAsync(AnySharpObject holder, AnySharpObject viewer)
	{
		var executor = holder.Object().DBRef;
		using var budget = ExecutionBudget.FromMilliseconds(options.CurrentValue.Limit.QueueEntryCpuTime,
			ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None);
		using var scope = budget.Enter();
		try
		{
			var context = parser.Value.FromState(ParserState.RootFor(executor) with
			{
				Enactor = viewer.Object().DBRef,
				Caller = executor,
				ExecutionBudget = budget,
			});
			var palette = await attributes.EvaluateAttributeFunctionAsync(context, holder, holder, WorldMapReader.PaletteAttribute, []);
			budget.ThrowIfExceeded();
			return palette.ToPlainText().Trim();
		}
		catch (OperationCanceledException) when (budget.IsExpired)
		{
			logger.LogWarning("{Attribute} on {Map} ran out of time", WorldMapReader.PaletteAttribute, executor);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "{Attribute} on {Map} failed", WorldMapReader.PaletteAttribute, executor);
		}

		return null;
	}
}
