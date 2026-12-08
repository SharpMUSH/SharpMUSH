using Bunit;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Models;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// A tabs() layout picks its pane with radio buttons grouped by name. A page shows the same line in more than one
/// terminal (Play and the background one), and a player may see the same tabs twice in one, so every copy has a group
/// of its own: a shared group would leave only one copy with its pane open.
/// </summary>
public class TerminalChunkViewTests : BunitContext
{
	private const string Tabs = "<div class=\"ms-tabs\"><input type=\"radio\" class=\"ms-tab-input\" name=\"ms-tabs-0a1b2c3d\" id=\"ms-tabs-0a1b2c3d-0\" checked>"
		+ "<label class=\"ms-tab\" for=\"ms-tabs-0a1b2c3d-0\">Bio</label></div>";

	private static TerminalLine Line() => new(DateTime.UnixEpoch, "Bio", Tabs, TerminalLineSource.Server);

	private string[] Groups(TerminalChunk chunk) =>
		[.. Render<TerminalChunkView>(parameters => parameters.Add(p => p.Chunk, chunk)).FindAll("input.ms-tab-input").Select(input => input.GetAttribute("name")!)];

	[TUnit.Core.Test]
	public async Task EachCopyOfATabsLayoutHasAGroupOfItsOwn()
	{
		var line = Line();
		var chunk = new TerminalChunk(1, [line, Line()]);

		var first = Groups(chunk);
		var second = Groups(chunk);

		await Assert.That(first.Concat(second).Distinct().Count()).IsEqualTo(4);
		await Assert.That(first.All(name => name.StartsWith("ms-tabs-0a1b2c3d-", StringComparison.Ordinal))).IsTrue();
	}

	[TUnit.Core.Test]
	public async Task ALabelStillPointsAtItsOwnButton()
	{
		var view = Render<TerminalChunkView>(parameters => parameters.Add(p => p.Chunk, new TerminalChunk(1, [Line()])));

		await Assert.That(view.Find("label.ms-tab").GetAttribute("for")).IsEqualTo(view.Find("input.ms-tab-input").Id);
	}

	[TUnit.Core.Test]
	public async Task TextThatReadsLikeAGroupIsLeftAlone()
	{
		var line = new TerminalLine(DateTime.UnixEpoch, "think ms-tabs-12345678", "<span>think ms-tabs-12345678</span>" + Tabs, TerminalLineSource.Server);

		var view = Render<TerminalChunkView>(parameters => parameters.Add(p => p.Chunk, new TerminalChunk(1, [line])));

		await Assert.That(view.Find("span").TextContent).IsEqualTo("think ms-tabs-12345678");
		await Assert.That(view.Find("input.ms-tab-input").GetAttribute("name")).StartsWith("ms-tabs-0a1b2c3d-");
	}
}
