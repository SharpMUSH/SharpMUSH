using SharpMUSH.Documentation;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The help topic for each <c>@config</c> option, read once from the game's help so the portal can
/// link every option to it.
/// </summary>
public sealed class ConfigHelpTopicIndex(IHelpTopicResolver resolver)
{
	private readonly Lazy<Task<IReadOnlyDictionary<string, string>>> _topics = new(() => ReadAsync(resolver));

	/// <summary>Option name (as <c>@config</c> spells it) to help topic.</summary>
	public Task<IReadOnlyDictionary<string, string>> TopicsAsync() => _topics.Value;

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
