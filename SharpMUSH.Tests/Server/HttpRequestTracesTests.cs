using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Hubs;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Server;

/// <summary>
/// The softcode trace of an HTTP request a portal application made while its traffic was logged is kept for the
/// character it was taken for, read once, and gone after two minutes.
/// </summary>
public class HttpRequestTracesTests
{
	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private static readonly DBRef Viewer = new(42, 1000);

	private static DebugTraceLog LogOf(params string[] lines)
	{
		var log = new DebugTraceLog();
		foreach (var line in lines) log.Add(MarkupText.Plain(line));
		return log;
	}

	[Test]
	public async Task ATraceIsReadOnceByItsViewer()
	{
		var traces = new HttpRequestTraces(new Clock());
		var id = traces.Keep(Viewer, LogOf("#5! [add(1,2)] => 3"));

		await Assert.That(traces.Take(id, Viewer)?.Lines).IsEquivalentTo(["#5! [add(1,2)] => 3"]);
		await Assert.That(traces.Take(id, Viewer)).IsNull();
	}

	[Test]
	public async Task AnotherCharacterCannotReadIt()
	{
		var traces = new HttpRequestTraces(new Clock());
		var id = traces.Keep(Viewer, LogOf("line"));

		await Assert.That(traces.Take(id, new DBRef(43, 1000))).IsNull();
		await Assert.That(traces.Take(id, new DBRef(42, 999))).IsNull();
		// Refused askers leave it for its viewer.
		await Assert.That(traces.Take(id, Viewer)).IsNotNull();
	}

	[Test]
	public async Task ATraceExpiresUnread()
	{
		var clock = new Clock();
		var traces = new HttpRequestTraces(clock);
		var id = traces.Keep(Viewer, LogOf("line"));

		clock.Now += HttpRequestTraces.Lifetime;

		await Assert.That(traces.Take(id, Viewer)).IsNull();
	}

	[Test]
	public async Task TheOldestTraceGoesWhenFull()
	{
		var clock = new Clock();
		var traces = new HttpRequestTraces(clock);
		var first = traces.Keep(Viewer, LogOf("first"));
		for (var i = 1; i < HttpRequestTraces.Capacity; i++)
		{
			clock.Now += TimeSpan.FromMilliseconds(1);
			traces.Keep(Viewer, LogOf("more"));
		}

		clock.Now += TimeSpan.FromMilliseconds(1);
		var last = traces.Keep(Viewer, LogOf("last"));

		await Assert.That(traces.Take(first, Viewer)).IsNull();
		await Assert.That(traces.Take(last, Viewer)?.Lines).IsEquivalentTo(["last"]);
	}

	[Test]
	public async Task TheLogStopsAtItsLimitAndSaysSo()
	{
		var log = new DebugTraceLog();
		for (var i = 0; i < DebugTraceLog.MaxLines + 5; i++) log.Add(MarkupText.Plain("x"));

		await Assert.That(log.Lines.Count).IsEqualTo(DebugTraceLog.MaxLines);
		await Assert.That(log.Truncated).IsTrue();
	}

	[Test]
	public async Task TheLogKeepsHowMuchOfEachLineIsItsOutput()
	{
		var log = new DebugTraceLog();
		log.Add(MarkupText.Plain("#5! [add(1,2)] :"));
		log.Add(MarkupText.Plain("#5! [add(1,2)] => 3"), 1);
		log.Add(MarkupText.Plain("ab"), 9);

		await Assert.That(log.Outputs).IsEquivalentTo([0, 1, 2]);
	}

	[Test]
	public async Task TheControllerAnswersOnlyTheSessionsCharacter()
	{
		var traces = new HttpRequestTraces(new Clock());
		var id = traces.Keep(Viewer, LogOf("seen"));

		var stranger = Controller(traces, "#43:1000");
		await Assert.That(stranger.Get(id).Result).IsTypeOf<NotFoundResult>();

		var owner = Controller(traces, "#42:1000");
		var answer = owner.Get(id).Value;
		await Assert.That(answer?.Lines).IsEquivalentTo(["seen"]);
		await Assert.That(answer?.Outputs).IsEquivalentTo([0]);
		await Assert.That(answer?.Truncated).IsFalse();
	}

	private static HttpTracesController Controller(HttpRequestTraces traces, string character) => new(traces)
	{
		ControllerContext = new ControllerContext
		{
			HttpContext = new DefaultHttpContext
			{
				User = new ClaimsPrincipal(new ClaimsIdentity(
					[new Claim(GameHub.CharacterDbrefClaim, character)], AccountSessionAuthenticationHandler.SchemeName))
			}
		}
	};
}
