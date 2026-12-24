using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using static SharpMUSH.Tests.Packages.TileMapFixture;

namespace SharpMUSH.Tests.Packages;

/// <summary>Kinds of map layer that a package brings (<c>map_layers:</c>, format 1.34): the manifest, their pictures, and what the game keeps of them.</summary>
public class MapLayerPackageTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();
	private IPackageRegistryService Registry => WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();

	private const string Petals = """
		  - id: petals
		    name: Cherry blossom
		    lies: anywhere
		    fields: [colour, { id: strength, default: 70 }, wind, { id: pace, name: Pace, type: number, least: 0.5, most: 3, step: 0.1, default: 1 }]
		    parts:
		      - { draw: tint, set: { colour: "#ffe0ea", strength: 20 } }
		      - draw: particles
		        picture: { file: art/petal.png, frames: 4 }
		        set: { size: 4, fall: { from: pace } }
		""";

	private static string Manifest(string layers = Petals, string id = "blossom", string version = "1.0.0", string format = "1.34", string extra = "") => $"""
		format: "{format}"
		package: {id}
		title: Blossom
		version: "{version}"
		{extra}
		map_layers:
		{layers}
		""";

	private static List<string> Errors(string yaml) => Parse(yaml) is PackageManifestFailure failure
		? [.. failure.Issues.Where(issue => issue.Severity == PackageManifestIssueSeverity.Error).Select(issue => $"{issue.Path}: {issue.Message}")] : [];

	private static Dictionary<string, byte[]> Art(int width = 8, int height = 32) => new() { ["art/petal.png"] = Png(width, height, (_, _) => 0xF0A0B0) };

	private static async Task<Result<PackageManifest>> WithArtAsync(string yaml, Dictionary<string, byte[]> art) =>
		await PackageThemeFiles.LoadAsync(Parse(yaml).Expect<ParsedPackageManifest>().Manifest, new Files(art));

	[Test]
	public async Task APackageMayBringKindsOfLayerAndNothingElse()
	{
		var parsed = Parse(Manifest()).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Select(issue => issue.Message)).IsEmpty();
		var petals = parsed.Manifest.PackagedMapLayers.Single();
		await Assert.That((petals.Id, petals.Name, petals.Ground)).IsEqualTo(("petals", "Cherry blossom", MapLayerGround.Anywhere));
		await Assert.That(petals.Fields.Select(field => field.Id).ToArray()).IsEquivalentTo(["colour", "strength", "wind", "pace"]);
		await Assert.That(petals.Field("strength")!.Default!.Value.Number).IsEqualTo(70);
		var drawn = petals.Parts[1];
		await Assert.That((drawn.Picture!.File, drawn.Picture.Frames, drawn.From["fall"])).IsEqualTo(("art/petal.png", 4, "pace"));
		var layer = MapLayerSpec.Read("""{"kind":"petals","pace":2}""", new MapLayerKinds([petals])).Expect<MapLayerSpec>();
		await Assert.That((drawn.Of(layer)["fall"].Number, drawn.Of(layer)["size"].Number)).IsEqualTo((2, 4));
	}

	[Test]
	public async Task WhatIsReadIsWrittenAndStoredWhole()
	{
		var manifest = (await WithArtAsync(Manifest(), Art())).Expect<PackageManifest>();

		var written = Parse(PackageManifestWriter.Write(manifest)).Expect<ParsedPackageManifest>().Manifest.PackagedMapLayers.Single();
		var stored = PackageMapLayersJson.FromJson(PackageMapLayersJson.ToJson(manifest.MapLayers)).Single();
		var snapshot = JsonSerializer.Deserialize<MapLayerKind>(JsonSerializer.Serialize(manifest.PackagedMapLayers.Single()))!;

		await Assert.That(Text(written, false)).IsEqualTo(Text(manifest.PackagedMapLayers.Single(), false));
		await Assert.That(Text(stored, true)).IsEqualTo(Text(manifest.PackagedMapLayers.Single(), true));
		await Assert.That(Text(snapshot, true)).IsEqualTo(Text(stored, true));

		static string Text(MapLayerKind kind, bool pictures) => MapLayerKindJson.Write(kind, pictures).ToJsonString();
	}

	[Test]
	[Arguments("draw: tint", "draw: shader", "'draw' is one of glow, haze, tint, flock, particles, plume, flash, backdrop, ground.")]
	[Arguments("draw: tint, set: { colour: \"#ffe0ea\", strength: 20 }", "draw: script", "Only a plugin draws with a script")]
	[Arguments("size: 4,", "sized: 4,", "'sized' is not part of a 'particles'")]
	[Arguments("size: 4,", "size: 4000,", "'size' is a number from")]
	[Arguments("from: pace", "from: speed", "'fall' is from 'speed', which is no field of this kind.")]
	[Arguments("fall: { from: pace }", "fall: 1", "The field 'pace' sets nothing")]
	[Arguments("least: 0.5, most: 3,", "least: 0.5, most: 5000,", "The field 'pace' does not fit 'fall' of 'particles'")]
	[Arguments("[colour,", "[tone,", "The field 'tone' needs a 'type'")]
	[Arguments("lies: anywhere", "lies: nowhere", "'lies' is one of level, anywhere, places.")]
	[Arguments("id: petals", "id: other/petals", "'id' is the kind's own name")]
	[Arguments("art/petal.png", "../petal.png", "'../petal.png' is not the path of a PNG or WebP picture in the package.")]
	[Arguments("frames: 4", "frames: 40", "'frames' is a")]
	public async Task AMistakeIsNamed(string good, string bad, string message)
	{
		await Assert.That(Petals).Contains(good);
		await Assert.That(Errors(Manifest(Petals.Replace(good, bad))).Single()).Contains(message).And.StartsWith("map_layers[0]: ");
	}

	[Test]
	public async Task OnlySoftcodeAndTileMapPackagesOfThisFormatHaveThem()
	{
		await Assert.That(Errors(Manifest(extra: "kind: wiki"))).Contains("map_layers: Only a softcode or a tile map package has 'map_layers'.");
		await Assert.That(Errors(Manifest(Petals + "\n" + Petals)).Single()).IsEqualTo("map_layers[1]: The kind 'petals' is listed twice.");
		await Assert.That(Parse(TileMapFixture.Manifest(format: "\"1.34\"", extra: "map_layers:\n" + Petals)).Expect<ParsedPackageManifest>().Manifest.PackagedMapLayers.Count).IsEqualTo(1);
		var old = Parse(Manifest(format: "1.33", extra: "objects:\n  - { ref: a, type: thing, name: A }")).Expect<ParsedPackageManifest>();
		await Assert.That(old.Warnings.Select(issue => issue.Message)).Contains("'map_layers' needs format 1.34 or later and is ignored; set format: \"1.34\".");
	}

	[Test]
	[Arguments(8, 30, "art/petal.png is 30 pixels high, which is not 4 frames of one height.")]
	[Arguments(200, 32, "art/petal.png is 200 by 32 pixels; a frame is at most 128 by 128.")]
	public async Task APictureThatCannotBeCutIntoItsFramesIsRefused(int width, int height, string message) =>
		await Assert.That((await WithArtAsync(Manifest(), Art(width, height))).Expect<Error<string>>().Value).Contains(message);

	[Test]
	public async Task APictureThatIsMissingOrNotAPngIsRefused()
	{
		await Assert.That((await WithArtAsync(Manifest(), [])).Expect<Error<string>>().Value).IsEqualTo("Map layers cannot be used: petals: art/petal.png is not in the package.");
		await Assert.That((await WithArtAsync(Manifest(), new() { ["art/petal.png"] = new byte[40_000] })).Expect<Error<string>>().Value).Contains("art/petal.png is larger than 32 KB.");
		await Assert.That((await WithArtAsync(Manifest(), new() { ["art/petal.png"] = "<svg/>"u8.ToArray() })).Expect<Error<string>>().Value).Contains("petals: ");
	}

	private static string NewId() => "petals-" + new string([.. TestIsolationHelpers.GenerateUniqueName("s").Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant();

	[Test]
	public async Task TheGameKeepsThemThroughAnUpgradeARollbackAndUntilTheUninstall()
	{
		var id = NewId();
		var plain = "\n  - { id: dusk, lies: anywhere, fields: [strength], parts: [{ draw: tint }] }";
		async Task ApplyAsync(string version, string layers) => (await Installer.ApplyAsync((await WithArtAsync(Manifest(layers, id, version), Art())).Expect<PackageManifest>(),
			new(new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{id}/", "commit-" + version, "main"), new Dictionary<string, string>(), []))).Expect<PackageApplyResult>();
		async Task<string[]> KeptAsync() => [.. PackageMapLayersJson.FromJson((await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>().MapLayers).Select(kind => kind.Id)];

		await ApplyAsync("1.0.0", Petals);
		await Assert.That(await KeptAsync()).IsEquivalentTo(["petals"]);
		var plan = await Installer.PlanAsync(Parse(Manifest(plain, id, "1.1.0")).Expect<ParsedPackageManifest>().Manifest);
		await Assert.That(plan.MapLayers!.Select(change => (change.Kind.Id, change.Action))).IsEquivalentTo([("dusk", PackageThemeAction.Add), ("petals", PackageThemeAction.Remove)]);
		await ApplyAsync("1.1.0", plain);
		await Assert.That(await KeptAsync()).IsEquivalentTo(["dusk"]);
		(await Installer.RollbackAsync(id, 1)).Expect<PackageRollbackResult>();
		await Assert.That(await KeptAsync()).IsEquivalentTo(["petals"]);
		await Assert.That(PackageMapLayersJson.FromJson((await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>().MapLayers).Single().Parts[1].Picture!.Content).IsNotNull();
		(await Installer.UninstallAsync(id)).Expect<Success>();
		await Assert.That(await Registry.GetInstalledPackageAsync(id) is NotFound).IsTrue();
	}

	[Test]
	[Arguments("engine/map-effect", "engine/map-effect takes a plugin's types.")]
	[Arguments("engine/map-layer", null)]
	public async Task SoftcodeFillsTheSlotForLayersAndNotTheOneForScripts(string slot, string? problem)
	{
		var errors = Errors($"""
			format: "1.34"
			package: tides
			title: Tides
			version: "1.0.0"
			objects:
			  - {"{"} ref: store, type: thing, name: Tides, attributes: {"{"} LAYER: "none" {"}"} {"}"}
			contributes:
			  - {"{"} slot: {slot}, object: store, attribute: LAYER {"}"}
			""");

		await Assert.That(errors.Count).IsEqualTo(problem is null ? 0 : 1);
		if (problem is not null) await Assert.That(errors.Single()).EndsWith(problem);
	}
}
