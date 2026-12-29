using System.Globalization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

public class UtilityFunctionUnitTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.FunctionParser;
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IPasswordService PasswordService => WebAppFactoryArg.Services.GetRequiredService<IPasswordService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();


	[Test]
	public async Task UnsetQWithoutArgumentsClearsAllRegisters()
	{
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)));
		var before = await parser.EvaluateAsync(MarkupText.Plain("strcat(setq(LOCAL,value),listq())"));
		await Assert.That(before.ToPlainText()).IsEqualTo("LOCAL");
		var result = await parser.EvaluateAsync(MarkupText.Plain("strcat(unsetq(),listq())"));
		await Assert.That(result.ToPlainText()).IsEqualTo("");
	}

	[Test]
	[Arguments("foo", "|2")]
	[Arguments("FoO", "|2")]
	[Arguments(" foo  bAr ", "|")]
	public async Task UnsetQNormalizesNamedRegisters(string names, string expected)
	{
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)));
		var before = await parser.FunctionParse(MarkupText.Plain("strcat(setq(foo,1,BAR,2),r(foo),r(BAR))"));
		await Assert.That(before!.Message.ToPlainText()).IsEqualTo("12");
		var result = await parser.EvaluateAsync(MarkupText.Plain($"strcat(unsetq({names}),r(foo),|,r(BAR))"));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>listq([&lt;pattern&gt;])</c> lists the visible q-registers holding a non-blank value, matching
	/// <c>&lt;pattern&gt;</c> case-insensitively, in byte order. Expectations read from a live PennMUSH (#1090).
	/// </summary>
	[Test]
	[Arguments("[setq(alpha,1,beta,2)][listq(a*)]", "ALPHA")]
	[Arguments("[setq(alpha,1,beta,2)][listq(A*)]", "ALPHA")]
	[Arguments("[setq(alpha,1,beta,2)][listq()]", "ALPHA BETA")]
	[Arguments("[setq(zed,1,beta,2,alpha,3)][listq()]", "ALPHA BETA ZED")]
	[Arguments("[setq(zed,1,beta,,alpha,3)][listq()]", "ALPHA ZED")]
	[Arguments("[setq(b,1,a,2,10,3,9,4,_x,5)][listq()]", "10 9 A B _X")]
	[Arguments("[setq(alpha,1)][listq(zz*)]|", "|")]
	[Arguments("[setq(alpha,1,beta,2)][letq(gamma,3,listq())]", "ALPHA BETA GAMMA")]
	[Arguments("[setq(alpha,1,beta,2)][letq(alpha,,listq())]", "BETA")]
	[Arguments("[setq(alpha,,beta,2)][letq(alpha,1,listq())]", "ALPHA BETA")]
	[Arguments("[localize([setq(n,1)][listq()])]|[listq()]", "N|")]
	public async Task ListQFiltersVisibleNonBlankRegisters(string expression, string expected)
	{
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)));
		var result = await parser.EvaluateAsync(MarkupText.Plain(expression));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>unsetq()</c> takes a space-separated list of wildcard patterns, and a lone <c>*</c> clears
	/// everything. Expectations read from a live PennMUSH (#1094).
	/// </summary>
	[Test]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(a*)]%q<alpha>|%q<beta>", "|2")]
	[Arguments("[setq(alpha,1,beta,2,gamma,3)][unsetq(a* g*)]%q<alpha>|%q<beta>|%q<gamma>", "|2|")]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(*)]%q<alpha>|%q<beta>", "|")]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(a* *)]%q<alpha>|%q<beta>", "|")]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(zz*)]%q<alpha>|%q<beta>", "1|2")]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(ALPHA)]%q<alpha>|%q<beta>", "|2")]
	[Arguments("[setq(alpha,1,beta,2)][unsetq(?eta)]%q<alpha>|%q<beta>", "1|")]
	[Arguments("[setq(n,1)][letq(n,2,[unsetq(n)][listq()])]|[listq()]", "|N")]
	[Arguments("[setq(n,1)][localize([unsetq(n)][listq()])]|[listq()]", "|N")]
	public async Task UnsetQMatchesWildcardPatterns(string expression, string expected)
	{
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)));
		var result = await parser.EvaluateAsync(MarkupText.Plain(expression));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task PCreate()
	{
		var result = (await Parser.FunctionParse(MarkupText.Plain("pcreate(John,SomePassword)")))?.Message.ToString()!;

		var a = HelperFunctions.ParseDbRef(result).Expect<DBRef>();
		var player = (await Mediator.Send(new GetObjectNodeQuery(a))).Expect<SharpPlayer>();

		await Assert.That(PasswordService.PasswordIsValid("SomePassword", player.PasswordHash)).IsTrue();
		await Assert.That(PasswordService.PasswordIsValid("SomePassword2", player.PasswordHash)).IsFalse();
	}

	/// <summary>
	/// A bell is markup, not a character in the text: each client is asked for attention the way it has
	/// one, and nothing is left in the plain text for a listen pattern to trip over.
	/// </summary>
	[Test]
	public async Task Beep()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("beep()"));

		await Assert.That(result.ToPlainText()).IsEmpty();
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("\a");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("ms-bell");
	}

	[Test]
	public async Task BeepCounted()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("beep(3)"));

		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("\a\a\a");
	}

	[Test]
	[Arguments("fn(testfunc)", "")]
	public async Task Fn(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsNotNull();
	}

	[Test]
	public async Task Functions_All()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("functions()"));
		var functions = result.ToPlainText();
		await Assert.That(functions).IsNotEmpty();
		await Assert.That(functions.Split(' ')).Contains("RAND");
		await Assert.That(functions.Split(' ')).Contains("ADD");
	}

	/// <summary>
	/// PennMUSH's <c>functions([&lt;type&gt;])</c> takes a type, not a pattern (<c>src/function.c</c>
	/// <c>list_functions</c>): "builtin", "local" (@functions) or "all"; anything else is an error.
	/// </summary>
	[Test]
	public async Task Functions_Builtin()
	{
		var functions = (await Parser.EvaluateAsync(MarkupText.Plain("functions(builtin)"))).ToPlainText();
		await Assert.That(functions.Split(' ')).Contains("ADD");
	}

	/// <summary>
	/// A second spelling of a function is listed under its own name, beside the one it shares an
	/// implementation with.
	/// </summary>
	[Test]
	[Arguments("INSERT")]
	[Arguments("LINSERT")]
	[Arguments("NSEARCH")]
	[Arguments("NLSEARCH")]
	[Arguments("NCAND")]
	[Arguments("CNAND")]
	public async Task Functions_ListsEverySpelling(string name)
	{
		var functions = (await Parser.EvaluateAsync(MarkupText.Plain("functions(builtin)"))).ToPlainText();
		await Assert.That(functions.Split(' ')).Contains(name);
	}

	[Test]
	public async Task Functions_Local_ExcludesBuiltins()
	{
		var functions = (await Parser.EvaluateAsync(MarkupText.Plain("functions(local)"))).ToPlainText();
		await Assert.That(functions.Split(' ')).DoesNotContain("ADD");
	}

	[Test]
	[Arguments("add*")]
	[Arguments("rand")]
	public async Task Functions_AnythingButAType_IsAnError(string argument)
	{
		var result = (await Parser.EvaluateAsync(MarkupText.Plain($"functions({argument})"))).ToPlainText();
		await Assert.That(result).IsEqualTo("#-1 INVALID ARGUMENT");
	}

	[Test]
	/// <summary>
	/// Digits are valid attribute-name characters in PennMUSH - <c>attribute_names</c> lists
	/// '0'-'9' explicitly (<c>utils/gentables.c:80-81</c>) and <c>good_atr_name</c> imposes no
	/// leading-character rule beyond rejecting a leading or trailing backtick. So "123" is a valid
	/// attribute name, and the previous expectation of 0 was wrong.
	/// </summary>
	[Arguments("valid(attrname,TEST)", "1")]
	[Arguments("valid(attrname,123)", "1")]
	[Arguments("valid(attrname,`LEADING)", "0")]
	[Arguments("valid(channel,ValidUnusedChannel)", "1")]
	[Arguments("valid(channel,Two Words)", "1")]
	[Arguments("valid(channel,)", "0")]
	[Arguments("valid(channel,ValidUnusedChannel,)", "1")]
	[Arguments("valid(channel,ValidUnusedChannel,Public)", "1")]
	[Arguments("valid(channel,,Public)", "0")]
	public async Task Valid(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("visible(%#,%#)", "1")]
	public async Task Visible(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("poll()", "")]
	public async Task Poll(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsNotNull();
	}

	[Test]
	[Arguments("benchmark(add(1,2),100)", "")]
	[Arguments("benchmark(sub(5,3),50)", "")]
	public async Task Benchmark(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).Matches(@"^Average: \d+\.\d\d   Min: \d+   Max: \d+$");
	}

	[Test]
	[Arguments("colors()", "")]
	public async Task Colors(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsNotEmpty();
	}

	[Test]
	// fun_isobjid is real_parse_objid(args[0], 1) != NOTHING (src/fundb.c, src/parse.c): the object
	// must exist and the creation time must match. Expected values observed on PennMUSH 1.8.8 via
	// pennmush/test/runtest.pl: own objid 1, bare dbref 0, #1:9876543210 0, #99999:1 0, #1: 0,
	// #-1:0 0, and a strtol-style "+" before the creation time 1.
	[Arguments("isobjid(objid(#1))", "1")]
	[Arguments("isobjid(#1:+[after(objid(#1),:)])", "1")]
	[Arguments("isobjid(#1:9876543210)", "0")]
	[Arguments("isobjid(#1:0)", "0")]
	[Arguments("isobjid(#99999:1)", "0")]
	[Arguments("isobjid(#-1:0)", "0")]
	[Arguments("isobjid(notvalid)", "0")]
	[Arguments("isobjid(#1)", "0")]
	[Arguments("isobjid(#1:)", "0")]
	[Arguments("isobjid(1:0)", "0")]
	public async Task Isobjid(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("isint(123)", "1")]
	[Arguments("isint(-456)", "1")]
	[Arguments("isint(0)", "1")]
	[Arguments("isint(abc)", "0")]
	[Arguments("isint(12.34)", "0")]
	[Arguments("isint()", "0")]
	// 64-bit, as fun_isint is: it reads with parse_ival_full, which is parse_int64
	// (src/funmath.c:82-84, 1408-1416). Parsing as a 32-bit int answered 0 for every value above
	// 2147483647 — a millisecond timestamp among them — while add(), sub() and div() all treated
	// the same value as an integer.
	[Arguments("isint(2147483647)", "1")]
	[Arguments("isint(2147483648)", "1")]
	[Arguments("isint(1788678403736)", "1")]
	[Arguments("isint(9223372036854775807)", "1")]
	[Arguments("isint(-9223372036854775808)", "1")]
	[Arguments("isint(9223372036854775808)", "0")]
	public async Task Isint(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("null()", "")]
	[Arguments("null(a)", "")]
	[Arguments("null(a,b,c)", "")]
	public async Task Null(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("s(Hello)", "Hello")]
	[Arguments("s(strcat\\(a\\,b\\))", "ab")]
	public async Task S(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("@@(test)", "")]
	[Arguments("@@()", "")]
	[Arguments("@@({a,b,c})", "")]
	public async Task AtAt(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("r(0)", "0")]
	public async Task R(string str, string expected)
	{
		TestDiagnostics.WriteLine("Testing: {0}", str);
		var result = (await Parser.FunctionParse(MarkupText.Plain(str)))?.Message.ToString();
		await Assert.That(result).IsNotNull();
	}

	[Test]
	[Arguments("recv()", "")]
	public async Task Recv(string str, string expected)
	{
		TestDiagnostics.WriteLine("Testing: {0}", str);
		var result = (await Parser.FunctionParse(MarkupText.Plain(str)))?.Message.ToString();
		await Assert.That(result).IsNotNull();
	}

	[Test]
	[Arguments("sent()", "")]
	public async Task Sent(string str, string expected)
	{
		TestDiagnostics.WriteLine("Testing: {0}", str);
		var result = (await Parser.FunctionParse(MarkupText.Plain(str)))?.Message.ToString();
		await Assert.That(result).IsNotNull();
	}

	// Replaces the world's suggestion data, which @suggest and every other suggest() reads.
	[Test, NotInParallel]
	public async Task SuggestFunction()
	{
		var dataService = WebAppFactoryArg.Services.GetRequiredService<IExpandedObjectDataService>();
		var original = await dataService.GetExpandedServerDataAsync<Library.ExpandedObjectData.SuggestionData>();
		try
		{
			var suggestionData = new Library.ExpandedObjectData.SuggestionData(new Dictionary<string, HashSet<string>>
			{
				["test"] = new HashSet<string> { "apple", "application", "apply", "appreciate", "apricot", "banana", "grape" }
			});

			await dataService.SetExpandedServerDataAsync(suggestionData);

			// "aple" is a misspelling of apple
			var result1 = (await Parser.FunctionParse(MarkupText.Plain("suggest(test,aple)")))?.Message.ToString();
			await Assert.That(result1).IsNotNull();
			await Assert.That(result1).Contains("APPLE");
			await Assert.That(result1).DoesNotContain("BANANA");

			var result2 = (await Parser.FunctionParse(MarkupText.Plain("suggest(test,aple,|)")))?.Message.ToString();
			await Assert.That(result2).IsNotNull();
			await Assert.That(result2).Contains("|");

			var result3 = (await Parser.FunctionParse(MarkupText.Plain("suggest(test,app,|,2)")))?.Message.ToString();
			await Assert.That(result3).IsNotNull();
			var suggestions = result3!.Split('|');
			await Assert.That(suggestions.Length).IsLessThanOrEqualTo(2);

			var result4 = (await Parser.FunctionParse(MarkupText.Plain("suggest(nonexistent,word)")))?.Message.ToString();
			await Assert.That(result4).IsEqualTo(string.Empty);
		}
		finally { await dataService.SetExpandedServerDataAsync(original ?? new Library.ExpandedObjectData.SuggestionData()); }
	}

	[Test]
	[Arguments("suggest(test)", "test")]
	public async Task Suggest(string str, string expected)
	{
		TestDiagnostics.WriteLine("Testing: {0}", str);
		var result = (await Parser.FunctionParse(MarkupText.Plain(str)))?.Message.ToString();
		await Assert.That(result).IsNotNull();
	}

	/// <summary>
	/// <c>rand()</c> with no argument is a <em>real</em> in [0,1): <c>safe_number(get_random_d())</c>
	/// (<c>src/funmisc.c:782-786</c>). SharpMUSH answered a 31-bit integer, so <c>lt(rand(),0.5)</c>
	/// — the ordinary way to write a coin flip — was false essentially always. This asserted only
	/// that the integer parsed, which is why it never noticed.
	/// </summary>
	/// <remarks>
	/// The upper bound is <c>&lt;= 1</c> and has to be. The draw is written through
	/// <c>MushNumber.Unparse</c> (<c>SharpMUSH.Library/Utilities/MushNumber.cs:14-22</c>), which is
	/// <c>F{float_precision}</c> with trailing zeros stripped, so a draw close enough to 1 prints
	/// <c>1</c>. PennMUSH's <c>safe_number</c> is the same <c>%.*f</c> and prints the same <c>1</c>,
	/// so the engine is right and a <c>&lt; 1</c> assertion on the printed text is the thing that is
	/// wrong.
	/// <para>
	/// At the shipped six places it takes a draw of 0.9999995 or above, about one run in two million.
	/// PR #1242's CI hit it on a first run because <c>Configurable.FloatPrecision</c> was then a
	/// process-wide static that the last host to start overwrote, so the precision in force was
	/// whichever host won that race (#1245, now scoped to the evaluating engine). This assertion is
	/// the right contract either way.
	/// </para>
	/// </remarks>
	[Test]
	public async Task Rand_NoArgs()
	{
		var result = (await Parser.FunctionParse(MarkupText.Plain("rand()")))?.Message.ToPlainText();

		await Assert.That(double.TryParse(result, CultureInfo.InvariantCulture, out var value)).IsTrue();
		await Assert.That(value).IsGreaterThanOrEqualTo(0d);
		await Assert.That(value).IsLessThanOrEqualTo(1d);
	}

	/// <summary>
	/// The real <c>rand()</c> answers is written at <c>float_precision</c> like every other real,
	/// because it goes through the same <c>unparse_number</c> PennMUSH's <c>safe_number</c> does.
	/// </summary>
	/// <remarks>
	/// <see cref="TestOptionsOverride.Scope"/> sets the precision for this test's flow only; the parser
	/// reads it through its own engine's options (#1245).
	/// </remarks>
	[Test]
	[Arguments(2u)]
	[Arguments(6u)]
	[Arguments(10u)]
	public async Task RandWritesItsRealAtTheConfiguredPrecision(uint places)
	{
		using var configuration = TestOptionsOverride.Scope(options => options with
		{
			Cosmetic = options.Cosmetic with { FloatPrecision = places }
		});

		var result = (await Parser.EvaluateAsync(MarkupText.Plain("rand()"))).ToPlainText();

		await Assert.That(double.TryParse(result, CultureInfo.InvariantCulture, out var value)).IsTrue()
			.Because($"rand() answered {result}");
		await Assert.That(value).IsGreaterThanOrEqualTo(0d);
		await Assert.That(value).IsLessThanOrEqualTo(1d);

		var point = result.IndexOf('.');
		var decimals = point < 0 ? 0 : result.Length - point - 1;
		await Assert.That(decimals).IsLessThanOrEqualTo((int)places)
			.Because($"float_precision is {places}, and rand() answered {result}");
	}

	[Test]
	[Arguments("rand(10)", 0, 9)]
	[Arguments("rand(100)", 0, 99)]
	[Arguments("rand(1)", 0, 0)]
	public async Task Rand_OneArg(string str, int min, int max)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		var value = int.Parse(result.ToPlainText());
		await Assert.That(value).IsGreaterThanOrEqualTo(min);
		await Assert.That(value).IsLessThanOrEqualTo(max);
	}

	[Test]
	[Arguments("rand(5,10)", 5, 10)]
	[Arguments("rand(0,5)", 0, 5)]
	[Arguments("rand(-5,5)", -5, 5)]
	public async Task Rand_TwoArgs(string str, int min, int max)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		var value = int.Parse(result.ToPlainText());
		await Assert.That(value).IsGreaterThanOrEqualTo(min);
		await Assert.That(value).IsLessThanOrEqualTo(max);
	}

	[Test]
	public async Task Die_TwoDice()
	{
		// Every roll only when the third argument asks for it (src/funmisc.c:848-849, :855-862).
		var result = await Parser.EvaluateAsync(MarkupText.Plain("die(2,6,1)"));
		var rolls = result.ToPlainText().Split(' ');
		await Assert.That(rolls.Length).IsEqualTo(2);
		foreach (var roll in rolls)
		{
			var value = int.Parse(roll);
			await Assert.That(value).IsGreaterThanOrEqualTo(1);
			await Assert.That(value).IsLessThanOrEqualTo(6);
		}
	}

	[Test]
	public async Task Die_ShowSum()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("die(5,6,0)"));
		var value = int.Parse(result.ToPlainText());
		await Assert.That(value).IsGreaterThanOrEqualTo(5);
		await Assert.That(value).IsLessThanOrEqualTo(30);
	}

	[Test]
	public async Task R_WithRegister()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("setq(A,test_value_r)[r(A)]"));
		await Assert.That(result.ToPlainText()).IsEqualTo("test_value_r");
	}

	[Test]
	public async Task R_TypeSelectorAndMissing()
	{
		// A missing q-register returns empty — the SECOND argument is a TYPE selector (per `help r`),
		// not a fallback default value.
		var empty = await Parser.EvaluateAsync(MarkupText.Plain("r(NONEXISTENT)"));
		await Assert.That(empty.ToPlainText()).IsEqualTo("");

		// The explicit "qregisters" type reads setq/setr registers, same as the default.
		var explicitQ = await Parser.EvaluateAsync(MarkupText.Plain("setq(A,qval)[r(A,qregisters)]"));
		await Assert.That(explicitQ.ToPlainText()).IsEqualTo("qval");

		// An unrecognized type is an error (it is NOT treated as a default value any more).
		var badType = await Parser.EvaluateAsync(MarkupText.Plain("r(NONEXISTENT,default_value)"));
		await Assert.That(badType.ToPlainText()).StartsWith("#-1");

		// The type accepts unambiguous prefixes: "q" resolves to "qregisters".
		var prefixQ = await Parser.EvaluateAsync(MarkupText.Plain("setq(B,bval)[r(B,q)]"));
		await Assert.That(prefixQ.ToPlainText()).IsEqualTo("bval");
	}

	/// <summary>
	/// <c>registers([&lt;pattern&gt;[, &lt;types&gt;[, &lt;osep&gt;]]])</c> lists the names of set, non-blank
	/// registers — PennMUSH's <c>fun_listq</c> in <c>src/funmisc.c</c>. Expectations were read from a
	/// live PennMUSH (#1095). Iteration context contributes <c>T0</c> and <c>N0</c>, switch context
	/// <c>S0</c>; each prints as <c>0</c> and sorts by its type letter.
	/// </summary>
	[Test]
	[Arguments("[setq(alpha,1,beta,2)][registers(alpha,qregisters)]", "ALPHA")]
	[Arguments("[setq(alpha,1,beta,2)][registers()]", "ALPHA BETA")]
	[Arguments("[setq(alpha,1,beta,2)][registers(,qregisters,|)]", "ALPHA|BETA")]
	[Arguments("[setq(alpha,1,beta,2)][registers(*,qregisters,|)]", "ALPHA|BETA")]
	[Arguments("[setq(alpha,1,beta,2)][registers(,bogus)]", ErrorMessages.Returns.InvalidArgument)]
	[Arguments("[setq(alpha,1,beta,2)][registers(,q)]", ErrorMessages.Returns.InvalidArgument)]
	[Arguments("[setq(alpha,1,beta,2)][registers(,QREGISTERS)]", "ALPHA BETA")]
	[Arguments("[setq(alpha,1,beta,2)][registers(,qregisters args)]", "ALPHA BETA")]
	[Arguments("[setq(alpha,1)][registers(,qregisters,)]x", "ALPHAx")]
	[Arguments("[setq(alpha,1)][registers(,stack)]", "")]
	[Arguments("[setq(0,x)][registers(,qregisters)]", "0")]
	[Arguments("[setq(abc,1)][registers(a?c)]", "ABC")]
	[Arguments("[setq(alpha,,beta,2)][registers(,,|)]", "BETA")]
	[Arguments("[setq(alpha,1)][iter(x y,registers())]", "0 ALPHA 0 0 ALPHA 0")]
	[Arguments("[setq(alpha,1)][iter(x,iter(y,registers(,iter)))]", "0 0")]
	[Arguments("[setq(alpha,1)][switch(foo,f*,registers(,switch))]", "0")]
	[Arguments("[setq(alpha,1)][switch(foo,f*,registers(,qregisters switch))]", "ALPHA 0")]
	[Arguments("[setq(alpha,1)][switch(foo,f*,registers(,iter))]", "")]
	[Arguments("[iter(x,registers(,,|))]", "0|0")]
	[Arguments("[switch(,,registers(,,|))]", "")]
	public async Task RegistersEnumeratesNamesByPatternAndType(string expression, string expected)
	{
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)));
		var result = await parser.EvaluateAsync(MarkupText.Plain(expression));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// The argument stack lists its non-blank positions in byte order, so <c>10</c> sorts before
	/// <c>2</c>: PennMUSH gives <c>0|1|10|11|2|…</c> for <c>u(fn,a,…,l)</c> and <c>0|2</c> for
	/// <c>u(fn,a,,c)</c>.
	/// </summary>
	[Test]
	public async Task RegistersListsNonBlankArgumentsInByteOrder()
	{
		var arguments = new[] { "a", "", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l" }
			.Select((value, index) => (value, index))
			.ToDictionary(x => x.index.ToString(), x => new CallState(x.value));
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)).ForAttributeArguments(ArgumentList.From(arguments)));

		var result = await parser.EvaluateAsync(MarkupText.Plain("[setq(z,1)][registers(,args,|)]|[registers(,stack,|)]"));

		await Assert.That(result.ToPlainText()).IsEqualTo("0|10|11|2|3|4|5|6|7|8|9|0|10|11|2|3|4|5|6|7|8|9");
	}

	/// <summary>
	/// The regexp store lists its non-blank captures, upper-cased, and honours the pattern. PennMUSH
	/// gives <c>0|1|2|FIRST</c> and <c>FIRST</c> for
	/// <c>reswitch(abc,%(?&lt;first&gt;a%)%(b%)c,registers(,regexp,|))</c> and <c>registers(f*,regexp)</c>.
	/// The store is seeded directly because nothing in SharpMUSH fills it yet (#1156).
	/// </summary>
	[Test]
	public async Task RegistersListsNonBlankRegexpCaptures()
	{
		var captures = new Dictionary<string, MString>
		{
			["0"] = MarkupText.Plain("abc"),
			["1"] = MarkupText.Plain("a"),
			["2"] = MarkupText.Plain("b"),
			["first"] = MarkupText.Plain("a"),
			["unmatched"] = MarkupText.Empty
		};
		var parser = Parser.FromState(ParserState.RootFor(new DBRef(1)) with { RegexRegisters = new([captures]) });

		var result = await parser.EvaluateAsync(MarkupText.Plain(
			"[setq(z,1)][registers(,regexp,|)]/[registers(f*,regexp)]/[registers(,qregisters regexp,|)]"));

		await Assert.That(result.ToPlainText()).IsEqualTo("0|1|2|FIRST/FIRST/Z|0|1|2|FIRST");
	}

	[Test]
	public async Task SLev_CheckDepth()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("slev()"));
		var depth = int.Parse(result.ToPlainText());
		await Assert.That(depth).IsGreaterThanOrEqualTo(0);
	}

	/// <summary>
	/// <c>allof(&lt;expr&gt;[, ...], &lt;osep&gt;)</c> - "Evaluates every &lt;expr&gt; argument
	/// (including side-effects) and returns the results of those which are true, in a list
	/// separated by &lt;osep&gt;. The output separator argument is required"
	/// (<c>help ALLOF()</c>). It is NOT a boolean AND, which is what these cases previously
	/// asserted: with the last argument consumed as the separator, <c>allof(1,1,1)</c> is two
	/// true values joined by "1".
	/// </summary>
	[Test]
	[Arguments("allof(1,1,1)", "111")]
	[Arguments("allof(1,0,1)", "1")]
	[Arguments("allof(0,0,0)", "")]
	[Arguments("allof(add(1,1),sub(5,3))", "2")]
	[Arguments("allof(#-1,#101,#2970,,#-3,0,#319,null(x),|)", "#101|#2970|#319")]
	public async Task AllOf_Evaluation(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>itext(&lt;n&gt;)</c> returns the <c>##</c> of the &lt;n&gt;th enclosing
	/// <c>iter()</c>/<c>@dolist</c>, where &lt;n&gt; is a number or "L" (<c>help ITEXT()</c>). It
	/// does not validate a string and return 1/0, which is what these cases previously asserted -
	/// they compared the function's OUTPUT against a boolean.
	/// </summary>
	[Test]
	[Arguments("itext(test_string_ITEXT_case1)", "#-1 ARGUMENT MUST BE INTEGER")]
	[Arguments("itext(abc123)", "#-1 ARGUMENT MUST BE INTEGER")]
	[Arguments("itext(45.67)", "#-1 ARGUMENT MUST BE INTEGER")]
	[Arguments("itext(123)", "#-1 REGISTER OUT OF RANGE")]
	public async Task IText_Validation(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// Nesting semantics, asserted against the worked examples in <c>help ITEXT2</c>: level 0 is the
	/// CURRENT (innermost) iteration, level 1 the one it is nested in, and "L" — equivalently
	/// <c>itext(ilev())</c> — the outermost. <c>%i&lt;n&gt;</c> is documented as an alias for
	/// <c>itext(&lt;n&gt;)</c>, so the two must agree.
	///
	/// <para>They did not. <c>itext()</c>/<c>inum()</c> reverse-indexed a stack that already
	/// enumerates innermost-first, so <c>itext(0)</c> answered the OUTERMOST iteration and
	/// <c>itext(ilev())</c> the innermost — the exact opposite of both the helpfile and
	/// <c>%i&lt;n&gt;</c>, which indexes the same stack directly.</para>
	/// </summary>
	[Test]
	[Arguments("iter(red blue green,iter(fish shoe,%i1:%i0))",
		"red:fish red:shoe blue:fish blue:shoe green:fish green:shoe")]
	[Arguments("iter(red blue green,iter(fish shoe,[itext(1)]:[itext(0)]))",
		"red:fish red:shoe blue:fish blue:shoe green:fish green:shoe")]
	[Arguments("iter(red blue green,iter(fish shoe,inum(0):[itext(0)]))",
		"1:fish 2:shoe 1:fish 2:shoe 1:fish 2:shoe")]
	[Arguments("iter(red blue green,iter(fish shoe,inum(ilev()):[itext(1)]))",
		"1:red 1:red 2:blue 2:blue 3:green 3:green")]
	[Arguments("iter(red blue green,iter(fish shoe,%iL))", "red red blue blue green green")]
	[Arguments("iter(red blue green,iter(fish shoe,[itext(L)]))", "red red blue blue green green")]
	// ## and #@ name the OUTERMOST loop written around them, as PennMUSH's splice does — help ITEXT2's
	// first worked example.
	[Arguments("iter(red blue green,iter(fish shoe,##))", "red red blue blue green green")]
	// help ILEV()'s worked example: #@ is the outermost position too.
	[Arguments("iter(red blue green,iter(fish shoe,#@:##))", "1:red 1:red 2:blue 2:blue 3:green 3:green")]
	[Arguments("iter(a b,ilev())", "0 0")]
	[Arguments("iter(a,iter(b,ilev()))", "1")]
	// r(<n>,iter) reads the same stack and must index it the same way; it counted from the
	// outermost instead, so r(0,iter) answered the outer loop where itext(0) answered the inner.
	[Arguments("iter(red blue green,iter(fish shoe,[r(1,iter)]:[r(0,iter)]))",
		"red:fish red:shoe blue:fish blue:shoe green:fish green:shoe")]
	[Arguments("iter(red blue green,iter(fish shoe,strcat(r(0,iter),/,itext(0))))",
		"fish/fish shoe/shoe fish/fish shoe/shoe fish/fish shoe/shoe")]
	[Arguments("iter(red blue green,iter(fish shoe,strcat(r(1,iter),/,itext(1))))",
		"red/red red/red blue/blue blue/blue green/green green/green")]
	[Arguments("iter(red blue green,iter(fish shoe,[r(L,iter)]))", "red red blue blue green green")]
	// Two levels cannot tell "innermost-first" from "the reverse of outermost-first" in the middle of
	// the stack — at depth two both readings put the same item at index 1. Three can, and all three
	// spellings of the same stack have to agree at every level of it.
	[Arguments("iter(a,iter(b,iter(c,%i0%i1%i2)))", "cba")]
	[Arguments("iter(a,iter(b,iter(c,[itext(0)][itext(1)][itext(2)])))", "cba")]
	[Arguments("iter(a,iter(b,iter(c,[r(0,iter)][r(1,iter)][r(2,iter)])))", "cba")]
	[Arguments("iter(a,iter(b,iter(c,[itext(L)]-[r(L,iter)]-%iL)))", "a-a-a")]
	public async Task ITextAndINum_CountFromTheInnermostIteration(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>r(&lt;n&gt;,iter)</c> reads the iteration stack, so a level the stack does not have is
	/// <c>#-1 REGISTER OUT OF RANGE</c> (<c>RegisterFunctions.cs:181,185</c>) — including level 0
	/// outside any <c>iter()</c> at all, where the stack is empty and there is no level 0 to read.
	/// </summary>
	[Test]
	[Arguments("iter(a,r(1,iter))")]
	[Arguments("iter(a,iter(b,r(2,iter)))")]
	[Arguments("r(0,iter)")]
	[Arguments("r(L,iter)")]
	public async Task RIterOutsideTheIterationStackIsOutOfRange(string str)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(ErrorMessages.Returns.RegisterRange);
	}

	/// <summary>
	/// <c>%iL</c> hands back the register itself, colour and all. It used to interpolate the register
	/// into a string, which flattens an <c>MString</c> to its plain text, so <c>iter(ansi(...),%iL)</c>
	/// lost the colour that <c>%i0</c> — the same register, read the other way — kept.
	/// </summary>
	[Test]
	[Arguments("%iL")]
	[Arguments("%i0")]
	[Arguments("[itext(L)]")]
	public async Task TheOutermostIterationRegister_KeepsItsMarkup(string substitution)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"iter([ansi(+red,coloured)],{substitution})"));

		await Assert.That(result.ToPlainText()).IsEqualTo("coloured");
		await Assert.That(result.Render(MarkupFormat.Ansi)).Contains("\u001b[")
			.Because("the register carries the colour, and reading it must not flatten it to plain text");
	}

	[Test]
	public async Task Dig_CreateRoom()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("dig(test_room_DIG_case1)"));
		var resultStr = result.ToPlainText();

		await Assert.That(resultStr).StartsWith("#");

		var dbRef = HelperFunctions.ParseDbRef(resultStr).Expect<DBRef>();
		var room = (await Mediator.Send(new GetObjectNodeQuery(dbRef))).Expect<SharpRoom>();
		await Assert.That(room.Object.Name).IsEqualTo("test_room_DIG_case1");
	}

	[Test]
	public async Task Open_CreateExit()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("open(test_exit_OPEN_case1;te1)"));
		var resultStr = result.ToPlainText();

		await Assert.That(resultStr).StartsWith("#");

		var dbRef = HelperFunctions.ParseDbRef(resultStr).Expect<DBRef>();
		var exit = (await Mediator.Send(new GetObjectNodeQuery(dbRef))).Expect<SharpExit>();
		await Assert.That(exit.Object.Name).IsEqualTo("test_exit_OPEN_case1");
	}

	[Test]
	public async Task Clone_CopyObject()
	{
		var createResult = await Parser.EvaluateAsync(MarkupText.Plain("create(test_thing_CLONE_original)"));
		var originalDbRef = HelperFunctions.ParseDbRef(createResult.ToPlainText()).Expect<DBRef>();

		// attrib_set(<object>/<attrib>, <value>) - see Wipe_ClearAttributes. In the old form this
		// line set nothing at all, so the attribute it was meant to give the clone never existed.
		await Parser.FunctionParse(MarkupText.Plain($"attrib_set({createResult}/TEST_ATTR,test_value_CLONE)"));

		var cloneResult = await Parser.EvaluateAsync(MarkupText.Plain($"clone({createResult},test_thing_CLONE_copy)"));
		var cloneDbRef = HelperFunctions.ParseDbRef(cloneResult.ToPlainText()).Expect<DBRef>();

		await Assert.That(cloneDbRef.Number).IsNotEqualTo(originalDbRef.Number);

		var clone = (await Mediator.Send(new GetObjectNodeQuery(cloneDbRef))).Expect<SharpThing>();
		await Assert.That(clone.Object.Name).IsEqualTo("test_thing_CLONE_copy");

		var clonedAttr = await Parser.EvaluateAsync(MarkupText.Plain($"get({cloneResult}/TEST_ATTR)"));
		await Assert.That(clonedAttr.ToPlainText()).IsEqualTo("test_value_CLONE")
			.Because("clone() copies the original's attributes - otherwise setting one here proves nothing");
	}

	/// <summary>
	/// <c>testlock(&lt;key&gt;, &lt;victim&gt;)</c> - the LOCK comes first (<c>help TESTLOCK()</c>).
	/// This previously passed the object as the key and <c>%#/%#</c> as the victim, which is not a
	/// victim at all; <c>#-1 NO MATCH</c> was the correct answer to the question it actually asked.
	/// </summary>
	[Test]
	public async Task TestLock_EvaluateLock()
	{
		var createResult = await Parser.EvaluateAsync(MarkupText.Plain("create(test_obj_TESTLOCK)"));
		var dbref = createResult.ToPlainText();

		var passes = await Parser.EvaluateAsync(MarkupText.Plain("testlock(FLAG^WIZARD,#1)"));
		await Assert.That(passes.ToPlainText()).IsEqualTo("1")
			.Because("#1 is a wizard, so it passes FLAG^WIZARD");

		var fails = await Parser.EvaluateAsync(MarkupText.Plain($"testlock(FLAG^WIZARD,{dbref})"));
		await Assert.That(fails.ToPlainText()).IsEqualTo("0")
			.Because("a freshly created thing is not a wizard - without this the assertion above proves nothing");
	}

	/// <summary>A bare dbref is an object lock: only that object passes it.</summary>
	[Test]
	public async Task TestLock_BareDbrefKey_OnlyThatObjectPasses()
	{
		var subject = (await Parser.FunctionParse(MarkupText.Plain("create(test_obj_TESTLOCK_subject)")))?.Message.ToPlainText()!;
		var other = (await Parser.FunctionParse(MarkupText.Plain("create(test_obj_TESTLOCK_other)")))?.Message.ToPlainText()!;

		var passes = await Parser.EvaluateAsync(MarkupText.Plain($"testlock({subject},{subject})"));
		await Assert.That(passes.ToPlainText()).IsEqualTo("1");

		var fails = await Parser.EvaluateAsync(MarkupText.Plain($"testlock({subject},{other})"));
		await Assert.That(fails.ToPlainText()).IsEqualTo("0")
			.Because("an object lock names exactly one object");
	}

	[Test]
	public async Task Wipe_ClearAttributes()
	{
		var createResult = (await Parser.FunctionParse(MarkupText.Plain("create(test_obj_WIPE)")))?.Message;

		// attrib_set(<object>/<attrib>[, <value>]) - the object and attribute are ONE argument
		// (help ATTRIB_SET()). The previous form, attrib_set(<obj>,ATTR1,value1), returned
		// "#-1 BAD ARGUMENT FORMAT TO ATTRIB_SET" and set nothing, which is why the original
		// assertion saw a wipe count of zero: there was never anything on the object to wipe.
		await Parser.FunctionParse(MarkupText.Plain($"attrib_set({createResult}/ATTR1,value1)"));
		await Parser.FunctionParse(MarkupText.Plain($"attrib_set({createResult}/ATTR2,value2)"));

		// Control: the attributes are readable before the wipe, so a passing assertion below
		// cannot be the attrib_set calls having silently done nothing.
		var before = await Parser.EvaluateAsync(MarkupText.Plain($"get({createResult}/ATTR1)"));
		await Assert.That(before.ToPlainText()).IsEqualTo("value1");

		var wipeResult = await Parser.EvaluateAsync(MarkupText.Plain($"wipe({createResult})"));
		await Assert.That(wipeResult.ToPlainText()).IsEqualTo(string.Empty)
			.Because("PennMUSH's wipe() returns nothing at all");

		var after1 = await Parser.EvaluateAsync(MarkupText.Plain($"get({createResult}/ATTR1)"));
		var after2 = await Parser.EvaluateAsync(MarkupText.Plain($"get({createResult}/ATTR2)"));
		await Assert.That(after1.ToPlainText()).IsEmpty();
		await Assert.That(after2.ToPlainText()).IsEmpty();
	}

	/// <summary>
	/// <c>wipe()</c> is PennMUSH's <c>@wipe</c> exposed as a function - <c>fun_wipe</c> hands its
	/// argument straight to <c>do_wipe</c> (<c>src/set.c</c>) - so the object <c>SAFE</c> flag that
	/// stops the command has to stop the function too. <c>wipe()</c> used to enumerate the object's
	/// attributes itself and fire a raw <c>ClearAttributeCommand</c> per name, which never consulted
	/// a flag at all.
	/// </summary>
	[Test]
	public async Task Wipe_WildcardLeavesInternalAttributesAlone()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("WipeInternal");
		var createResult = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@create {name}"));
		var dbref = createResult.Message.ToPlainText()!.Trim();

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&NORMAL {dbref}=keepme"));
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&_LINKTYPE {dbref}=HOME"));

		await Parser.FunctionParse(MarkupText.Plain($"wipe({dbref})"));

		var normal = await Parser.EvaluateAsync(MarkupText.Plain($"get({dbref}/NORMAL)"));
		var internalAttr = await Parser.EvaluateAsync(MarkupText.Plain($"get({dbref}/_LINKTYPE)"));

		await Assert.That(normal.ToPlainText()).IsEmpty()
			.Because("a wildcard wipe clears ordinary attributes, so the wipe really ran");
		await Assert.That(internalAttr.ToPlainText()).IsEqualTo("HOME")
			.Because("_LINKTYPE is engine state that @link writes and loc() reads - a mass wipe must not unlink the exit");
	}

	[Test]
	public async Task Wipe_NamedInternalAttribute_IsStillCleared()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("WipeNamedInternal");
		var createResult = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@create {name}"));
		var dbref = createResult.Message.ToPlainText()!.Trim();

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&_LINKTYPE {dbref}=HOME"));
		await Parser.FunctionParse(MarkupText.Plain($"wipe({dbref}/_LINKTYPE)"));

		var internalAttr = await Parser.EvaluateAsync(MarkupText.Plain($"get({dbref}/_LINKTYPE)"));

		await Assert.That(internalAttr.ToPlainText()).IsEmpty()
			.Because("the guard protects against mass wipes, not against naming the attribute deliberately");
	}

	[Test]
	public async Task Wipe_SafeObject_IsNotWiped()
	{
		var uid = Guid.NewGuid().ToString("N")[..8].ToUpper();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "WipeFnSafe");

		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WFS{uid} {thing}=keepme"));

		// Control: the attribute is there and readable before the wipe, so a surviving value below
		// cannot be an attribute that was never set in the first place.
		var before = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFS{uid})"));
		await Assert.That(before.ToPlainText()).IsEqualTo("keepme");

		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {thing}=SAFE"));

		var wipeResult = await Parser.EvaluateAsync(MarkupText.Plain($"wipe({thing})"));
		await Assert.That(wipeResult.ToPlainText()).IsEqualTo(ErrorMessages.Returns.Safe)
			.Because("@wipe refuses a SAFE object, and wipe() is the same operation");

		var after = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFS{uid})"));
		await Assert.That(after.ToPlainText()).IsEqualTo("keepme")
			.Because("a SAFE object's attributes must survive wipe()");
	}

	/// <summary>
	/// PennMUSH's <c>do_wipe</c> protects a SAFE object from every wipe but an exact attribute name
	/// (<c>src/set.c</c>: <c>Safe(thing) &amp;&amp; !(pattern &amp;&amp; *pattern &amp;&amp; !wildcard(pattern))</c>).
	/// </summary>
	[Test]
	public async Task Wipe_SafeObject_TakesAnExactName()
	{
		var uid = Guid.NewGuid().ToString("N")[..8].ToUpper();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "WipeExactSafe");
		foreach (var attribute in new[] { $"FN{uid}", $"CMD{uid}", $"KEEP{uid}" })
		{
			await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&{attribute} {thing}=x"));
		}

		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {thing}=SAFE"));

		await Parser.EvaluateAsync(MarkupText.Plain($"wipe({thing}/FN{uid})"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@wipe {thing}/CMD{uid}"));
		var wildcard = await Parser.EvaluateAsync(MarkupText.Plain($"wipe({thing}/KEEP*)"));

		await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain($"hasattr({thing},FN{uid})"))).ToPlainText()).IsEqualTo("0");
		await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain($"hasattr({thing},CMD{uid})"))).ToPlainText()).IsEqualTo("0");
		await Assert.That(wildcard.ToPlainText()).IsEqualTo(ErrorMessages.Returns.Safe);
		await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/KEEP{uid})"))).ToPlainText()).IsEqualTo("x")
			.Because("a wildcard wipe of a SAFE object is still refused");
	}

	/// <summary>
	/// <c>wipe(&lt;object&gt;[/&lt;attribute pattern&gt;])</c> - the pattern is half the documented
	/// argument (<c>help WIPE()</c>). <c>wipe()</c> used to parse no pattern at all: every call
	/// wiped every attribute whose name did not start with <c>_</c>, so a targeted
	/// <c>wipe(obj/ONE)</c> silently destroyed the rest of the object as well.
	/// </summary>
	[Test]
	public async Task Wipe_HonoursAttributePattern()
	{
		var uid = Guid.NewGuid().ToString("N")[..8].ToUpper();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "WipeFnPattern");

		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WFPHIT{uid} {thing}=gone"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WFPKEEP{uid} {thing}=keepme"));

		// Control: both attributes exist before the wipe.
		var beforeKeep = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFPKEEP{uid})"));
		await Assert.That(beforeKeep.ToPlainText()).IsEqualTo("keepme");

		await Parser.FunctionParse(MarkupText.Plain($"wipe({thing}/WFPHIT{uid})"));

		var hit = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFPHIT{uid})"));
		await Assert.That(hit.ToPlainText()).IsEmpty()
			.Because("the named attribute is the one the pattern matched");

		var keep = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFPKEEP{uid})"));
		await Assert.That(keep.ToPlainText()).IsEqualTo("keepme")
			.Because("wipe() must clear only what its attribute pattern matched");
	}

	/// <summary>
	/// PennMUSH's <c>wipe_helper</c> (<c>src/set.c:1503-1504</c>) refuses to touch a wizard-flagged
	/// attribute through a wildcarded wipe unless the player is God, even when that player owns and
	/// controls the object. <c>wipe()</c> never consulted an attribute flag, so an object's own
	/// mortal owner could destroy every wizard-protected attribute on it.
	/// </summary>
	[Test]
	public async Task Wipe_WizardAttribute_SurvivesMortalWildcardWipe()
	{
		var uid = Guid.NewGuid().ToString("N")[..8].ToUpper();
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, "WipeFnWizAttr");
		var ownerDbRef = owner.DbRef.ToString();

		await CommandParser.CommandParse(owner.Handle, ConnectionService, MarkupText.Plain($"&WFW{uid}PROT me=keepme"));
		await CommandParser.CommandParse(owner.Handle, ConnectionService, MarkupText.Plain($"&WFW{uid}OPEN me=gone"));
		// Applied by God: the point under test is what a wildcarded wipe does to a wizard-flagged
		// attribute, not who is allowed to raise the flag.
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {ownerDbRef}/WFW{uid}PROT=wizard"));

		// Control: both attributes are set and readable (as God) before the wipe.
		var beforeProt = await Parser.EvaluateAsync(MarkupText.Plain($"get({ownerDbRef}/WFW{uid}PROT)"));
		await Assert.That(beforeProt.ToPlainText()).IsEqualTo("keepme");

		var mortalParser = WebAppFactoryArg.FunctionParserFor(owner.DbRef);
		await mortalParser.FunctionParse(MarkupText.Plain($"wipe({ownerDbRef}/WFW{uid}*)"));

		var open = await Parser.EvaluateAsync(MarkupText.Plain($"get({ownerDbRef}/WFW{uid}OPEN)"));
		await Assert.That(open.ToPlainText()).IsEmpty()
			.Because("the unprotected attribute is wiped, so the wipe really ran");

		var prot = await Parser.EvaluateAsync(MarkupText.Plain($"get({ownerDbRef}/WFW{uid}PROT)"));
		await Assert.That(prot.ToPlainText()).IsEqualTo("keepme")
			.Because("a wildcarded wipe() steps over a wizard-flagged attribute for anyone but God");
	}

	/// <summary>
	/// Regression guard on the control check: an executor who does not control the target wipes
	/// nothing and gets <c>#-1 PERMISSION DENIED</c>.
	/// </summary>
	[Test]
	public async Task Wipe_NonControllingExecutor_IsDenied()
	{
		var uid = Guid.NewGuid().ToString("N")[..8].ToUpper();
		var thing = await TestIsolationHelpers.CreateTestThingAsync(CommandParser, ConnectionService, "WipeFnPerm");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WFN{uid} {thing}=keepme"));

		var stranger = await TestIsolationHelpers.CreateTestPlayerAsync(
			WebAppFactoryArg.Services, Mediator, "WipeFnStranger");
		var strangerParser = WebAppFactoryArg.FunctionParserFor(stranger);

		var wipeResult = await strangerParser.EvaluateAsync(MarkupText.Plain($"wipe({thing})"));
		await Assert.That(wipeResult.ToPlainText()).IsEqualTo($"{ErrorMessages.Returns.PermissionDenied}: NOT CONTROLLED");

		var after = await Parser.EvaluateAsync(MarkupText.Plain($"get({thing}/WFN{uid})"));
		await Assert.That(after.ToPlainText()).IsEqualTo("keepme")
			.Because("a non-controlling executor wipes nothing");
	}

	[Test]
	public async Task ANSI_NamedColor()
	{
		// named color from colors.json
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(+red,test)"));
		var plainText = result.ToPlainText();

		await Assert.That(plainText).IsEqualTo("test");

		var fullText = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullText).Contains("test");
		await Assert.That(fullText).Contains("\u001b[");
	}

	[Test]
	public async Task ANSI_NamedBackgroundColor()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(/+blue,test)"));
		var plainText = result.ToPlainText();

		await Assert.That(plainText).IsEqualTo("test");

		var fullText = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullText).Contains("test");
		await Assert.That(fullText).Contains("\u001b[");
	}

	[Test]
	public async Task ANSI_XtermColor()
	{
		// xterm color (0-255)
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(196,test)"));
		var plainText = result.ToPlainText();

		await Assert.That(plainText).IsEqualTo("test");

		var fullText = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullText).Contains("test");
		await Assert.That(fullText).Contains("\u001b[");
	}

	[Test]
	public async Task ANSI_XtermWithPrefix()
	{
		// +xterm prefix format
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(+xterm196,test)"));
		var plainText = result.ToPlainText();

		await Assert.That(plainText).IsEqualTo("test");

		var fullText = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullText).Contains("test");
		await Assert.That(fullText).Contains("\u001b[");
	}

	[Test]
	public async Task ANSI_RGBFormat()
	{
		// RGB format <r g b>
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(<255 0 0>,test)"));
		var plainText = result.ToPlainText();

		await Assert.That(plainText).IsEqualTo("test");

		var fullText = result.Render(MarkupFormat.Ansi);
		await Assert.That(fullText).Contains("test");
		await Assert.That(fullText).Contains("\u001b[");
		await Assert.That(fullText).Contains("38;2;255;0;0"); // RGB red color
	}


}
