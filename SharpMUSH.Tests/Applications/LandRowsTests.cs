using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>Tests that land written as rows of text is the same after reading it again.</summary>
public class LandRowsTests
{
	[Test]
	public async Task LandOfAnyShapeIsTheSameAfterWritingAndReading()
	{
		var types = Enumerable.Range(0, 60).Select(number => $"grass{number}").ToArray();
		var land = Enumerable.Range(0, 900).Where(at => at % 7 != 3).ToDictionary(at => (at % 30 - 15, at / 30 - 40), at => at % 11 == 0 ? null : types[at / 5 % 60]);
		var (x, y, text) = LandRows.Write(land);
		var read = LandRows.Read(text, 1000, type => type.StartsWith("grass", StringComparison.Ordinal)).Expect<LandRows>().Places.ToDictionary(place => (x + place.Right, y - place.Down), place => place.Type);
		await Assert.That((x, y)).IsEqualTo((-15, -11));
		await Assert.That(read.Count).IsEqualTo(land.Count);
		await Assert.That(land.All(place => read[place.Key] == place.Value)).IsTrue();
	}

	[Test]
	public async Task HundredsOfValuesEachGetALetterThatCanBeRead()
	{
		var heights = Enumerable.Range(0, 1200).ToDictionary(at => (at, 0), at => (string?)at.ToString());
		var read = LandRows.Read(LandRows.Write(heights).Text, 1200, _ => true).Expect<LandRows>();
		await Assert.That(read.Places.All(place => heights[(place.Right, 0)] == place.Type)).IsTrue();
		await Assert.That(read.Places.Count).IsEqualTo(1200);
	}

	[Test]
	[Arguments("g")]
	[Arguments("|g")]
	[Arguments("3:grass|g")]
	[Arguments("g|g")]
	[Arguments("g:grass|3x")]
	[Arguments("g:grass g:sand|g")]
	[Arguments("g:grass|99999999999999g")]
	[Arguments("g:grass|60g/60g")]
	[Arguments("g:grass|g|g")]
	public async Task WrongRowsAreRefused(string text) => await Assert.That(LandRows.Read(text, 100, _ => true) is Error<string>).IsTrue();
}
