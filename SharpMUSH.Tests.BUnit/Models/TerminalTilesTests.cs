using SharpMUSH.Client.Models;

namespace SharpMUSH.Tests.BUnit.Models;

/// <summary>Pictures side by side are a map's tiles, marked so shell.css can set them without a sibling :has().</summary>
public class TerminalTilesTests
{
	private const string Picture = """<img class="ms-image" src="/t.png" alt="a &gt; b">""";
	private const string Tile = """<img class="ms-image ms-tile" src="/t.png" alt="a &gt; b">""";

	private static string Shown(string html) => new TerminalLine(DateTime.UnixEpoch, "", html, TerminalLineSource.Server).ShownHtml;

	[TUnit.Core.Test]
	[Arguments("{0}{0}\n{0}{0}")]
	[Arguments("<a xch_cmd=\"go > n\">{0}</a>{0}")]
	[Arguments("{0}<a href=\"/n\">{0}</a>")]
	[Arguments("<a href=\"/n\">{0}</a><a href=\"/s\">{0}</a>")]
	[Arguments("<a href=\"/n\">{0}{0}</a>")]
	[Arguments("<a href=\"/n\">{0}{0}</a>{0}")]
	public async Task PicturesSideBySideAreTiles(string layout) =>
		await Assert.That(Shown(string.Format(layout, Picture))).IsEqualTo(string.Format(layout, Tile));

	[TUnit.Core.Test]
	[Arguments("{0}")]
	[Arguments("Look: {0} there")]
	[Arguments("{0} and {0}")]
	[Arguments("<a href=\"/n\">North {0}</a>{0}")]
	[Arguments("<a href=\"/n\">{0}</a>")]
	[Arguments("{0}<span>and</span>{0}")]
	[Arguments("<b>{0}</b>{0}")]
	[Arguments("<img class=\"ms-figure-image\" src=\"/a.png\"><img class=\"ms-figure-image\" src=\"/b.png\">")]
	public async Task OtherPicturesAreLeftAlone(string layout)
	{
		var html = string.Format(layout, Picture);
		await Assert.That(Shown(html)).IsEqualTo(html);
	}

	[TUnit.Core.Test]
	public async Task OnlyTheRunIsMarked() =>
		await Assert.That(Shown($"{Picture}<br>{Picture}{Picture}")).IsEqualTo($"{Picture}<br>{Tile}{Tile}");

	[TUnit.Core.Test]
	public async Task ALineKeptForAReloadIsMarkedOnce() =>
		await Assert.That(Shown(Shown(Picture + Picture))).IsEqualTo(Tile + Tile);

	[TUnit.Core.Test]
	public async Task ALargeMapIsMarkedWhole()
	{
		var map = string.Join('\n', Enumerable.Repeat(string.Concat(Enumerable.Repeat(Picture, 100)), 100));

		await Assert.That(Shown(map)).IsEqualTo(map.Replace(Picture, Tile));
	}
}
