using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// The notification sounds' settings: the sound each kind of line plays, and the names the account keeps them under.
/// </summary>
public class NotificationSoundsTests
{
	[Test]
	public async Task The_names_a_setting_takes_are_the_sounds_the_browser_makes()
	{
		await Assert.That(PlayPreferences.SoundNames.ToArray())
			.IsEquivalentTo(Enum.GetNames<HighlightSound>(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task The_declared_defaults_are_the_ones_play_starts_with()
	{
		var fallback = NotificationSoundSettings.Default;
		string Default(string key) => PlayPreferences.Group.Find(key) is PackagePreferenceSpec spec ? spec.Default ?? "" : "";

		await Assert.That(Default(PlayPreferences.Sounds)).IsEqualTo(fallback.On ? "1" : "0");
		await Assert.That(Default(PlayPreferences.SoundPages)).IsEqualTo(fallback.Pages);
		await Assert.That(Default(PlayPreferences.SoundChannels)).IsEqualTo(fallback.Channels);
		await Assert.That(Default(PlayPreferences.SoundActivity)).IsEqualTo(fallback.Activity);
		await Assert.That(Default(PlayPreferences.SoundQuiet)).IsEqualTo(((int)fallback.Quiet.TotalSeconds).ToString());
		await Assert.That(Default(PlayPreferences.SoundVolume)).IsEqualTo(fallback.Volume.ToString());
		await Assert.That(Default(PlayPreferences.SoundBackground)).IsEqualTo(fallback.OutOfSightOnly ? "1" : "0");
	}

	[Test]
	public async Task Each_kind_of_line_plays_its_own_sound_and_none_while_off()
	{
		var on = NotificationSoundSettings.Default with { On = true, Channels = "Knock" };

		await Assert.That(on.For(TerminalLineComm.Page)).IsEqualTo("Chime");
		await Assert.That(on.For(TerminalLineComm.Channel)).IsEqualTo("Knock");
		await Assert.That(on.For(TerminalLineComm.None)).IsEqualTo("Ping");
		await Assert.That((on with { On = false }).For(TerminalLineComm.Page)).IsEqualTo(SoundChoice.None);
	}

	[Test]
	[Arguments("bell", HighlightSound.Bell)]
	[Arguments("Rise", HighlightSound.Rise)]
	[Arguments("warble", HighlightSound.Warble)]
	[Arguments("Siren", HighlightSound.Chime)]
	[Arguments("3", HighlightSound.Chime)]
	[Arguments(null, HighlightSound.Chime)]
	public async Task A_stored_name_reads_as_its_sound_or_the_default(string? stored, HighlightSound expected)
	{
		await Assert.That(NotificationSounds.Sound(stored, HighlightSound.Chime)).IsEqualTo(expected);
	}

	[Test]
	[Arguments("bell", "Bell")]
	[Arguments("rain-pack/thunder", "rain-pack/thunder")]
	[Arguments("Rain/thunder", "Chime")]
	[Arguments("rain/thunder/extra", "Chime")]
	[Arguments("rain/", "Chime")]
	[Arguments("/api/wiki-assets/a/b.ogg", "Chime")]
	[Arguments("3", "Chime")]
	[Arguments(null, "Chime")]
	public async Task A_stored_choice_keeps_a_pack_sound_and_names_a_built_in_sound_its_own_way(string? stored, string expected)
	{
		await Assert.That(SoundChoice.Normalize(stored, "Chime")).IsEqualTo(expected);
	}

	[Test]
	public async Task A_pack_sound_choice_fits_the_stored_length()
	{
		var longest = $"{new string('a', 40)}/{new string('b', 40)}";

		await Assert.That(SoundChoice.IsPack(longest)).IsTrue();
		await Assert.That(longest.Length).IsEqualTo(PlayPreferences.SoundMaxLength);
		await Assert.That(SoundChoice.IsPack($"{new string('a', 41)}/b")).IsFalse();
	}
}
