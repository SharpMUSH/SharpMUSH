using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using ZiggyCreatures.Caching.Fusion;

namespace SharpMUSH.Tests.Services;

/// <summary><c>@respond/cache</c>: which answers are kept, for how long, and that a kept one runs no softcode.</summary>
public class HttpResponseCacheTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private static readonly HttpHandlerResult Answer = new(200, "OK", "application/json", [("X-One", "1")], "[1]");

	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private static (HttpResponseCache Cache, Clock Time) NewCache()
	{
		var time = new Clock();
		return (new HttpResponseCache(new FusionCache(new FusionCacheOptions(),
			new MemoryCache(new MemoryCacheOptions { SizeLimit = HttpResponseCache.MaxBytes })), time), time);
	}

	[Test]
	public async Task AnAnswerIsKeptForItsSecondsAndItsAddress()
	{
		var (cache, time) = NewCache();
		cache.Keep(8, "GET", "/list?a=1", Answer, 30);

		await Assert.That(cache.Find(8, "get", "/list?a=1").Expect<HttpHandlerResult>()).IsEqualTo(Answer);
		await Assert.That(cache.Find(8, "GET", "/list?a=2") is NotFound).IsTrue();
		await Assert.That(cache.Find(9, "GET", "/list?a=1") is NotFound).IsTrue();
		await Assert.That(cache.Find(8, "POST", "/list?a=1") is NotFound).IsTrue();

		time.Now += TimeSpan.FromSeconds(29);
		await Assert.That(cache.Find(8, "GET", "/list?a=1") is HttpHandlerResult).IsTrue();
		time.Now += TimeSpan.FromSeconds(1);
		await Assert.That(cache.Find(8, "GET", "/list?a=1") is NotFound).IsTrue();
	}

	[Test]
	[Arguments("POST", 200, "[1]", 30)]
	[Arguments("GET", 404, "[1]", 30)]
	[Arguments("GET", 200, "\n#-1 FUNCTION INVOCATION LIMIT EXCEEDED", 30)]
	[Arguments("GET", 200, "[1]", 0)]
	public async Task TheseAnswersAreNotKept(string method, int status, string body, int seconds)
	{
		var (cache, _) = NewCache();
		cache.Keep(8, method, "/x", Answer with { Status = status, Body = body }, seconds);

		await Assert.That(cache.Find(8, method, "/x") is NotFound).IsTrue();
	}

	[Test]
	public async Task AnAnswerLargerThanAllTheMemoryIsNotKept()
	{
		var (cache, _) = NewCache();
		cache.Keep(8, "GET", "/big", Answer with { Body = new string('x', (int)(HttpResponseCache.MaxBytes / 2)) }, 30);

		await Assert.That(cache.Find(8, "GET", "/big") is NotFound).IsTrue();
	}

	private async Task<string> Evaluate(string code)
		=> (await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(code))).ToPlainText();

	[Test]
	[Arguments("@respond/cache 600;", true)]
	[Arguments("@respond/cache 0;", false)]
	[Arguments("", false)]
	public async Task ARouteThatAsksToBeKeptRunsOnce(string cacheCommand, bool kept)
	{
		var handler = await Evaluate($"create(HttpKept{Guid.NewGuid():N})");
		await Evaluate($"attrib_set({handler}/COUNT,0)");
		await Evaluate($"attrib_set({handler}/GET,lit({cacheCommand}&COUNT me=[inc(v(COUNT))];think run [v(COUNT)]))");
		var dispatcher = WebAppFactoryArg.Services.GetRequiredService<IHttpHandlerCommandDispatcher>();
		using var options = TestOptionsOverride.Scope(o => o with
		{
			Database = o.Database with { HttpHandler = (uint)DBRef.Parse(handler).Number, HttpRequestsPerSecond = 30 }
		});
		async Task<string> Get(string path) => (await dispatcher.DispatchAsync("GET", path, "", []).AsTask()
			.WaitAsync(TimeSpan.FromSeconds(10))).Expect<HttpHandlerResult>().Body.Trim().Split('\n')[^1];

		// Asked together: the later ones find the first one's answer when their turn on the queue comes.
		var together = await Task.WhenAll(Get("/a"), Get("/a"), Get("/a"));
		await Assert.That(together.Distinct().Count()).IsEqualTo(kept ? 1 : 3);
		await Assert.That(await Get("/a")).IsEqualTo(kept ? "run 1" : "run 4");
		await Assert.That(await Get("/a?page=2")).IsEqualTo(kept ? "run 2" : "run 5");
	}

	[Test]
	[Arguments("30", 30)]
	[Arguments("-1", 0)]
	[Arguments("86401", 0)]
	[Arguments("soon", 0)]
	public async Task TheSecondsAreCheckedAndSetOnTheResponse(string seconds, int expected)
	{
		var context = new HttpResponseContext();
		var parser = WebAppFactoryArg.CommandParser.Push(
			ParserState.RootFor(WebAppFactoryArg.ExecutorDBRef) with { HttpResponse = context });

		await parser.CommandListParse(MarkupText.Plain($"@respond/cache {seconds}"));

		await Assert.That(context.CacheSeconds).IsEqualTo(expected);
	}
}
