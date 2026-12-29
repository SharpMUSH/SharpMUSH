using SharpMUSH.Library.Definitions;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

public class JsonFunctionUnitTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.FunctionParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();

	[Test]
	public async Task GeneratedRuntimeRegistrationsMatchMetadata()
	{
		var functions = SharpMUSH.Implementation.Generated.FunctionLibrary.Create((SharpMUSH.Implementation.Functions.Functions)WebAppFactoryArg.Services.GetRequiredService<ILibraryProvider<FunctionDefinition>>());
		var commands = SharpMUSH.Implementation.Generated.CommandLibrary.Create((SharpMUSH.Implementation.Commands.Commands)WebAppFactoryArg.Services.GetRequiredService<ILibraryProvider<CommandDefinition>>());
		var functionMetadata = SharpMUSH.Implementation.Generated.FunctionLibrary.CreateMetadata();
		var commandMetadata = SharpMUSH.Implementation.Generated.CommandLibrary.CreateMetadata();
		await Assert.That(functions.Keys).IsEquivalentTo(functionMetadata.Keys);
		await Assert.That(commands.Keys).IsEquivalentTo(commandMetadata.Keys);
		foreach (var (name, definition) in functions)
			await Assert.That(System.Text.Json.JsonSerializer.Serialize(RegistryInventory.Metadata(definition.Attribute))).IsEqualTo(System.Text.Json.JsonSerializer.Serialize(RegistryInventory.Metadata(functionMetadata[name])));
		foreach (var (name, definition) in commands)
			await Assert.That(System.Text.Json.JsonSerializer.Serialize(RegistryInventory.Metadata(definition.Attribute))).IsEqualTo(System.Text.Json.JsonSerializer.Serialize(RegistryInventory.Metadata(commandMetadata[name])));
	}

	[Test]
	[Arguments("json(string,foo)", "\"foo\"")]
	[Arguments("json(number,1.1)", "1.1")]
	[Arguments("json(number,-1)", "-1")]
	[Arguments("""json(object,k,"v")""", """{"k":"v"}""")]
	[Arguments("""json(object,k,"v",k,"b")""", "#-1 DUPLICATE KEYS: k")]
	[Arguments("""json(object,ansi(hr,k),"v")""", """{"k":"v"}""")]
	[Arguments("json(object,k,v)", "#-1 INVALID VALUE")]
	[Arguments("json(array,1,2)", "[1,2]")]
	// PennMUSH's json() gives an empty array or object when no values or pairs follow the type.
	[Arguments("json(array)", "[]")]
	[Arguments("json(object)", "{}")]
	[Arguments("json(object,k)", ErrorMessages.Returns.WrongNumberOfArguments)]
	[Arguments("json(array,1,blah)", "#-1 INVALID VALUE")]
	// Penn json.null.1-3
	[Arguments("json(null)", "null")]
	[Arguments("json(null,null)", "null")]
	[Arguments("json(null,foo)", ErrorMessages.Returns.InvalidArgument)]
	[Arguments("json(null,null,null)", ErrorMessages.Returns.WrongNumberOfArguments)]
	[Arguments("json(string)", ErrorMessages.Returns.WrongNumberOfArguments)]
	// Penn json.boolean.1-5
	[Arguments("json(boolean, true)", "true")]
	[Arguments("json(boolean, 1)", "true")]
	[Arguments("json(boolean, false)", "false")]
	[Arguments("json(boolean, 0)", "false")]
	[Arguments("json(boolean, 5)", "#-1 INVALID VALUE")]
	// Penn json.string.1-4
	[Arguments("json(string, foobar)", "\"foobar\"")]
	[Arguments("json(string, foo bar)", "\"foo bar\"")]
	[Arguments("json(string, foo \\\"bar\\\" baz)", "\"foo \\\"bar\\\" baz\"")]
	// Penn json.number.1-3
	[Arguments("json(number, 5)", "5")]
	[Arguments("json(number, 5.555)", "5.555")]
	[Arguments("json(number, foo)", "#-1 ARGUMENT MUST BE NUMBER")]
	// Penn json.array.1-2
	[Arguments("""json(array, "foo", 5, true)""", """["foo",5,true]""")]
	// Penn json.object.1
	[Arguments("""json(object, foo, 1, bar, "baz", boing, true)""", """{"foo":1,"bar":"baz","boing":true}""")]
	public async Task Json(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	// json_array(<list>[,delimiter]) — assembles a list of already-formed JSON values into a
	// JSON array. Each element must itself be valid JSON; elements are NOT quoted or re-escaped.
	// The list is normally produced by iter(), which evaluates json(type,value) for each element.
	[Arguments("json_array(1 2 3)", "[1,2,3]")]
	// Canonical usage: iter() produces the per-element json(type,value); json_array() wraps it.
	[Arguments("json_array(iter(0 1 2 3,json(number,%i0)))", "[0,1,2,3]")]
	[Arguments("""json_array(iter(a b c,json(string,%i0)))""", """["a","b","c"]""")]
	// Custom delimiter.
	[Arguments("json_array(1|2|3,|)", "[1,2,3]")]
	[Arguments("json_array()", "[]")]
	// The whole point: embed a list-built array directly inside json(object,...).
	[Arguments("""json(object,who,json_array(iter(One Two Three,json(string,%i0))))""", """{"who":["One","Two","Three"]}""")]
	// Object elements pass through unquoted.
	[Arguments("""json_array(iter(a b,json(object,k,json(string,%i0))))""", """[{"k":"a"},{"k":"b"}]""")]
	// Elements that are not valid JSON are an error, like json(array,...).
	[Arguments("json_array(a b c)", "#-1 BAD ARGUMENT FORMAT TO json_array")]
	// json_array splits BEFORE parsing, so a value containing the delimiter is shredded into
	// fragments that are no longer valid JSON. A space is the default delimiter, and player names
	// routinely contain spaces — callers must pass a delimiter their data cannot contain.
	[Arguments("""json_array(json(string,Package Manager))""", "#-1 BAD ARGUMENT FORMAT TO json_array")]
	[Arguments("""json_array(iter(a,json(string,Package Manager),,%r),%r)""", """["Package Manager"]""")]
	// An empty list yields an empty array with any delimiter, and an empty item is left out.
	[Arguments("""json_array(iter(,json(string,%i0)))""", "[]")]
	[Arguments("json_array(,%r)", "[]")]
	[Arguments("json_array(,|)", "[]")]
	[Arguments("json_array(1||2|,|)", "[1,2]")]
	[Arguments("json_array(1|x|2,|)", "#-1 BAD ARGUMENT FORMAT TO json_array")]
	[Arguments("""json_array(iter(a b c,if(strmatch(%i0,b),,json(string,%i0)),,%r),%r)""", """["a","c"]""")]
	public async Task JsonArray(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	public async Task JsonMarkupString_KeepsTheMarkupThatJsonStringDrops()
	{
		var styled = (await Parser.FunctionParse(MarkupText.Plain("json(markupstring,ansi(hr,red) plain)")))?.Message.ToPlainText();
		var plain = (await Parser.FunctionParse(MarkupText.Plain("json(string,ansi(hr,red) plain)")))?.Message.ToPlainText();

		await Assert.That(plain).IsEqualTo("\"red plain\"");
		using var document = System.Text.Json.JsonDocument.Parse(styled!);
		var text = MarkupTextSerializer.Deserialize(document.RootElement.GetString()!);
		await Assert.That(text.ToPlainText()).IsEqualTo("red plain");
		await Assert.That(text.Render(MarkupFormat.Html)).Contains("<span").Because("the colour survives the round trip");
	}

	[Test]
	[Arguments("json(string,ansi(hr,foo))")]
	[Arguments("json(object,key,json(string,ansi(hr,foo)))")]
	public async Task JsonNotABadArgument(string function)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsNotEqualTo("#-1 BAD ARGUMENT FORMAT TO json");
	}

	// Regression: json(array/object,…) with ten or more arguments must keep numeric (not lexical)
	// argument order. Before the ArgumentsOrdered fix, %10 sorted before %2 and scrambled the result.
	[Test]
	public async Task Json_ArrayWithTenElements_PreservesOrder()
	{
		const string expr = "json(array,json(number,1),json(number,2),json(number,3),json(number,4),"
			+ "json(number,5),json(number,6),json(number,7),json(number,8),json(number,9),json(number,10))";
		var result = (await Parser.FunctionParse(MarkupText.Plain(expr)))?.Message.ToString();
		await Assert.That(result).IsEqualTo("[1,2,3,4,5,6,7,8,9,10]");
	}

	// The seeded GET`PROFILE`SCHEMA route answers with DATA`PROFILE`SCHEMA, the schema stored as JSON, through
	// the schema filters, so the stored value must be a valid Portal Schema Document.
	[Test]
	public async Task SeededProfileSchema_IsValidJson()
	{
		await Assert.That(SharpMUSH.Server.Services.BundledHttpHooks.Attribute("GET`PROFILE`SCHEMA"))
			.Contains("v(DATA`PROFILE`SCHEMA)");
		var result = SharpMUSH.Server.Services.BundledHttpHooks.Attribute("DATA`PROFILE`SCHEMA");

		using var doc = System.Text.Json.JsonDocument.Parse(result);
		// Area 21: the profile schema is a kind:"view" Portal Schema Document.
		await Assert.That(doc.RootElement.GetProperty("kind").GetString()).IsEqualTo("view");
		var pages = doc.RootElement.GetProperty("pages");
		await Assert.That(pages.GetArrayLength()).IsEqualTo(1);
		var sections = pages[0].GetProperty("sections");
		// Public read-only schema: one Identity section, holding only fields every character has.
		await Assert.That(sections.GetArrayLength()).IsEqualTo(1);
		await Assert.That(sections[0].GetProperty("name").GetString()).IsEqualTo("Identity");
		var keys = sections[0].GetProperty("elements").EnumerateArray()
			.Select(e => e.GetProperty("key").GetString()!).ToArray();
		await Assert.That(keys).IsEquivalentTo(new[] { "created", "objid" });
	}

	[Test]
	[Arguments("isjson(1)", "1")]
	[Arguments("isjson(true)", "1")]
	[Arguments("isjson(false)", "1")]
	[Arguments("isjson(null)", "1")]
	[Arguments("""isjson("test_string_isjson_case1")""", "1")]
	[Arguments("""isjson(json(object,key,json(string,test_value_isjson_case2)))""", "1")]
	[Arguments("""isjson(json(array,1,2,3))""", "1")]
	[Arguments("isjson(unquoted)", "0")]
	[Arguments("isjson(test_invalid_isjson_case3)", "0")]
	[Arguments("""isjson(json(string,{bad json}))""", "1")]
	public async Task Test_IsJson_ValidatesJsonCorrectly(string function, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"json_map(#lambda/ucstr\(%%2\):%%1,json(object,a,1,b,2))", "A:1 B:2")]
	public async Task JsonMap(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("json_map(#lambda/%%0:%%1,json(string,foo))", "string:foo")]
	[Arguments("json_map(#lambda/%%0:%%1,json(array,json(string,foo),5),|)", "string:foo|number:5")]
	[Arguments("json_map(#lambda/%%2:%%1:%%3:%%4,json(object,a,1,b,2),|,extra,tail)", "a:1:extra:tail|b:2:extra:tail")]
	[Arguments("json_mod(json(object,a,1),patch,json(object,b,2))", "{\"a\":1,\"b\":2}")]
	[Arguments("json_mod(json(object,a,1),set,$.a,json(string,new))", "{\"a\":\"new\"}")]
	public async Task JsonHelpContractExamples(string expression, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(expression));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task JsonMapNestedHelpExamplePreservesRawValues()
	{
		var target = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "JsonPretty");
		var help = await File.ReadAllLinesAsync(Path.Join(TestPaths.Helpfiles.FullName, "json-map-function.md"));
		var definitions = help.Where(line => line.StartsWith("> &pretty_json", StringComparison.Ordinal)).ToArray();
		await Assert.That(definitions.Length).IsEqualTo(2);
		foreach (var definition in definitions)
		{
			var storedDefinition = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(definition[2..].Replace(" me=", $" {target}=").Replace("me/", $"{target}/")));
			await Assert.That(storedDefinition.IsParseFailure).IsFalse();
		}
		var stored = await Parser.EvaluateAsync(MarkupText.Plain($"get({target}/pretty_json)"));
		await Assert.That(stored.ToPlainText()).StartsWith("u(");
		const string json = "json(array,5,null,json(array,json(string,nested!),999,json(object,foo,5,bar,json(string,Whee))),7)";
		var result = await Parser.EvaluateAsync(MarkupText.Plain($"u({target}/pretty_json,{json})"));
		using var document = System.Text.Json.JsonDocument.Parse(result.ToPlainText());
		await Assert.That(document.RootElement[1].ValueKind).IsEqualTo(System.Text.Json.JsonValueKind.Null);
		await Assert.That(document.RootElement[2][0].GetString()).IsEqualTo("nested!");
		await Assert.That(document.RootElement[2][2].GetProperty("bar").GetString()).IsEqualTo("Whee");
		await Assert.That(document.RootElement[3].GetInt32()).IsEqualTo(7);
	}

	// Penn json.type.1-6,8-9 (json_query type)
	[Test]
	[Arguments("""json_query("foo", type)""", "string")]
	[Arguments("json_query(1, type)", "number")]
	[Arguments("json_query(3.14, type)", "number")]
	[Arguments("json_query(null, type)", "null")]
	[Arguments("json_query(true, type)", "boolean")]
	[Arguments("json_query(false, type)", "boolean")]
	[Arguments("json_query(json(array, 1), type)", "array")]
	[Arguments("json_query(foo, type)", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	public async Task JsonQueryType(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// Penn json.size.1-7 (json_query size)
	[Test]
	[Arguments("json_query(null, size)", "0")]
	[Arguments("json_query(true, size)", "1")]
	[Arguments("json_query(1, size)", "1")]
	[Arguments("json_query(1.1, size)", "1")]
	[Arguments("""json_query("foo", size)""", "1")]
	[Arguments(@"json_query(\[\], size)", "0")]
	[Arguments("json_query(json(array, 1, 2), size)", "2")]
	public async Task JsonQuerySize(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// Penn json.patch.1-5 (json_mod patch)
	[Test]
	[Arguments("""json_mod(json(object,a,1,b,2),patch,json(object,c,3,d,4))""", """{"a":1,"b":2,"c":3,"d":4}""")]
	[Arguments("""json_mod(json(object,a,json(array,1,2),b,2), patch, json(object,a,9))""", """{"a":9,"b":2}""")]
	[Arguments("""json_mod(json(object,a,json(array,1,2),b,2), patch, json(object, a, null))""", """{"b":2}""")]
	[Arguments("""json_mod(json(object,a,1,b,2), patch, json(object,a,9,b,null,c,8))""", """{"a":9,"c":8}""")]
	[Arguments("""json_mod(json(object,a,json(object,x,1,y,2),b,3), patch, json(object,a,json(object,y,9),c,8))""", """{"a":{"x":1,"y":9},"b":3,"c":8}""")]
	public async Task JsonModPatch(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("json_mod(json(object,a,1),patch,null)", "null")]
	[Arguments("json_mod(json(array,1),patch,null)", "null")]
	[Arguments("json_mod(null,patch,null)", "null")]
	[Arguments("json_mod(json(object,a,1),patch,json(object,a,null))", "{}")]
	public async Task JsonModNullMergePatch(string expression, string expected)
	{
		var result = await Parser.FunctionParse(MarkupText.Plain(expression))
			?? throw new InvalidOperationException("Parser returned no state");
		await Assert.That(result.Message.ToPlainText()).IsEqualTo(expected);
		await Assert.That(result.HadErrors).IsFalse();
	}

	// Penn json.sort.1-4 (json_mod sort)
	[Test]
	[Arguments("json_mod(json(array, json(object, id, 5), json(object, id, 4)), sort, $.id)", """[{"id":4},{"id":5}]""")]
	[Arguments("""json_mod(json(array, json(object, id, "dog"), json(object, id, "cat")), sort, $.id)""", """[{"id":"cat"},{"id":"dog"}]""")]
	[Arguments("json_mod(json(array, 5, 3, 1, 2), sort, $)", "[1,2,3,5]")]
	[Arguments("""json_mod(json(array, "e","m","a","z"), sort, $)""", """["a","e","m","z"]""")]
	public async Task JsonModSort(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// Penn json.size.8-9 (empty object, object with 3 keys)
	[Test]
	[Arguments(@"json_query(\{\}, size)", "0")]
	public async Task JsonQuerySizeObject(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// Penn json.array.2, json.object.2 (nested structures)
	[Test]
	[Arguments("""json(array, "foo", 5, json(array, "bar", 10))""", """["foo",5,["bar",10]]""")]
	[Arguments("""json(object, foo, 1, bar, "baz", boing, json(array, "nested", "test", 1))""", """{"foo":1,"bar":"baz","boing":["nested","test",1]}""")]
	public async Task JsonNested(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// Penn json.string.4: backslash escaping
	[Test]
	[Arguments(@"json(string, foo\\bar\\baz)", @"""foo\\bar\\baz""")]
	public async Task JsonStringBackslash(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}

	// Tests for json_query with a JSON object {"a":1,"b":2,"c":[1,2,3]}
	// (mirrors Penn testjson.t v(json) tests)
	[Test]
	public async Task JsonQueryWithJsonObject()
	{
		// json.type.7: object type
		var typeResult = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), type)"));
		await Assert.That(typeResult.ToPlainText()).IsEqualTo("object");

		// json.size.9: 3 keys
		var sizeResult = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), size)"));
		await Assert.That(sizeResult.ToPlainText()).IsEqualTo("3");

		// json.exists.1: key 'a' exists → 1
		var exists1 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), exists, a)"));
		await Assert.That(exists1.ToPlainText()).IsEqualTo("1");

		// json.exists.2: key 'd' not found → 0
		var exists2 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), exists, d)"));
		await Assert.That(exists2.ToPlainText()).IsEqualTo("0");

		// json.exists.3: c[1] exists → 1
		var exists3 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), exists, c, 1)"));
		await Assert.That(exists3.ToPlainText()).IsEqualTo("1");

		// json.exists.4: c[3] out-of-bounds → 0
		var exists4 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), exists, c, 3)"));
		await Assert.That(exists4.ToPlainText()).IsEqualTo("0");

		// json.get.1: get 'a' → 1
		var get1 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), get, a)"));
		await Assert.That(get1.ToPlainText()).IsEqualTo("1");

		// json.get.2: get 'd' (missing) → empty
		var get2 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), get, d)"));
		await Assert.That(get2.ToPlainText()).IsEqualTo(string.Empty);

		// json.get.3: get c[1] → 2
		var get3 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), get, c, 1)"));
		await Assert.That(get3.ToPlainText()).IsEqualTo("2");

		// json.get.4: get c[3] (out-of-bounds) → empty
		var get4 = await Parser.EvaluateAsync(MarkupText.Plain("json_query(json(object,a,1,b,2,c,json(array,1,2,3)), get, c, 3)"));
		await Assert.That(get4.ToPlainText()).IsEqualTo(string.Empty);

		// json.extract.1: $.a → 1
		var ext1 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_query(json(object,a,1,b,2,c,json(array,1,2,3)), extract, $.a)"));
		await Assert.That(ext1.ToPlainText()).IsEqualTo("1");

		// json.extract.2: $.d (missing) → empty
		var ext2 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_query(json(object,a,1,b,2,c,json(array,1,2,3)), extract, $.d)"));
		await Assert.That(ext2.ToPlainText()).IsEqualTo(string.Empty);

		// json.extract.3: $.c[1] → 2 (must escape brackets in MUSH)
		var ext3 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_query(json(object,a,1,b,2,c,json(array,1,2,3)), extract, $.c\[1\])"));
		await Assert.That(ext3.ToPlainText()).IsEqualTo("2");

		// json.extract.4: $.c[3] (out-of-bounds) → empty
		var ext4 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_query(json(object,a,1,b,2,c,json(array,1,2,3)), extract, $.c\[3\])"));
		await Assert.That(ext4.ToPlainText()).IsEqualTo(string.Empty);
	}

	// Penn json.exists.5-6, json.get.5-6 (scalar JSON or invalid JSON with path)
	[Test]
	[Arguments("""json_query("foo", exists, a)""", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	[Arguments("json_query(foo, exists, a)", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	[Arguments("""json_query("foo", get, a)""", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	[Arguments("json_query(foo, get, a)", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	[Arguments("json_query(foo, extract, $.a)", "#-1 BAD ARGUMENT FORMAT TO json_query")]
	public async Task JsonQueryScalarErrors(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// json.extract.5: string JSON, path "$" → its value (unquoted)
	[Test]
	[Arguments("""json_query("foo", extract, $)""", "foo")]
	public async Task JsonExtractRoot(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("json_mod(json(array,\"a\",\"b\"),set,$\\[0\\],\"z\")", "[\"z\",\"b\"]")]
	[Arguments("json_mod(json(object),set,$\\[\"a-b\"\\],1)", "{\"a-b\":1}")]
	[Arguments("json_mod(json(object,a-b,1),set,$\\['a-b'\\],2)", "{\"a-b\":2}")]
	[Arguments("json_mod(json(object),set,$.\\[,1)", "#-1 BAD ARGUMENT FORMAT TO json_mod")]
	[Arguments("json_mod(json(array,1),sort,$.\\[)", "#-1 BAD ARGUMENT FORMAT TO json_mod")]
	[Arguments("json_mod(json(array,1),set,$,json(object,a,1))", "{\"a\":1}")]
	[Arguments("json_mod(json(object,a,json(array,1,2,3)),set,$.a\\[1\\],9)", "{\"a\":[1,9,3]}")]
	[Arguments("json_mod(json(array,1,2),set,$\\[2\\],3)", "[1,2,3]")]
	[Arguments("json_mod(json(object,a,1),set,$.a,null)", "{\"a\":null}")]
	[Arguments("json_mod(json(object),set,$\\[\"\\\\u0061\"\\],1)", "{\"a\":1}")]
	[Arguments("json_mod(json(object),set,$\\['it\\\\'s'\\],1)", "{\"it's\":1}")]
	[Arguments("json_mod(json(object),set,$\\[\"x/y\"\\],1)", "{\"x/y\":1}")]
	[Arguments("json_mod(json(object,x/y,1),set,$\\[\"x/y\"\\],2)", "{\"x/y\":2}")]
	[Arguments("json_mod(json(object),insert,$\\['a~b'\\],1)", "{\"a~b\":1}")]
	[Arguments("json_mod(json(object,a~b,1),replace,$\\['a~b'\\],2)", "{\"a~b\":2}")]
	[Arguments("json_mod(json(object,x/y,1,a~b,2),remove,$\\[\"x/y\"\\])", "{\"a~b\":2}")]
	public async Task JsonPathEdgeCases(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	// Tests for json_mod set/insert/replace/remove on {"a":1,"b":2,"c":[1,2,3]}
	// (mirrors Penn testjson.t json.set/insert/replace/remove tests)
	[Test]
	public async Task JsonModOperations()
	{
		// json.set.1: set $.c to 3 (replaces existing) → result contains "c":3
		var set1 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), set, $.c, 3)"));
		await Assert.That(set1.ToPlainText()).Contains("\"c\":3");

		// json.set.2: set $.d to 3 (new key) → result contains "d":3
		var set2 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), set, $.d, 3)"));
		await Assert.That(set2.ToPlainText()).Contains("\"d\":3");

		// json.insert.1: insert $.b = 3 (key exists, unchanged) → result contains "b":2
		var ins1 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), insert, $.b, 3)"));
		await Assert.That(ins1.ToPlainText()).Contains("\"b\":2");

		// json.insert.2: insert $.d = 3 (new key) → result contains "d":3
		var ins2 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), insert, $.d, 3)"));
		await Assert.That(ins2.ToPlainText()).Contains("\"d\":3");

		// json.replace.1: replace $.b = 3 (key exists) → result contains "b":3
		var rep1 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), replace, $.b, 3)"));
		await Assert.That(rep1.ToPlainText()).Contains("\"b\":3");

		// json.replace.2: replace $.d = 3 (key absent) → "d":3 should NOT appear
		var rep2 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), replace, $.d, 3)"));
		await Assert.That(rep2.ToPlainText()).DoesNotContain("\"d\":3");

		// json.remove.1: remove $.c → result is {"a":1,"b":2}
		var rem1 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), remove, $.c)"));
		await Assert.That(rem1.ToPlainText()).IsEqualTo(@"{""a"":1,""b"":2}");

		// json.remove.2: remove $.d (absent) → result unchanged {"a":1,"b":2,"c":[1,2,3]}
		var rem2 = await Parser.EvaluateAsync(MarkupText.Plain(@"json_mod(json(object,a,1,b,2,c,json(array,1,2,3)), remove, $.d)"));
		await Assert.That(rem2.ToPlainText()).IsEqualTo(@"{""a"":1,""b"":2,""c"":[1,2,3]}");
	}

	[Test]
	public async Task Test_JsonMap_MapsOverJsonElements_String()
	{
		var objDbRef = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "JsonMapStr");
		var attrName = $"JSONMAP_{Guid.NewGuid():N}";
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&{attrName} {objDbRef}=%0:%1"));

		var result = await Parser.EvaluateAsync(MarkupText.Plain($"json_map({objDbRef}/{attrName},lit(\"test_json_map_string\"))"));
		await Assert.That(result.ToPlainText()).IsEqualTo("string:test_json_map_string");
	}

	[Test]
	public async Task Test_JsonMap_MapsOverJsonElements_Array()
	{
		var objDbRef = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "JsonMapArr");
		var attrName = $"JSONMAP_{Guid.NewGuid():N}";
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&{attrName} {objDbRef}=%0:%1:%2"));

		var result = await Parser.EvaluateAsync(MarkupText.Plain($@"json_map({objDbRef}/{attrName},\[1\,2\,3\])"));
		await Assert.That(result.ToPlainText()).IsEqualTo("number:1:0 number:2:1 number:3:2");
	}

	[Test]
	public async Task Test_JsonMap_RecursiveCall()
	{
		// PennMUSH testjson.t json.map.5: json_map(me/json3_fn, v(json), #)
		// json3_fn calls json_map again on the value with json4_fn
		var objDbRef = await TestIsolationHelpers.CreateTestThingAsync(Parser, ConnectionService, "JsonMapRec");
		var attr3 = $"JSON3_{Guid.NewGuid():N}";
		var attr4 = $"JSON4_{Guid.NewGuid():N}";

		// json4_fn: returns %1 (the value)
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&{attr4} {objDbRef}=%1"));
		// json3_fn: calls json_map(obj/json4_fn, %1, @) — maps over the value with @ separator
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"&{attr3} {objDbRef}=json_map({objDbRef}/{attr4}, %1, @)"));

		// Input: {"a":1,"b":2,"c":[1,2,3]}
		// For scalars (a=1, b=2): json_map(obj/json4_fn, 1, @) → json4_fn gets type=number, value=1 → "1"
		// For array (c=[1,2,3]): json_map(obj/json4_fn, [1,2,3], @) → maps each element → "1@2@3"
		// Overall with # separator: "1#2#1@2@3"
		var result = await Parser.EvaluateAsync(MarkupText.Plain(
			$@"json_map({objDbRef}/{attr3}, json(object,a,1,b,2,c,json(array,1,2,3)), #)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("1#2#1@2@3");
	}

	[Test]
	[Arguments("json_fill(json(object,title,json(string,)),/title,Zoë <3)", """{"title":"Zoë <3"}""")]
	[Arguments("json_fill(json(object,pages,json(array,json(object,title,json(string,x)))),/pages/0/title,Hello)", """{"pages":[{"title":"Hello"}]}""")]
	[Arguments("json_fill(json(object,a,json(string,),b,json(string,)),/a,one,/b,two)", """{"a":"one","b":"two"}""")]
	[Arguments(@"json_fill(json(object,t,json(string,)),/t,Hello\, there)", """{"t":"Hello, there"}""")]
	[Arguments("json_fill(json(object,t,json(string,)),/t,ansi(hr,red))", """{"t":"red"}""")]
	[Arguments("json_fill(json(object,a/b,json(string,)),/a~1b,x)", """{"a/b":"x"}""")]
	[Arguments("json_fill(json(object,n,json(number,0)),/n,42)", """{"n":42}""")]
	[Arguments("json_fill(json(object,n,json(number,0)),/n,abc)", "#-1 VALUE FOR /n MUST BE A NUMBER")]
	[Arguments("json_fill(json(object,b,json(boolean,false)),/b,1)", """{"b":true}""")]
	[Arguments("json_fill(json(object,b,json(boolean,true)),/b,yes)", "#-1 VALUE FOR /b MUST BE A BOOLEAN")]
	[Arguments("json_fill(json(object,o,json(null)),/o,json(array,1,2))", """{"o":[1,2]}""")]
	[Arguments("json_fill(json(object,o,json_array()),/o,plain words)", "#-1 VALUE FOR /o MUST BE JSON")]
	[Arguments("json_fill(json(object,a,1),/nope,x)", "#-1 PATH NOT FOUND: /nope")]
	[Arguments("json_fill(json(object,a,1),a,x)", "#-1 PATH NOT FOUND: a")]
	[Arguments("json_fill(json(array,1,2),/5,3)", "#-1 PATH NOT FOUND: /5")]
	[Arguments("json_fill(json(string,old),,new)", "\"new\"")]
	[Arguments("json_fill(json(object,a,1),,json(array,1))", "[1]")]
	[Arguments("json_fill(json(object,a,1),,json(array,1),/0,2)", "[2]")]
	[Arguments("json_fill(not json,/a,x)", "#-1 BAD ARGUMENT FORMAT TO json_fill")]
	[Arguments("""json_fill(lit({"a":"","b":[0]}),/a,x,/b/0,7)""", """{"a":"x","b":[7]}""")]
	// A ? after the pointer takes the member out when the value is empty, and changes nothing otherwise.
	[Arguments("""json_fill(lit({"a":"","b":1}),/a?,)""", """{"b":1}""")]
	[Arguments("""json_fill(lit({"a":"","b":1}),/a?,x)""", """{"a":"x","b":1}""")]
	[Arguments("""json_fill(lit({"a":"","b":1}),/a,)""", """{"a":"","b":1}""")]
	[Arguments("""json_fill(lit({"n":0,"o":null,"t":true}),/n?,,/o?,,/t?,)""", "{}")]
	[Arguments("""json_fill(lit({"n":0}),/n?,0)""", """{"n":0}""")]
	[Arguments("""json_fill(lit({"n":0}),/n?,x)""", "#-1 VALUE FOR /n MUST BE A NUMBER")]
	[Arguments("""json_fill(lit({"a":{"b":"","c":1}}),/a/b?,)""", """{"a":{"c":1}}""")]
	// Pointers name places in the template as written, whatever was taken out before them.
	[Arguments("""json_fill(lit([0,1,2,3]),/0?,,/2?,,/3,9)""", "[1,9]")]
	[Arguments("""json_fill(lit([0,1]),/1?,,/1?,)""", "[0]")]
	[Arguments("""json_fill(lit([0,1,2,3,4,5,6,7,8,9,10,11]),/2?,,/10?,)""", "[0,1,3,4,5,6,7,8,9,11]")]
	[Arguments("""json_fill(lit({"a":1}),/nope?,)""", "#-1 PATH NOT FOUND: /nope")]
	[Arguments("""json_fill(lit({"ok?":"x"}),/ok??,)""", "{}")]
	// A member whose own name ends in ? is still named by it.
	[Arguments("""json_fill(lit({"ok?":"x"}),/ok?,)""", """{"ok?":""}""")]
	public async Task JsonFill(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task JsonFillFillsAStoredTemplate()
	{
		var attribute = TestIsolationHelpers.GenerateUniqueName("SCHEMA").ToUpperInvariant();
		await WebAppFactoryArg.CommandParser.CommandParse(MarkupText.Plain(
			$$"""&{{attribute}} me={"title":"","pages":[{"title":"","order":0}],"open":false}"""));

		var result = await Parser.EvaluateAsync(MarkupText.Plain(
			$"json_fill(v({attribute}),/title,Hello %n,/pages/0/title,First,/pages/0/order,1,/open,1)"));
		await Assert.That(result.ToPlainText()).IsEqualTo("""{"title":"Hello God","pages":[{"title":"First","order":1}],"open":true}""");
	}

	[Test]
	[Arguments("""lit({"a":"x \"y\"","b":2})""", "/a,one,/b,two", "x \"y\"|2")]
	[Arguments("""lit({"a":{"b":[1,"c"]}})""", "/a/b,one,/a/b/1,two", """[1,"c"]|c""")]
	[Arguments("""lit({"a":true,"b":false})""", "/a,one,/b,two", "true|false")]
	// Null and a place that is not there are both empty, and replace what the register held.
	[Arguments("""lit({"a":null})""", "/a,one,/nope/deeper,two", "|")]
	[Arguments("""lit({"a/b":1,"c~d":2})""", "/a~1b,one,/c~0d,two", "1|2")]
	[Arguments("""lit([5,6])""", "/1,one,/2,two", "6|")]
	[Arguments("""lit({"a":1})""", ",one,/a,two", """{"a":1}|1""")]
	// Stored text that looks like code is not evaluated.
	[Arguments("""lit({"a":"[add(1,2)] %#"})""", "/a,one,/a,two", "[add(1,2)] %#|[add(1,2)] %#")]
	[Arguments("not json", "/a,one,/b,two", "#-1 BAD ARGUMENT FORMAT TO json_get|")]
	[Arguments("""lit({"a":1})""", "a,one,/a,two", "#-1 PATH NOT FOUND: a|")]
	[Arguments("""lit({"a":1})""", "/a,one,/a,two words", "#-1 REGISTER NAME INVALID1|old")]
	public async Task JsonGetPutsEachValueInItsRegister(string json, string pairs, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(
			$"localize(setq(one,old,two,old)[json_get({json},{pairs})]%q<one>|%q<two>)"));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task JsonGetTakesPointerRegisterPairs()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("json_get(json(object,a,1),/a,one,/a)"));
		await Assert.That(result.ToPlainText()).IsEqualTo(string.Format(ErrorMessages.Returns.GotEvenArgs, "JSON_GET"));
	}

	[Test]
	[Arguments("""json_merge(lit({"a":1,"b":2}),lit({"c":3}))""", """{"a":1,"b":2,"c":3}""")]
	[Arguments("""json_merge(lit({"a":1,"b":2}),lit({"a":9}))""", """{"a":9,"b":2}""")]
	// A later object replaces an earlier one whole, and null is a value.
	[Arguments("""json_merge(lit({"a":{"x":1}}),lit({"a":{"y":2},"b":null}))""", """{"a":{"y":2},"b":null}""")]
	[Arguments("""json_merge(json_array(iter(a b,json(object,%i0,json(string,%i0)),,%r),%r))""", """{"a":"a","b":"b"}""")]
	[Arguments("""json_merge(lit({"a":1}),,lit([{"b":2},{"c":3}]))""", """{"a":1,"b":2,"c":3}""")]
	[Arguments("json_merge()", "{}")]
	[Arguments("json_merge(json_array())", "{}")]
	[Arguments("""json_merge(lit({"a":1}),5)""", "#-1 NOT AN OBJECT")]
	[Arguments("""json_merge(lit({"a":1}),null)""", "#-1 NOT AN OBJECT")]
	[Arguments("""json_merge(lit([1]))""", "#-1 NOT AN OBJECT")]
	[Arguments("""json_merge(lit({"a":1}),nope)""", "#-1 BAD ARGUMENT FORMAT TO json_merge")]
	[Arguments("""json_merge(lit({"a":1,"a":2}))""", "#-1 BAD ARGUMENT FORMAT TO json_merge")]
	public async Task JsonMerge(string str, string expected)
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain(str));
		await Assert.That(result.ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task JsonFillTakesPointerValuePairs()
	{
		var result = await Parser.EvaluateAsync(MarkupText.Plain("json_fill(json(object,a,1),/a,2,/a)"));
		await Assert.That(result.ToPlainText()).IsEqualTo(string.Format(ErrorMessages.Returns.GotEvenArgs, "JSON_FILL"));
	}

	[Test]
	[Category("NeedsSetup")]
	[Skip("Requires connection setup")]
	[Arguments("oob(me,Package.Name,{\\\"key\\\":\\\"test_oob_case1\\\"})", "1")]
	[Arguments("oob(me,Package.Name)", "1")]
	public async Task Test_Oob_SendsGmcpMessages(string function, string expected)
	{
		// This test requires proper GMCP connection setup
		// TODO: Implement connection mocking in test infrastructure

		var result = await Parser.EvaluateAsync(MarkupText.Plain(function));
		await Assert.That(result.ToString()).IsEqualTo(expected);
	}
}
