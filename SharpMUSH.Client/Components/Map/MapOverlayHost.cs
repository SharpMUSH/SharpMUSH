using System.Text;
using SharpMUSH.Client.Services.Play;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Play;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What the World map page does for an overlay that asks: each is the page's own handler, run on its renderer.</summary>
public sealed record MapOverlayActions(Func<int, int, int, int, int, Task<MapCellsDto?>> Read, Func<string, Task> ChooseRoom,
	Func<MapViewPlace, Task> ChoosePlace, Func<int, Task> ChooseLevel, Func<string, Task> ChooseReality, Func<Func<Task>, Task> Dispatch, Func<int, string> LevelName, Func<Task> ShowCredit);

/// <summary>
/// One overlay of the open map (the <c>engine/map-overlay</c> slot) and the page as it sees it. A map that is opened, or shown in
/// another reality, has a new one.
/// </summary>
public sealed class MapOverlayHost(MapOverlayDto overlay, MapOverlayActions actions, PlaySession play, IHttpClientFactory http)
	: IMapOverlayHost, IMapSolidsHost, IDisposable
{
	private readonly MapViewStates _states = new(actions.LevelName);
	private readonly ApplicationPlaySession _play = play.ForApplication(overlay.Key, overlay.Packages, actions.Dispatch);

	public MapOverlayDto Overlay => overlay;

	/// <summary>Whether it could not be loaded, or threw; it is then left out until the map is opened again.</summary>
	public bool Failed { get; set; }

	public MapViewState State => _states.State!;
	public event Action? Changed;
	public event Action<string>? Centring;
	public IPlaySession Play => _play;
	public object Bar { get; } = new();

	/// <summary>The walls and doors it asks for.</summary>
	public IReadOnlyList<MapSolid> Solids { get; private set; } = [];

	/// <summary><see cref="Solids"/> changed.</summary>
	public event Action? SolidsChanged;

	public void PutUp(IReadOnlyList<MapSolid> solids)
	{
		if (Solids.SequenceEqual(solids)) return;
		Solids = [.. solids];
		SolidsChanged?.Invoke();
	}

	/// <summary>The page shows this now.</summary>
	public void Tell(MapLayout layout, int level, string? room, (int X, int Y)? place, IReadOnlyList<MapStepDto>? route)
	{
		if (_states.Tell(layout, level, room, place, route)) Raise(() => Changed?.Invoke());
	}

	/// <summary>The page brought a room to the middle.</summary>
	public void Centre(string room) => Raise(() => Centring?.Invoke(room));

	/// <summary>Told what the overlay threw when the page told it something; the page goes on without it.</summary>
	public Action<Exception>? OnFailed { get; set; }

	private void Raise(Action tell)
	{
		try
		{
			tell();
		}
		catch (Exception error)
		{
			OnFailed?.Invoke(error);
		}
	}

	public Task<MapCellsDto?> ReadCellsAsync(int level, int left, int bottom, int right, int top) => actions.Read(level, left, bottom, right, top);
	public Task ChooseRoomAsync(string room) => actions.Dispatch(() => actions.ChooseRoom(room));
	public Task ChoosePlaceAsync(MapViewPlace place) => actions.Dispatch(() => actions.ChoosePlace(place));
	public Task ChooseLevelAsync(int level) => actions.Dispatch(() => actions.ChooseLevel(level));
	public Task ChooseRealityAsync(string reality) => actions.Dispatch(() => actions.ChooseReality(reality));
	public string? ToneToken(string? tone) => Scenes.PoseTypeStyle.ToneToken(tone);

	/// <summary>The map icons it has drawn, whose authors the page credits.</summary>
	public IReadOnlyCollection<string> Icons => _icons;
	private readonly HashSet<string> _icons = [];

	public string? IconSvg(string? icon)
	{
		if (MapLegendStyle.Svg(icon) is not { } svg) return null;
		if (_icons.Add(icon!)) _ = actions.Dispatch(actions.ShowCredit);
		return svg;
	}

	public async Task<MapOverlayAnswer> SendAsync(string method, string address, string? json = null)
	{
		var client = http.CreateClient("api");
		if (!IsOwnAddress(client.BaseAddress, address)) throw new ArgumentException("An overlay asks this server only, at an address that begins with api/.", nameof(address));
		using var request = new HttpRequestMessage(new HttpMethod(method), address);
		if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
		try
		{
			using var answer = await client.SendAsync(request);
			return new MapOverlayAnswer((int)answer.StatusCode, await answer.Content.ReadAsStringAsync());
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
		{
			return new MapOverlayAnswer(0, "");
		}
	}

	/// <summary>The request carries the reader's session, so it goes nowhere but the API, whatever <c>..</c> the address holds.</summary>
	private static bool IsOwnAddress(Uri? server, string address) =>
		server is not null && address.StartsWith("api/", StringComparison.Ordinal)
		&& Uri.TryCreate(server, address, out var asked) && asked.AbsoluteUri.StartsWith(new Uri(server, "api/").AbsoluteUri, StringComparison.Ordinal);

	public void Dispose() => _play.Dispose();
}
