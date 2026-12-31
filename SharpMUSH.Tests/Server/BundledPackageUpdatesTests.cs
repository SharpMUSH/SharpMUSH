using System.Net;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Server.Services;
using static SharpMUSH.Tests.Server.BundledArchives;

namespace SharpMUSH.Tests.Server;

/// <summary>Newer versions of the bundled packages, published for a server's release after it came out.</summary>
public class BundledPackageUpdatesTests
{
	private const string Id = "wiki-reader";

	private sealed class Clock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private static Task<BundledPackageCopy> NewestAsync(BundledPackageUpdates updates, string id = Id) =>
		updates.NewestAsync(id, BundledPackageUpdates.CheckAge, CancellationToken.None);

	[Test]
	public async Task ANewerVersionIsOfferedWithItsOwnFilesAndReadme()
	{
		var site = Site.With(Zip("1.5.0", (Id + "/package.yaml", Manifest(Id, "99.0.0")), (Id + "/README.md", "# Newer"),
			(Id + "/shots/a.txt", "picture")));
		var updates = From(site);

		var copy = await NewestAsync(updates);

		await Assert.That(copy.ManifestYaml).Contains("99.0.0");
		await Assert.That(copy.Commit).IsEqualTo("abc123");
		await Assert.That(copy.Readme).IsEqualTo("# Newer");
		await Assert.That(await copy.Files.ReadFileAsync("shots/a.txt")).IsEquivalentTo("picture"u8.ToArray());
		await Assert.That(await copy.Files.ReadFileAsync("../catalogue.json")).IsNull();
		await Assert.That(updates.Problem).IsNull();
		await Assert.That(site.Requests.Single()!.AbsoluteUri)
			.IsEqualTo("https://github.com/SharpMUSH/SharpMUSH/releases/download/v1.5.0/bundled-packages.zip");
	}

	[Test]
	[Arguments("version: \"0.0.1\"", "wiki-reader", "an older version")]
	[Arguments("version: \"99.0.0\"\nrequires_server: \">=1.6.0\"", "wiki-reader", "one for a newer server")]
	[Arguments("version: \"99.0.0\"\nmaximum_server: \"1.4\"", "wiki-reader", "one for an older server")]
	[Arguments("version: \"99.0.0\"", "somebody-else", "a folder that holds another package")]
	public async Task AVersionThatIsNotNewerForThisServerIsLeftOut(string lines, string name, string why)
	{
		var yaml = string.Join('\n', BundledPackages.ManifestYaml(Id).Split('\n')
			.Where(line => !line.StartsWith("requires_server:", StringComparison.Ordinal))
			.Select(line => line.StartsWith("version:", StringComparison.Ordinal) ? lines
				: line.StartsWith("package:", StringComparison.Ordinal) ? $"package: {name}" : line));

		var copy = await NewestAsync(From(Site.With(Zip("1.5.0", (Id + "/package.yaml", yaml)))));

		await Assert.That(copy.Commit).IsEqualTo(BundledPackages.SourceCommit).Because(why);
	}

	[Test]
	public async Task AReleaseWithoutAnArchiveHasNoNewerVersions()
	{
		var updates = From(new Site());

		await Assert.That((await NewestAsync(updates)).ManifestYaml).IsEqualTo(BundledPackages.ManifestYaml(Id));
		await Assert.That(updates.Problem).IsNull();
	}

	[Test]
	public async Task AnArchiveForAnotherServerOrADamagedOneIsRefusedWithTheReason()
	{
		var other = From(Site.With(Zip("1.4.1", (Id + "/package.yaml", Manifest(Id, "99.0.0")))));
		await Assert.That((await NewestAsync(other)).Commit).IsEqualTo(BundledPackages.SourceCommit);
		await Assert.That(other.Problem).IsEqualTo("The file of newer versions was made for SharpMUSH 1.4.1, not 1.5.0.");

		var damaged = From(Site.With([1, 2, 3]));
		await Assert.That((await NewestAsync(damaged)).Commit).IsEqualTo(BundledPackages.SourceCommit);
		await Assert.That(damaged.Problem).IsEqualTo("The file at github.com is damaged.");
	}

	[Test]
	public async Task OneCheckAsksOnceAndAFailureKeepsWhatWasFound()
	{
		var clock = new Clock();
		var site = Site.With(Zip("1.5.0", (Id + "/package.yaml", Manifest(Id, "99.0.0"))));
		var updates = From(site, clock);
		await Task.WhenAll(BundledPackages.All.Take(20).Select(p => NewestAsync(updates, p.PackageId)));
		await Assert.That(site.Requests.Count).IsEqualTo(1);

		clock.Now += BundledPackageUpdates.CheckAge;
		site.Answer = () => new(HttpStatusCode.BadGateway);

		await Assert.That((await NewestAsync(updates)).ManifestYaml).Contains("99.0.0");
		await Assert.That(site.Requests.Count).IsEqualTo(2);
		await Assert.That(updates.Problem).IsEqualTo("The site github.com answered 502.");
	}

	[Test]
	public async Task TheAddressCanBeChangedOrTurnedOff()
	{
		await Assert.That(BundledPackageUpdateOptions.Parse("https://files.example/{version}.zip", Engine).Address!.AbsoluteUri)
			.IsEqualTo("https://files.example/1.5.0.zip");
		await Assert.That(BundledPackageUpdateOptions.Parse("false", Engine)).IsEqualTo(BundledPackageUpdateOptions.Off);
		await Assert.That(BundledPackageUpdateOptions.Parse("file:///etc/passwd", Engine)).IsEqualTo(BundledPackageUpdateOptions.Off);
	}
}
