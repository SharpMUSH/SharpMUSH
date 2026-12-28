using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Tests.WorldPlugin.Tabletop;

/// <summary>Who reads a line about what a browser draws.</summary>
public class TabletopLiveTests
{
	private static readonly DBRef Ann = new(7, 1);

	private static IConnectionService.ConnectionData Connection(long handle, string type, bool dropped = false) =>
		new(handle, Ann, IConnectionService.ConnectionState.LoggedIn, _ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8,
			new ConcurrentDictionary<string, string> { ["ConnectionType"] = type, ["Detached"] = dropped ? long.MaxValue.ToString() : "0" });

	[Test]
	[Arguments(false, 0)]
	[Arguments(true, 1)]
	public async Task ALineIsLeftOutOnlyWhileABrowserIsThereToDrawIt(bool dropped, int lines)
	{
		var connections = Substitute.For<IConnectionService>();
		connections.Get(Ann).Returns(_ => new[] { Connection(1, "telnet"), Connection(2, "websocket", dropped) }.ToAsyncEnumerable());
		var notify = Substitute.For<INotifyService>();
		var live = new TabletopLive(connections, Substitute.For<IMessageBus>(), notify, TimeProvider.System, NullLogger<TabletopLive>.Instance);
		live.Watches("5/2", Ann);

		await live.TellAsync("5/2", Ann, "The Old Crypt", "Mira is at 2,1.", drawn: true);

		await Assert.That(notify.ReceivedCalls().Count()).IsEqualTo(lines);
	}
}
