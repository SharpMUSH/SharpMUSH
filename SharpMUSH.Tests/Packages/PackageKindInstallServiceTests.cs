using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Implementation.Packages;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Infrastructure;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// What <see cref="PackageKindInstallService"/> does for every kind of package it has a handler for, whichever kind it
/// is. Each kind's own content has its own tests.
/// </summary>
public class PackageKindInstallServiceTests
{
	/// <summary>A kind that only notes, in order, what it was asked to do.</summary>
	private sealed class NotingHandler(List<string> steps, bool putBackFails = false) : IPackageKindHandler
	{
		public PackageKind Kind => PackageKind.Theme;

		public PackageKindWording Wording { get; } = new("themes", "theme package", "Not read.", "not kept");

		public Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed)
			=> Task.FromResult(changeset);

		public Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken) => Change("apply");

		public Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force) => Change("remove");

		private Task<Result<PackageKindChange>> Change(string step)
		{
			steps.Add(step);
			return Task.FromResult<Result<PackageKindChange>>(new PackageKindChange([step], () =>
			{
				steps.Add("put back");
				return putBackFails ? throw new InvalidOperationException("no room") : Task.CompletedTask;
			})
			{
				FinishAsync = () =>
				{
					steps.Add("finish");
					return Task.CompletedTask;
				}
			});
		}
	}

	private sealed class World
	{
		public List<string> Steps { get; } = [];
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();
		public PackageKindInstallService Installer { get; }

		public World(PackageKind? installed = null, bool putBackFails = false, params InstalledPackageRecord[] others)
		{
			IReadOnlyList<InstalledPackageRecord> records = installed is { } kind
				? [new("dusk", "1.0.0", "file:///srv", "dusk/", "abc123", "main", DateTimeOffset.UnixEpoch, 1, Kind: kind)]
				: [];
			Registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(
				records is [var record] ? new Found<InstalledPackageRecord>(record) : new NotFound());
			Registry.GetInstalledPackagesAsync().Returns([.. records, .. others]);
			Registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns([]);
			Registry.GetAllPackageDependenciesAsync().Returns([]);
			Registry.GetPackageDependentsAsync(Arg.Any<string>()).Returns([]);
			Installer = new PackageKindInstallService(Substitute.For<IPackageInstallService>(), Registry, new PackageOperationGate(),
				new EngineVersion(new PackageVersion(1, 5, 0)), [new NotingHandler(Steps, putBackFails)]);
		}

		public Task<Result<PackageApplyResult>> ApplyAsync(int keepRevisions = 10, string depends = "")
			=> Installer.ApplyAsync(Manifest(depends),
				new PackageApplyRequest(new PackageApplySource("file:///srv", "dusk/", "abc123", "main"), new Dictionary<string, string>(), [],
					KeepRevisions: keepRevisions));
	}

	private static PackageManifest Manifest(string depends)
	{
		var tokens = string.Join(", ", ThemeTokens.Editable.Select(name => $"{name}: \"{BuiltInThemes.Phosphor.Tokens[name]}\""));
		return new PackageManifestService().ParseManifest($$"""
			format: "1.32"
			package: dusk
			title: Dusk
			version: 1.1.0
			kind: theme
			{{depends}}
			themes:
			  - id: dusk
			    name: Dusk
			    dark: true
			    tokens: { {{tokens}} }
			""").Expect<ParsedPackageManifest>().Manifest;
	}

	[Test]
	public async Task OldContentIsDeletedOnlyOnceTheNewVersionIsRecorded()
	{
		var world = new World();
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ => world.Steps.Add("record"));

		await Assert.That((await world.ApplyAsync()).Expect<PackageApplyResult>().Notes).IsEquivalentTo(["apply"]);

		await Assert.That(string.Join(", ", world.Steps)).IsEqualTo("apply, record, finish");
	}

	[Test]
	public async Task AnApplyThatCannotBeRecordedPutsTheContentBack()
	{
		var world = new World();
		world.Registry.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>()).Returns(Task.FromException(new IOException("disk full")));

		await Assert.That(async () => await world.ApplyAsync()).Throws<IOException>();

		await Assert.That(string.Join(", ", world.Steps)).IsEqualTo("apply, put back");
		await world.Registry.Received(1).RemoveInstalledPackageAsync("dusk");
	}

	[Test]
	public async Task AnUninstallThatCannotBeRecordedPutsTheContentBack()
	{
		var world = new World(PackageKind.Theme);
		world.Registry.RemoveInstalledPackageAsync(Arg.Any<string>()).Returns(Task.FromException(new IOException("disk full")));

		await Assert.That(async () => await world.Installer.UninstallAsync("dusk")).Throws<IOException>();

		await Assert.That(string.Join(", ", world.Steps)).IsEqualTo("remove, put back");
	}

	[Test]
	public async Task ContentThatCannotBePutBackIsReportedWithTheFirstFailure()
	{
		var world = new World(PackageKind.Theme, putBackFails: true);
		world.Registry.RemoveInstalledPackageAsync(Arg.Any<string>()).Returns(Task.FromException(new IOException("disk full")));

		var thrown = await Assert.That(async () => await world.Installer.UninstallAsync("dusk")).Throws<AggregateException>();

		await Assert.That(thrown!.InnerExceptions.Select(e => e.Message)).IsEquivalentTo(["disk full", "no room"]);
	}

	[Test]
	public async Task TheCurrentRevisionIsKeptWhateverTheRequestAsks()
	{
		var world = new World();

		(await world.ApplyAsync(keepRevisions: 0)).Expect<PackageApplyResult>();

		await world.Registry.Received(1).PrunePackageRevisionsAsync("dusk", 1);
	}

	[Test]
	public async Task AnUpgradeToAnotherKindWritesNothing()
	{
		var world = new World(PackageKind.Softcode);

		var refused = (await world.ApplyAsync()).Expect<Error<string>>();

		await Assert.That(refused.Value).IsEqualTo("A package upgrade cannot change kind. Uninstall the old package first.");
		await Assert.That(world.Steps).IsEmpty();
	}

	[Test]
	public async Task ADependencyThatMakesALoopWritesNothing()
	{
		var world = new World(others: new InstalledPackageRecord("extras", "1.0.0", "file:///srv", "extras/", "abc123", "main",
			DateTimeOffset.UnixEpoch, 1));
		world.Registry.GetAllPackageDependenciesAsync().Returns([new PackageDependencyRecord("extras", "dusk", ">=1.0")]);

		var refused = (await world.ApplyAsync(depends: "depends: [{ extras: \">=1.0\" }]")).Expect<Error<string>>();

		await Assert.That(refused.Value).StartsWith("Plan is blocked: its dependencies make a loop:");
		await Assert.That(world.Steps).IsEmpty();
	}

	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory Factory { get; init; }

	/// <summary>A kind without a handler would go to the installer for game objects, which installs nothing of it.</summary>
	[Test]
	public async Task EveryKindThatShipsOneBlockHasAHandler()
	{
		var handled = Factory.Services.GetServices<IPackageKindHandler>().Select(handler => handler.Kind);

		await Assert.That(handled).IsEquivalentTo(Enum.GetValues<PackageKind>().Where(PackageKindNames.ShipsOneBlock));
	}
}
