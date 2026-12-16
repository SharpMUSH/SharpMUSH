using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Tests.BUnit.Services;

public class LayoutStyleServiceTests : BunitContext
{
	/// <summary>Answers the catalogue at once and holds <c>/mine</c> until <see cref="Mine"/> is completed.</summary>
	private sealed class HeldMine : HttpMessageHandler
	{
		public TaskCompletionSource<string?> Mine { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			=> request.RequestUri!.AbsolutePath switch
			{
				"/api/layout-styles" => Ok(new PortalLayoutStylesResponse(BuiltInLayoutStyles.All, BuiltInLayoutStyles.RailId,
					[BuiltInLayoutStyles.MastheadId])),
				"/api/layout-styles/mine" when request.Method == HttpMethod.Put
					=> Ok(await request.Content!.ReadFromJsonAsync<AccountLayoutStyle>(cancellationToken)),
				"/api/layout-styles/mine" => Ok(new AccountLayoutStyle(await Mine.Task)),
				_ => new HttpResponseMessage(HttpStatusCode.NotFound),
			};

		private static HttpResponseMessage Ok<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
	}

	private (LayoutStyleService Service, IAccountAuthState Account, HeldMine Handler) Build()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		var handler = new HeldMine();
		var http = Substitute.For<IHttpClientFactory>();
		http.CreateClient("api").Returns(_ => new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });
		var account = Substitute.For<IAccountAuthState>();
		account.IsLoggedIn.Returns(true);
		var service = new LayoutStyleService(JSInterop.JSRuntime, http, account, new SidebarCollapseService(JSInterop.JSRuntime),
			NullLogger<LayoutStyleService>.Instance);
		return (service, account, handler);
	}

	[Test]
	public async Task AnAnswerThatArrivesAfterSigningOutIsDropped()
	{
		var (service, account, handler) = Build();
		var signedIn = service.ReloadAsync();

		account.IsLoggedIn.Returns(false);
		account.AuthStateChanged += Raise.Event<Action>();
		handler.Mine.SetResult(BuiltInLayoutStyles.MastheadId);
		await signedIn;

		await Assert.That(service.Mine).IsNull();
		await Assert.That(service.Current.Id).IsEqualTo(BuiltInLayoutStyles.RailId);
	}

	[Test]
	public async Task AChoiceSavedWhileAReadIsOutOutlivesItsAnswerAndTheCatalogueStillArrives()
	{
		var (service, _, handler) = Build();
		var reading = service.ReloadAsync();

		var saved = await service.SetMineAsync(BuiltInLayoutStyles.MastheadId);
		handler.Mine.SetResult(null);
		await reading;

		await Assert.That(saved is AccountLayoutStyle).IsTrue();
		await Assert.That(service.Mine).IsEqualTo(BuiltInLayoutStyles.MastheadId);
		await Assert.That(service.Choosable).IsEquivalentTo([BuiltInLayoutStyles.MastheadId]);
		await Assert.That(service.Current.Id).IsEqualTo(BuiltInLayoutStyles.MastheadId);
	}
}
