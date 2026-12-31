using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
		public string Unlisted { get; private set; } = "";
		public bool RefuseWrites { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (request.RequestUri!.AbsolutePath != "/api/preferences/portal.signin") return new HttpResponseMessage(HttpStatusCode.NotFound);
			if (request.Method == HttpMethod.Put)
			{
				if (RefuseWrites) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
				var body = (await request.Content!.ReadFromJsonAsync<PreferenceUpdateRequest>(cancellationToken))!;
				if (body.Values.TryGetValue(SignInPreferences.Character, out var star)) Starred = star.GetString() ?? "";
				if (body.Values.TryGetValue(SignInPreferences.Unlisted, out var unlisted)) Unlisted = unlisted.GetString() ?? "";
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
		Services.AddSingleton(sp => new AccountAuthService(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []));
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

	private static AngleSharp.Dom.IElement Eye(IRenderedComponent<AccountCharacterTable> cut, string name) =>
		cut.FindAll(".acct-eye").Single(b => b.GetAttribute("aria-label")!.Contains(name));

	[Test]
	public async Task The_eye_leaves_a_character_out_of_the_lists_and_keeps_it_on_the_page()
	{
		var cole = new CharacterSummary(7, 300L, "Cole", "", Unlisted: true);
		var server = Server("");
		var listed = 0;
		var cut = Render<AccountCharacterTable>(p => p.Add(x => x.Characters, [Ash, Brin, cole]).Add(x => x.OnListed, () => { listed++; }));
		await Assert.That(cut.FindAll(".acct-unlisted").Count).IsEqualTo(1);

		await Eye(cut, "Brin").ClickAsync();
		await Assert.That(server.Unlisted).IsEqualTo($"{Brin.Objid} {cole.Objid}");
		await Assert.That(listed).IsEqualTo(1);

		cut.Render(p => p.Add(x => x.Characters, [Ash, Brin with { Unlisted = true }, cole]));
		await Assert.That(cut.FindAll(".acct-unlisted").Count).IsEqualTo(2);
		await Eye(cut, "Cole").ClickAsync();
		await Assert.That(server.Unlisted).IsEqualTo(Brin.Objid);
	}

	[Test]
	public async Task A_refused_unlisting_says_so_and_changes_nothing()
	{
		var server = Server("");
		server.RefuseWrites = true;
		var cut = Table(Ash, Brin);

		await Eye(cut, "Brin").ClickAsync();

		await Assert.That(cut.FindAll(".acct-star-note[role='alert']").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".acct-unlisted")).IsEmpty();
	}

	[Test]
	public async Task One_character_has_no_star()
	{
		Server("");
		var cut = Table(Ash);

		await Assert.That(cut.FindAll(".acct-star")).IsEmpty();
		await Assert.That(cut.FindAll(".acct-eye")).IsEmpty();
	}
}
