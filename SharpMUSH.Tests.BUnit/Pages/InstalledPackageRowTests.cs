using Bunit;
using MudBlazor.Services;
using SharpMUSH.Client.Pages.Admin.Packages;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>An installed package's row: what it does first, the rest under Details, the rarer actions in its menu.</summary>
public class InstalledPackageRowTests : BunitContext
{
	public InstalledPackageRowTests()
	{
		Services.AddMudServices().AddEchoLocalizer();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static InstalledPackageDto Package(string? description) =>
		new(new InstalledPackageRecord("plus-help", "1.2.0", "bundled", "plus-help", "abc123", null, DateTimeOffset.UnixEpoch, 1), 4, 1, [], "Plus help")
		{
			Description = description,
		};

	[Test]
	public async Task TheDescriptionLeadsAndTheVersionWaitsUnderDetails()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, Package("+help topics for players."))));

		await Assert.That(cut.Find(".pkg-row-name").TextContent).IsEqualTo("Plus help");
		await Assert.That(cut.Find(".pkg-row-desc").TextContent).IsEqualTo("+help topics for players.");
		await Assert.That(cut.Find(".pkg-row-head").TextContent).DoesNotContain("v1.2.0");
		await Assert.That(cut.Find("details.pkg-row-details").TextContent).Contains("v1.2.0");
		await Assert.That(cut.Find("details.pkg-row-details .pkg-row-id").TextContent).IsEqualTo("plus-help");
	}

	[Test]
	public async Task WithoutADescriptionNoEmptyLineIsDrawn()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, Package(null))));

		await Assert.That(cut.FindAll(".pkg-row-desc")).IsEmpty();
	}

	[Test]
	public async Task ReadmeHistoryDebugAndUninstallAreInTheRowMenu()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, Package(null))));
		await Assert.That(cut.FindAll(".pkg-row-actions .mud-icon-button[aria-label^='PkgShowReadme']")).IsEmpty();

		await cut.Find("button[aria-label='NavRowMore(Plus help)']").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item--danger"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".kit-rowmenu-item").Select(i => i.TextContent.Trim()))
			.IsEquivalentTo(["PkgShowReadme(Plus help)", "PkgRevisionHistory", "PkgDebugMenu", "PkgUninstall"]);
	}

	[Test]
	public async Task WhoMadeItShowsUnderTheDescriptionWithItsLicenseAndHomepage()
	{
		var package = Package("+help topics for players.") is var dto
			? dto with { Package = dto.Package with { Credits = new PackageCredits(["Ada", "Grace"], "LicenseRef-ORC", "https://example.com/help") } }
			: null!;
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, package)));

		await Assert.That(cut.Find(".pkg-row-main > .pkg-credit .pkg-credit-by").TextContent).IsEqualTo("PkgCreditsBy(Ada, Grace)");
		await Assert.That(cut.Find(".pkg-credit-license").TextContent).IsEqualTo("ORC");
		await Assert.That(cut.Find(".pkg-credit-license").GetAttribute("title")).IsEqualTo("PkgCreditsLicenseTitle(LicenseRef-ORC)");
		await Assert.That(cut.Find("a.pkg-credit-home").GetAttribute("href")).IsEqualTo("https://example.com/help");
		await Assert.That(cut.Find("a.pkg-credit-home").GetAttribute("rel")).IsEqualTo("noopener noreferrer");
	}

	[Test]
	public async Task APackageThatNamesNoOneDrawsNoCreditLine()
	{
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, Package(null))));

		await Assert.That(cut.FindAll(".pkg-credit")).IsEmpty();
	}

	[Test]
	public async Task AHomepageThatIsNotAWebAddressIsNotLinked()
	{
		var package = Package(null) is var dto
			? dto with { Package = dto.Package with { Credits = new PackageCredits(["Ada"], null, "javascript:alert(1)") } }
			: null!;
		var cut = Render<MudHarness>(p => p.AddChildContent<InstalledPackageRow>(r => r.Add(x => x.Package, package)));

		await Assert.That(cut.FindAll("a.pkg-credit-home")).IsEmpty();
		await Assert.That(cut.Find(".pkg-credit-by").TextContent).IsEqualTo("PkgCreditsBy(Ada)");
	}
}
