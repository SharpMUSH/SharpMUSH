using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Tests.Database;

/// <summary>How ids and places are written (<see cref="IdText"/>).</summary>
public class IdTextTests
{
	[Test]
	[Arguments("5", "5")]
	[Arguments("3 1 2", "1:3")]
	[Arguments("  1:5  4:9 11 ", "1:9 11")]
	[Arguments(":5", "0:5")]
	[Arguments("9223372036854775800:", "9223372036854775800:9223372036854775807")]
	[Arguments("5: 1", "1 5:9223372036854775807")]
	[Arguments("70~5", "65:75")]
	[Arguments("3~5", "0:8")]
	[Arguments("70/37/0", "70/37/0")]
	[Arguments("-5:5/-3/0~1", "-5:5/-3/-1:1")]
	[Arguments("1048575~3/0/0", "1048572:1048575/0/0")]
	[Arguments("1/2 5 1/2", "5 1/2")]
	[Arguments("", "")]
	public async Task Ids_AreReadAndWrittenBack(string text, string expected)
		=> await Assert.That(IdText.Format(IdText.Parse(text).Expect<IdSelection>().Boxes)).IsEqualTo(expected);

	[Test]
	[Arguments("5:1")]
	[Arguments("-1")]
	[Arguments("abc")]
	[Arguments("1.5")]
	[Arguments("1:2:3")]
	[Arguments("~5")]
	[Arguments("5~")]
	[Arguments("5~-1")]
	[Arguments("1//2")]
	[Arguments("1/2/3/4/5/6/7")]
	[Arguments("2000000/0/0")]
	[Arguments("9223372036854775808")]
	[Arguments("1 2 x")]
	public async Task AnythingElse_IsRefused(string text)
		=> await Assert.That(IdText.Parse(text).Expect<Error<string>>().Value).IsEqualTo(IdText.InvalidIds);

	[Test]
	public async Task All_IsEveryIdAndEveryPlace()
		=> await Assert.That(IdText.Parse("5 ALL").Expect<IdSelection>().Every).IsTrue();
}
