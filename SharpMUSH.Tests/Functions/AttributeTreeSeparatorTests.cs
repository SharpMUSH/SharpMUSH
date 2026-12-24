using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// <c>attribute_tree_separators</c>: extra characters a typed attribute name or wildcard pattern may use where
/// <c>`</c> goes. Each is read as <c>`</c> before the name is stored or looked up, so only <c>`</c> is ever stored.
/// </summary>
public class AttributeTreeSeparatorTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	private static IDisposable Separators(string? extra)
		=> TestOptionsOverride.Scope(o => o with { Attribute = o.Attribute with { TreeSeparators = extra } });

	private static IDisposable Display(string? extra, string? display)
		=> TestOptionsOverride.Scope(o => o with { Attribute = o.Attribute with { TreeSeparators = extra, TreeDisplay = display } });

	private async Task<string> EvalAsync(string expression)
		=> (await FunctionParser.FunctionParse(MarkupText.Plain(expression)))!.Message.ToPlainText();

	[Test]
	[Arguments("DATA.NAME", ".", "DATA`NAME")]
	[Arguments("DATA.NAME", null, "DATA.NAME")]
	[Arguments("DATA.NAME", "", "DATA.NAME")]
	[Arguments("A.B-C", ".-", "A`B`C")]
	[Arguments("DATA`NAME", ".", "DATA`NAME")]
	[Arguments("DATA.*", ".", "DATA`*")]
	public async Task ATypedNameReadsEachExtraSeparatorAsABacktick(string typed, string? extra, string expected)
		=> await Assert.That(AttributeTreeSeparators.Typed(typed, extra)).IsEqualTo(expected);

	[Test]
	[Arguments(".", ".")]
	[Arguments("_~'", "_~'")]
	[Arguments(". - .", ".-")]
	[Arguments("", "")]
	[Arguments("a", null)]
	[Arguments("1", null)]
	[Arguments(";", null)]
	[Arguments(",", null)]
	[Arguments("*", null)]
	[Arguments("\"", null)]
	[Arguments("|", null)]
	public async Task OnlyPunctuationNothingElseReadsMayBeASeparator(string requested, string? expected)
		=> await Assert.That(AttributeTreeSeparators.Normalized(requested)).IsEqualTo(expected);

	[Test]
	[Arguments("A_B~C'D", "_~'", "A`B`C`D")]
	public async Task TheOtherSeparatorsReadAsABacktickToo(string typed, string extra, string expected)
		=> await Assert.That(AttributeTreeSeparators.Typed(typed, extra)).IsEqualTo(expected);

	[Test]
	[Arguments("DATA`NAME", ".", ".", "DATA.NAME")]
	[Arguments("A`B`C", ".-", "-", "A-B-C")]
	[Arguments("DATA`NAME", ".", null, "DATA`NAME")]
	[Arguments("DATA`NAME", ".", "`", "DATA`NAME")]
	[Arguments("DATA`NAME", null, ".", "DATA`NAME")]
	[Arguments("DATA`NAME", "-", ".", "DATA`NAME")]
	public async Task AListingShowsTreesWithTheDisplaySeparatorOnlyWhileItIsOneOfTheSeparators(string stored,
		string? extra, string? display, string expected)
		=> await Assert.That(AttributeTreeSeparators.Shown(stored, display, extra)).IsEqualTo(expected);

	[Test]
	public async Task ListingsShowTheDisplaySeparatorAndItsNamesReadBack()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepShow");

		using (Display(".", "."))
		{
			await EvalAsync($"attrib_set({holder}/SHOW.NAME,Ada)");
			await Assert.That(await EvalAsync($"lattr({holder}/**)")).IsEqualTo("SHOW SHOW.NAME");
			await Assert.That(await EvalAsync($"xattr({holder}/**,1,2)")).IsEqualTo("SHOW SHOW.NAME");
			await Assert.That(await EvalAsync($"grep({holder},SHOW**,Ada)")).IsEqualTo("SHOW.NAME");
			await Assert.That(await EvalAsync($"iter(lattr({holder}/SHOW.*),get({holder}/##))")).IsEqualTo("Ada");
		}

		using (Display(".", null))
		{
			await Assert.That(await EvalAsync($"lattr({holder}/**)")).IsEqualTo("SHOW SHOW`NAME");
		}
	}

	[Test]
	public async Task WithTheOptionOffADotIsPartOfTheName()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepOff");

		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/OFFDATA.NAME,plain)");
			await Assert.That(await EvalAsync($"lattr({holder}/OFFDATA*)")).IsEqualTo("OFFDATA.NAME");
			await Assert.That(await EvalAsync($"get({holder}/OFFDATA`NAME)")).IsEqualTo(string.Empty);
		}
	}

	[Test]
	public async Task WithADotSetADottedNameIsStoredAsATree()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepSet");

		using (Separators("."))
		{
			await EvalAsync($"attrib_set({holder}/data.name,Ada)");
			await Assert.That(await EvalAsync($"lattr({holder}/**)")).IsEqualTo("DATA DATA`NAME");
			await Assert.That(await EvalAsync($"get({holder}/data`name)")).IsEqualTo("Ada");
			await Assert.That(await EvalAsync($"get({holder}/data.name)")).IsEqualTo("Ada");
			await Assert.That(await EvalAsync($"hasattr({holder}/data.name)")).IsEqualTo("1");
		}
	}

	[Test]
	public async Task AnAmpersandCommandWithADottedNameWritesTheTree()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepAmp");

		using (Separators("."))
		{
			var before = WebAppFactoryArg.Notifications.CountFor(WebAppFactoryArg.ExecutorDBRef);
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&colour.eyes {holder}=grey"));
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {holder}=colour.hair:black"));
			await Assert.That(await EvalAsync($"get({holder}/COLOUR`EYES)")).IsEqualTo("grey");
			await Assert.That(await EvalAsync($"get({holder}/COLOUR`HAIR)")).IsEqualTo("black");

			var heard = WebAppFactoryArg.Notifications.For(WebAppFactoryArg.ExecutorDBRef).Skip(before).ToList();
			await Assert.That(heard.Any(line => line.EndsWith("/COLOUR`EYES - Set."))).IsTrue();
			await Assert.That(heard.Any(line => line.EndsWith("/COLOUR`HAIR - Set."))).IsTrue();
		}
	}

	[Test]
	public async Task AWildcardPatternUsesTheExtraSeparatorAsATreeLevel()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepPat");

		using (Separators("."))
		{
			await EvalAsync($"attrib_set({holder}/STAT`STR,3)");
			await EvalAsync($"attrib_set({holder}/STAT`STR`BONUS,1)");
			await Assert.That(await EvalAsync($"lattr({holder}/stat.*)")).IsEqualTo("STAT`STR");
			await Assert.That(await EvalAsync($"lattr({holder}/stat.**)")).IsEqualTo("STAT`STR STAT`STR`BONUS");
		}
	}

	[Test]
	public async Task ARegularExpressionKeepsItsDot()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepRegex");

		using (Separators("."))
		{
			await EvalAsync($"attrib_set({holder}/DOTA,1)");
			await Assert.That(await EvalAsync($"reglattr({holder}/^D.TA$)")).IsEqualTo("DOTA");
		}
	}

	[Test]
	public async Task UFindsADottedNameAsATree()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepU");

		using (Separators("."))
		{
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&FN`DOUBLE {holder}=mul(%0,2)"));
			await Assert.That(await EvalAsync($"u({holder}/fn.double,21)")).IsEqualTo("42");
		}
	}

	private AttributeTreeSeparatorConversion Conversion
		=> (AttributeTreeSeparatorConversion)WebAppFactoryArg.Services.GetRequiredService<IAttributeTreeSeparatorConversion>();

	private async Task<SharpObject> ObjectAsync(DBRef dbref)
		=> (await WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>().Send(new GetObjectNodeQuery(dbref)))
			.Expect<AnySharpObject>().Object();

	[Test]
	public async Task TheChangeRenamesAnAttributeAndItsLeavesKeepingValueAndFlags()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepMove");
		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/OLD.NAME,first)");
			await EvalAsync($"attrib_set({holder}/OLD.NAME`LEAF,second)");
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {holder}/OLD.NAME=no_command"));
		}

		var (renamed, skipped) = await Conversion.RenameObjectAsync(await ObjectAsync(holder), ".");

		await Assert.That(renamed).IsEqualTo(2);
		await Assert.That(skipped).IsEmpty();
		using (Separators(null))
		{
			await Assert.That(await EvalAsync($"lattr({holder}/**)")).IsEqualTo("OLD OLD`NAME OLD`NAME`LEAF");
			await Assert.That(await EvalAsync($"get({holder}/OLD`NAME)")).IsEqualTo("first");
			await Assert.That(await EvalAsync($"get({holder}/OLD`NAME`LEAF)")).IsEqualTo("second");
			await Assert.That(await EvalAsync($"hasflag({holder}/OLD`NAME,no_command)")).IsEqualTo("1");
		}
	}

	[Test]
	public async Task TheChangeKeepsANameWhoseNewNameIsTakenOrHasAnEmptyLevel()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepKeep");
		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/TAKEN.NAME,dotted)");
			await EvalAsync($"attrib_set({holder}/TAKEN`NAME,tree)");
			await EvalAsync($"attrib_set({holder}/ENDS.,dot)");
		}

		var (renamed, skipped) = await Conversion.RenameObjectAsync(await ObjectAsync(holder), ".");

		await Assert.That(renamed).IsEqualTo(0);
		await Assert.That(skipped.Select(skip => skip.Attribute)).IsEquivalentTo(["TAKEN.NAME", "ENDS."]);
		using (Separators(null))
		{
			await Assert.That(await EvalAsync($"get({holder}/TAKEN.NAME)")).IsEqualTo("dotted");
			await Assert.That(await EvalAsync($"get({holder}/TAKEN`NAME)")).IsEqualTo("tree");
		}
	}

	[Test]
	public async Task TheChangeRenamesIdSetsAndJoinsOneThatHasTheNewName()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepIds");
		using (Separators(null))
		{
			foreach (var set in new[] { "SEEN.NEWS=1:3", "SEEN`NEWS=9", "SEEN.MAP=70~1/37/0", "KEPT.NAME=4", "ENDS.=5" })
			{
				await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@ids {holder}/{set}"));
			}

			await EvalAsync($"attrib_set({holder}/KEPT.NAME,dotted)");
			await EvalAsync($"attrib_set({holder}/KEPT`NAME,tree)");
		}

		var (_, skipped) = await Conversion.RenameObjectAsync(await ObjectAsync(holder), ".");

		await Assert.That(skipped.Select(skip => skip.Attribute)).IsEquivalentTo(["KEPT.NAME", "ENDS."]);
		using (Separators("."))
		{
			await Assert.That(await EvalAsync($"ids({holder}/seen.news)|[ids({holder}/seen.map)]|[ids({holder}/kept.name)]"))
				.IsEqualTo("1:3 9|69:71/37/0|4");
		}

		using (Separators(null))
		{
			await Assert.That(await EvalAsync($"ids({holder})")).IsEqualTo("ENDS. KEPT.NAME SEEN`MAP SEEN`NEWS");
		}
	}

	[Test]
	public async Task TwoNamesThatWouldShareANewNameKeepTheSecond()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepShare");
		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/PAIR.NAME,dotted)");
			await EvalAsync($"attrib_set({holder}/PAIR-NAME,dashed)");
		}

		var (renamed, skipped) = await Conversion.RenameObjectAsync(await ObjectAsync(holder), ".-");

		await Assert.That(renamed).IsEqualTo(1);
		await Assert.That(skipped).Count().IsEqualTo(1);
		using (Separators(null))
		{
			var kept = skipped[0].Attribute;
			var moved = kept == "PAIR.NAME" ? "dashed" : "dotted";
			await Assert.That(await EvalAsync($"get({holder}/PAIR`NAME)")).IsEqualTo(moved);
			await Assert.That(await EvalAsync($"get({holder}/{kept})")).IsEqualTo(kept == "PAIR.NAME" ? "dotted" : "dashed");
		}
	}

	[Test]
	public async Task ARenameCutShortIsFinishedByTheNextRun()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepHalf");
		using (Separators(null))
		{
			// The copy made before the cut, and the old name not yet cleared.
			await EvalAsync($"attrib_set({holder}/HALF.DONE,same)");
			await EvalAsync($"attrib_set({holder}/HALF`DONE,same)");
		}

		var (renamed, skipped) = await Conversion.RenameObjectAsync(await ObjectAsync(holder), ".");

		await Assert.That(renamed).IsEqualTo(1);
		await Assert.That(skipped).IsEmpty();
		using (Separators(null))
		{
			await Assert.That(await EvalAsync($"lattr({holder}/**)")).IsEqualTo("HALF HALF`DONE");
			await Assert.That(await EvalAsync($"get({holder}/HALF`DONE)")).IsEqualTo("same");
		}
	}

	[Test]
	public async Task SettingAKeptNameNamesItInTheReply()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepKeptSet");
		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/KEEP.ME,dotted)");
			await EvalAsync($"attrib_set({holder}/KEEP`ME,tree)");
		}

		using (Separators("."))
		{
			var before = WebAppFactoryArg.Notifications.CountFor(WebAppFactoryArg.ExecutorDBRef);
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&keep.me {holder}=changed"));
			var heard = WebAppFactoryArg.Notifications.For(WebAppFactoryArg.ExecutorDBRef).Skip(before).ToList();
			await Assert.That(heard.Any(line => line.EndsWith("/KEEP.ME - Set."))).IsTrue();
		}

		using (Separators(null))
		{
			await Assert.That(await EvalAsync($"get({holder}/KEEP.ME)")).IsEqualTo("changed");
			await Assert.That(await EvalAsync($"get({holder}/KEEP`ME)")).IsEqualTo("tree");
		}
	}

	[Test]
	public async Task AnEnumDelimiterIsNotReadAsASeparator()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("SEPENUM").ToUpperInvariant();
		using (Separators("."))
		{
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@attribute/access {name}.KIND=no_command"));
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@attribute/enum . {name}.KIND=red.blue"));
		}

		var entry = await WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>()
			.Send(new GetAttributeEntryQuery($"{name}`KIND"));
		await Assert.That(entry).IsNotNull();
		await Assert.That(entry!.Enum).IsEquivalentTo(["red", "blue"]);
	}

	[Test]
	public async Task ARenamedEntryKeepsItsLocks()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("SEPLOCK").ToUpperInvariant();
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@attribute/access {name}=no_command"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@attribute/lock/write {name}=#1"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@attribute/rename {name}={name}X"));

		var entry = await WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>()
			.Send(new GetAttributeEntryQuery($"{name}X"));
		await Assert.That(entry).IsNotNull();
		await Assert.That(entry!.WriteLock).IsNotNull();
	}

	[Test]
	public async Task ANameTheChangeKeptIsStillReachedByItsOwnName()
	{
		var holder = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "TreeSepLiteral");
		using (Separators(null))
		{
			await EvalAsync($"attrib_set({holder}/KEPT.NAME,dotted)");
			await EvalAsync($"attrib_set({holder}/KEPT`NAME,tree)");
		}

		using (Separators("."))
		{
			await Assert.That(await EvalAsync($"get({holder}/KEPT.NAME)")).IsEqualTo("dotted");
			await EvalAsync($"wipe({holder}/KEPT.NAME)");
			await Assert.That(await EvalAsync($"get({holder}/KEPT`NAME)")).IsEqualTo("tree");
			await Assert.That(await EvalAsync($"get({holder}/KEPT.NAME)")).IsEqualTo("tree");
		}
	}
}
