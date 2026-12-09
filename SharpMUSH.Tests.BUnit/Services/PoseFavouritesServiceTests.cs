using System.Net;
using NSubstitute;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// A game without the highlights package answers its scene route 404. The portal asks once per page load, not
/// once per scene it shows.
/// </summary>
public class PoseFavouritesServiceTests
{
	private sealed class CountingHandler(HttpStatusCode status, string body) : HttpMessageHandler
	{
		public int Requests;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref Requests);
			return Task.FromResult(new HttpResponseMessage(status)
			{
				Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
			});
		}
	}

	private static PoseFavouritesService Service(CountingHandler handler)
	{
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(_ => new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://localhost/") });
		return new PoseFavouritesService(factory);
	}

	[Test]
	public async Task WithoutThePackage_OnlyTheFirstSceneAsks()
	{
		var handler = new CountingHandler(HttpStatusCode.NotFound, "");
		var service = Service(handler);

		var first = await service.LoadAsync("2");
		var second = await service.LoadAsync("3");

		await Assert.That(first is ApiFailure { Kind: ApiFailureKind.NotFound }).IsTrue();
		await Assert.That(second is ApiFailure { Kind: ApiFailureKind.NotFound }).IsTrue();
		await Assert.That(handler.Requests).IsEqualTo(1);
	}

	[Test]
	public async Task WithThePackage_EverySceneAsks()
	{
		var handler = new CountingHandler(HttpStatusCode.OK, """{"may":true,"own":false,"favourites":["P1"]}""");
		var service = Service(handler);

		var first = await service.LoadAsync("2");
		await service.LoadAsync("3");

		await Assert.That(first is PoseFavouritesService.SceneFavourites { May: true }).IsTrue();
		await Assert.That(handler.Requests).IsEqualTo(2);
	}
}
