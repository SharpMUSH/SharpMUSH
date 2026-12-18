using SharpMUSH.Library.Markup;

namespace SharpMUSH.Tests.Markup;

/// <summary>
/// <see cref="ConfigMarkup"/>: the stored text of a formatted configuration option. Unformatted text is stored as
/// itself, formatted text as a serialized MarkupString, and every stored text reads back as it was written.
/// </summary>
public class ConfigMarkupTests
{
	private static MarkupText Red(string text) => MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), text);

	[Test]
	public async Task PlainTextIsStoredAsItself()
		=> await Assert.That(ConfigMarkup.Store(MarkupText.Plain("Announcement:"))).IsEqualTo("Announcement:");

	[Test]
	public async Task FormattedTextReadsBackWithItsFormatting()
	{
		var prefix = MarkupText.Concat(Red("Notice"), MarkupText.Plain(":"));

		var stored = ConfigMarkup.Store(prefix);

		await Assert.That(stored).IsNotEqualTo("Notice:");
		await Assert.That(ConfigMarkup.Read(stored)).IsEqualTo(prefix);
		await Assert.That(ConfigMarkup.Read(stored).Render(MarkupFormat.Ansi)).IsEqualTo(prefix.Render(MarkupFormat.Ansi));
	}

	[Test]
	[Arguments("Announcement:")]
	[Arguments("{not json")]
	[Arguments("{\"seed\":\"#7aa2f7\"}")]
	[Arguments("{\"t\":\"looks stored\"}")]
	public async Task PlainTextReadsBackAsWritten(string text)
		=> await Assert.That(ConfigMarkup.Read(ConfigMarkup.Store(MarkupText.Plain(text))).ToPlainText()).IsEqualTo(text);

	[Test]
	public async Task TextThatIsNotStoredMarkupReadsAsWritten()
	{
		await Assert.That(ConfigMarkup.Read("{not json").ToPlainText()).IsEqualTo("{not json");
		await Assert.That(ConfigMarkup.Read(null).Length).IsEqualTo(0);
	}
}
