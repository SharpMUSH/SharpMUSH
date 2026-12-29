extern alias ScenePlugin;
extern alias DiscordPlugin;
extern alias LspPlugin;
extern alias McpPlugin;
extern alias WorldPlugin;
extern alias TabletopPlugin;

using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Documentation;
using SharpMUSH.Library.Plugins;

namespace SharpMUSH.Tests.Documentation;

/// <summary>
/// The release each function and command arrived in, as its help topic declares it with <c>since</c>: a version that has
/// a section in <c>CHANGELOG.md</c>, or <c>unreleased</c> until the release that ships it. The documentation sites show it
/// under the topic's heading.
/// </summary>
public class HelpSinceTests
{
	private static readonly PluginBase[] Plugins =
	[
		new ScenePlugin::SharpMUSH.Plugins.Scene.ScenePlugin(),
		new DiscordPlugin::SharpMUSH.Plugins.Discord.DiscordPlugin(),
		new LspPlugin::SharpMUSH.Plugins.Lsp.LspPlugin(),
		new McpPlugin::SharpMUSH.Plugins.Mcp.McpPlugin(),
		new WorldPlugin::SharpMUSH.Plugins.World.WorldPlugin(),
		new TabletopPlugin::SharpMUSH.Plugins.Tabletop.TabletopPlugin()
	];

	private static readonly Lazy<IReadOnlyList<HelpArticleParser.ParsedArticle>> Articles = new(() =>
	{
		var repository = new DirectoryInfo(TestPaths.RepositoryRoot);
		return HelpExport.Build(HelpExport.EngineHelp(repository), HelpExport.ShippedPlugins(repository))
			.SelectMany(file => HelpArticleParser.Parse(file.Markdown, HelpExport.Corpus))
			.ToList();
	});

	/// <summary>Each lookup's release, found as the game finds the topic: the first article to name it wins.</summary>
	private static Dictionary<string, string?> SinceByLookup()
	{
		var since = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		foreach (var parsed in Articles.Value)
		{
			var article = parsed.Article;
			foreach (var lookup in new[] { article.Lookup }.Concat(article.Aliases).Concat(parsed.Redirects.Keys))
			{
				since.TryAdd(lookup, parsed.Since);
			}
			foreach (var section in article.Sections)
			{
				foreach (var lookup in new[] { section.Lookup }.Concat(section.Aliases))
				{
					since.TryAdd(lookup, parsed.SinceOf(section.Id));
				}
			}
		}
		return since;
	}

	[Test]
	public async Task EveryRegisteredFunctionAndCommandSaysWhichReleaseItCameIn()
	{
		var since = SinceByLookup();
		string? Release(params string[] lookups) =>
			lookups.Select(lookup => since.TryGetValue(lookup, out var value) ? value : null).FirstOrDefault(value => value is not null);

		var functions = RegistryInventory.Functions.Select(entry => entry.Name)
			.Concat(Plugins.SelectMany(plugin => plugin.GetFunctions().Select(definition => definition.Attribute.Name)));
		var commands = RegistryInventory.Commands.Select(entry => entry.Name)
			.Concat(Plugins.SelectMany(plugin => plugin.GetCommands().Select(definition => definition.Attribute.Name)));

		var undated = functions.Where(name => Release($"{name}()", name) is null).Select(name => $"{name}()")
			.Concat(commands.Where(name => Release(name) is null))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Order(StringComparer.OrdinalIgnoreCase)
			.ToList();

		await Assert.That(undated).IsEmpty()
			.Because($"a new function or command's help says it is new: \"since\": \"{HelpArticleParser.Unreleased}\" in its "
				+ $"help-article block (or its section's), or <!-- since: {HelpArticleParser.Unreleased} --> under its heading "
				+ "in a file without one");
	}

	[Test]
	public async Task EveryReleaseAHelpTopicNamesIsInTheChangelog()
	{
		var changelog = await File.ReadAllTextAsync(Path.Join(TestPaths.RepositoryRoot, "CHANGELOG.md"));
		var releases = Regex.Matches(changelog, @"^## \[(?<version>[^\]]+)\]", RegexOptions.Multiline)
			.Select(match => match.Groups["version"].Value)
			.Where(version => !version.Equals("Unreleased", StringComparison.OrdinalIgnoreCase))
			.Append(HelpArticleParser.Unreleased)
			.ToHashSet(StringComparer.Ordinal);

		var unknown = Articles.Value
			.SelectMany(parsed => new[] { (Topic: parsed.Article.Lookup, Since: parsed.Since) }
				.Concat(parsed.SectionSince.Select(pair => (Topic: $"{parsed.Article.Lookup}#{pair.Key}", Since: (string?)pair.Value))))
			.Where(item => item.Since is not null && !releases.Contains(item.Since))
			.Select(item => $"{item.Topic}: {item.Since}")
			.ToList();

		await Assert.That(unknown).IsEmpty();
	}

	[Test]
	public async Task AnArticleAndItsSectionsDeclareTheirReleases()
	{
		var parsed = HelpArticleParser.Parse("""
			<!-- help-article
			{"corpus":"help","id":"sample","lookup":"sample()","since":"1.0.3","aliases":[],
			 "sections":[{"id":"other","heading":"other()","lookup":"other()","since":"unreleased"},
			 {"id":"notes","heading":"Notes","lookup":"sample notes"}]}
			-->
			# sample()
			Overview.
			## other()
			Other.
			## Notes
			Notes.
			""", "help").Single();

		await Assert.That(parsed.Since).IsEqualTo("1.0.3");
		await Assert.That(parsed.SinceOf("other")).IsEqualTo(HelpArticleParser.Unreleased);
		await Assert.That(parsed.SinceOf("notes")).IsEqualTo("1.0.3");
	}

	[Test]
	public async Task ATopicWithoutABlockDeclaresItsReleaseUnderItsHeadingsAndDoesNotShowIt()
	{
		var parsed = HelpArticleParser.Parse("""
			# first()
			# alias()
			<!-- since: 1.1.6 -->
			`first(<list>)`

			# second()
			`second(<list>)`
			""", "help");

		await Assert.That(parsed[0].Since).IsEqualTo("1.1.6");
		await Assert.That(parsed[0].Article.Overview).DoesNotContain("since");
		await Assert.That(parsed[0].Article.Overview).IsEqualTo("# first()\n`first(<list>)`");
		await Assert.That(parsed[1].Since).IsNull();
	}

	[Test]
	[Arguments("""{"corpus":"help","id":"bad","lookup":"bad()","since":"v1.0.3","aliases":[],"sections":[]}""")]
	[Arguments("""{"corpus":"help","id":"bad","lookup":"bad()","since":"next","aliases":[],"sections":[]}""")]
	[Arguments("""{"corpus":"help","id":"bad","lookup":"bad()","aliases":[],"sections":[{"id":"s","heading":"S","lookup":"bad s","since":"1.0"}]}""")]
	public async Task AReleaseMustBeAVersionOrUnreleased(string metadata)
	{
		var markdown = $"<!-- help-article\n{metadata}\n-->\n# bad()\nText.\n" + (metadata.Contains("\"S\"") ? "## S\nMore.\n" : "");

		await Assert.That(() => HelpArticleParser.Parse(markdown, "help")).Throws<InvalidDataException>();
		await Assert.That(() => HelpArticleParser.Parse("# bad()\n<!-- since: 1.0 -->\nText.\n", "help")).Throws<InvalidDataException>();
	}

	[Test]
	public async Task TheExportManifestCarriesEachRelease()
	{
		var manifest = JsonDocument.Parse(HelpExport.Manifest(
			[new HelpExport.ExportedFile("wsjson-function.md", null,
				await File.ReadAllTextAsync(Path.Join(TestPaths.Helpfiles.FullName, "wsjson-function.md"))),
			 new HelpExport.ExportedFile("channel-functions.md", null,
				await File.ReadAllTextAsync(Path.Join(TestPaths.Helpfiles.FullName, "channel-functions.md")))]));
		var articles = manifest.RootElement.EnumerateArray().ToList();

		await Assert.That(articles[0].GetProperty("since").GetString()).IsEqualTo("1.0.3");
		await Assert.That(articles[1].TryGetProperty("since", out _)).IsFalse()
			.Because("an article that only groups functions has no release of its own");
		await Assert.That(articles[1].GetProperty("sections")[0].GetProperty("since").GetString()).IsEqualTo("0.9.0");
	}
}
