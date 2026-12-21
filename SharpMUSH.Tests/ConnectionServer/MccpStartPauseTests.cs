using SharpMUSH.SocketServer.ProtocolHandlers;

namespace SharpMUSH.Tests.ConnectionServer;

/// <summary>
/// SimpleMU 4.4 shows an MCCP2 stream as garbage unless the start marker reaches it in a read of its own (#3166). A
/// client answers DO MCCP2 before its terminal type can arrive, so the pause is spared only to a client that has
/// already named itself as something else.
/// </summary>
public class MccpStartPauseTests
{
	[Test]
	public async Task AClientThatHasNotNamedItselfIsPaused()
		=> await Assert.That(TelnetServer.PausesAfterMccpStart([])).IsTrue();

	[Test]
	[Arguments("SimpleMU")]
	[Arguments("SIMPLEMU")]
	[Arguments("SimpleMU 4.4.0.10")]
	public async Task SimpleMuIsPaused(string name)
		=> await Assert.That(TelnetServer.PausesAfterMccpStart([name, "ANSI"])).IsTrue();

	[Test]
	public async Task AClientNamedAsSomethingElseIsNotPaused()
		=> await Assert.That(TelnetServer.PausesAfterMccpStart(["MUDLET", "ANSI-TRUECOLOR", "MTTS 2349"])).IsFalse();

	[Test]
	public async Task ThePauseIsWithinWhatTheLibraryAllows()
		=> await Assert.That(TelnetServer.MccpStartPause).IsLessThanOrEqualTo(TelnetNegotiationCore.Protocols.MCCPProtocol.MaxMCCP2StartPause);

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheCompressCommandIsTakenOnTheConnectScreen(bool mccp2Running)
		=> await Assert.That(TelnetServer.TakesCompressCommand(null, mccp2Running)).IsTrue();

	[Test]
	public async Task TheCompressCommandGoesToTheGameOnceLoggedIn()
		=> await Assert.That(TelnetServer.TakesCompressCommand(new SharpMUSH.SocketServer.Models.PlayerOutputPreferences(), mccp2Running: true)).IsFalse();

	[Test]
	public async Task AStreamTheCommandStoppedBeforeLoginCanStillBeRestartedAfterIt()
		=> await Assert.That(TelnetServer.TakesCompressCommand(new SharpMUSH.SocketServer.Models.PlayerOutputPreferences(), mccp2Running: false)).IsTrue();
}
