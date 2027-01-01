using System.Diagnostics;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Integration tests for the git source service against a local fixture repo:
/// clone/fetch caching, tag-based version discovery, manifest reads from
/// commit trees, update detection, and the moved-tag trust check.
/// </summary>
public class GitPackageSourceServiceTests
{
	private static readonly string FixtureRoot = Path.Combine(
		Path.GetTempPath(), $"sharpmush-gitsource-{Environment.ProcessId}");

	private static string RepoDir => Path.Combine(FixtureRoot, "origin");
	private static string CacheDir => Path.Combine(FixtureRoot, "cache");

	private static PackageRemoteRecord Remote => new(
		"Fixture", RepoDir, PackageRemoteTrust.Community, "main");

	private static readonly byte[] BoardPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

	private GitPackageSourceService NewService() => new(new PackageManifestService(), CacheDir);

	private static void Git(params string[] args)
	{
		var psi = new ProcessStartInfo("git")
		{
			WorkingDirectory = RepoDir,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		foreach (var arg in args)
		{
			psi.ArgumentList.Add(arg);
		}

		using var process = Process.Start(psi)!;
		process.WaitForExit();
		if (process.ExitCode != 0)
		{
			throw new InvalidOperationException(
				$"git {string.Join(' ', args)} failed: {process.StandardError.ReadToEnd()}");
		}
	}

	private static void WriteManifest(string version, string format)
	{
		Directory.CreateDirectory(Path.Combine(RepoDir, "who-where"));
		File.WriteAllText(Path.Combine(RepoDir, "who-where", "package.yaml"),
			$"""
			package: who-where
			version: "{version}"
			description: "+who and +where commands"
			objects:
			  - ref: ww_global
			    type: thing
			    name: Who-Where Global
			    attributes:
			      FN_FMT: |-
			        {format}
			""");
	}

	[Before(Class)]
	public static void SetUpFixtureRepo()
	{
		if (Directory.Exists(FixtureRoot))
		{
			Directory.Delete(FixtureRoot, true);
		}

		Directory.CreateDirectory(RepoDir);
		Git("init", "-b", "main");
		Git("config", "user.email", "test@example.com");
		Git("config", "user.name", "Fixture");

		WriteManifest("1.0.0", "format-one");
		Git("add", "-A");
		Git("commit", "-m", "v1.0.0");
		Git("tag", "who-where/v1.0.0");

		// Community listings + READMEs land BEFORE the v1.1.0 release so the
		// update-check expectations (tip == v1.1.0 tag) stay exact.
		Directory.CreateDirectory(Path.Combine(RepoDir, "community"));
		File.WriteAllText(Path.Combine(RepoDir, "community", "volund-suite.yaml"),
			"""
			name: Volund's MUSH Suite
			url: https://github.com/volund/mush-suite
			description: "Core, BBS, jobs, and mail."
			maintainers: [Volund]
			""");
		File.WriteAllText(Path.Combine(RepoDir, "community", "another.yaml"),
			"""
			name: Another Collection
			url: https://github.com/example/another
			description: "More softcode."
			""");
		File.WriteAllText(Path.Combine(RepoDir, "community", "broken.yaml"), "name: only-a-name\n");
		File.WriteAllText(Path.Combine(RepoDir, "community", "_template.yaml"), "name: TEMPLATE\n");
		File.WriteAllText(Path.Combine(RepoDir, "README.md"), "# Fixture Repo\n\nRoot readme.\n");
		var whoWhere = Path.Join(RepoDir, "who-where");
		var shots = Path.Join(whoWhere, "shots");
		File.WriteAllText(Path.Join(whoWhere, "README.md"), "# who-where\n\nPackage readme.\n\n![Board](shots/board.png)\n");
		Directory.CreateDirectory(shots);
		File.WriteAllBytes(Path.Join(shots, "board.png"), BoardPng);
		Git("add", "-A");
		Git("commit", "-m", "community + readmes");

		WriteManifest("1.1.0", "format-two");
		Git("add", "-A");
		Git("commit", "-m", "v1.1.0");
		Git("tag", "who-where/v1.1.0");
	}

	[After(Class)]
	public static void TearDownFixtureRepo()
	{
		if (Directory.Exists(FixtureRoot))
		{
			Directory.Delete(FixtureRoot, true);
		}
	}

	private static string RevParse(string reference)
	{
		var psi = new ProcessStartInfo("git")
		{
			WorkingDirectory = RepoDir,
			RedirectStandardOutput = true
		};
		psi.ArgumentList.Add("rev-parse");
		psi.ArgumentList.Add(reference);
		using var process = Process.Start(psi)!;
		var output = process.StandardOutput.ReadToEnd().Trim();
		process.WaitForExit();
		return output;
	}

	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task Refresh_DiscoversPackagesAndVersionTags()
	{
		var result = await NewService().RefreshAsync(Remote);

		var snapshot = result.Expect<PackageRepoSnapshot>();
		await Assert.That(snapshot.HeadCommit).IsEqualTo(RevParse("main"));

		// Select who-where by path: a sibling-package test may have committed
		// other packages to the shared fixture repo before this test runs.
		await Assert.That(snapshot.Packages.Any(p => p.Path == "who-where")).IsTrue();
		var entry = snapshot.Packages.Single(p => p.Path == "who-where");
		await Assert.That(entry.PackageId).IsEqualTo("who-where");
		await Assert.That(entry.Version).IsEqualTo("1.1.0");
		await Assert.That(entry.Description).Contains("+who");
		await Assert.That(entry.Versions.Select(v => v.Version).ToArray())
			.IsEquivalentTo((string[])["1.1.0", "1.0.0"]);
		await Assert.That(entry.Versions[1].Commit).IsEqualTo(RevParse("who-where/v1.0.0"));
	}

	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task GetManifest_ReadsTaggedVersionAndBranchTip()
	{
		var service = NewService();

		var tagged = (await service.GetManifestAsync(Remote, "who-where", "1.0.0")).Expect<PackageManifestSource>();
		await Assert.That(tagged.ManifestYaml).Contains("format-one");
		await Assert.That(tagged.Commit).IsEqualTo(RevParse("who-where/v1.0.0"));
		await Assert.That(tagged.Version).IsEqualTo("1.0.0");

		var tip = (await service.GetManifestAsync(Remote, "who-where")).Expect<PackageManifestSource>();
		await Assert.That(tip.ManifestYaml).Contains("format-two");

		var missing = (await service.GetManifestAsync(Remote, "who-where", "9.9.9")).Expect<Error<string>>();
		await Assert.That(missing.Value).Contains("who-where/v9.9.9");
	}

	/// <summary>A release tagged <c>v3.1</c> is listed as 3.1.0, and is read by that version.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task GetManifest_ReadsAReleaseWhoseTagIsShort()
	{
		Git("tag", "who-where/v3.1", "who-where/v1.0.0");
		try
		{
			var service = NewService();
			var listed = (await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>().Packages.Single(p => p.PackageId == "who-where");
			await Assert.That(listed.Versions[0].Version).IsEqualTo("3.1.0");
			var release = (await service.GetManifestAsync(Remote, "who-where", "3.1.0")).Expect<PackageManifestSource>();
			await Assert.That(release.Commit).IsEqualTo(RevParse("who-where/v1.0.0"));
		}
		finally
		{
			Git("tag", "-d", "who-where/v3.1");
		}
	}

	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task CommunityListings_ParsedSkippedAndErrored()
	{
		var result = await NewService().GetCommunityListingsAsync(Remote);

		var directory = result.Expect<CommunityRepoDirectory>();
		// _template.yaml skipped; broken.yaml reported; two valid listings sorted by name.
		await Assert.That(directory.Listings.Select(l => l.Name).ToArray())
			.IsEquivalentTo((string[])["Another Collection", "Volund's MUSH Suite"]);
		await Assert.That(directory.Listings[1].Maintainers).Contains("Volund");
		await Assert.That(directory.Errors.Single()).Contains("broken.yaml");
	}

	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task Readme_RootPackageAndTaggedReads()
	{
		var service = NewService();

		var root = (await service.GetReadmeAsync(Remote, "")).Expect<string>();
		await Assert.That(root).Contains("Fixture Repo");

		var package = (await service.GetReadmeAsync(Remote, "who-where")).Expect<string>();
		await Assert.That(package).Contains("Package readme");

		// At the v1.1.0 tag the package README exists; at v1.0.0 it does not.
		var tagged = await service.GetReadmeAsync(Remote, "who-where", "1.1.0");
		await Assert.That(tagged.Value).IsTypeOf<string>();
		var missing = await service.GetReadmeAsync(Remote, "who-where", "1.0.0");
		await Assert.That(missing.Value).IsTypeOf<Error<string>>();
	}

	/// <summary>A README comes with the files of its folder at the same commit, for the pictures it shows.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task ReadmeFiles_CarryTheFolderBesideTheReadme()
	{
		var service = NewService();

		var package = (await service.GetReadmeFilesAsync(Remote, "who-where")).Expect<PackageReadmeFiles>();
		await Assert.That(package.Markdown).Contains("![Board](shots/board.png)");
		await Assert.That(await package.Files.ReadFileAsync("shots/board.png")).IsEquivalentTo(BoardPng);

		var tagged = (await service.GetReadmeFilesAsync(Remote, "who-where", "1.1.0")).Expect<PackageReadmeFiles>();
		await Assert.That(await tagged.Files.ReadFileAsync("shots/board.png")).IsEquivalentTo(BoardPng);

		var root = (await service.GetReadmeFilesAsync(Remote, "")).Expect<PackageReadmeFiles>();
		await Assert.That(root.Markdown).Contains("Fixture Repo");

		var missing = (await service.GetReadmeFilesAsync(Remote, "who-where", "1.0.0")).Expect<Error<string>>();
		await Assert.That(missing.Value).Contains("No README.md");
	}

	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task CheckForUpdate_DetectsNewVersions_PathChanges_AndMovedTags()
	{
		var service = NewService();
		var v1Commit = RevParse("who-where/v1.0.0");

		InstalledPackageRecord Installed(string version, string commit) => new(
			"who-where", version, RepoDir, "who-where/", commit, "main",
			new DateTimeOffset(2026, 6, 12, 0, 0, 0, TimeSpan.Zero), 1);

		// Installed at v1.0.0: update available, path changed at tip, tag intact.
		var behind = (await service.CheckForUpdateAsync(Remote, Installed("1.0.0", v1Commit))).Expect<PackageUpdateInfo>();
		await Assert.That(behind.UpdateAvailable).IsTrue();
		await Assert.That(behind.LatestVersion).IsEqualTo("1.1.0");
		await Assert.That(behind.PathChangedAtHead).IsTrue();
		await Assert.That(behind.InstalledTagMoved).IsFalse();

		// Installed at v1.1.0 (current): nothing to do.
		var current = (await service.CheckForUpdateAsync(Remote, Installed("1.1.0", RevParse("who-where/v1.1.0")))).Expect<PackageUpdateInfo>();
		await Assert.That(current.UpdateAvailable).IsFalse();
		await Assert.That(current.PathChangedAtHead).IsFalse();
		await Assert.That(current.InstalledTagMoved).IsFalse();

		// An unrelated sibling package changing must NOT trip the path signal.
		Directory.CreateDirectory(Path.Combine(RepoDir, "other-pkg"));
		File.WriteAllText(Path.Combine(RepoDir, "other-pkg", "package.yaml"),
			"package: other-pkg\nversion: \"1.0\"\nobjects:\n  - ref: a\n    type: thing\n    name: A\n");
		Git("add", "-A");
		Git("commit", "-m", "unrelated sibling");
		var sibling = (await service.CheckForUpdateAsync(Remote, Installed("1.1.0", RevParse("who-where/v1.1.0")))).Expect<PackageUpdateInfo>();
		await Assert.That(sibling.PathChangedAtHead).IsFalse();

		// Installed from the branch, at a later commit than the tag but with the same files: the tag has not moved.
		var fromBranch = (await service.CheckForUpdateAsync(Remote, Installed("1.1.0", RevParse("main")))).Expect<PackageUpdateInfo>();
		await Assert.That(RevParse("main")).IsNotEqualTo(RevParse("who-where/v1.1.0"));
		await Assert.That(fromBranch.InstalledTagMoved).IsFalse();

		// Move the v1.0.0 tag — the trust check must catch it after a fetch.
		Git("tag", "-f", "who-where/v1.0.0", "main");
		var moved = (await service.CheckForUpdateAsync(Remote, Installed("1.0.0", v1Commit))).Expect<PackageUpdateInfo>();
		await Assert.That(moved.InstalledTagMoved).IsTrue();

		// Restore the tag for any later assertions.
		Git("tag", "-f", "who-where/v1.0.0", v1Commit);
	}

	/// <summary>
	/// An install handed over from the bundled catalogue records no commit of this repo: its update check offers the
	/// library's newer release and flags the path as changed, and does not call the installed version's tag moved.
	/// </summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task CheckForUpdate_HandedOverFromTheCatalogue_OffersTheLibrarysRelease()
	{
		var service = NewService();
		var handedOver = new InstalledPackageRecord(
			"who-where", "1.0.0", RepoDir, "who-where", BundledPackageSource.SourceCommit, null,
			new DateTimeOffset(2026, 6, 12, 0, 0, 0, TimeSpan.Zero), 1);

		var info = (await service.CheckForUpdateAsync(Remote, handedOver)).Expect<PackageUpdateInfo>();

		await Assert.That(info.UpdateAvailable).IsTrue();
		await Assert.That(info.PathChangedAtHead).IsTrue();
		await Assert.That(info.InstalledTagMoved).IsFalse();
	}

	private sealed class StepClock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	/// <summary>
	/// Within the reuse window a read answers from the last fetch, so a page asking one remote several things fetches
	/// it once; past the window the next read fetches again and sees what changed.
	/// </summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task A_fetch_answers_reads_within_the_reuse_window_and_not_after()
	{
		var clock = new StepClock();
		// A cache of its own, so the tag made here never reaches the clone the other tests read.
		var service = new GitPackageSourceService(new PackageManifestService(), Path.Combine(FixtureRoot, "cache-reuse"),
			fetchReuse: TimeSpan.FromSeconds(30), clock: clock);
		static string[] Versions(PackageRepoSnapshot snapshot)
			=> snapshot.Packages.Single(p => p.Path == "who-where").Versions.Select(v => v.Version).ToArray();

		await Assert.That(Versions((await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>())).DoesNotContain("9.9.0");
		Git("tag", "who-where/v9.9.0", "main");
		try
		{
			clock.Now += TimeSpan.FromSeconds(29);
			await Assert.That(Versions((await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>())).DoesNotContain("9.9.0");

			clock.Now += TimeSpan.FromSeconds(2);
			var listed = (await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
			await Assert.That(Versions(listed)).Contains("9.9.0");

			// Until the next fetch the listing is kept, and only for the remote it was made for.
			await Assert.That((await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>()).IsSameReferenceAs(listed);
			var other = (await service.RefreshAsync(Remote with { Name = "other" })).Expect<PackageRepoSnapshot>();
			await Assert.That(other.RemoteName).IsEqualTo("other");
			await Assert.That((await service.RefreshAsync(Remote with { Branch = "no-such-branch" })).Expect<Error<string>>().Value).Contains("no-such-branch");
		}
		finally
		{
			Git("tag", "-d", "who-where/v9.9.0");
		}
	}

	private static string NewCache() => Path.Join(FixtureRoot, "cache-" + Guid.NewGuid().ToString("N"));

	private static GitPackageSourceService ServiceAt(string cache, TimeProvider? clock = null)
		=> new(new PackageManifestService(), cache, clock: clock);

	private static string OnlyClone(string cache) => Directory.GetDirectories(cache).Single();

	/// <summary>A clone holds the branch that was read and the release tags; another branch is fetched when something reads it.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task Only_the_branch_in_use_is_fetched()
	{
		var cache = NewCache();
		var service = ServiceAt(cache);
		Git("checkout", "-q", "-b", "side");
		WriteManifest("1.2.0", "format-side");
		Git("commit", "-q", "-am", "side work");
		var side = RevParse("side");
		Git("checkout", "-q", "main");
		try
		{
			(await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
			using (var clone = new LibGit2Sharp.Repository(OnlyClone(cache)))
			{
				await Assert.That(clone.Refs.Where(r => !r.IsTag).Select(r => r.CanonicalName)).IsEquivalentTo(["refs/remotes/origin/main"]);
				await Assert.That(clone.Info.IsBare).IsTrue();
			}

			var onSide = new InstalledPackageRecord("who-where", "1.2.0", RepoDir, "who-where", side, "side", DateTimeOffset.UnixEpoch, 1);
			var info = (await service.CheckForUpdateAsync(Remote, onSide)).Expect<PackageUpdateInfo>();
			await Assert.That(info.PathChangedAtHead).IsFalse();
		}
		finally
		{
			Git("branch", "-D", "side");
		}

		var gone = (await service.GetManifestAsync(Remote with { Branch = "side" }, "who-where")).Expect<Error<string>>();
		await Assert.That(gone.Value).Contains("'side' not found");
	}

	/// <summary>A remote with no branch set is read at whatever its default branch is at the time.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task A_remote_without_a_branch_follows_its_default_branch()
	{
		var service = ServiceAt(NewCache());
		var remote = Remote with { Branch = null };
		await Assert.That((await service.RefreshAsync(remote)).Expect<PackageRepoSnapshot>().HeadCommit).IsEqualTo(RevParse("main"));

		Git("checkout", "-q", "-b", "trunk", "who-where/v1.0.0");
		try
		{
			await Assert.That((await service.RefreshAsync(remote)).Expect<PackageRepoSnapshot>().HeadCommit)
				.IsEqualTo(RevParse("who-where/v1.0.0"));
		}
		finally
		{
			Git("checkout", "-q", "main");
			Git("branch", "-D", "trunk");
		}
	}

	/// <summary>A release whose tag the repository dropped is not offered from a clone that had it.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task A_withdrawn_release_is_no_longer_listed()
	{
		var service = ServiceAt(NewCache());
		async Task<string[]> Versions() => (await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>()
			.Packages.Single(p => p.Path == "who-where").Versions.Select(v => v.Version).ToArray();

		Git("tag", "who-where/v8.8.0", "main");
		try
		{
			await Assert.That(await Versions()).Contains("8.8.0");
		}
		finally
		{
			Git("tag", "-d", "who-where/v8.8.0");
		}

		await Assert.That(await Versions()).DoesNotContain("8.8.0");
	}

	/// <summary>A clone outlives the server, so one that was damaged is downloaded again rather than failing for good.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	[Arguments("objects")]
	[Arguments("HEAD")]
	public async Task A_damaged_clone_is_downloaded_again(string part)
	{
		var cache = NewCache();
		(await ServiceAt(cache).RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();

		var target = Path.Join(OnlyClone(cache), part);
		foreach (var file in Directory.Exists(target) ? Directory.GetFiles(target, "*", SearchOption.AllDirectories) : [target])
		{
			File.SetAttributes(file, FileAttributes.Normal);
			File.Delete(file);
		}

		var manifest = (await ServiceAt(cache).GetManifestAsync(Remote, "who-where", "1.0.0")).Expect<PackageManifestSource>();
		await Assert.That(manifest.ManifestYaml).Contains("format-one");
	}

	/// <summary>A clone nothing has read for 30 days is deleted; a recent one, and a folder that is no clone, stay.</summary>
	[Test, NotInParallel(nameof(GitPackageSourceServiceTests))]
	public async Task Clones_nothing_reads_are_deleted()
	{
		var cache = NewCache();
		var clock = new StepClock();
		var service = ServiceAt(cache, clock);
		// The same repository under another address gets a clone of its own.
		var other = Remote with { Url = RepoDir + "/.git" };
		(await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
		var first = OnlyClone(cache);
		var unrelated = Directory.CreateDirectory(Path.Join(cache, "notes")).FullName;
		Directory.SetLastWriteTimeUtc(unrelated, clock.Now.UtcDateTime);

		clock.Now += TimeSpan.FromDays(29);
		(await service.RefreshAsync(other)).Expect<PackageRepoSnapshot>();
		await Assert.That(Directory.Exists(first)).IsTrue();

		clock.Now += TimeSpan.FromDays(2);
		(await service.RefreshAsync(other)).Expect<PackageRepoSnapshot>();
		await Assert.That(Directory.Exists(first)).IsFalse();
		await Assert.That(Directory.Exists(unrelated)).IsTrue();

		(await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
	}

	[Test]
	public async Task The_clones_sit_beside_the_world_unless_a_folder_is_named()
	{
		var world = Path.Join(FixtureRoot, "world");
		await Assert.That(GitPackageSourceService.FolderForWorld(world + Path.DirectorySeparatorChar, null)).IsEqualTo(world + ".package-clones");
		await Assert.That(GitPackageSourceService.FolderForWorld(world, FixtureRoot)).IsEqualTo(FixtureRoot);
	}
}
