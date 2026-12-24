using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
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

	private readonly ConcurrentDictionary<string, Recipe> _recipes = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _listed = new();

	private sealed record Recipe(TileSet Set, TileLattice Lattice, TileGrid Grid, int Seed, int X, int Y);

	/// <summary>
	/// The pictures from <paramref name="left"/>, <paramref name="top"/> to <paramref name="right"/>, <paramref name="bottom"/>
	/// (inclusive, counted in pictures from the middle of place 0, 0) on level <paramref name="level"/> of map
	/// <paramref name="number"/>, leaving out those with nothing to draw. NotFound when it is no map of places
	/// <paramref name="viewer"/> may see, or no installed tile set draws it.
	/// </summary>
	/// <param name="look">What a builder is trying on the map before setting it.</param>
	public async Task<Found<MapPicturesDto>> ListAsync(WorldMapReader reader, AnySharpObject viewer, int number, int level,
		int left, int top, int right, int bottom, MapLook look, CancellationToken ct)
	{
		if (await reader.TiledAsync(viewer, number, look, ct) is not TiledMap map || TileLattice.For(map.Space.Kind) is not { } lattice
			|| await tiles.FindAsync(map.Set) is not TileSet set) return new NotFound();

		var pictures = new List<MapPictureDto>();
		var types = new HashSet<string>(StringComparer.Ordinal);
		for (var y = top; y <= bottom; y++)
		{
			for (var x = left; x <= right; x++)
			{
				if (await GridAsync(map, set, lattice, viewer, level, x, y, types, ct) is not { } grid) continue;
				var recipe = new Recipe(set, lattice, grid, map.Seed, x, y);
				var name = store.Name(Contents(recipe));
				if (_recipes.TryAdd(name, recipe)) _listed.Enqueue(name);
				pictures.Add(new(x, y, $"/api/map-pictures/{name}.webp"));
			}
		}

		while (_listed.Count > MaxRecipes && _listed.TryDequeue(out var oldest)) _recipes.TryRemove(oldest, out _);
		return new MapPicturesDto(map.Set, level, Side, set.Frames, [.. set.Palettes.Select(Palette)], await PaletteAsync(map, set, viewer),
			[.. types.Order(StringComparer.Ordinal)], pictures);
	}

	/// <summary>
	/// The picture named <paramref name="name"/>, as WebP. NotFound when it was never listed, or was so long ago that it has
	/// been dropped: the map's list then gives a new name for it.
	/// </summary>
	public async Task<Found<byte[]>> PictureAsync(string name, CancellationToken ct)
	{
		if (!MapPictureStore.IsName(name)) return new NotFound();
		if (_recipes.TryGetValue(name, out var recipe)) return await store.GetAsync(name, () => Draw(recipe), ct);
		return await store.ReadAsync(name, ct) is { } bytes ? bytes : new NotFound();
	}

	private byte[] Draw(Recipe recipe) => tiles.Write(TileDrawing.Draw(recipe.Set, recipe.Lattice, recipe.Grid, recipe.Seed,
		recipe.X * Side, recipe.Y * Side, Side, Side));

	/// <summary>What each place in and near a picture is drawn as, for <paramref name="viewer"/>; null when nothing reaches into it.</summary>
	private static async Task<TileGrid?> GridAsync(TiledMap map, TileSet set, TileLattice lattice, AnySharpObject viewer, int level,
		int pictureX, int pictureY, HashSet<string> types, CancellationToken ct)
	{
		var (left, top) = (pictureX * Side, pictureY * Side);
		var grid = TileGrid.Around(set, lattice, left, top, Side, Side);
		var space = map.Space;
		var window = new MapWindow(level, Math.Max(grid.Left, space.Left), Math.Max(grid.Bottom, space.Bottom),
			Math.Min(grid.Left + grid.Width - 1, space.Right), Math.Min(grid.Bottom + grid.Height - 1, space.Top));
		if (window.Right < window.Left || window.Top < window.Bottom || !space.Levels.Contains(level)) return null;

		var any = false;
		foreach (var place in (await map.Source.CellsAsync(viewer, map.Map, window, ct)).Cells)
		{
			var code = set.Code(place.Type, map.Legend.GetValueOrDefault(place.Type));
			if (code < 0) continue;
			types.Add(place.Type);
			grid[place.X, place.Y] = code;
			var (x, y) = lattice.Centre(place.X, place.Y);
			any |= x > left - set.Reach && x < left + Side + set.Reach && y > top - set.Reach && y < top + Side + set.Reach;
		}

		return any ? grid : null;
	}

	/// <summary>Everything that decides how a picture comes out, as bytes.</summary>
	private static byte[] Contents(Recipe recipe)
	{
		var head = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"{DrawingVersion}|{recipe.Set.Version}|{recipe.Lattice}|{recipe.Seed}|{recipe.X},{recipe.Y}|{recipe.Grid.Left},{recipe.Grid.Bottom},{recipe.Grid.Width}|"));
		return [.. head, .. MemoryMarshal.AsBytes<short>(recipe.Grid.Codes)];
	}

	private static MapPaletteDto Palette(TilePalette palette) => new(palette.Id, palette.Name, Hex(palette.Colours), palette.Lit is null ? null : Hex(palette.Lit));

	private static string Hex(int[] colours) => string.Concat(colours.Select(colour => colour.ToString("x6", CultureInfo.InvariantCulture)));

	/// <summary>
	/// The palette the map asks for: what its <c>MAP`PALETTE</c> gives, run as the map that sets it with the viewer as the
	/// enactor. The set's own when it names none the set has, fails, or runs out of time.
	/// </summary>
	private async Task<string> PaletteAsync(TiledMap map, TileSet set, AnySharpObject viewer)
	{
		if (map.PaletteFrom is not { } holder) return set.Palettes[0].Id;
		var asked = await EvaluateAsync(holder, viewer);
		return set.Palettes.FirstOrDefault(palette => string.Equals(palette.Id, asked, StringComparison.OrdinalIgnoreCase))?.Id ?? set.Palettes[0].Id;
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
