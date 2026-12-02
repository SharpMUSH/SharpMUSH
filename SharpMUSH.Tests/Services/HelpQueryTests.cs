using NSubstitute;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <c>help/query</c>'s reading of SQLite FTS5 query syntax, over a small corpus of its own.
/// </summary>
public class HelpQueryTests
{
	private static readonly Dictionary<string, string> Corpus = new(StringComparer.OrdinalIgnoreCase)
	{
		["cos()"] = "Returns the **cosine** of an angle.",
		["tan()"] = "Returns the tangent of an angle; the angle is treated as radians.",
		["@attribute"] = "Defines a standard attribute. A player or a wizard may read it.",
		["far apart"] = "A player walks one two three four five six seven eight nine ten eleven twelve to the wizard.",
		["café"] = "The Café serves coffee.",
	};

	private static IHelpTopicResolver Resolver()
	{
		var resolver = Substitute.For<IHelpTopicResolver>();
		resolver.ListTopicsAsync("help")
			.Returns(ValueTask.FromResult<IReadOnlyList<string>>(Corpus.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList()));
		resolver.GetExactAsync("help", Arg.Any<string>())
			.Returns(call => ValueTask.FromResult(Corpus.TryGetValue(call.ArgAt<string>(1), out var body)
				? new HelpEntry(call.ArgAt<string>(1), body)
				: null));
		return resolver;
	}

	private static async Task<IReadOnlyList<string>> TopicsFor(string query) =>
		(await HelpQuery.Parse(query).Expect<HelpQuery>().SearchAsync(Resolver(), "help")).Select(match => match.Topic).ToList();

	[Test]
	[Arguments("cosine OR tangent", new[] { "cos()", "tan()" })]
	[Arguments("angle", new[] { "cos()", "tan()" })]
	[Arguments("angle cosine", new[] { "cos()" })]
	[Arguments("angle AND cosine", new[] { "cos()" })]
	[Arguments("angle NOT cosine", new[] { "tan()" })]
	[Arguments("\"treated as\"", new[] { "tan()" })]
	[Arguments("\"as treated\"", new string[0])]
	[Arguments("cos*", new[] { "cos()" })]
	[Arguments("\"@attrib\"*", new[] { "@attribute" })]
	[Arguments("COSINE", new[] { "cos()" })]
	[Arguments("cafe", new[] { "café" })]
	[Arguments("(cosine OR tangent) NOT radians", new[] { "cos()" })]
	[Arguments("angle OR player NOT wizard", new[] { "cos()", "tan()" })]
	[Arguments("player or", new[] { "@attribute" })]
	[Arguments("cos* + \"of an angle\"", new[] { "cos()" })]
	[Arguments("angle NOT cosine radians", new[] { "cos()", "tan()" })]
	[Arguments("angle NOT cosine AND radians", new[] { "tan()" })]
	[Arguments("cosine OR angle radians", new[] { "cos()", "tan()" })]
	public async Task MatchesAsFts5Does(string query, string[] expected)
	{
		await Assert.That(await TopicsFor(query)).IsEquivalentTo(expected);
	}

	[Test]
	[Arguments("NEAR(player wizard)", new[] { "@attribute" })]
	[Arguments("NEAR(player wizard, 20)", new[] { "@attribute", "far apart" })]
	[Arguments("NEAR(wizard player, 15)", new[] { "@attribute", "far apart" })]
	[Arguments("NEAR(player wizard, 14)", new[] { "@attribute" })]
	[Arguments("NEAR(\"defines a standard attribute\" \"a standard\" player, 1)", new string[0])]
	[Arguments("NEAR(\"defines a standard attribute\" \"a standard\" player, 2)", new[] { "@attribute" })]
	public async Task NearCountsTheWordsBetween(string query, string[] expected)
	{
		await Assert.That(await TopicsFor(query)).IsEquivalentTo(expected);
	}

	[Test]
	[Arguments("\"unclosed")]
	[Arguments("cosine AND")]
	[Arguments("(cosine")]
	[Arguments("cosine)")]
	[Arguments("NEAR(player wizard, many)")]
	[Arguments("OR")]
	[Arguments("player OR")]
	[Arguments("NEAR(cosine tangent +)")]
	[Arguments("cosine +")]
	public async Task RefusesWhatFts5CannotRead(string query)
	{
		await Assert.That(HelpQuery.Parse(query) is HelpQuery).IsFalse();
	}

	[Test]
	public async Task SnippetUnderlinesTheMatchAndMarksWhatIsLeftOut()
	{
		var match = (await HelpQuery.Parse("wizard").Expect<HelpQuery>().SearchAsync(Resolver(), "help"))
			.Single(found => found.Topic == "far apart");

		await Assert.That(match.Snippet.ToPlainText()).IsEqualTo("...six seven eight nine ten eleven twelve to the wizard.");
		await Assert.That(match.Snippet.Render(MarkupFormat.Ansi)).Contains("\e[4mwizard");
	}

	[Test]
	public async Task SnippetOfAShortEntryIsTheWholeTextWithoutMarkdown()
	{
		var match = (await HelpQuery.Parse("cosine").Expect<HelpQuery>().SearchAsync(Resolver(), "help")).Single();

		await Assert.That(match.Snippet.ToPlainText()).IsEqualTo("Returns the cosine of an angle.");
	}
}
