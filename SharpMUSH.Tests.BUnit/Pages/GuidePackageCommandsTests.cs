using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Client.Components.Onboarding;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Portal.Onboarding;

namespace SharpMUSH.Tests.BUnit.Pages;

public class GuidePackageCommandsTests : BunitContext
{
	private sealed class Clock : TimeProvider
	{
		private TimerCallback? _callback;
		private object? _state;
		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			_callback = callback;
			_state = state;
			return new ClockTimer(() => _callback = null);
		}
		public void Tick() => _callback?.Invoke(_state);
		private sealed class ClockTimer(Action stop) : ITimer
		{
			public bool Change(TimeSpan dueTime, TimeSpan period) => true;
			public void Dispose() => stop();
			public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task OpenGuideRefreshesRemovedCommandsAndStopsOnDisposal(bool unavailable)
	{
		var clock = new Clock();
		Services.AddSingleton<TimeProvider>(clock);
		var calls = 0;
		using var initial = Reply();
		using var refreshed = unavailable ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
			: new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<GuideCapability>()) };
		using var handler = new Handler(_ => Task.FromResult(++calls == 1 ? initial : refreshed));
		Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(page.Find("code").TextContent).IsEqualTo("+help");
		await page.InvokeAsync(clock.Tick);
		page.WaitForAssertion(() =>
		{
			if (page.FindAll("code").Count != 0) throw new InvalidOperationException("Removed command remains visible.");
		});
		await Assert.That(calls).IsEqualTo(2);
		if (unavailable) await Assert.That(page.Find("[role=status]").TextContent).Contains("unavailable");
		await DisposeComponentsAsync();
		clock.Tick();
		await Assert.That(calls).IsEqualTo(2);
	}

	/// <summary>Out of sight or in view, as the test says; counts how often the page asked.</summary>
	private sealed class Visibility : IPortalVisibility
	{
		private bool _visible = true;
		public int Asked;
		public bool IsVisible
		{
			get { Interlocked.Increment(ref Asked); return _visible; }
			set => _visible = value;
		}
	}

	[Test]
	public async Task OpenGuideChecksAgainOnlyWhileTheTabIsInView()
	{
		var clock = new Clock();
		var visibility = new Visibility { IsVisible = false };
		Services.AddSingleton<TimeProvider>(clock);
		Services.AddSingleton<IPortalVisibility>(visibility);
		var calls = 0;
		using var handler = new Handler(_ => { calls++; return Task.FromResult(Reply()); });
		Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(calls).IsEqualTo(1);

		await page.InvokeAsync(clock.Tick);
		page.WaitForAssertion(() =>
		{
			if (visibility.Asked == 0) throw new InvalidOperationException("The tick has not run yet.");
		});
		await Assert.That(calls).IsEqualTo(1).Because("a tab out of sight is not checked again");

		visibility.IsVisible = true;
		await page.InvokeAsync(clock.Tick);
		page.WaitForAssertion(() =>
		{
			if (calls != 2) throw new InvalidOperationException("Not checked again yet.");
		});
	}

	private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
	}
	private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
	{
		public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new("https://example.test/") };
	}
	private IAccountAuthState Configure(Handler handler)
	{
		Services.AddLocalization();
		var auth = Substitute.For<IAccountAuthState>();
		auth.IsLoggedIn.Returns(true);
		auth.AccountSessionToken.Returns("session-a");
		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 100, "Alex", ""));
		Services.AddSingleton(auth);
		Services.AddSingleton<IHttpClientFactory>(new Factory(handler));
		return auth;
	}
	private static HttpResponseMessage Reply() => new(HttpStatusCode.OK)
	{
		Content = JsonContent.Create(new[] { new GuideCapability("plus-help", "+help", "Game-defined", "https://github.com/SharpMUSH/SharpMUSH-Packages/blob/abc/plus-help/package.yaml", "plus-help", "1.8.0") })
	};

	[Test]
	public async Task BundledCommandsLoadWithoutAnExtraAction()
	{
		using var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = JsonContent.Create(new[] { new GuideCapability("plus-help", "+help", "Game-defined", null, "plus-help", "1.8.0") })
		}));
		Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(page.FindAll("button").Count).IsEqualTo(0);
		await Assert.That(page.Markup).DoesNotContain("1.8.0");
		await Assert.That(page.FindAll("a").Count).IsEqualTo(0);
		await Assert.That(page.Find("code").TextContent).IsEqualTo("+help");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task FailedCheckIsNotPresentedAsAnEmptyResult(bool failed)
	{
		using var handler = new Handler(_ => Task.FromResult(failed
			? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
			: new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<GuideCapability>()) }));
		Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(page.FindAll("button").Count).IsEqualTo(0);
		if (failed) await Assert.That(page.Find("[role=status]").TextContent).Contains("unavailable");
		else await Assert.That(page.FindAll(".guide-packages").Count).IsEqualTo(0);
	}

	[Test]
	public async Task SignedOutReadersDoNotRequestCharacterCapabilities()
	{
		using var handler = new Handler(_ => throw new InvalidOperationException("Must not request capabilities without an account"));
		var auth = Configure(handler);
		auth.IsLoggedIn.Returns(false);
		var page = Render<GuidePackageCommands>();
		await Assert.That(page.FindAll(".guide-packages").Count).IsEqualTo(0);
	}

	[Test]
	public async Task AutomaticCheckUsesCurrentSessionWithoutSendingCommand()
	{
		var requests = new List<string>();
		using var handler = new Handler(request =>
		{
			requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {request.Headers.Authorization?.Parameter}");
			return Task.FromResult(Reply());
		});
		Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(requests.Count).IsEqualTo(1);
		await Assert.That(page.FindAll("button").Count).IsEqualTo(0);
		await Assert.That(page.FindAll("code").Select(node => node.TextContent)).Contains("+help");
		await Assert.That(page.Markup.Contains("1.8.0", StringComparison.Ordinal)).IsFalse();
		await Assert.That(requests).IsEquivalentTo(new[] { "GET /api/onboarding/capabilities session-a" });
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LateResponseCannotCrossAuthorityChange(bool account)
	{
		var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		var calls = 0;
		using var handler = new Handler(_ => ++calls == 1 ? reply.Task : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<GuideCapability>()) }));
		var auth = Configure(handler);
		var page = Render<GuidePackageCommands>();

		await page.InvokeAsync(() =>
		{
			if (account)
			{
				auth.AccountSessionToken.Returns("session-b");
				auth.AuthStateChanged += Raise.Event<Action>();
			}
			else
			{
				auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(6, 200, "Blake", ""));
				auth.ActiveCharacterChanged += Raise.Event<Action>();
			}
		});
		reply.SetResult(Reply());
		await page.InvokeAsync(() => Task.CompletedTask);
		await Assert.That(page.FindAll("code").Count).IsEqualTo(0);
	}
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task DisplayedCommandsClearWhileNewAuthorityRequestIsPending(bool account)
	{
		var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
		var calls = 0;
		using var handler = new Handler(_ => ++calls == 1 ? Task.FromResult(Reply()) : pending.Task);
		var auth = Configure(handler);
		var page = Render<GuidePackageCommands>();
		await Assert.That(page.Find("code").TextContent).IsEqualTo("+help");
		try
		{
			await page.InvokeAsync(() =>
			{
				if (account)
				{
					auth.AccountSessionToken.Returns("session-b");
					auth.AuthStateChanged += Raise.Event<Action>();
				}
				else
				{
					auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(6, 200, "Blake", ""));
					auth.ActiveCharacterChanged += Raise.Event<Action>();
				}
			});
			await Assert.That(calls).IsEqualTo(2);
			await Assert.That(page.FindAll("code").Count).IsEqualTo(0);
		}
		finally
		{
			using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<GuideCapability>()) };
			pending.SetResult(response);
			await page.InvokeAsync(() => Task.CompletedTask);
			page.WaitForAssertion(() =>
			{
				if (page.FindAll(".guide-packages").Count != 0) throw new InvalidOperationException("Capability request has not completed.");
			});
		}
	}

}
