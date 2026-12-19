using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>The unread mark's settings: which lines the tab's count holds, and the values the account keeps them as.</summary>
public class TabBadgeTests
{
	private static string Default(string key) => PlayPreferences.Group.Find(key) is PackagePreferenceSpec spec ? spec.Default ?? "" : "";

	[Test]
	public async Task The_declared_defaults_are_the_ones_play_starts_with()
	{
		await Assert.That(Default(PlayPreferences.Badge)).IsEqualTo(TabBadgeSettings.Default.On ? "1" : "0");
		await Assert.That(Default(PlayPreferences.BadgeCount)).IsEqualTo(TabBadgeSettings.Stored(TabBadgeSettings.Default.Count));
	}

	[Test]
	public async Task Every_count_is_a_declared_value_and_reads_back_as_itself()
	{
		var stored = Enum.GetValues<TabBadgeCount>().Select(TabBadgeSettings.Stored).ToArray();

		await Assert.That(stored).IsEquivalentTo(PlayPreferences.BadgeCounts);
		foreach (var count in Enum.GetValues<TabBadgeCount>())
			await Assert.That(TabBadgeSettings.Parse(TabBadgeSettings.Stored(count))).IsEqualTo(count);
	}

	[Test]
	[Arguments("ALL", TabBadgeCount.All)]
	[Arguments("everything", TabBadgeCount.Pages)]
	[Arguments(null, TabBadgeCount.Pages)]
	public async Task A_stored_value_reads_as_its_count_or_the_default(string? stored, TabBadgeCount expected)
	{
		await Assert.That(TabBadgeSettings.Parse(stored)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(TabBadgeCount.Pages, true, false, false)]
	[Arguments(TabBadgeCount.PagesAndChannels, true, true, false)]
	[Arguments(TabBadgeCount.All, true, true, true)]
	[Arguments(TabBadgeCount.None, false, false, false)]
	public async Task Each_setting_counts_its_kinds_of_line(TabBadgeCount count, bool pages, bool channels, bool rest)
	{
		var settings = TabBadgeSettings.Default with { Count = count };

		await Assert.That(settings.Counts(TerminalLineComm.Page)).IsEqualTo(pages);
		await Assert.That(settings.Counts(TerminalLineComm.Channel)).IsEqualTo(channels);
		await Assert.That(settings.Counts(TerminalLineComm.None)).IsEqualTo(rest);
	}
}
