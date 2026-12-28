using System.Diagnostics.CodeAnalysis;
using SharpMUSH.Library.API;

namespace SharpMUSH.Library.Models.Portal.Maps;

/// <summary>
/// A way of drawing the World map that a plugin adds to <c>/map</c>, beside the portal's own flat map. The plugin's
/// entry type gives it through <c>IMapViewSource</c>, the interface of the <c>engine/map-view</c> slot, and the page
/// draws <paramref name="ComponentType"/> with the open map as its <see cref="IMapViewHost"/>.
/// </summary>
/// <param name="Key">The view's name within its plugin, in lower case (<c>layers</c>): what the portal remembers a reader's choice by.</param>
/// <param name="Label">What the view's button says.</param>
/// <param name="Assembly">The file name of the plugin's assembly holding the component, <c>MyPlugin.dll</c>.</param>
/// <param name="ComponentType">
/// The full name of the Blazor component that draws the view. It declares
/// <c>[Parameter] public IMapViewHost Host { get; set; }</c>.
/// </param>
public sealed record MapView(string Key, string Label, string Assembly, string ComponentType)
{
	/// <summary>
	/// Whether it has room for what other plugins draw over the map (<see cref="MapOverlay"/>). Its host is then an
	/// <see cref="IMapOverlaidHost"/>, which says how to show it. The page offers no overlay over any other view.
	/// </summary>
	public bool Overlays { get; init; }
}

/// <summary>A place of a stored map: a cell and its level.</summary>
public readonly record struct MapViewPlace(int X, int Y, int Level);

/// <summary>
/// A room or region where the World map draws it, in drawing units: a cell is <see cref="Cell"/> wide, x grows to the
/// east and y to the south. On a picture map the units are the picture's pixels.
/// </summary>
/// <param name="Room">The room as the server sent it.</param>
/// <param name="X">The west edge of its box.</param>
/// <param name="Y">The north edge of its box.</param>
/// <param name="Region">A map inside this one rather than a room; choosing it opens that map.</param>
/// <param name="Placed">Whether the map says where it is. One it does not place stands in a row south of its level.</param>
public sealed record MapViewRoom(MapRoomDto Room, double X, double Y, double Width, double Height, int Level, bool Region, bool Placed)
{
	/// <summary>
	/// The side of a square cell, and the width of a flat-topped hexagon, in drawing units. The square cell at x, y is
	/// centred at <c>((x + ½)·96, -(y + ½)·96)</c>, a flat-topped hexagon at <c>(72·x, -(y + x/2)·√3·48)</c> and a
	/// pointy-topped one at <c>(√3·48·(x + y/2), -72·y)</c>.
	/// </summary>
	public const double Cell = 96;
}

/// <summary>
/// The World map page as a plugin's view sees it: the map that is open, what is chosen on it, and the way to choose
/// something else. The page keeps the map list, the legend, the panels beside the map and builder mode, so a view only
/// draws. Its members never change; a later capability is a new interface the host also implements.
/// </summary>
public interface IMapViewHost
{
	/// <summary>The open map and what is chosen on it, as they are now.</summary>
	MapViewState State { get; }

	/// <summary><see cref="State"/> changed: another map, room, place, level or route.</summary>
	event Action? Changed;

	/// <summary>The page asks for a room to be brought to the middle of the view, by dbref.</summary>
	event Action<string>? Centring;

	/// <summary>
	/// The places of a stored map in a window of one level, both corners included; at most
	/// <see cref="MapCellsDto.MaxCells"/> cells. Null when they could not be read.
	/// </summary>
	Task<MapCellsDto?> ReadCellsAsync(int level, int left, int bottom, int right, int top);

	/// <summary>Chooses a room, as a click on the flat map does: its panel opens and the way there is asked for. A region opens.</summary>
	Task ChooseRoomAsync(string room);

	/// <summary>Chooses a place, whose panel opens.</summary>
	Task ChoosePlaceAsync(MapViewPlace place);

	/// <summary>Brings a level to the front.</summary>
	Task ChooseLevelAsync(int level);

	/// <summary>The portal's custom property for a <c>tone()</c> colour's name (<c>--hue-green</c>), or null when it has none.</summary>
	string? ToneToken(string? tone);

	/// <summary>The SVG markup of a map icon's name, drawn in a 24-unit square, or null when it names none.</summary>
	string? IconSvg(string? icon);
}

/// <summary>
/// The tile pictures of the open map, for a view that draws them. The page's <see cref="IMapViewHost"/> implements it too:
/// a view asks with <c>Host is IMapPicturesHost pictures</c>.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IMapPicturesHost
{
	/// <summary>
	/// The pictures of the ground over a window of one level, both corners included, with what stands on it listed apart, in
	/// the size nearest to <paramref name="detail"/> pixels for a place. Null when the map has no tile set, or they could
	/// not be read.
	/// </summary>
	Task<MapViewPictures?> ReadPicturesAsync(int level, int left, int bottom, int right, int top, int detail);

	/// <summary>
	/// The address of the script module that puts pictures into a palette's colours and light for a WebGL 2 view of its own
	/// (<c>js/map/view.js</c>, which says how).
	/// </summary>
	string PicturesScript { get; }
}

/// <summary>
/// What other plugins draw over the open map, for a view that shows it (<see cref="MapView.Overlays"/>): a view asks with
/// <c>Host is IMapOverlaidHost overlaid</c>.
///
/// <para>The view puts <c>&lt;SectionOutlet SectionId="overlaid.Overlays" /&gt;</c> in an element with the attribute <c>data-map-plane</c>, whose
/// parent is the part of the page that shows the map. That element is the ground of the level on show: its <c>--map-left</c>, <c>--map-top</c>
/// and <c>--map-unit</c> say where a point is on it, as on the flat map, and its CSS transform puts the ground where the view draws it.
/// A view that looks at the map from the side also gives it:</para>
/// <list type="bullet">
///   <item><c>--map-stand</c>: the transform that turns something on the ground up to face the reader.</item>
///   <item><c>--map-near</c>: how many of its pixels one pixel of the screen is, at the middle of the view.</item>
/// </list>
/// <para>and to each element in it with <c>data-map-x</c> and <c>data-map-y</c>, which are where it stands, <c>--map-lift</c>, how high over the
/// plane the ground is there, and the attribute <c>data-map-behind</c> while something solid is in front of it.</para>
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public interface IMapOverlaidHost
{
	/// <summary>The <c>SectionId</c> of what is drawn over the map.</summary>
	object Overlays { get; }

	/// <summary>The walls and doors the overlays ask the view to put up besides those of the map (<see cref="IMapSolidsHost"/>).</summary>
	IReadOnlyList<MapSolid> Solids { get; }

	/// <summary><see cref="Solids"/> changed.</summary>
	event Action? SolidsChanged;
}

/// <summary>
/// Something solid on the edge between two places, which a view that looks at the map from the side puts up. It takes the place of a wall the map has there.
/// </summary>
/// <param name="X">The first place.</param>
/// <param name="Y">The first place.</param>
/// <param name="Dx">How far east of it the second is.</param>
/// <param name="Dy">How far north of it the second is.</param>
/// <param name="Level">The level both are on.</param>
/// <param name="Kind">What it is.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapSolid(int X, int Y, int Dx, int Dy, int Level, MapSolidKind Kind);

[Experimental(PluginContractDiagnostics.Maps)]
public enum MapSolidKind
{
	/// <summary>A wall like the map's own.</summary>
	Wall,

	/// <summary>A door that is shut.</summary>
	Door,

	/// <summary>A door that stands open.</summary>
	OpenDoor,
}

/// <summary>Pictures and where they go, in the drawing units of <see cref="MapViewRoom"/>.</summary>
/// <param name="Pictures">The pictures, their addresses ready for the browser to ask for.</param>
/// <param name="X">How far east the left edge of picture 0, 0 is.</param>
/// <param name="Y">How far south its top edge is.</param>
/// <param name="Across">How many units one of their pixels is wide.</param>
/// <param name="Down">How many units one of their pixels is high.</param>
[Experimental(PluginContractDiagnostics.Maps)]
public sealed record MapViewPictures(MapPicturesDto Pictures, double X, double Y, double Across, double Down);

/// <summary>What the World map page is showing.</summary>
/// <param name="Map">The map, with only what its reader may see.</param>
/// <param name="Rooms">Every room and region of it, where the page places them: a compass map's by its exits.</param>
/// <param name="Levels">The levels that hold a room or a place, lowest first, and what each is called.</param>
/// <param name="Level">The level on show.</param>
/// <param name="Room">The chosen room's dbref, or null.</param>
/// <param name="Place">The chosen place, or null.</param>
/// <param name="Route">The way to the chosen room, when one was asked for and found.</param>
public sealed record MapViewState(MapDto Map, IReadOnlyList<MapViewRoom> Rooms, IReadOnlyList<MapViewLevel> Levels, int Level,
	string? Room, MapViewPlace? Place, IReadOnlyList<MapStepDto> Route)
{
	/// <summary>
	/// The exits, by dbref, that lead another way on the drawing than their name says, because a compass map's exits
	/// contradict each other. The flat map bends them clear of the rooms between.
	/// </summary>
	public IReadOnlySet<string> Strays { get; init; } = new HashSet<string>();
}

/// <summary>A level of a map and its name in the reader's language.</summary>
public sealed record MapViewLevel(int Level, string Name);
