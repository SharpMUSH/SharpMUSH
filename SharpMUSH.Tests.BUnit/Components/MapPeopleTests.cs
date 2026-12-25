using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Resources;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>The people and the signs drawn over a map's rooms.</summary>
public class MapPeopleTests : TrackingBunitContext
{
	private static readonly MapSummaryDto Harbour = new("#50", "Harbour", MapKinds.Coordinates, null);

	/// <summary>A quay with a yard beside it, joined to it, and a lighthouse nine cells away.</summary>
	private static readonly MapDto Map = new(Harbour, null,
		[new("#10", "Quay", [0, 0, 0], null), new("#11", "Yard", [1, 0, 0], null), new("#12", "Lighthouse", [9, 0, 0], null)],
		[new("#30", "East", ["e"], "#10", "#11", null)], "#10", Truncated: false);

	private static readonly MapPersonDto You = new("#5:1", "Sailor") { You = true };
	private static readonly MapPersonDto Ada = new("#7:1", "Ada");

	public MapPeopleTests()
	{
		Services.AddMudServices().AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static MapPresence Now(params MapRoomNowDto[] rooms) => MapPresence.Of(new MapNowDto("#10", rooms));

	private static MapPresence In(string room, params MapPersonDto[] people) => Now(new MapRoomNowDto(room, people, []));

	private IRenderedComponent<MapCanvas> Draw(MapPresence? now, double zoom = 1, bool editing = false, MapDto? map = null) => Render<MapCanvas>(parameters => parameters
		.Add(canvas => canvas.Layout, new MapLayout(map ?? Map)).Add(canvas => canvas.Zoom, zoom).Add(canvas => canvas.Editing, editing).Add(canvas => canvas.Presence, now));

	private static string Key(IRenderedComponent<MapCanvas> cut) => cut.FindComponent<MapPeople>().Instance.Figures.Single().Key;

	[Test]
	public async Task ANeighbourIsWalkedToAndAFarRoomIsNot()
	{
		var cut = Draw(In("#10", Ada));
		var key = Key(cut);

		cut.Render(parameters => parameters.Add(canvas => canvas.Presence, In("#11", Ada)));
		await Assert.That(Key(cut)).IsEqualTo(key).Because("an exit leads there");
		await Assert.That(cut.FindAll(".map-people--still")).IsEmpty();

		cut.Render(parameters => parameters.Add(canvas => canvas.Presence, In("#12", Ada)));
		await Assert.That(Key(cut)).IsNotEqualTo(key).Because("nobody walks nine cells at once");
	}

	[Test]
	public async Task ZoomingMovesNobody()
	{
		var cut = Draw(In("#10", Ada));
		cut.Render(parameters => parameters.Add(canvas => canvas.Presence, In("#11", Ada)));

		cut.Render(parameters => parameters.Add(canvas => canvas.Zoom, 1.25));

		await Assert.That(cut.FindAll(".map-people--still")).Count().IsEqualTo(1).Because("the figures go with the drawing");
	}

	[Test]
	public async Task TheReaderIsTheMarkerAndNotAFigure()
	{
		var cut = Draw(In("#10", Ada, You));

		await Assert.That(cut.FindAll(".map-person-name").Select(name => name.TextContent)).IsEquivalentTo(["Ada"]);
		await Assert.That(cut.FindAll(".map-marker")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll(".map-room-count")).IsEmpty();
	}

	[Test]
	public async Task ACrowdIsShownAsAFewAndANumber()
	{
		var cut = Draw(In("#11", [.. Enumerable.Range(1, 7).Select(at => new MapPersonDto($"#7{at}:1", $"Sailor {at}"))]));

		var drawn = cut.FindAll(".map-person:not(.map-person--more)").Count;
		await Assert.That(drawn).IsGreaterThan(1);
		await Assert.That(cut.Find(".map-person--more").TextContent).IsEqualTo($"+{7 - drawn}");
		await Assert.That(cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Yard")).GetAttribute("aria-label")).Contains("NavMapPeopleCount(7)");
	}

	[Test]
	[Arguments(0.3, false)]
	[Arguments(1, true)]
	public async Task SmallRoomsAndTheEditorShowANumber(double zoom, bool editing)
	{
		var cut = Draw(In("#11", Ada, new MapPersonDto("#8:1", "Bram") { Faded = true }), zoom, editing);

		await Assert.That(cut.FindAll(".map-person")).IsEmpty();
		await Assert.That(cut.Find(".map-room-count--present").TextContent.Trim()).IsEqualTo("1");
		await Assert.That(cut.Find(".map-room-count--faded").TextContent.Trim()).IsEqualTo("1");
	}

	[Test]
	public async Task ARoomHasItsOwnSignThenThoseOfPackages()
	{
		var map = Map with { Rooms = [Map.Rooms[0], Map.Rooms[1] with { Marks = [new("Bakery") { Icon = "food", Tone = "green" }, new("Old") { Package = "scene-map" }] }, Map.Rooms[2]] };
		var cut = Draw(Now(new MapRoomNowDto("#11", [], [new("Regatta") { Package = "scene-map" }])), map: map);

		await Assert.That(cut.FindComponent<MapPeople>().Instance.Signs.Select(sign => sign.Mark?.Label)).IsEquivalentTo(["Bakery", "Regatta"]);
		var yard = cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Yard"));
		await Assert.That(yard.GetAttribute("aria-label")).IsEqualTo("Yard, Bakery, Regatta");
		await Assert.That(yard.GetAttribute("title")).IsEqualTo("Yard\nBakery\nRegatta");
		await Assert.That(cut.FindAll(".map-sign svg path")).IsNotEmpty().Because("a sign that names no icon is a signpost");
	}
}
