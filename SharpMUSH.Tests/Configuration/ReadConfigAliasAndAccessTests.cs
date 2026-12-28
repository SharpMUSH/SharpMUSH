using SharpMUSH.Configuration;

namespace SharpMUSH.Tests.Configuration;

/// <summary>
/// A game's own alias and access lines are read from its configuration file: PennMUSH's <c>command_alias</c> and
/// <c>function_alias</c>, and TinyMUX's and RhostMUSH's <c>alias</c>, <c>function_alias</c>, <c>flag_alias</c>,
/// <c>power_alias</c>, <c>access</c> and <c>function_access</c>. A line SharpMUSH has nothing for is reported with
/// the reason, not lumped in with the directives it does not know.
/// </summary>
public class ReadConfigAliasAndAccessTests
{
	[Test]
	public async Task PennMushWritesTheTargetFirst()
	{
		var import = await ImportAsync(ConfigurationDialect.PennMUSH,
			"command_alias @switch @sw",
			"function_alias modulo modulus",
			"attribute_alias DESCRIBE DSC",
			"command_alias lonely",
			"function_alias add my_add extra");

		await Assert.That(import.Aliases).IsEquivalentTo(new[]
		{
			new AliasDirective(AliasKind.Command, "@sw", "@switch", "command_alias @switch @sw"),
			new AliasDirective(AliasKind.Function, "modulus", "modulo", "function_alias modulo modulus")
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(import.Skipped).Contains(
			"attribute_alias DESCRIBE DSC: SharpMUSH keeps no per-game attribute aliases, so it was not carried over.");
		await Assert.That(import.Skipped).Contains(
			"command_alias lonely: an alias line names a name and what it stands for, so it was not carried over.");
		await Assert.That(import.Skipped).Contains(
			"function_alias add my_add extra: an alias is one word, so it was not carried over.");
		await Assert.That(import.Unrecognized).IsEmpty();
	}

	[Test]
	public async Task TinyMuxWritesTheAliasFirst()
	{
		var import = await ImportAsync(ConfigurationDialect.TinyMUX,
			"alias @cc @mail/cc",
			"function_alias secs2t secs2time",
			"flag_alias ab abode",
			"power_alias ann=announce",
			"attr_alias kill akill");

		await Assert.That(import.Aliases).IsEquivalentTo(new[]
		{
			new AliasDirective(AliasKind.Command, "@cc", "@mail/cc", "alias @cc @mail/cc"),
			new AliasDirective(AliasKind.Function, "secs2t", "secs2time", "function_alias secs2t secs2time"),
			new AliasDirective(AliasKind.Flag, "ab", "abode", "flag_alias ab abode"),
			new AliasDirective(AliasKind.Power, "ann", "announce", "power_alias ann=announce")
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(import.Skipped.Any(line => line.StartsWith("attr_alias kill akill: "))).IsTrue();
		await Assert.That(import.Unrecognized).IsEmpty();
	}

	/// <summary>
	/// RhostMUSH's rules for attribute names: the first entry that matches decides, a prefix named again keeps its place,
	/// <c>!prefix</c> takes one out, and an entry for one owner is kept apart. Names starting with <c>_</c> belong to
	/// wizards unless the file says otherwise.
	/// </summary>
	[Test]
	public async Task RhostMushAttributePermissionsAreRead()
	{
		var import = await ImportAsync(ConfigurationDialect.RhostMUSH,
			"atrperms sheet.:6:2 sheet.note:1:1 old.:5:5 log.:9:5 mine.:5:5:12", "atrperms !old. sheet.:5:1", "hackattr_see 1");
		var permissions = import.AttributePermissions;

		await Assert.That(import.Unrecognized).IsEmpty();
		await Assert.That(permissions.Prefixes).IsEquivalentTo(new[]
		{
			new AttributePrefixDirective("SHEET.", 5, 1), new AttributePrefixDirective("SHEET.NOTE", 1, 1), new AttributePrefixDirective("LOG.", 1, 5)
		});
		await Assert.That(permissions.Scoped).IsEquivalentTo(new[] { "MINE.:5:5:12" });
		await Assert.That(permissions.For("Sheet.Note")).IsEqualTo(new AttributePrefixDirective("SHEET.", 5, 1));
		await Assert.That(permissions.For("_hidden")).IsEqualTo(new AttributePrefixDirective("_", 5, 0));
		await Assert.That(permissions.For("old.name")).IsNull();
		await Assert.That(AttributePermissionDirectives.Default.For("_hidden")).IsEqualTo(new AttributePrefixDirective("_", 5, 5));
	}

	/// <summary>RhostMUSH has no power_alias, so in its file the line is a directive SharpMUSH does not know.</summary>
	[Test]
	public async Task RhostMushHasNoPowerAlias()
	{
		var import = await ImportAsync(ConfigurationDialect.RhostMUSH, "power_alias ann announce", "flag_alias ab abode");

		await Assert.That(import.Aliases.Select(alias => alias.Kind)).IsEquivalentTo(new[] { AliasKind.Flag });
		await Assert.That(import.Unrecognized).IsEquivalentTo(new[] { "power_alias" });
	}

	/// <summary>
	/// An access line's words become the restriction words SharpMUSH has for them, the lines for one name adding up,
	/// and a word may be abbreviated as far as TinyMUX's table allows. What has no restriction word is reported.
	/// </summary>
	[Test]
	public async Task TinyMuxAccessLinesBecomeRestrictions()
	{
		var import = await ImportAsync(ConfigurationDialect.TinyMUX,
			"access @boot wiz no_slave",
			"access @dig builder",
			"access @dig no_guest",
			"access @ps disabled",
			"function_access lwho god",
			"function_access lstats builder");

		var restrictions = import.Options.Restriction;
		await Assert.That(restrictions.CommandRestrictions["@boot"]).IsEquivalentTo(new[] { "wizard" });
		await Assert.That(restrictions.CommandRestrictions["@dig"]).IsEquivalentTo(new[] { "builder noguest" });
		await Assert.That(restrictions.CommandRestrictions["@ps"]).IsEquivalentTo(new[] { "nobody" });
		await Assert.That(restrictions.FunctionRestrictions["lwho"]).IsEquivalentTo(new[] { "god" });
		await Assert.That(restrictions.FunctionRestrictions.ContainsKey("lstats")).IsFalse()
			.Because("builder is the only word that says who may call it, and a function has no restriction for it");
		await Assert.That(import.Skipped).Contains(
			"access @boot wiz no_slave: carried over as wizard; SharpMUSH has no restriction for no_slave.");
		await Assert.That(import.Skipped).Contains(
			"function_access lstats builder: SharpMUSH has no restriction for builder, so it was not carried over and SharpMUSH's own restriction stays.");
		await Assert.That(import.Unrecognized).IsEmpty();
	}

	/// <summary>
	/// A line whose only words saying who may use the command have no restriction here is not carried over: leaving
	/// them out would open the command to everyone. A word clearing a permission loosens TinyMUX's own default, and a
	/// switch is not something SharpMUSH restricts; both are reported.
	/// </summary>
	[Test]
	public async Task AnAccessLineThatWouldWidenACommandIsNotCarried()
	{
		var import = await ImportAsync(ConfigurationDialect.TinyMUX,
			"access @admin staff no_guest",
			"access @find !wizard",
			"access @mail/cc wizard",
			"attr_access desc wizard");

		await Assert.That(import.Options.Restriction.CommandRestrictions.Keys)
			.DoesNotContain("@admin").And.DoesNotContain("@find").And.DoesNotContain("@mail/cc").And.DoesNotContain("@mail");
		await Assert.That(import.Skipped).Contains(
			"access @admin staff no_guest: SharpMUSH has no restriction for staff, so it was not carried over and SharpMUSH's own restriction stays.");
		await Assert.That(import.Skipped.Single(line => line.StartsWith("access @find !wizard: "))).Contains("loosens");
		await Assert.That(import.Skipped).Contains(
			"access @mail/cc wizard: SharpMUSH restricts a command, not one of its switches, so it was not carried over.");
		await Assert.That(import.Skipped.Any(line => line.StartsWith("attr_access desc wizard: "))).IsTrue();
	}

	/// <summary>
	/// TinyMUX's lines for one command add up, so once a line saying who may use the command is left out, the words
	/// the command's other lines carry cannot stand alone, in either order. Only disabling it or leaving it to God
	/// holds whatever else applies, so that stays.
	/// </summary>
	[Test]
	public async Task AnAccessLineLeftOutTakesTheCommandsOtherWordsWithIt()
	{
		var import = await ImportAsync(ConfigurationDialect.TinyMUX,
			"access @emit staff",
			"access @emit no_guest",
			"access @pemit no_guest",
			"access @pemit staff",
			"access @oemit disabled",
			"access @oemit staff",
			"access @remit staff",
			"access @remit disabled",
			"access @lemit disabled staff");

		var restrictions = import.Options.Restriction.CommandRestrictions;
		await Assert.That(restrictions.ContainsKey("@emit")).IsFalse();
		await Assert.That(restrictions.ContainsKey("@pemit")).IsFalse();
		await Assert.That(restrictions["@oemit"]).IsEquivalentTo(new[] { "nobody" });
		await Assert.That(restrictions["@remit"]).IsEquivalentTo(new[] { "nobody" });
		await Assert.That(restrictions["@lemit"]).IsEquivalentTo(new[] { "nobody" });
		await Assert.That(import.Skipped).Contains(
			"The access lines for @emit: noguest was not carried over either, since without the line SharpMUSH has no restriction for it would let in someone the source turns away.");
		await Assert.That(import.Skipped.Any(line => line.StartsWith("The access lines for @oemit"))).IsFalse()
			.Because("nothing @oemit's lines carry is left out");
		await Assert.That(import.Skipped).Contains("access @lemit disabled staff: carried over as nobody only; SharpMUSH has no restriction for staff.");
		await Assert.That(import.NeedsReview).Contains(
			"access @emit staff: SharpMUSH has no restriction for staff, so it was not carried over and SharpMUSH's own restriction stays.")
			.Because("the import report asks staff to check a command the source held tighter than SharpMUSH can");
		await Assert.That(import.NeedsReview.Any(line => line.StartsWith("The access lines for @pemit"))).IsTrue();
		await Assert.That(import.NeedsReview.Any(line => line.StartsWith("access @oemit disabled"))).IsFalse();
	}

	/// <summary>
	/// RhostMUSH's royalty is its wizard level. Its shortest spellings differ from TinyMUX's: <c>ro</c> is too short
	/// for royalty, so it is robot.
	/// </summary>
	[Test]
	public async Task RhostMushAccessWordsAreItsOwn()
	{
		var import = await ImportAsync(ConfigurationDialect.RhostMUSH,
			"access @wall roy",
			"access @pcreate councilor",
			"access @nuke ro");

		var restrictions = import.Options.Restriction.CommandRestrictions;
		await Assert.That(restrictions["@wall"]).IsEquivalentTo(new[] { "wizard" });
		await Assert.That(restrictions.ContainsKey("@pcreate")).IsFalse();
		await Assert.That(restrictions.ContainsKey("@nuke")).IsFalse();
		await Assert.That(import.Skipped).Contains(
			"access @nuke ro: SharpMUSH has no restriction for robot, so it was not carried over and SharpMUSH's own restriction stays.");
	}

	/// <summary>PennMUSH has no access directive; in a mush.cnf it is one SharpMUSH does not know.</summary>
	[Test]
	public async Task AMushCnfHasNoAccessDirective()
	{
		var import = await ImportAsync(ConfigurationDialect.PennMUSH, "access @boot wizard");

		await Assert.That(import.Options.Restriction.CommandRestrictions.ContainsKey("@boot")).IsFalse();
		await Assert.That(import.Unrecognized).IsEquivalentTo(new[] { "access" });
	}

	private static async Task<PennMushConfigImport> ImportAsync(ConfigurationDialect dialect, params string[] lines)
	{
		var path = Path.Join(Path.GetTempPath(), $"sharpmush-conf-{Guid.NewGuid():N}.conf");
		await File.WriteAllLinesAsync(path, ["mud_name Aliased", .. lines]);
		try
		{
			return ReadPennMushConfig.Import(path, followIncludes: false, dialect);
		}
		finally
		{
			File.Delete(path);
		}
	}
}
