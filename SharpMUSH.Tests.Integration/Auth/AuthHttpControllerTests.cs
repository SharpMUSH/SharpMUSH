using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.Auth;

/// <summary>
/// HTTP-level integration tests for <c>AuthController</c> and <c>AccountController</c>:
/// registration, login, character creation, and the link-existing-character flow.
/// Character switching and OTT issuance via the account session are covered by
/// <c>SwitchCharacterTests</c>; this class carries the registration/login/link matrix.
/// </summary>
[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
public class AuthHttpControllerTests(ServerWebAppFactory factory)
{
	private record CharacterSummary(int DbrefNumber, long CreationTime, string Name, string Flags);
	private record AccountLoginResponse(string AccountId, string Username, List<CharacterSummary> Characters, string AccountSessionToken, bool MustChangePassword);
	private record CreatedCharacterResponse(int DbrefNumber, long CreationTime, string Flags);
	private record MushTokenResponse(string Token, int ExpiresIn);

	private record AccountRegisterRequest(string Username, string? Email, string Password);
	private record AccountLoginRequest(string UsernameOrEmail, string Password);
	private record CreateCharacterRequest(string Name, string Password);
	private record ChangeEmailRequest(string? NewEmail, string CurrentPassword);
	private record LinkCharacterRequest(string CharacterName, string CharacterPassword);
	private record MushTokenRequest(string? PlayerName, string? Password, string? AccountSessionToken, int? CharacterKey, long? CharacterCreationTime);

	private const string Password = "Integration-Test-Pw-1!";

	/// <summary>
	/// Test client pinned to the https base address. The server uses UseHttpsRedirection;
	/// following the 307 from http→https makes HttpClient drop the Authorization header,
	/// which breaks every bearer-authenticated endpoint in these tests.
	/// </summary>
	private HttpClient CreateClient()
	{
		var http = factory.CreateHttpClient();
		http.BaseAddress = new Uri("https://localhost/");
		return http;
	}

	// Within player_name_len (15): character names are made from this too.
	private static string UniqueName(string prefix) => $"{prefix[..Math.Min(prefix.Length, 4)]}{Guid.NewGuid():N}"[..15];

	private async Task<(HttpClient Http, AccountLoginResponse Account)> RegisterAccountAsync()
	{
		var http = CreateClient();
		var response = await http.PostAsJsonAsync(
			"api/auth/account-register",
			new AccountRegisterRequest(UniqueName("acct"), null, Password));
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
		var account = await response.Content.ReadFromJsonAsync<AccountLoginResponse>();
		await Assert.That(account).IsNotNull();
		return (http, account!);
	}

	private static async Task<CreatedCharacterResponse> CreateCharacterAsync(
		HttpClient http, string sessionToken, string name, string password)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, "api/account/characters")
		{
			Content = JsonContent.Create(new CreateCharacterRequest(name, password)),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
		var response = await http.SendAsync(request);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
		return (await response.Content.ReadFromJsonAsync<CreatedCharacterResponse>())!;
	}

	[Test]
	public async Task AccountRegister_NewAccount_ReturnsSessionTokenAndEmptyCharacterList()
	{
		var (_, account) = await RegisterAccountAsync();

		await Assert.That(account.AccountSessionToken).IsNotEmpty();
		await Assert.That(account.Characters.Count).IsEqualTo(0);
	}

	/// <summary>Registers twice: accounts without an email must not collide with each other.</summary>
	[Test]
	[Arguments("")]
	[Arguments("   ")]
	public async Task AccountRegister_BlankEmail_RegistersWithoutOne(string email)
	{
		var http = CreateClient();
		foreach (var _ in Enumerable.Range(0, 2))
		{
			var response = await http.PostAsJsonAsync("api/auth/account-register",
				new AccountRegisterRequest(UniqueName("mail"), email, Password));
			await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);

			var account = (await response.Content.ReadFromJsonAsync<AccountLoginResponse>())!;
			var stored = await factory.Services.GetRequiredService<IAccountService>().GetByIdAsync(account.AccountId);
			await Assert.That(stored!.Email).IsNull();
		}
	}

	[Test]
	[Arguments("")]
	[Arguments("   ")]
	public async Task ChangeEmail_Blank_RemovesTheEmail(string email)
	{
		var http = CreateClient();
		var registered = await http.PostAsJsonAsync("api/auth/account-register",
			new AccountRegisterRequest(UniqueName("mail"), $"{UniqueName("mail")}@example.com", Password));
		var account = (await registered.Content.ReadFromJsonAsync<AccountLoginResponse>())!;

		var request = new HttpRequestMessage(HttpMethod.Put, "api/account/email")
		{
			Content = JsonContent.Create(new ChangeEmailRequest(email, Password)),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccountSessionToken);
		var response = await http.SendAsync(request);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NoContent);

		var stored = await factory.Services.GetRequiredService<IAccountService>().GetByIdAsync(account.AccountId);
		await Assert.That(stored!.Email).IsNull();
	}

	[Test]
	public async Task AccountRegister_DuplicateUsername_Returns409()
	{
		var http = CreateClient();
		var username = UniqueName("dup");

		var first = await http.PostAsJsonAsync("api/auth/account-register",
			new AccountRegisterRequest(username, null, Password));
		await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.OK);

		var second = await http.PostAsJsonAsync("api/auth/account-register",
			new AccountRegisterRequest(username, null, Password));
		await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
	}

	[Test]
	public async Task AccountLogin_WrongPassword_Returns401()
	{
		var (http, account) = await RegisterAccountAsync();

		var response = await http.PostAsJsonAsync("api/auth/account-login",
			new AccountLoginRequest(account.Username, "not-the-password"));

		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
	}

	/// <summary>
	/// The portal adds the created character to the account's list from this answer, so it carries the
	/// flags the roster would: without them the new row showed no flags until the list was refreshed.
	/// </summary>
	[Test]
	public async Task CreateCharacter_AnswersWithTheNewCharactersFlags()
	{
		var (http, account) = await RegisterAccountAsync();

		var character = await CreateCharacterAsync(http, account.AccountSessionToken, UniqueName("Flag"), Password);

		await Assert.That(character.Flags.Split(' ')).Contains("PLAYER");
	}

	[Test]
	public async Task AccountLogin_CorrectPassword_ReturnsSessionAndCharacters()
	{
		var (http, account) = await RegisterAccountAsync();
		await CreateCharacterAsync(http, account.AccountSessionToken, UniqueName("Char"), Password);

		var response = await http.PostAsJsonAsync("api/auth/account-login",
			new AccountLoginRequest(account.Username, Password));

		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
		var login = await response.Content.ReadFromJsonAsync<AccountLoginResponse>();
		await Assert.That(login!.AccountSessionToken).IsNotEmpty();
		// Character created above is visible without re-entering its password.
		await Assert.That(login.Characters.Count).IsEqualTo(1);
	}

	[Test]
	public async Task MushToken_ViaAccountSession_IssuesOttWithoutCharacterPassword()
	{
		var (http, account) = await RegisterAccountAsync();
		var character = await CreateCharacterAsync(http, account.AccountSessionToken, UniqueName("Ott"), Password);

		var response = await http.PostAsJsonAsync("api/auth/mush-token",
			new MushTokenRequest(null, null, account.AccountSessionToken, character.DbrefNumber, character.CreationTime));

		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
		var ott = await response.Content.ReadFromJsonAsync<MushTokenResponse>();
		await Assert.That(ott!.Token).IsNotEmpty();
	}

	[Test]
	public async Task LinkCharacter_WrongPassword_Returns401()
	{
		var (http, accountA) = await RegisterAccountAsync();
		var name = UniqueName("LinkA");
		await CreateCharacterAsync(http, accountA.AccountSessionToken, name, Password);

		var (_, accountB) = await RegisterAccountAsync();
		var request = new HttpRequestMessage(HttpMethod.Post, "api/account/link-character")
		{
			Content = JsonContent.Create(new LinkCharacterRequest(name, "wrong-password")),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountB.AccountSessionToken);

		var response = await http.SendAsync(request);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
	}

	[Test]
	public async Task LinkCharacter_LinkedToAnotherAccount_Returns409()
	{
		var (http, accountA) = await RegisterAccountAsync();
		var name = UniqueName("LinkB");
		await CreateCharacterAsync(http, accountA.AccountSessionToken, name, Password);

		var (_, accountB) = await RegisterAccountAsync();
		var request = new HttpRequestMessage(HttpMethod.Post, "api/account/link-character")
		{
			Content = JsonContent.Create(new LinkCharacterRequest(name, Password)),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountB.AccountSessionToken);

		var response = await http.SendAsync(request);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
	}

	[Test]
	public async Task LinkCharacter_AfterUnlink_LinksToNewAccount()
	{
		var (http, accountA) = await RegisterAccountAsync();
		var name = UniqueName("LinkC");
		var character = await CreateCharacterAsync(http, accountA.AccountSessionToken, name, Password);

		var unlink = new HttpRequestMessage(HttpMethod.Delete, $"api/account/characters/{character.DbrefNumber}");
		unlink.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountA.AccountSessionToken);
		var unlinkResponse = await http.SendAsync(unlink);
		await Assert.That(unlinkResponse.StatusCode).IsEqualTo(HttpStatusCode.NoContent);

		var (_, accountB) = await RegisterAccountAsync();
		var link = new HttpRequestMessage(HttpMethod.Post, "api/account/link-character")
		{
			Content = JsonContent.Create(new LinkCharacterRequest(name, Password)),
		};
		link.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountB.AccountSessionToken);
		var linkResponse = await http.SendAsync(link);
		await Assert.That(linkResponse.StatusCode).IsEqualTo(HttpStatusCode.OK);

		var list = new HttpRequestMessage(HttpMethod.Get, "api/account/characters");
		list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountB.AccountSessionToken);
		var listResponse = await http.SendAsync(list);
		var characters = await listResponse.Content.ReadFromJsonAsync<List<CharacterSummary>>();
		await Assert.That(characters!.Any(c => c.Name == name)).IsTrue();
	}
}
