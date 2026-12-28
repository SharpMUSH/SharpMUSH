using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// The tabletops, in the plugin's own tables, and in memory, where every read goes. A change is written before anyone sees it.
/// <list type="bullet">
///   <item><c>tabletop.game</c>: number → <see cref="TabletopGame"/> JSON without its stages.</item>
///   <item><c>tabletop.stage</c>: address, <c>5/2</c> → <see cref="TabletopStage"/> JSON. A stage is written on its own, so a step on one costs no more when there are many.</item>
///   <item><c>tabletop.playing</c>: a character's objid → the number of the tabletop they play at.</item>
/// </list>
/// </summary>
public sealed class TabletopStore : IFreedObjectCleanup
{
	/// <summary>Leaves out nulls only: a setting such as sight begins as something else than its type's default, so "off" and 0 must be written.</summary>
	private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

	private readonly ILightningStorageAccessor _store;
	private readonly TableDef _table, _stages, _playing;
	private readonly ConcurrentDictionary<int, TabletopGame> _games;
	private readonly ConcurrentDictionary<string, string> _at;
	private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
	private int _numbered;

	public TabletopStore(ILightningStorageAccessor store)
	{
		_store = store;
		_table = store.OpenTable("tabletop.game", duplicates: false);
		_stages = store.OpenTable("tabletop.stage", duplicates: false);
		_playing = store.OpenTable("tabletop.playing", duplicates: false);
		var stages = store.Read(tx => tx.Range(_stages, []).Select(entry => JsonSerializer.Deserialize<TabletopStage>(entry.Value, Json)).OfType<TabletopStage>()
			.ToLookup(stage => stage.Tabletop));
		_games = new(store.Read(tx => tx.Range(_table, [])
			.Select(entry => JsonSerializer.Deserialize<TabletopGame>(entry.Value, Json))
			.OfType<TabletopGame>()
			.ToDictionary(game => Number(game.Id), game => game with { Stages = [.. stages[game.Id].OrderBy(stage => Number(stage.Id))] })));
		_at = new(store.Read(tx => tx.Range(_playing, []).ToDictionary(entry => Encoding.UTF8.GetString(entry.Key), entry => Encoding.UTF8.GetString(entry.Value))));
		_numbered = _games.IsEmpty ? 0 : _games.Keys.Max();
	}

	private static int Number(string id) => int.Parse(id, CultureInfo.InvariantCulture);

	public TabletopGame? Get(string id) => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? _games.GetValueOrDefault(number) : null;

	/// <summary>Every tabletop, the newest first.</summary>
	public IEnumerable<TabletopGame> All() => _games.OrderByDescending(entry => entry.Key).Select(entry => entry.Value);

	/// <summary>The number of the tabletop someone plays at; null for none.</summary>
	public string? Playing(string character) => _at.GetValueOrDefault(character);

	public async ValueTask PlayAsync(string character, string? game)
	{
		if (Playing(character) == game) return;
		await _store.WriteAsync(tx =>
		{
			if (game is null) tx.Delete(_playing, Keys.Str(character));
			else tx.Put(_playing, Keys.Str(character), Encoding.UTF8.GetBytes(game));
			return true;
		});
		if (game is null) _at.TryRemove(character, out _);
		else _at[character] = game;
	}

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

	/// <summary>Stores a tabletop: what is new about it, and those of its stages that are not as they were.</summary>
	public async ValueTask PutAsync(TabletopGame game)
	{
		var before = Get(game.Id);
		var alone = before is null || before with { Stages = game.Stages } != game ? JsonSerializer.SerializeToUtf8Bytes(game, Json) : null;
		var changed = game.Stages.Where(stage => before?.Stage(stage.Id) != stage).Select(stage => (stage.Address, Bytes: JsonSerializer.SerializeToUtf8Bytes(stage, Json))).ToList();
		var gone = before?.Stages.Where(stage => game.Stage(stage.Id) is null).Select(stage => stage.Address).ToList() ?? [];
		await _store.WriteAsync(tx =>
		{
			if (alone is not null) tx.Put(_table, Keys.Str(game.Id), alone);
			foreach (var (address, bytes) in changed) tx.Put(_stages, Keys.Str(address), bytes);
			foreach (var address in gone) tx.Delete(_stages, Keys.Str(address));
			return true;
		});
		_games[Number(game.Id)] = game;
	}

	public async ValueTask RemoveAsync(string id)
	{
		if (Get(id) is not { } game) return;
		var playing = _at.Where(entry => entry.Value == game.Id).Select(entry => entry.Key).ToList();
		await _store.WriteAsync(tx =>
		{
			foreach (var stage in game.Stages) tx.Delete(_stages, Keys.Str(stage.Address));
			foreach (var character in playing) tx.Delete(_playing, Keys.Str(character));
			return tx.Delete(_table, Keys.Str(game.Id));
		});
		_games.TryRemove(Number(game.Id), out _);
		foreach (var character in playing) _at.TryRemove(character, out _);
		// Whoever waits still finds the tabletop gone: its number is not given again.
		_gates.TryRemove(game.Id, out _);
	}

	/// <summary>
	/// A stage goes with its map, and a person's part with the person. A token of a character who is gone stays, and the storyteller plays it.
	/// </summary>
	public async ValueTask ObjectsFreedAsync(IReadOnlyCollection<DBRef> objids, CancellationToken cancellationToken = default)
	{
		var gone = objids.Select(objid => objid.ToString()).ToHashSet();
		foreach (var id in All().Select(game => game.Id).ToList())
		{
			using var hold = await HoldAsync(id);
			if (Get(id) is { } game && Without(game, gone) is var after && after != game) await PutAsync(after);
		}
		foreach (var character in gone) await PlayAsync(character, null);
	}

	private static TabletopGame Without(TabletopGame game, IReadOnlySet<string> gone)
	{
		if (game.Stages.Any(stage => gone.Contains(stage.Map))) game = game with { Stages = game.Stages.RemoveAll(stage => gone.Contains(stage.Map)) };
		if (game.Rules is { } rules && gone.Contains(rules)) game = game with { Rules = null };
		if (game.Seats.Any(seat => gone.Contains(seat.Character))) game = game with { Seats = game.Seats.RemoveAll(seat => gone.Contains(seat.Character)) };
		var places = game.Places.RemoveRange(game.Places.Where(place => gone.Contains(place.Key) || game.Stage(place.Value) is null).Select(place => place.Key));
		if (places != game.Places) game = game with { Places = places };
		foreach (var stage in game.Stages)
		{
			var after = stage;
			if (stage.Tokens.Any(IsTheirs)) after = after with { Tokens = [.. stage.Tokens.Select(token => IsTheirs(token) ? token with { Character = null } : token)] };
			if (gone.Contains(stage.Storyteller) && game.Storytellers.FirstOrDefault() is { } next) after = after with { Storyteller = next };
			if (stage.Called.Overlaps(gone)) after = after with { Called = stage.Called.Except(gone) };
			if (after != stage) game = game.With(after);
		}
		return game;

		bool IsTheirs(TabletopToken token) => token.Character is { } character && gone.Contains(character);
	}
}
