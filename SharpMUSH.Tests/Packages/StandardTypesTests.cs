using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Packages;

/// <summary>The terrain types every tile set can draw, and what a set draws one as that it does not list.</summary>
public class StandardTypesTests
{
	/// <summary>The grounds and buildings MudForge's documentation says it draws, but for its two buildings that say nothing: generic and empty.</summary>
	private const string MudForge =
		"inside building metal city town ruins field hill hills plateau wasteland beach forest lightforest darkforest thickforest jungle taiga "
		+ "swamp marsh mire water river stream swim noswim ocean underwater desert dunes sandy tundra ice mountain rock cave underground catacomb "
		+ "sewer shadow crystal lava air cloud home inn shop smithy temple library barracks stable kitchen bedroom bath cellar hall";

	private static string? Drawn(string type, string set) => StandardTypes.DrawnAs(type, set.Split(' ').Contains);

	[Test]
	public async Task EveryWordMudForgeDrawsIsOne() =>
		await Assert.That(MudForge.Split(' ').Where(word => StandardTypes.Of(word) is null)).IsEmpty();

	[Test]
	public async Task EveryTypeToDrawInsteadIsAStandardOne() =>
		await Assert.That(StandardTypes.All.SelectMany(type => type.Instead).Where(name => StandardTypes.Of(name)?.Name != name)).IsEmpty();

	[Test]
	[Arguments("smithy", "smithy shop town", "smithy")]
	[Arguments("smithy", "forge shop town", "forge")]
	[Arguments("forge", "smithy shop town", "smithy")]
	[Arguments("smithy", "shop town", "shop")]
	[Arguments("smithy", "village", "village")]
	[Arguments("SMITHY", "shop", "shop")]
	[Arguments("stable", "city home", "home")]
	[Arguments("tundra", "rock", "rock")]
	[Arguments("ice", "rock snow", "snow")]
	[Arguments("reactor", "shop town", null)]
	[Arguments("reactor", "reactor", "reactor")]
	[Arguments("kitchen", "water", null)]
	public async Task ASetDrawsTheNearestTypeItHas(string type, string set, string? drawn) =>
		await Assert.That(Drawn(type, set)).IsEqualTo(drawn);
}
