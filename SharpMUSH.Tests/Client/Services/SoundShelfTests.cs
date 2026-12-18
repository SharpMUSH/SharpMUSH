using System.Text.Json;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// The sound picker's sounds: every one of the portal's own has a tile, a search finds a sound by its name, its pack or
/// its search words, and an alert rule keeps a pack's sound as it keeps one of the portal's.
/// </summary>
public class SoundShelfTests
{
	private static readonly SoundPack Rain = new("rain", "Rain Sounds", "rain-sounds",
		[new PackSound("thunder", "Thunder", "/a/thunder.ogg", "⛈️", ["storm", "loud"])]);

	private static SoundEntry Thunder => new("rain/thunder", "Thunder", "⛈️", ["storm", "loud"], Rain);

	[Test]
	public async Task Every_one_of_the_portals_own_sounds_has_a_tile_with_an_emoji()
	{
		await Assert.That(SoundShelf.BuiltInEntries.Select(e => e.Choice).ToArray())
			.IsEquivalentTo(Enum.GetNames<HighlightSound>(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(SoundShelf.BuiltInEntries.All(e => e.Emoji.Length > 0 && e.Pack is null)).IsTrue();
	}

	[Test]
	[Arguments("thun", true)]
	[Arguments("THUNDER", true)]
	[Arguments("storm", true)]
	[Arguments("rain", true)]
	[Arguments("rain storm", true)]
	[Arguments("sounds", true)]
	[Arguments("under", false)]
	[Arguments("storm bird", false)]
	[Arguments("", true)]
	public async Task A_search_finds_a_sound_by_the_start_of_a_word(string query, bool found)
	{
		await Assert.That(SoundShelf.Matches(Thunder, "Thunder", query)).IsEqualTo(found);
	}

	[Test]
	public async Task A_rule_keeps_a_packs_sound_and_reads_the_portals_own_without_case()
	{
		var stored = JsonSerializer.Deserialize<JsonElement[]>("""
			[{"id":"a","pattern":"Ann","sound":"rain/thunder"},
			 {"id":"b","pattern":"Bo","sound":"chime"},
			 {"id":"c","pattern":"Cy"},
			 {"id":"d","pattern":"Di","sound":"Siren"}]
			""")!;

		var rules = HighlightRules.Read(stored);

		await Assert.That(rules.Select(r => (r.Id, r.Sound)).ToArray())
			.IsEquivalentTo(new[] { ("a", "rain/thunder"), ("b", "Chime"), ("c", "None") }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("a sound that is neither the portal's nor a pack sound's name leaves its rule out, as any unknown choice does");
	}

	[Test]
	public async Task A_rule_saved_with_one_of_the_portals_own_sounds_writes_it_by_name_as_before()
	{
		var json = JsonSerializer.Serialize(new HighlightRule("a", "Ann", Sound: "Knock"), JsonSerializerOptions.Web);

		await Assert.That(json).Contains("\"sound\":\"Knock\"");
	}
}
