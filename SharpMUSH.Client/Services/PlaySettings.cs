using System.Text.Json;
using Microsoft.JSInterop;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The Play page's settings that follow the player (<see cref="PlayPreferences"/>): kept on the account through
/// <c>api/preferences/portal.play</c>, so every computer and every character on it gets the same ones. Without a
/// signed-in account they are kept in this browser instead (<c>play.pref.&lt;key&gt;</c>).
/// </summary>
/// <remarks>
/// <see cref="LoadAsync"/> reads them once per account and again whenever the tab comes back into view, so a
/// change made on another computer shows here. <see cref="Get{T}"/> then answers from memory. A value this
/// browser kept before Play's settings moved to the account is moved there the first time the account has none.
/// </remarks>
public sealed class PlaySettings(PreferencesService preferences, IAccountAuthState auth, IJSRuntime js, TimeProvider? time = null)
{
	private readonly TimeProvider _time = time ?? TimeProvider.System;

	/// <summary>The group's id.</summary>
	public static readonly string GroupId = Preferences.GroupId("portal", PlayPreferences.GroupName);

	/// <summary>Where this browser keeps a setting while no account is signed in.</summary>
	private const string LocalPrefix = "play.pref.";

	/// <summary>A reload when the tab comes back is skipped this soon after the last one.</summary>
	private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(5);

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	/// <summary>
	/// What Play kept in this browser before its settings moved to the account: the old key, and the value of the
	/// setting it meant.
	/// </summary>
	private static readonly IReadOnlyList<(string Key, string OldKey, Func<string, JsonElement?> Value)> OldKeys =
	[
		(PlayPreferences.Echo, "play.echo", old => old == "off" ? JsonSerializer.SerializeToElement(false) : null),
		(PlayPreferences.HidePages, "play.hidepages", old => old == "on" ? JsonSerializer.SerializeToElement(true) : null),
		(PlayPreferences.HideChannels, "play.hidechannels", old => old == "on" ? JsonSerializer.SerializeToElement(true) : null)
	];

	private Dictionary<string, JsonElement> _values = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>The version of the shape each JSON setting's value was written to, where it was read with one.</summary>
	private Dictionary<string, int> _versions = new(StringComparer.OrdinalIgnoreCase);
	private string? _loadedFor;

	/// <summary>The account whose settings a store last answered with; null until one has.</summary>
	private string? _answeredFor;
	private DateTimeOffset _loadedAt;
	private Task? _loading;
	private bool _watching;

	/// <summary>
	/// Lets one read or write talk to a store at a time, so an answer is never older than one applied before it and
	/// moving a browser's values onto the account never lands after a change made meanwhile.
	/// </summary>
	private readonly SemaphoreSlim _gate = new(1, 1);

	/// <summary>
	/// The keys changed here whose write has not finished, with how many are waiting. An answer that arrives meanwhile
	/// leaves these keys as they were changed, since the write still to come is newer.
	/// </summary>
	private readonly Dictionary<string, int> _pending = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>A setting changed: written here, or found changed when the settings were read again. Carries its key.</summary>
	public event Action<string>? Changed;

	/// <summary>Whether the settings are kept on the account, rather than in this browser.</summary>
	public bool OnAccount => _loadedFor is { Length: > 0 };

	/// <summary>
	/// Whether a store answered with the settings of the account signed in now, so <see cref="Get{T}"/> answers with
	/// them rather than its fallback. A read the server could not answer leaves this false until one succeeds.
	/// </summary>
	public bool Loaded => _answeredFor is { } answered && answered == Owner;

	/// <summary>
	/// Reads the settings, unless they were already read for the account signed in now. Safe to call from every
	/// page that shows Play; callers share one read.
	/// </summary>
	public Task LoadAsync()
	{
		var owner = Owner;
		if (_loadedFor == owner && _loading is { IsCompleted: true }) return Task.CompletedTask;
		if (_loadedFor == owner && _loading is not null) return _loading;
		_loadedFor = owner;
		return _loading = ReadAsync(owner);
	}

	/// <summary>
	/// The value of <paramref name="key"/> (one of <see cref="PlayPreferences"/>' keys), or
	/// <paramref name="fallback"/> before the settings are read or when the value is not a <typeparamref name="T"/>.
	/// </summary>
	public T Get<T>(string key, T fallback)
	{
		if (!_values.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null) return fallback;
		try
		{
			return value.Deserialize<T>(Json) is { } typed ? typed : fallback;
		}
		catch (JsonException)
		{
			return fallback;
		}
	}

	/// <summary>
	/// The version of the shape <paramref name="key"/>'s value was written to: below the key's declared
	/// <see cref="PackagePreferenceSpec.Version"/> when an older Play wrote it, so its reader moves it to the current
	/// shape. The declared version before the settings are read, for a value at its default, and for a key that is not JSON.
	/// </summary>
	public int VersionOf(string key) => _versions.TryGetValue(key, out var version) ? version : Declared(key);

	/// <summary>
	/// Sets <paramref name="key"/> to <paramref name="value"/>, on the account or in this browser. False when the
	/// account refused it (the value stays in effect until the settings are next read) or no store took it.
	/// </summary>
	public async Task<bool> SetAsync<T>(string key, T value)
	{
		var element = JsonSerializer.SerializeToElement(value, Json);
		_values[key] = element;
		_versions[key] = Declared(key);
		Changed?.Invoke(key);
		return await WriteAsync(key, async () =>
		{
			var owner = _loadedFor;
			if (!OnAccount) return await js.SetItemAsync(BrowserStore.Local, LocalPrefix + key, Stored(key, element));
			return await preferences.SetAsync(GroupId, new Dictionary<string, JsonElement> { [key] = element }) switch
			{
				PreferenceGroupResponse group => Took(group, owner),
				_ => false
			};
		});
	}

	/// <summary>Returns <paramref name="key"/> to its default.</summary>
	public async Task<bool> ResetAsync(string key)
	{
		if (!OnAccount)
		{
			_values[key] = Default(key);
			_versions.Remove(key);
			Changed?.Invoke(key);
			return await WriteAsync(key, () => js.RemoveItemAsync(BrowserStore.Local, LocalPrefix + key).AsTask());
		}

		return await WriteAsync(key, async () =>
		{
			var owner = _loadedFor;
			return await preferences.ResetAsync(GroupId, key) switch
			{
				PreferenceGroupResponse group => Took(group, owner),
				_ => false
			};
		});
	}

	/// <summary>Runs <paramref name="write"/> of <paramref name="key"/> once no other read or write is under way.</summary>
	private async Task<bool> WriteAsync(string key, Func<Task<bool>> write)
	{
		_pending[key] = _pending.GetValueOrDefault(key) + 1;
		await _gate.WaitAsync();
		// Nothing else answers while this write holds the gate, so its own answer may change the key; a later change
		// still waiting keeps its count.
		if (--_pending[key] == 0) _pending.Remove(key);
		try
		{
			return await write();
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>The tab came back into view: read the settings again, so another computer's change shows here.</summary>
	[JSInvokable]
	public Task OnShownAsync()
	{
		if (_time.GetUtcNow() - _loadedAt < RefreshAfter) return Task.CompletedTask;
		_loadedFor = null;
		return LoadAsync();
	}

	/// <summary>The account the settings are read for: its username, or empty when none is signed in.</summary>
	private string Owner => auth.IsLoggedIn ? auth.Username ?? string.Empty : string.Empty;

	private async Task ReadAsync(string owner)
	{
		await WatchAsync();
		await _gate.WaitAsync();
		try
		{
			if (_loadedFor != owner) return;
			var read = owner.Length > 0
				? await ReadAccountAsync()
				: await ReadBrowserAsync();
			_loadedAt = _time.GetUtcNow();
			if (_loadedFor != owner) return;
			Apply(read);
			if (read.Answered) _answeredFor = owner;
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>
	/// The account's values. What this browser kept while nobody was signed in, or under the keys Play used before,
	/// is moved onto the account first, for each setting the account has not set, and then forgotten here.
	/// </summary>
	private async Task<Snapshot> ReadAccountAsync()
	{
		if (await preferences.GroupAsync(GroupId) is not PreferenceGroupResponse group)
		{
			// The server could not say: keep showing what was in effect.
			return new Snapshot(new Dictionary<string, JsonElement>(_values, StringComparer.OrdinalIgnoreCase),
				new Dictionary<string, int>(_versions, StringComparer.OrdinalIgnoreCase), Answered: false);
		}

		var kept = await KeptHereAsync();
		var moving = kept.Values
			.Where(pair => !_pending.ContainsKey(pair.Key))
			.Where(pair => group.Preferences.FirstOrDefault(p => string.Equals(p.Key, pair.Key, StringComparison.OrdinalIgnoreCase)) is { IsSet: false })
			.ToDictionary(pair => pair.Key, pair => pair.Value);
		// A value this browser kept in an older shape goes onto the account at that version, so it is still moved on.
		var movingVersions = kept.Versions
			.Where(pair => moving.ContainsKey(pair.Key) && pair.Value < Declared(pair.Key))
			.ToDictionary(pair => pair.Key, pair => pair.Value);

		if (moving.Count > 0 && await preferences.SetAsync(GroupId, moving, movingVersions) is PreferenceGroupResponse updated)
		{
			group = updated;
		}

		if (group.Preferences.Where(p => moving.ContainsKey(p.Key)).All(p => p.IsSet))
		{
			await ForgetKeptHereAsync();
		}

		return Values(group);
	}

	/// <summary>The values this browser keeps, each key's default where it keeps none.</summary>
	private async Task<Snapshot> ReadBrowserAsync()
	{
		var values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
		foreach (var spec in PlayPreferences.Group.Keys)
		{
			values[spec.Key] = Default(spec.Key);
		}

		var kept = await KeptHereAsync();
		foreach (var (key, value) in kept.Values)
		{
			values[key] = value;
		}

		// A value under a key Play used before is written in the current form first, and forgotten only once that took.
		// A value already in the current form is left as it is, so another tab's change is never written over.
		foreach (var (key, oldKey, _) in OldKeys)
		{
			if (await js.GetItemAsync(BrowserStore.Local, oldKey) is null) continue;
			var current = await js.GetItemAsync(BrowserStore.Local, LocalPrefix + key) is not null;
			if (current || !kept.Values.TryGetValue(key, out var value)
				|| await js.SetItemAsync(BrowserStore.Local, LocalPrefix + key, Stored(key, value)))
			{
				await js.RemoveItemAsync(BrowserStore.Local, oldKey);
			}
		}

		return new Snapshot(values, kept.Versions);
	}

	/// <summary>
	/// What this browser keeps of Play's settings: under <c>play.pref.&lt;key&gt;</c>, or, for a setting it has none
	/// of there, under the key Play used before.
	/// </summary>
	private async Task<Snapshot> KeptHereAsync()
	{
		var kept = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
		var versions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var (key, oldKey, value) in OldKeys)
		{
			if (await js.GetItemAsync(BrowserStore.Local, oldKey) is { } old && value(old) is { } moved)
			{
				kept[key] = moved;
			}
		}

		foreach (var spec in PlayPreferences.Group.Keys)
		{
			if (await js.GetItemAsync(BrowserStore.Local, LocalPrefix + spec.Key) is { } stored && Read(spec, stored) is { } found)
			{
				kept[spec.Key] = found.Value;
				if (spec.Type == PreferenceType.Json) versions[spec.Key] = found.Version;
			}
		}

		return new Snapshot(kept, versions);
	}

	/// <summary>Removes every setting this browser keeps, in either form.</summary>
	private async Task ForgetKeptHereAsync()
	{
		foreach (var (_, oldKey, _) in OldKeys) await js.RemoveItemAsync(BrowserStore.Local, oldKey);
		foreach (var spec in PlayPreferences.Group.Keys) await js.RemoveItemAsync(BrowserStore.Local, LocalPrefix + spec.Key);
	}

	/// <summary>
	/// Takes Play's group as another editor read or wrote it (Game preferences' advanced editing), so the plain
	/// controls and Play show it. Ignored for any other group, and when the settings were read for no account or another.
	/// </summary>
	public void Accept(PreferenceGroupResponse group)
	{
		if (group.Id == GroupId && _loadedFor is { Length: > 0 } owner) Took(group, owner);
	}

	/// <summary>A write's answer, applied unless the account signed in changed while it was under way.</summary>
	private bool Took(PreferenceGroupResponse group, string? owner)
	{
		if (_loadedFor != owner || Owner != owner) return true;
		Apply(Values(group));
		_answeredFor = owner;
		return true;
	}

	/// <summary>The settings as one store holds them: each key's value, and each JSON value's version.</summary>
	/// <param name="Answered">False when the store could not say, and the values are only what was in effect.</param>
	private sealed record Snapshot(Dictionary<string, JsonElement> Values, Dictionary<string, int> Versions, bool Answered = true);

	/// <summary>
	/// Takes <paramref name="values"/> as the settings, telling listeners which keys changed. A key changed here whose
	/// write is still waiting keeps its new value.
	/// </summary>
	private void Apply(Snapshot read)
	{
		var (values, versions, _) = read;
		foreach (var key in _pending.Keys)
		{
			if (_values.TryGetValue(key, out var mine)) values[key] = mine;
			if (_versions.TryGetValue(key, out var myVersion)) versions[key] = myVersion;
			else versions.Remove(key);
		}

		var changed = values.Keys.Union(_values.Keys, StringComparer.OrdinalIgnoreCase)
			.Where(key => !Same(values.GetValueOrDefault(key), _values.GetValueOrDefault(key))
				|| versions.GetValueOrDefault(key) != _versions.GetValueOrDefault(key))
			.ToList();
		_values = values;
		_versions = versions;
		foreach (var key in changed) Changed?.Invoke(key);
	}

	private static Snapshot Values(PreferenceGroupResponse group)
		=> new(group.Values is { } values
				? new Dictionary<string, JsonElement>(values, StringComparer.OrdinalIgnoreCase)
				: new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase),
			group.Preferences.Where(p => p.Version is not null)
				.ToDictionary(p => p.Key, p => p.Version!.Value, StringComparer.OrdinalIgnoreCase));

	/// <summary>The version <paramref name="key"/> is declared at: what this Play writes.</summary>
	private static int Declared(string key)
		=> PlayPreferences.Group.Find(key) is PackagePreferenceSpec spec ? spec.Version : 1;

	/// <summary><paramref name="value"/> as this browser keeps it: a JSON setting with its version, as the account does.</summary>
	private static string Stored(string key, JsonElement value)
		=> PlayPreferences.Group.Find(key) is PackagePreferenceSpec { Type: PreferenceType.Json } spec
			? Preferences.Store(spec, value.GetRawText())
			: value.GetRawText();

	/// <summary>
	/// A value this browser keeps, and its version: a JSON setting kept without one (by an earlier Play) is version 1.
	/// Null when it is not JSON at all.
	/// </summary>
	private static (JsonElement Value, int Version)? Read(PackagePreferenceSpec spec, string stored)
	{
		if (spec.Type == PreferenceType.Json && Preferences.Read(spec, stored) is StoredPreference read)
		{
			return Parse(read.Value) is { } value ? (value, read.Version) : null;
		}

		return Parse(stored) is { } plain ? (plain, 1) : null;
	}

	private static JsonElement Default(string key)
		=> PlayPreferences.Group.Find(key) is PackagePreferenceSpec { Default: { } stored } spec
			? PreferenceJson.Typed(spec, stored)
			: JsonSerializer.SerializeToElement<object?>(null);

	private static JsonElement? Parse(string text)
	{
		try
		{
			using var document = JsonDocument.Parse(text);
			return document.RootElement.Clone();
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static bool Same(JsonElement a, JsonElement b)
		=> a.ValueKind == b.ValueKind && (a.ValueKind == JsonValueKind.Undefined || a.GetRawText() == b.GetRawText());

	/// <summary>Asks the page to say when the tab comes back into view, once.</summary>
	private async Task WatchAsync()
	{
		if (_watching) return;
		_watching = true;
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.onShown", DotNetObjectReference.Create(this), nameof(OnShownAsync));
		}
		catch (JSException)
		{
			// No interop script: the settings are read again on the next sign-in or reload instead.
		}
	}
}
