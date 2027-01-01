using NSubstitute;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Packages;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using System.Text.Json;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Sound pack packages (<c>kind: sound_pack</c>, format 1.30): the manifest's <c>sound_packs:</c>, the audio files read
/// from the package and checked to be what their names say, and installing, upgrading and removing the packs whose
/// sounds players choose for Play's notification sounds.
/// </summary>
public class SoundPackPackageTests
{
	/// <summary>The first bytes of each kind of audio file, which is all the check reads.</summary>
	private static readonly byte[] Ogg = [.. "OggS"u8, 0, 2, 0, 0];
	private static readonly byte[] Mp3 = [.. "ID3"u8, 4, 0, 0, 0];
	private static readonly byte[] Wav = [.. "RIFF"u8, 36, 0, 0, 0, .. "WAVE"u8];

	private static string Manifest(string version = "1.0.0", string format = "\"1.30\"", string? packs = null, string extra = "")
		=> $"""
			format: {format}
			package: rain-sounds
			title: Rain sounds
			version: {version}
			kind: sound_pack
			category: Sounds
			license: CC0-1.0
			{extra}
			sound_packs:
			{packs ?? Pack("rain", "Rain", ("thunder", "Thunder", "sounds/thunder.ogg"), ("drip", "Drip", "sounds/drip.mp3"))}
			""";

	private static string Pack(string id, string name, params (string Id, string Name, string File)[] sounds)
		=> $"""
			  - id: {id}
			    name: {name}
			    sounds:
			{string.Join("\n", sounds.Select(s => $"      - id: {s.Id}\n        name: {s.Name}\n        file: {s.File}"))}
			""";

	private static PackageManifestResult<ParsedPackageManifest> Parse(string yaml) => new PackageManifestService().ParseManifest(yaml);

	private static IReadOnlyList<string> Errors(string yaml)
		=> Parse(yaml) is PackageManifestFailure failure
			? failure.Issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => $"{i.Path}: {i.Message}").ToList()
			: [];

	private sealed class Files(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.TryGetValue(path, out var bytes) ? bytes : null);
	}

	private static Files Source(byte[]? thunder = null) => new(new Dictionary<string, byte[]>
	{
		["sounds/thunder.ogg"] = thunder ?? Ogg,
		["sounds/drip.mp3"] = Mp3,
		["sounds/bell.wav"] = Wav
	});

	// ── The manifest ────────────────────────────────────────────────────────

	[Test]
	public async Task ASoundPackPackageReadsItsPacks()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.SoundPack);
		await Assert.That(manifest.Contents).IsEqualTo(PackageContents.SoundPack);
		var pack = manifest.PackedSounds.Single();
		await Assert.That(pack.Id).IsEqualTo("rain");
		await Assert.That(pack.Name).IsEqualTo("Rain");
		await Assert.That(pack.Sounds.Select(s => (s.Id, s.Name, s.File)).ToArray())
			.IsEquivalentTo([("thunder", "Thunder", "sounds/thunder.ogg"), ("drip", "Drip", "sounds/drip.mp3")]);
		await Assert.That(pack.Loaded).IsFalse();
	}

	[Test]
	public async Task ASoundPackPackageReadsWithoutWarnings()
	{
		var parsed = Parse(Manifest()).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Select(i => $"{i.Path}: {i.Message}")).IsEmpty();
	}

	[Test]
	public async Task TheKindIsWrittenSoundPack()
		=> await Assert.That(PackageKindNames.Text(PackageKind.SoundPack)).IsEqualTo("sound_pack");

	[Test]
	public async Task SoundPackKindNeedsFormat130()
		=> await Assert.That(Errors(Manifest(format: "\"1.29\""))).Contains("kind: 'kind: sound_pack' needs format 1.30 or later; set format: \"1.30\".");

	[Test]
	public async Task ASoftcodePackageCannotShipSoundPacks()
	{
		var yaml = Manifest().Replace("kind: sound_pack\n", "") + "\nobjects:\n  - ref: core\n    type: thing\n    name: Core\n";

		await Assert.That(Errors(yaml)).Contains("sound_packs: 'sound_packs' is only valid when 'kind: sound_pack'.");
	}

	[Test]
	public async Task ASoundPackPackageShipsSoundsOnly()
		=> await Assert.That(Errors(Manifest(extra: "settings:\n  money_name: Coin")))
			.Contains("settings: A sound pack package ships sounds only. Remove 'settings'.");

	[Test]
	public async Task AFileThatIsNotAudioIsRefused()
		=> await Assert.That(Errors(Manifest(packs: Pack("rain", "Rain", ("thunder", "Thunder", "sounds/thunder.png")))).Single())
			.StartsWith("sound_packs[0].sounds[0].file: 'sounds/thunder.png' is not an audio file in the package");

	[Test]
	public async Task AFileOutsideThePackageIsRefused()
		=> await Assert.That(Errors(Manifest(packs: Pack("rain", "Rain", ("thunder", "Thunder", "../thunder.ogg")))).Single())
			.StartsWith("sound_packs[0].sounds[0].file:");

	[Test]
	public async Task ASoundIdMustBeLowerCase()
		=> await Assert.That(Errors(Manifest(packs: Pack("rain", "Rain", ("Thunder", "Thunder", "sounds/thunder.ogg")))).Single())
			.StartsWith("sound_packs[0].sounds[0].id: 'Thunder' is not a sound id");

	[Test]
	public async Task TwoSoundsInAPackCannotShareAnId()
		=> await Assert.That(Errors(Manifest(packs: Pack("rain", "Rain", ("thunder", "Thunder", "sounds/thunder.ogg"),
			("thunder", "Again", "sounds/drip.mp3")))).Single()).Contains("Sound 'thunder' is listed twice in the pack.");

	private static string Tagged(string emoji, string tags)
		=> Manifest(packs: $"""
			  - id: rain
			    name: Rain
			    sounds:
			      - id: thunder
			        name: Thunder
			        file: sounds/thunder.ogg
			        emoji: {emoji}
			        tags: {tags}
			""");

	[Test]
	public async Task ASoundCanGiveAnEmojiAndSearchWords()
	{
		var parsed = Parse(Tagged("\"⛈️\"", "[Storm, loud, storm]")).Expect<ParsedPackageManifest>();

		var sound = parsed.Manifest.PackedSounds.Single().Sounds.Single();
		await Assert.That(sound.Emoji).IsEqualTo("⛈️");
		await Assert.That(sound.Tags).IsEquivalentTo(["storm", "loud"]).Because("search words are kept lower case, once each");
		await Assert.That(parsed.Warnings.Select(i => $"{i.Path}: {i.Message}")).IsEmpty();
	}

	[Test]
	public async Task ASoundsEmojiCannotBeWords()
		=> await Assert.That(Errors(Tagged("storm", "[]")).Single())
			.StartsWith("sound_packs[0].sounds[0].emoji: 'storm' is not an emoji");

	[Test]
	public async Task AKeycapEmojiIsAnEmojiButABareDigitIsNot()
	{
		var keycap = Parse(Tagged("\"1\uFE0F\u20E3\"", "[]")).Expect<ParsedPackageManifest>();
		await Assert.That(keycap.Manifest.PackedSounds.Single().Sounds.Single().Emoji).IsEqualTo("1\uFE0F\u20E3");
		await Assert.That(Errors(Tagged("\"7\"", "[]")).Single()).StartsWith("sound_packs[0].sounds[0].emoji: '7' is not an emoji");
	}

	[Test]
	public async Task ASoundGivesAtMostEightSearchWords()
		=> await Assert.That(Errors(Tagged("\"⛈️\"", "[a, b, c, d, e, f, g, h, i]")).Single())
			.IsEqualTo("sound_packs[0].sounds[0].tags: A sound gives at most 8 search words.");

	// ── The files ───────────────────────────────────────────────────────────

	[Test]
	public async Task LoadingReadsEachSoundWithItsType()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		var loaded = (await PackageThemeFiles.LoadAsync(manifest, Source())).Expect<PackageManifest>();

		var pack = loaded.PackedSounds.Single();
		await Assert.That(pack.Loaded).IsTrue();
		await Assert.That(pack.Sounds[0].Content).IsEquivalentTo(Ogg);
		await Assert.That(pack.Sounds[0].ContentType).IsEqualTo("audio/ogg");
		await Assert.That(pack.Sounds[1].ContentType).IsEqualTo("audio/mpeg");
	}

	[Test]
	public async Task AFileThatIsNotWhatItsNameSaysIsRefused()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source(thunder: Wav))).Expect<Error<string>>();

		await Assert.That(error.Value).IsEqualTo("Sounds cannot be used: rain: sounds/thunder.ogg is not the kind of audio file its name says.");
	}

	[Test]
	public async Task AMissingFileIsRefused()
	{
		var manifest = Parse(Manifest(packs: Pack("rain", "Rain", ("hail", "Hail", "sounds/hail.ogg")))).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source())).Expect<Error<string>>();

		await Assert.That(error.Value).IsEqualTo("Sounds cannot be used: rain: sounds/hail.ogg is not in the package.");
	}

	// ── Installing ──────────────────────────────────────────────────────────

	private sealed class World : IDisposable
	{
		public Dictionary<string, InstalledPackageRecord> Installed { get; } = [];
		public List<PackageRevisionRecord> Revisions { get; } = [];
		public IPackageInstallService Inner { get; } = Substitute.For<IPackageInstallService>();
		public SoundPackService Packs { get; } = new(new InMemoryData());
		public string AssetRoot { get; } = Path.Join(Path.GetTempPath(), "sound-pack-tests-" + Guid.NewGuid().ToString("N"));
		public FileSystemWikiAssetService Assets { get; }
		public PackageKindInstallService Installer { get; }
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();

		public World()
		{
			Assets = new FileSystemWikiAssetService(AssetRoot);
			var registry = Registry;
			registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(call =>
				Task.FromResult(Installed.TryGetValue(call.Arg<string>(), out var found) ? new Found<InstalledPackageRecord>(found) : new NotFound()));
			registry.GetInstalledPackagesAsync().Returns(_ => Task.FromResult<IReadOnlyList<InstalledPackageRecord>>(Installed.Values.ToList()));
			registry.GetPackageDependentsAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.When(r => r.UpsertInstalledPackageAsync(Arg.Any<InstalledPackageRecord>()))
				.Do(call => Installed[call.Arg<InstalledPackageRecord>().Id] = call.Arg<InstalledPackageRecord>());
			registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(call => Installed.Remove(call.Arg<string>()));
			registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(call => Revisions.Add(call.Arg<PackageRevisionRecord>()));
			var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
			options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
			Installer = new PackageKindInstallService(Inner, registry, new PackageOperationGate(),
				new EngineVersion(new PackageVersion(1, 2, 0)), [new SoundPackPackageHandler(Packs, new PackageMediaStore(Assets, options))]);
		}

		public async Task<Result<PackageApplyResult>> ApplyAsync(string yaml, Files? files = null, string package = "rain-sounds")
			=> await Installer.ApplyAsync(Parse(yaml.Replace("package: rain-sounds", $"package: {package}")).Expect<ParsedPackageManifest>().Manifest,
				new PackageApplyRequest(new PackageApplySource("file:///srv/sounds", "rain-sounds/", "abc123", "main"),
					new Dictionary<string, string>(), []), fileSource: files ?? Source());

		public async Task<IReadOnlyList<WikiAsset>> StoredSoundsAsync() => await Assets.ListAsync();

		public void Dispose()
		{
			if (Directory.Exists(AssetRoot)) Directory.Delete(AssetRoot, recursive: true);
		}
	}

	[Test]
	public async Task InstallingListsThePackForPlayersAndServesItsSounds()
	{
		using var world = new World();

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Added sound pack Rain. Players can choose its sounds now.");
		var pack = (await world.Packs.GetPacksAsync()).Packs.Single();
		await Assert.That(pack.Package).IsEqualTo("rain-sounds");
		await Assert.That(pack.Credits?.License).IsEqualTo("CC0-1.0");
		var stored = await world.StoredSoundsAsync();
		await Assert.That(stored.Select(a => a.ContentType).Order().ToArray()).IsEquivalentTo(["audio/mpeg", "audio/ogg"]);
		await Assert.That(pack.Sounds.Select(s => s.Address).ToArray())
			.IsEquivalentTo(stored.Select(a => $"/api/wiki-assets/{a.Id}/{a.FileName}").ToArray());
		await Assert.That(world.Installed["rain-sounds"].Kind).IsEqualTo(PackageKind.SoundPack);
		await Assert.That(world.Revisions.Single().Kind).IsEqualTo(PackageRevisionKind.Install);
	}

	[Test]
	public async Task AnInstalledSoundKeepsItsEmojiAndSearchWordsForThePicker()
	{
		using var world = new World();

		(await world.ApplyAsync(Tagged("\"⛈️\"", "[storm]"))).Expect<PackageApplyResult>();

		var sound = (await world.Packs.GetPacksAsync()).Packs.Single().Sounds.Single();
		await Assert.That(sound.Emoji).IsEqualTo("⛈️");
		await Assert.That(sound.Tags).IsEquivalentTo(["storm"]);
	}

	[Test]
	public async Task AnUpgradeReplacesTheSoundsAndDropsWhatItNoLongerShips()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest(packs: Pack("rain", "Rain", ("thunder", "Thunder", "sounds/thunder.ogg")) + "\n"
			+ Pack("bells", "Bells", ("bell", "Bell", "sounds/bell.wav"))));

		var applied = (await world.ApplyAsync(Manifest("1.1.0"))).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Updated sound pack Rain.");
		await Assert.That(applied.Notes.Any(n => n.StartsWith("Removed sound pack Bells.", StringComparison.Ordinal))).IsTrue();
		var packs = (await world.Packs.GetPacksAsync()).Packs;
		await Assert.That(packs.Select(p => p.Id).ToArray()).IsEquivalentTo(["rain"]);
		await Assert.That(packs[0].Sounds.Count).IsEqualTo(2);
		await Assert.That((await world.StoredSoundsAsync()).Count).IsEqualTo(2).Because("the old version's files are deleted");
		await Assert.That(world.Revisions.Last().Kind).IsEqualTo(PackageRevisionKind.Upgrade);
	}

	[Test]
	public async Task AFailedPruneLeavesTheInstallStandingWithANote()
	{
		using var world = new World();
		world.Registry.PrunePackageRevisionsAsync(Arg.Any<string>(), Arg.Any<int>())
			.Returns(Task.FromException(new InvalidOperationException("disk full")));

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Installed, but older revisions could not be removed: disk full");
		await Assert.That(world.Installed["rain-sounds"].Version).IsEqualTo("1.0.0");
		await Assert.That((await world.Packs.GetPacksAsync()).Packs.Count).IsEqualTo(1);
	}

	[Test]
	public async Task ADependencyThatMakesALoopIsRefusedBeforeAnythingIsWritten()
	{
		using var world = new World();
		world.Installed["rain-extras"] = new InstalledPackageRecord("rain-extras", "1.0.0", "file:///srv/sounds", "rain-extras/",
			"abc123", "main", DateTimeOffset.UnixEpoch, 1);
		world.Registry.GetAllPackageDependenciesAsync().Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>(
			[new PackageDependencyRecord("rain-extras", "rain-sounds", ">=1.0")]));

		var error = (await world.ApplyAsync(Manifest(extra: """
			depends:
			  - rain-extras: ">=1.0"
			"""))).Expect<Error<string>>();

		await Assert.That(error.Value).StartsWith("Plan is blocked: its dependencies make a loop:");
		await Assert.That((await world.Packs.GetPacksAsync()).Packs).IsEmpty();
		await Assert.That(await world.StoredSoundsAsync()).IsEmpty();
		await Assert.That(world.Installed.ContainsKey("rain-sounds")).IsFalse();
	}

	[Test]
	public async Task AFailedPutBackStillRestoresThePacksAndKeepsBothFailures()
	{
		using var world = new World();
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ => throw new InvalidOperationException("disk full"));
		world.Registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(_ => throw new InvalidOperationException("still full"));

		var thrown = await Assert.ThrowsAsync<AggregateException>(async () => await world.ApplyAsync(Manifest()));

		await Assert.That(thrown!.InnerExceptions.Select(e => e.Message)).IsEquivalentTo(["disk full", "still full"]);
		await Assert.That((await world.Packs.GetPacksAsync()).Packs).IsEmpty();
		await Assert.That(await world.StoredSoundsAsync()).IsEmpty().Because("the new version's files go once its packs are gone");
	}

	[Test]
	public async Task APackAnotherPackageInstalledBlocksThePlan()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());

		var error = (await world.ApplyAsync(Manifest(), package: "more-rain")).Expect<Error<string>>();

		await Assert.That(error.Value).StartsWith("Plan is blocked: sound pack rain:");
		await Assert.That((await world.Packs.GetPacksAsync()).Packs.Single().Package).IsEqualTo("rain-sounds");
		await Assert.That(world.Installed.ContainsKey("more-rain")).IsFalse();
	}

	[Test]
	public async Task ThePlanShowsEachPackWithItsSounds()
	{
		using var world = new World();
		var manifest = (await PackageThemeFiles.LoadAsync(Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest, Source()))
			.Expect<PackageManifest>();

		var plan = await world.Installer.PlanAsync(manifest);

		await Assert.That(plan.IsBlocked).IsFalse();
		var change = plan.SoundPacks!.Single();
		await Assert.That(change.Action).IsEqualTo(PackageThemeAction.Add);
		await Assert.That(change.Sounds).IsEqualTo(2);
	}

	[Test]
	public async Task UninstallingRemovesThePackAndItsFiles()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());

		(await world.Installer.UninstallAsync("rain-sounds")).Expect<Success>();

		await Assert.That((await world.Packs.GetPacksAsync()).Packs).IsEmpty();
		await Assert.That(await world.StoredSoundsAsync()).IsEmpty();
		await Assert.That(world.Installed).IsEmpty();
		await world.Inner.DidNotReceiveWithAnyArgs().UninstallAsync(default!);
	}

	[Test]
	public async Task ASoundPackPackageCannotBeRolledBack()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());

		var refused = (await world.Installer.RollbackAsync("rain-sounds", 1)).Expect<Error<string>>();

		await Assert.That(refused.Value).StartsWith("Cannot roll back 'rain-sounds'");
	}

	[Test]
	public async Task AnotherKindGoesToTheNextInstaller()
	{
		using var world = new World();
		var manifest = Parse("format: \"1.30\"\npackage: core\ntitle: Core\nversion: 1.0.0\nobjects:\n  - ref: core\n    type: thing\n    name: Core\n")
			.Expect<ParsedPackageManifest>().Manifest;

		await world.Installer.PlanAsync(manifest);

		await world.Inner.Received(1).PlanAsync(manifest, null, Arg.Any<CancellationToken>());
	}

	private sealed class InMemoryData : IExpandedObjectDataService
	{
		private readonly Dictionary<string, string> _server = [];

		public ValueTask<T?> GetExpandedDataAsync<T>(Library.Models.SharpObject obj) where T : class => throw new NotSupportedException();

		public ValueTask SetExpandedDataAsync<T>(T data, Library.Models.SharpObject obj, bool ignoreNull = false) where T : class
			=> throw new NotSupportedException();

		public ValueTask<T?> GetExpandedServerDataAsync<T>() where T : class
			=> ValueTask.FromResult(_server.TryGetValue(typeof(T).Name, out var json) ? JsonSerializer.Deserialize<T>(json) : null);

		public ValueTask SetExpandedServerDataAsync<T>(T data, bool ignoreNull = false) where T : class
		{
			_server[typeof(T).Name] = JsonSerializer.Serialize(data);
			return ValueTask.CompletedTask;
		}
	}
}
