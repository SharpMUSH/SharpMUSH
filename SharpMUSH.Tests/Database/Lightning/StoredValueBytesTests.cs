using System.Text;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary>
/// Attribute values are read from the stored UTF-8 in one parse (<see cref="StoredMarkup.ReadUtf8"/>) and written as
/// UTF-8 without a string between (<see cref="LightningDatabase.AttributeValueJson"/>). Neither may change what a value
/// reads as or the bytes it is stored as: every case here is checked against the string path the store took before.
/// </summary>
public class StoredValueBytesTests
{
	/// <summary>What stores hold: values every released writer wrote, the forms older rows carry, and broken ones.</summary>
	public static IEnumerable<Func<byte[]>> Stored() =>
	[
		.. new[]
		{
			"""{"t":"plain text"}""", "{}", """{"t":""}""", """ {"t":"spaced"} """, "\n{\"t\":\"lines\"}\r\n",
			"""{"t":"Hello world!","p":[null,[{"k":"ansi","f":9}]],"r":[6,0,5,1,1,0]}""",
			"""{"t":"Go north","p":[null,[{"k":"ansi","f":14},{"k":"html","h":"send","a":"href=\"north\""}]],"r":[8,1]}""",
			"""{"t":"日本語 ünï ✓","p":[null,[{"k":"ansi","f":4}]],"r":[3,1,6,0]}""",
			"""{"t":"n","p":[null,[{"k":"neutral"}]],"r":[1,1]}""",
			"""{"t":"old","p":[null,[{"f":[31]}]],"r":[3,1]}""", """{"t":"old","p":[null,[{"f":[1,34],"g":[44]}]],"r":[3,1]}""",
			"""{"t":"old","p":[null,[{"f":"#ff000080"}]],"r":[3,1]}""", """{"t":"old","p":[null,[{"h":"b"}]],"r":[3,1]}""",
			"""{"t":"new","v":2,"x":[1]}""", """{"t":"one","v":1}""", """{"t":"unk","p":[null,[{"k":"mystery","q":1}]],"r":[3,1]}""",
			"""{"t":"a\"b\\c\u00e9\ud83d\ude00"}""", """{"\u0074":"escaped name"}""", """{"t":null}""", """{"t":5}""",
			"""{"t":"x","t":"y"}""", """{"t":"x"}x""", """{"t":"x"} {}""", """{"t":"x""", """{"t":"x",}""", "{",
			"[]", "\"str\"", "1", "null", "", " ", "not json", "{\"t\":\"\\ud800\"}",
		}.Select(json => (Func<byte[]>)(() => Encoding.UTF8.GetBytes(json))),
		// A byte-order mark, and bytes that are not UTF-8: the string path read these through replacement characters.
		() => [0xEF, 0xBB, 0xBF, .. "{\"t\":\"bom\"}"u8],
		() => [.. "{\"t\":\"bad "u8, 0xC3, 0x28, .. " byte\"}"u8],
		() => [.. "{\"t\":\"cut "u8, 0xE6, 0x97, .. "\"}"u8],
		() => [0xFF, .. "{\"t\":\"x\"}"u8],
	];

	[Test]
	[MethodDataSource(nameof(Stored))]
	public async Task ReadUtf8_ReadsAsTheStringPathDid(byte[] stored)
	{
		var before = Describe(() => StoredMarkup.Read(Keys.ReadStr(stored)));
		var after = Describe(() => StoredMarkup.ReadUtf8(stored));

		await Assert.That(after).IsEqualTo(before);
	}

	[Test]
	public async Task ReadUtf8_EveryGeneratedValue_ReadsAsTheStringPathDid()
	{
		foreach (var stored in Values().Select(value => Keys.Str(MarkupTextSerializer.Serialize(value))))
		{
			await Assert.That(Describe(() => StoredMarkup.ReadUtf8(stored))).IsEqualTo(Describe(() => StoredMarkup.Read(Keys.ReadStr(stored))));
		}
	}

	[Test]
	public async Task AttributeValueJson_WritesTheBytesTheStringPathDid()
	{
		foreach (var value in Values())
		{
			await Assert.That(Convert.ToHexString(LightningDatabase.AttributeValueJson(value)))
				.IsEqualTo(Convert.ToHexString(Keys.Str(MarkupTextSerializer.Serialize(value))));
		}
	}

	[Test]
	public async Task AttributeValueJson_AfterAValueLargerThanTheKeptBuffer_WritesTheNextOneWhole()
	{
		var large = MString.Plain(new string('x', 100_000));
		var small = MarkupText.Wrap(AnsiMarkup.Create(bold: true), "small");

		await Assert.That(Convert.ToHexString(LightningDatabase.AttributeValueJson(large)))
			.IsEqualTo(Convert.ToHexString(Keys.Str(MarkupTextSerializer.Serialize(large))));
		await Assert.That(Encoding.UTF8.GetString(LightningDatabase.AttributeValueJson(small)))
			.IsEqualTo("""{"t":"small","p":[null,[{"k":"ansi","bo":1}]],"r":[5,1]}""");
	}

	/// <summary>Plain, escaped, non-ASCII, coloured, linked and long values, from a fixed seed.</summary>
	private static IEnumerable<MString> Values()
	{
		var random = new Random(20261206);
		string[] words = ["say", "\"quoted\"", "back\\slash", "tab\there", "line\nbreak", "日本語", "ünï", "✓", "😀", "<b>", "&amp;",
			"[u(me/fn,%0)]", "%r", "\u0001", "#1234", "", "  "];
		for (var i = 0; i < 2000; i++)
		{
			var parts = new List<MString>();
			var count = random.Next(1, 40);
			for (var j = 0; j < count; j++)
			{
				var word = words[random.Next(words.Length)] + (j < count - 1 ? " " : "");
				parts.Add(random.Next(5) switch
				{
					0 => MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Xterm((byte)random.Next(256)), bold: random.Next(2) == 0), word),
					1 when random.Next(4) == 0 => MarkupText.Wrap(AnsiMarkup.Create(linkUrl: $"look {j}", linkKind: LinkKind.Command), word),
					_ => MString.Plain(word)
				});
			}
			yield return MarkupText.Concat(parts);
		}
		yield return MString.Empty;
		yield return MString.Plain(new string('y', 70_000));
	}

	/// <summary>Everything a reader of a <see cref="StoredMarkup"/> can see, or what reading it threw.</summary>
	private static string Describe(Func<StoredMarkup> read)
	{
		try
		{
			var stored = read();
			return string.Join(" | ", MarkupTextSerializer.Serialize(stored.Value), stored.Value.ToPlainText(), stored.Serialized,
				stored.Status, stored.CanRewrite, string.Join(" / ", stored.Diagnostics));
		}
		// The store's callers catch JsonException, so its subclasses (the reader's own, for a payload that stops partway)
		// are one outcome to them.
		catch (System.Text.Json.JsonException)
		{
			return "throws JsonException";
		}
		catch (Exception exception)
		{
			return "throws " + exception.GetType().Name;
		}
	}
}
