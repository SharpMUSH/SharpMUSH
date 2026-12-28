using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Library.Maps;

/// <summary>The tiles that a tile set draws for one level of a map of rooms, <see cref="MapDto.Spacing"/> to a cell each way.</summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class RoomTiles
{
	/// <summary>
	/// The window of tiles to read pictures over, both corners included: all of the level when one read holds that many, else
	/// those around <paramref name="middle"/>, which moves on in steps of several rooms. Null when there are no rooms.
	/// </summary>
	/// <param name="rooms">The cells each room covers, from its south-west one to its north-east one.</param>
	/// <param name="middle">The cell the reader is looking at; null for the middle of the level.</param>
	/// <param name="spacing">The map's <see cref="MapDto.Spacing"/>.</param>
	public static (int Left, int Bottom, int Right, int Top)? Window(IReadOnlyCollection<(int Left, int Bottom, int Right, int Top)> rooms, int spacing, (double X, double Y)? middle = null)
	{
		if (rooms.Count == 0) return null;
		var (left, right) = Span(rooms.Min(room => room.Left), rooms.Max(room => room.Right), middle?.X, spacing);
		var (bottom, top) = Span(rooms.Min(room => room.Bottom), rooms.Max(room => room.Top), middle?.Y, spacing);
		return (left, bottom, right, top);
	}

	/// <summary>The same window for a map whose rooms are <see cref="TileRoomsSpec.Spacing"/> tiles apart.</summary>
	public static (int Left, int Bottom, int Right, int Top)? Window(IReadOnlyCollection<(int Left, int Bottom, int Right, int Top)> rooms, (double X, double Y)? middle = null) =>
		Window(rooms, TileRoomsSpec.Spacing, middle);

	/// <summary>The cells under a room's box in drawing units, <see cref="MapViewRoom.Cell"/> to a cell, x to the east and y to the south.</summary>
	public static (int Left, int Bottom, int Right, int Top) Cells(double x, double y, double width, double height)
	{
		return (Cell(x), Cell(-(y + height)), Cell(x + width) - 1, Cell(-y) - 1);

		static int Cell(double at) => (int)Math.Round(at / MapViewRoom.Cell);
	}

	private static (int Low, int High) Span(int first, int last, double? middle, int spacing)
	{
		const int most = MapCellsDto.MaxSide, step = most / 4;
		var (low, high) = (first * spacing - TileRoomsSpec.Past(spacing), last * spacing + TileRoomsSpec.Past(spacing));
		if ((long)high - low < most) return (low, high);
		var from = middle * spacing - most / 2 ?? ((double)low + high - most) / 2;
		var start = (int)Math.Clamp(low + Math.Round((from - low) / step) * step, low, high - most + 1);
		return (start, start + most - 1);
	}
}
