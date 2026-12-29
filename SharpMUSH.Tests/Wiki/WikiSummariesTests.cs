using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Wiki;

public class WikiSummariesTests
{
	[Test]
	[Arguments(null, null)]
	[Arguments("<h2>Only a heading</h2><pre><code>x</code></pre>", null)]
	[Arguments("<p><img src=\"/a.png\" alt=\"\"></p><p>After the\npicture.</p>", "After the picture.")]
	[Arguments("<h2>Asking</h2><ul><li><code>+request</code>: asks staff.</li><li>More.</li></ul><p>They answer.</p>", "+request: asks staff.")]
	[Arguments("<p>Use <code>+jobs &lt;id&gt;</code> &amp; <a href=\"/x\">wait</a>.</p><p>Second.</p>", "Use +jobs <id> & wait.")]
	public async Task TheOpeningIsOneLineOfPlainText(string? html, string? expected) =>
		await Assert.That(WikiSummaries.Of(html)).IsEqualTo(expected);

	[Test]
	public async Task ALongOpeningIsCutAtAWord()
	{
		var summary = WikiSummaries.Of($"<p>{string.Join(' ', Enumerable.Repeat("seven77", 60))}</p>")!;
		await Assert.That(summary.Length).IsLessThanOrEqualTo(WikiSummaries.MaxLength + 1);
		await Assert.That(summary).EndsWith("seven77…");
	}
}
