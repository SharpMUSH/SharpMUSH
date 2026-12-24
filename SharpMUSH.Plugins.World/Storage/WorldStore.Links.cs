using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Plugins.World.Common;

namespace SharpMUSH.Plugins.World.Storage;

/// <summary>
/// One way out of a place of a graph map, as <c>@world/link</c> made it.
/// </summary>
/// <param name="Names">Its names, as an exit's are given: <c>Old Road;road</c>. The first is shown; any of them walks it.</param>
/// <param name="X">The place it leads to.</param>
/// <param name="Edge">Open, a wall (kept, and refusing with its reason) or a lock.</param>
/// <param name="Reason">Why it refuses a mover; null when it does not say.</param>
/// <param name="Key">The key a locked way opens for, bound to objids as <c>@lock</c> stores one.</param>
public sealed record WorldLinkRecord(string Names, int X, int Y, int Z, WorldEdge Edge, string? Reason, string? Key)
{
	/// <summary>Its names, one by one.</summary>
	public IReadOnlyList<string> NameList => WorldLinks.Split(Names);

	/// <summary>The name a place knows it by: its first, in lower case, spaces as <c>_</c>.</summary>
	public string Way => WorldLinks.Key(NameList[0]);

	/// <summary>Whether <paramref name="name"/> is one of its names, keyed as its way is: any case, <c>_</c> for a space.</summary>
	public bool Answers(string name) =>
		NameList.Any(own => WorldLinks.Key(own) == WorldLinks.Key(name));
}

/// <summary>The names a graph map's ways are given by.</summary>
public static partial class WorldLinks
{
	/// <summary>The most characters one name of a way has.</summary>
	public const int MaxNameLength = 64;

	/// <summary>The most ways out of one place.</summary>
	public const int MaxWays = 64;

	[GeneratedRegex(@"\s+")]
	private static partial Regex Spaces();

	/// <summary>The names in <c>Old Road;road</c>, trimmed, the empty ones left out.</summary>
	public static IReadOnlyList<string> Split(string names) =>
		names.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

	/// <summary>A way by its first name: lower case, each run of spaces one <c>_</c>.</summary>
	public static string Key(string name) => Spaces().Replace(name.Trim().ToLowerInvariant(), "_");

	/// <summary>
	/// The names, joined as they are stored, when each is at most <see cref="MaxNameLength"/> characters and holds no
	/// <c>,</c>, <c>=</c>, <c>/</c> or <c>|</c>, and at least one is given; null otherwise.
	/// </summary>
	public static string? Normalize(string names)
	{
		var list = Split(names);
		if (list.Count == 0 || list.Any(name => name.Length > MaxNameLength || name.IndexOfAny([',', '=', '/', '|']) >= 0)) return null;
		return string.Join(";", list);
	}
}

/// <summary>What became of making a way.</summary>
public enum WorldLinking
{
	/// <summary>The way leads there now.</summary>
	Linked,

	/// <summary>The map is no stored map.</summary>
	NotAMap,

	/// <summary>A place it leads out of has as many ways as it may.</summary>
	TooMany,

	/// <summary>Another way out of a place it leads out of already goes by one of its names.</summary>
	NameTaken,
}

/// <summary>What became of removing a way.</summary>
public enum WorldUnlinking
{
	/// <summary>It is gone.</summary>
	Removed,

	/// <summary>No way out of the place goes by that name.</summary>
	NoWay,

	/// <summary>It is an ordinary way, which a reality has none of its own to remove for.</summary>
	Ordinary,

	/// <summary>The ordinary ways that would show again are more than the place may have, so it stays.</summary>
	TooMany,
}

/// <summary>
/// The ways of graph maps:
/// <list type="table">
///   <item><term><c>world.link</c></term><description><see cref="WorldGrid.PlaceKey"/> of the place a way leads out of, then the way's name → <see cref="WorldLinkRecord"/> JSON.</description></item>
/// </list>
/// </summary>
public sealed partial class WorldStore
{
	private readonly TableDef _links;

	private static byte[] LinkKey(WorldPlane plane, int x, int y, int z, string way) =>
		Keys.Concat(WorldGrid.PlaceKey(plane.Key, z, x, y), Encoding.UTF8.GetBytes(way));

	/// <summary>The ways out of the place at (x, y, z), by name; in a reality, its own in place of the ordinary ones of the same name.</summary>
	public IReadOnlyList<WorldLinkRecord> Links(WorldLand map, int x, int y, int z) => _store.Read(tx => LinksIn(tx, map, x, y, z));

	private List<WorldLinkRecord> LinksIn(ITx tx, WorldLand map, int x, int y, int z) =>
		[.. Laid(PlanesIn(tx, map).Select(plane => PlaneLinks(tx, plane, WorldGrid.PlaceKey(plane.Key, z, x, y)))).Select(entry => entry.Link)];

	/// <summary>The ways of a plane whose keys begin with <paramref name="prefix"/>, with the places they lead out of.</summary>
	private static IEnumerable<(WorldPosition From, WorldLinkRecord Link)> PlaneLinks(ITx tx, WorldPlane plane, byte[] prefix)
	{
		foreach (var (key, value) in tx.Range(plane.Links, prefix))
		{
			var (level, x, y) = WorldGrid.ReadPlaceKey(key, plane.Key.Length);
			if (JsonSerializer.Deserialize<WorldLinkRecord>(value, Json) is { } link) yield return (new WorldPosition(x, y, level), link);
		}
	}

	/// <summary>
	/// The ways of several planes, the ordinary one first: one of a reality hides the ordinary ways out of the same place
	/// that go by any of its names.
	/// </summary>
	private static IEnumerable<(WorldPosition From, WorldLinkRecord Link)> Laid(IEnumerable<IEnumerable<(WorldPosition From, WorldLinkRecord Link)>> planes)
	{
		var laid = new List<(WorldPosition From, WorldLinkRecord Link)>();
		foreach (var plane in planes)
		{
			if (laid.Count == 0)
			{
				laid.AddRange(plane);
				continue;
			}
			var own = plane.ToList();
			if (own.Count == 0) continue;
			var names = own.SelectMany(entry => entry.Link.NameList.Select(name => (entry.From, WorldLinks.Key(name)))).ToHashSet();
			laid.RemoveAll(entry => entry.Link.NameList.Any(name => names.Contains((entry.From, WorldLinks.Key(name)))));
			laid.AddRange(own);
			laid.Sort((a, b) => (a.From.Z, a.From.X, a.From.Y).CompareTo((b.From.Z, b.From.X, b.From.Y)) is var place and not 0
				? place
				: string.CompareOrdinal(a.Link.Way, b.Link.Way));
		}
		return laid;
	}

	/// <summary>The way out of (x, y, z) that <paramref name="name"/> names, by its way or any of its names; null for none.</summary>
	public WorldLinkRecord? Link(WorldLand map, int x, int y, int z, string name) => _store.Read(tx => LinkIn(tx, map, x, y, z, name));

	private WorldLinkRecord? LinkIn(ITx tx, WorldLand map, int x, int y, int z, string name)
	{
		var links = LinksIn(tx, map, x, y, z);
		return links.Find(link => link.Way == WorldLinks.Key(name)) ?? links.Find(link => link.Answers(name));
	}

	/// <summary>Every way of <paramref name="map"/>, with the place it leads out of.</summary>
	public IReadOnlyList<(WorldPosition From, WorldLinkRecord Link)> AllLinks(WorldLand map) => _store.Read(tx =>
		(IReadOnlyList<(WorldPosition, WorldLinkRecord)>)[.. Laid(PlanesIn(tx, map).Select(plane => PlaneLinks(tx, plane, plane.Key)))]);

	/// <summary>
	/// Makes the way <paramref name="names"/> out of <paramref name="from"/> to <paramref name="to"/>, and, given
	/// <paramref name="back"/>, the way back under those names. A way of the same name out of the same place is
	/// replaced, its lock and reason with it.
	/// </summary>
	public ValueTask<WorldLinking> LinkAsync(WorldLand map, (int X, int Y, int Z) from, (int X, int Y, int Z) to, string names, string? back) =>
		_store.WriteAsync(tx =>
		{
			if (StoreIn(tx, map) is not var (record, plane)) return WorldLinking.NotAMap;
			var there = new WorldLinkRecord(names, to.X, to.Y, to.Z, WorldEdge.Open, null, null);
			var home = back is null ? null : new WorldLinkRecord(back, from.X, from.Y, from.Z, WorldEdge.Open, null, null);
			if (Full(from, there) || (home is not null && Full(to, home))) return WorldLinking.TooMany;
			if (Taken(from, there) || (home is not null && Taken(to, home))) return WorldLinking.NameTaken;
			PutLink(tx, plane, from, there);
			if (home is not null) PutLink(tx, plane, to, home);
			return WorldLinking.Linked;

			// An ordinary way is one more in every reality that does not have its own in its place.
			bool Full((int X, int Y, int Z) at, WorldLinkRecord link) =>
				(map.Reality is null ? [map, .. record.Realities?.Select(own => new WorldLand(map.Map, own.Layer)) ?? []] : (WorldLand[])[map])
				.Any(land => Laid(PlanesIn(tx, land).Select(each => each.Key.AsSpan().SequenceEqual(plane.Key) && each.Links == plane.Links
					? Own(at).Where(way => way.Link.Way != link.Way).Append((new WorldPosition(at.X, at.Y, at.Z), link))
					: PlaneLinks(tx, each, WorldGrid.PlaceKey(each.Key, at.Z, at.X, at.Y)))).Count() > WorldLinks.MaxWays);

			// One name, one way out of a place: a way it would replace keeps none of its names. A reality's own way takes
			// the place of the ordinary ones that go by any of its names.
			bool Taken((int X, int Y, int Z) at, WorldLinkRecord link) =>
				Own(at).Any(way => way.Link.Way != link.Way && link.NameList.Any(way.Link.Answers));

			IEnumerable<(WorldPosition From, WorldLinkRecord Link)> Own((int X, int Y, int Z) at) =>
				PlaneLinks(tx, plane, WorldGrid.PlaceKey(plane.Key, at.Z, at.X, at.Y));
		});

	/// <summary>
	/// Opens, walls or locks the way out of (x, y, z) that <paramref name="name"/> names as it ordinarily is, with the reason
	/// and key it ordinarily has; one that only the reality of <paramref name="map"/> has is opened. False when there is no such way.
	/// </summary>
	public ValueTask<bool> ResetWayAsync(WorldLand map, int x, int y, int z, string name) => _store.WriteAsync(tx =>
	{
		if (LinkIn(tx, map, x, y, z, name) is not { } link) return false;
		if (PlanesIn(tx, map) is not [_, var plane] || !tx.TryGet(plane.Links, LinkKey(plane, x, y, z, link.Way), out _)) return true;
		var ordinary = link.NameList.Select(own => LinkIn(tx, map.Map, x, y, z, own)).FirstOrDefault(way => way is not null);
		var reset = link with { Edge = ordinary?.Edge ?? WorldEdge.Open, Reason = ordinary?.Reason, Key = ordinary?.Key };
		if (reset == ordinary) tx.Delete(plane.Links, LinkKey(plane, x, y, z, link.Way));
		else PutLink(tx, plane, (x, y, z), reset);
		return true;
	});

	private static void PutLink(ITx tx, WorldPlane plane, (int X, int Y, int Z) at, WorldLinkRecord link) =>
		tx.Put(plane.Links, LinkKey(plane, at.X, at.Y, at.Z, link.Way), JsonSerializer.SerializeToUtf8Bytes(link, Json));

	/// <summary>
	/// Removes the way out of (x, y, z) that <paramref name="name"/> names. Removing one a reality has of its own lets the
	/// ordinary ways it took the place of show again, unless those are more than a place may have.
	/// </summary>
	public ValueTask<WorldUnlinking> UnlinkAsync(WorldLand map, int x, int y, int z, string name) => _store.WriteAsync(tx =>
	{
		if (LinkIn(tx, map, x, y, z, name) is not { } link || PlanesIn(tx, map) is not { Count: > 0 } planes) return WorldUnlinking.NoWay;
		if ((map.Reality is not null && planes.Count < 2) || !tx.Delete(planes[^1].Links, LinkKey(planes[^1], x, y, z, link.Way))) return WorldUnlinking.Ordinary;
		if (map.Reality is null || LinksIn(tx, map, x, y, z).Count <= WorldLinks.MaxWays) return WorldUnlinking.Removed;
		PutLink(tx, planes[^1], (x, y, z), link);
		return WorldUnlinking.TooMany;
	});

	/// <summary>
	/// Changes the way out of (x, y, z) that <paramref name="name"/> names with <paramref name="change"/>. In a reality the
	/// changed way is its own. False when there is no such way.
	/// </summary>
	public ValueTask<bool> ChangeLinkAsync(WorldLand map, int x, int y, int z, string name, Func<WorldLinkRecord, WorldLinkRecord> change) =>
		_store.WriteAsync(tx =>
		{
			if (LinkIn(tx, map, x, y, z, name) is not { } link) return false;
			if (StoreIn(tx, map) is not var (_, plane)) return false;
			PutLink(tx, plane, (x, y, z), change(link));
			return true;
		});
}
