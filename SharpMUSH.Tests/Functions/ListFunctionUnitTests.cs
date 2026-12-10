using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

public class ListFunctionUnitTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.FunctionParser;
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	/// <summary>
	/// Creates a unique test object with a single attribute set on it.
	/// Each test creates its own object to avoid cross-contamination when running in parallel.
	/// </summary>
	private async Task<int> CreateObjectWithAttribute(string objectName, string attrName, string attrValue)
	{
		var createResult = await TestIsolationHelpers.CreateObjectCommandAsync(CommandParser, ConnectionService, objectName);
		var dbRef = DBRef.Parse(createResult.Message.ToPlainText()!);
		await CommandParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&{attrName} #{dbRef.Number}={attrValue}"));
		return dbRef.Number;
	}

	[Test]
	[Arguments("iter(1 2 3,%i0)", "1 2 3")]
	[Arguments("iter(1,%i1)", "#-1 REGISTER OUT OF RANGE")]
	[Arguments("iter(1 2 3,add(%i0,1))", "2 3 4")]
	// Without an output separator the results are separated by a space, as PennMUSH, TinyMUX and
	// RhostMUSH all do, whatever the delimiter.
	[Arguments("iter(1|2|3,%i0,|)", "1 2 3")]
	[Arguments("parse(1|2|3,%i0,|)", "1 2 3")]
	[Arguments("inf(1|2|3,%i0,|)", "1 2 3")]
	[Arguments("iter(1|2|3,%i0,|,-)", "1-2-3")]
	[Arguments("iter(1|2|3,add(%i0,1),|,-)", "2-3-4")]
	[Arguments("iter(1|2|3,iter(1 2 3,add(%i0,%i1)),|,-)", "2 3 4-3 4 5-4 5 6")]
	[Arguments("iter(1 2 3,##)", "1 2 3")]
	[Arguments("iter(1 2 3,add(##,1))", "2 3 4")]
	[Arguments("iter(1|2|3,##,|,-)", "1-2-3")]
	public async Task IterationValue(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// An output separator given empty joins the results with nothing, as PennMUSH reads it; only a
	// separator left out falls back to the delimiter.
	[Test]
	[Arguments("iter(a|b|c,%i0,|,)", "abc")]
	[Arguments("iter(a b c,%i0,,)", "abc")]
	[Arguments("iter(a|b|c,%i0,|,[null()])", "abc")]
	[Arguments(@"map(#lambda/\%0,a|b|c,|,)", "abc")]
	[Arguments(@"map(#lambda/\%0,a|b|c,|)", "a|b|c")]
	[Arguments(@"filter(#lambda/1,a|b|c,|,)", "abc")]
	[Arguments(@"filterbool(#lambda/1,a|b|c,|,)", "abc")]
	[Arguments(@"filterq(fq,#lambda/1,a|b|c,|,)", "abc")]
	[Arguments(@"munge(#lambda/\%0,a|b,1|2,|,)", "12")]
	[Arguments("revwords(a|b|c,|,)", "cba")]
	[Arguments("revwords(a|b|c,|)", "c|b|a")]
	[Arguments(@"sortby(#lambda/comp\(\%0\,\%1\),c|a|b,|,)", "abc")]
	[Arguments(@"sortkey(#lambda/\%0,c|a|b,,|,)", "abc")]
	[Arguments(@"step(#lambda/\%0\%1,a|b|c|d,2,|,)", "abcd")]
	[Arguments(@"stepargs(#lambda/\%0,a|b,x,|,)", "ab")]
	[Arguments(@"json_map(#lambda/\%1,json(array,1,2),)", "12")]
	// Arguments after the separator are RhostMUSH's form, which reads an empty one as map()'s space
	// and filter()'s delimiter.
	[Arguments(@"map(#lambda/\%0\%1,a|b,|,,x)", "ax bx")]
	[Arguments(@"filter(#lambda/1,a|b,|,,x)", "a|b")]
	public async Task EmptyOutputSeparator(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// inum(0) is the CURRENT iteration — the innermost one — so in the nested case it counts the
	// inner list 1..3 while %i1 holds the outer element. The old expectation ("2 2 2-4 4 4-6 6 6")
	// was inum(0) returning the OUTERMOST iteration, which is what itext()/inum() did before they
	// were corrected to index the register stack the same way %i<n> does.
	[Test]
	[Arguments("iter(5 6 7,inum(0))", "1 2 3")]
	[Arguments("iter(1|2|3,iter(1 2 3,add(inum(0),%i1)),|,-)", "2 3 4-3 4 5-4 5 6")]
	// #@ is the position, like inum(L) (#1825): bare, inside a function argument, after text, and
	// next to ##. ###@ is ## then #@, the way PennMUSH scans it.
	[Arguments("iter(a b,#@)", "1 2")]
	[Arguments("iter(a b,add(#@,0))", "1 2")]
	[Arguments("iter(a b,rjust(#@,3))", "  1   2")]
	[Arguments("iter(a b,switch(#@,>1,x))", " x")]
	[Arguments("iter(a b,pos#@)", "pos1 pos2")]
	[Arguments("iter(a b,###@)", "a1 b2")]
	[Arguments("iter(a|b,#@:##,|,-)", "1:a-2:b")]
	[Arguments("iter(5 6 7,mul(add(%i0,#@),2))", "12 16 20")]
	public async Task IterationNumber(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// ## and #@ are text where no loop reads them: outside any loop, unevaluated, escaped, and a '#' that
	/// starts neither (a dbref, a '#' at the end).
	/// </summary>
	[Test]
	[Arguments("##:#@", "##:#@")]
	[Arguments("iter(a b,lit(##:#@))", "##:#@ ##:#@")]
	[Arguments("iter(a b,\\##)", "## ##")]
	[Arguments("iter(a b,#1 #-1 x#)", "#1 #-1 x# #1 #-1 x#")]
	[Arguments("iter(a b,strlen(#))", "1 1")]
	// The element's text is inserted, never evaluated again: PennMUSH splices it into the pattern first.
	[Arguments("iter(lit([add(1,1)]),##:#@)", "[add(1,1)]:1")]
	[Arguments("iter(lit(%#),##)", "%#")]
	public async Task IterationTokensAsText(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// ## and #@ belong to the loop they are written in: an attribute the pattern calls keeps them as text,
	/// unless it runs a loop of its own, as PennMUSH splices only the pattern's own text.
	/// </summary>
	[Test]
	public async Task IterationTokensStayInTheirOwnAttribute()
	{
		var objNum = await CreateObjectWithAttribute("iteration_tokens_obj", "SHOW", "##:#@");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&LOOP #{objNum}=iter(x y,#@:##)"));

		async Task Check(string fn, string exp) =>
			await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain(fn))).ToString()).IsEqualTo(exp);

		await Check($"iter(a b,u(#{objNum}/SHOW))", "##:#@ ##:#@");
		await Check($"iter(a b,u(#{objNum}/LOOP))", "1:x 2:y 1:x 2:y");
		await Check($"iter(a b,##[u(#{objNum}/SHOW)])", "a##:#@ b##:#@");
		await Check("iter(a b,ulambda(lit(#lambda/##)))", "a b");
	}

	/// <summary>
	/// With <c>innermost_tokens</c> on, ##, #@ and #$ read the innermost loop or switch that is running, wherever
	/// they are written, as TinyMUX does; their value is still inserted as text. Off, the same code reads the
	/// outermost one, as PennMUSH does.
	/// </summary>
	[Test]
	[Arguments("iter(a b,iter(x y,#@:##))", "1:a 1:a 2:b 2:b", "1:x 2:y 1:x 2:y")]
	[Arguments("iter(a b,##[iter(x,##)])", "aa bb", "ax bx")]
	[Arguments("iter(a b,iter(##,##))", "a b", "a b")]
	[Arguments("iter(lit([add(1,1)]),iter(lit(%#),##))", "[add(1,1)]", "%#")]
	[Arguments("iter(a b,lit(##))", "## ##", "## ##")]
	[Arguments("##:#@ #$", "##:#@ #$", "##:#@ #$")]
	[Arguments("switch(a,*,switch(b,*,#$))", "a", "b")]
	[Arguments("switch(b,*,switch(b,#$,x,y))", "x", "x")]
	[Arguments("switch(a,*,case(b,b,#$))", "a", "b")]
	[Arguments("switch(a,*,if(1,#$))", "a", "1")]
	[Arguments("if(abc,case(d,d,#$))", "abc", "d")]
	[Arguments("iter(x y,switch(##,*,#$))", "x y", "x y")]
	[Arguments("switch(a,*,iter(x y,#$##))", "ax ay", "ax ay")]
	public async Task IterationTokensInnermost(string function, string outermost, string innermost)
	{
		await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain(function))).ToString()).IsEqualTo(outermost);

		using var configuration = TestOptionsOverride.Scope(options => options with
		{
			Compatibility = options.Compatibility with { InnermostTokens = true }
		});
		await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain(function))).ToString()).IsEqualTo(innermost);
	}

	/// <summary>
	/// With <c>innermost_tokens</c> on, the tokens reach into the code of an attribute the loop or switch calls,
	/// as TinyMUX looks them up when they are evaluated.
	/// </summary>
	[Test]
	public async Task IterationTokensInnermostReachCalledAttributes()
	{
		var objNum = await CreateObjectWithAttribute("innermost_tokens_obj", "SHOW", "##:#@");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&SUBJECT #{objNum}=#$"));

		using var configuration = TestOptionsOverride.Scope(options => options with
		{
			Compatibility = options.Compatibility with { InnermostTokens = true }
		});

		async Task Check(string fn, string exp) =>
			await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain(fn))).ToString()).IsEqualTo(exp);

		await Check($"iter(a b,u(#{objNum}/SHOW))", "a:1 b:2");
		await Check($"switch(a,*,u(#{objNum}/SUBJECT))", "a");
		await Check($"u(#{objNum}/SHOW)", "##:#@");
	}

	[Test]
	[Arguments("iter(1|2|3,add(%i0,1)[ibreak()],|,-)", "2")]
	[Arguments("iter(1|2|3,add(%i0,1)[ibreak(0)],|,-)", "2-3-4")]
	[Arguments("iter(1|2|3,iter(1 2 3,[add(%i0,%i1)][ibreak()]),|,-)", "2-3-4")]
	[Arguments("iter(1|2|3,iter(1 2 3,[add(%i0,%i1)][ibreak(0)]),|,-)", "2 3 4-3 4 5-4 5 6")]
	[Arguments("iter(1|2|3,iter(1 2 3,[add(%i0,%i1)][ibreak(1)]),|,-)", "2-3-4")]
	[Arguments("iter(1|2|3,iter(1 2 3,[add(1,1)][add(%i0,%i1)][ibreak(1)]),|,-)", "22-23-24")]
	[Arguments("iter(1|2|3,iter(1 2 3,[ibreak(1)][add(%i0,%i1)]),|,-)", "2-3-4")]
	// TODO: Why does putting [ibreak()] at the start of the contents cause a different evaluation?
	public async Task IterationBreak(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	public async Task SimpleAnsiTest()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("ansi(hr,test)"));

		await Assert.That(result.Render(MarkupFormat.Ansi)).Contains("\u001b[");
	}

	[Test]
	public async Task IterationWithAnsiMarkup()
	{
		var expected = await Parser.EvaluateAsync(
			MarkupText.Plain("1 --> [ansi(hr,1)]%r2 --> [ansi(hr,2)]%r3 --> [ansi(hr,3)]%r4 --> [ansi(hr,4)]%r5 --> [ansi(hr,5)]"));

		var actual = await Parser.EvaluateAsync(
			MarkupText.Plain("iter(lnum(1,5),%i0 --> [ansi(hr,%i0)],,%r)"));

		var resultBytes = System.Text.Encoding.Unicode.GetBytes(actual.ToString());
		var expectedBytes = System.Text.Encoding.Unicode.GetBytes(expected.ToString());

		foreach (var (first, second) in resultBytes.Zip(expectedBytes))
		{
			await Assert.That(first).IsEqualTo(second);
		}
	}

	[Test]
	[Arguments("rest(1|2|3)", "")]
	[Arguments("rest(%b)", "")]
	[Arguments("rest(null())", "")]
	[Arguments("rest(1|2|3 5 6)", "5 6")]
	[Arguments("rest(1 2 3)", "2 3")]
	[Arguments("rest(1|2|3,|)", "2|3")]
	public async Task Rest(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("last(1|2|3)", "1|2|3")]
	[Arguments("last(null())", "")]
	[Arguments("last(%b)", "")]
	[Arguments("last(1|2|3 5 6)", "6")]
	[Arguments("last(1 2 3)", "3")]
	[Arguments("last(1|2|3,|)", "3")]
	public async Task Last(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("first(1 2 3)", "1")]
	[Arguments("first(a|b|c,|)", "a")]
	public async Task First(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("words(1 2 3)", "3")]
	[Arguments("words(single)", "1")]
	// The delimiter is the second argument, index 1: words() has only two.
	[Arguments("words(a|b|c,|)", "3")]
	[Arguments("words(a|b|c)", "1")]
	public async Task Words(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("extract(a b c,2)", "b")]
	[Arguments("extract(a b c,1,2)", "a b")]
	[Arguments("extract(a|b|c,2,3,|)", "b|c")]
	[Arguments("extract(a b c d e,2,-2)", "b c d")]
	[Arguments("extract(a b c d e,-2,2)", "d e")]
	[Arguments("extract(a b c d e,-2,-1)", "d e")]
	[Arguments("extract(a b c d e,2,0)", "")]
	public async Task Extract(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("grab(This is a test,tes*)", "test")]
	[Arguments("grab(a|b|c|d,c,|)", "c")]
	public async Task Grab(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("graball(This is a test of a test,test)", "test test")]
	[Arguments("graball(This|is|testing|a|test,tes*,|)", "testing|test")]
	public async Task Graball(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("sort(3 1 2)", "1 2 3")]
	[Arguments("sort(foo bar baz)", "bar baz foo")]
	// Penn sort.2: float sort with explicit 'f' type
	[Arguments("sort(0.0 0 0.3 *foo*,f)", "0.0 0 *foo* 0.3")]
	[Arguments("sort(3 1 foo 2 bar,f)", "foo bar 1 2 3")]
	[Arguments("sort(z a 0 -1 3,f)", "-1 z a 0 3")]
	// Sorting by location compares each object's loc(); the key used to be an unawaited task, so any
	// two distinct keys threw and the sort returned nothing.
	[Arguments("sort(#2 #0,loc)", "#0 #2")]
	// namei sorts dbrefs by name, ignoring case: God, Master Room, Room Zero.
	[Arguments("sort(#0 #2 #1,namei)", "#1 #2 #0")]
	[Arguments("sort(#0 #2 #1,-namei)", "#0 #2 #1")]
	// Dbref sort compares numbers, not text, and reads an objid as its dbref.
	[Arguments("sort(#105 #1000 #99,d)", "#99 #105 #1000")]
	[Arguments("sort(#105:1 #1000:2 #99:3 foo,d)", "foo #99:3 #105:1 #1000:2")]
	[Arguments("setdiff(#105 #1000 #99 #7,#7,%b,d)", "#99 #105 #1000")]
	[Arguments("setdiff(#105:1 #99,#105,%b,d)", "#99")]
	[Arguments("setunion(#105 #7,#105:1,%b,d)", "#7 #105")]
	[Arguments("setinter(#105:1 #7,#105,%b,d)", "#105:1")]
	[Arguments("setunion(apple pear,APPLE,%b,d)", "apple pear")]
	// keep: first-seen order, an object's dbref and objid are one item, alone or before /<attribute>.
	[Arguments("setunion(c a b a,b d a,%b,keep)", "c a b d")]
	[Arguments("setunion(#105:1/B #105:1/A,#105/C #105/a #7/A,%b,keep)", "#105:1/B #105:1/A #105/C #7/A")]
	[Arguments("setunion(#105 #7,#105:1 #9,%b,keep)", "#105 #7 #9")]
	[Arguments("setunion(,#5/X #5/X,%b,keep)", "#5/X")]
	[Arguments("setdiff(#105/B #9/A #105/C,#105:1/b,%b,keep)", "#9/A #105/C")]
	[Arguments("setinter(z #105:1/X y,y #105/x,%b,keep)", "#105:1/X y")]
	[Arguments("setunion(c a b,b d,%b,-keep)", "d b a c")]
	[Arguments("sort(c a b a,keep)", "c a b a")]
	[Arguments("sort(c a b a,-keep)", "a b a c")]
	[Arguments("sortkey(#lambda/strlen\\(%0\\),ccc a bb,keep)", "ccc a bb")]
	[Arguments("sortkey(#lambda/strlen\\(%0\\),ccc a bb,-keep)", "bb a ccc")]
	[Arguments("unique(c a #5/X b a #5:1/x,keep)", "c a #5/X b")]
	[Arguments("unique(c a b a,-keep)", "b a c")]
	// Penn sort.3/sort.4 — ANSI-aware sort. SharpMUSH preserves ANSI through sort
	// (superior behavior), so sorted output retains formatting. PennMUSH strips it.
	// Comparison is correct in both — only output representation differs.
	public async Task Sort(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// <c>attr:</c> and <c>attri:</c> sort dbrefs by an attribute's value (<c>gen_db_attr</c>, <c>src/sort.c</c>):
	/// case-sensitive and not, a minus reversing it, the type name in any case, ties by dbref and anything that
	/// is not an object last. The expected orders are PennMUSH 1.8.8's for the same values.
	/// </summary>
	[Test]
	public async Task SortByAttributeContent()
	{
		var beta = await CreateObjectWithAttribute(TestIsolationHelpers.GenerateUniqueName("SortAttr"), "SORTKEY", "beta");
		var upper = await CreateObjectWithAttribute(TestIsolationHelpers.GenerateUniqueName("SortAttr"), "SORTKEY", "Alpha");
		var lower = await CreateObjectWithAttribute(TestIsolationHelpers.GenerateUniqueName("SortAttr"), "SORTKEY", "alpha");
		var list = $"#{beta} #{upper} #{lower}";

		var result = await Parser.EvaluateAsync(MarkupText.Plain(
			$"[sort({list},attr:SORTKEY)]|[sort({list},attri:SORTKEY)]|[sort({list},-attr:SORTKEY)]|[sort({list},ATTR:SORTKEY)]|[sort({list} #-1 foo,attr:SORTKEY)]"));

		await Assert.That(result.ToPlainText()).IsEqualTo(
			$"#{upper} #{lower} #{beta}|#{upper} #{lower} #{beta}|#{beta} #{lower} #{upper}|#{upper} #{lower} #{beta}|#{upper} #{lower} #{beta} #-1 foo");
	}

	/// <summary>
	/// <c>fun_v</c> reads <c>%0</c>-<c>%9</c> only for a single digit (<c>src/fundb.c:452-468</c>);
	/// <c>v(10)</c> is the attribute named 10, not the eleventh argument.
	/// </summary>
	[Test]
	public async Task VReadsOnlyASingleDigitAsAnArgument()
	{
		var objNum = await CreateObjectWithAttribute("v_digit_obj", "V_DIGIT", "[v(10)]|[v(1)]");
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"u(#{objNum}/V_DIGIT,a,b,c,d,e,f,g,h,i,j,k)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("|b");
	}

	[Test]
	[Arguments("filter(test/IS_ODD_FILTER,1 2 3 4 5 6)", "1 3 5")]
	public async Task Filter(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("filter_obj", "IS_ODD_FILTER", "mod(%0,2)");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// PennMUSH's <c>call_ufun</c> runs the attribute as the object it was read from, as <c>u()</c> does
	/// (<c>utils.c</c>, <c>process_expression(…, ufun->thing, caller, enactor, …)</c>), so <c>me</c> inside
	/// it is that object, not the caller.
	/// </summary>
	[Test]
	public async Task MapRunsTheAttributeAsItsObject()
	{
		var objNum = await CreateObjectWithAttribute("map_me_obj", "WHOAMI", "[num(me)]");
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"map(#{objNum}/WHOAMI,a b)"));
		await Assert.That(result.ToPlainText()).IsEqualTo($"#{objNum} #{objNum}");
	}

	[Test]
	[Arguments(@"filter(#lambda/mod\(\%0\,2\),1 2 3 4 5 6)", "1 3 5")]
	[Arguments(@"filter(#apply/isnum,1 foo 3 bar 5 6)", "1 3 5 6")]
	public async Task FilterWithLambda(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("map(test/IS_ODD_MAP,1 2 3 4 5 6)", "1 0 1 0 1 0")]
	public async Task Map(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("map_obj", "IS_ODD_MAP", "mod(%0,2)");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>map() passes each element's position, from 1, as %1, as PennMUSH does.</summary>
	[Test]
	[Arguments("map(test/POSITION_MAP,a b c)", "a1 b2 c3")]
	[Arguments(@"map(#lambda/\%0\%1,a b c)", "a1 b2 c3")]
	public async Task MapPassesThePositionAsPercentOne(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("map_position_obj", "POSITION_MAP", "%0%1");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function.Replace("test", $"#{objNum}")));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// Arguments after the output separator reach the attribute as %1, %2, ... in place of the position,
	/// as RhostMUSH passes them (a live RhostMUSH answers these). PennMUSH refuses a fifth argument.
	/// filter() and filterbool() already passed them to an attribute, and now to a #lambda as well.
	/// </summary>
	[Test]
	[Arguments("map(test/EXTRA_MAP,a b,,,x,y)", "<a|x|y> <b|x|y>")]
	[Arguments("map(test/EXTRA_MAP,a b,,|,x)", "<a|x|>|<b|x|>")]
	[Arguments("map(test/EXTRA_MAP,a:b,:,-,,y)", "<a||y>-<b||y>")]
	[Arguments(@"map(#lambda/<\%0|\%1|\%2>,a b,,,x,y)", "<a|x|y> <b|x|y>")]
	[Arguments(@"filter(#lambda/strmatch\(\%0\,\%1\),ab cd ae,,,a*)", "ab ae")]
	[Arguments(@"filterbool(#lambda/strmatch\(\%0\,\%1\),ab cd ae,,,c*)", "cd")]
	public async Task MapPassesExtraArguments(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("map_extra_obj", "EXTRA_MAP", "<%0|%1|%2>");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function.Replace("test", $"#{objNum}")));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	/// <summary>
	/// PennMUSH reads a bare attribute name as one on the executor.
	/// </summary>
	[Test]
	[Arguments("map(MAP_NO_OBJECT_ODD,1 2 3)", "1 0 1")]
	[Arguments("filter(MAP_NO_OBJECT_ODD,1 2 3 4 5)", "1 3 5")]
	public async Task AttributeWithoutObjectIsReadFromExecutor(string function, string expected)
	{
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain("&MAP_NO_OBJECT_ODD me=mod(%0,2)"));
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"map(#lambda/strlen\(\%0\),hello world foo)", "5 5 3")]
	[Arguments(@"map(#lambda/strlen\(\%0\),hello;world;foo,;)", "5;5;3")]
	[Arguments(@"map(#lambda/\%0,a b c)", "a b c")]
	// Bracket-form lambda: verify [func()] syntax in lambda code passes attribute validation
	[Arguments(@"map(#lambda/[strlen\(\%0\)],hello world foo)", "5 5 3")]
	public async Task MapWithLambda(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"map(#apply/strlen,hello world foo)", "5 5 3")]
	[Arguments(@"map(#apply/strlen,hello;world;foo,;)", "5;5;3")]
	[Arguments(@"map(#apply101/strlen,hello)", "#-1 BAD ARGUMENT FORMAT TO #APPLY")]
	[Arguments(@"map(#apply-1/strlen,hello)", "#-1 BAD ARGUMENT FORMAT TO #APPLY")]
	public async Task MapWithApply(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("fold(test/ADD_FUNC_FOLD,1 2 3)", "6")]
	[Arguments("fold(test/ADD_FUNC_FOLD,1 2 3,10)", "16")]
	// Folding an empty list yields the base case — the identity every reduce shares
	// (Haskell `foldl f z [] = z`, Python `reduce(f, [], init) -> init`). The base case is the
	// answer when there is nothing to combine into it; it is not merely a seed for a first call.
	// (PennMUSH's fun_fold has no empty guard and calls <attr> once with %1 read from a NULL
	// slot — a defect we deliberately do not reproduce.)
	[Arguments("fold(test/ADD_FUNC_FOLD,,10)", "10")]
	// A base case that is falsy or blank is still the base case, not "no base case".
	[Arguments("fold(test/ADD_FUNC_FOLD,,0)", "0")]
	// The base case survives regardless of how the empty list was delimited.
	[Arguments("fold(test/ADD_FUNC_FOLD,,10,|)", "10")]
	// With no base case there is nothing to return for an empty list.
	[Arguments("fold(test/ADD_FUNC_FOLD,)", "")]
	// A single element with no base case is that element — <attr> is never called.
	[Arguments("fold(test/ADD_FUNC_FOLD,7)", "7")]
	public async Task Fold(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("fold_obj", "ADD_FUNC_FOLD", "add(%0,%1)");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"fold(#lambda/add\(\%0\,\%1\),1 2 3)", "6")]
	[Arguments(@"fold(#lambda/add\(\%0\,\%1\),1 2 3 4,0)", "10")]
	[Arguments(@"fold(#apply2/add,1 2 3)", "6")]
	public async Task FoldWithLambda(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	public async Task Chain()
	{
		var objNum = await CreateObjectWithAttribute("chain_obj", "DOUBLE", "mul(%0,2)");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&INC #{objNum}=add(%0,1)"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&ADDS #{objNum}=add(%0,%1)"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&WRAP #{objNum}=%1%0%1"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&SHOUT #{objNum}=ucstr(%0)!"));

		async Task Check(string fn, string exp) =>
			await Assert.That((await Parser.EvaluateAsync(MarkupText.Plain(fn))).ToString()).IsEqualTo(exp);

		// Threads %0 through the pipeline: (5*2)+1 = 11.
		await Check($"chain(#{objNum}/DOUBLE #{objNum}/INC, 5)", "11");
		// A single-attribute chain is just that one step.
		await Check($"chain(#{objNum}/DOUBLE, 5)", "10");
		// The side-argument (%1) reaches every step: 0+10=10, then 10+10=20.
		await Check($"chain(#{objNum}/ADDS #{objNum}/ADDS, 0, 10)", "20");
		// String pipeline with a shared side-arg: WRAP -> *hello*, SHOUT -> *HELLO*!.
		await Check($"chain(#{objNum}/WRAP #{objNum}/SHOUT, hello, *)", "*HELLO*!");
	}

	[Test]
	public async Task ChainWithIterationBreak()
	{
		var objNum = await CreateObjectWithAttribute("chainbrk_obj", "S1", "add(%0,1)");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&S2 #{objNum}=ibreak()[add(%0,10)]"));
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"&S3 #{objNum}=mul(%0,100)"));

		// S1: 0 -> 1. S2: ibreak() short-circuits the chain and yields add(1,10)=11. S3 is skipped,
		// so the result is 11 (not the 1100 you'd get if S3 ran).
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"chain(#{objNum}/S1 #{objNum}/S2 #{objNum}/S3, 0)"));
		await Assert.That(result.ToString()).IsEqualTo("11");
	}

	[Test]
	[Arguments("ldelete(a b c d,2)", "a c d")]
	[Arguments("ldelete(a|b|c|d,2,|)", "a|c|d")]
	[Arguments("ldelete(foo bar baz boing,3,,%b~%b)", "foo ~ bar ~ boing")]
	[Arguments("ldelete(a|b|c,2,|,)", "ac")]
	public async Task Ldelete(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("lreplace(a b c,2,foo)", "a foo c")]
	[Arguments("lreplace(a|b|c,2,foo,|)", "a|foo|c")]
	public async Task ListReplace(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("member(a b c,b)", "2")]
	[Arguments("member(a|b|c,b,|)", "2")]
	public async Task Member(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// fun_elements: 1-based, answered in the order asked, negative from the end, unknown skipped.
	[Test]
	[Arguments("elements(ack bar eep foof yay,2 4)", "bar foof")]
	[Arguments("elements(a b c d,4 2)", "d b")]
	[Arguments("elements(a b c d,-1 1)", "d a")]
	[Arguments("elements(a b c d,9 0 x)", "")]
	[Arguments("elements(a|b|c,2 3,|,-)", "b-c")]
	public async Task Elements(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// help wordpos: delimiters belong to the word that follows them.
	[Test]
	[Arguments("wordpos(foo bar baz,5)", "2")]
	[Arguments("wordpos(This is a test,4)", "1")]
	[Arguments("wordpos(This is a test,5)", "2")]
	[Arguments("wordpos(a  b,3)", "2")]
	[Arguments("wordpos(a|b|c,3,|)", "2")]
	[Arguments("wordpos(a b c,20)", "#-1 WORD NUMBER OUT OF RANGE")]
	[Arguments("wordpos(a b c,0)", "#-1 WORD NUMBER OUT OF RANGE")]
	public async Task Wordpos(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("remove(a b c b a,b a)", "c b a")]
	[Arguments("remove(a|b|c|b,b,|)", "a|c|b")]
	public async Task Remove(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("setunion(a b c,c d e)", "a b c d e")]
	[Arguments("setunion(1 2 3,2 3 4)", "1 2 3 4")]
	[Arguments("setunion(,)", "")]
	[Arguments("setunion(a,)", "a")]
	[Arguments("setunion(,a)", "a")]
	[Arguments("setunion(a a a,)", "a")]
	[Arguments("setunion(,a a a)", "a")]
	[Arguments("setunion(a,a)", "a")]
	[Arguments("setunion(a,b)", "a b")]
	[Arguments("setunion(a b,b)", "a b")]
	[Arguments("setunion(b a,b)", "a b")]
	[Arguments("setunion(c a b a,a b c c)", "a b c")]
	[Arguments("setunion( ,)", "")]
	[Arguments("setunion(, )", "")]
	[Arguments("setunion(a a a, )", "a")]
	[Arguments("setunion(a a a, a)", "a")]
	[Arguments("setunion(b a, b)", "a b")]
	[Arguments("setunion( b a,b)", "a b")]
	[Arguments("setunion(b a ,b)", "a b")]
	[Arguments("setunion( b a ,b)", "a b")]
	[Arguments("setunion( b a , b)", "a b")]
	[Arguments("setunion( c a b a,a b c c)", "a b c")]
	// default sort is mudname/alpha — 0 ≠ 0.0 lexicographically
	[Arguments("setunion(0 1 2, 0.0 1.0 2.0)", "0 1 2")]
	[Arguments("setunion(0.0 1.0 2.0, 0 1 2)", "0.0 1.0 2.0")]
	[Arguments("setunion(0 1 2, 0.0 1.0 2,,i)", "0 0.0 1 1.0 2")]
	[Arguments("setunion(0 1 2, 0.0 1.0 2,,n)", "0 1 2")]
	[Arguments("setunion(0 1 2, 0.0 1.0 2,,f)", "0 1 2")]
	[Arguments("setunion(0 1 2, 0.0 1.0 2.3,,n)", "0 1 2")]
	[Arguments("setunion(0 1 2, 0.0 1.0 2.3,,f)", "0 1 2 2.3")]
	[Arguments("setunion(,,!)", "")]
	[Arguments("setunion(!,,!)", "")]
	[Arguments("setunion(,!,!)", "")]
	[Arguments("setunion(a,,!)", "a")]
	[Arguments("setunion(,a,!)", "a")]
	[Arguments("setunion(a!a!a,,!)", "a")]
	[Arguments("setunion(,a!a!a,!)", "a")]
	[Arguments("setunion(a!a!a,!,!)", "!a")]
	[Arguments("setunion(a!a!a,!a,!)", "!a")]
	[Arguments("setunion(a,a,!)", "a")]
	[Arguments("setunion(a,b,!)", "a!b")]
	[Arguments("setunion(a!b,b,!)", "a!b")]
	[Arguments("setunion(b!a,b,!)", "a!b")]
	[Arguments("setunion(b!a,!b,!)", "!a!b")]
	[Arguments("setunion(!b!a,b,!)", "!a!b")]
	[Arguments("setunion(b!a!,b,!)", "!a!b")]
	[Arguments("setunion(!b!a!,b,!)", "!a!b")]
	[Arguments("setunion(!b!a!,!b,!)", "!a!b")]
	[Arguments("setunion(c!a!b!a,a!b!c!c,!)", "a!b!c")]
	[Arguments("setunion(!c!a!b!a,a!b!c!c,!)", "!a!b!c")]
	// Penn setunion.nums.8/9 — ANSI-in-set comparison
	// PennMUSH treats ANSI escape codes as part of the comparison string (flat-string artifact)
	// SharpMUSH correctly separates content from formatting — ANSI doesn't affect equality
	// SharpMUSH behavior is superior here; not a bug.
	public async Task SetUnion(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("setinter(a b c,c d e)", "c")]
	[Arguments("setinter(1 2 3,2 3 4)", "2 3")]
	[Arguments("setinter(,)", "")]
	[Arguments("setinter(a,)", "")]
	[Arguments("setinter(,a)", "")]
	[Arguments("setinter(a a a,)", "")]
	[Arguments("setinter(,a a a)", "")]
	[Arguments("setinter(a,a)", "a")]
	[Arguments("setinter(a,b)", "")]
	[Arguments("setinter(a b,b)", "b")]
	[Arguments("setinter(b a,b)", "b")]
	[Arguments("setinter(c a b a,a b c c)", "a b c")]
	[Arguments("setinter( ,)", "")]
	[Arguments("setinter(, )", "")]
	[Arguments("setinter(a a a, )", "")]
	[Arguments("setinter(a a a, a)", "a")]
	[Arguments("setinter(b a, b)", "b")]
	[Arguments("setinter( b a,b)", "b")]
	[Arguments("setinter(b a ,b)", "b")]
	[Arguments("setinter( b a ,b)", "b")]
	[Arguments("setinter( b a , b)", "b")]
	[Arguments("setinter( c a b a,a b c c)", "a b c")]
	[Arguments("setinter(,,!)", "")]
	[Arguments("setinter(!,,!)", "")]
	[Arguments("setinter(,!,!)", "")]
	[Arguments("setinter(a,,!)", "")]
	[Arguments("setinter(,a,!)", "")]
	[Arguments("setinter(a!a!a,,!)", "")]
	[Arguments("setinter(,a!a!a,!)", "")]
	[Arguments("setinter(a!a!a,!,!)", "")]
	[Arguments("setinter(a!a!a,!a,!)", "a")]
	[Arguments("setinter(a,a,!)", "a")]
	[Arguments("setinter(a,b,!)", "")]
	[Arguments("setinter(a!b,b,!)", "b")]
	[Arguments("setinter(b!a,b,!)", "b")]
	[Arguments("setinter(b!a,!b,!)", "b")]
	[Arguments("setinter(!b!a,b,!)", "b")]
	[Arguments("setinter(b!a!,b,!)", "b")]
	[Arguments("setinter(!b!a!,b,!)", "b")]
	[Arguments("setinter(!b!a!,!b,!)", "!b")]
	[Arguments("setinter(c!a!b!a,a!b!c!c,!)", "a!b!c")]
	[Arguments("setinter(!c!a!b!a,a!b!c!c,!)", "a!b!c")]
	[Arguments("setinter(!,!,!)", "")]
	public async Task SetIntersection(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("setdiff(a b c,c d e)", "a b")]
	[Arguments("setdiff(1 2 3,2 3 4)", "1")]
	[Arguments("setdiff(,)", "")]
	[Arguments("setdiff(a,)", "a")]
	[Arguments("setdiff(,a)", "")]
	[Arguments("setdiff(a a a,)", "a")]
	[Arguments("setdiff(,a a a)", "")]
	[Arguments("setdiff(a,a)", "")]
	[Arguments("setdiff(a,b)", "a")]
	[Arguments("setdiff(a b,b)", "a")]
	[Arguments("setdiff(b a,b)", "a")]
	[Arguments("setdiff(c a b a,a b c c)", "")]
	[Arguments("setdiff( ,)", "")]
	[Arguments("setdiff(, )", "")]
	[Arguments("setdiff(a a a, )", "a")]
	[Arguments("setdiff(a a a, a)", "")]
	[Arguments("setdiff(b a, b)", "a")]
	[Arguments("setdiff( b a,b)", "a")]
	[Arguments("setdiff(b a ,b)", "a")]
	[Arguments("setdiff( b a ,b)", "a")]
	[Arguments("setdiff( b a , b)", "a")]
	[Arguments("setdiff( c a b a,a b c c)", "")]
	[Arguments("setdiff(,,!)", "")]
	[Arguments("setdiff(!,,!)", "")]
	[Arguments("setdiff(,!,!)", "")]
	[Arguments("setdiff(a,,!)", "a")]
	[Arguments("setdiff(,a,!)", "")]
	[Arguments("setdiff(a!a!a,,!)", "a")]
	[Arguments("setdiff(,a!a!a,!)", "")]
	[Arguments("setdiff(a!a!a,!,!)", "a")]
	[Arguments("setdiff(a!a!a,!a,!)", "")]
	[Arguments("setdiff(a,a,!)", "")]
	[Arguments("setdiff(a,b,!)", "a")]
	[Arguments("setdiff(a!b,b,!)", "a")]
	[Arguments("setdiff(b!a,b,!)", "a")]
	[Arguments("setdiff(b!a,!b,!)", "a")]
	[Arguments("setdiff(!b!a,b,!)", "!a")]
	[Arguments("setdiff(b!a!,b,!)", "!a")]
	[Arguments("setdiff(!b!a!,b,!)", "!a")]
	[Arguments("setdiff(!b!a!,!b,!)", "a")]
	[Arguments("setdiff(c!a!b!a,a!b!c!c,!)", "")]
	[Arguments("setdiff(!c!a!b!a,a!b!c!c,!)", "")]
	public async Task SetDifference(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("setunion(9|2,2|10,|,n,;)", "2;9;10")]
	[Arguments("setunion(9|2,2|10,|,;,n)", "2;9;10")]
	[Arguments("setunion(9|2,2|10,|,n)", "2|9|10")]
	[Arguments("setunion(c|a,a|b,|,)", "abc")]
	[Arguments("setunion(c|a,a|b,|,;)", "a|b|c")]
	[Arguments("setunion(c a,a b,,a,;)", "a;b;c")]
	[Arguments("setdiff(9|2,2|10,|,n,;)", "9")]
	[Arguments("setdiff(9|2,2|10,|,;,n)", "9")]
	[Arguments("setdiff(9|2,2|10,|,n)", "9")]
	[Arguments("setdiff(c|a,a|b,|,)", "c")]
	[Arguments("setdiff(c|a,a|b,|,;)", "c")]
	[Arguments("setdiff(c a,a b,,a,;)", "c")]
	[Arguments("setinter(9|2,2|10,|,n,;)", "2")]
	[Arguments("setinter(9|2,2|10,|,;,n)", "2")]
	[Arguments("setinter(9|2,2|10,|,n)", "2")]
	[Arguments("setinter(c|a,a|b,|,)", "a")]
	[Arguments("setinter(c|a,a|b,|,;)", "a")]
	[Arguments("setinter(c a,a b,,a,;)", "a")]
	[Arguments("setsymdiff(9|2,2|10,|,n,;)", "9;10")]
	[Arguments("setsymdiff(9|2,2|10,|,;,n)", "9;10")]
	[Arguments("setsymdiff(9|2,2|10,|,n)", "9|10")]
	[Arguments("setsymdiff(c|a,a|b,|,)", "bc")]
	[Arguments("setsymdiff(c|a,a|b,|,;)", "b|c")]
	[Arguments("setsymdiff(c a,a b,,a,;)", "b;c")]
	public async Task SetOperationCallShapesPreserveDeclaredAndCompatibilityOverloads(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("unique(9|9|2|9,n,|,;)", "9;2;9")]
	[Arguments("unique(01|1|2,n,|,;)", "01;2")]
	public async Task UniqueCallShapePreservesAdjacentComparisonAndOrder(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("matchall(foo bar baz,ba*)", "2 3")]
	public async Task Matchall(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("mix(test/CONCAT_MIX,a b c,1 2 3)", "a 1 b 2 c 3")]
	public async Task Mix(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("mix_obj", "CONCAT_MIX", "%0%b%1");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("munge(test/SORT_MUNGE,b a c,2 1 3)", "1 2 3")]
	[Arguments("munge(test/SORT_MUNGE,b|a|c,2|1|3,|,;)", "1;2;3")]
	[Arguments("munge(test/SORT_MUNGE,b a b,1 2 3)", "2 1 3")]
	public async Task Munge(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("munge_obj", "SORT_MUNGE", "sort(%0,,%1)");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("unique(a b b c b)", "a b c b")]
	public async Task Unique(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("randextract(a b c d e)", "")]
	public async Task RandomExtract(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsNotEmpty();
	}

	[Test]
	[Arguments("randextract(this is a test,6,,D)", 6)]
	[Arguments("randextract(this is a test,6,,duplicates)", 6)]
	[Arguments("randextract(this is a test,6,,R)", 4)]
	[Arguments("randextract(a b c,6,,L)", 1)]
	public async Task RandomExtractTypes(string function, int atLeast)
	{
		var words = (await Parser.EvaluateAsync(MarkupText.Plain(function))).ToPlainText().Split(' ');
		await Assert.That(words.Length).IsGreaterThanOrEqualTo(atLeast);
		await Assert.That(words.All(word => word is "this" or "is" or "a" or "test" or "b" or "c")).IsTrue();
	}

	[Test]
	public async Task RandomExtractRejectsUnknownType()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("randextract(a b c,2,,X)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("#-1 INVALID TYPE");
	}

	/// <summary>fun_randword answers an empty list before it reads the count or the type.</summary>
	[Test]
	[Arguments("randextract(,1,,X)")]
	[Arguments("randextract(,x)")]
	public async Task RandomExtractOfNothingIsNothing(string function)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(string.Empty);
	}

	[Test]
	[Arguments("randword(a b c d e)")]
	public async Task RandomWord(string function)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsNotEmpty();
	}

	[Test]
	[Arguments("step(test/FN`CALLBACK,a b c d e f g h i j k l,11,,/)", "a|k|k|1|11/l|||0|1")]
	[Arguments("mix(test/FN`CALLBACK,a,b,c,d,e,f,g,h,i,j,k l,%b)", "a|k|k|1|11 |l|l|1|11")]
	public async Task CallbackArgumentsAboveNineAndShortFinalRuns(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("callback_args_obj", "FN`CALLBACK",
			"%0|%<10>|[r(10,args)]|[hasarg(10,supplied)]|%+");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function.Replace("test", $"#{objNum}")));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("map(test/FN`CALLBACK,a b)", "a|1|1 b|2|1")]
	[Arguments("step(test/FN`CALLBACK,a b,1)", "a||0 b||0")]
	public async Task StepOfOneDoesNotSupplyTheMapPosition(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("step_one_obj", "FN`CALLBACK", "%0|%1|[hasarg(1,supplied)]");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function.Replace("test", $"#{objNum}")));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task StepEnumeratesArgumentValuesAboveNineWithoutLeakingIntoTheLastRun()
	{
		var objNum = await CreateObjectWithAttribute("step_registers_obj", "FN`ROW",
			"iter(sort(registers(,args),n),r(%i0,args),,%b-%b)");
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"step(#{objNum}/FN`ROW,a b c d e f g h i j k l,11,,/)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("a - b - c - d - e - f - g - h - i - j - k/l");
	}

	[Test]
	[Arguments("iter(lit([add(1,1)]),##)", "[add(1,1)]")]
	[Arguments("iter(lit([add(1,1)]),%i0)", "[add(1,1)]")]
	public async Task IterationDoesNotEvaluateCodeLookingElements(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("##")]
	[Arguments("%i0")]
	public async Task IterationDoesNotEvaluateStoredCodeLookingElements(string token)
	{
		var objNum = await CreateObjectWithAttribute("iter_data_obj", "DATA`TEXT", "[add(1,1)]");
		await CommandParser.CommandParse(1, ConnectionService,
			MarkupText.Plain($"&FN`SHOW #{objNum}=iter(v(DATA`TEXT),{token})"));
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"u(#{objNum}/FN`SHOW)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("[add(1,1)]");
	}

	[Test]
	[Arguments("step(test/FIRST_STEP,a b c d e,2)", "a c e")]
	public async Task Step(string function, string expected)
	{
		var objNum = await CreateObjectWithAttribute("step_obj", "FIRST_STEP", "%0");
		var functionWithDbRef = function.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("index(a b c d,%b,2,2)", "b c")]
	[Arguments("index(alpha::beta::gamma,::,2,2)", "beta::gamma")]
	[Arguments("index(Cup of Tea | Mug of Beer | Glass of Wine, |, 2, 1)", "Mug of Beer")]
	[Arguments("index(a|b|c,|,2,5)", "b|c")]
	[Arguments("index(a|b|c,|,-1,1)", "")]
	[Arguments("index(a|b|c,|,4,1)", "")]
	[Arguments("index(a||b,|,2,2)", "|b")]
	[Arguments("index(a b c,,2,1)", "b")]
	public async Task Index(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("itemize(a b c)", "a, b, and c")]
	[Arguments("itemize(eggs bacon spam, ,&,;)", "eggs; bacon; & spam")]
	public async Task Itemize(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("items(a b c,%b)", "3")]
	public async Task Items(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("namegrab(#0 #1 #2,room)", "#0")]
	[Arguments("namegrab(#0 #1 #2,Master Room)", "#2")]
	[Arguments("namegrab(#0 #1 #2,God)", "#1")]
	[Arguments("namegrab(#0 #1 #2,god)", "#1")]
	// A dbref past the top of the db parses fine and names nothing: fun_namegrab walks its list
	// with GoodObject() and steps over those rather than failing the whole call.
	[Arguments("namegrab(#1 #999999,God)", "#1")]
	[Arguments("namegrab(#999999 #1,God)", "#1")]
	public async Task Namegrab(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("namegraball(#0 #1 #2,room)", "#0 #2")]
	[Arguments("namegraball(#0 #1 #2,Master Room)", "#2")]
	[Arguments("namegraball(#0 #1 #2,God)", "#1")]
	[Arguments("namegraball(#0 #1 #2,nobody)", "")]
	[Arguments("namegraball(#1 #999999,God)", "#1")]
	// fun_namegraball separates with the input delimiter, not a space (src/funlist.c:1371-1373).
	[Arguments("namegraball(#0|#1|#2,room,|)", "#0|#2")]
	public async Task NameGrabAll(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"filterbool(#lambda/\%0,1 0 1)", "1 1")]
	public async Task FilterBool(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("revwords(a b c)", "c b a")]
	public async Task ReverseWords(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	// PennMUSH fun_splice (src/funlist.c:1973), #1383.
	[Arguments("splice(a b c,x y z,b)", "a y c")]
	[Arguments("splice(foo bar baz,eek moof gleep,bar)", "foo moof baz")]
	[Arguments("splice(b a b,x y z,b)", "x a z")]
	[Arguments("splice(a b c,x y z,B)", "a b c")]
	[Arguments("splice(a|b|c,x|y|z,c,|)", "a|b|z")]
	[Arguments("splice(a b c,x y z,)", "#-1 NEED A WORD")]
	[Arguments("splice(a|b|c,x|y|z,a|b,|)", "#-1 TOO MANY WORDS")]
	[Arguments("splice(a b c,x y,b)", "#-1 NUMBER OF WORDS MUST BE EQUAL")]
	public async Task Splice(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("listset(a b c,2,x)", "a x c")]
	[Arguments("listset(a b c,1,x)", "x b c")]
	[Arguments("listset(a b c,3,x)", "a b x")]
	public async Task ListSet(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("linsert(a b c,2,x)", "a x b c")]
	// Penn insert.1-insert.9 (PennMUSH insert = SharpMUSH linsert)
	[Arguments("linsert(a b c,0,X)", "a b c")]
	[Arguments("linsert(a b c,1,X)", "X a b c")]
	[Arguments("linsert(a b c,2,X)", "a X b c")]
	[Arguments("linsert(a b c,3,X)", "a b X c")]
	[Arguments("linsert(a b c,4,X)", "a b c")]
	[Arguments("linsert(a b c,-1,X)", "a b c X")]
	[Arguments("linsert(a b c,-2,X)", "a b X c")]
	[Arguments("linsert(a b c,-3,X)", "a X b c")]
	[Arguments("linsert(a b c,-4,X)", "a b c")]
	public async Task ListInsert(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("sortby(test/COMP_SORTBY,c a b)", "a b c")]
	public async Task SortBy(string str, string expected)
	{
		var objNum = await CreateObjectWithAttribute("sortby_obj", "COMP_SORTBY", "comp(%0,%1)");
		var functionWithDbRef = str.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task SortByKeepsEqualItemsInListOrder()
	{
		var objNum = await CreateObjectWithAttribute("sortby_stable_obj", "COMP_FIRST_LETTER",
			"comp(left(%0,1),left(%1,1))");
		var result = await Parser.EvaluateAsync(
			MarkupText.Plain($"sortby(#{objNum}/COMP_FIRST_LETTER,b2 a1 c1 b1 a2 c2 a3 b3)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("a1 a2 a3 b2 b1 b3 c1 c2");
	}

	// 300 items take about 2,400 comparisons sorted by merging. Ranking every item against every
	// other took 89,700, over function_invocation_limit (25,000), so the call failed.
	[Test]
	public async Task SortByLargeListStaysWithinInvocationLimit()
	{
		const int count = 300;
		var objNum = await CreateObjectWithAttribute("sortby_large_obj", "COMP_NUMBER", "sub(%0,%1)");
		var shuffled = Enumerable.Range(0, count).Select(i => i * 7 % count);
		var result = await Parser.EvaluateAsync(
			MarkupText.Plain($"sortby(#{objNum}/COMP_NUMBER,{string.Join(' ', shuffled)})"));
		await Assert.That(result.ToPlainText()).IsEqualTo(string.Join(' ', Enumerable.Range(0, count)));
	}

	[Test]
	[Arguments("sortkey(test/KEY_SORTKEY,abc ab a)", "a ab abc")]
	[Arguments("sortkey(test/KEY_SORTKEY,ab|a|abc,n,|,;)", "a;ab;abc")]
	[Arguments("sortkey(test/KEY_SORTKEY,ab abc a,n)", "a ab abc")]
	// A leading - reverses the order, and items whose keys tie keep their order.
	[Arguments("sortkey(test/KEY_SORTKEY,ab a abc cd,-n)", "abc ab cd a")]
	public async Task SortKey(string str, string expected)
	{
		var objNum = await CreateObjectWithAttribute("sortkey_obj", "KEY_SORTKEY", "strlen(%0)");
		var functionWithDbRef = str.Replace("test", $"#{objNum}");
		var result = await Parser.EvaluateAsync(MarkupText.Plain(functionWithDbRef));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("elist(a b c)", "a, b, and c")]
	[Arguments("elist(a|b|c,and,|)", "a, b, and c")]
	[Arguments("elist(a b,or,,-)", "a-or-b")]
	public async Task Elist(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("ilev()", "-1")]
	public async Task Ilev(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("inum(0)", "#-1 REGISTER OUT OF RANGE")]
	public async Task Inum(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("itext(0)", "#-1 REGISTER OUT OF RANGE")]
	public async Task Itext(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("setsymdiff(a b c,b c d)", "a d")]
	[Arguments("setsymdiff(,)", "")]
	[Arguments("setsymdiff(a,)", "a")]
	[Arguments("setsymdiff(,a)", "a")]
	[Arguments("setsymdiff(a a a,)", "a")]
	[Arguments("setsymdiff(,a a a)", "a")]
	[Arguments("setsymdiff(a,a)", "")]
	[Arguments("setsymdiff(a,b)", "a b")]
	[Arguments("setsymdiff(a b,b)", "a")]
	[Arguments("setsymdiff(b a,b)", "a")]
	[Arguments("setsymdiff(c a b a,a b c c)", "")]
	[Arguments("setsymdiff(a b,c d)", "a b c d")]
	[Arguments("setsymdiff(a b c,c d)", "a b d")]
	[Arguments("setsymdiff( ,)", "")]
	[Arguments("setsymdiff(, )", "")]
	[Arguments("setsymdiff(a a a, )", "a")]
	[Arguments("setsymdiff(a a a, a)", "")]
	[Arguments("setsymdiff(b a, b)", "a")]
	[Arguments("setsymdiff( b a,b)", "a")]
	[Arguments("setsymdiff(b a ,b)", "a")]
	[Arguments("setsymdiff( b a ,b)", "a")]
	[Arguments("setsymdiff( b a , b)", "a")]
	[Arguments("setsymdiff( c a b a,a b c c)", "")]
	[Arguments("setsymdiff(,,!)", "")]
	[Arguments("setsymdiff(!,,!)", "")]
	[Arguments("setsymdiff(,!,!)", "")]
	[Arguments("setsymdiff(a,,!)", "a")]
	[Arguments("setsymdiff(,a,!)", "a")]
	[Arguments("setsymdiff(a!a!a,,!)", "a")]
	[Arguments("setsymdiff(,a!a!a,!)", "a")]
	[Arguments("setsymdiff(a!a!a,!,!)", "!a")]
	[Arguments("setsymdiff(a!a!a,!a,!)", "")]
	[Arguments("setsymdiff(a,a,!)", "")]
	[Arguments("setsymdiff(a,b,!)", "a!b")]
	[Arguments("setsymdiff(a!b,b,!)", "a")]
	[Arguments("setsymdiff(b!a,b,!)", "a")]
	[Arguments("setsymdiff(b!a,!b,!)", "!a")]
	[Arguments("setsymdiff(!b!a,b,!)", "!a")]
	[Arguments("setsymdiff(b!a!,b,!)", "!a")]
	[Arguments("setsymdiff(!b!a!,b,!)", "!a")]
	[Arguments("setsymdiff(!b!a!,!b,!)", "a")]
	[Arguments("setsymdiff(c!a!b!a,a!b!c!c,!)", "")]
	[Arguments("setsymdiff(!c!a!b!a,a!b!c!c,!)", "")]
	public async Task Setsymdiff(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}
	// Live PennMUSH 80a1d5b (runtest.pl): fun_setmanip's argument handling (src/funlist.c:815-881).
	// A 4th argument that is empty is the output separator; a non-empty one is a sort type.
	[Test]
	[Arguments("setunion(a b,c d,,|)", "a b c d")]
	[Arguments("setunion(a b,c d,,a)", "a b c d")]
	[Arguments("setunion(a b,c d,,a,|)", "a|b|c|d")]
	[Arguments("setunion(a b,c d,,,|)", "a|b|c|d")]
	[Arguments("setunion(a b,c d,,a,)", "abcd")]
	[Arguments("setunion(a|b,c,|,,-)", "a-b-c")]
	[Arguments("setunion(3 1 2,1,,n,)", "123")]
	[Arguments("setdiff(a b c,b,,|)", "a c")]
	[Arguments("setdiff(a b c,b,,)", "ac")]
	[Arguments("setinter(a b,a b,,,)", "ab")]
	[Arguments("setsymdiff(a b c,c d,,a,-)", "a-b-d")]
	[Arguments("setunion(10 9 1,2)", "1 2 9 10")]
	[Arguments("setunion(a10 a9 a1,b)", "a1 a9 a10 b")]
	[Arguments("setunion(a10 a9 a1,b,,a)", "a1 a10 a9 b")]
	[Arguments("setunion(B a b,A)", "a B")]
	[Arguments("setunion(B a b,A,,i)", "a B")]
	[Arguments("setunion(B a b,A,,m)", "a B")]
	[Arguments("setunion(b a c,d,,-a)", "d c b a")]
	[Arguments("setunion(3 1 2,1,,-n)", "3 2 1")]
	[Arguments("setunion(b a,c,,zzz)", "a b c")]
	// Deliberate difference: PennMUSH answers #-1 SEPARATOR MUST BE ONE CHARACTER to a
	// delimiter longer than one character; SharpMUSH splits and joins on it (help pennmush compatibility).
	[Arguments("setunion(a::b,b::c,::)", "a::b::c")]
	[Arguments("setdiff(a::b,b,::)", "a")]
	[Arguments("setinter(a::b,b::c,::)", "b")]
	[Arguments("setsymdiff(a::b,b::c,::)", "a::c")]
	[Arguments("setunion(a::b,c,::,,|)", "a|b|c")]
	[Arguments("setunion(a😀b,b😀c,😀)", "a😀b😀c")]
	// A fourth argument holding only point markup is not empty, so it is a sort type, not the separator.
	[Arguments("setunion(a,b,,sound(a.wav))", "a b")]
	public async Task SetFunctionsSortTypeAndSeparators(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}
}
