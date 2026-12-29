using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Guards the bundled-package wiring: every entry in <see cref="BundledPackages.All"/> must have
/// its manifest embedded in the server assembly and parse cleanly, because a missing
/// EmbeddedResource or a manifest typo only surfaces at first boot (as softcode that silently
/// never installs).
/// </summary>
public class BundledPackagesTests
{
	private readonly PackageManifestService _manifests = new();

	[Test]
	public async Task EveryBundledPackage_HasAnEmbeddedManifestThatParses()
	{
		foreach (var descriptor in BundledPackages.All)
		{
			var yaml = BundledPackages.ManifestYaml(descriptor.PackageId);
			var parsed = _manifests.ParseManifest(yaml).Expect<ParsedPackageManifest>($"bundled manifest '{descriptor.PackageId}' must parse");
			await Assert.That(parsed.Manifest.Name).IsEqualTo(descriptor.PackageId);
			await Assert.That(parsed.Manifest.Title).IsNotNull().And.IsNotEmpty();
		}
	}

	/// <summary>An imported game keeps its own Master Room, which is seldom #2: commands left in #2 answer nobody.</summary>
	[Test]
	public async Task NoBundledPackage_MovesItsObjectsToAFixedDbref()
	{
		foreach (var descriptor in BundledPackages.All)
		{
			var moves = System.Text.RegularExpressions.Regex.Matches(
				BundledPackages.ManifestYaml(descriptor.PackageId), @"@tel\w*(/\w+)*\s+(me|%!|\{\{[^}]+\}\})\s*=\s*#\d+").Select(move => move.Value);
			await Assert.That(moves).IsEmpty().Because($"{descriptor.PackageId} must use config(master_room)");
		}
	}

	/// <summary>
	/// room-contents is the softcode behind the portal's Play sidebar: it attaches the
	/// ROOM`CONTENTS handler to the configured event_handler object. Before it was bundled the
	/// handler shipped as documentation only, so a stock server emitted no room.contents /
	/// room.exits pushes at all and the sidebar had no data source.
	/// </summary>
	[Test]
	public async Task RoomContents_AttachesTheRoomContentsHandlerToTheEventHandler()
	{
		var parsed = _manifests.ParseManifest(BundledPackages.ManifestYaml("room-contents")).Expect<ParsedPackageManifest>();

		var handler = parsed.Manifest.Objects.Single();
		await Assert.That(handler.Target).IsEqualTo(new PackageRef(PackageRefKind.WellKnown, "event_handler"));
		await Assert.That(handler.Attributes.Keys).Contains("ROOM`CONTENTS`ROOMCONTENTS");
	}

	/// <summary>
	/// An attach-mode bundled package must declare the handler it attaches to, or bootstrap
	/// would try to install it on a game that has no target for its {{$...}} target ref.
	/// </summary>
	[Test]
	public async Task AttachModePackages_DeclareTheHandlerTheyTarget()
	{
		foreach (var descriptor in BundledPackages.All)
		{
			// Assert the parse rather than assuming it: reaching AsT0 on a failed parse throws an
			// opaque InvalidOperationException, and this test would silently depend on running after
			// EveryBundledPackage_HasAnEmbeddedManifestThatParses to get a readable failure.
			var parsed = _manifests.ParseManifest(BundledPackages.ManifestYaml(descriptor.PackageId)).Expect<ParsedPackageManifest>($"bundled manifest '{descriptor.PackageId}' must parse");

			var manifest = parsed.Manifest;

			var expected = descriptor.Requires switch
			{
				BundledPackageHandler.Http => WellKnownRefs.HttpHandler,
				BundledPackageHandler.Event => WellKnownRefs.EventHandler,
				_ => null
			};

			var wellKnownTargets = manifest.Objects
				.Where(o => o.Target is { Kind: PackageRefKind.WellKnown })
				.Select(o => o.Target!.Name)
				.ToList();

			if (expected is null)
			{
				await Assert.That(wellKnownTargets)
					.DoesNotContain(WellKnownRefs.HttpHandler)
					.And.DoesNotContain(WellKnownRefs.EventHandler);
			}
			else
			{
				await Assert.That(wellKnownTargets)
					.Contains(expected)
					.Because($"{descriptor.PackageId} is declared as attaching to {expected}");
			}
		}
	}

	/// <summary>
	/// Shipping a package in the image and installing it into every game are separate decisions.
	/// This pins the set that first boot creates: a package added to the catalogue must opt in
	/// explicitly, so the next application to ship cannot appear in every game by accident.
	/// </summary>
	[Test]
	public async Task FirstBootInstalls_OnlyTheFlaggedDefaults()
	{
		var installed = BundledPackages.All
			.Where(d => d.InstallAtFirstBoot)
			.Select(d => d.PackageId);

		await Assert.That(installed).IsEquivalentTo(new[]
		{
			"http-handler", "profile-handler", "room-contents", "comm-feed", "plus-help", "plus-config", "scene", "scene-help", "scene-config", "scene-here",
			"typing", "typing-help", "typing-config", "typing-scene", "onboarding", "onboarding-help", "onboarding-config", "messages"
		});
	}

	/// <summary>
	/// The list is walked in order by the offline catalogue and by first-boot install, so a
	/// dependency has to precede its dependents. plus-help is the first bundled package another
	/// bundled package depends on — scene-help and wiki-reader attach their <c>SRC</c> help registration
	/// to its librarian, which does not exist until plus-help is installed.
	/// </summary>
	[Test]
	public async Task ADependencyPrecedesItsDependents()
	{
		var order = BundledPackages.All.Select(d => d.PackageId).ToList();

		await Assert.That(order.IndexOf("plus-help")).IsLessThan(order.IndexOf("scene-help"));
		await Assert.That(order.IndexOf("scene")).IsLessThan(order.IndexOf("scene-help"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("scene-config"));
		await Assert.That(order.IndexOf("scene")).IsLessThan(order.IndexOf("scene-config"));
		await Assert.That(order.IndexOf("plus-help")).IsLessThan(order.IndexOf("wiki-reader"));
		await Assert.That(order.IndexOf("plus-help")).IsLessThan(order.IndexOf("plus-config"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("who-where"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("finger"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("info"));
		await Assert.That(order.IndexOf("plus-help")).IsLessThan(order.IndexOf("onboarding-help"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("onboarding-config"));
		await Assert.That(order.IndexOf("chargen")).IsLessThan(order.IndexOf("onboarding-chargen"));
		await Assert.That(order.IndexOf("autoset")).IsLessThan(order.IndexOf("autoset-help"));
		await Assert.That(order.IndexOf("plus-help")).IsLessThan(order.IndexOf("autoset-help"));
		await Assert.That(order.IndexOf("plus-config")).IsLessThan(order.IndexOf("autoset-config"));
	}

	/// <summary>
	/// The catalogue is walked in order, so every package comes after all the bundled packages it depends on, and a
	/// bridge can install as soon as the last of the packages it joins has.
	/// </summary>
	[Test]
	public async Task EveryPackage_ComesAfterWhatItDependsOn()
	{
		var order = BundledPackages.All.Select(d => d.PackageId).ToList();

		foreach (var descriptor in BundledPackages.All)
		{
			foreach (var dependency in BundledPackages.Dependencies(descriptor.PackageId, _manifests))
			{
				await Assert.That(order.IndexOf(dependency)).IsLessThan(order.IndexOf(descriptor.PackageId))
					.Because($"{descriptor.PackageId} depends on {dependency}");
			}
		}
	}

	/// <summary>
	/// A package does not depend on +help or +config: a bridge joins them, so a game without either still runs it.
	/// plus-config keeps its own topics in +help, and wiki-reader's whole job is putting the wiki into +help;
	/// plus-help-wiki's is keeping +help's topics on the wiki.
	/// A bridge joins at least two packages, which is what it waits for; a tile map package waits for the World map alone.
	/// </summary>
	[Test]
	public async Task OnlyBridges_DependOnHelpOrConfig()
	{
		string[] exempt = ["plus-config", "wiki-reader", "plus-help-wiki"];
		// Staff install a system's -help-wiki package by hand, so none is a bridge.
		foreach (var descriptor in BundledPackages.All.Where(d => !exempt.Contains(d.PackageId) && !d.PackageId.EndsWith("-help-wiki", StringComparison.Ordinal)))
		{
			var dependencies = BundledPackages.Dependencies(descriptor.PackageId, _manifests).ToList();
			if (dependencies.Any(dependency => dependency is "plus-help" or "plus-config"))
			{
				await Assert.That(descriptor.Bridge).IsTrue()
					.Because($"{descriptor.PackageId} depends on +help or +config, so it must be a bridge");
			}

			if (descriptor.Bridge && !IsTileMap(descriptor.PackageId))
			{
				await Assert.That(dependencies.Count).IsGreaterThanOrEqualTo(2)
					.Because($"{descriptor.PackageId} is a bridge, so it joins two packages");
			}
		}
	}

	/// <summary>
	/// A package the catalogue installs as a bridge says so in its manifest (format 1.20 <c>bridge: true</c>), so the
	/// package library groups it under its package as it does a bridge from a remote. A manifest may call itself a
	/// bridge without the catalogue installing it on its own, as onboarding-chargen does. Tile map packages come with the
	/// World map and join nothing.
	/// </summary>
	[Test]
	public async Task EveryBridge_SaysSoInItsManifest()
	{
		foreach (var descriptor in BundledPackages.All.Where(d => d.Bridge && !IsTileMap(d.PackageId)))
		{
			var manifest = _manifests.ParseManifest(BundledPackages.ManifestYaml(descriptor.PackageId))
				.Expect<ParsedPackageManifest>($"bundled manifest '{descriptor.PackageId}' must parse").Manifest;
			await Assert.That(manifest.Bridge).IsTrue()
				.Because($"{descriptor.PackageId} installs as a bridge, so its manifest must say bridge: true");
		}
	}

	/// <summary>
	/// Whether a special building gets the picture of the town's houses, or only ground such as a paved lot. A camp may look like houses,
	/// since people live there, and a harbour may be water.
	/// </summary>
	private static bool AsPlainTown(PackageTileMapSpec set, string building) =>
		StandardTypes.DrawnAs(building, word => Ground(set, word) is not null) is { } drawn && building != "harbour"
		&& (TileCategories.IsTerrain(Ground(set, drawn)?.Category ?? "") || building != "camp" && StandardTypes.Of(drawn)?.Name is "town" or "city" or "building" or "inside");

	/// <summary>The buildings that a street or one of its bridges does not run up to: each of them with the building it misses. A street may pass a landmark such as a statue, a ruin or a wreck.</summary>
	private static IEnumerable<string> Unreached(PackageTileMapSpec set) =>
		from way in set.Ways
		where way.Types.Any(type => type is "road" or "alley" or "avenue")
		from building in set.Grounds
		where building.Category is "homes" or "buildings" && building.Types.Count > 0 && building.Wall is null && !way.Joins.Contains(building.Id)
		select $"{way.Id} to {building.Id}";

	private static TileGroundSpec? Ground(PackageTileMapSpec set, string word) => set.Grounds.FirstOrDefault(ground => ground.Types.Contains(word));

	private bool IsTileMap(string packageId)
		=> _manifests.ParseManifest(BundledPackages.ManifestYaml(packageId)) is ParsedPackageManifest { Manifest.Kind: PackageKind.TileMap };

	/// <summary>
	/// Every tile map package comes with the World map, carries every picture it names, and its sets can be drawn. Between
	/// them the sets suit every genre and subgenre MSSP lists.
	/// </summary>
	[Test]
	public async Task TileMapPackages_AreWholeAndCoverEveryGenre()
	{
		var tiles = TileMapPackageTests.TileMapsInMemory();
		var genres = new HashSet<string>(StringComparer.Ordinal);
		foreach (var descriptor in BundledPackages.All.Where(d => IsTileMap(d.PackageId)))
		{
			await Assert.That(descriptor.Bridge).IsTrue().Because($"{descriptor.PackageId} must come with the World map");
			await Assert.That(BundledPackages.Dependencies(descriptor.PackageId, _manifests)).IsEquivalentTo(["world-map"]);
			var parsed = _manifests.ParseManifest(BundledPackages.ManifestYaml(descriptor.PackageId)).Expect<ParsedPackageManifest>();
			await Assert.That(parsed.Warnings).IsEmpty();
			var loaded = (await PackageThemeFiles.LoadAsync(parsed.Manifest, BundledPackages.Files(descriptor.PackageId))).Expect<PackageManifest>();
			foreach (var set in loaded.PackagedTileMaps)
			{
				var ready = tiles.Compile(set);
				var stored = PackageManifestService.ReadTileMap(set.Source).Expect<PackageTileMapSpec>();
				await Assert.That(tiles.Compile(stored with { Files = set.Files }).Expect<TileSet>().Version).IsEqualTo(ready.Expect<TileSet>().Version).Because($"{descriptor.PackageId}/{set.Id} must be the same set after it is stored");
				await Assert.That(ready is TileSet).IsTrue().Because($"{descriptor.PackageId}/{set.Id}: {(ready is Error<string> error ? error.Value : "")}");
				await Assert.That(StandardTypes.All.SelectMany(type => type.Words).Where(word => ready.Expect<TileSet>().Code(word) < 0)).IsEmpty()
					.Because($"{descriptor.PackageId}/{set.Id} must draw every standard type");
				await Assert.That(set.Rooms).IsNotNull().Because($"{descriptor.PackageId}/{set.Id} must draw maps of rooms too");
				await Assert.That(RoomPlanTests.Undrawn(ready.Expect<TileSet>())).IsEmpty().Because($"{descriptor.PackageId}/{set.Id}");
				await Assert.That(RoomPlanTests.Misplaced(ready.Expect<TileSet>())).IsEmpty().Because($"{descriptor.PackageId}/{set.Id} draws these on other ground than the room's terrain");
				if (set.Rooms is { Indoors: false } rooms)
					await Assert.That(set.Grounds.Where(ground => ground.Category == "homes").Select(ground => ground.Id).Except(rooms.Buildings)).IsEmpty()
						.Because($"{descriptor.PackageId}/{set.Id} must list its homes under `buildings`, or they stand in the middle of the street, off the paving");
				if (set.Rooms is { Indoors: false } && set.Grounds.Any(ground => ground.Category == "homes"))
				{
					string[] outdoors = ["wall", "gatehouse", "wall-tower", "boat", "road", "alley", "avenue", "stairs-up", "stairs-down"];
					await Assert.That(outdoors.Where(word => ready.Expect<TileSet>().Code(word) < 0)).IsEmpty()
						.Because($"{descriptor.PackageId}/{set.Id} would leave a hole in the map where these are painted");
					await Assert.That(Unreached(set)).IsEmpty().Because($"the roads of {descriptor.PackageId}/{set.Id} would stop short of these buildings");
				}

				if (set.Grounds.Any(ground => ground.Category == "homes"))
					await Assert.That(TownKinds.All.SelectMany(kind => kind.Buildings).Distinct().Where(building => AsPlainTown(set, building))).IsEmpty()
						.Because($"{descriptor.PackageId}/{set.Id} would draw these special buildings as ordinary houses");
				genres.UnionWith(set.Genres);
				await Assert.That(set.Grounds.Where(ground => ground.Category is null).Select(ground => ground.Id)).IsEmpty().Because($"every ground of {descriptor.PackageId}/{set.Id} names its category");
				await Assert.That(PicturesWithoutCategory(set)).IsEmpty().Because($"every picture of {descriptor.PackageId}/{set.Id} has a category");
			}
		}

		string[] listed = [.. MsspCatalog.Find("GENRE")!.Choices, .. MsspCatalog.Find("SUBGENRE")!.Choices];
		await Assert.That(genres).IsEquivalentTo(listed.Where(genre => genre != "None"));

		static IEnumerable<string> PicturesWithoutCategory(PackageTileMapSpec set) => set.Grounds.SelectMany(ground => ground.Cover.Select(cover => (cover, ground)))
			.GroupBy(use => use.cover.File).Where(uses => TileCategories.Of([.. uses]) == TileCategories.Other).Select(uses => uses.Key);
	}

	/// <summary>
	/// A bundled UI package carries its page's files in the server, each one the bytes its manifest's checksum names.
	/// </summary>
	[Test]
	public async Task BuilderGraph_ShipsEveryFileItsManifestLists()
	{
		var manifest = _manifests.ParseManifest(BundledPackages.ManifestYaml("builder-graph")).Expect<ParsedPackageManifest>().Manifest;
		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.Ui);
		await Assert.That(manifest.Category).IsEqualTo("Building");

		var files = BundledPackages.Files("builder-graph");
		foreach (var file in manifest.Binary!.Files)
		{
			var bytes = await files.ReadFileAsync(file.FileName);
			await Assert.That(bytes).IsNotNull().Because($"{file.FileName} must be embedded");
			await Assert.That(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes!))).IsEqualTo(file.Sha256);
		}

		await Assert.That(await files.ReadFileAsync("../builder-graph/ui.json")).IsNull();
		await Assert.That(await files.ReadFileAsync("package.yaml")).IsNull();
	}

	/// <summary>
	/// Only a UI package's files are embedded: a compiled plugin never ships in the catalogue.
	/// </summary>
	[Test]
	public async Task NoBundledPackage_IsAPlugin()
	{
		foreach (var descriptor in BundledPackages.All)
		{
			var manifest = _manifests.ParseManifest(BundledPackages.ManifestYaml(descriptor.PackageId)).Expect<ParsedPackageManifest>().Manifest;
			await Assert.That(manifest.Kind).IsNotEqualTo(PackageKind.Plugin).Because($"{descriptor.PackageId} must not be a plugin package");
		}
	}

	/// <summary>
	/// wiki-reader is the first available-not-installed package: it ships in the image so an admin
	/// can install it offline, but it puts a +wiki object in the master room, which no game should
	/// get without asking for it.
	/// </summary>
	[Test]
	public async Task WikiReader_ShipsInTheCatalogue_ButNotAtFirstBoot()
	{
		await Assert.That(BundledPackages.All.Select(d => d.PackageId)).Contains("wiki-reader");

		var descriptor = BundledPackages.All.Single(d => d.PackageId == "wiki-reader");
		await Assert.That(descriptor.InstallAtFirstBoot).IsFalse();
		await Assert.That(descriptor.Requires).IsEqualTo(BundledPackageHandler.None);

		var parsed = _manifests.ParseManifest(BundledPackages.ManifestYaml("wiki-reader"));
		await Assert.That(parsed.Value).IsTypeOf<ParsedPackageManifest>().Because("wiki-reader's manifest must be embedded");
	}

	/// <summary>
	/// A catalogue package must be installable from the catalogue alone. An entry whose dependency
	/// only exists in the git repo would offer an offline install that then needs the network —
	/// the one failure the bundled source exists to avoid.
	/// </summary>
	[Test]
	public async Task EveryCatalogueDependency_IsAlsoInTheCatalogue()
	{
		var catalogue = BundledPackages.All.Select(d => d.PackageId).ToHashSet();

		foreach (var descriptor in BundledPackages.All)
		{
			var parsed = _manifests.ParseManifest(BundledPackages.ManifestYaml(descriptor.PackageId)).Expect<ParsedPackageManifest>($"bundled manifest '{descriptor.PackageId}' must parse");

			foreach (var dependency in parsed.Manifest.Dependencies)
			{
				await Assert.That(catalogue)
					.Contains(dependency.PackageId)
					.Because($"{descriptor.PackageId} depends on {dependency.PackageId}, which must ship too");
			}
		}
	}
}
