using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;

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

	/// <summary>gmcp-mudforge sends MudForge a ground for each word it does not know, so every standard word has one.</summary>
	[Test]
	public async Task MudForgeIsToldTheGroundForEveryOtherWord()
	{
		var package = new PackageManifestService().ParseManifest(BundledPackages.ManifestYaml("gmcp-mudforge")).Expect<ParsedPackageManifest>().Manifest;
		string Value(string name) => package.Objects.Single(o => o.Attributes.ContainsKey(name)).Attributes[name].Value;
		var known = Value("DATA`TERRAINS").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var told = JsonSerializer.Deserialize<Dictionary<string, string>>(Value("DATA`MUDFORGE`TERRAINS"))!;

		await Assert.That(StandardTypes.All.SelectMany(type => type.Words).Except(known).Except(told.Keys)).IsEmpty();
		await Assert.That(told.Values.Except(known)).IsEmpty();
	}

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

	[Test]
	[Arguments("city", "town village", "street road", "town")]
	[Arguments("city", "forest", "street road", "street")]
	[Arguments("street", "town village", "street road", "street")]
	public async Task AGroundNearATypeComesBeforeARoad(string type, string grounds, string ways, string drawn) =>
		await Assert.That(StandardTypes.DrawnAs(type, grounds.Split(' ').Contains, ways.Split(' ').Contains)).IsEqualTo(drawn);
}
