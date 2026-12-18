using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Generated;
using SharpMUSH.Documentation;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The help topic for each <c>@config</c> option: the topic an option declares (the compatibility options
/// name their <c>compatibility config</c> section), else the topic whose list line documents it. Read from
/// the help as it stands, an in-memory index, so a reindex or a plugin's help coming or going shows at once.
/// </summary>
public static class ConfigOptionHelp
{
	/// <summary>Option name, as <c>@config</c> spells it, to help topic; an option the help names nowhere is left out.</summary>
	public static async Task<IReadOnlyDictionary<string, string>> TopicsAsync(IHelpTopicResolver resolver)
	{
		var entries = new List<KeyValuePair<string, string>>();
		foreach (var topic in await resolver.ListTopicsAsync("help"))
		{
			if (await resolver.GetExactAsync("help", topic) is { } entry)
			{
				entries.Add(new(topic, entry.Markdown));
			}
		}

		var documented = ConfigHelpTopics.Read(entries);
		var topics = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var option in ConfigMetadata.PropertyMetadata.Values)
		{
			if (TopicFor(option, documented) is { } topic)
			{
				topics[option.Name] = topic;
			}
		}

		return topics;
	}

	/// <summary>The option's declared topic, else the one its help line is in.</summary>
	public static string? TopicFor(SharpConfigAttribute option, IReadOnlyDictionary<string, string> documented)
		=> option.HelpTopic ?? documented.GetValueOrDefault(option.Name);
}
