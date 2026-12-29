using Bunit;
using NSubstitute;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Tests.BUnit.Pages;
using System.Net;
using System.Text.Json;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>What the World map read before a browser reload: shown at once, checked with the game, and never another character's.</summary>
public class KeptMapsTests : TrackingBunitContext
{
	private const string Address = "api/maps/50";
	private readonly IAccountAuthState _auth = Substitute.For<IAccountAuthState>();
	private readonly List<string> _asked = [];
	private readonly TaskCompletionSource _firstAsked = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private TaskCompletionSource<HttpResponseMessage> _answer = new();
	private int _changed;

	private static MapDto Old => WorldMapApiHandler.HarbourMap;
	private static MapDto New => WorldMapApiHandler.HarbourMap with { Here = "#11" };
	private static string Text(MapDto map) => JsonSerializer.Serialize(map, JsonSerializerOptions.Web);

	private sealed class Handler(Func<string, Task<HttpResponseMessage>> answer) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request.RequestUri!.PathAndQuery.TrimStart('/'));
	}

	/// <summary>A page that was just loaded, in a tab that kept <paramref name="kept"/> for whoever asks.</summary>
	private WorldMapService Loaded(string? kept)
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		JSInterop.Setup<string?>("SharpMUSH.mapKept", _ => true).SetResult(kept);
		Play(5);
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(Track(new HttpClient(new Handler(path =>
		{
			_asked.Add(path);
			_firstAsked.TrySetResult();
			return _answer.Task;
		}))
		{ BaseAddress = new Uri("https://localhost:8081/") }));
		var maps = new WorldMapService(factory, new StubServerInfoService(false, features: [GameFeatures.WorldMap]), new KeptMaps(JSInterop.JSRuntime, _auth));
		maps.Changed += () => _changed++;
		return maps;
	}

	private void Play(int character) => _auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(character, 100, "Sailor", ""));

	private void Answer(MapDto map) => Answer(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Text(map)) });

	private void Answer(HttpResponseMessage response) => _answer.SetResult(response);

	private IReadOnlyList<IReadOnlyList<object?>> Keeps => [.. JSInterop.Invocations["SharpMUSH.mapKeep"].Select(one => one.Arguments)];

	[Test]
	public async Task AKeptMapIsShownBeforeTheGameAnswers()
	{
		var maps = Loaded(Text(Old));

		var shown = (await maps.GetAsync(50, keep: true)).Expect<MapDto>();

		await Assert.That(shown.Here).IsEqualTo("#10");
		// The question goes out just after the kept map is handed over, and nothing has answered it yet.
		await _firstAsked.Task.WaitAsync(TimeSpan.FromSeconds(30));
		await Assert.That(_asked).IsEquivalentTo([Address]);
		Answer(Old);
		await maps.CheckedAsync();
		await Assert.That(_changed).IsEqualTo(0);
	}

	[Test]
	public async Task AMapThatChangedIsKeptAnewAndReadAgain()
	{
		var maps = Loaded(Text(Old));
		await maps.GetAsync(50, keep: true);

		Answer(New);
		await maps.CheckedAsync();

		await Assert.That(_changed).IsEqualTo(1);
		await Assert.That(Keeps.Single()[2]).IsEqualTo(Text(New));
		_answer = new();
		Answer(New);
		await Assert.That((await maps.GetAsync(50, keep: true)).Expect<MapDto>().Here).IsEqualTo("#11").Because("only the first read after the page was loaded may be a kept one");
	}

	[Test]
	[Arguments(HttpStatusCode.NotFound, 1)]
	[Arguments(HttpStatusCode.Forbidden, 1)]
	[Arguments(HttpStatusCode.InternalServerError, 0)]
	public async Task AMapTheCharacterMayNoLongerSeeIsDropped(HttpStatusCode status, int changed)
	{
		var maps = Loaded(Text(Old));
		await maps.GetAsync(50, keep: true);

		Answer(new HttpResponseMessage(status));
		await maps.CheckedAsync();

		await Assert.That(_changed).IsEqualTo(changed);
		await Assert.That(Keeps.Count(keep => keep[2] is null)).IsEqualTo(changed).Because("a server in trouble says nothing about the map");
	}

	[Test]
	public async Task EachCharacterReadsAndKeepsUnderTheirOwnName()
	{
		var maps = Loaded(null);
		Answer(Old);
		await maps.GetAsync(50, keep: true);
		Play(6);
		_answer = new();
		Answer(Old);
		await maps.GetAsync(50, keep: true);

		var owners = Keeps.Select(keep => (string)keep[0]!).ToList();
		await Assert.That(owners[0]).EndsWith("/#5:100");
		await Assert.That(owners[1]).EndsWith("/#6:100");
		await Assert.That(JSInterop.Invocations["SharpMUSH.mapKept"].Select(one => one.Arguments[0])).IsEquivalentTo(owners);
	}

	[Test]
	public async Task AnAnswerThatComesAfterThePlayerChangedCharacterIsNotKept()
	{
		var maps = Loaded(null);
		var read = maps.GetAsync(50, keep: true);
		Play(6);
		Answer(Old);
		await read;

		await Assert.That(Keeps).IsEmpty();
	}

	[Test]
	public async Task AKeptTextThatCannotBeReadIsAskedForAgain()
	{
		var maps = Loaded("{\"map\":");
		Answer(Old);

		await Assert.That((await maps.GetAsync(50, keep: true)).Expect<MapDto>().Here).IsEqualTo("#10");
		await Assert.That(_changed).IsEqualTo(0);
	}

	[Test]
	public async Task AReadThatIsNotToBeKeptAlwaysAsksTheGame()
	{
		var maps = Loaded(Text(Old));
		Answer(New);

		await Assert.That((await maps.GetAsync(50)).Expect<MapDto>().Here).IsEqualTo("#11");
		await Assert.That(JSInterop.Invocations["SharpMUSH.mapKept"]).IsEmpty();
		await Assert.That(Keeps).IsEmpty();
	}

	[Test]
	public async Task LoggingOutDropsEverythingKept()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;

		await new KeptMapsForgetter(JSInterop.JSRuntime).OnAccountSessionEndingAsync();

		JSInterop.VerifyInvoke("SharpMUSH.mapForget");
	}
}
