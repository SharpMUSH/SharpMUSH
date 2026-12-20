using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages.Admin.Themes;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>Serves the themes API and the portal's parts CSS, as the server and the portal's own files would.</summary>
file sealed class ThemesHandler(string themes) : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		var css = path.StartsWith("css/themes/", StringComparison.Ordinal) ? Path.Join(ClientSource.ThemePartsRoot, Path.GetFileName(path)) : null;
		return Task.FromResult(path == "api/themes"
			? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(themes, Encoding.UTF8, "application/json") }
			: css is not null && File.Exists(css)
				? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(File.ReadAllText(css), Encoding.UTF8, "text/css") }
				: new HttpResponseMessage(HttpStatusCode.NotFound));
	}
}

/// <summary>
/// The theme editor on a game with a theme style package: the package's choice joins its setting's menu, and a theme
/// that uses it says which package the choice comes from.
/// </summary>
public class AdminThemesPackageChoiceTests : TrackingBunitContext
{
	private static readonly ThemeStyleChoice Sway = new(ThemeStyles.Motion, "sway", "Sway", "gentle-motion")
	{
		Description = "The current line's marker rocks gently.",
		Css = ":scope { --select-mark-motion: none; }"
	};

	public AdminThemesPackageChoiceTests()
	{
		var own = BuiltInThemes.Fantasy with
		{
			Id = "own",
			Name = "Own",
			BuiltIn = false,
			Tokens = new Dictionary<string, string>(BuiltInThemes.Fantasy.Tokens) { [ThemeStyles.Motion] = "gentle-motion/sway" }
		};
		var json = JsonSerializer.Serialize(new PortalThemesResponse([own], "own", "own") { StyleChoices = [Sway] }, JsonSerializerOptions.Web);
		var handler = new ThemesHandler(json);
		var api = Track(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") });
		var files = Track(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(api);
		factory.CreateClient("help").Returns(files);
		var themes = Substitute.For<IThemeService>();
		// The portal's own reload has not brought the package's choices yet: the editor reads them from its own answer.
		themes.StyleCatalog.Returns(ThemeStyleCatalog.BuiltIn);
		themes.Current.Returns(ThemeResolver.Resolve(BuiltInThemes.Phosphor));
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(themes)
			.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddEchoLocalizer()
			.AddSingleton<PortalThemesAdminService>();
		JSInterop.Mode = JSRuntimeMode.Loose;
		AddAuthorization().SetAuthorized("staff");
	}

	[Test]
	public async Task AThemeUsingAPackageChoiceNamesThePackage()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<AdminThemes>());

		var note = cut.WaitForElement("#theme-package-choices li[data-setting='motion']");

		await Assert.That(note.TextContent).Contains("The current line's marker rocks gently.");
		await Assert.That(note.TextContent).Contains("AdmThemesPackageChoice");
		await Assert.That(note.TextContent).Contains("gentle-motion");
	}

	[Test]
	public async Task TheMenuListsBuiltInChoicesThenEachPacksUnderItsName()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<AdminThemes>());
		cut.WaitForElement("#theme-package-choices");

		var motion = cut.FindComponents<MudSelect<string>>()
			.Single(select => select.FindComponents<MudSelectItem<string>>().Any(item => item.Instance.Value == "gentle-motion/sway"));

		await Assert.That(motion.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value))
			.IsEquivalentTo((string[])[.. ThemeStyles.Choices[ThemeStyles.Motion], "gentle-motion/sway"]);
		await Assert.That(cut.FindAll(".adm-theme-choice-group")).IsEmpty().Because("a closed menu shows no headings on the page");

		await cut.InvokeAsync(() => motion.Instance.OpenMenu());

		await Assert.That(cut.FindAll(".adm-theme-choice-group").Select(group => (group.GetAttribute("data-pack"), group.TextContent.Trim())))
			.IsEquivalentTo([("", "AdmThemesBuiltInChoices"), ("gentle-motion", "gentle-motion")]);
	}
}

/// <summary>
/// The theme editor's three modes: Simple shows a menu per setting, Complex a menu per part with the decorative
/// colours, Custom those and the stylesheet, its starter listing the rules the theme's parts apply.
/// </summary>
public class AdminThemesModesTests : TrackingBunitContext
{
	public AdminThemesModesTests()
	{
		var own = BuiltInThemes.Fantasy with { Id = "own", Name = "Own", BuiltIn = false };
		var json = JsonSerializer.Serialize(new PortalThemesResponse([own], "own", "own"), JsonSerializerOptions.Web);
		var handler = new ThemesHandler(json);
		var api = Track(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") });
		var files = Track(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(api);
		factory.CreateClient("help").Returns(files);
		var themes = ThemeServiceSubstitute.Create();
		themes.Current.Returns(ThemeResolver.Resolve(BuiltInThemes.Phosphor));
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(themes)
			.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddEchoLocalizer()
			.AddSingleton<PortalThemesAdminService>();
		JSInterop.Mode = JSRuntimeMode.Loose;
		AddAuthorization().SetAuthorized("staff");
	}

	private IRenderedComponent<MudHarness> RenderEditor()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<AdminThemes>());
		cut.WaitForElement("#theme-edit-mode");
		return cut;
	}

	private static Task ChooseAsync(IRenderedComponent<MudHarness> cut, string mode)
		=> cut.Find($"#theme-edit-mode [data-mode='{mode}']").ClickAsync();

	[Test]
	public async Task SimpleShowsOneMenuPerSettingAndNoStylesheet()
	{
		var cut = RenderEditor();

		await Assert.That(cut.Find("#theme-edit-mode [aria-checked='true']").GetAttribute("data-mode")).IsEqualTo(ThemeStyles.Simple);
		await Assert.That(cut.Markup).Contains("AdmThemeStyleFrame").And.DoesNotContain("AdmThemeStyleFrameMarks");
		await Assert.That(cut.FindAll("#theme-stylesheet")).IsEmpty();
		await Assert.That(cut.FindAll("#theme-decorative")).IsEmpty();
	}

	[Test]
	public async Task ComplexShowsEachPartAndTheDecorativeColours()
	{
		var cut = RenderEditor();

		await ChooseAsync(cut, ThemeStyles.Complex);

		cut.WaitForElement("#theme-decorative");
		await Assert.That(cut.Markup).Contains("AdmThemeStyleFrameMarks").And.Contains("AdmThemeStyleEffectShadow");
		await Assert.That(cut.FindAll("#theme-decorative [data-token]").Select(e => e.GetAttribute("data-token")))
			.IsEquivalentTo(ThemeTokens.Decorative);
		await Assert.That(cut.FindAll("#theme-stylesheet")).IsEmpty();
	}

	[Test]
	public async Task CustomStartsTheStylesheetFromTheThemesPartRules()
	{
		var cut = RenderEditor();

		await ChooseAsync(cut, ThemeStyles.Custom);

		var sheet = cut.WaitForElement("#theme-sheet");
		await Assert.That(sheet.GetAttribute("value")).Contains("/* :root {\n\t--font-display: 'Cinzel'");
		await Assert.That(cut.Markup).Contains("AdmThemeStyleFrameMarks");
	}

	[Test]
	public async Task LeavingCustomWithoutAStylesheetAsksNothing()
	{
		var cut = RenderEditor();
		await ChooseAsync(cut, ThemeStyles.Custom);
		cut.WaitForElement("#theme-sheet");

		await ChooseAsync(cut, ThemeStyles.Simple);

		await Assert.That(cut.FindAll("#theme-stylesheet")).IsEmpty();
		await Assert.That(cut.Find("#theme-edit-mode [aria-checked='true']").GetAttribute("data-mode")).IsEqualTo(ThemeStyles.Simple);
	}

	[Test]
	public async Task ThePreviewIsRedrawnAsTheDraftChanges()
	{
		var cut = RenderEditor();
		var preview = cut.Find("#theme-preview .theme-preview");
		await Assert.That(cut.Find("#theme-preview .theme-preview-title").TextContent).IsEqualTo("Own");
		await Assert.That(preview.GetAttribute("data-scheme")).IsEqualTo(BuiltInThemes.Fantasy.Dark ? "dark" : "light");

		await cut.Find($".adm-theme-token[data-token='{ThemeTokens.Surface}'] input.adm-theme-hex").ChangeAsync(new() { Value = "#123456" });

		cut.WaitForAssertion(() =>
		{
			if (!cut.Find("#theme-preview .theme-preview").GetAttribute("style")!.Contains("--surface:#123456;", StringComparison.Ordinal))
				throw new InvalidOperationException("preview not redrawn");
		});
	}

	[Test]
	public async Task TheCardHeadingBandIsNoneUntilGivenAColourAndThenShowsItsInks()
	{
		var cut = RenderEditor();
		await ChooseAsync(cut, ThemeStyles.Complex);
		var hex = $"#theme-card-head [data-token='{ThemeTokens.CardHead}'] .adm-theme-hex";
		await Assert.That(cut.WaitForElement(hex).GetAttribute("value")).IsEqualTo("none");
		await Assert.That(cut.FindAll("#theme-card-head [data-sample='card-head']")).IsEmpty();

		await cut.Find(hex).ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "#dcbd88" });

		await Assert.That(cut.Find(hex).GetAttribute("value")).IsEqualTo("#dcbd88");
		await Assert.That(cut.Find("#theme-card-head [data-sample='card-head']").GetAttribute("style")).Contains("background:");

		await cut.Find(hex).ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "inherit" });

		await Assert.That(cut.FindAll("#theme-card-head [data-sample='card-head']")).IsEmpty();
		await Assert.That(cut.Find(hex).GetAttribute("value")).IsEqualTo("none");
	}
}
