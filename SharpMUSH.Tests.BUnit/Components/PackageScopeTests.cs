using Bunit;
using SharpMUSH.Client.Components;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>The box a package's stylesheet is scoped to, around what that package put on the page.</summary>
public class PackageScopeTests : TrackingBunitContext
{
	[Test]
	public async Task A_packages_content_is_marked_with_its_id()
	{
		var cut = Render<PackageScope>(p => p
			.Add(c => c.Package, "scene")
			.AddChildContent("<p class=\"pose\">Hello</p>"));

		var scope = cut.Find("div.package-scope");
		await Assert.That(scope.GetAttribute("data-package")).IsEqualTo("scene");
		await Assert.That(scope.QuerySelector("p.pose")?.TextContent).IsEqualTo("Hello");
	}

	[Test]
	public async Task Content_with_no_package_is_drawn_as_it_is()
	{
		var cut = Render<PackageScope>(p => p.AddChildContent("<p class=\"pose\">Hello</p>"));

		await Assert.That(cut.Markup.Trim()).IsEqualTo("<p class=\"pose\">Hello</p>");
	}
}
