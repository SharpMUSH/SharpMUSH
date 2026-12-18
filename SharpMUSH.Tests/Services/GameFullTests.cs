using System.Collections.Concurrent;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <c>max_logins</c>: PennMUSH's <c>dump_messages</c> (<c>src/bsd.c</c>) counts every connection with a player
/// logged in, and the login being made, so with a limit of 2 the third login is the first refused.
/// </summary>
public class GameFullTests
{
	private static IConnectionService Connections(int loggedIn, int atLoginScreen)
	{
		var connections = Substitute.For<IConnectionService>();
		var all = Enumerable.Range(0, loggedIn).Select(n => Connection(n, new DBRef(1000 + n)))
			.Concat(Enumerable.Range(loggedIn, atLoginScreen).Select(n => Connection(n, null)))
			.ToArray();
		connections.GetAll().Returns(_ => all.ToAsyncEnumerable());
		return connections;
	}

	private static IConnectionService.ConnectionData Connection(long handle, DBRef? player)
		=> new(handle, player, player is null ? IConnectionService.ConnectionState.Connected : IConnectionService.ConnectionState.LoggedIn,
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string>());

	[Test]
	[Arguments(0, 0u, false)]
	[Arguments(500, 0u, false)]
	[Arguments(1, 2u, false)]
	[Arguments(2, 2u, true)]
	[Arguments(3, 2u, true)]
	public async Task FullOnceTheLimitHasAPlayerEach(int loggedIn, uint maxLogins, bool full)
		=> await Assert.That(await ConnectedPlayers.IsGameFullAsync(Connections(loggedIn, 0), maxLogins)).IsEqualTo(full);

	[Test]
	public async Task ConnectionsAtTheLoginScreenDoNotCount()
		=> await Assert.That(await ConnectedPlayers.IsGameFullAsync(Connections(1, 5), 2)).IsFalse();
}
