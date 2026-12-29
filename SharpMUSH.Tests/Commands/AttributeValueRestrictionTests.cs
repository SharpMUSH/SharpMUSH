using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@attribute/enum</c> as PennMUSH enforces it: <c>check_attr_value</c> (<c>src/atr_tab.c:504-600</c>)
/// runs inside <c>do_set_atr</c> (<c>src/attrib.c:2363</c>), so every player-facing set is refused unless
/// the value names one of the choices. The match is case-insensitive, an exact choice wins over a
/// prefix, a prefix picks the first choice it starts, and what is stored is the choice as the enum
/// spells it. <c>valid(attrvalue, …)</c> asks the same question (<c>src/funmisc.c:103</c>).
/// </summary>
public class AttributeValueRestrictionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;

	/// <summary>The wizard who runs the commands, so what they are told reaches nobody else.</summary>
	private TestIsolationHelpers.TestPlayer _wizard = null!;

	[Before(Test)]
	public async Task CreateWizard()
	{
		_wizard = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), ConnectionService, "AttrRestrict");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {_wizard.DbRef}=WIZARD"));
	}

	/// <summary>A fresh attribute-table entry. Penn's /limit and /enum refuse an attribute that is not in the table.</summary>
	private async Task<string> TableAttributeAsync(string prefix)
	{
		var name = TestIsolationHelpers.GenerateUniqueName(prefix).ToUpperInvariant();
		await CommandAsync($"@attribute/access {name}=");
		return name;
	}

	private async Task<string> EnumAttributeAsync(string choices, string delimiter = "")
	{
		var name = await TableAttributeAsync("ENUM");
		await CommandAsync($"@attribute/enum {delimiter}{(delimiter.Length > 0 ? " " : "")}{name}={choices}");
		return name;
	}

	private bool Told(string text) => Told(_wizard.DbRef, text);

	private bool Told(DBRef who, string text) => WebAppFactoryArg.Notifications.For(who).Contains(text);

	[Test]
	[Arguments("green", "Green")]
	[Arguments("GR", "Green")]
	[Arguments("b", "Blue")]
	[Arguments("Blue", "Blue")]
	public async Task Set_StoresTheChoiceAsTheEnumSpellsIt(string typed, string stored)
	{
		var attr = await EnumAttributeAsync("Red Green Blue Blueberry");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "EnumSet");

		await CommandAsync($"&{attr} {thing}={typed}");

		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo(stored);
	}

	[Test]
	public async Task Set_AnExactChoiceWinsOverAnEarlierChoiceItPrefixes()
	{
		var attr = await EnumAttributeAsync("Blueberry Blue");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "EnumExact");

		await CommandAsync($"&{attr} {thing}=blue");

		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("Blue");
	}

	[Test]
	[Arguments("purple")]
	[Arguments("red green")]
	public async Task Set_RefusesAValueThatNamesNoChoice_AndKeepsTheOldOne(string typed)
	{
		var attr = await EnumAttributeAsync("Red Green Blue");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "EnumRefuse");
		await CommandAsync($"&{attr} {thing}=red");

		await CommandAsync($"&{attr} {thing}={typed}");

		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("Red");
		await Assert.That(Told($"Value for {attr} needs to be one of: Red Green Blue")).IsTrue();
	}

	[Test]
	[Arguments("gr", "1")]
	[Arguments("GREEN", "1")]
	[Arguments("purple", "0")]
	[Arguments("red green", "0")]
	public async Task Valid_AsksTheSameQuestion(string typed, string expected)
	{
		var attr = await EnumAttributeAsync("Red Green Blue");

		await Assert.That(await FunctionAsync($"valid(attrvalue,{typed},{attr})")).IsEqualTo(expected);
	}

	[Test]
	public async Task Set_RefusesAValueLongerThanMaxAttributeValueLength_AndKeepsTheOldOne()
	{
		var limit = (int)WebAppFactoryArg.Services.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>()
			.CurrentValue.Limit.MaxAttributeValueLength;
		var attr = TestIsolationHelpers.GenerateUniqueName("LONG").ToUpperInvariant();
		var thing = await TestIsolationHelpers.CreateTestPlayerAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), "LongSet");
		await CommandAsync($"&{attr} {thing}={new string('x', limit)}");

		await CommandAsync($"&{attr} {thing}={new string('y', limit + 1)}");

		await Assert.That(await FunctionAsync($"strlen(get({thing}/{attr}))")).IsEqualTo(limit.ToString());
		await Assert.That(await FunctionAsync($"left(get({thing}/{attr}),1)")).IsEqualTo("x");
		await Assert.That(Told(ErrorMessages.Returns.AttrValueTooLong)).IsTrue();
	}

	[Test]
	[Arguments(300_000, true)]
	[Arguments(300_001, false)]
	public async Task Set_OnAWizardsObject_TakesMaxWizardAttributeValueLength(int length, bool taken)
	{
		using var limit = TestOptionsOverride.Scope(options => options with
		{
			Limit = options.Limit with { MaxWizardAttributeValueLength = 300_000 }
		});
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "LongWizard");

		await CommandAsync($"&LONG {thing}={new string('x', length)}");

		await Assert.That(await FunctionAsync($"strlen(get({thing}/LONG))")).IsEqualTo(taken ? "300000" : "0");
	}

	[Test]
	public async Task Set_RefusesANewAttributePastMaxAttrsPerObj_AndStillReplacesValues()
	{
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "ManyAttrs");
		var held = await WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>()
			.Send(new SharpMUSH.Library.Queries.Database.GetAttributeCountQuery(thing));
		using var limit = TestOptionsOverride.Scope(options => options with
		{
			Limit = options.Limit with { MaxAttributesPerObj = (uint)held + 2 }
		});

		await CommandAsync($"&FIRST {thing}=1");
		await CommandAsync($"&SECOND {thing}=2");
		await CommandAsync($"&THIRD {thing}=3");
		await CommandAsync($"&FIRST {thing}=again");

		await Assert.That(Told(ErrorMessages.Returns.TooManyAttributes)).IsTrue();
		await Assert.That(await FunctionAsync($"hasattr({thing},THIRD)")).IsEqualTo("0");
		await Assert.That(await FunctionAsync($"get({thing}/FIRST)")).IsEqualTo("again");
		await Assert.That(await FunctionAsync($"attrib_set({thing}/THIRD,3)")).IsEqualTo(ErrorMessages.Returns.TooManyAttributes);

		// A wipe frees its slot; a tree needs one for each level it creates.
		await CommandAsync($"@wipe {thing}/SECOND");
		await Assert.That(await FunctionAsync($"attrib_set({thing}/TREE`LEAF,x)")).IsEqualTo(ErrorMessages.Returns.TooManyAttributes);
		await Assert.That(await FunctionAsync($"attrib_set({thing}/TREE,x)")).IsEqualTo(string.Empty);
		await Assert.That(await FunctionAsync($"nattr({thing}/**)")).IsEqualTo((held + 2).ToString())
			.Because("nattr(<object>/**) counts what the limit counts, so softcode can check it");
	}

	[Test]
	public async Task Set_LetsAnObjectWithManyAttribsPastMaxAttrsPerObj()
	{
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "ManyAttribs");
		var held = await WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>()
			.Send(new SharpMUSH.Library.Queries.Database.GetAttributeCountQuery(thing));
		using var limit = TestOptionsOverride.Scope(options => options with
		{
			Limit = options.Limit with { MaxAttributesPerObj = (uint)held + 1 }
		});

		await Assert.That(await FunctionAsync($"attrib_set({thing}/FIRST,1)")).IsEqualTo(string.Empty);
		await Assert.That(await FunctionAsync($"attrib_set({thing}/SECOND,2)")).IsEqualTo(ErrorMessages.Returns.TooManyAttributes);

		await CommandAsync($"@power {thing}=MANY_ATTRIBS");
		await Assert.That(await FunctionAsync($"attrib_set({thing}/SECOND,2)")).IsEqualTo(string.Empty);
		await Assert.That(await FunctionAsync($"get({thing}/SECOND)")).IsEqualTo("2");
	}

	// ---- @attribute/limit and /enum as commands (src/atr_tab.c do_attribute_limit) ----------------

	[Test]
	public async Task Limit_IsSetAndEnforcedCaselessly()
	{
		var attr = await TableAttributeAsync("LIMIT");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "LimitSet");

		await CommandAsync($"@attribute/limit {attr}=^%[a-z%]+$");
		await CommandAsync($"&{attr} {thing}=ABC");
		await CommandAsync($"&{attr} {thing}=abc1");

		await Assert.That(Told($"{attr} -- Attribute limit set to: ^[a-z]+$")).IsTrue();
		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("ABC");
	}

	[Test]
	public async Task Limit_ThatDoesNotCompile_IsRefused()
	{
		var attr = await TableAttributeAsync("LIMITBAD");

		await CommandAsync($"@attribute/limit {attr}=(unclosed");

		await Assert.That(Told("Invalid Regular Expression."))
			.IsTrue();
		await Assert.That(await FunctionAsync($"valid(attrvalue,anything,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task Enum_TakesADelimiter_AndItsChoicesMayHoldSpaces()
	{
		var attr = await EnumAttributeAsync("light blue|dark red", delimiter: "|");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "EnumDelim");

		await CommandAsync($"&{attr} {thing}=dark");
		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("dark red");

		await CommandAsync($"&{attr} {thing}=LIGHT BLUE");
		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("light blue");

		await Assert.That(await FunctionAsync($"valid(attrvalue,light|dark,{attr})")).IsEqualTo("0");
	}

	[Test]
	public async Task Enum_DelimiterMustBeOneCharacter()
	{
		var attr = await TableAttributeAsync("ENUMDELIM");

		await CommandAsync($"@attribute/enum || {attr}=a||b");

		await Assert.That(Told("Delimiter must be one character.")).IsTrue();
		await Assert.That(await FunctionAsync($"valid(attrvalue,zzz,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task EmptyRestriction_Unsets()
	{
		var attr = await EnumAttributeAsync("Red Green");

		await CommandAsync($"@attribute/enum {attr}=");

		await Assert.That(Told($"{attr} -- Attribute limit or enum unset.")).IsTrue();
		await Assert.That(await FunctionAsync($"valid(attrvalue,purple,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task Restriction_OnAnAttributeNotInTheTable_IsRefused()
	{
		var attr = TestIsolationHelpers.GenerateUniqueName("NOTABLE").ToUpperInvariant();

		await CommandAsync($"@attribute/enum {attr}=a b");

		await Assert.That(Told("I don't know that attribute. Please use @attribute/access to create it, first.")).IsTrue();
		await Assert.That(await FunctionAsync($"valid(attrvalue,zzz,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task LimitAndEnum_ReplaceEachOther()
	{
		var attr = await EnumAttributeAsync("Red Green");

		await CommandAsync($"@attribute/limit {attr}=^%[0-9%]+$");

		await Assert.That(await FunctionAsync($"valid(attrvalue,red,{attr})")).IsEqualTo("0");
		await Assert.That(await FunctionAsync($"valid(attrvalue,42,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task Access_KeepsTheEnum()
	{
		var attr = await EnumAttributeAsync("Red Green");

		await CommandAsync($"@attribute/access {attr}=no_clone");

		await Assert.That(await FunctionAsync($"valid(attrvalue,purple,{attr})")).IsEqualTo("0");
	}

	// ---- @attribute/decompile <pattern> is quick_wild (src/atr_tab.c:1017) -------------------------

	[Test]
	public async Task Decompile_MatchesTheWholeNameAsAWildcard()
	{
		var stem = TestIsolationHelpers.GenerateUniqueName("DECO").ToUpperInvariant();
		await CommandAsync($"@attribute/access {stem}=");
		await CommandAsync($"@attribute/access {stem}X=");
		await CommandAsync($"@attribute/enum | {stem}X=a b|c");

		await CommandAsync($"@attribute/decompile {stem}");
		await CommandAsync($"@attribute/decompile {stem}?");

		await Assert.That(Told($"@attribute/decompile: 1 attributes match pattern '{stem}'")).IsTrue();
		await Assert.That(Told($"@attribute/decompile: 1 attributes match pattern '{stem}?'")).IsTrue();
		await Assert.That(Told($"@attribute/enum | {stem}X=a b|c")).IsTrue();
	}

	// ---- As a mortal: God passes every permission check vacuously ----------------------------------

	[Test]
	public async Task Mortal_CannotSetARestriction()
	{
		var attr = await TableAttributeAsync("MORTLIM");
		var mortal = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), ConnectionService, "LimitMortal");

		await CommandParser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain($"@attribute/limit {attr}=^x$"));
		await CommandParser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain($"@attribute/enum {attr}=x"));

		await Assert.That(Told(mortal.DbRef, "Permission denied. You need the config.admin permission.")).IsTrue();
		await Assert.That(await FunctionAsync($"valid(attrvalue,anything,{attr})")).IsEqualTo("1");
	}

	[Test]
	public async Task Mortal_WritesAreHeldToTheLimit()
	{
		var attr = await TableAttributeAsync("MORTWRITE");
		await CommandAsync($"@attribute/limit {attr}=^%[0-9%]+$");
		var mortal = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), ConnectionService, "LimitWriter");
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "LimitMortalThing");
		await CommandAsync($"@chown {thing}={mortal.DbRef}");

		await CommandParser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain($"&{attr} {thing}=42"));
		await CommandParser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain($"&{attr} {thing}=forty-two"));

		await Assert.That(await FunctionAsync($"get({thing}/{attr})")).IsEqualTo("42");
	}

	private ValueTask<CallState> CommandAsync(string command) =>
		CommandParser.CommandParse(_wizard.Handle, ConnectionService, MarkupText.Plain(command));

	private async Task<string> FunctionAsync(string expression) =>
		(await FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();
}
