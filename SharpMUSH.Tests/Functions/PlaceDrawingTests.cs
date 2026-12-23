using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.Functions;

/// <summary>What mapdraw() draws of a world map's places.</summary>
public class PlaceDrawingTests
{
	/// <summary>The places from (0, 0) to (<paramref name="side"/> - 1, <paramref name="side"/> - 1), each drawn as the last digit of its x.</summary>
	private static PlaceDrawing Draw(string space, int side, (int X, int Y) at, int width, int height, string mark = "@", bool all = true)
	{
		var bounds = new MapSpaceDto(space, 0, 0, side - 1, side - 1, [0]);
		var map = new MapDto(new("#900", "Wilds", MapKinds.Coordinates, null), null, [new("#5", "Inn", [9, 9, 0], null) { OnPlace = true, Place = [1, 1, 0] }], [], null, false)
		{
			Space = bounds,
			Legend = [.. Enumerable.Range(0, 10).Select(digit => new MapLegendDto($"t{digit}", $"{digit}", null, null))],
		};
		var view = PlaceDrawing.View.Of(bounds, (at.X, at.Y, 0), width, height);
		var window = view.Window;
		var cells = from y in Enumerable.Range(window.Bottom, (int)Math.Max(0, window.Height))
								from x in Enumerable.Range(window.Left, (int)Math.Max(0, window.Width))
								where all || x == y
								select new MapCellDto(x, y, $"t{x % 10}") { Id = $"{x},{y}" };
		return PlaceDrawing.Of(map, view, [.. cells], mark);
	}

	[Test]
	[Arguments("square", 3, 1, 1, 9, 9, "012;0@2;012")]
	[Arguments("square", 50, 25, 25, 5, 3, "34567;34@67;34567")]
	[Arguments("square", 50, 0, 49, 5, 3, "@1234;01234;01234")]
	[Arguments("hex", 3, 1, 1, 9, 9, "    2;  1;0   2;  @;0   2;  1;0")]
	[Arguments("pointy-hex", 3, 1, 1, 9, 9, "  0 1 2; 0 @ 2;0 1 2")]
	public async Task PlacesAreOneCharacterEach(string space, int side, int x, int y, int width, int height, string expected)
	{
		await Assert.That(Draw(space, side, (x, y), width, height).Text().ToPlainText()).IsEqualTo(expected.Replace(';', '\n'));
	}

	[Test]
	[Arguments("square")]
	[Arguments("hex")]
	[Arguments("pointy-hex")]
	public async Task ALargeMapFillsTheSheetAndOneRead(string space)
	{
		foreach (var at in new[] { (0, 0), (500, 500), (999, 999), (0, 999), (999, 0) })
		{
			var bounds = new MapSpaceDto(space, 0, 0, 999, 999, [0]);
			var view = PlaceDrawing.View.Of(bounds, (at.Item1, at.Item2, 0), 500, 500);
			await Assert.That(view.Window.Cells).IsLessThanOrEqualTo(MapCellsDto.MaxCells);
			await Assert.That(view.Shows(at.Item1, at.Item2)).IsTrue();
		}
		var drawing = Draw(space, 1000, (500, 500), 40, 11);
		var lines = drawing.Text().ToPlainText().Split('\n');
		await Assert.That(lines.Length).IsEqualTo(11);
		await Assert.That(lines.Max(line => line.Length)).IsBetween(39, 40);
		// Every spot of the sheet a place can stand on has one: the window left none out.
		await Assert.That(drawing.Rooms.Count).IsEqualTo(space switch { "square" => 440, "hex" => 110, _ => 220 });
	}

	[Test]
	public async Task AnUnpaintedCentreIsStillMarked()
	{
		var drawing = Draw("square", 3, (2, 0), 9, 9, all: false);
		await Assert.That(drawing.Text().ToPlainText()).IsEqualTo("  2\n 1\n0 @");
		await Assert.That(drawing.Rooms.Single(room => room.Id == "1,1").Standing).IsEqualTo("#5");
		await Assert.That(Draw("square", 3, (90, 0), 9, 9).Text().ToPlainText()).IsEqualTo("@");
	}

	[Test]
	[Arguments("$", null, "Shop", "$")]
	[Arguments(null, null, "\U0001D4D0lpha", "\U0001D4D0")]
	[Arguments("界", null, "Bridge", "B")]
	[Arguments(null, "😀", "界", "S")]
	public async Task ATypeIsDrawnAsItsFirstCharacterOneColumnWide(string? character, string? icon, string label, string expected)
	{
		await Assert.That(DrawnType.Of(new("shop", label, null, icon) { Char = character }).Char).IsEqualTo(expected);
	}
}
