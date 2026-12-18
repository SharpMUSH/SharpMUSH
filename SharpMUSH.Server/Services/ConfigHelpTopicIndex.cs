using SharpMUSH.Documentation;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The help topic for each <c>@config</c> option, so the portal can link every option to it. It is
/// read from the help as it stands at each request (an in-memory index), so a reindex, or a plugin's
/// help coming or going, is reflected at once.
/// </summary>
public sealed class ConfigHelpTopicIndex(IHelpTopicResolver resolver)
{
	/// <summary>Option name (as <c>@config</c> spells it) to help topic.</summary>
	public async Task<IReadOnlyDictionary<string, string>> TopicsAsync()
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
