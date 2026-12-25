using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Tests.Applications;

/// <summary>What a package's attribute in the slot <c>engine/map-mark</c> may give.</summary>
public class MapMarkTests
{
	private static IReadOnlyList<(int Room, MapMarkDto Mark)> Read(string text) =>
		MapMarkService.Read(text, "tides").Expect<IReadOnlyList<(int Room, MapMarkDto Mark)>>();

	[Test]
	public async Task OneSignOrAListOfThemIsRead()
	{
		await Assert.That(Read("""{"room":"#10:5","label":" High tide ","icon":"anchor","tone":"info","link":"/scenes/4"}""")).IsEquivalentTo(
			[(10, new MapMarkDto("High tide") { Icon = "anchor", Tone = "info", Link = "/scenes/4", Package = "tides" })]);
		await Assert.That(Read("""[{"room":"#10","label":"One"},{"room":"#11","label":"Two"}]""").Select(sign => sign.Room)).IsEquivalentTo([10, 11]);
		await Assert.That(Read("[]")).IsEmpty();
	}

	[Test]
	public async Task WhatIsNoSignIsLeftOut()
	{
		await Assert.That(Read("""[{"room":"10","label":"x"},{"room":"#-1","label":"x"},{"label":"x"},{"room":"#10"},{"room":"#10","label":" "},7,null]""")).IsEmpty();
		await Assert.That(MapMarkService.Read("#-1 NO TIDE", "tides") is Error<string>).IsTrue();
		await Assert.That(MapMarkService.Read("""{"room":"#1","room":"#2","label":"x"}""", "tides") is Error<string>).IsTrue();
	}

	[Test]
	[Arguments("https://example.com/")]
	[Arguments("//example.com/")]
	[Arguments("/\\\\example.com")]
	[Arguments("javascript:alert(1)")]
	[Arguments("scenes/4")]
	public async Task ASignLinksOnlyIntoThePortal(string link) =>
		await Assert.That(Read($$"""{"room":"#10","label":"Tide","link":"{{link}}"}""").Single().Mark.Link).IsNull();

	[Test]
	public async Task ThereIsAMostOfThem()
	{
		var many = $"[{string.Join(',', Enumerable.Range(1, MapMarkService.MaxMarks + 5).Select(room => $$"""{"room":"#{{room}}","label":"{{new string('x', 100)}}"}"""))}]";

		var read = Read(many);

		await Assert.That(read.Count).IsEqualTo(MapMarkService.MaxMarks);
		await Assert.That(read[0].Mark.Label.Length).IsEqualTo(MapMarkDto.MaxLabel);
	}
}
