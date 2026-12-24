using SharpMUSH.Database.Lightning.Store;

namespace SharpMUSH.Tests.Database.Lightning;

/// <summary><see cref="IdBlock"/>'s stored forms: each block takes its shortest one, and reads back the same.</summary>
public class IdBlockTests
{
	private static (int Bytes, bool Same) RoundTrip(IEnumerable<int> places)
	{
		var block = new IdBlock();
		foreach (var place in places) block.FillPlaces(place, place);
		var stored = block.Encode(new byte[IdBlock.MaxStored]);
		var read = IdBlock.Decode(stored);
		var same = Enumerable.Range(0, IdBlock.Ids).All(place => read.Has(place) == block.Has(place));
		return (stored.Length, same);
	}

	[Test]
	public async Task EachBlock_TakesItsShortestForm()
	{
		await Assert.That(RoundTrip(Enumerable.Range(0, 1024))).IsEqualTo((1, true)).Because("a full block is its tag alone");
		await Assert.That(RoundTrip([1, 2, 4, 5])).IsEqualTo((9, true)).Because("two runs are as long as four ids");
		await Assert.That(RoundTrip([1023])).IsEqualTo((3, true));
		await Assert.That(RoundTrip(Enumerable.Range(0, 1023))).IsEqualTo((5, true));
		await Assert.That(RoundTrip(Enumerable.Range(0, 512).Select(i => i * 2))).IsEqualTo((IdBlock.MaxStored, true));
	}

	[Test]
	public async Task RandomBlocks_ReadBackTheSame()
	{
		var random = new Random(7);
		for (var i = 0; i < 500; i++)
		{
			var share = random.NextDouble();
			var places = Enumerable.Range(0, 1024).Where(_ => random.NextDouble() < share).DefaultIfEmpty(3).ToList();
			var (bytes, same) = RoundTrip(places);
			await Assert.That(same).IsTrue();
			await Assert.That(bytes).IsLessThanOrEqualTo(IdBlock.MaxStored);
		}
	}
}
