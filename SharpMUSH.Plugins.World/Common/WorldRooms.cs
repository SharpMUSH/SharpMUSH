using Mediator;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Common;

/// <summary>
/// The rooms that stand on a stored map's places. A place with no room of its own is lent one when someone goes
/// there: a spare room when there is one, else a new one. A lent room that has held nothing for
/// <see cref="Grace"/> goes back and waits as a spare for any map; spares past <see cref="SpareKeep"/>, or waiting
/// longer than <see cref="SpareMaxIdle"/>, are destroyed the ordinary way. Rooms are never destroyed in between,
/// so the recover list and the dbref allocator see a lent room only once it is no longer wanted.
/// </summary>
public sealed class WorldRooms(
	IMediator mediator,
	WorldStore store,
	IAttributeService attributes,
	IRealityLayers realities,
	IObjectDestructionService destruction,
	IEnumerable<IFreedObjectCleanup> cleanups,
	TimeProvider time)
{
	/// <summary>The attribute every room standing on a place holds: the place's id.</summary>
	public const string PlaceAttribute = "MAP`PLACE";

	/// <summary>The attribute on a map naming the parent of the rooms it is lent.</summary>
	public const string CellParentAttribute = "MAP`CELLPARENT";

	/// <summary>The attribute on an exit of a map that names the way it walks, from whichever place its user is on.</summary>
	public const string WayAttribute = "MAP`WAY";

	/// <summary>The name a spare room waits under.</summary>
	public const string SpareName = "Spare room";

	/// <summary>How long a lent room stays empty before it goes back.</summary>
	public static readonly TimeSpan Grace = TimeSpan.FromMinutes(5);

	/// <summary>How many spare rooms wait at most.</summary>
	public const int SpareKeep = 50;

	/// <summary>How long a spare room waits at most.</summary>
	public static readonly TimeSpan SpareMaxIdle = TimeSpan.FromDays(7);

	/// <summary>Held by the sweep that is running: the background one and <c>@world/sweep</c> take turns.</summary>
	private readonly SemaphoreSlim _sweeping = new(1, 1);

	private static readonly string[] PlacePath = PlaceAttribute.Split('`');
	private static readonly string[] WayPath = WayAttribute.Split('`');

	/// <summary>
	/// The room standing at <paramref name="at"/> on <paramref name="map"/>: the one placed or lent there, else one
	/// lent there now, which people perceive in the realities the place is in. An error when nothing is painted there in any
	/// reality.
	/// </summary>
	public async ValueTask<Result<DBRef>> RoomAsync(AnySharpObject map, WorldMapRecord record, WorldPosition at)
	{
		var dbref = map.Object().DBRef;
		await WaysAsync(map);
		WorldLand[] lands = [.. new WorldLand[] { dbref }.Concat((record.Realities ?? []).Select(own => new WorldLand(dbref, own.Layer)))
			.Where(land => store.Cell(land, at.X, at.Y, at.Z).Terrain != 0)];
		// A place that only some realities have gets a room in those alone: to anyone else it would tell of them.
		string[]? among = lands is [{ Reality: not null }, ..] ? [.. lands.Select(land => land.Reality!)] : null;
		if (await StandingAsync(dbref, at) is { } standing)
		{
			// Once its place is erased, nothing says which realities the room belongs in: it stays in those it has.
			if (lands.Length > 0 && store.Room(standing) is { Permanent: false }) await realities.TransmitAsAsync(standing, dbref, among);
			return standing;
		}
		var land = lands.FirstOrDefault(new WorldLand(dbref));
		if (await NameAsync(store, new WorldLegend(attributes, map, land.Reality), land, at) is not { } name)
			return new Error<string>("#-1 NOTHING THERE");

		var owner = await map.Object().Owner.WithCancellation(CancellationToken.None);
		var room = await SpareAsync(owner.Object.DBRef) ?? await mediator.Send(new CreateRoomCommand(name, owner));
		if (await store.LendAsync(dbref, at.X, at.Y, at.Z, room) is not { } lent) return new Error<string>("#-1 NOT A WORLD MAP");
		if (lent.Number != room.Number)
		{
			// Someone else lent the place a room first: this one waits for the next.
			await store.AddSpareAsync(room, owner.Object.DBRef, time.GetUtcNow().ToUnixTimeMilliseconds());
			return lent;
		}

		// First of all, so that a spare room still in the realities of its last place never shows this one's name in them.
		await realities.TransmitAsAsync(room, dbref, among);
		if (await mediator.Send(new GetObjectNodeQuery(room)) is not AnySharpObject lentRoom)
			return new Error<string>("#-1 NOTHING THERE");
		await mediator.Send(new SetNameCommand(lentRoom, MarkupText.Plain(name)));
		await mediator.Send(new SetObjectZoneCommand(lentRoom, map));
		await mediator.Send(await CellParentAsync(map) is { } parent
			? new SetObjectParentCommand(lentRoom, parent)
			: new UnsetObjectParentCommand(lentRoom));
		if (await mediator.Send(new GetObjectFlagQuery("FLOATING")) is { } floating)
			await mediator.Send(new SetObjectFlagCommand(lentRoom, floating));
		await MarkAsync(lentRoom, owner, map, at);
		return room;
	}

	/// <summary>What a room lent to a place is called: the place's name, or its terrain's label and where it is. Null when nothing is there.</summary>
	public static async ValueTask<string?> NameAsync(WorldStore store, WorldLegend legend, WorldLand land, WorldPosition at) =>
		store.Map(land)?.Type(store.Cell(land, at.X, at.Y, at.Z).Terrain) is not { } type ? null
		: store.Place(land, at.X, at.Y, at.Z)?.Name ?? $"{(await legend.TerrainAsync(type)).Label} ({at})";

	/// <summary>Everyone on the map uses the same exits for its ways, so those are in the realities the map is in.</summary>
	private async ValueTask WaysAsync(AnySharpObject map)
	{
		if (!map.IsRoom) return;
		var dbref = map.Object().DBRef;
		await foreach (var exit in mediator.CreateStream(new GetExitsQuery(dbref)))
			if (await mediator.CreateStream(new GetAttributeQuery(exit.Object.DBRef, WayPath)).AnyAsync())
				await realities.TransmitAsAsync(exit.Object.DBRef, dbref);
	}

	/// <summary>The room standing at <paramref name="at"/>, when it still exists; a record for one that does not is dropped.</summary>
	public async ValueTask<DBRef?> StandingAsync(DBRef map, WorldPosition at)
	{
		if (store.StandingAt(map, at.X, at.Y, at.Z) is not { } standing) return null;
		if (await mediator.Send(new GetObjectNodeQuery(standing)) is AnySharpObject) return standing;
		await store.UnstandAsync(standing, release: false);
		return null;
	}

	/// <summary>Writes the place's id on a room standing on it.</summary>
	public async ValueTask MarkAsync(AnySharpObject room, SharpPlayer owner, AnySharpObject map, WorldPosition at) =>
		await mediator.Send(new SetAttributeCommand(room.Object().DBRef, PlacePath,
			MarkupText.Plain(WorldPlaceId.Of(map.Object().DBRef, at.X, at.Y, at.Z)), owner));

	/// <summary>
	/// Writes the new place's id on each room whose place moved. A lent room called after where its place was is called after where it is.
	/// </summary>
	public async ValueTask MovedAsync(AnySharpObject map, IReadOnlyList<(DBRef Room, WorldPosition From, WorldPosition To)> rooms)
	{
		foreach (var (dbref, from, to) in rooms)
		{
			if (await mediator.Send(new GetObjectNodeQuery(dbref)) is not AnySharpObject room) continue;
			await MarkAsync(room, await room.Object().Owner.WithCancellation(CancellationToken.None), map, to);
			if (store.Room(dbref) is { Permanent: false } && room.Object().Name is var name && name.EndsWith(Where(from), StringComparison.Ordinal))
				await mediator.Send(new SetNameCommand(room, MarkupText.Plain($"{name[..^Where(from).Length]}{Where(to)}")));
		}

		static string Where(WorldPosition at) => $" ({at})";
	}

	/// <summary>Takes the place's id off a room that no longer stands on it.</summary>
	public async ValueTask UnmarkAsync(DBRef room) => await mediator.Send(new ClearAttributeCommand(room, PlacePath));

	/// <summary>
	/// A spare room of <paramref name="owner"/>'s that still exists, taken off the list; null when there is none. A spare
	/// keeps whatever was put on it, so it is lent again only to its owner's maps, never handed to another player.
	/// </summary>
	private async ValueTask<DBRef?> SpareAsync(DBRef owner)
	{
		while (await store.TakeSpareAsync(owner) is { } spare)
		{
			if (await mediator.Send(new GetObjectNodeQuery(spare)) is AnySharpObject and { IsRoom: true }) return spare;
		}
		return null;
	}

	private async ValueTask<AnySharpObject?> CellParentAsync(AnySharpObject map) =>
		await attributes.GetAttributeAsync(map, map, CellParentAttribute, IAttributeService.AttributeMode.Read, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
		&& DBRef.TryParse(chain[^1].Value.ToPlainText().Trim(), out var parentRef)
		&& parentRef is { } found
		&& await mediator.Send(new GetObjectNodeQuery(found)) is AnySharpObject parent
			? parent
			: null;

	/// <summary>
	/// One pass over the rooms: a lent room empty for <paramref name="grace"/> (<see cref="Grace"/> unless given) goes
	/// back, a room let go is tidied, and spares past what is kept are destroyed. With no grace, a room goes back as
	/// soon as it is empty. Answers how many rooms went back and how many spares were destroyed. A pass waits for the
	/// one before it to end. Places are lent rooms meanwhile, so each room is changed only while its record is still the one listed.
	/// </summary>
	public async ValueTask<(int Returned, int Destroyed)> SweepAsync(IMUSHCodeParser parser, TimeSpan? grace = null,
		CancellationToken cancellationToken = default)
	{
		await _sweeping.WaitAsync(cancellationToken);
		try
		{
			return await SweepOnceAsync(parser, grace, cancellationToken);
		}
		finally
		{
			_sweeping.Release();
		}
	}

	private async ValueTask<(int Returned, int Destroyed)> SweepOnceAsync(IMUSHCodeParser parser, TimeSpan? grace,
		CancellationToken cancellationToken)
	{
		var now = time.GetUtcNow().ToUnixTimeMilliseconds();
		var wait = (long)(grace ?? Grace).TotalMilliseconds;
		var returned = 0;
		foreach (var (room, record) in store.Rooms())
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (await mediator.Send(new GetObjectNodeQuery(room), cancellationToken) is not AnySharpObject)
			{
				await store.UnstandAsync(room, release: false);
				continue;
			}
			if (record.Permanent) continue;
			if (await HoldsAnythingAsync(room, cancellationToken))
			{
				if (record.EmptySince is not null) await store.SetEmptySinceAsync(room, null);
				continue;
			}
			if ((record.EmptySince ?? (wait == 0 ? now : null)) is not { } since) await store.SetEmptySinceAsync(room, now);
			else if (now - since >= wait && await store.GiveBackAsync(room, record)) returned++;
		}

		foreach (var (room, release) in store.Releases())
		{
			cancellationToken.ThrowIfCancellationRequested();
			// A lent room let go while it holds anyone, as when its map is destroyed, waits until it is empty.
			if (release.Lent && await HoldsAnythingAsync(room, cancellationToken)) continue;
			if (store.Release(room) != release) continue;
			await store.FinishReleaseAsync(room, release, await TidyAsync(room, release.Lent, cancellationToken), now);
		}

		var destroyed = 0;
		foreach (var (room, spare) in Surplus(store.Spares(), now))
		{
			cancellationToken.ThrowIfCancellationRequested();
			// Destroying one takes a while, and meanwhile a later one may have been lent to a place.
			if (!await store.ClaimSpareAsync(room, spare)) continue;
			if (await mediator.Send(new GetObjectNodeQuery(room), cancellationToken) is AnySharpObject gone
				&& await destruction.FreeObjectAsync(parser, gone, cancellationToken))
				destroyed++;
		}
		return (returned, destroyed);
	}

	/// <summary>
	/// The spares to destroy, from <paramref name="spares"/> listed longest waiting first: those past the newest
	/// <see cref="SpareKeep"/>, and any that waited <see cref="SpareMaxIdle"/>.
	/// </summary>
	public static IReadOnlyList<(DBRef Room, WorldSpareRecord Record)> Surplus(IReadOnlyList<(DBRef Room, WorldSpareRecord Record)> spares, long now) =>
	[
		.. spares
			.Where((spare, index) => spares.Count - index > SpareKeep || now - spare.Record.Since >= (long)SpareMaxIdle.TotalMilliseconds),
	];

	/// <summary>Whether <paramref name="room"/> holds anyone or anything.</summary>
	public async ValueTask<bool> HoldsAnythingAsync(DBRef room, CancellationToken cancellationToken = default)
	{
		await foreach (var _ in mediator.CreateStream(new GetContentsQuery(room), cancellationToken)) return true;
		return false;
	}

	/// <summary>
	/// A room let go of its place: its id comes off and, when it was lent, it is made spare: renamed, out of the map's
	/// zone and parent, and let go by everything that keeps rooms by number (a scene held there), as if freed. Answers
	/// its owner when it is to wait as a spare, else null.
	/// </summary>
	private async ValueTask<DBRef?> TidyAsync(DBRef room, bool lent, CancellationToken cancellationToken)
	{
		if (await mediator.Send(new GetObjectNodeQuery(room), cancellationToken) is not AnySharpObject found) return null;
		await UnmarkAsync(room);
		if (!lent || !found.IsRoom) return null;
		await mediator.Send(new SetNameCommand(found, MarkupText.Plain(SpareName)), cancellationToken);
		await mediator.Send(new UnsetObjectZoneCommand(found), cancellationToken);
		await mediator.Send(new UnsetObjectParentCommand(found), cancellationToken);
		foreach (var cleanup in cleanups.Where(cleanup => cleanup is not WorldStore))
		{
			await cleanup.ObjectsFreedAsync([room], cancellationToken);
		}
		return (await found.Object().Owner.WithCancellation(cancellationToken)).Object.DBRef;
	}
}
