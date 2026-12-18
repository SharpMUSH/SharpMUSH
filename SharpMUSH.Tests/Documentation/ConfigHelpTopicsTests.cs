using SharpMUSH.Client.Pages.Admin;
using SharpMUSH.Configuration.Generated;
using SharpMUSH.Documentation;
using SharpMUSH.Implementation.Services;

namespace SharpMUSH.Tests.Documentation;

/// <summary>
/// Every <c>@config</c> option is linked from the portal to the help topic that documents it, so each
/// one must have a topic the help serves.
/// </summary>
public class ConfigHelpTopicsTests
{
	private static (Helpfiles Help, IReadOnlyDictionary<string, string> Topics) Read()
	{
		var helpfiles = new Helpfiles(TestPaths.Helpfiles);
		helpfiles.Index();
		return (helpfiles, ConfigHelpTopics.Read(helpfiles.IndexedHelp));
	}

	[Test]
	public async Task EveryOptionHasAHelpTopicTheHelpServes()
	{
		var (help, topics) = Read();

		var missing = ConfigMetadata.PropertyMetadata.Values
			.Where(option => ConfigOptionHelp.TopicFor(option, topics) is not { } topic || help.FindEntry(topic) is null)
			.Select(option => option.Name)
			.Order(StringComparer.Ordinal)
			.ToList();

		await Assert.That(string.Join(" ", missing)).IsEmpty();
	}

	[Test]
	public async Task AnOptionThatOnlySaysSeeLinksToThatTopic()
	{
		var (_, topics) = Read();

		await Assert.That(topics["attribute_tree_display"]).IsEqualTo("attribute trees display");
		await Assert.That(topics["empty_attrs"]).IsEqualTo("@config attribs");
	}

	[Test]
	public async Task ALineNamingSeveralOptionsDocumentsEachOfThem()
	{
		var topics = ConfigHelpTopics.Read([new("@config net", "- `ip_addr=<string>` and `ssl_ip_addr=<string>`: ignored.\n- `a_log`, `b_log` and `c_log`: ignored.")]);

		await Assert.That(topics.Keys.Order(StringComparer.Ordinal)).IsEquivalentTo(["a_log", "b_log", "c_log", "ip_addr", "ssl_ip_addr"]);
	}

	/// <summary>The Database settings page links its one setting's topic by name.</summary>
	[Test]
	public async Task TheDatabaseSettingsPageLinksTheSeparatorsTopic()
	{
		var (_, topics) = Read();

		await Assert.That(topics["attribute_tree_separators"]).IsEqualTo(DatabaseSettings.HelpTopic);
	}
}
