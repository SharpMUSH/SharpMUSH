using Microsoft.Extensions.Localization;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The room chosen on the World map: its description, the way there from where the character stands, and going there.</summary>
public sealed class MapWay(WorldMapState map, WorldMapService game, GameCommandService commands, IAccountAuthState account, IStringLocalizer<SharedResource> loc)
{
	/// <summary>The way there; null while it is not known, or there is none.</summary>
	public MapRouteDto? Route { get; private set; }

	/// <summary>The game knows no way there.</summary>
	public bool NoRoute { get; private set; }

	public string? Description { get; private set; }

	/// <summary>The character is on the way.</summary>
	public bool Walking { get; private set; }

	/// <summary>Why the character did not get there.</summary>
	public string? Error { get; private set; }

	private int _routeAsked;

	/// <summary>
	/// Asks the server the way from where the character stands to room <paramref name="id"/>: it sees every map, so a
	/// route may start or pass through another one. A reply asked before another room, map or character was chosen is
	/// dropped.
	/// </summary>
	public async Task FindAsync(string id)
	{
		var asked = Forget();
		if (map.Layout?.Rooms.TryGetValue(id, out var room) != true || room!.Region) return;
		var description = LoadDescriptionAsync(id, asked);
		var result = await game.RouteAsync(id);
		await description;
		if (asked != _routeAsked) return;
		(Route, NoRoute) = result switch
		{
			MapRouteDto route => (route, false),
			ApiFailure failure => (null, failure.Status == System.Net.HttpStatusCode.NotFound),
		};
	}

	/// <summary>
	/// The room's description, evaluated for the character from the attribute <c>look</c> would show them (a reality
	/// layer's own, or DESCRIBE); null while asked, when it has none, or when the character may not read it. Asked with
	/// the route, so a stale reply is dropped too.
	/// </summary>
	private async Task LoadDescriptionAsync(string id, int asked)
	{
		if (await game.DescriptionAsync(id) is not MapDescriptionDto described || asked != _routeAsked) return;
		var result = await commands.EvaluateAsync($"u({id}/{described.Attribute})");
		if (asked != _routeAsked) return;
		Description = result is PortalCommandResponse { Result: { Length: > 0 } text } && !text.StartsWith("#-1", StringComparison.Ordinal)
			? text
			: null;
	}

	/// <summary>Clears the route on show, and makes any reply still on its way stale.</summary>
	public int Forget()
	{
		(Route, NoRoute, Error, Description) = (null, false, null, null);
		return ++_routeAsked;
	}

	/// <summary>
	/// Walks the route as the acting character, then reads the map again: they stand somewhere new, at the end of the
	/// route or at the exit that refused them. What a refusal said is shown under the route.
	/// </summary>
	public async Task WalkAsync(string command, string to)
	{
		if (account.ActiveCharacter is not { } acting || map.Id is null) return;
		(Walking, Error) = (true, null);
		try
		{
			var outcome = await commands.RunAsync(command, "loc(%#)", $"#{acting.DbrefNumber}:{acting.CreationTime}");
			var error = outcome switch
			{
				PortalCommandResponse { Result: { } arrived } when arrived == to => null,
				PortalCommandResponse refused => refused.Output.LastOrDefault() ?? loc["NavMapWalkStopped"].Value,
				ApiFailure failure => failure.Message,
			};
			var chosen = map.Selected;
			await map.LoadMapAsync();
			map.Selected = chosen;
			map.Pictures.Freshen();
			if (chosen is not null) await FindAsync(chosen);
			Error = error;
		}
		finally
		{
			Walking = false;
		}
	}

	/// <summary>
	/// Takes the acting character somewhere with <paramref name="command"/>, an <c>@tel</c>, then reads the map again,
	/// as a walk does. What a refusal said is shown under the button.
	/// </summary>
	public async Task TeleportAsync(string command)
	{
		if (map.CharacterId is not { } character || map.Id is null) return;
		(Walking, Error) = (true, null);
		try
		{
			var from = map.Here?.Room;
			var outcome = await commands.RunAsync(command, "loc(%#)", character);
			var error = outcome switch
			{
				PortalCommandResponse { Result: { } arrived } when arrived != from => null,
				PortalCommandResponse refused => refused.Output.LastOrDefault() ?? loc["NavMapWalkStopped"].Value,
				ApiFailure failure => failure.Message,
			};
			var (selected, place) = (map.Selected, map.Place);
			await map.LoadHereAsync();
			await map.LoadMapAsync();
			// A refusal is read where it was asked for; once there, the map opens on where they now stand.
			if (error is not null) (map.Selected, map.Place) = (selected, place);
			map.Pictures.Freshen();
			Error = error;
		}
		finally
		{
			Walking = false;
		}
	}
}
