using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>
/// A notification sound chosen from an installed sound pack plays the pack's file; one the game no longer has plays
/// the kind's usual sound, and nothing is fetched for a pack sound the player did not choose.
/// </summary>
public class SoundPackCatalogTests : IDisposable
{
	private const string Packs = """
		{"packs":[{"id":"rain","name":"Rain","package":"rain-sounds","sounds":[
			{"id":"thunder","name":"Thunder","address":"/api/wiki-assets/a1/thunder.ogg"},
			{"id":"drip","name":"Drip","address":"/api/wiki-assets/a2/drip.mp3"}]}]}
		""";

	private sealed class Handler : HttpMessageHandler
	{
		public int Requests;
		public int Failures;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref Requests);
			if (Failures > 0 && Interlocked.Decrement(ref Failures) >= 0)
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
			return Task.FromResult(request.RequestUri?.AbsolutePath == "/api/sound-packs"
				? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Packs, Encoding.UTF8, "application/json") }
				: new HttpResponseMessage(HttpStatusCode.NotFound));
		}
	}

	private readonly List<HttpClient> _clients = [];

	public void Dispose()
	{
		foreach (var client in _clients) client.Dispose();
	}

	private (SoundPackCatalog Catalog, Handler Handler) Build()
	{
		var handler = new Handler();
		var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") };
		_clients.Add(http);
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(http);
		return (new SoundPackCatalog(factory, NullLogger<SoundPackCatalog>.Instance), handler);
	}

	[Test]
	public async Task A_failed_read_is_tried_again_and_a_good_one_is_kept()
	{
		var (catalog, handler) = Build();
		handler.Failures = 1;

		await catalog.LoadAsync();
		await Assert.That(catalog.Packs).IsEmpty();

		await catalog.LoadAsync();
		await catalog.LoadAsync();

		await Assert.That(catalog.Packs.Count).IsEqualTo(1);
		await Assert.That(handler.Requests).IsEqualTo(2).Because("the failed read is read again once, then the answer is kept");
	}

	[Test]
	public async Task A_pack_sound_plays_its_file_and_a_built_in_sound_its_name()
	{
		var (catalog, _) = Build();
		await catalog.LoadAsync();

		await Assert.That(catalog.Playable("rain/thunder", "Chime")).IsEqualTo("/api/wiki-assets/a1/thunder.ogg");
		await Assert.That(catalog.Playable("Bell", "Chime")).IsEqualTo("Bell");
		await Assert.That(catalog.Playable(SoundChoice.None, "Chime")).IsNull();
	}

	[Test]
	public async Task A_pack_sound_the_game_no_longer_has_plays_the_usual_sound()
	{
		var (catalog, _) = Build();
		await catalog.LoadAsync();

		await Assert.That(catalog.Playable("rain/hail", "Chime")).IsEqualTo("Chime");
		await Assert.That(catalog.Playable("snow/flake", "Ping")).IsEqualTo("Ping");
		await Assert.That(catalog.Playable("snow/flake", SoundChoice.None)).IsNull();
	}

	[Test]
	public async Task The_packs_are_read_once()
	{
		var (catalog, handler) = Build();

		await Task.WhenAll(catalog.LoadAsync(), catalog.LoadAsync());
		await catalog.LoadAsync();

		await Assert.That(handler.Requests).IsEqualTo(1);
		await Assert.That(catalog.Packs.Count).IsEqualTo(1);
		await Assert.That(catalog.Packs[0].Sounds.Select(s => s.Name).ToArray()).IsEquivalentTo(["Thunder", "Drip"]);
	}
}
