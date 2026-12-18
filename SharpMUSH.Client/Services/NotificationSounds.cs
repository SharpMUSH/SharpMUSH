using SharpMUSH.Client.Models;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The player's notification sounds for Play and the client, as they stand: whether they play, the sound each kind of
/// line plays, the quiet time, the volume, and whether only a character out of sight sounds.
/// </summary>
/// <param name="On">Off, no line plays a kind's sound. An alert rule's sound still plays.</param>
/// <param name="Pages">The sound a new page plays, as a <see cref="SoundChoice"/>.</param>
/// <param name="Channels">The sound a new channel line plays, as a <see cref="SoundChoice"/>.</param>
/// <param name="Activity">The sound any other new line plays, as a <see cref="SoundChoice"/>.</param>
/// <param name="Quiet">How long a kind of line must have been quiet before its sound plays again.</param>
/// <param name="Volume">How loud every sound plays, from 0 to 100, alert rules' included.</param>
/// <param name="OutOfSightOnly">Only a line for a character out of sight sounds: the tab is not in front, or the client shows another character.</param>
public sealed record NotificationSoundSettings(
	bool On,
	string Pages,
	string Channels,
	string Activity,
	TimeSpan Quiet,
	int Volume,
	bool OutOfSightOnly)
{
	/// <summary>Play's defaults: off, and what turning them on starts with.</summary>
	public static NotificationSoundSettings Default { get; } = new(false, "Chime", SoundChoice.None, "Ping", TimeSpan.FromSeconds(5), 60, true);

	/// <summary>The sound a new line of <paramref name="comm"/>'s kind plays: none while the sounds are off.</summary>
	public string For(TerminalLineComm comm) => !On
		? SoundChoice.None
		: comm switch
		{
			TerminalLineComm.Page => Pages,
			TerminalLineComm.Channel => Channels,
			_ => Activity
		};

	/// <summary>The sound <see cref="Default"/> gives <paramref name="comm"/>'s kind: what a pack sound the game no longer has plays instead.</summary>
	public static string DefaultFor(TerminalLineComm comm) => comm switch
	{
		TerminalLineComm.Page => Default.Pages,
		TerminalLineComm.Channel => Default.Channels,
		_ => Default.Activity
	};

	/// <summary>The name <c>js/terminal-alerts.js</c> keeps each kind's quiet time under.</summary>
	public static string KindOf(TerminalLineComm comm) => comm switch
	{
		TerminalLineComm.Page => "page",
		TerminalLineComm.Channel => "channel",
		_ => "activity"
	};
}

/// <summary>Where <see cref="TerminalHighlights"/> reads the notification sounds from.</summary>
public interface INotificationSoundSource
{
	NotificationSoundSettings Current { get; }
}

/// <summary>
/// The notification sounds, read from the Play settings kept on the account (<see cref="PlaySettings"/>, the
/// <see cref="PlayPreferences.Sounds"/> keys), and read again whenever one of them changes, here or on another device.
/// </summary>
public sealed class NotificationSounds : INotificationSoundSource, IDisposable
{
	private static readonly HashSet<string> Keys = new(StringComparer.OrdinalIgnoreCase)
	{
		PlayPreferences.Sounds, PlayPreferences.SoundPages, PlayPreferences.SoundChannels, PlayPreferences.SoundActivity,
		PlayPreferences.SoundQuiet, PlayPreferences.SoundVolume, PlayPreferences.SoundBackground
	};

	private readonly PlaySettings _settings;

	public NotificationSounds(PlaySettings settings)
	{
		_settings = settings;
		_settings.Changed += OnSettingChanged;
		Current = Read(settings);
	}

	public NotificationSoundSettings Current { get; private set; }

	/// <summary>The settings changed.</summary>
	public event Action? Changed;

	public void Dispose() => _settings.Changed -= OnSettingChanged;

	private void OnSettingChanged(string key)
	{
		if (!Keys.Contains(key)) return;
		Current = Read(_settings);
		Changed?.Invoke();
	}

	/// <summary>The settings as <paramref name="settings"/> holds them; a value that is not one of its kind reads as the default.</summary>
	public static NotificationSoundSettings Read(PlaySettings settings)
	{
		var fallback = NotificationSoundSettings.Default;
		return new NotificationSoundSettings(
			settings.Get(PlayPreferences.Sounds, fallback.On),
			SoundChoice.Normalize(settings.Get<string?>(PlayPreferences.SoundPages, null), fallback.Pages),
			SoundChoice.Normalize(settings.Get<string?>(PlayPreferences.SoundChannels, null), fallback.Channels),
			SoundChoice.Normalize(settings.Get<string?>(PlayPreferences.SoundActivity, null), fallback.Activity),
			TimeSpan.FromSeconds(Math.Clamp(settings.Get(PlayPreferences.SoundQuiet, (int)fallback.Quiet.TotalSeconds), 1, 120)),
			Math.Clamp(settings.Get(PlayPreferences.SoundVolume, fallback.Volume), 0, 100),
			settings.Get(PlayPreferences.SoundBackground, fallback.OutOfSightOnly));
	}

	/// <summary><paramref name="name"/> as a sound, matched without case; <paramref name="fallback"/> when it names none.</summary>
	public static HighlightSound Sound(string? name, HighlightSound fallback)
		=> Enum.TryParse<HighlightSound>(name, ignoreCase: true, out var sound) && Enum.IsDefined(sound) && !int.TryParse(name, out _)
			? sound
			: fallback;
}
