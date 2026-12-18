using SharpMUSH.Configuration;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Services;

public partial class SpeechTransformationTests
{
	[Test]
	[Arguments("abcdef")]
	[Arguments("a")]
	[Arguments("😀a")]
	[Arguments("a\u0301b")]
	public async Task MonikerRetainsPositionalStylesWithoutSplittingGraphemes(string name)
	{
		var parser = Factory.CommandParser;
		var template = await parser.EvaluateAsync(MarkupText.Plain("[ansi(r,x)][ansi(g,y)]"));
		var result = NameFormatter.ApplyMoniker(name, template);
		var first = System.Globalization.StringInfo.GetNextTextElement(name);
		var expected = MarkupText.Concat(MarkupText.Wrap(template.Runs[0].Markups, first),
			MarkupText.Wrap(template.Runs[1].Markups, name[first.Length..]));
		await Assert.That(result.ToPlainText()).IsEqualTo(name);
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo(expected.Render(MarkupFormat.Ansi));
	}

	/// <summary><c>accname()</c> is the name with its @nameaccent applied (PennMUSH <c>accented_name</c>).</summary>
	[Test]
	public async Task AccnameAppliesTheNameAccent()
	{
		var actor = await Player();
		var suffix = Guid.NewGuid().ToString("N")[..12];
		var renamed = await Admin($"@name {actor.DbRef}=A{suffix}");
		await Assert.That(renamed.Message.ToPlainText()).IsEqualTo(actor.DbRef.ToString());
		var parser = Factory.CommandParser;
		await Assert.That((await parser.EvaluateAsync(MarkupText.Plain($"accname({actor.DbRef})"))).ToPlainText())
			.IsEqualTo("A" + suffix);

		await Admin($"@nameaccent {actor.DbRef}='{new string('-', suffix.Length)}");
		await Assert.That((await parser.EvaluateAsync(MarkupText.Plain($"accname({actor.DbRef})"))).ToPlainText())
			.IsEqualTo("Á" + suffix);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AutomaticMonikerConfigurationDoesNotDisableExplicitNames(bool enabled)
	{
		var actor = await Player();
		var suffix = Guid.NewGuid().ToString("N")[..12];
		await Admin($"@name {actor.DbRef}=A{suffix}");
		await Admin($"&NAMEACCENT {actor.DbRef}='{new string('-', suffix.Length)}");
		await Admin($"@moniker {actor.DbRef}=[ansi(r,x)][ansi(g,y)]");
		var configuration = new FixedOptions(Options with { Cosmetic = Options.Cosmetic with { MonikerList = enabled ? "alltypes say" : "" } });
		var names = new NameFormatter(Attributes, configuration);
		var node = await Node(actor.DbRef);
		var speech = await names.FormatAsync(node, NameContext.Speech);
		await Assert.That(speech.ToPlainText()).IsEqualTo("Á" + suffix);
		await Assert.That(speech.Runs.Length > 0).IsEqualTo(enabled);
		var explicitName = await names.FormatAsync(node, NameContext.UnaccentedMoniker);
		await Assert.That(explicitName.ToPlainText()).IsEqualTo("A" + suffix);
		await Assert.That(explicitName.Runs.Length > 0).IsTrue();
		var functionName = await names.FormatAsync(node, NameContext.AccentedMoniker);
		await Assert.That(functionName.ToPlainText()).IsEqualTo("Á" + suffix);
		await Assert.That(functionName.Runs.Length > 0).IsTrue();
		await Assert.That((await names.FormatAsync(node, NameContext.NoSpoof)).ToPlainText()).IsEqualTo("A" + suffix);
	}

	/// <summary>
	/// The <c>monikers</c> list decides where a name is monikered and for which types; a place it leaves out
	/// shows the plain name, and an unparsed name is hilighted unless it is monikered (PennMUSH <c>real_unparse</c>).
	/// </summary>
	[Test]
	[Arguments("players look", MonikerPlace.Look, true)]
	[Arguments("players look", MonikerPlace.Who, false)]
	[Arguments("things look", MonikerPlace.Look, false)]
	[Arguments("everywhere alltypes !look", MonikerPlace.Look, false)]
	[Arguments("", MonikerPlace.Say, false)]
	public async Task MonikersListChoosesPlacesAndTypes(string list, MonikerPlace place, bool monikered)
	{
		var actor = await Player();
		await Admin($"@moniker {actor.DbRef}=[ansi(r,x)]");
		var configuration = new FixedOptions(Options with { Cosmetic = Options.Cosmetic with { MonikerList = list } });
		var names = new NameFormatter(Attributes, configuration);
		var node = await Node(actor.DbRef);
		var plain = node.Object().Name;

		var name = await names.NameAsync(node, place);
		await Assert.That(name.ToPlainText()).IsEqualTo(plain);
		await Assert.That(name.Runs.Length > 0).IsEqualTo(monikered);

		var unparsed = await names.UnparseNameAsync(node, place);
		await Assert.That(unparsed.Render(MarkupFormat.Ansi))
			.IsEqualTo((monikered ? name : plain.Hilight()).Render(MarkupFormat.Ansi));
	}

	/// <summary>
	/// <c>ansi_names</c>: an unparsed name with no moniker shown is hilighted while it is on and plain while it is off,
	/// and a monikered one keeps its moniker either way (PennMUSH <c>real_unparse</c>, <c>src/unparse.c</c>).
	/// </summary>
	[Test]
	[Arguments(true, "")]
	[Arguments(false, "")]
	[Arguments(true, "players look")]
	[Arguments(false, "players look")]
	public async Task AnsiNamesDecidesWhetherUnparsedNamesAreHilighted(bool ansiNames, string monikers)
	{
		var actor = await Player();
		await Admin($"@moniker {actor.DbRef}=[ansi(r,x)]");
		var configuration = new FixedOptions(Options with { Cosmetic = Options.Cosmetic with { AnsiNames = ansiNames, MonikerList = monikers } });
		var names = new NameFormatter(Attributes, configuration);
		var node = await Node(actor.DbRef);
		var plain = node.Object().Name;

		var unparsed = await names.UnparseNameAsync(node, MonikerPlace.Look);

		var expected = monikers.Length > 0 ? await names.NameAsync(node, MonikerPlace.Look)
			: ansiNames ? plain.Hilight() : MarkupText.Plain(plain);
		await Assert.That(unparsed.Render(MarkupFormat.Ansi)).IsEqualTo(expected.Render(MarkupFormat.Ansi));
		await Assert.That(unparsed.Runs.Length > 0).IsEqualTo(ansiNames || monikers.Length > 0);
	}

	/// <summary>The MONIKER flag shows an object's moniker in the listed places whatever its type.</summary>
	[Test]
	public async Task MonikerFlagStandsInForTheType()
	{
		var actor = await Player();
		await Admin($"@moniker {actor.DbRef}=[ansi(r,x)]");
		var configuration = new FixedOptions(Options with { Cosmetic = Options.Cosmetic with { MonikerList = "things chat" } });
		var names = new NameFormatter(Attributes, configuration);

		await Assert.That((await names.NameAsync(await Node(actor.DbRef), MonikerPlace.Chat)).Runs.Length).IsEqualTo(0);
		await Flag(actor.DbRef, "MONIKER");
		await Assert.That((await names.NameAsync(await Node(actor.DbRef), MonikerPlace.Chat)).Runs.Length).IsGreaterThan(0);
	}

	[Test]
	[Arguments(true, true, "Someone")]
	[Arguments(true, false, "")]
	[Arguments(false, true, "Something")]
	[Arguments(false, false, "Something")]
	public async Task FullInvisibilityUsesDarkLegalAndNeverChangesExplicitNames(bool player, bool canDark, string replacement)
	{
		var actor = await Player();
		var reference = player ? actor.DbRef : await TestIsolationHelpers.CreateTestThingAsync(Factory.CommandParser, Connections, "InvisibleSpeaker");
		await Flag(reference, "DARK");
		if (canDark) await Admin($"@power {reference}=Can_Dark");
		var node = await Node(reference);
		var configuration = new FixedOptions(Options with { Command = Options.Command with { FullInvisibility = true } });
		var names = new NameFormatter(Attributes, configuration);
		var expected = replacement.Length == 0 ? node.Object().Name : replacement;
		await Assert.That((await names.FormatAsync(node, NameContext.Speech)).ToPlainText()).IsEqualTo(expected);
		await Assert.That((await names.FormatAsync(node, NameContext.NoSpoof)).ToPlainText()).IsEqualTo(expected);
		await Assert.That((await names.FormatAsync(node, NameContext.Accented)).ToPlainText()).IsEqualTo(node.Object().Name);
		await Assert.That((await names.FormatAsync(node, NameContext.UnaccentedMoniker)).ToPlainText()).IsEqualTo(node.Object().Name);
	}

	[Test]
	[Arguments("")]
	[Arguments("an alias")]
	public async Task PlainOrEmptyMonikerIsNotAnAlias(string template)
	{
		await Assert.That(NameFormatter.ApplyMoniker("actual", MarkupText.Plain(template)).ToPlainText()).IsEqualTo("actual");
	}
}
