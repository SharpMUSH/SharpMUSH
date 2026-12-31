using System.Net;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Services;
using CharacterSummary = SharpMUSH.Client.Services.AccountAuthService.CharacterSummary;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// Signs in as <see cref="Username"/> with the given characters and mints a terminal OTT for each, running
/// <see cref="BeforeToken"/> first when it is set.
/// </summary>
internal sealed class ClientApiHandler(IReadOnlyList<CharacterSummary> characters) : HttpMessageHandler
{
	public string Username { get; set; } = "headwiz";

	public Func<Task>? BeforeToken { get; set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (request.RequestUri!.AbsolutePath == "/api/auth/mush-token" && BeforeToken is { } before) await before();
		return Respond(request);
	}

	private HttpResponseMessage Respond(HttpRequestMessage request) =>
		request.RequestUri!.AbsolutePath switch
		{
			"/api/auth/account-login" => new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new
				{
					accountId = "acct-1",
					username = Username,
					characters,
					accountSessionToken = "session-token-1",
					mustChangePassword = false,
					role = "Player",
					permissions = Array.Empty<string>(),
				})
			},
			"/api/auth/mush-token" => new HttpResponseMessage(HttpStatusCode.OK)
			{ Content = JsonContent.Create(new { token = "minted-ott", expiresIn = 60 }) },
			_ => new HttpResponseMessage(HttpStatusCode.NotFound),
		};
}

/// <summary>
/// <see cref="ClientCharacters"/>: on <c>/client</c> the character the tab acts as connects through Play, the others
/// when the player connects them all or this tab had them connected before a reload.
/// </summary>
public class ClientCharactersTests : TrackingBunitContext
{
	private static readonly CharacterSummary Ash = new(5, 1L, "Ash", "", IsActing: true);
	private static readonly CharacterSummary Brin = new(6, 1L, "Brin", "");
	private static readonly CharacterSummary Cole = new(7, 1L, "Cole", "");

	private sealed record Rig(
		ClientCharacters Characters, CharacterSessionRegistry Sessions, List<IPlayTerminalService> Opened,
		AccountAuthService Auth, ClientApiHandler Api);

	private async Task<Rig> BuildAsync(params CharacterSummary[] characters)
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		var api = new ClientApiHandler(characters);
		var http = Track(new HttpClient(api) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(http);
		var auth = new AccountAuthService(factory, JSInterop.JSRuntime, NullLogger<AccountAuthService>.Instance, []);
		// Read the tab's (empty) storage first, as the portal does on boot, so a later read does not sign the tab out.
		await auth.InitAsync();
		if (await auth.LoginAsync("headwiz", "password") is ApiFailure failure) throw new InvalidOperationException(failure.Message);

		var opened = new List<IPlayTerminalService>();
		var sessions = new CharacterSessionRegistry(Session(Terminal(new TerminalIdentity("headwiz", "#5:1"))), () =>
		{
			var terminal = Terminal(null);
			opened.Add(terminal);
			return Session(terminal);
		});
		var service = new ClientCharacters(sessions, auth, Services.GetRequiredService<NavigationManager>(),
			JSInterop.JSRuntime, NullLogger<ClientCharacters>.Instance);
		return new Rig(service, sessions, opened, auth, api);
	}

	private static IPlayTerminalService Terminal(TerminalIdentity? identity)
	{
		var terminal = Substitute.For<IPlayTerminalService>();
		terminal.Identity.Returns(identity);
		terminal.OobChannels.Returns(new OobChannelStore());
		return terminal;
	}

	private static CharacterSession Session(IPlayTerminalService terminal) =>
		new(new PlayTerminalServiceHost(() => terminal), Substitute.For<ICommFeed>(), Substitute.For<IChannelWho>());

	[Test]
	public async Task Opening_the_client_connects_only_the_one_in_front()
	{
		var rig = await BuildAsync(Ash, Brin, Cole);

		await rig.Characters.RestoreAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(1);
		await Assert.That(rig.Characters.HasUnconnected).IsTrue();
	}

	[Test]
	public async Task An_unlisted_character_is_not_offered_until_it_is_listed_again()
	{
		var rig = await BuildAsync(Ash, Brin with { Unlisted = true }, Cole);
		await Assert.That(rig.Characters.Shown.Select(c => c.Name)).IsEquivalentTo(new[] { "Ash", "Cole" });

		await rig.Characters.ConnectAllAsync();
		await Assert.That(rig.Opened.Count).IsEqualTo(1);

		var heard = 0;
		rig.Auth.RosterChanged += () => heard++;
		rig.Auth.SetUnlisted(new HashSet<string> { Ash.Objid, Cole.Objid });
		await Assert.That(heard).IsEqualTo(1);
		await Assert.That(rig.Characters.Shown.Select(c => c.Name)).IsEquivalentTo(new[] { "Ash", "Brin" })
			.Because("the character this tab plays stays in its lists");
	}

	/// <summary>A tab that plays nobody and an account that unlisted everyone still has somebody to pick.</summary>
	[Test]
	public async Task With_everyone_unlisted_and_nobody_played_every_character_is_offered()
	{
		var state = new ActiveCharacterState(NullLogger.Instance);
		state.SetRoster([Brin with { Unlisted = true }, Cole with { Unlisted = true }]);

		await Assert.That(state.Listed.Count).IsEqualTo(2);
	}

	/// <summary>A reload connects the characters the tab had connected, and leaves out the one the player had logged out.</summary>
	[Test]
	public async Task A_reload_connects_again_the_characters_this_tab_had_connected()
	{
		JSInterop.Setup<string?>("sessionStorage.getItem", ClientCharacters.RememberedKey)
			.SetResult("""{"account":"headwiz","characters":["#5:1","#7:1"]}""");
		var rig = await BuildAsync(Ash, Brin, Cole);

		await rig.Characters.RestoreAsync();

		await Assert.That(rig.Opened.Count).IsEqualTo(1);
		await rig.Opened[0].Received(1).ConnectWithOttAsync(Arg.Any<string>(), "minted-ott", new TerminalIdentity("headwiz", "#7:1"));
	}

	[Test]
	public async Task Another_accounts_remembered_characters_are_not_connected()
	{
		JSInterop.Setup<string?>("sessionStorage.getItem", ClientCharacters.RememberedKey)
			.SetResult("""{"account":"otherwiz","characters":["#6:1","#7:1"]}""");
		var rig = await BuildAsync(Ash, Brin, Cole);

		await rig.Characters.RestoreAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(1);
	}

	/// <summary>On the client the tab notes who is connected, so a reload knows whom to connect again.</summary>
	[Test]
	public async Task The_tab_notes_the_connected_characters_on_the_client()
	{
		var rig = await BuildAsync(Ash, Brin, Cole);
		rig.Sessions.KeepsSessions = true;

		await rig.Characters.ConnectAllAsync();
		rig.Opened[0].IsConnected.Returns(true);
		rig.Opened[0].Identity.Returns(new TerminalIdentity("headwiz", "#6:1"));
		rig.Opened[0].ConnectionStateChanged += Raise.Event<Action<bool>>(true);

		var writes = JSInterop.Invocations.Where(call => call.Identifier == "sessionStorage.setItem"
			&& (string?)call.Arguments[0] == ClientCharacters.RememberedKey).ToList();
		await Assert.That(writes).IsNotEmpty();
		await Assert.That((string?)writes[^1].Arguments[1]).Contains("\"account\":\"headwiz\"").And.Contains("#6:1");
	}

	[Test]
	public async Task A_line_heard_behind_does_not_write_the_connected_characters_again()
	{
		var rig = await BuildAsync(Ash, Brin);
		rig.Sessions.KeepsSessions = true;
		await rig.Characters.ConnectAllAsync();
		rig.Opened[0].IsConnected.Returns(true);
		rig.Opened[0].Identity.Returns(new TerminalIdentity("headwiz", "#6:1"));
		rig.Opened[0].ConnectionStateChanged += Raise.Event<Action<bool>>(true);
		var before = Writes();

		for (var i = 0; i < 24; i++)
			rig.Opened[0].LineReceived += Raise.Event<Action<SharpMUSH.Client.Models.TerminalLine>>(
				new SharpMUSH.Client.Models.TerminalLine(DateTime.UnixEpoch, $"line {i}", SharpMUSH.Client.Models.TerminalLineSource.Server));

		await Assert.That(rig.Sessions.Sessions[1].Unseen).IsEqualTo(24);
		await Assert.That(Writes()).IsEqualTo(before);

		int Writes() => JSInterop.Invocations.Count(call => call.Identifier == "sessionStorage.setItem"
			&& (string?)call.Arguments[0] == ClientCharacters.RememberedKey);
	}

	[Test]
	public async Task Connect_all_connects_every_character_but_the_one_in_front()
	{
		var rig = await BuildAsync(Ash, Brin, Cole);

		await rig.Characters.ConnectAllAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(3);
		await Assert.That(rig.Opened.Count).IsEqualTo(2);
		await rig.Opened[0].Received(1).ConnectWithOttAsync(Arg.Any<string>(), "minted-ott", new TerminalIdentity("headwiz", "#6:1"));
		await rig.Opened[1].Received(1).ConnectWithOttAsync(Arg.Any<string>(), "minted-ott", new TerminalIdentity("headwiz", "#7:1"));
	}

	[Test]
	public async Task A_second_restore_in_the_same_page_load_connects_no_one_again()
	{
		JSInterop.Setup<string?>("sessionStorage.getItem", ClientCharacters.RememberedKey)
			.SetResult("""{"account":"headwiz","characters":["#6:1","#7:1"]}""");
		var rig = await BuildAsync(Ash, Brin, Cole);
		await rig.Characters.RestoreAsync();
		await rig.Sessions.CloseAsync(rig.Sessions.Sessions[2]);

		await rig.Characters.RestoreAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(2).Because("a character logged out stays out until picked again");
	}

	[Test]
	public async Task Until_the_tab_knows_who_it_acts_as_nothing_connects()
	{
		var rig = await BuildAsync(Ash with { IsActing = false }, Brin, Cole);

		await rig.Characters.ConnectAllAsync();
		await rig.Characters.RestoreAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(1);
	}

	[Test]
	public async Task The_rail_shows_at_most_the_tabs_limit()
	{
		var many = Enumerable.Range(10, CharacterSessionRegistry.Limit + 2).Select(n => new CharacterSummary(n, 1L, $"C{n}", "")).ToArray();
		var rig = await BuildAsync([Ash, .. many]);

		await Assert.That(rig.Characters.Shown.Count).IsEqualTo(CharacterSessionRegistry.Limit);
		await Assert.That(rig.Characters.Shown[0]).IsEqualTo(Ash);
	}

	[Test]
	public async Task Another_account_signing_in_on_the_same_page_has_its_characters_connected()
	{
		var rig = await BuildAsync(Ash, Brin, Cole);
		await rig.Characters.ConnectAllAsync();
		foreach (var session in rig.Sessions.Sessions.Skip(1).ToList()) await rig.Sessions.CloseAsync(session);

		rig.Api.Username = "otherwiz";
		if (await rig.Auth.LoginAsync("otherwiz", "password") is ApiFailure failure) throw new InvalidOperationException(failure.Message);
		await rig.Characters.ConnectAllAsync();

		await Assert.That(rig.Sessions.Sessions.Count).IsEqualTo(3);
	}

	[Test]
	public async Task A_session_closed_while_its_token_is_on_the_way_does_not_connect()
	{
		var rig = await BuildAsync(Ash, Brin);
		// Signing out closes the background session before the server answers.
		rig.Api.BeforeToken = () => rig.Sessions.CloseAsync(rig.Sessions.Sessions[^1]);

		await rig.Characters.ConnectAllAsync();

		await Assert.That(rig.Opened.Count).IsEqualTo(1);
		await rig.Opened[0].DidNotReceive().ConnectWithOttAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TerminalIdentity?>());
	}
}
