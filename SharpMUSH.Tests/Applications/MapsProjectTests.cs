using SharpMUSH.Implementation.Services;
using SharpMUSH.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>Reading and drawing World maps builds on the engine, and the engine works without it.</summary>
public class MapsProjectTests
{
	[Test]
	public async Task TheEngineDoesNotReferToTheMapsProject()
	{
		var engine = typeof(IGameMaps).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name);

		await Assert.That(engine).DoesNotContain(typeof(GameMaps).Assembly.GetName().Name);
	}
}
