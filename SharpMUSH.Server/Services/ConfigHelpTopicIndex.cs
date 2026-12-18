using SharpMUSH.Documentation;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The help topic for each <c>@config</c> option, read once from the game's help so the portal can
/// link every option to it.
/// </summary>
public sealed class ConfigHelpTopicIndex(IHelpTopicResolver resolver)
{
	private IReadOnlyDictionary<string, string>? _topics;

	/// <summary>
	/// Option name (as <c>@config</c> spells it) to help topic. A map read before the help was indexed
	/// is empty and is not kept, so a later request reads the help again.
	/// </summary>
	public async Task<IReadOnlyDictionary<string, string>> TopicsAsync()
	{
		if (_topics is { } topics)
		{
			return topics;
		}

		var read = await ReadAsync(resolver);
		if (read.Count > 0)
		{
			_topics = read;
		}

		return read;
	}

	private static async Task<IReadOnlyDictionary<string, string>> ReadAsync(IHelpTopicResolver resolver)
	{
		var entries = new List<KeyValuePair<string, string>>();
		foreach (var topic in await resolver.ListTopicsAsync("help"))
		{
			if (await resolver.GetExactAsync("help", topic) is { } entry)
			{
				entries.Add(new(topic, entry.Markdown));
			}
		}

		return ConfigHelpTopics.Read(entries);
	}
}
