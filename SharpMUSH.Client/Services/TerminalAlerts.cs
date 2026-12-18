using Microsoft.JSInterop;
using SharpMUSH.Client.Models;

namespace SharpMUSH.Client.Services;

/// <summary>Whether the browser lets the page raise notifications.</summary>
public enum NotificationPermission
{
	/// <summary>Not asked yet.</summary>
	Default,
	Granted,
	Denied,

	/// <summary>The browser has no notifications (or none outside a service worker).</summary>
	Unsupported
}

/// <summary>
/// The sounds and browser notifications Play's highlight rules raise, and the notification sound each kind of line
/// plays (<see cref="NotificationSounds"/>), through <c>js/terminal-alerts.js</c>.
/// </summary>
/// <remarks>
/// A burst of matching lines plays one sound, and leaves one notification per rule (the script's
/// <c>minGapMs</c>, and the rule's id as the notification's tag). A notification shows only while the tab is
/// not in front: in front, the line and its sound are already there.
/// </remarks>
/// <param name="packs">The game's sound packs, for a pack sound chosen as a notification sound; none plays only the portal's own.</param>
public sealed class TerminalAlerts(IJSRuntime js, SoundPackCatalog? packs = null)
{
	/// <summary>The longest notification text; a longer line is cut with an ellipsis.</summary>
	public const int MaxBodyLength = 180;

	/// <summary>What a rule's pack sound plays once the game no longer has it.</summary>
	public const string RuleFallback = nameof(HighlightSound.Chime);

	/// <summary>Plays the rule's sound and raises its notification, as <paramref name="hit"/> says.</summary>
	/// <param name="who">The character the line came to, which titles the notification.</param>
	/// <param name="volume">How loud the sound plays, from 0 to 100.</param>
	public async Task AlertAsync(HighlightHit hit, string text, string? who, int volume = 100)
	{
		if (await PlayableAsync(hit.Sound, RuleFallback) is { } sound)
			await CallAsync<bool>("SharpMUSH.Alerts.play", sound, volume, Playable(RuleFallback));
		if (hit.Notify)
			await CallAsync<bool>("SharpMUSH.Alerts.notify", string.IsNullOrWhiteSpace(who) ? "Play" : who, Body(text), $"sharpmush-hl-{hit.Rule.Id}");
	}

	/// <summary>
	/// Plays the notification sound for a new line of <paramref name="comm"/>'s kind, as <paramref name="settings"/>
	/// say, unless that kind arrived within the quiet time or, with <see cref="NotificationSoundSettings.OutOfSightOnly"/>,
	/// the line's character is in sight.
	/// </summary>
	/// <param name="shown">Whether the line's character is the one the tab shows; asked once the sound is known, since
	/// the packs may be read first. Null counts as shown.</param>
	public async Task CueAsync(TerminalLineComm comm, NotificationSoundSettings settings, Func<bool>? shown)
	{
		var fallback = NotificationSoundSettings.DefaultFor(comm);
		if (await PlayableAsync(settings.For(comm), fallback) is not { } sound) return;
		await CallAsync<bool>("SharpMUSH.Alerts.cue", NotificationSoundSettings.KindOf(comm), sound,
			(int)settings.Quiet.TotalMilliseconds, settings.Volume, settings.OutOfSightOnly, shown?.Invoke() ?? true, Playable(fallback));
	}

	/// <summary>Plays the <see cref="SoundChoice"/> <paramref name="choice"/> now, for the sound picker, the rule editor and the sound settings.</summary>
	/// <param name="volume">How loud it plays, from 0 to 100.</param>
	public async Task PreviewAsync(string choice, int volume = 100)
	{
		if (await PlayableAsync(choice, null) is { } sound)
			await CallAsync<bool>("SharpMUSH.Alerts.preview", sound, volume);
	}

	// What the script plays for a choice: a built-in name or a pack sound's address. The packs are read the first time
	// a pack sound is wanted; until they answer, or once the game no longer has it, the fallback plays.
	private async Task<string?> PlayableAsync(string choice, string? fallback)
	{
		if (packs is null)
			return SoundChoice.IsPack(choice) ? Playable(fallback) : Playable(choice);
		if (SoundChoice.IsPack(choice)) await packs.LoadAsync();
		return packs.Playable(choice, fallback);
	}

	private static string? Playable(string? choice)
		=> SoundChoice.BuiltIn(choice) is var sound && sound == HighlightSound.None ? null : sound.ToString();

	public async Task<NotificationPermission> PermissionAsync() =>
		Parse(await CallAsync<string?>("SharpMUSH.Alerts.permission"));

	/// <summary>Asks the browser for permission to notify. Run from a click, or the browser ignores it.</summary>
	public async Task<NotificationPermission> RequestPermissionAsync() =>
		Parse(await CallAsync<string?>("SharpMUSH.Alerts.requestPermission"));

	/// <summary>The line as a notification shows it: one line, cut at <see cref="MaxBodyLength"/>.</summary>
	public static string Body(string text)
	{
		var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		return flat.Length <= MaxBodyLength ? flat : flat[..(MaxBodyLength - 1)] + "…";
	}

	private static NotificationPermission Parse(string? permission) => permission switch
	{
		"granted" => NotificationPermission.Granted,
		"denied" => NotificationPermission.Denied,
		"default" => NotificationPermission.Default,
		_ => NotificationPermission.Unsupported
	};

	private async Task<T?> CallAsync<T>(string identifier, params object?[] args)
	{
		try
		{
			return await js.InvokeAsync<T>(identifier, args);
		}
		catch (JSException)
		{
			// A sound or a notification the browser would not give is left out; the line is still marked.
			return default;
		}
	}
}
