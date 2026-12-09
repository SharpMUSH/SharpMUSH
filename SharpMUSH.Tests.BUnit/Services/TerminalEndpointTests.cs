using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

public class TerminalEndpointTests
{
	[Test]
	[Arguments("https://localhost:7102/")]
	[Arguments("http://localhost:5284/")]
	[Arguments("https://localhost:8081/")]
	[Arguments("http://localhost:8080/")]
	public async Task TheDevLaunchProfilesUseTheDevConnectionServer(string portal) =>
		await Assert.That(TerminalEndpoint.Resolve(portal)).IsEqualTo("ws://localhost:4202/ws");

	[Test]
	[Arguments("http://localhost:28000/", "ws://localhost:28000/ws")]
	[Arguments("http://127.0.0.1:8000/play", "ws://127.0.0.1:8000/ws")]
	[Arguments("https://localhost/", "wss://localhost/ws")]
	[Arguments("https://mush.sharpmush.com/", "wss://mush.sharpmush.com/ws")]
	[Arguments("http://192.168.1.20:8000/", "ws://192.168.1.20:8000/ws")]
	public async Task AnyOtherPortalUsesItsOwnFrontDoor(string portal, string expected) =>
		await Assert.That(TerminalEndpoint.Resolve(portal)).IsEqualTo(expected);
}
