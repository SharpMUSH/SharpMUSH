using System.Buffers.Binary;
using System.Text;
using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Tests.Server.Listings;

public class MudModeTests
{
	[Test]
	public async Task WritesArraysMappingsAndEscapedStrings()
	{
		var text = MudMode.Write(new List<object?>
		{
			"say \"hi\"\n", 5L, null, new Dictionary<string, object?> { ["who"] = 1 }, true
		});

		await Assert.That(text).IsEqualTo("({\"say \\\"hi\\\"\\n\",5,0,([\"who\":1,]),1,})");
	}

	[Test]
	public async Task ReadsWhatItWrites()
	{
		var value = MudMode.Read(MudMode.Write(new List<object?> { "a\\b", -3L, 2.5, new List<object?> { "x" } }));

		await Assert.That(value).IsTypeOf<List<object?>>();
		var items = (List<object?>)value!;
		await Assert.That(items[0]).IsEqualTo("a\\b");
		await Assert.That(items[1]).IsEqualTo(-3L);
		await Assert.That(items[2]).IsEqualTo(2.5);
		await Assert.That(((List<object?>)items[3]!)[0]).IsEqualTo("x");
	}

	[Test]
	public async Task ReadsRouterSpacingAndATrailingNul()
	{
		var value = MudMode.Read("({ \"mudlist\", 5, ([ \"A\" : ({ -1, }), ]), })\0");

		var items = (List<object?>)value!;
		await Assert.That(items[0]).IsEqualTo("mudlist");
		await Assert.That(((Dictionary<object, object?>)items[2]!)["A"]).IsTypeOf<List<object?>>();
	}

	[Test]
	[Arguments("({ \"open\"")]
	[Arguments("\"unterminated")]
	[Arguments("({ 1 2 })")]
	[Arguments("1 2")]
	public async Task RefusesTextThatIsNotOneValue(string text)
	{
		await Assert.That(MudMode.Read(text)).IsNull();
	}

	[Test]
	public async Task FramesWithABigEndianLengthThatCountsTheNul()
	{
		var bytes = MudMode.Frame("ab");

		await Assert.That(BinaryPrimitives.ReadInt32BigEndian(bytes)).IsEqualTo(5);
		await Assert.That(Encoding.UTF8.GetString(bytes, 4, 4)).IsEqualTo("\"ab\"");
		await Assert.That(bytes[^1]).IsEqualTo((byte)0);
	}

	[Test]
	public async Task ReadsFramedPacketsOneAfterAnother()
	{
		using var stream = new MemoryStream([.. MudMode.Frame(1L), .. MudMode.Frame("two")]);

		await Assert.That(await MudMode.ReadPacketAsync(stream, CancellationToken.None)).IsEqualTo(1L);
		await Assert.That(await MudMode.ReadPacketAsync(stream, CancellationToken.None)).IsEqualTo("two");
		await Assert.That(await MudMode.ReadPacketAsync(stream, CancellationToken.None)).IsNull();
	}

	[Test]
	public async Task RefusesALengthOutOfBounds()
	{
		var header = new byte[4];
		BinaryPrimitives.WriteInt32BigEndian(header, MudMode.MaxPacketBytes + 1);
		using var stream = new MemoryStream(header);

		await Assert.That(async () => await MudMode.ReadPacketAsync(stream, CancellationToken.None))
			.Throws<InvalidDataException>();
	}

	[Test]
	public async Task RefusesNestingDeeperThanTheLimit()
	{
		var within = string.Concat(Enumerable.Repeat("({", MudMode.MaxDepth)) + string.Concat(Enumerable.Repeat("})", MudMode.MaxDepth));
		var beyond = string.Concat(Enumerable.Repeat("({", 100_000)) + string.Concat(Enumerable.Repeat("})", 100_000));

		await Assert.That(MudMode.Read(within)).IsNotNull();
		await Assert.That(MudMode.Read(beyond)).IsNull();
	}
}
