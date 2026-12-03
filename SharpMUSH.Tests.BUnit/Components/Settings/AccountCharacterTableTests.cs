using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Settings;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;
using CharacterSummary = SharpMUSH.Client.Services.AccountAuthService.CharacterSummary;

namespace SharpMUSH.Tests.BUnit.Components.Settings;

/// <summary>
/// The account page's characters: a star beside each picks the one a new tab signs in as (<c>portal.signin</c>
/// <c>character</c>), with none starred the account's first.
/// </summary>
public class AccountCharacterTableTests : TrackingBunitContext
{
	private static readonly CharacterSummary Ash = new(5, 100L, "Ash", "");
	private static readonly CharacterSummary Brin = new(6, 200L, "Brin", "");

	/// <summary>The account's <c>portal.signin</c> group as a fake server keeps it.</summary>
	private sealed class SignInGroup(string starred) : HttpMessageHandler
	{
		public string Starred { get; private set; } = starred;
		public bool RefuseWrites { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri!.AbsolutePath != "/api/preferences/portal.signin") return new HttpResponseMessage(HttpStatusCode.NotFound);
			if (request.Method == HttpMethod.Put)
			{
				if (RefuseWrites) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
				var body = (await request.Content!.ReadFromJsonAsync<PreferenceUpdateRequest>(cancellationToken))!;
				Starred = body.Values[SignInPreferences.Character].GetString() ?? "";
			}
			var values = new Dictionary<string, JsonElement> { [SignInPreferences.Character] = JsonSerializer.SerializeToElement(Starred) };
			return new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new PreferenceGroupResponse("portal.signin", "portal", "account", "Sign-in", "", values, [], null))
			};
		}
	}

	private SignInGroup Server(string starred)
	{
		var server = new SignInGroup(starred);
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(server) { BaseAddress = new Uri("https://localhost/") });
		Services.AddSingleton(factory);
		Services.AddMudServices();
		Services.AddLocalization();
		JSInterop.Mode = JSRuntimeMode.Loose;
		return server;
	}

	private IRenderedComponent<AccountCharacterTable> Table(params CharacterSummary[] characters) =>
		Render<AccountCharacterTable>(p => p.Add(x => x.Characters, characters));

	private static string? Pressed(IRenderedComponent<AccountCharacterTable> cut, string name) =>
		cut.FindAll(".acct-star").Single(b => b.GetAttribute("aria-label")!.Contains(name)).GetAttribute("aria-pressed");

	[Test]
	public async Task The_starred_character_is_lit_and_starring_another_moves_the_star()
	{
		var server = Server(Ash.Objid);
		var cut = Table(Ash, Brin);
		cut.WaitForAssertion(() => { if (Pressed(cut, "Ash") != "true") throw new InvalidOperationException("not read yet"); });
		await Assert.That(Pressed(cut, "Brin")).IsEqualTo("false");

		await cut.FindAll(".acct-star").Single(b => b.GetAttribute("aria-label")!.Contains("Brin")).ClickAsync();

		await Assert.That(server.Starred).IsEqualTo(Brin.Objid);
		await Assert.That(Pressed(cut, "Ash")).IsEqualTo("false");
		await Assert.That(Pressed(cut, "Brin")).IsEqualTo("true");
	}

	[Test]
	public async Task Taking_the_star_off_leaves_none_and_the_account_signs_in_as_its_first()
	{
		var server = Server(Brin.Objid);
		var cut = Table(Ash, Brin);
		cut.WaitForAssertion(() => { if (Pressed(cut, "Brin") != "true") throw new InvalidOperationException("not read yet"); });

		await cut.FindAll(".acct-star").Single(b => b.GetAttribute("aria-label")!.Contains("Brin")).ClickAsync();

		await Assert.That(server.Starred).IsEqualTo("");
		await Assert.That(cut.FindAll(".acct-star[aria-pressed='true']")).IsEmpty();
	}

	[Test]
	public async Task A_refused_save_puts_the_star_back_and_says_so()
	{
		var server = Server(Ash.Objid);
		server.RefuseWrites = true;
		var cut = Table(Ash, Brin);
		cut.WaitForAssertion(() => { if (Pressed(cut, "Ash") != "true") throw new InvalidOperationException("not read yet"); });

		await cut.FindAll(".acct-star").Single(b => b.GetAttribute("aria-label")!.Contains("Brin")).ClickAsync();

		await Assert.That(Pressed(cut, "Ash")).IsEqualTo("true");
		await Assert.That(cut.Find(".acct-star-note").GetAttribute("role")).IsEqualTo("alert");
	}

	[Test]
	public async Task One_character_has_no_star()
	{
		Server("");
		var cut = Table(Ash);

		await Assert.That(cut.FindAll(".acct-star")).IsEmpty();
	}
}
