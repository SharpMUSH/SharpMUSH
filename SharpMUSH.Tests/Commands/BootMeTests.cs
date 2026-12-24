using SharpMUSH.Library.Models;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// <c>@boot/me</c> follows PennMUSH's <c>boot_player</c> with <c>idleonly</c> (#3136): the player's least idle
/// connection stays, and only their other connections idle for more than a minute close.
/// </summary>
public class BootMeTests : ServerTestBase
{
	private readonly List<long> _handles = [];

	[After(Test)]
	public async Task Cleanup()
	{
		foreach (var handle in _handles)
			await ConnectionService.Disconnect(handle);
	}

	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, prefix);
		_handles.Add(player.Handle);
		return player;
	}

	private async Task<long> Duplicate(DBRef player, TimeSpan idle)
	{
		var handle = await TestIsolationHelpers.ConnectTestHandleAsync(ConnectionService, player);
		_handles.Add(handle);
		SetIdle(handle, idle);
		return handle;
	}

	private void SetIdle(long handle, TimeSpan idle)
		=> ConnectionService.Update(handle, "LastConnectionSignal",
			(DateTimeOffset.UtcNow - idle).ToUnixTimeMilliseconds().ToString());

	private bool Connected(long handle) => ConnectionService.Get(handle) is not null;

	private async Task<string> BootMe(TestIsolationHelpers.TestPlayer player)
	{
		var before = Notifications.CountFor(player.DbRef);
		await CmdAs(player.DbRef, player.Handle, "@boot/me");
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	[Test]
	public async Task ALoneConnectionSurvives()
	{
		var player = await Player("BootMeAlone");

		var heard = await BootMe(player);

		await Assert.That(Connected(player.Handle)).IsTrue();
		await Assert.That(heard).Contains("None of your connections are idle. If you want to quit, use QUIT.");
	}

	[Test]
	public async Task RecentlyActiveDuplicatesSurvive()
	{
		var player = await Player("BootMeRecent");
		var other = await Duplicate(player.DbRef, TimeSpan.FromSeconds(30));

		await BootMe(player);

		await Assert.That(Connected(player.Handle)).IsTrue();
		await Assert.That(Connected(other)).IsTrue();
	}

	[Test]
	public async Task OnlyTheIdleDuplicateCloses()
	{
		var player = await Player("BootMeIdle");
		var recent = await Duplicate(player.DbRef, TimeSpan.FromSeconds(30));
		var idle = await Duplicate(player.DbRef, TimeSpan.FromMinutes(2));

		var heard = await BootMe(player);

		await Assert.That(Connected(player.Handle)).IsTrue();
		await Assert.That(Connected(recent)).IsTrue();
		await Assert.That(Connected(idle)).IsFalse();
		await Assert.That(heard).Contains("You boot an idle self.");
	}

	/// <summary>Judged on fixed idle times, so how long the test takes cannot move a connection past the minute.</summary>
	[Test]
	public async Task OnlyConnectionsPastTheMinuteClose()
	{
		var closed = SharpMUSH.Implementation.Commands.Commands.IdleSelves(
		[
			(1, TimeSpan.Zero),
			(2, TimeSpan.FromSeconds(59)),
			(3, TimeSpan.FromSeconds(60)),
			(4, TimeSpan.FromSeconds(61))
		]);

		await Assert.That(closed).IsEquivalentTo([4L]);
	}

	[Test]
	public async Task APlayerWithNoConnectionsHasNoneToClose()
		=> await Assert.That(SharpMUSH.Implementation.Commands.Commands.IdleSelves([])).IsEmpty();

	[Test]
	public async Task AnotherPlayersConnectionsAreUntouched()
	{
		var player = await Player("BootMeSelf");
		var stranger = await Player("BootMeStranger");
		SetIdle(stranger.Handle, TimeSpan.FromMinutes(5));

		await BootMe(player);

		await Assert.That(Connected(stranger.Handle)).IsTrue();
	}
}
