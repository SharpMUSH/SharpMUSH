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
		if (await TiledAsync(reader, viewer, number, default, spec.Centre.Z, reality, ct, spec.ChangeRoom is null ? null : RoomsAsync) is not { } tiled) return new Error<string>(NoTileSet);
		var (map, found) = tiled;
		var set = spec.Tile > 0 ? found.At(spec.Tile) : found;
		if (TileLattice.For(map.Space.Kind, set.Side) is not { } lattice) return new Error<string>(NoTileSet);

		var level = spec.Centre.Z;
		var lending = new MapLending(map, set, tiles, ct);
		if (spec.Mark is not null && await lending.ItemAsync(new(spec.Centre.X, spec.Centre.Y, "") { Tile = spec.Mark }) < 0) return new Error<string>(NoPicture);
		var effects = await EffectsAsync(map, level, viewer, ct);
		var fill = Filled(map, set, lattice, EdgeOf(map, found, effects));
		var whole = fill is { } past ? (past.Left, past.Top, past.Right, past.Bottom)
			: await ReachAsync(map, set, lattice, lending, viewer, level, ct) ?? lattice.Bounds(map.Space, 0);
		var area = Around(lattice.Centre(spec.Centre.X, spec.Centre.Y), spec, whole);
		var (land, _, unseen) = await LandAsync(map, set, lattice, lending, viewer, level, area, fill, ct, Changed);
		if (land is null || Part(land, set, lending.Set, lattice, area) is not var (with, grid) || !Shows(grid, lattice, set.Side, area, unseen)) return new Error<string>(NothingThere);

		var rooms = tiled.Inside is not { } inside ? null : await FurnishedAsync(inside, set, lattice, viewer, level, area, ct);
		var furnished = rooms?.At(area);
		var palettes = Palettes(map, set, rooms is null ? lending.Pages : rooms.Pages.UnionBy(lending.Pages, page => page.Key));
		var asked = spec.Palette ?? await PaletteAsync(map, palettes, viewer, level);
		if (palettes.FirstOrDefault(palette => string.Equals(palette.Id, asked, StringComparison.OrdinalIgnoreCase)) is not { } colours) return new Error<string>(NoPalette);
		// A palette that softcode names is used as it is; night effects change only the map's own.
		if (spec.Palette is null) colours = MapNight.Over(colours, palettes, MapEffects.Of(effects, set, lattice, [], [], [], () => "", _ => null));

		var seed = map.Seed;
		var contents = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"|image|{area}|{spec.Moving}|{colours.Colours}|{colours.Lit}|{string.Join('|', colours.Pages.Select(page => $"{page.Page}:{page.Colours}:{page.Lit}"))}"));
		if (unseen.Count > 0) contents = [.. contents, .. Encoding.UTF8.GetBytes($"|unseen|{string.Join(' ', unseen.Order().Select(place => $"{place.X},{place.Y}"))}")];
		var recipe = new Recipe(with, lattice, grid, seed, 0, 0, false, null)
		{
			Rooms = furnished is var (within, floor) ? new(within, lattice, floor, seed, 0, 0, false, null) : null,
			RoomsPage = rooms?.Page ?? 0,
		};
		var address = List([.. Contents(recipe), .. contents], () => Coloured(Drawn(), area, Math.Max(with.Frames, recipe.Rooms?.Set.Frames ?? 1), with.Smooth, colours, spec.Moving, lattice, unseen));
		Forget();
		return address;

		TilePicture Drawn()
		{
			var land = TileDrawing.Draw(with, lattice, grid, seed, area.Left, area.Top, area.Width, area.Height);
			return recipe.Rooms is not { } inner ? land
				: land.Under(TileDrawing.Draw(inner.Set, lattice, inner.Grid, seed, area.Left, area.Top, area.Width, area.Height), area.Width, area.Height, with.Smooth ? 0 : recipe.RoomsPage);
		}

		// The picture can lie to one side of its centre at the end of the map, so rooms up to its whole size away may be in it.
		ValueTask<RoomMapSource> RoomsAsync(RoomMapSource rooms, TileSet set)
		{
			const int cell = TileRoomsSpec.Spacing;
			return rooms.ChangedAsync((spec.Centre.X / cell, spec.Centre.Y / cell), spec.Centre.Z, Math.Max(spec.Width, spec.Height) / (set.Side * cell) + 2, spec.ChangeRoom!);
		}

		// Places outside the picture change what is drawn at its sides, so they are read too, but the attribute does not run for them.
		async ValueTask<MapCellDto?> Changed(MapCellDto place)
		{
			var (x, y) = lattice.Centre(place.X, place.Y);
			var inside = map.Land.Source is not RoomMapSource && x > area.Left - set.Side && x < area.Left + area.Width + set.Side && y > area.Top - set.Side && y < area.Top + area.Height + set.Side;
			var shown = inside && spec.Change is { } change ? await change(place) : place;
			return spec.Mark is { } mark && place.X == spec.Centre.X && place.Y == spec.Centre.Y ? (shown ?? place) with { Tile = mark, TileSize = null } : shown;
		}
	}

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

	/// <summary>A drawn rectangle in its colours as WebP: its first frame, or every one. The <paramref name="unseen"/> places are left empty.</summary>
	private byte[] Coloured(TilePicture drawn, Area area, int most, bool smooth, MapPaletteDto palette, bool moving, TileLattice lattice, IReadOnlySet<(int X, int Y)> unseen)
	{
		var pages = palette.Pages.Select(page => (page.Page, page.Colours, page.Lit)).Append((Page: 0, palette.Colours, palette.Lit))
			.ToDictionary(page => page.Page, page => (TileColours.Split(page.Colours), page.Lit is null ? null : TileColours.Split(page.Lit)));
		var empty = unseen.Count == 0 ? [] : Enumerable.Range(0, area.Width * area.Height)
			.Where(pixel => unseen.Contains(lattice.At(area.Left + pixel % area.Width, area.Top + pixel / area.Width))).ToArray();
		TilePicture Frame(int frame)
		{
			var picture = TileDrawing.Colour(drawn, area.Width, area.Height, frame, smooth, page => pages[page]);
			foreach (var pixel in empty) picture.Pixels.AsSpan(pixel * 4, 4).Clear();
			return picture;
		}

		var frames = moving ? Math.Min(most, drawn.Width / area.Width * (drawn.Height / area.Height)) : 1;
		return frames > 1
			? tiles.Write([.. Enumerable.Range(0, frames).Select(Frame)], smooth ? SmoothFrame : PixelFrame, smooth)
			: tiles.Write(Frame(0), smooth);
	}
}
