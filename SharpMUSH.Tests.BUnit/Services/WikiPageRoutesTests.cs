using Microsoft.AspNetCore.Components;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>A subpage's edit, history, diff and revision addresses open the page for that action.</summary>
public class WikiPageRoutesTests
{
	[Test]
	[Arguments("house/rules", typeof(WikiPage), "house/rules")]
	[Arguments("house/rules/edit", typeof(WikiPageEdit), "house/rules")]
	[Arguments("house/rules/history", typeof(WikiPageHistory), "house/rules")]
	[Arguments("house/rules/diff", typeof(WikiPageDiff), "house/rules")]
	[Arguments("house/rules/revision/4", typeof(WikiPageRevision), "house/rules")]
	public async Task ASubpagesAddress_OpensThePageForItsAction(string tail, Type page, string slug)
	{
		var resolved = WikiPageRoutes.Resolve(new RouteData(typeof(WikiPage), new Dictionary<string, object?> { ["Ns"] = "help", ["Slug"] = tail }));

		await Assert.That(resolved.PageType).IsEqualTo(page);
		await Assert.That(resolved.RouteValues["Slug"]).IsEqualTo(slug);
		await Assert.That(resolved.RouteValues["Ns"]).IsEqualTo("help");
		if (page == typeof(WikiPageRevision)) await Assert.That(resolved.RouteValues["Rev"]).IsEqualTo(4);
	}
}
