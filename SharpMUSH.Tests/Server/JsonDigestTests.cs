using System.Security.Cryptography;
using System.Text.Json;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Server;

public class JsonDigestTests
{
	[Test]
	public async Task IsTheSha256OfTheWholeJson()
	{
		var value = new { Name = "tiles", Pictures = Enumerable.Range(0, 40).Select(i => RandomNumberGenerator.GetBytes(10_000 + i)).ToArray() };
		await Assert.That(JsonDigest.Of(value))
			.IsEqualTo(Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value))));
	}
}
