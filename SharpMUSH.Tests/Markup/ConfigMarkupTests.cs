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
	[Arguments("{\"t\":\"x\",\"r\":[9,1]}")]
	public async Task PlainTextReadsBackAsWritten(string text)
		=> await Assert.That(ConfigMarkup.Read(ConfigMarkup.Store(MarkupText.Plain(text))).ToPlainText()).IsEqualTo(text);

	[Test]
	public async Task TextThatIsNotStoredMarkupReadsAsWritten()
	{
		await Assert.That(ConfigMarkup.Read("{not json").ToPlainText()).IsEqualTo("{not json");
		await Assert.That(ConfigMarkup.Read("{\"t\":\"x\",\"r\":[9,1]}").ToPlainText()).IsEqualTo("{\"t\":\"x\",\"r\":[9,1]}")
			.Because("a damaged payload reads as written rather than failing the wall or backup that shows it");
		await Assert.That(ConfigMarkup.Read(null).Length).IsEqualTo(0);
	}

	/// <summary>
	/// The wall prefixes default to a notice lead, as the <c>[GAME]</c> notices are: <c>[ANNOUNCEMENT]</c>,
	/// <c>[ADMIN]</c> and <c>[BROADCAST]</c> in the reader's info colour. The defaults are written out as stored text,
	/// since the options assembly has no markup; this pins them to the lead the notices draw.
	/// </summary>
	[Test]
	[Arguments("WallPrefix", "ANNOUNCEMENT")]
	[Arguments("RoyaltyWallPrefix", "ADMIN")]
	[Arguments("WizardWallPrefix", "BROADCAST")]
	public async Task WallPrefixesDefaultToANoticeLead(string option, string source)
	{
		var cosmetic = SharpMUSH.Configuration.Options.SharpMUSHOptions.Default().Cosmetic;
		var stored = (string)typeof(SharpMUSH.Configuration.Options.CosmeticOptions).GetProperty(option)!.GetValue(cosmetic)!;

		await Assert.That(stored).IsEqualTo(ConfigMarkup.Store(NoticeMarkup.Heading(source)));
	}
}
