using System.Text.Json;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>The unread mark's settings: which sources the tab's count holds, and the value the account keeps them as.</summary>
public class TabBadgeTests
{
	private static string Default(string key) => PlayPreferences.Group.Find(key) is PackagePreferenceSpec spec ? spec.Default ?? "" : "";

	private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

	[Test]
	public async Task The_declared_defaults_are_the_ones_play_starts_with()
	{
		await Assert.That(Default(PlayPreferences.Badge)).IsEqualTo(TabBadgeSettings.Default.On ? "1" : "0");
		await Assert.That(TabBadgeSettings.Parse(Json(Default(PlayPreferences.BadgeSources)))).IsEmpty();
	}

	[Test]
	public async Task Pages_mail_and_applications_count_until_turned_off_and_channel_lines_once_turned_on()
	{
		var settings = TabBadgeSettings.Default;

		await Assert.That(settings.Counts(TabBadgeSources.Pages)).IsTrue();
		await Assert.That(settings.Counts(TabBadgeSources.Mail)).IsTrue();
		await Assert.That(settings.Counts(TabBadgeSources.App("boards"))).IsTrue();
		await Assert.That(settings.Counts(TabBadgeSources.Channels)).IsFalse();
	}

	[Test]
	public async Task A_switch_reads_back_as_set_and_leaves_the_others_as_they_were()
	{
		var stored = TabBadgeSettings.Default.With(TabBadgeSources.Channels, true);
		var settings = TabBadgeSettings.Default with { Sources = TabBadgeSettings.Parse(stored) };
		var again = settings with { Sources = TabBadgeSettings.Parse(settings.With(TabBadgeSources.App("boards"), false)) };

		await Assert.That(again.Counts(TabBadgeSources.Channels)).IsTrue();
		await Assert.That(again.Counts(TabBadgeSources.App("boards"))).IsFalse();
		await Assert.That(again.Counts(TabBadgeSources.Pages)).IsTrue();
	}

	[Test]
	[Arguments("[]")]
	[Arguments("\"pages\"")]
	[Arguments("{\"pages\":1,\"mail\":\"no\",\"\":false}")]
	public async Task A_stored_value_that_is_not_switches_reads_as_none_set(string stored)
	{
		await Assert.That(TabBadgeSettings.Parse(Json(stored))).IsEmpty();
	}

	[Test]
	public async Task Lines_count_by_their_source_and_every_other_line_only_shows_the_dot()
	{
		var settings = TabBadgeSettings.Default with { Sources = TabBadgeSettings.Parse(Json("{\"pages\":false,\"channels\":true}")) };

		await Assert.That(settings.Counts(TerminalLineComm.Page)).IsFalse();
		await Assert.That(settings.Counts(TerminalLineComm.Channel)).IsTrue();
		await Assert.That(settings.Counts(TerminalLineComm.None)).IsFalse();
	}
}
