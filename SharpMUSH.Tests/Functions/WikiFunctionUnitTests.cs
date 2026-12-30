using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// Integration tests for the wiki() softcode functions, run against the seeded
/// wiki pages ("home" in main, "markdown_guide" in help) plus pages created here.
/// </summary>
public class WikiFunctionUnitTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.FunctionParser;
	private IWikiService WikiService => WebAppFactoryArg.Services.GetRequiredService<IWikiService>();

	private async Task<string> Eval(string expression) =>
		(await Parser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	[Test]
	public async Task Wiki_Title_ReturnsSeededHomeTitle()
	{
		await Assert.That(await Eval("wiki(home, title)")).IsEqualTo("Home");
	}

	[Test]
	public async Task Wiki_DefaultField_ReturnsPlainText()
	{
		var result = await Eval("wiki(home)");

		await Assert.That(result).Contains("Getting started");
		await Assert.That(result).DoesNotContain("##"); // markdown stripped
	}

	[Test]
	public async Task Wiki_NamespacePrefix_ResolvesHelpPage()
	{
		await Assert.That(await Eval("wiki(help:markdown_guide, title)")).IsEqualTo("Markdown Guide");
		await Assert.That(await Eval("wiki(help:Markdown Guide, namespace)")).IsEqualTo("help");
	}

	/// <summary>A page's place comes from its name: the nearest pages below it, and those above it that exist.</summary>
	[Test]
	public async Task Wiki_AboveAndSubpages_ListThePagesAroundOne()
	{
		var top = $"fn_house_{Guid.NewGuid():N}";
		foreach (var title in new[] { top, $"{top}/rules", $"{top}/rules/pets", $"{top}/rooms/attic" })
		{
			(await WikiService.CreateAsync(title, "text", "#1", WikiNamespace.Help)).Expect<WikiPage>();
		}

		await Assert.That(await Eval($"wiki(help:{top}, subpages)")).IsEqualTo($"help:{top}/rooms/attic help:{top}/rules");
		await Assert.That(await Eval($"wiki(help:{top}/rules/pets, above)")).IsEqualTo($"help:{top} help:{top}/rules");
		await Assert.That(await Eval($"wiki(help:{top}/rooms/attic, above)")).IsEqualTo($"help:{top}");
		await Assert.That(await Eval($"wiki(help:{top}, above)")).IsEmpty();
		await Assert.That(await Eval($"wiki(help:{top}/rules/pets, subpages)")).IsEmpty();
	}

	[Test]
	public async Task Wiki_UnknownPage_ReturnsError()
	{
		await Assert.That(await Eval("wiki(definitely_not_a_page)"))
			.IsEqualTo("#-1 NO SUCH WIKI PAGE");
	}

	[Test]
	public async Task Wiki_UnknownField_ReturnsError()
	{
		await Assert.That(await Eval("wiki(home, nonsense)"))
			.IsEqualTo("#-1 UNKNOWN WIKI FIELD");
	}

	[Test]
	public async Task Wiki_RevisionField_IsNumeric()
	{
		var revision = await Eval("wiki(home, revision)");

		await Assert.That(int.TryParse(revision, out var value)).IsTrue();
		await Assert.That(value).IsGreaterThanOrEqualTo(1);
	}

	[Test]
	public async Task WikiList_HelpNamespace_ContainsGuideReference()
	{
		var result = await Eval("wikilist(help)");

		await Assert.That(result).Contains("help:markdown_guide");
	}

	[Test]
	public async Task WikiList_UnknownNamespace_ReturnsError()
	{
		await Assert.That(await Eval("wikilist(bogus)"))
			.IsEqualTo("#-1 NO SUCH WIKI NAMESPACE");
	}

	[Test]
	public async Task WikiSearch_FindsPageByBody()
	{
		var created = await WikiService.CreateAsync(
			"Function Search Target", "Contains the plugh-marker token.", "#1");
		await Assert.That(created.Value).IsTypeOf<WikiPage>();

		var result = await Eval("wikisearch(plugh-marker)");

		await Assert.That(result).Contains("function_search_target");
	}

	/// <summary>Creates a page and unpublishes it, returning it.</summary>
	private async Task<WikiPage> SeedUnpublishedPageAsync(string title, string body)
	{
		var created = await WikiService.CreateAsync(title, body, "#1", WikiNamespace.Main, "en");
		var page = created.Expect<WikiPage>();

		var unpublished = await WikiService.SetMetadataAsync(page.Id, [], published: false);
		return unpublished.Expect<WikiPage>();
	}

	/// <remarks>
	/// Softcode is unauthenticated with respect to drafts exactly as it is with respect to draft
	/// translations, so <c>wikisearch()</c> must never disclose an unpublished page. The published control
	/// page shares the marker so this cannot pass by search simply finding nothing.
	/// </remarks>
	[Test]
	public async Task WikiSearch_DoesNotReturnUnpublishedPages()
	{
		var draft = await SeedUnpublishedPageAsync(
			"Fn Draft Search Target", "Contains the frotz-marker token.");
		var published = (await WikiService.CreateAsync(
			"Fn Published Search Target", "Also contains the frotz-marker token.", "#1")).Expect<WikiPage>();

		var result = await Eval("wikisearch(frotz-marker)");

		await Assert.That(result).Contains(published.Slug);
		await Assert.That(result)
			.DoesNotContain(draft.Slug)
			.Because("a draft's reference is as much of a disclosure as its body");
	}

	/// <remarks>
	/// <c>wiki()</c> already documented that softcode never sees drafts, but it only passed
	/// <c>includeDrafts: false</c> to the localization service — which filters draft <em>translations</em>
	/// and says nothing about the page's own published flag. Naming an unpublished page therefore returned
	/// its whole body to any softcode that asked.
	/// </remarks>
	[Test]
	public async Task Wiki_UnpublishedPageIsNotReachableFromSoftcode()
	{
		var draft = await SeedUnpublishedPageAsync(
			"Fn Draft Body Target", "Contains the xyzzy-fn-marker token.");

		await Assert.That(await Eval($"wiki({draft.Slug})")).IsEqualTo("#-1 NO SUCH WIKI PAGE");
		await Assert.That(await Eval($"wiki({draft.Slug},markdown)")).IsEqualTo("#-1 NO SUCH WIKI PAGE");
		await Assert.That(await Eval($"wiki({draft.Slug},title)"))
			.IsEqualTo("#-1 NO SUCH WIKI PAGE")
			.Because("a draft's metadata is as much of a disclosure as its body, which is why the answer "
				+ "is the same one an absent page gives rather than an empty field");
	}

	[Test]
	public async Task WikiSearch_MatchesTranslationBodiesAndStillReturnsReferences()
	{
		var created = await WikiService.CreateAsync(
			"Fn Translated Search Target", "en fn search body", "#1", WikiNamespace.Main, "en");
		var page = created.Expect<WikiPage>();
		var translated = await WikiService.UpsertTranslationAsync(
			page.Id, "fr", "Cible fn traduite", "corps avec vertugadin", "#1", null,
			published: true, expectedRevisionNumber: null);
		await Assert.That(translated.Value).IsTypeOf<WikiTranslation>();

		var result = await Eval("wikisearch(vertugadin)");

		// A reference is fully qualified in every listing surface, main namespace included, so the
		// expected answer here is "main:<slug>" rather than the bare slug.
		await Assert.That(result)
			.IsEqualTo($"main:{page.Slug}")
			.Because("wikisearch() returns references, never titles — a locale-aware search must widen what "
				+ "is found without changing the shape of the answer");
	}

	[Test]
	public async Task WikiSearch_DoesNotReturnPagesWhoseOnlyMatchIsADraftTranslation()
	{
		var created = await WikiService.CreateAsync(
			"Fn Draft Translation Target", "en draft-tr host body", "#1", WikiNamespace.Main, "en");
		var page = created.Expect<WikiPage>();
		await WikiService.UpsertTranslationAsync(
			page.Id, "fr", "Cible brouillon", "corps avec fanfreluche", "#1", null,
			published: false, expectedRevisionNumber: null);

		await Assert.That(await Eval("wikisearch(fanfreluche)"))
			.IsEqualTo(string.Empty)
			.Because("softcode has no reader to gate on, so a draft translation's body is unreachable from "
				+ "it exactly as wiki() already makes the draft itself unreachable");
	}

	[Test]
	public async Task WikiCategory_ListsThePagesInACategoryAndWikiNamesAPagesCategories()
	{
		var category = TestIsolationHelpers.GenerateUniqueName("FnCat");
		var key = WikiHelpers.CategoryKey(category);
		var member = (await WikiService.CreateAsync($"{category} Member", "body", "#1", WikiNamespace.Main, "en", [category, "Lore"]))
			.Expect<WikiPage>();
		var draft = (await WikiService.CreateAsync($"{category} Draft", "body", "#1", WikiNamespace.Main, "en", [category]))
			.Expect<WikiPage>();
		await WikiService.SetMetadataAsync(draft.Id, draft.Categories, published: false);
		var subcategory = (await WikiService.CreateAsync($"{category} Sub", "body", "#1", WikiNamespace.Category, "en", [category]))
			.Expect<WikiPage>();

		await Assert.That((await Eval($"wikicategory({category})")).Split(' '))
			.IsEquivalentTo(new[] { $"main:{member.Slug}", $"category:{subcategory.Slug}" });
		await Assert.That(await Eval($"wikicategory(category:{key})")).Contains($"main:{member.Slug}");
		await Assert.That(await Eval($"wiki(main:{member.Slug}, categories)")).IsEqualTo(string.Join(' ', member.Categories));
		await Assert.That(await Eval("wikicategory( )")).StartsWith("#-1");
	}

	[Test]
	public async Task WikiList_DoesNotReturnUnpublishedPages()
	{
		var draft = await SeedUnpublishedPageAsync("Fn Draft Listed Target", "draft listing body");

		var result = await Eval("wikilist(main)");

		await Assert.That(result).DoesNotContain(draft.Slug);
	}

	[Test]
	public async Task WikiRecent_DoesNotReturnUnpublishedPages()
	{
		// Freshly written, so it heads the UpdatedAt ordering the recent list is built from — if the filter
		// were missing this would be the first reference in the answer, not a borderline one.
		var draft = await SeedUnpublishedPageAsync("Fn Draft Recent Target", "draft recent body");

		var result = await Eval("wikirecent(50)");

		await Assert.That(result).DoesNotContain(draft.Slug);
	}

	[Test]
	public async Task WikiRecent_ReturnsReferences_AndValidatesCount()
	{
		var recent = await Eval("wikirecent()");
		await Assert.That(recent.Length).IsGreaterThan(0);

		var error = await Eval("wikirecent(9999)");
		await Assert.That(error).StartsWith("#-1");
	}

	/// <summary>Creates a page with one published French translation and returns its slug.</summary>
	private async Task<string> SeedTranslatedPageAsync(string title)
	{
		var created = await WikiService.CreateAsync(
			title, "en fn body", "#1", WikiNamespace.Main, "en");
		var page = created.Expect<WikiPage>();

		// Create-only: this is the first write for fr, so there is no revision to compare against.
		var translated = await WikiService.UpsertTranslationAsync(
			page.Id, "fr", $"{title} (fr)", "corps fn fr", "#1", null, published: true,
			expectedRevisionNumber: null);
		await Assert.That(translated.Value).IsTypeOf<WikiTranslation>();

		return page.Slug;
	}

	[Test]
	public async Task Wiki_ThirdArgumentSelectsTheLocale()
	{
		var slug = await SeedTranslatedPageAsync("Fn Locale Page");

		await Assert.That(await Eval($"wiki({slug},title,fr)")).IsEqualTo("Fn Locale Page (fr)");
		await Assert.That(await Eval($"wiki({slug},text,fr)")).Contains("corps fn fr");
	}

	[Test]
	public async Task Wiki_LocaleFieldReturnsTheServedLocale()
	{
		var slug = await SeedTranslatedPageAsync("Fn Served Locale Page");

		await Assert.That(await Eval($"wiki({slug},locale,fr)")).IsEqualTo("fr");
		await Assert.That(await Eval($"wiki({slug},locale,de)"))
			.IsEqualTo("en")
			.Because("the locale field reports what was served, which is how softcode detects a fallback");
	}

	[Test]
	public async Task Wiki_UnparseableLocaleFallsBackRatherThanErroring()
	{
		var slug = await SeedTranslatedPageAsync("Fn Bad Locale Page");

		await Assert.That(await Eval($"wiki({slug},text,not a locale)")).Contains("en fn body");
	}

	[Test]
	public async Task Wiki_DraftTranslationIsNeverReachableFromSoftcode()
	{
		var created = await WikiService.CreateAsync(
			"Fn Draft Locale Page", "en draft-host body", "#1",
			WikiNamespace.Main, "en");
		var page = created.Expect<WikiPage>();
		await WikiService.UpsertTranslationAsync(
			page.Id, "fr", "Brouillon fn", "corps brouillon fn", "#1", null, published: false,
			expectedRevisionNumber: null);

		await Assert.That(await Eval($"wiki({page.Slug},text,fr)"))
			.Contains("en draft-host body")
			.Because("softcode has no per-locale permission to check, so a draft is never reachable from it");
	}

	[Test]
	public async Task Wiki_FourArgumentsIsStillAnArgumentCountError()
	{
		// MaxArgs moved 2 → 3 for the locale; it must not have become unbounded.
		await Assert.That(await Eval("wiki(home,text,fr,extra)")).StartsWith("#-1");
	}

	/// <remarks>
	/// The design spec says <c>wikilist()</c> and <c>wikirecent()</c> "return localized titles". They do
	/// not return titles at all — they return page *references*, the canonical slug (or ns:slug),
	/// which is what makes their output a valid input to <c>wiki()</c> and <c>@wiki</c>. A slug has no
	/// locale dimension, so there is nothing here to localize, and localizing anyway would cost one
	/// translation lookup per row for output that is byte-identical. This test pins the contract so the
	/// spec sentence does not get "fixed" into a breaking change.
	/// </remarks>
	[Test]
	public async Task WikiList_ReturnsReferencesAndIsLocaleIndependent()
	{
		var slug = await SeedTranslatedPageAsync("Fn Listed Locale Page");

		var listed = await Eval("wikilist(main)");

		await Assert.That(listed).Contains(slug);
		await Assert.That(listed)
			.DoesNotContain("(fr)")
			.Because("a reference is a slug, never a title, so no locale can change it");
	}

	/// <remarks>
	/// <c>@wiki</c> renders a page's <c>[[wiki links]]</c> as clickable <c>@wiki &lt;page&gt;</c> command
	/// links. <c>wiki()</c> must not: its output goes to softcode, which can already decorate a page
	/// however the game wants, and silently attaching a command to text a game means to reuse elsewhere
	/// would take that choice away.
	/// </remarks>
	[Test]
	public async Task Wiki_WikiLinksAreNotRenderedAsCommandLinks()
	{
		var created = await WikiService.CreateAsync(
			"Fn Wiki Link Page", "See [[Getting Started]] for details.", "#1");
		var page = created.Expect<WikiPage>();

		var text = await Parser.EvaluateAsync(MarkupText.Plain($"wiki({page.Slug})"));
		var markdown = await Parser.EvaluateAsync(MarkupText.Plain($"wiki({page.Slug},markdown)"));

		await Assert.That(text.Render(MarkupFormat.Html)).DoesNotContain("xch_cmd");
		await Assert.That(text.Render(MarkupFormat.Pueblo)).DoesNotContain("XCH_CMD");
		await Assert.That(markdown.Render(MarkupFormat.Html)).DoesNotContain("xch_cmd");
		await Assert.That(markdown.ToPlainText())
			.Contains("[[Getting Started]]")
			.Because("the markdown field is the source as authored, not a rendering of it");
	}
}
