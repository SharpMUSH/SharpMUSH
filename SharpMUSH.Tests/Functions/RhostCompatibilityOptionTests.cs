using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// The RhostMUSH compatibility options, each off and on. Expected values with an option on are a live
/// RhostMUSH 5.11.2's answers. Options are scoped to the test's own async flow
/// (<see cref="TestOptionsOverride"/>), so the tests running beside these see the defaults.
/// </summary>
public class RhostCompatibilityOptionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.FunctionParser;
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	private async Task<string> EvaluateAsync(string code, Func<CompatibilityOptions, CompatibilityOptions> options)
	{
		using var scope = TestOptionsOverride.Scope(configured => configured with { Compatibility = options(configured.Compatibility) });
		return (await Parser.EvaluateAsync(MarkupText.Plain(code))).ToPlainText();
	}

	[Test]
	[Arguments("edit(abcabc,b,X,1)", "aXcaXc", "aXcabc")]
	[Arguments("edit(abcabc,b,X,1x)", "aXcaXc", "aXcabc")]
	[Arguments("edit(abcabc,b,X,-1)", "aXcaXc", "aXcabc")]
	[Arguments("edit(abcabc,b,X,0)", "aXcaXc", "aXcaXc")]
	[Arguments("edit(abcabc,b,X,c,Y)", "aXYaXY", "aXcaXc")]
	[Arguments("edit(abcabc,b,X,,2)", "2a2X2c2a2X2c2", "aXcaXc")]
	[Arguments("edit(abcabc,$,X,1)", "abcabcX", "abcabcX")]
	[Arguments("edit(abcabc,b,X)", "aXcaXc", "aXcaXc")]
	[Arguments("edit(abcabc,b,X,c,Y,a,Z)", "ZXYZXY", "#-1 FUNCTION (EDIT) EXPECTS BETWEEN 3 AND 5 ARGUMENTS BUT GOT 7")]
	public async Task RhostEdit(string code, string off, string on)
	{
		await Assert.That(await EvaluateAsync(code, options => options with { RhostEdit = false })).IsEqualTo(off);
		await Assert.That(await EvaluateAsync(code, options => options with { RhostEdit = true })).IsEqualTo(on);
	}

	[Test]
	public async Task RhostLroomsFollowsExitsWithoutALimit()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("RhostLrooms");
		var rooms = (await EvaluateAsync($"[setq(0,num(dig({name}A)))][setq(1,num(dig({name}B)))][setq(2,num(dig({name}C)))][null(open({name}AB,%q1,%q0),open({name}BC,%q2,%q1))]%q0 %q1 %q2",
			options => options)).Split(' ');
		await Assert.That(rooms.Length).IsEqualTo(3);
		var (a, b, c) = (rooms[0], rooms[1], rooms[2]);

		await Assert.That(await EvaluateAsync($"lrooms({a},0)", options => options with { RhostLrooms = false })).IsEqualTo(string.Empty);
		await Assert.That(await EvaluateAsync($"lrooms({a},51)", options => options with { RhostLrooms = false }))
			.IsEqualTo(ErrorMessages.Returns.NumberOutOfRange);
		await Assert.That(await EvaluateAsync($"lrooms({a},0)", options => options with { RhostLrooms = true })).IsEqualTo($"{b} {c}");
		await Assert.That(await EvaluateAsync($"lrooms({a},51)", options => options with { RhostLrooms = true })).IsEqualTo($"{b} {c}");
		await Assert.That(await EvaluateAsync($"lrooms({a},-3)", options => options with { RhostLrooms = true })).IsEqualTo(b);
	}

	[Test]
	public async Task RhostEditKeepsTheMarkupAroundTheEdit()
	{
		var result = await EvaluateAsync("edit(ab[ansi(r,c)]abc,c,X,1)", options => options with { RhostEdit = true });
		await Assert.That(result).IsEqualTo("abXabc");
	}

	[Test]
	[Arguments("map(test/MAP_ARGS,a b)", "<a|1|> <b|2|>", "<a||> <b||>")]
	[Arguments("map(test/MAP_ARGS,a b,,,x)", "<a|x|> <b|x|>", "<a|x|> <b|x|>")]
	[Arguments(@"map(#lambda/<\%0|\%1>,a b)", "<a|1> <b|2>", "<a|> <b|>")]
	public async Task RhostMapArgs(string code, string off, string on)
	{
		var thing = await CreateThingAsync("RhostMapArgs");
		await CommandAsync($"&MAP_ARGS {thing}=<%0|%1|%2>");
		code = code.Replace("test", thing.ToString());

		await Assert.That(await EvaluateAsync(code, options => options with { RhostMapArgs = false })).IsEqualTo(off);
		await Assert.That(await EvaluateAsync(code, options => options with { RhostMapArgs = true })).IsEqualTo(on);
	}

	[Test]
	public async Task RhostLattrOffKeepsTheDelimiterAndRefusesMore()
	{
		var thing = await LattrThingAsync();

		await Assert.That(await EvaluateAsync($"lattr({thing}/V*,|)", options => options with { RhostLattr = false }))
			.IsEqualTo("VA|VB|VC");
		await Assert.That(await EvaluateAsync($"lattr({thing}/V*,,$)", options => options with { RhostLattr = false }))
			.IsEqualTo("#-1 FUNCTION (LATTR) EXPECTS 1 OR 2 ARGUMENTS BUT GOT 3");
	}

	[Test]
	[Arguments("lattr(test/V*,|)", "VA VB VC")]
	[Arguments("lattr(test/V*,,$)", "VA")]
	[Arguments("lattr(test/V*,,^)", "VB")]
	[Arguments("lattr(test/V*,,>)", "VC")]
	[Arguments("lattr(test/V*,,<)", "VA")]
	[Arguments("lattr(test/V*,,l)", "3 1")]
	[Arguments("lattr(test/V*,,1)", "VA VB VC")]
	[Arguments("lattr(test/V*,,2)", "")]
	[Arguments("lattr(test/V*,,~2-2)", "VB VC")]
	[Arguments("lattr(test/V*,,~0-2)", "VA")]
	[Arguments("lattr(test/V*,,|,m)", "VC")]
	[Arguments("lattr(test/V*,,&,)", "")]
	[Arguments("lattr(test/V*,,+)", "")]
	[Arguments("lattr(test/^V.$,,,,1)", "VA VB VC")]
	[Arguments("lattr(test/T*)", "TREE TREE`LEAF")]
	[Arguments("lattr(test/T*,,,,,1)", "TREE")]
	public async Task RhostLattrLayout(string code, string expected)
	{
		var thing = await LattrThingAsync();
		await Assert.That(await EvaluateAsync(code.Replace("test", thing.ToString()), options => options with { RhostLattr = true }))
			.IsEqualTo(expected);
	}

	[Test]
	[Arguments("printf(|$-5s|,abc)", "#-1 PRINTF ARGUMENT COUNT MISMATCH", "|abc  |")]
	[Arguments("printf(|%%-5s|,abc)", "|abc  |", "|%-5s|")]
	[Arguments("printf(<$&-3s>,a%rb)", "#-1 PRINTF ARGUMENT COUNT MISMATCH", "<a  >\n b  ")]
	[Arguments("printf(abc)", "abc", "#-1 FUNCTION (PRINTF) EXPECTS AT LEAST 2 ARGUMENTS BUT GOT 1")]
	public async Task RhostPrintf(string code, string off, string on)
	{
		await Assert.That(await EvaluateAsync(code, options => options with { RhostPrintf = false })).IsEqualTo(off);
		await Assert.That((await EvaluateAsync(code, options => options with { RhostPrintf = true })).Replace("\r\n", "\n"))
			.IsEqualTo(on);
	}

	/// <summary>A configuration file sets the options by their names, and leaves them off when it does not name them.</summary>
	[Test]
	public async Task OptionsAreReadFromAConfigurationFile()
	{
		var path = Path.Combine(Path.GetTempPath(), $"sharpmush-rhost-options-{Guid.NewGuid():N}.cnf");
		try
		{
			await File.WriteAllTextAsync(path, "rhost_edit yes\nrhost_lattr yes\nrhost_printf yes\nrhost_map_args yes\n");
			var on = SharpMUSH.Configuration.ReadPennMushConfig.Create(path).Compatibility;
			await File.WriteAllTextAsync(path, string.Empty);
			var off = SharpMUSH.Configuration.ReadPennMushConfig.Create(path).Compatibility;

			await Assert.That(new[] { on.RhostEdit, on.RhostLattr, on.RhostPrintf, on.RhostMapArgs })
				.IsEquivalentTo(new[] { true, true, true, true });
			await Assert.That(new[] { off.RhostEdit, off.RhostLattr, off.RhostPrintf, off.RhostMapArgs })
				.IsEquivalentTo(new[] { false, false, false, false });
		}
		finally
		{
			File.Delete(path);
		}
	}

	/// <summary>
	/// A package's code keeps SharpMUSH's rules in a game that has another server's on; the game's own code, and a
	/// package's attribute with a dialect flag, keep the game's.
	/// </summary>
	[Test]
	[Arguments("lattr(me/TREE`*)", "TREE`LEAF", "TREE`LEAF TREE`LEAF`DEEP")]
	[Arguments("edit(abcabc,b,X,1)", "aXcaXc", "aXcabc")]
	[Arguments("trim(xaax,x)", "aa", "xaax")]
	[Arguments("and(1,abc)", "1", "0")]
	[Arguments("[wildmatch(b,b)]", "#-1 FUNCTION (WILDMATCH) NOT FOUND", "1")]
	public async Task PackageCodeKeepsSharpMushsRules(string code, string ours, string theirs)
	{
		var thing = await LattrThingAsync();
		await CommandAsync($"&TREE`LEAF`DEEP {thing}=deep");
		await CommandAsync($"&CODE {thing}={code}");
		await CommandAsync($"&OWN {thing}={code}");
		await CommandAsync($"@set {thing}/OWN=rhost");
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
		var package = TestIsolationHelpers.GenerateUniqueName("rules").ToLowerInvariant();

		await Assert.That(await UnderOtherRulesAsync($"u({thing}/CODE)")).IsEqualTo(theirs);
		await registry.UpsertPackageObjectAsync(new PackageObjectRecord(package, "thing", thing.ToString(), "thing"));
		try
		{
			await Assert.That(await UnderOtherRulesAsync($"u({thing}/CODE)")).IsEqualTo(ours);
			await Assert.That(await UnderOtherRulesAsync($"u({thing}/OWN)")).IsEqualTo(theirs);
		}
		finally
		{
			await registry.RemovePackageObjectAsync(package, "thing");
		}

		await Assert.That(await UnderOtherRulesAsync($"u({thing}/CODE)")).IsEqualTo(theirs);
	}

	/// <summary>A package can put an attribute on an object it did not create, such as the game's HTTP handler.</summary>
	[Test]
	public async Task OnlyTheAttributeAPackagePutThereKeepsSharpMushsRules()
	{
		var thing = await CreateThingAsync("Handler");
		await CommandAsync($"&PLACED {thing}=edit(abcabc,b,X,1)");
		await CommandAsync($"&GAMES {thing}=edit(abcabc,b,X,1)");
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
		var package = TestIsolationHelpers.GenerateUniqueName("placed").ToLowerInvariant();
		await registry.UpsertManagedAttributeAsync(new ManagedAttributeRecord(package, thing.ToString(), "PLACED", "", "", "1"));
		try
		{
			await Assert.That(await UnderOtherRulesAsync($"[u({thing}/PLACED)]|[u({thing}/GAMES)]")).IsEqualTo("aXcaXc|aXcabc");
		}
		finally
		{
			await registry.RemoveManagedAttributeAsync(package, thing.ToString(), "PLACED");
		}
	}

	/// <summary>
	/// A package's code changes the game without the SIDEFX flag, and its <c>@function</c> runs as the object that holds
	/// it, which the game's own do not.
	/// </summary>
	[Test]
	public async Task PackageCodeHasItsSideEffectsAndItsFunctionsRunAsTheirObject()
	{
		var thing = await CreateThingAsync("Rules");
		var function = TestIsolationHelpers.GenerateUniqueName("rulesfn").ToLowerInvariant();
		await CommandAsync($"&MARK {thing}=attrib_set(%!/MARKED,yes)[get(%!/MARKED)]");
		await CommandAsync($"&WHO {thing}=%!");
		await CommandAsync($"@set {thing}=!wizard");
		await CommandAsync($"@function {function}={thing},WHO");
		var registry = WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
		var package = TestIsolationHelpers.GenerateUniqueName("rules").ToLowerInvariant();
		var marks = $"objeval({thing},u({thing}/MARK))";

		await Assert.That(await UnderOtherRulesAsync(marks)).StartsWith("#-1 FUNCTION DISABLED");
		await Assert.That(await UnderOtherRulesAsync($"{function}()")).IsEqualTo("#1");
		await registry.UpsertPackageObjectAsync(new PackageObjectRecord(package, "thing", thing.ToString(), "thing"));
		try
		{
			await Assert.That(await UnderOtherRulesAsync(marks)).IsEqualTo("yes");
			await Assert.That(await UnderOtherRulesAsync($"{function}()")).IsEqualTo($"#{thing.Number}");
		}
		finally
		{
			await registry.RemovePackageObjectAsync(package, "thing");
		}
	}

	private Task<string> UnderOtherRulesAsync(string code) => EvaluateAsync(code, options => options with
	{
		RhostEdit = true,
		RhostLattr = true,
		TinyTrimFun = true,
		MuxLogic = true,
		SidefxFlag = true,
		MuxFunctionCaller = true,
		Dialect = "rhost"
	});

	private async Task<DBRef> LattrThingAsync()
	{
		var thing = await CreateThingAsync("RhostLattr");
		await CommandAsync($"&VA {thing}=$whee:think hi");
		await CommandAsync($"&VB {thing}=^*wow*:think x");
		await CommandAsync($"&VC {thing}=plain");
		await CommandAsync($"@set {thing}/VC=mortal_dark");
		await CommandAsync($"&TREE {thing}=branch");
		await CommandAsync($"&TREE`LEAF {thing}=leaf");
		return thing;
	}

	private async Task<DBRef> CreateThingAsync(string name)
	{
		var result = await TestIsolationHelpers.CreateObjectCommandAsync(CommandParser, ConnectionService,
			TestIsolationHelpers.GenerateUniqueName(name));
		return DBRef.Parse(result.Message.ToPlainText().Trim());
	}

	private ValueTask<CallState> CommandAsync(string command)
		=> CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
}
