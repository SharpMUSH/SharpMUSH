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

	private static readonly string Map = string.Join('\n', Enumerable.Repeat(
		string.Concat(Enumerable.Repeat("<img class=\"ms-image\" src=\"/t.png\" alt=\"\" width=\"32\" height=\"32\">", 20)), 20));

	private static TerminalLine MapLine(string html) => new(DateTime.UnixEpoch, "Oakvale", html, TerminalLineSource.Server);

	private static TerminalTranscript MapAndText() => new([MapLine("Oakvale\n" + Map), new(DateTime.UnixEpoch, "Hi", TerminalLineSource.Server)]);

	private IRenderedComponent<TerminalChunkView> View(TerminalTranscript transcript, bool empties = true) =>
		Render<TerminalChunkView>(parameters => parameters.Add(p => p.Chunk, transcript.Live[0]).Add(p => p.EmptiesFarLines, empties));

	[TUnit.Core.Test]
	public async Task AHeavyLineFarFromTheViewKeepsItsTextAndHeight()
	{
		var transcript = MapAndText();
		var view = View(transcript);
		await Assert.That(view.FindAll("img").Count).IsEqualTo(400);
		var line = view.Find("[data-heavy]");
		await Assert.That(line.HasAttribute("aria-live")).IsFalse();

		transcript.MoveFarLines([new FarLine(line.GetAttribute("data-heavy"), 660.5)]);

		var emptied = view.Find("[data-heavy]");
		await Assert.That(view.FindAll("img")).IsEmpty();
		await Assert.That(emptied.TextContent).IsEqualTo("Oakvale");
		await Assert.That(emptied.GetAttribute("style")).IsEqualTo("height:660.5px");
		await Assert.That(emptied.HasAttribute("data-emptied")).IsTrue();
	}

	[TUnit.Core.Test]
	public async Task ALineFilledAgainIsNotReadOutAsNew()
	{
		var transcript = MapAndText();
		var view = View(transcript);
		var name = view.Find("[data-heavy]").GetAttribute("data-heavy");

		transcript.MoveFarLines([new FarLine(name, 660)]);
		transcript.MoveFarLines([new FarLine(name, 0)]);

		await Assert.That(view.FindAll("img").Count).IsEqualTo(400);
		await Assert.That(view.Find("[data-heavy]").GetAttribute("aria-live")).IsEqualTo("off");
		await Assert.That(view.Find("[data-heavy]").HasAttribute("data-emptied")).IsFalse();
	}

	[TUnit.Core.Test]
	public async Task WithAScreenReaderEveryLineStaysDrawn()
	{
		var transcript = MapAndText();
		transcript.MoveFarLines([new FarLine(FarLine.Name(transcript.Live[0].Id, 0), 660)]);
		var view = View(transcript, empties: false);

		await Assert.That(view.FindAll("img").Count).IsEqualTo(400);
		await Assert.That(view.FindAll("[data-heavy]")).IsEmpty();
	}

	[TUnit.Core.Test]
	[Arguments("9:0")]
	[Arguments("0:7")]
	[Arguments("0:1")]
	[Arguments("nonsense")]
	[Arguments(null)]
	public async Task ALineThatIsGoneOrNotHeavyIsPassedOver(string? name)
	{
		var transcript = MapAndText();
		var view = View(transcript);

		transcript.MoveFarLines([new FarLine(name, 660)]);

		await Assert.That(view.FindAll("[data-emptied]")).IsEmpty();
	}

	[TUnit.Core.Test]
	[Arguments("<input type=\"text\">")]
	[Arguments("<form class=\"ms-form\"></form>")]
	[Arguments("<details><summary>More</summary></details>")]
	[Arguments("<table class=\"ms-table ms-sortable\"></table>")]
	[Arguments("<video src=\"/v.webm\" controls></video>")]
	[Arguments("<span class=\"ms-sound\"></span>")]
	[Arguments("<img class=\"ms-image\" src=\"/p.png\" data-align=\"left\">")]
	public async Task ALineThatWouldLoseSomethingIsNeverHeavy(string piece) =>
		await Assert.That(MapLine(Map + piece).Heavy).IsFalse();

	[TUnit.Core.Test]
	public async Task OnlyALineOfManyElementsIsHeavy()
	{
		await Assert.That(MapLine(Map).Heavy).IsTrue();
		await Assert.That(MapLine(string.Concat(Enumerable.Repeat("<span class=\"c1\">#</span>", 150))).Heavy).IsTrue();
		await Assert.That(MapLine("<img class=\"ms-image\" src=\"/p.png\">" + new string('a', 5000)).Heavy).IsFalse();
	}
}
