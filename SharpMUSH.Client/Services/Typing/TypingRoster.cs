using System.Text.Json;

namespace SharpMUSH.Client.Services.Typing;

/// <summary>One player shown as typing: who, and since when.</summary>
public sealed record Typer(string Id, string Name, DateTimeOffset Since);

/// <summary>
/// Who is typing, as the game's typing package tells the play connection: <c>Client.Typing.Local</c> for the
/// room and <c>Client.Typing.CurrentScene</c> for the scene the character is focused on. Each is a list of
/// entries, one for each connection of a typer that started or stopped (<c>session</c>); a player shows while
/// any of their sessions is typing and has been heard from within its <c>ttl</c>. Nothing is asked of the
/// server: what was missed shows at the typer's next repeat.
/// </summary>
/// <remarks>
/// The room's typers are dropped when the room changes, since the old room no longer tells this character
/// anything, and every typer when the connection closes.
/// </remarks>
public sealed class TypingRoster : IDisposable
{
	/// <summary>The room's typers.</summary>
	public const string LocalPackage = "Client.Typing.Local";

	/// <summary>The focused scene's typers.</summary>
	public const string ScenePackage = "Client.Typing.CurrentScene";

	private readonly IOobChannelStore _oob;
	private readonly TimeProvider _time;
	private readonly Lock _lock = new();
	private readonly Dictionary<(bool Scene, string Session), Entry> _entries = [];
	private ITimer? _expiry;
	private string? _room;

	private sealed record Entry(string Id, string Name, DateTimeOffset Since, DateTimeOffset Until, string? Scene);

	public TypingRoster(IOobChannelStore oob, TimeProvider time)
	{
		_oob = oob;
		_time = time;
		_room = oob.Room.Info?.Dbref;
		_oob.FrameReceived += OnFrame;
		_oob.RoomChanged += OnRoomChanged;
	}

	/// <summary>Raised when who is typing may have changed.</summary>
	public event Action? Changed;

	/// <summary>The room's typers, earliest first.</summary>
	public IReadOnlyList<Typer> Local => Typers(entry => !IsScene(entry));

	/// <summary>
	/// The typers of scene <paramref name="scene"/> together with the room's, earliest first: in a scene's story,
	/// the people writing in the same scene and those standing in the same room.
	/// </summary>
	public IReadOnlyList<Typer> InScene(string scene) =>
		Typers(entry => !IsScene(entry) || string.Equals(entry.Scene, scene, StringComparison.Ordinal));

	/// <summary>Forgets everyone: the connection closed.</summary>
	public void Clear()
	{
		lock (_lock) _entries.Clear();
		Changed?.Invoke();
	}

	public void Dispose()
	{
		_oob.FrameReceived -= OnFrame;
		_oob.RoomChanged -= OnRoomChanged;
		_expiry?.Dispose();
	}

	private static bool IsScene(Entry entry) => entry.Scene is not null;

	private IReadOnlyList<Typer> Typers(Func<Entry, bool> include)
	{
		var now = _time.GetUtcNow();
		lock (_lock)
		{
			return _entries.Values
				.Where(entry => entry.Until > now && include(entry))
				.GroupBy(entry => entry.Id, StringComparer.Ordinal)
				.Select(sessions => sessions.MinBy(entry => entry.Since)!)
				.OrderBy(entry => entry.Since)
				.Select(entry => new Typer(entry.Id, entry.Name, entry.Since))
				.ToList();
		}
	}

	private void OnRoomChanged()
	{
		var room = _oob.Room.Info?.Dbref;
		lock (_lock)
		{
			if (room == _room) return;
			_room = room;
			foreach (var key in _entries.Keys.Where(key => !key.Scene).ToList()) _entries.Remove(key);
		}

		Changed?.Invoke();
	}

	private void OnFrame(OobFrame frame)
	{
		// A frame replayed after a reconnect is old news: whoever is still typing says so again.
		if (frame.CatchUp) return;
		var scene = string.Equals(frame.Package, ScenePackage, StringComparison.OrdinalIgnoreCase);
		if (!scene && !string.Equals(frame.Package, LocalPackage, StringComparison.OrdinalIgnoreCase)) return;

		if (!Read(frame.DataJson, scene)) return;
		ScheduleExpiry();
		Changed?.Invoke();
	}

	/// <summary>Takes in a list of entries; false when it was not one.</summary>
	private bool Read(string json, bool scene)
	{
		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(json);
		}
		catch (JsonException)
		{
			return false;
		}

		using (document)
		{
			if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
			var now = _time.GetUtcNow();
			lock (_lock)
			{
				foreach (var item in document.RootElement.EnumerateArray())
				{
					if (item.ValueKind != JsonValueKind.Object
						|| Text(item, "session") is not { } session
						|| Text(item, "id") is not { } id) continue;

					var key = (scene, session);
					if (!item.TryGetProperty("is", out var isEl) || isEl.ValueKind != JsonValueKind.True)
					{
						_entries.Remove(key);
						continue;
					}

					var ttl = Number(item, "ttl") is { } seconds && seconds is > 0 and <= int.MaxValue
						? TimeSpan.FromSeconds(seconds)
						: TimeSpan.FromSeconds(30);
					var since = Number(item, "since") is { } ms && ms >= MinUnixMs && ms <= MaxUnixMs
						? DateTimeOffset.FromUnixTimeMilliseconds(ms)
						: now;
					_entries[key] = new Entry(id, Text(item, "name") ?? id, since, now + ttl, scene ? Text(item, "scene") ?? string.Empty : null);
				}
			}

			return true;
		}
	}

	private static readonly long MinUnixMs = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
	private static readonly long MaxUnixMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

	/// <summary>A whole number, or nothing when the field is absent, not a number, or out of range.</summary>
	private static long? Number(JsonElement item, string name) =>
		item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var value)
			? value
			: null;

	private static string? Text(JsonElement item, string name) =>
		item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } text
			? text
			: null;

	/// <summary>Raises <see cref="Changed"/> when the next typer runs out, so an indicator clears on its own.</summary>
	private void ScheduleExpiry()
	{
		DateTimeOffset? next;
		var now = _time.GetUtcNow();
		lock (_lock)
		{
			foreach (var key in _entries.Where(pair => pair.Value.Until <= now).Select(pair => pair.Key).ToList())
				_entries.Remove(key);
			next = _entries.Count == 0 ? null : _entries.Values.Min(entry => entry.Until);
		}

		_expiry?.Dispose();
		_expiry = next is { } at
			? _time.CreateTimer(_ => OnExpired(), null, at - now, Timeout.InfiniteTimeSpan)
			: null;
	}

	private void OnExpired()
	{
		ScheduleExpiry();
		Changed?.Invoke();
	}
}
