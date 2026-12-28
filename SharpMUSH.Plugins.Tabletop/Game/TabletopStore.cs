using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// The tabletops, in the plugin's own table <c>tabletop.game</c> (number → <see cref="TabletopGame"/> JSON), and in memory, where every
/// read goes. A change is written before anyone sees it.
/// </summary>
public sealed class TabletopStore : IFreedObjectCleanup
{
	/// <summary>Leaves out nulls only: a setting such as sight begins as something else than its type's default, so "off" and 0 must be written.</summary>
	private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	private readonly ILightningStorageAccessor _store;
	private readonly TableDef _table;
	private readonly ConcurrentDictionary<int, TabletopGame> _games;
	private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
	private int _numbered;

	public TabletopStore(ILightningStorageAccessor store)
	{
		_store = store;
		_table = store.OpenTable("tabletop.game", duplicates: false);
		_games = new(store.Read(tx => tx.Range(_table, [])
			.Select(entry => JsonSerializer.Deserialize<TabletopGame>(entry.Value, Json))
			.OfType<TabletopGame>()
			.ToDictionary(game => int.Parse(game.Id, CultureInfo.InvariantCulture))));
		_numbered = _games.IsEmpty ? 0 : _games.Keys.Max();
	}

	public TabletopGame? Get(string id) => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? _games.GetValueOrDefault(number) : null;

	/// <summary>Every tabletop, the newest first.</summary>
	public IEnumerable<TabletopGame> All() => _games.OrderByDescending(entry => entry.Key).Select(entry => entry.Value);

	public string NewId() => Interlocked.Increment(ref _numbered).ToString(CultureInfo.InvariantCulture);

	/// <summary>Waits for every other change to a tabletop, and keeps them waiting until what this answers is disposed.</summary>
	public async ValueTask<IDisposable> HoldAsync(string id)
	{
		var gate = _gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
		await gate.WaitAsync();
		return new Hold(gate);
	}

	private sealed class Hold(SemaphoreSlim gate) : IDisposable
	{
		public void Dispose() => gate.Release();
	}

	public async ValueTask PutAsync(TabletopGame game)
	{
		var bytes = JsonSerializer.SerializeToUtf8Bytes(game, Json);
		await _store.WriteAsync(tx =>
		{
			tx.Put(_table, Keys.Str(game.Id), bytes);
			return true;
		});
		_games[int.Parse(game.Id, CultureInfo.InvariantCulture)] = game;
	}

	public async ValueTask RemoveAsync(string id)
	{
		await _store.WriteAsync(tx => tx.Delete(_table, Keys.Str(id)));
		_games.TryRemove(int.Parse(id, CultureInfo.InvariantCulture), out _);
		// Whoever waits still finds the tabletop gone: its number is not given again.
		_gates.TryRemove(id, out _);
	}

	/// <summary>A tabletop goes with its map. A token of a character who is gone stays, and the storyteller plays it.</summary>
	public async ValueTask ObjectsFreedAsync(IReadOnlyCollection<DBRef> objids, CancellationToken cancellationToken = default)
	{
		var gone = objids.Select(objid => objid.ToString()).ToHashSet();
		foreach (var id in All().Where(IsAbout).Select(game => game.Id).ToList())
		{
			using var hold = await HoldAsync(id);
			if (Get(id) is not { } game) continue;
			if (gone.Contains(game.Map)) await RemoveAsync(game.Id);
			else if (IsAbout(game))
				await PutAsync(game with { Tokens = [.. game.Tokens.Select(token => token.Character is { } character && gone.Contains(character) ? token with { Character = null } : token)] });
		}

		bool IsAbout(TabletopGame game) => gone.Contains(game.Map) || game.Tokens.Any(token => token.Character is { } character && gone.Contains(character));
	}
}
