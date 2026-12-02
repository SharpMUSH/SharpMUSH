using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Applications;
using SharpMUSH.Client.Services.Play;
using SharpMUSH.Library.Models.Portal.Play;

namespace SharpMUSH.Tests.Client.Applications;

/// <summary>
/// An application's traffic goes to this browser's console only while the browser logs that application: its HTTP
/// requests with the softcode trace the server took of each, and what became of each play package it could hear.
/// </summary>
public class ApplicationTrafficTests
{
	/// <summary>A console that logs the applications named, and keeps what is written.</summary>
	private sealed class RecordingConsole(params string[] logged) : IAppTrafficConsole
	{
		public HashSet<string> Logged { get; } = [.. logged];
		public List<AppTrafficEntry> Written { get; } = [];
		public bool IsOn(string app) => Logged.Contains(app);
		public void Set(string app, bool on) { if (on) Logged.Add(app); else Logged.Remove(app); }
		public void Write(AppTrafficEntry entry) { lock (Written) Written.Add(entry); }
		public event Action? Changed { add { } remove { } }
	}

	/// <summary>The server: answers each request, and records the requests it was sent.</summary>
	private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
	{
		public List<HttpRequestMessage> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add(request);
			return Task.FromResult(answer(request));
		}
	}

	private static HttpResponseMessage Json(string body, string? traceId = null)
	{
		var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
		if (traceId is not null) response.Headers.Add(ApplicationTrafficHandler.TraceHeader, traceId);
		return response;
	}

	private static HttpClient Client(IAppTrafficConsole console, Server server) =>
		new(new ApplicationTrafficHandler(console) { InnerHandler = server }) { BaseAddress = new Uri("https://game.test/") };

	private static async Task<AppTrafficEntry> WrittenAsync(RecordingConsole console)
	{
		await Assert.That(() => console.Written.Count).WaitsFor(count => count.IsGreaterThan(0),
			timeout: TimeSpan.FromSeconds(5), pollingInterval: TimeSpan.FromMilliseconds(10));
		return console.Written.Single();
	}

	[Test]
	public async Task ASoftcodeRequestIsLoggedWithItsTrace()
	{
		var console = new RecordingConsole("chargen");
		var server = new Server(request => request.RequestUri!.AbsolutePath.StartsWith("/api/http-traces/abc")
			? Json("""{"lines":["#5! [add(1,2)] => 3"],"outputs":[1],"truncated":false}""")
			: Json("""{"ok":true}""", traceId: "abc"));
		using var http = Client(console, server);

		using (ApplicationTraffic.Enter(ApplicationTraffic.For("chargen")))
		{
			using var body = new StringContent("""{"strength":3}""");
			using var response = await http.PostAsync("/http/chargen/roll", body);
			// The application still reads the whole answer.
			await Assert.That(await response.Content.ReadAsStringAsync()).IsEqualTo("""{"ok":true}""");
		}

		var entry = await WrittenAsync(console);
		await Assert.That(entry.App).IsEqualTo("chargen");
		await Assert.That(entry.Title).StartsWith("POST /http/chargen/roll · 200 · ");
		await Assert.That(entry.Sent).IsEqualTo("""{"strength":3}""");
		await Assert.That(entry.Received).IsEqualTo("""{"ok":true}""");
		await Assert.That(entry.Trace).IsEquivalentTo(["#5! [add(1,2)] => 3"]);
		await Assert.That(entry.TraceOutputs).IsEquivalentTo([1]);
		await Assert.That(server.Requests[0].Headers.Contains(ApplicationTrafficHandler.TraceHeader)).IsTrue();
	}

	[Test]
	public async Task NothingIsLoggedOrAskedForAnApplicationThisBrowserDoesNotLog()
	{
		var console = new RecordingConsole("other");
		var server = new Server(_ => Json("{}"));
		using var http = Client(console, server);

		using (ApplicationTraffic.Enter(ApplicationTraffic.For("chargen")))
			(await http.GetAsync("/http/chargen/schema")).Dispose();
		(await http.GetAsync("/http/unattributed")).Dispose();

		await Assert.That(console.Written).IsEmpty();
		await Assert.That(server.Requests.Any(request => request.Headers.Contains(ApplicationTrafficHandler.TraceHeader))).IsFalse();
	}

	[Test]
	public async Task AnEmptyTraceSaysWhy()
	{
		var console = new RecordingConsole("chargen");
		var server = new Server(request => request.RequestUri!.AbsolutePath.StartsWith("/api/http-traces/")
			? Json("""{"lines":[],"truncated":false}""")
			: Json("{}", traceId: "t1"));
		using var http = Client(console, server);

		using (ApplicationTraffic.Enter(ApplicationTraffic.For("chargen")))
			(await http.GetAsync("/http/chargen/data")).Dispose();

		var entry = await WrittenAsync(console);
		await Assert.That(entry.Trace).IsNull();
		await Assert.That(entry.Note).Contains("only objects your character controls");
	}

	[Test]
	public async Task APortalRouteIsLoggedWithoutAskingForATrace()
	{
		var console = new RecordingConsole("chargen");
		var server = new Server(_ => Json("""{"output":["Done."]}"""));
		using var http = Client(console, server);

		using var body = new StringContent("""{"command":"+roll"}""");
		using (ApplicationTraffic.Enter(ApplicationTraffic.For("chargen")))
			(await http.PostAsync("/api/commands", body)).Dispose();

		var entry = await WrittenAsync(console);
		await Assert.That(entry.Title).StartsWith("POST /api/commands · 200");
		await Assert.That(server.Requests.Single().Headers.Contains(ApplicationTrafficHandler.TraceHeader)).IsFalse();
	}

	[Test]
	public async Task TheLogWaitsForTheSchemaToNameItsPrivateFields()
	{
		var console = new RecordingConsole("signup");
		var server = new Server(_ => Json("""{"fields":{"passphrase":{"value":"hunter2"}}}"""));
		using var http = Client(console, server);
		var schema = new TaskCompletionSource<IReadOnlyCollection<string>>();

		using (ApplicationTraffic.Enter(new ApplicationTraffic("signup", schema.Task)))
			(await http.GetAsync("/api/data")).Dispose();

		await Assert.That(console.Written).IsEmpty();
		schema.SetResult(["passphrase"]);
		var entry = await WrittenAsync(console);
		await Assert.That(entry.PrivateKeys).IsEquivalentTo(["passphrase"]);
	}

	[Test]
	public async Task PrivateFieldsAreFoundThroughRowsAndVariants()
	{
		var document = JsonSerializer.Deserialize<PortalSchemaDocument>("""
			{ "kind": "form", "schema_version": 1, "pages": [ { "order": 1, "sections": [ { "order": 1, "elements": [
				{ "kind": "field", "key": "name" },
				{ "kind": "field", "key": "passphrase", "private": true },
				{ "kind": "field", "key": "contacts", "type": "rows",
				  "item_fields": [ { "kind": "field", "key": "token", "private": true } ],
				  "item_variants": { "x": [ { "kind": "field", "key": "pin", "private": true } ] } } ] } ] } ] }
			""", SchemaJson.Options);

		await Assert.That(SchemaPrivateFields.Of(document)).IsEquivalentTo(["passphrase", "token", "pin"]);
	}

	private sealed class Session
	{
		public readonly OobChannelStore Store = new();
		public readonly PlaySession Play;

		public Session(IAppTrafficConsole console)
		{
			var terminal = Substitute.For<ITerminalService>();
			terminal.OobChannels.Returns(Store);
			terminal.Identity.Returns(new TerminalIdentity("account", "#12:1"));
			terminal.IsConnected.Returns(true);
			Play = new PlaySession(new TerminalServiceHost(() => terminal), () => Task.CompletedTask, () => true,
				NullLogger<PlaySession>.Instance, console);
		}
	}

	[Test]
	public async Task APackageTheApplicationDoesNotDeclareIsLoggedAsNotDelivered()
	{
		var console = new RecordingConsole("sheet");
		var session = new Session(console);
		using var app = session.Play.ForApplication("sheet", ["sheet.*"]);
		app.Subscribe(new PlaySubscription { Packages = ["sheet.*", "dice.*"] }, _ => Task.CompletedTask);

		session.Store.Receive(new OobFrame("dice.rolled", """{"v":1,"total":7}""", "#3:1"));
		session.Store.Receive(new OobFrame("sheet.stats", """{"v":1}""", "#3:1"));
		session.Store.Receive(new OobFrame("weather.now", "{}", "#3:1"));

		var dice = console.Written.Single(entry => entry.Title.StartsWith("dice.rolled"));
		await Assert.That(dice.Direction).IsEqualTo("drop");
		await Assert.That(dice.Note).Contains("does not declare it");
		var sheet = console.Written.Single(entry => entry.Title.StartsWith("sheet.stats"));
		await Assert.That(sheet.Direction).IsEqualTo("in");
		await Assert.That(sheet.Note).IsEqualTo("Delivered to 1 subscription.");
		await Assert.That(console.Written.Any(entry => entry.Title.StartsWith("weather.now"))).IsFalse();
	}

	[Test]
	public async Task APackageThePlayersOwnCodeSentSaysWhyItWasDropped()
	{
		var console = new RecordingConsole("sheet");
		var session = new Session(console);
		using var app = session.Play.ForApplication("sheet", ["sheet.*"]);
		app.Subscribe(new PlaySubscription { Packages = ["sheet.*"] }, _ => Task.CompletedTask);

		session.Store.Receive(new OobFrame("sheet.stats", "{}", "#12:1"));

		await Assert.That(console.Written.Single().Note).Contains("AcceptSelfSent");
	}

	[Test]
	public async Task ADeclaredPackageNoSubscriptionAsksForSaysSo()
	{
		var console = new RecordingConsole("sheet");
		var session = new Session(console);
		using var app = session.Play.ForApplication("sheet", ["sheet.*"]);
		app.Subscribe(new PlaySubscription { Packages = ["sheet.stats"] }, _ => Task.CompletedTask);

		session.Store.Receive(new OobFrame("sheet.notes", "{}", "#3:1"));

		await Assert.That(console.Written.Single().Note).Contains("none of its subscriptions asks for it");
	}

	[Test]
	public async Task AnApplicationThisBrowserDoesNotLogWritesNothing()
	{
		var console = new RecordingConsole();
		var session = new Session(console);
		using var app = session.Play.ForApplication("sheet", ["sheet.*"]);
		app.Subscribe(new PlaySubscription { Packages = ["sheet.*"] }, _ => Task.CompletedTask);

		session.Store.Receive(new OobFrame("sheet.stats", "{}", "#3:1"));

		await Assert.That(console.Written).IsEmpty();
	}
}
