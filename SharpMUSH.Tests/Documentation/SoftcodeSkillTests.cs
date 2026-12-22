extern alias ScenePlugin;
extern alias DiscordPlugin;
extern alias LspPlugin;
extern alias McpPlugin;
extern alias WorldPlugin;

using System.Text.RegularExpressions;
using SharpMUSH.Documentation;
using SharpMUSH.Library.Plugins;

namespace SharpMUSH.Tests.Documentation;

/// <summary>
/// The softcode skill (<c>.claude/skills/writing-sharpmush-softcode</c>) against the engine it teaches: the functions,
/// commands and help topics it names exist, its files link up, its main file stays short, and the copy other agents
/// read is the same. SharpMUSH.Guide publishes the same folder, copied from the help-export branch.
/// </summary>
public partial class SoftcodeSkillTests
{
	private const string Skill = "writing-sharpmush-softcode";

	/// <summary>Anthropic's guidance for a skill's main file; detail belongs in <c>references/</c>.</summary>
	private const int MainFileLineLimit = 500;

	private static readonly DirectoryInfo Source = new(Path.Join(TestPaths.RepositoryRoot, ".claude", "skills", Skill));
	private static readonly DirectoryInfo Copy = new(Path.Join(TestPaths.RepositoryRoot, ".agents", "skills", Skill));

	private static readonly PluginBase[] Plugins =
	[
		new ScenePlugin::SharpMUSH.Plugins.Scene.ScenePlugin(),
		new DiscordPlugin::SharpMUSH.Plugins.Discord.DiscordPlugin(),
		new LspPlugin::SharpMUSH.Plugins.Lsp.LspPlugin(),
		new McpPlugin::SharpMUSH.Plugins.Mcp.McpPlugin(),
		new WorldPlugin::SharpMUSH.Plugins.World.WorldPlugin()
	];

	/// <summary>Names written like a call that are not functions, with the reason.</summary>
	private static readonly Dictionary<string, string> NotFunctions = new(StringComparer.OrdinalIgnoreCase)
	{
		["a"] = "a stand-in in a()[b()]",
		["b"] = "a stand-in in a()[b()]",
		["smile"] = "the example of an unknown name",
		["roster"] = "the example of a game's own @function",
		["parse_boolean"] = "PennMUSH's own C function"
	};

	[Test]
	public async Task EveryFunctionItNamesExists()
	{
		var known = RegistryInventory.FunctionNamesWithAliases()
			.Concat(Plugins.SelectMany(plugin => plugin.GetFunctions()).Select(definition => definition.Attribute.Name))
			.Concat(NotFunctions.Keys)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		await Assert.That(Unknown(FunctionCall(), known)).IsEmpty();
	}

	[Test]
	public async Task EveryCommandItNamesExists()
	{
		// A predefined attribute such as @describe is set with a command of its own name, which only the help lists.
		var known = RegistryInventory.CommandNamesWithAliases()
			.Concat(Plugins.SelectMany(plugin => plugin.GetCommands()).Select(definition => definition.Attribute.Name))
			.Concat(Indexed(TestPaths.Helpfiles).IndexedHelp.Keys)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		await Assert.That(Unknown(AtCommand(), known)).IsEmpty();
	}

	[Test]
	public async Task EveryHelpTopicItNamesExists()
	{
		var help = Plugins
			.Select(plugin => new DirectoryInfo(Path.Join(TestPaths.RepositoryRoot, plugin.GetType().Assembly.GetName().Name!, "help")))
			.Where(folder => folder.Exists)
			.Prepend(TestPaths.Helpfiles)
			.Select(Indexed)
			.ToList();

		var missing = Files(Source)
			.SelectMany(file => HelpTopic().Matches(File.ReadAllText(file.FullName))
				.Select(match => match.Groups["topic"].Value)
				.Where(topic => !topic.Contains('<') && !help.Any(index => index.FindEntry(topic) is not null))
				.Select(topic => $"{file.Name}: help {topic}"))
			.Distinct()
			.ToList();

		await Assert.That(missing).IsEmpty();
	}

	[Test]
	public async Task EveryReferenceFileIsLinkedFromTheMainFileAndEveryLinkLeadsToAFile()
	{
		var main = Path.Join(Source.FullName, "SKILL.md");
		var linked = Links(main).ToHashSet(StringComparer.Ordinal);
		var references = Source.EnumerateDirectories("references").Single().EnumerateFiles().Select(file => file.FullName);

		await Assert.That(references.Where(file => !linked.Contains(file))).IsEmpty();
		await Assert.That(Files(Source).SelectMany(file => Links(file.FullName)).Where(link => !File.Exists(link))).IsEmpty();
	}

	[Test]
	public async Task TheMainFileStaysShort() =>
		await Assert.That(File.ReadLines(Path.Join(Source.FullName, "SKILL.md")).Count()).IsLessThan(MainFileLineLimit);

	/// <summary>To fix: <c>rm -r .agents/skills/&lt;skill&gt; &amp;&amp; cp -r .claude/skills/&lt;skill&gt; .agents/skills/</c>.</summary>
	[Test]
	public async Task TheCopyOtherAgentsReadIsTheSame() =>
		await Assert.That(Contents(Copy)).IsEquivalentTo(Contents(Source));

	/// <summary>An attribute path inside single backticks ends the code early; it needs double ones.</summary>
	[Test]
	public async Task EveryBacktickIsPartOfAPair()
	{
		var broken = Files(Source)
			.SelectMany(file => Fence().Replace(File.ReadAllText(file.FullName), "").Split('\n')
				.Where(line => InlineCode().Replace(line, "").Contains('`'))
				.Select(line => $"{file.Name}: {line}"))
			.ToList();

		await Assert.That(broken).IsEmpty();
	}

	private static List<string> Unknown(Regex name, HashSet<string> known) =>
		Files(Source)
			.SelectMany(file => Code(File.ReadAllText(file.FullName))
				.SelectMany(code => name.Matches(code))
				.Select(match => match.Groups["name"].Value)
				.Where(found => !known.Contains(found))
				.Select(found => $"{file.Name}: {found}"))
			.Distinct()
			.ToList();

	/// <summary>The fenced blocks and inline code of a Markdown file; prose names nothing to check.</summary>
	private static IEnumerable<string> Code(string markdown) =>
		Fence().Matches(markdown).Concat(InlineCode().Matches(Fence().Replace(markdown, "")))
			.Where(match => match.Groups["language"].Value is not "yaml")
			.Select(match => match.Groups["code"].Value);

	private static IEnumerable<string> Links(string file) =>
		MarkdownLink().Matches(File.ReadAllText(file))
			.Select(match => Path.GetFullPath(Path.Join(Path.GetDirectoryName(file), match.Groups["path"].Value)));

	private static List<string> Contents(DirectoryInfo folder) =>
		[.. Files(folder).Select(file => $"{Path.GetRelativePath(folder.FullName, file.FullName)}\n{File.ReadAllText(file.FullName)}")];

	private static IEnumerable<FileInfo> Files(DirectoryInfo folder) =>
		folder.EnumerateFiles("*", SearchOption.AllDirectories);

	private static Helpfiles Indexed(DirectoryInfo folder)
	{
		var helpfiles = new Helpfiles(folder);
		helpfiles.Index();
		return helpfiles;
	}

	[GeneratedRegex(@"^(?<fence>`{3,}|~{3,})(?<language>\w*)\n(?<code>.*?)^\k<fence>[`~]*[ \t]*$", RegexOptions.Singleline | RegexOptions.Multiline)]
	private static partial Regex Fence();

	/// <summary>As CommonMark has it: opened by a run of backticks, closed by the next run of the same length.</summary>
	[GeneratedRegex(@"(?<!`)(?<ticks>`+)(?!`)(?<code>.+?)(?<!`)\k<ticks>(?!`)")]
	private static partial Regex InlineCode();

	/// <summary>A name straight before a parenthesis, not part of an attribute path, a register or an escaped name.</summary>
	[GeneratedRegex(@"(?<![\w`\\%/<.-])(?<name>[A-Za-z]\w*)\(")]
	private static partial Regex FunctionCall();

	/// <summary>A command where one can start: at the start of the code, or after a separator or a <c>$</c>-pattern.</summary>
	[GeneratedRegex(@"(?:^|[\s;:={])(?<name>@[A-Za-z]\w*)(?![\w(])", RegexOptions.Multiline)]
	private static partial Regex AtCommand();

	[GeneratedRegex(@"`help (?<topic>[^`]+)`")]
	private static partial Regex HelpTopic();

	[GeneratedRegex(@"\]\((?<path>[\w./-]+\.md)\)")]
	private static partial Regex MarkdownLink();
}
