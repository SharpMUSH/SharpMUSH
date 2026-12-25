using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>A change to a map of many rooms draws the rooms it touches, and no others.</summary>
public class MapRoomLayersTests : TrackingBunitContext
{
	public MapRoomLayersTests()
	{
		Services.AddMudServices().AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	/// <summary>Ten rows of ten rooms, each joined to the next in its row.</summary>
	private static readonly MapDto Town = new(new("#1", "Town", MapKinds.Coordinates, null), null,
		[.. from y in Enumerable.Range(0, 10) from x in Enumerable.Range(0, 10) select new MapRoomDto($"#{10 * y + x + 100}", $"Room {x} {y}", [x, y, 0], null) { Editable = true, Environment = "street" }],
		[.. from y in Enumerable.Range(0, 10) from x in Enumerable.Range(0, 9) select new MapExitDto($"#{10 * y + x + 300}", "east", ["e"], $"#{10 * y + x + 100}", $"#{10 * y + x + 101}", null)],
		null, Truncated: false)
	{ Legend = [new("street", "Street", "grey", null)] };

	private IRenderedComponent<MapCanvas> Draw() => Render<MapCanvas>(parameters => parameters.Add(canvas => canvas.Layout, new MapLayout(Town)).Add(canvas => canvas.Editing, true));

	private static void Show(IRenderedComponent<MapCanvas> cut, MapDto map) => cut.Render(parameters => parameters.Add(canvas => canvas.Layout, new MapLayout(map)));

	/// <summary>How often each layer that holds rooms was drawn: the boxes and the buttons, forty rooms to a layer.</summary>
	private static List<int> Drawn(IRenderedComponent<MapCanvas> cut) =>
		[.. cut.FindComponents<MapLayer>().Where(layer => layer.FindAll("[data-room], [data-room-id]").Count > 0).Select(layer => layer.RenderCount)];

	private static MapDto With(Func<MapRoomDto, MapRoomDto> change) => Town with { Rooms = [.. Town.Rooms.Select(change)] };

	[Test]
	public async Task RenamingARoomDrawsTheLayersItIsInAlone()
	{
		var cut = Draw();
		var before = Drawn(cut);

		Show(cut, With(room => room.Id == "#150" ? room with { Name = "Market" } : room));

		await Assert.That(before.Count).IsEqualTo(6).Because("a hundred rooms are three layers of boxes and three of buttons");
		await Assert.That(Drawn(cut).Zip(before).Count(layer => layer.First > layer.Second)).IsEqualTo(2);
		await Assert.That(cut.Find("[data-room-id='#150']").TextContent.Trim()).IsEqualTo("Market");
	}

	[Test]
	public async Task ARoomMovedPastTheEdgeMovesTheOthersWithoutDrawingThem()
	{
		var cut = Draw();
		var (before, neighbour, corner) = (Drawn(cut), cut.Find("[data-room-id='#101']").GetAttribute("style"), cut.Find(".map-rooms").GetAttribute("style"));

		Show(cut, With(room => room.Id == "#100" ? room with { Position = [-3, 0, 0] } : room));

		await Assert.That(Drawn(cut).Zip(before).Count(layer => layer.First > layer.Second)).IsEqualTo(2);
		await Assert.That(cut.Find("[data-room-id='#101']").GetAttribute("style")).IsEqualTo(neighbour);
		await Assert.That(cut.Find(".map-rooms").GetAttribute("style")).IsNotEqualTo(corner).Because("the drawing begins further west, and every button is placed from its corner");
	}

	[Test]
	public async Task ANewToneInTheLegendDrawsEveryRoom()
	{
		var cut = Draw();
		var before = Drawn(cut);

		Show(cut, Town with { Legend = [new("street", "Street", "gold", null)] });

		await Assert.That(Drawn(cut).Zip(before).All(layer => layer.First > layer.Second)).IsTrue();
	}

	[Test]
	public async Task AMapReadAgainWithNothingNewDrawsNoRoom()
	{
		var cut = Draw();
		var before = Drawn(cut);

		Show(cut, With(room => room with { }));

		await Assert.That(Drawn(cut)).IsEquivalentTo(before);
	}

	[Test]
	public async Task AnExitToAnotherMapShowsOnItsRoom()
	{
		var cut = Draw();

		Show(cut, Town with { Exits = [.. Town.Exits, new("#900", "Gate", [], "#120", null, new("#2", "Harbour", MapKinds.Coordinates, null))] });

		await Assert.That(cut.FindAll(".map-door")).Count().IsEqualTo(1);
	}
}
