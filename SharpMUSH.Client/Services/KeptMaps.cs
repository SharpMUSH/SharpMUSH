using System.Text.Json;
using Microsoft.JSInterop;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>
/// What the World map last read, kept in the tab (<c>sessionStorage</c>, portal-interop.js) so that a browser reload draws the
/// map at once. The first read of an address after a reload is answered with the kept text, and the game is asked at the same
/// time. When it answers anything else, <see cref="Changed"/> says that what is on show is old.
/// </summary>
/// <remarks>
/// A character is only ever given what was read as that character. What is kept goes when another character's map is read, when
/// the player logs out, and when the tab is closed.
/// </remarks>
public sealed class KeptMaps(IJSRuntime js, IAccountAuthState account)
{
	/// <summary>What another build of the portal kept may be written otherwise, so it is not read.</summary>
	private static readonly string _build = typeof(MapDto).Assembly.ManifestModule.ModuleVersionId.ToString("N");

	private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
	private string? _askedFor;
	private Task _checks = Task.CompletedTask;
	private int _open;
	private bool _changed;

	/// <summary>The game answered otherwise than a kept text did. Raised once every kept answer has been checked.</summary>
	public event Action? Changed;

	/// <summary>Whose maps are read now; null while no character is known, when nothing is kept.</summary>
	private string? Owner => account.ActiveCharacter is { } acting ? $"{_build}/{acting.Objid}" : null;

	/// <summary>Completes once the kept answers given so far have been checked with the game.</summary>
	public Task CheckedAsync() => _checks;

	/// <summary>Reads <paramref name="address"/> with <paramref name="ask"/>, or from what was kept when it has not been read since the page was loaded.</summary>
	/// <param name="whenEmpty">What to say when the game answered with <c>null</c>.</param>
	public async Task<ApiResult<T>> ReadAsync<T>(string address, Func<Task<ApiResult<string>>> ask, string whenEmpty)
	{
		if (Owner is not { } owner) return Read<T>(await ask(), whenEmpty);
		if (owner != _askedFor)
		{
			_askedFor = owner;
			_asked.Clear();
		}
		if (_asked.Add(address) && await KeptAsync(owner, address) is { } kept && Read<T>(kept, whenEmpty) is T value)
		{
			_checks = Task.WhenAll(_checks, CheckAsync(owner, address, kept, ask));
			return value;
		}
		var answer = await ask();
		if (answer is string text) await KeepAsync(owner, address, text);
		return Read<T>(answer, whenEmpty);
	}

	private async Task CheckAsync(string owner, string address, string kept, Func<Task<ApiResult<string>>> ask)
	{
		_open++;
		// Whoever asked has the kept answer before they can be told that it is old.
		await Task.Yield();
		switch (await ask())
		{
			case string text when text != kept:
				_changed = true;
				await KeepAsync(owner, address, text);
				break;
			// The character may not see it any more, or it is gone. A game that did not answer has said neither.
			case ApiFailure failure when Refused(failure):
				_changed = true;
				await KeepAsync(owner, address, null);
				break;
		}
		if (--_open > 0 || !_changed) return;
		_changed = false;
		if (owner == Owner) Changed?.Invoke();
	}

	/// <summary>Whether the game said that there is no such map for this character, and not only that it could not answer.</summary>
	public static bool Refused(ApiFailure failure) => failure.Kind is ApiFailureKind.NotFound or ApiFailureKind.Forbidden or ApiFailureKind.Unauthenticated;

	private static ApiResult<T> Read<T>(ApiResult<string> answer, string whenEmpty)
	{
		if (answer is not string text) return answer is ApiFailure failure ? failure : new ApiFailure(ApiFailureKind.Unexpected, whenEmpty);
		try
		{
			return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web) ?? (ApiResult<T>)new ApiFailure(ApiFailureKind.Unexpected, whenEmpty);
		}
		catch (Exception exception) when (exception is JsonException or NotSupportedException)
		{
			return ApiFailure.Malformed(exception);
		}
	}

	private async Task<string?> KeptAsync(string owner, string address)
	{
		try
		{
			return await js.InvokeAsync<string?>("SharpMUSH.mapKept", owner, address);
		}
		catch (Exception exception) when (exception is JSException or JSDisconnectedException)
		{
			return null;
		}
	}

	/// <summary>Keeps <paramref name="text"/>, or drops what was kept when it is null. An answer that came after the player changed character is not kept.</summary>
	private async Task KeepAsync(string owner, string address, string? text)
	{
		if (owner != Owner) return;
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.mapKeep", owner, address, text);
		}
		catch (Exception exception) when (exception is JSException or JSDisconnectedException)
		{
			// The next reload asks the game for it.
		}
	}
}

/// <summary>Drops the kept maps when the player logs out.</summary>
public sealed class KeptMapsForgetter(IJSRuntime js) : IAccountSessionEndingHandler
{
	public async Task OnAccountSessionEndingAsync()
	{
		try
		{
			await js.InvokeVoidAsync("SharpMUSH.mapForget");
		}
		catch (Exception exception) when (exception is JSException or JSDisconnectedException)
		{
			// The page is gone, and the tab's storage goes with it.
		}
	}
}
