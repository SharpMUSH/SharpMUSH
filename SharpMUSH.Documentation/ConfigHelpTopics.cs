using System.Text.RegularExpressions;

namespace SharpMUSH.Documentation;

/// <summary>
/// Which help topic explains each <c>@config</c> option. An option is documented on a list line that
/// names it before the colon, such as <c>- `name=&lt;type&gt;`: ...</c> or
/// <c>- `name_a` and `name_b`: ...</c>; a line that says only <c>See [topic].</c> hands the option on to
/// that topic instead.
/// </summary>
public static partial class ConfigHelpTopics
{
	[GeneratedRegex(@"^- ((?:`[^`\n]+`(?:,? and |, )?)+):[ \t]*(.*)$", RegexOptions.Multiline)]
	private static partial Regex OptionLine();

	[GeneratedRegex(@"`([a-z0-9_]+)(?:=[^`]*)?`")]
	private static partial Regex OptionName();

	[GeneratedRegex(@"^See \[([^\]]+)\]\.?$")]
	private static partial Regex SeeOnly();

	/// <summary>
	/// Maps each option name, as <c>@config</c> spells it, to its topic. Where several topics carry the
	/// line, an <c>@config</c> topic wins, then the first by name.
	/// </summary>
	public static IReadOnlyDictionary<string, string> Read(IEnumerable<KeyValuePair<string, string>> topics)
	{
		var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var ordered = topics
			.OrderBy(topic => topic.Key.StartsWith("@config", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
			.ThenBy(topic => topic.Key, StringComparer.OrdinalIgnoreCase);
		foreach (var (topic, markdown) in ordered)
		{
			foreach (Match line in OptionLine().Matches(markdown))
			{
				var see = SeeOnly().Match(line.Groups[2].Value.Trim());
				foreach (Match name in OptionName().Matches(line.Groups[1].Value))
				{
					map.TryAdd(name.Groups[1].Value, see.Success ? see.Groups[1].Value : topic);
				}
			}
		}

		return map;
	}
}
