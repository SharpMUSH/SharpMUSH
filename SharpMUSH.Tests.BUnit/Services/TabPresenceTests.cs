using Bunit;
using NSubstitute;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// <see cref="TabPresence"/>: the tab tells the browser's other tabs which characters its sessions play, and asks
/// whether another tab plays one (<c>js/tab-presence.js</c>).
/// </summary>
public class TabPresenceTests : BunitContext
{
	private static (CharacterSession Session, IPlayTerminalService Inner) Character(string objid, bool connected)
	{
		var inner = Substitute.For<IPlayTerminalService>();
		inner.IsConnected.Returns(connected);
		inner.Lines.Returns([]);
		inner.Identity.Returns(new TerminalIdentity("acct", objid));
		inner.OobChannels.Returns(new OobChannelStore());
		return (new CharacterSession(new PlayTerminalServiceHost(() => inner), Substitute.For<ICommFeed>(), Substitute.For<IChannelWho>()), inner);
	}

	private IReadOnlyList<string[]> Told() => JSInterop.Invocations
		.Where(i => i.Identifier == "SharpMUSH.TabPresence.set")
		.Select(i => (string[])i.Arguments[0]!)
		.ToList();

	[Test]
	public async Task The_tab_tells_the_others_the_characters_it_plays()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		var (ash, _) = Character("#5:1", connected: true);
		var registry = new CharacterSessionRegistry(ash);

		using var presence = new TabPresence(registry, JSInterop.JSRuntime);

		await Assert.That(presence.Playing).IsEquivalentTo(["#5:1"]);
		await Assert.That(Told().Last()).IsEquivalentTo(["#5:1"]);
	}

	[Test]
	public async Task A_session_that_connects_or_drops_is_told_again()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		var (ash, inner) = Character("#5:1", connected: false);
		var registry = new CharacterSessionRegistry(ash);
		using var presence = new TabPresence(registry, JSInterop.JSRuntime);
		await Assert.That(Told()).IsEmpty();

		inner.IsConnected.Returns(true);
		inner.ConnectionStateChanged += Raise.Event<Action<bool>>(true);
		await Assert.That(Told().Last()).IsEquivalentTo(["#5:1"]);

		inner.IsConnected.Returns(false);
		inner.ConnectionStateChanged += Raise.Event<Action<bool>>(false);
		await Assert.That(Told().Last()).IsEmpty();
	}

	[Test]
	public async Task A_session_opened_later_is_followed_too()
	{
		JSInterop.Mode = JSRuntimeMode.Loose;
		var (ash, _) = Character("#5:1", connected: true);
		var (brin, _) = Character("#6:1", connected: true);
		var registry = new CharacterSessionRegistry(ash, () => brin);
		using var presence = new TabPresence(registry, JSInterop.JSRuntime);

		registry.Open();

		await Assert.That(Told().Last()).IsEquivalentTo(["#5:1", "#6:1"]);
	}

	[Test]
	public async Task Another_tab_playing_the_character_is_found()
	{
		JSInterop.Setup<bool>("SharpMUSH.TabPresence.elsewhere", "#5:1").SetResult(true);
		JSInterop.Setup<bool>("SharpMUSH.TabPresence.elsewhere", "#6:1").SetResult(false);
		JSInterop.SetupVoid("SharpMUSH.TabPresence.set", _ => true);
		var (ash, _) = Character("#7:1", connected: false);
		using var presence = new TabPresence(new CharacterSessionRegistry(ash), JSInterop.JSRuntime);

		await Assert.That(await presence.ElsewhereAsync("#5:1")).IsTrue();
		await Assert.That(await presence.ElsewhereAsync("#6:1")).IsFalse();
	}
}
