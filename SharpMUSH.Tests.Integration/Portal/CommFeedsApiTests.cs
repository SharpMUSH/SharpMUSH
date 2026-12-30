using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.Portal;

/// <summary>
/// <c>api/comm/feeds</c>: a feed read for the portal by one of its members, through the kind's own
/// <c>FEED`&lt;KIND&gt;`MESSAGE</c> and <c>FEED`&lt;KIND&gt;`WHO</c>.
/// </summary>
[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
public class CommFeedsApiTests(ServerWebAppFactory factory)
{
	private IMediator Mediator => factory.Services.GetRequiredService<IMediator>();
	private IConnectionService ConnectionService => factory.Services.GetRequiredService<IConnectionService>();

	private Task God(string command) =>
		factory.CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain(command)).AsTask();

	private async Task<string> Eval(string expression) =>
		(await factory.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText();

	private async Task<DBRef> NewPlayerAsync(string prefix)
	{
		var number = await TestIsolationHelpers.CreateTestPlayerAsync(factory.Services, Mediator, prefix);
		return (await Mediator.Send(new GetObjectNodeQuery(number))).Expect<SharpPlayer>().Object.DBRef;
	}

	private static T Value<T>(ActionResult<T> result) =>
		result.Value ?? (result.Result is OkObjectResult { Value: T ok } ? ok : throw new InvalidOperationException(
			$"Expected a value, got {result.Result?.GetType().Name ?? "nothing"}."));

	private static async Task IsNotFound<T>(ActionResult<T> result) => await Assert.That(result.Result).IsTypeOf<NotFoundResult>();

	/// <summary>A kind of its own on an object of its own, with a feed <c>3</c> that <paramref name="members"/> are on.</summary>
	private async Task<(string Kind, string Owner)> KindAsync(params DBRef[] members)
	{
		var kind = "k" + Guid.NewGuid().ToString("N")[..10];
		var owner = await Eval($"create({TestIsolationHelpers.GenerateUniqueName("FeedOwner")})");
		await God($"@feed/define {kind}={owner}");
		await God($"@feed/create {kind}/3");
		foreach (var member in members) await God($"@feed/join {kind}/3=#{member.Number}");
		return (kind, owner);
	}

	/// <summary>Names the speaker to a reader only when the line has no alterego; leaves out a line that says skip.</summary>
	private async Task ServeAsync(string kind, string owner)
	{
		await God($$"""&DATA`LINE {{owner}}={"from":"","text":"","fromObjid":""}""");
		await God($"&FEED`{kind}`MESSAGE {owner}=if(strmatch(%<text>,skip),not an object,json_fill(v(DATA`LINE),/from,firstof(%<name>,name(%<speaker>)),/text,%<text> for [name(%<recipient>)],/fromObjid?,if(strlen(%<name>),,%<speaker>)))");
	}

	[Test]
	public async Task Recall_IsWhatTheKindShowsTheReader()
	{
		var reader = await NewPlayerAsync("FeedReader");
		var (kind, owner) = await KindAsync(reader);
		await ServeAsync(kind, owner);
		await God($"@feed/send {kind}/3=hello");
		await God($"@feed/send {kind}/3=skip");
		await God($"@feed/send/as {kind}/3=Nightowl/in the dark");
		var feeds = await PortalControllers.CommFeedsControllerAs(factory, reader);

		var lines = Value(await feeds.Recall(kind, "3", null, null, null, CancellationToken.None));

		await Assert.That(lines.Count).IsEqualTo(2).Because("a line the kind returns no object for is left out");
		await Assert.That(lines[0].Channel).IsEqualTo($"feed {kind}/3");
		await Assert.That(lines[0].From).IsEqualTo("God");
		await Assert.That(lines[0].FromObjid).IsNotNull();
		await Assert.That(lines[0].Text).IsEqualTo($"hello for {await Eval($"name(#{reader.Number})")}");
		await Assert.That(lines[1].From).IsEqualTo("Nightowl");
		await Assert.That(lines[1].FromObjid).IsNull();

		await Assert.That(Value(await feeds.Recall(kind, "3", 1, null, null, CancellationToken.None)).Count).IsEqualTo(1);
		await Assert.That(Value(await feeds.Recall(kind, "3", 1, lines[0].Id - 1, null, CancellationToken.None)).Count).IsEqualTo(2)
			.Because("the line after the mark is further back than the last one");
	}

	[Test]
	public async Task OnlyAMember_AndOnlyOfAServedKind_IsAnswered()
	{
		var member = await NewPlayerAsync("FeedMember");
		var outsider = await NewPlayerAsync("FeedOutsider");
		var (kind, owner) = await KindAsync(member);
		await God($"@feed/send {kind}/3=hello");
		var asMember = await PortalControllers.CommFeedsControllerAs(factory, member);
		await IsNotFound(await asMember.Recall(kind, "3", null, null, null, CancellationToken.None));

		await ServeAsync(kind, owner);
		var asOutsider = await PortalControllers.CommFeedsControllerAs(factory, outsider);
		await IsNotFound(await asOutsider.Recall(kind, "3", null, null, null, CancellationToken.None));
		await IsNotFound(await asOutsider.Who(kind, "3", null, CancellationToken.None));
		await IsNotFound(await asOutsider.Mark(kind, "3", new ReadMarkerUpdate(1, DateTimeOffset.UnixEpoch), null, CancellationToken.None));
		await Assert.That(Value(await asOutsider.Standing(kind, "3", null, CancellationToken.None))).IsEqualTo(new FeedStanding(false, false));

		await God($"@feed/gag {kind}/3=#{member.Number}");
		await Assert.That(Value(await asMember.Standing(kind, "3", null, CancellationToken.None))).IsEqualTo(new FeedStanding(true, true));
	}

	[Test]
	public async Task Who_IsTheKindsOwnList()
	{
		var member = await NewPlayerAsync("FeedWho");
		var (kind, owner) = await KindAsync(member);
		await ServeAsync(kind, owner);
		var feeds = await PortalControllers.CommFeedsControllerAs(factory, member);
		await Assert.That(Value(await feeds.Who(kind, "3", null, CancellationToken.None)).Members).IsEmpty();

		await God($"&FEED`{kind}`WHO {owner}=feedwho({kind}/%<key>)");
		var who = Value(await feeds.Who(kind, "3", null, CancellationToken.None));
		await Assert.That(who.Members.Select(m => m.Objid)).IsEquivalentTo([member.ToString()]);
	}

	/// <summary>The mark moves on, never back or past the newest line, and is listed with the channels' markers.</summary>
	[Test]
	public async Task AMark_MovesOnOnly_AndIsListedWithTheMarkers()
	{
		var member = await NewPlayerAsync("FeedMark");
		var (kind, owner) = await KindAsync(member);
		await ServeAsync(kind, owner);
		await God($"@feed/send {kind}/3=one");
		await God($"@feed/send {kind}/3=two");
		var feeds = await PortalControllers.CommFeedsControllerAs(factory, member);
		var ids = Value(await feeds.Recall(kind, "3", null, null, null, CancellationToken.None)).Select(l => l.Id).ToList();

		await Assert.That(Value(await feeds.Mark(kind, "3", new ReadMarkerUpdate(ids[1], DateTimeOffset.UnixEpoch), null, CancellationToken.None)).LastReadId).IsEqualTo(ids[1]);
		await Assert.That(Value(await feeds.Mark(kind, "3", new ReadMarkerUpdate(ids[0], DateTimeOffset.UnixEpoch), null, CancellationToken.None)).LastReadId).IsEqualTo(ids[1]);
		await Assert.That(Value(await feeds.Mark(kind, "3", new ReadMarkerUpdate(long.MaxValue, DateTimeOffset.UnixEpoch), null, CancellationToken.None)).LastReadId).IsEqualTo(ids[1]);

		var markers = Value(await (await PortalControllers.CommControllerAs(factory, member)).Markers(null, CancellationToken.None));
		await Assert.That(markers.Channels.Single(m => m.Channel == $"feed {kind}/3").LastReadId).IsEqualTo(ids[1]);
	}
}
