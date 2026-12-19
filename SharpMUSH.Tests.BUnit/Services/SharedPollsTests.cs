using Bunit;
using NSubstitute;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// <see cref="SharedPolls"/>: a watch goes to the page script under the character's key, hears the shared worker's
/// answers, renews a refused session token once, starts again for another character, and reads for itself where
/// there is no script.
/// </summary>
public class SharedPollsTests : BunitContext
{
	private static readonly AccountAuthService.CharacterSummary Ann = new(5, 1, "Ann", "PLAYER", IsActing: true);
	private static readonly AccountAuthService.CharacterSummary Bea = new(6, 1, "Bea", "PLAYER", IsActing: true);

	private readonly IAccountAuthState _auth = Substitute.For<IAccountAuthState>();
	private readonly List<ApiResult<string>> _heard = [];
	private int _readHere;

	public SharedPollsTests()
	{
		_auth.ActiveCharacter.Returns(Ann);
		_auth.Username.Returns("ann@example");
		_auth.AccountSessionToken.Returns("token-1");
	}

	private readonly HttpClient _client = new() { BaseAddress = new Uri("https://game.example/") };

	protected override void Dispose(bool disposing)
	{
		if (disposing) _client.Dispose();
		base.Dispose(disposing);
	}

	private SharedPolls Polls()
	{
		var client = _client;
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		return new SharedPolls(JSInterop.JSRuntime, factory, _auth);
	}

	private ISharedPoll Watch(SharedPolls polls) => polls.Watch("http/online", TimeSpan.FromSeconds(30), body => body.ToUpperInvariant(),
		() =>
		{
			_readHere++;
			return Task.FromResult<ApiResult<string>>("read here");
		}, _heard.Add);

	/// <summary>Answers the watch as the script would, through the object it was given.</summary>
	private static Task Polled(JSRuntimeInvocation watch, int status, string? body)
	{
		var reference = watch.Arguments[4]!;
		var poll = reference.GetType().GetProperty("Value")!.GetValue(reference)!;
		return (Task)poll.GetType().GetMethod("Polled")!.Invoke(poll, [status, body])!;
	}

	private IReadOnlyList<JSRuntimeInvocation> Calls(string identifier) =>
		JSInterop.Invocations.Where(i => i.Identifier == identifier).ToList();

	[Test]
	public async Task A_watch_goes_to_the_script_under_the_character_and_hears_its_answers()
	{
		JSInterop.Setup<int>("SharpMUSH.SharedTerminal.watch", _ => true).SetResult(7);
		using var poll = Watch(Polls());

		var watch = Calls("SharpMUSH.SharedTerminal.watch").Single();
		await Assert.That(watch.Arguments[0]).IsEqualTo("https://game.example/|ann@example|#5:1");
		await Assert.That(watch.Arguments[1]).IsEqualTo("https://game.example/http/online");
		await Assert.That(watch.Arguments[2]).IsEqualTo(30_000L);
		await Assert.That(watch.Arguments[3]).IsEqualTo("token-1");

		await Polled(watch, 200, "[ann]");
		await Polled(watch, 503, "Busy.");
		await Polled(watch, 0, null);

		await Assert.That(_heard[0] is string text && text == "[ANN]").IsTrue();
		await Assert.That(_heard[1] is ApiFailure).IsTrue();
		await Assert.That(_heard[2] is ApiFailure { Kind: ApiFailureKind.Transport }).IsTrue();
		await Assert.That(_readHere).IsEqualTo(0).Because("the worker reads, not the tab");
	}

	[Test]
	public async Task A_refused_token_is_renewed_once_and_read_again_with_the_new_one()
	{
		JSInterop.Setup<int>("SharpMUSH.SharedTerminal.watch", _ => true).SetResult(7);
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.refresh", _ => true).SetVoidResult();
		_auth.RenewSessionAsync("token-1").Returns("token-2");
		using var poll = Watch(Polls());
		var watch = Calls("SharpMUSH.SharedTerminal.watch").Single();

		await Polled(watch, 401, "");

		var refresh = Calls("SharpMUSH.SharedTerminal.refresh").Single();
		await Assert.That(refresh.Arguments[0]).IsEqualTo(7);
		await Assert.That(refresh.Arguments[1]).IsEqualTo("token-2");
		await Assert.That(_heard).IsEmpty().Because("a session that rotated is not a failure");

		await Polled(watch, 401, "");
		await Assert.That(_heard.Single() is ApiFailure { Kind: ApiFailureKind.Unauthenticated }).IsTrue()
			.Because("the same token is renewed once");
	}

	[Test]
	public async Task Another_character_watches_again_under_its_own_key()
	{
		JSInterop.Setup<int>("SharpMUSH.SharedTerminal.watch", _ => true).SetResult(7);
		JSInterop.SetupVoid("SharpMUSH.SharedTerminal.unwatch", _ => true).SetVoidResult();
		using var poll = Watch(Polls());

		_auth.ActiveCharacter.Returns(Bea);
		_auth.ActiveCharacterChanged += Raise.Event<Action>();

		await Assert.That(Calls("SharpMUSH.SharedTerminal.unwatch").Single().Arguments[0]).IsEqualTo(7);
		await Assert.That(Calls("SharpMUSH.SharedTerminal.watch")[1].Arguments[0]).IsEqualTo("https://game.example/|ann@example|#6:1");
	}

	[Test]
	public async Task Without_the_script_the_tab_reads_for_itself()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		using var poll = Watch(Polls());
		await poll.RefreshAsync();

		await Assert.That(_readHere).IsGreaterThanOrEqualTo(1);
		await Assert.That(_heard.All(h => h is string text && text == "read here")).IsTrue();
	}
}
