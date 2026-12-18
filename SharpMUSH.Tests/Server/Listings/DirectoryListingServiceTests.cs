using System.Net;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services.Listings;
using SharpMUSH.Server.Services.Listings.Intermud;
using Microsoft.Extensions.Logging.Abstractions;

namespace SharpMUSH.Tests.Server.Listings;

public class DirectoryListingServiceTests
{
	private const string Game = """
		{"id":"7d1c3f0e-0000-4000-8000-000000000001","slug":"example-mush","name":"Example MUSH","listed":true,
		 "claimed":false,"url":"/g/example-mush","apiUrl":"/api/games/7d1c3f0e-0000-4000-8000-000000000001",
		 "claimUrl":"/g/example-mush/claim"}
		""";

	private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

	private sealed record Harness(DirectoryListingService Service, FakeMuIndex MuIndex, IConfigOptionWriter Config,
		Func<SharpMUSHOptions> Options, TelnetListeners Listeners);

	private static Harness Create(string? hostname = "play.example.org", string? website = null)
	{
		var options = SharpMUSHOptions.Default();
		var mssp = new Dictionary<string, string[]>();
		if (hostname is not null)
		{
			mssp["HOSTNAME"] = [hostname];
		}

		var current = options with { Net = options.Net with { MudUrl = website }, Mssp = new MsspOptions(mssp) };
		var wrapper = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		wrapper.CurrentValue.Returns(_ => current);

		var config = Substitute.For<IConfigOptionWriter>();
		config.UpdateAsync(Arg.Any<Func<SharpMUSHOptions, SharpMUSHOptions>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				current = call.Arg<Func<SharpMUSHOptions, SharpMUSHOptions>>()(current);
				return ValueTask.FromResult(current);
			});

		var muIndex = new FakeMuIndex();
		var serverData = MemoryServerData.Create();
		var clock = new FixedTime(Now);
		var listeners = new TelnetListeners();
		var intermud = new IntermudService(serverData, new MemorySecrets(), wrapper, Substitute.For<IConnectionService>(),
			Substitute.For<Mediator.IMediator>(), clock, listeners, NullLogger<IntermudService>.Instance);

		return new Harness(new DirectoryListingService(wrapper, config, serverData, muIndex.Client(), intermud, listeners, clock),
			muIndex, config, () => current, listeners);
	}

	[Test]
	public async Task TheAddressIsMsspHostnameAndTheTelnetPort()
	{
		var address = Create().Service.Address();

		await Assert.That(address).IsEqualTo(new ListingAddress("play.example.org", 4201, false));
	}

	/// <summary>The port follows where the connection server listens while <c>port</c> is 0.</summary>
	[Test]
	public async Task ThePortIsWhereTheConnectionServerListens()
	{
		var harness = Create();
		harness.Listeners.Record(4000, 0);

		await Assert.That(harness.Service.Address().Port).IsEqualTo(4000);
	}

	[Test]
	public async Task WithoutHostnameTheWebsitesHostStandsIn()
	{
		var address = Create(hostname: null, website: "https://example.org/wiki").Service.Address();

		await Assert.That(address).IsEqualTo(new ListingAddress("example.org", 4201, true));
	}

	[Test]
	public async Task SubmittingWithNoAddressAsksForHostnameAndSendsNothing()
	{
		var harness = Create(hostname: null);

		var status = await harness.Service.SubmitAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.NotSubmitted);
		await Assert.That(status.Problem).Contains("HOSTNAME");
		await Assert.That(harness.MuIndex.Requests).IsEmpty();
	}

	[Test]
	public async Task AnAcceptedSubmissionIsQueued()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.Accepted,
			"""{"result":"accepted","host":"play.example.org","port":4201,"game":null}""");

		var status = await harness.Service.SubmitAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.Queued);
		await Assert.That(status.Address).IsEqualTo("play.example.org 4201");
		await Assert.That(status.CheckedAt).IsEqualTo(Now);
		var request = harness.MuIndex.Requests.Single();
		await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
		await Assert.That(request.Path).IsEqualTo("/submit.json");
		await Assert.That(request.Body).Contains("\"port\":4201");
	}

	[Test]
	public async Task AListedGameCarriesItsLinksAndWhatMuIndexMeasured()
	{
		var harness = Create();
		harness.MuIndex.Answer = request => request.RequestUri!.AbsolutePath.StartsWith("/api/games/")
			? FakeMuIndex.Json(HttpStatusCode.OK, """
				{"playersNow":12,"playersNowState":"measured","lastReachableAt":"2026-11-30T11:00:00Z"}
				""")
			: FakeMuIndex.Json(HttpStatusCode.OK, $$"""{"result":"listed","host":"play.example.org","port":4201,"game":{{Game}}}""");

		var status = await harness.Service.RefreshAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.Listed);
		await Assert.That(status.GameName).IsEqualTo("Example MUSH");
		await Assert.That(status.PageUrl).IsEqualTo("https://mu-index.test/g/example-mush");
		await Assert.That(status.ClaimUrl).IsEqualTo("https://mu-index.test/g/example-mush/claim");
		await Assert.That(status.PlayersNow).IsEqualTo(12);
		await Assert.That(status.PlayersMeasured).IsTrue();
		await Assert.That(harness.MuIndex.Requests[0].Path).IsEqualTo("/submit.json?host=play.example.org&port=4201");
	}

	[Test]
	public async Task AnOutageKeepsTheLastStateAndSaysWhy()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.Accepted, """{"result":"accepted"}""");
		await harness.Service.SubmitAsync();
		harness.MuIndex.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);

		var status = await harness.Service.RefreshAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.Queued);
		await Assert.That(status.Problem).IsEqualTo("mu*index answered 502 without a result.");
	}

	[Test]
	public async Task TooManySubmissionsKeepsTheLastState()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.Accepted, """{"result":"accepted"}""");
		await harness.Service.SubmitAsync();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.TooManyRequests, """{"result":"too-many"}""");

		var status = await harness.Service.SubmitAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.Queued);
		await Assert.That(status.Problem).Contains("five submissions an hour");
	}

	[Test]
	public async Task AnUndialableAddressIsRefusedAndStaysRefusedUntilSubmittedAgain()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.UnprocessableEntity, """{"result":"undialable"}""");
		await harness.Service.SubmitAsync();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.NotFound, """{"result":"unknown"}""");

		var status = await harness.Service.RefreshAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.Refused);
		await Assert.That(status.Problem).Contains("will not dial");
	}

	[Test]
	public async Task AJsonErrorPageIsNotAnAnswer()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => FakeMuIndex.Json(HttpStatusCode.InternalServerError, """{"title":"Server error"}""");

		var status = await harness.Service.SubmitAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.NotSubmitted);
		await Assert.That(status.Problem).IsEqualTo("mu*index answered 500 without a result.");
	}

	[Test]
	public async Task AMuIndexWithoutTheDoorSaysSo()
	{
		var harness = Create();
		harness.MuIndex.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>") };

		var status = await harness.Service.SubmitAsync();

		await Assert.That(status.State).IsEqualTo(MuIndexListingState.NotSubmitted);
		await Assert.That(status.Problem).IsEqualTo("mu*index does not take submissions from servers yet.");
	}

	[Test]
	public async Task OptingOutSetsTheMsspVariableAndOptingInRemovesIt()
	{
		var harness = Create();

		var optedOut = await harness.Service.SetOptOutAsync(true);
		await Assert.That(optedOut.OptedOut).IsTrue();
		await Assert.That(harness.Options().Mssp.Variables[DirectoryListingService.OptOutVariable]).IsEquivalentTo(["1"]);
		await Assert.That(harness.Options().Mssp.Variables["HOSTNAME"]).IsEquivalentTo(["play.example.org"]);

		var optedIn = await harness.Service.SetOptOutAsync(false);
		await Assert.That(optedIn.OptedOut).IsFalse();
		await Assert.That(harness.Options().Mssp.Variables.ContainsKey(DirectoryListingService.OptOutVariable)).IsFalse();
	}

	[Test]
	public async Task PublishesAndRemovesTheClaimTokenInMssp()
	{
		var harness = Create();

		var published = await harness.Service.SetClaimTokenAsync("  MUIDX-A2B3C4D5E6F7G8H9J2K3 ");

		await Assert.That(published.Expect<MuIndexListingStatus>().ClaimToken).IsEqualTo("muidx-a2b3c4d5e6f7g8h9j2k3");
		await Assert.That(harness.Options().Mssp.Variables[DirectoryListingService.ClaimVariable])
			.IsEquivalentTo(["muidx-a2b3c4d5e6f7g8h9j2k3"]);
		await Assert.That(harness.Options().Mssp.Variables["HOSTNAME"]).IsEquivalentTo(["play.example.org"]);
		await Assert.That((await harness.Service.MuIndexStatusAsync()).ClaimToken).IsEqualTo("muidx-a2b3c4d5e6f7g8h9j2k3");

		var removed = await harness.Service.SetClaimTokenAsync("");

		await Assert.That(removed.Expect<MuIndexListingStatus>().ClaimToken).IsNull();
		await Assert.That(harness.Options().Mssp.Variables.ContainsKey(DirectoryListingService.ClaimVariable)).IsFalse();
	}

	[Test]
	[Arguments("muidx-short")]
	[Arguments("muidx-a2b3c4d5e6f7g8h9j2k1")]
	[Arguments("a2b3c4d5e6f7g8h9j2k3")]
	[Arguments("https://mu-index.com/g/example/claim")]
	public async Task RefusesWhatIsNotAClaimToken(string text)
	{
		var harness = Create();

		var result = await harness.Service.SetClaimTokenAsync(text);

		await Assert.That(result.Expect<SharpMUSH.Library.DiscriminatedUnions.Error<string>>().Value).Contains("muidx-");
		await Assert.That(harness.Options().Mssp.Variables.ContainsKey(DirectoryListingService.ClaimVariable)).IsFalse();
	}
}
