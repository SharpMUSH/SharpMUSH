using System.Globalization;
using System.Text;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What was copied, as the map draws it under the pointer before it is pasted: with its middle at place or point (0, 0).</summary>
public sealed class MapStampDrawing
{
	/// <summary>The most places drawn one by one; of more only the outline is drawn.</summary>
	private const int MostDrawn = 3000;

	/// <param name="layout">The map it would be pasted on, whose legend gives the colours.</param>
	public MapStampDrawing(MapStamp of, MapLayout layout)
	{
		Of = of;
		var tones = layout.Map.Legend.DistinctBy(entry => entry.Type).ToDictionary(entry => entry.Type, MapLegendStyle.Style, StringComparer.OrdinalIgnoreCase);
		string? Tone(string? type) => type is null ? null : tones.GetValueOrDefault(type);

		if (of.Places.Count <= MostDrawn)
			Lands = [.. of.Places.GroupBy(place => place.Type).Select(type => (Tone(type.Key), Ground(layout, type.Select(place => (place.X, place.Y)))))];
		else
			Lines = Path(layout.Outline(of.Places.Select(place => (place.X, place.Y)).ToHashSet()));
		Walls = Path(of.Sides.Where(side => side.State != "open" || side.Sight.Length > 0).Select(side => layout.SideLine(side.At.X, side.At.Y, side.At.Side)).OfType<(double X1, double Y1, double X2, double Y2, double, double)>()
			.Select(line => (line.X1, line.Y1, line.X2, line.Y2)));
		Boxes = [.. of.Rooms.Select(room => (Box(room), Tone(room.Room.Landmark) ?? Tone(room.Room.Environment)))
			.Select(room => (room.Item1.X, room.Item1.Y, room.Item1.Width, room.Item1.Height, room.Item2))];
		if (of.Ways.Count > 0) Lines += Path(of.Ways.Select(way => (From: Middle(way.From), To: Middle(way.To))).Select(way => (way.From.X, way.From.Y, way.To.X, way.To.Y)));

		(double X, double Y, double Width, double Height) Box(MapStampRoom room)
		{
			const double inset = MapLayout.RoomInset;
			if (of.Kind != MapStamp.Picture)
				return (room.X * MapLayout.Cell + inset, -(room.Y + room.Height) * MapLayout.Cell + inset, room.Width * MapLayout.Cell - 2 * inset, room.Height * MapLayout.Cell - 2 * inset);
			var (width, height) = room.Room.Size is [var wide, var tall, ..] ? (wide, tall) : (MapLayout.GraphRoom, MapLayout.GraphRoom);
			return (room.X - width / 2, room.Y - height / 2, width, height);
		}

		(double X, double Y) Middle(int at) => of.Rooms.Count > 0
			? Box(of.Rooms[at]) is var (x, y, width, height) ? (x + width / 2, y + height / 2) : default
			: layout.PlaceCentre(of.Places[at].X, of.Places[at].Y);
	}

	public MapStamp Of { get; }

	/// <summary>The places of each terrain type, with the colour the legend gives it.</summary>
	public IReadOnlyList<(string? Tone, string Path)> Lands { get; } = [];

	/// <summary>The ways or exits between them, or the outline of many places.</summary>
	public string Lines { get; } = "";

	public string Walls { get; }

	public IReadOnlyList<(double X, double Y, double Width, double Height, string? Tone)> Boxes { get; }

	/// <summary>The outlines of <paramref name="places"/>, as the data of an SVG path.</summary>
	public static string Ground(MapLayout layout, IEnumerable<(int X, int Y)> places)
	{
		var path = new StringBuilder();
		foreach (var (x, y) in places)
		{
			if (layout.IsHex) path.Append('M').AppendJoin('L', layout.HexCorners(x, y).Select(corner => $"{Num(corner.X)} {Num(corner.Y)}")).Append('z');
			else if (layout.PlaceBox(x, y) is var (left, top, width, height)) path.Append($"M{Num(left)} {Num(top)}h{Num(width)}v{Num(height)}h{Num(-width)}z");
		}
		return path.ToString();
	}

	/// <summary>Separate lines as the data of an SVG path.</summary>
	public static string Path(IEnumerable<(double X1, double Y1, double X2, double Y2)> lines) =>
		string.Concat(lines.Select(line => $"M{Num(line.X1)} {Num(line.Y1)}L{Num(line.X2)} {Num(line.Y2)}"));

	private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
