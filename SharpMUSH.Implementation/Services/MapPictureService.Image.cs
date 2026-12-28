using System.Globalization;
using System.Text;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.Services;

/// <summary>A picture of part of a map, described by the arguments of <c>mapimage()</c>.</summary>
/// <param name="Centre">The place in the middle.</param>
/// <param name="Width">The most pixels across. A smaller map gets a smaller picture.</param>
/// <param name="Height">The most pixels down.</param>
public sealed record MapImageSpec((int X, int Y, int Z) Centre, int Width, int Height)
{
	/// <summary>The least and the most pixels across or down.</summary>
	public const int Least = 32, Most = 1024;

	/// <summary>The smallest size of a place in pixels. A smooth set is drawn at the smallest of its sizes that is at least this large. A set without such a size is drawn at its own size, and so is every set when this is 0.</summary>
	public int Tile { get; init; }

	/// <summary>The id of the palette; null for the one the map has for the viewer.</summary>
	public string? Palette { get; init; }

	/// <summary>The picture that stands on the place in the middle, as <see cref="TilePictureName"/> writes it; null to draw what the place already has.</summary>
	public string? Mark { get; init; }

	/// <summary>Whether the picture is animated: water and other moving tiles move.</summary>
	public bool Moving { get; init; }

	/// <summary>Called for each place in the picture of a painted map. Takes the place as it is on the map and returns the place to draw, or null to leave it empty.</summary>
	public Func<MapCellDto, ValueTask<MapCellDto?>>? Change { get; init; }

	/// <summary>Called for each room in and near the picture of a map of rooms. Takes the room as it is on the map and returns the room to draw, or null to leave it out.</summary>
	public Func<MapRoomDto, ValueTask<MapRoomDto?>>? ChangeRoom { get; init; }
}

public sealed partial class MapPictureService
{
	public const string NoTileSet = "#-1 NO TILE SET", NoPalette = "#-1 NO SUCH PALETTE", NoPicture = "#-1 NO SUCH PICTURE", NothingThere = "#-1 NOTHING TO DRAW";

	/// <summary>How long each frame of a moving picture shows, for a set of pixels and for a smooth one, as on the World map.</summary>
	private static readonly TimeSpan PixelFrame = TimeSpan.FromMilliseconds(345), SmoothFrame = TimeSpan.FromMilliseconds(700);

	/// <summary>
	/// The address of one picture of part of map <paramref name="number"/>, with the places <paramref name="viewer"/> may see
	/// in the map's colours, or why there is none. It is drawn when the address is first asked for.
	/// </summary>
	/// <param name="reality">The reality to draw it in, as <see cref="WorldMapReader.ReadAsync"/> takes it.</param>
	public async Task<Result<string>> ImageAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapImageSpec spec, string? reality, CancellationToken ct)
	{
		if (await TiledAsync(reader, viewer, number, default, spec.Centre.Z, reality, ct, Changing(spec, spec.Centre.Z)) is not { } tiled) return new Error<string>(NoTileSet);
		var (map, found) = tiled;
		var set = spec.Tile > 0 ? found.At(spec.Tile) : found;
		if (TileLattice.For(map.Space.Kind, set.Side) is not { } lattice) return new Error<string>(NoTileSet);

		var level = spec.Centre.Z;
		var lending = new MapLending(map, set, map.Spots, tiles, ct);
		if (spec.Mark is not null && await lending.ItemAsync(new(spec.Centre.X, spec.Centre.Y, "") { Tile = spec.Mark }) < 0) return new Error<string>(NoPicture);
		var effects = await EffectsAsync(map, level, viewer, ct);
		var fill = Filled(map, set, lattice, EdgeOf(map, effects));
		var whole = fill is { } past ? (past.Left, past.Top, past.Right, past.Bottom)
			: await ReachAsync(map, set, lattice, lending, viewer, level, ct) ?? lattice.Bounds(map.Space, 0);
		var area = Around(lattice.Centre(spec.Centre.X, spec.Centre.Y), spec, whole);
		var (land, _, unseen) = await LandAsync(map, set, lattice, lending, viewer, level, area, fill, ct, Changed);
		if (land is null || Part(land, set, lending.Set, lattice, area) is not var (with, grid) || !Shows(grid, lattice, set.Side, area, unseen)) return new Error<string>(NothingThere);

		var rooms = tiled.Inside is not { } inside ? null : await FurnishedAsync(inside, set, lattice, viewer, level, area, ct, spec.Mark is null ? null : Changed);
		var palettes = Palettes(map, set, rooms is null ? lending.Pages : rooms.Pages.UnionBy(lending.Pages, page => page.Key));
		if (await ColoursAsync(spec, map, set, lattice, palettes, effects, viewer, level) is not { } colours) return new Error<string>(NoPalette);

		var seed = map.Seed;
		var contents = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"|image|{area}|{spec.Moving}|{Named(colours)}{Named(unseen)}"));
		var under = await UnderAsync(reader, viewer, number, spec, map, level, set.Side, area, reality, 0, ct);
		var recipe = Furnished(new(with, lattice, grid, seed, 0, 0, false, null), rooms, area);
		var address = List([.. Contents(recipe), .. contents, .. under?.Contents ?? []],
			() =>
			{
				var drawn = Drawn(recipe, area);
				return Coloured(drawn, area, Frames(recipe), with.Smooth, spec.Moving, frame => Framed(drawn, frame, area, recipe, colours, unseen, null, under));
			});
		Forget();
		return address;

		// Places outside the picture change what is drawn at its sides, so they are read too, but the attribute does not run for them.
		async ValueTask<MapCellDto?> Changed(MapCellDto place)
		{
			var (x, y) = lattice.Centre(place.X, place.Y);
			var inside = map.Land.Source is not RoomMapSource && x > area.Left - set.Side && x < area.Left + area.Width + set.Side && y > area.Top - set.Side && y < area.Top + area.Height + set.Side;
			var shown = inside && spec.Change is { } change ? await change(place) : place;
			return spec.Mark is { } mark && place.X == spec.Centre.X && place.Y == spec.Centre.Y ? (shown ?? place) with { Tile = mark, TileSize = null } : shown;
		}
	}

	/// <summary>
	/// The palette a picture is drawn in: the one it names as it is, or null when there is none of that name; else the map's own, with the night
	/// effects of the map over it.
	/// </summary>
	private async Task<MapPaletteDto?> ColoursAsync(MapImageSpec spec, TiledMap map, TileSet set, TileLattice lattice, List<MapPaletteDto> palettes, IReadOnlyList<MapEffectSpec> effects, AnySharpObject viewer, int level)
	{
		if (spec.Palette is { } named) return Of(named);
		return Of(await PaletteAsync(map, palettes, viewer, level)) is { } own ? MapNight.Over(own, palettes, MapEffects.Of(effects, set, lattice, [], [], [], () => "", _ => null)) : null;

		MapPaletteDto? Of(string id) => palettes.Find(palette => string.Equals(palette.Id, id, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>A floor under the one a picture is of, in its colours.</summary>
	/// <param name="Contents">Everything that decides how it comes out.</param>
	/// <param name="Frame">Draws one of its frames; a number past the last starts over.</param>
	private sealed record Floor(byte[] Contents, Func<int, TilePicture> Frame);

	/// <summary>The colours of a palette, as part of what names a picture.</summary>
	private static string Named(MapPaletteDto colours) => $"{colours.Colours}|{colours.Lit}|{string.Join('|', colours.Pages.Select(page => $"{page.Page}:{page.Colours}:{page.Lit}"))}";

	/// <summary>The places left empty, as part of what names a picture.</summary>
	private static string Named(IReadOnlySet<(int X, int Y)> unseen) => unseen.Count == 0 ? "" : $"|unseen|{string.Join(' ', unseen.Order().Select(place => $"{place.X},{place.Y}"))}";

	/// <summary>Has the attribute of a picture change the rooms of <paramref name="level"/>; null when it has none for rooms.</summary>
	private static Func<RoomMapSource, TileSet, ValueTask<RoomMapSource>>? Changing(MapImageSpec spec, int level)
	{
		if (spec.ChangeRoom is not { } change) return null;
		// The picture can lie to one side of its centre at the end of the map, so rooms up to its whole size away may be in it.
		return (rooms, set) =>
		{
			var cell = rooms.Rooms.Spacing;
			return rooms.ChangedAsync((spec.Centre.X / cell, spec.Centre.Y / cell), level, Math.Max(spec.Width, spec.Height) / (set.Side * cell) + 2, change);
		};
	}

	/// <summary>
	/// The floor that shows through the empty places of <paramref name="above"/> in a picture, with those that show through its own. Null for none, for one
	/// drawn at another size, and when an attribute changes the places of a painted map: it is given no level, so it can't hide places of another one.
	/// </summary>
	private async Task<Floor?> UnderAsync(WorldMapReader reader, AnySharpObject viewer, int number, MapImageSpec spec, TiledMap over, int above, int side, Area area, string? reality, int depth, CancellationToken ct)
	{
		if (depth == MapPicturesDto.MaxUnder || spec.Change is not null || FloorUnder(over, above) is not { } level
			|| await TiledAsync(reader, viewer, number, default, level, reality, ct, Changing(spec, level)) is not { } tiled) return null;
		var (map, found) = tiled;
		var set = found.At(side);
		if (set.Side != side || TileLattice.For(map.Space.Kind, side) is not { } lattice) return null;

		var lending = new MapLending(map, set, map.Spots, tiles, ct);
		var effects = await EffectsAsync(map, level, viewer, ct);
		var fill = Filled(map, set, lattice, EdgeOf(map, effects));
		var (land, _, unseen) = await LandAsync(map, set, lattice, lending, viewer, level, area, fill, ct);
		if (land is null || Part(land, set, lending.Set, lattice, area) is not var (with, grid)) return null;

		var rooms = tiled.Inside is not { } inside ? null : await FurnishedAsync(inside, set, lattice, viewer, level, area, ct);
		var palettes = Palettes(map, set, rooms is null ? lending.Pages : rooms.Pages.UnionBy(lending.Pages, page => page.Key));
		var colours = await ColoursAsync(spec, map, set, lattice, palettes, effects, viewer, level) ?? palettes[0];
		var under = await UnderAsync(reader, viewer, number, spec, map, level, side, area, reality, depth + 1, ct);
		var contents = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"|under|{level}|{fill}|{Named(colours)}{Named(unseen)}|"));
		var recipe = Furnished(new(with, lattice, grid, map.Seed, 0, 0, false, null), rooms, area);
		var drawn = new Lazy<TilePicture>(() => Drawn(recipe, area));
		return new([.. contents, .. Contents(recipe), .. under?.Contents ?? []],
			frame => Framed(drawn.Value, frame, area, recipe, colours, unseen, fill, under));
	}

	/// <summary>How to draw a rectangle, with the <paramref name="rooms"/> of the open buildings in it.</summary>
	private static Recipe Furnished(Recipe recipe, FurnishedRooms? rooms, Area area) => rooms?.At(area) is not var (set, floor) ? recipe
		: recipe with { Rooms = new(set, recipe.Lattice, floor, recipe.Seed, 0, 0, false, null), RoomsPage = rooms.Page };

	private static TilePicture Drawn(Recipe recipe, Area area)
	{
		var land = Of(recipe);
		return recipe.Rooms is { } rooms ? land.Under(Of(rooms), area.Width, area.Height, recipe.Set.Smooth ? 0 : recipe.RoomsPage) : land;

		TilePicture Of(Recipe part) => TileDrawing.Draw(part.Set, part.Lattice, part.Grid, part.Seed, area.Left, area.Top, area.Width, area.Height);
	}

	/// <summary>How many frames what a recipe draws has at most.</summary>
	private static int Frames(Recipe recipe) => Math.Max(recipe.Set.Frames, recipe.Rooms?.Set.Frames ?? 1);

	/// <summary>Whether any drawn place that is not <paramref name="unseen"/> is in the picture itself. The grid also has places beside the picture.</summary>
	private static bool Shows(TileGrid grid, TileLattice lattice, int side, Area area, IReadOnlySet<(int X, int Y)> unseen)
	{
		var half = side / 2;
		for (var placeY = grid.Bottom; placeY < grid.Bottom + grid.Height; placeY++)
			for (var placeX = grid.Left; placeX < grid.Left + grid.Width; placeX++)
			{
				var (x, y) = lattice.Centre(placeX, placeY);
				if (x > area.Left - half && x < area.Left + area.Width + half && y > area.Top - half && y < area.Top + area.Height + half && grid[placeX, placeY] >= 0 && !unseen.Contains((placeX, placeY))) return true;
			}

		return false;
	}

	/// <summary>The rectangle to draw: around <paramref name="centre"/>, moved so that it stays on the part of the map that the viewer may see, and no larger than that part.</summary>
	private static Area Around((int X, int Y) centre, MapImageSpec spec, (int Left, int Top, int Right, int Bottom) whole)
	{
		var (width, height) = (Math.Min(spec.Width, whole.Right - whole.Left), Math.Min(spec.Height, whole.Bottom - whole.Top));
		return new(Math.Clamp(centre.X - width / 2, whole.Left, whole.Right - width), Math.Clamp(centre.Y - height / 2, whole.Top, whole.Bottom - height), width, height);
	}

	/// <summary>A drawn rectangle in its colours as WebP: its first frame, or every one.</summary>
	private byte[] Coloured(TilePicture drawn, Area area, int most, bool smooth, bool moving, Func<int, TilePicture> frame)
	{
		var frames = moving ? Math.Min(most, Frames(drawn, area)) : 1;
		return frames > 1
			? tiles.Write([.. Enumerable.Range(0, frames).Select(frame)], smooth ? SmoothFrame : PixelFrame, smooth)
			: tiles.Write(frame(0), smooth);
	}

	private static int Frames(TilePicture drawn, Area area) => drawn.Width / area.Width * (drawn.Height / area.Height);

	/// <summary>
	/// One frame of a drawn rectangle in its colours. The <paramref name="unseen"/> places are left empty, and so is what is past
	/// <paramref name="fill"/>. The floor <paramref name="under"/> it shows through the empty ones, in its own colours.
	/// </summary>
	private static TilePicture Framed(TilePicture drawn, int frame, Area area, Recipe recipe, MapPaletteDto palette, IReadOnlySet<(int X, int Y)> unseen, Fill? fill, Floor? under)
	{
		var pages = palette.Pages.Select(page => (page.Page, page.Colours, page.Lit)).Append((Page: 0, palette.Colours, palette.Lit))
			.ToDictionary(page => page.Page, page => (TileColours.Split(page.Colours), page.Lit is null ? null : TileColours.Split(page.Lit)));
		var picture = TileDrawing.Colour(drawn, area.Width, area.Height, frame % Math.Min(Frames(recipe), Frames(drawn, area)), recipe.Set.Smooth, page => pages[page]);
		var beneath = under?.Frame(frame).Pixels;
		for (var pixel = 0; pixel < area.Width * area.Height; pixel++)
		{
			var (x, y) = (area.Left + pixel % area.Width, area.Top + pixel / area.Width);
			var colour = picture.Pixels.AsSpan(pixel * 4, 4);
			if (unseen.Count > 0 && unseen.Contains(recipe.Lattice.At(x, y)) || fill?.Holds(x, y) == false) colour.Clear();
			if (colour[3] > 0 || beneath is null) continue;
			beneath.AsSpan(pixel * 4, 4).CopyTo(colour);
		}

		return picture;
	}
}
