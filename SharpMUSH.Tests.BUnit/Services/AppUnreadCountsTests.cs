using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Applications;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// The applications' unread counts as the nav and the tab's unread mark read them: read again on a timer without a
/// slow read being replaced, and dropped at once when the acting character changes.
/// </summary>
public class AppUnreadCountsTests
{
	/// <summary>Lists one Boards application that keeps an unread count.</summary>
	private sealed class Registry : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new PortalApplication[]
				{
					new("boards", "Boards", "forum", "Page", "http/boards/schema", null, null, "Guest", "Community", [], 30,
						UnreadUrl: "http/boards/unread")
				})
			});
	}

	/// <summary>Answers each unread read only when the test lets it, counting the reads asked for.</summary>
	private sealed class HeldReads(IHttpClientFactory factory) : SchemaAppService(factory, NullLogger<SchemaAppService>.Instance)
	{
		public readonly List<TaskCompletionSource<ApiResult<AppUnread>>> Asked = [];

		public override Task<ApiResult<AppUnread>> GetUnreadAsync(string unreadUrl, ApplicationTraffic? traffic = null)
		{
			var read = new TaskCompletionSource<ApiResult<AppUnread>>(TaskCreationOptions.RunContinuationsAsynchronously);
			lock (Asked) Asked.Add(read);
			return read.Task;
		}

		public int Count
		{
			get { lock (Asked) return Asked.Count; }
		}

		public void Answer(int index, int count)
		{
			lock (Asked) Asked[index].SetResult(new AppUnread(count));
		}
	}

	/// <summary>A clock whose one timer ticks when the test says.</summary>
	private sealed class ManualClock : TimeProvider
	{
		private TimerCallback? _tick;

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			_tick = callback;
			return Substitute.For<ITimer>();
		}

		public void Tick() => _tick!(null);
	}

	private static (AppUnreadCounts Counts, HeldReads Reads, ManualClock Clock, IAccountAuthState Auth, HttpClient Client) Build()
	{
		var client = new HttpClient(new Registry()) { BaseAddress = new Uri("https://game.example/") };
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		// No character yet, so nothing is read until the test starts the first read itself and can await it.
		var auth = Substitute.For<IAccountAuthState>();
		var reads = new HeldReads(factory);
		var clock = new ManualClock();
		var counts = new AppUnreadCounts(new ApplicationRegistryClient(factory, NullLogger<ApplicationRegistryClient>.Instance),
			reads, auth, time: clock);
		return (counts, reads, clock, auth, client);
	}

	/// <summary>Ann plays, and her counts are read and answered with <paramref name="count"/>, to the end of the read.</summary>
	private static async Task FirstRead(AppUnreadCounts counts, HeldReads reads, IAccountAuthState auth, int count)
	{
		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 1, "Ann", "PLAYER", IsActing: true));
		var first = counts.RefreshAsync();
		await Until(() => reads.Count == 1);
		reads.Answer(0, count);
		await first;
	}

	private static async Task Until(Func<bool> condition)
	{
		for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
	}

	[Test]
	public async Task ATick_WhileAReadIsUnanswered_LeavesItToFinish_AndItsCountShows()
	{
		var (counts, reads, clock, auth, client) = Build();
		using var _ = counts;
		using var __ = client;
		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 1, "Ann", "PLAYER", IsActing: true));
		var first = counts.RefreshAsync();
		await Until(() => reads.Count == 1);

		clock.Tick();
		clock.Tick();
		await Task.Delay(50);
		await Assert.That(reads.Count).IsEqualTo(1).Because("a tick does not replace a read still under way");

		reads.Answer(0, 4);
		await first;
		await Assert.That(counts.Count("boards")).IsEqualTo(4);

		clock.Tick();
		await Until(() => reads.Count == 2);
		await Assert.That(reads.Count).IsEqualTo(2).Because("once it finished, the next tick reads again");
	}

	[Test]
	public async Task AnotherCharacter_DropsTheCountsAtOnce_BeforeItsOwnAreRead()
	{
		var (counts, reads, _, auth, client) = Build();
		using var _ = counts;
		using var __ = client;
		await FirstRead(counts, reads, auth, 3);
		await Assert.That(counts.Count("boards")).IsEqualTo(3);
		var changes = 0;
		counts.Changed += () => changes++;

		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(6, 1, "Bea", "PLAYER", IsActing: true));
		auth.ActiveCharacterChanged += Raise.Event<Action>();

		await Assert.That(counts.Count("boards")).IsNull().Because("Ann's count is not Bea's");
		await Assert.That(changes).IsEqualTo(1);

		await Until(() => reads.Count == 2);
		reads.Answer(1, 1);
		await Until(() => counts.Count("boards") is not null);
		await Assert.That(counts.Count("boards")).IsEqualTo(1);
	}
}
