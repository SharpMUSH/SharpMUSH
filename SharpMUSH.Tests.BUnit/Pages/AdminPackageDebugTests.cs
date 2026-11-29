using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages.Admin.Packages;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Components;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>The debug capture guide: choose, run, read, with everything put back when the page finishes.</summary>
public class AdminPackageDebugTests : BunitContext
{
	private readonly CaptureApiHandler api = new();

	public AdminPackageDebugTests()
	{
		var client = new HttpClient(api) { BaseAddress = new Uri("https://localhost/") };
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(client);
		Services.AddMudServices().AddSingleton(factory)
			.AddSingleton(new PackagesAdminService(factory, new StubServerInfoService(true)))
			.AddSingleton(new GameCommandService(factory))
			.AddEchoLocalizer();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private IRenderedComponent<AdminPackageDebug> RenderPage()
	{
		var host = Render<MudHarness>(p => p.AddChildContent<AdminPackageDebug>(c => c.Add(x => x.Id, "welcome")));
		var cut = host.FindComponent<AdminPackageDebug>();
		cut.WaitForAssertion(() => cut.Find(".pkg-debug-object"));
		return cut;
	}

	[Test]
	public async Task Every_free_object_starts_chosen_and_one_in_another_capture_cannot_be()
	{
		var cut = RenderPage();

		var names = cut.FindAll(".pkg-debug-object-name").Select(n => n.TextContent).ToList();
		await Assert.That(names).IsEquivalentTo(["Welcome Bot", "Welcome Room"]);
		await Assert.That(cut.Markup).Contains("PkgDebugInUse(Ada)");
		await Assert.That(cut.FindAll("input[type=checkbox]").Count(i => i.HasAttribute("disabled"))).IsEqualTo(1);
	}

	[Test]
	public async Task Start_then_finish_shows_the_output_and_what_was_put_back()
	{
		var cut = RenderPage();

		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugStart")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".pkg-debug-command"));
		await Assert.That(api.Started?.Objids).IsEquivalentTo(["#10:1"]);
		await Assert.That(cut.Markup).Contains("PkgDebugChanged(Welcome Bot (DEBUG VERBOSE DEBUGFORWARDLIST))");

		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugFinish")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".pkg-debug-output"));

		await Assert.That(api.Finished).IsTrue();
		await Assert.That(cut.Find(".pkg-debug-output").TextContent).Contains("#10! [u(me/greet)] => Hello");
		await Assert.That(cut.Markup).Contains("PkgDebugAllBack(Welcome Bot (DEBUG VERBOSE DEBUGFORWARDLIST))");
	}

	[Test]
	public async Task Leaving_the_page_finishes_a_running_capture()
	{
		var cut = RenderPage();
		await cut.FindAll("button").Single(b => b.TextContent.Contains("PkgDebugStart")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".pkg-debug-command"));

		await DisposeComponentsAsync();

		await Assert.That(api.Finished).IsTrue();
	}

	private sealed class CaptureApiHandler : HttpMessageHandler
	{
		public StartDebugCaptureRequest? Started { get; private set; }
		public bool Finished { get; private set; }

		private static readonly DebugCaptureTargetDto Changed = new("#10:1", "Welcome Bot", ["DEBUG", "VERBOSE", "DEBUGFORWARDLIST"]);

		private static DebugCaptureDto Capture(bool finished, IReadOnlyList<string> lines) => new("c1", "welcome", "#5:1",
			DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(15), [Changed], lines, lines.Count, false, finished, []);

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			switch (path)
			{
				case "/api/packages/welcome/debug-objects":
					return Json<IReadOnlyList<DebugCaptureObjectDto>>(
					[
						new("#10:1", "Welcome Bot", "THING", "bot", false, false, true, null, null),
						new("#11:1", "Welcome Room", "ROOM", "room", false, false, false, "Rooms and exits are left alone.", "Ada")
					]);
				case "/api/packages/debug-captures":
					Started = await request.Content!.ReadFromJsonAsync<StartDebugCaptureRequest>(cancellationToken);
					return Json(Capture(false, []));
				case "/api/packages/debug-captures/c1/finish":
					Finished = true;
					return Json(Capture(true, ["#10] +welcome", "#10! [u(me/greet)] => Hello"]));
				case "/api/packages/debug-captures/c1":
					return Json(Capture(false, []));
				default:
					return new HttpResponseMessage(HttpStatusCode.NotFound);
			}
		}

		private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
	}
}
