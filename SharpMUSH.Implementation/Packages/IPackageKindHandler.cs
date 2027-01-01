using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.Packages;

/// <summary>
/// What is particular to one kind of package that adds portal content rather than game objects: how its content is
/// planned, written, put back and removed. <see cref="PackageKindInstallService"/> does everything such kinds share:
/// the version, kind and dependency checks, reading the package's files, the install record and its history, and
/// undoing a write that could not be recorded.
/// </summary>
public interface IPackageKindHandler
{
	/// <summary>The kind of package this handles.</summary>
	PackageKind Kind { get; }

	/// <summary>How this kind is named in what the installer reports.</summary>
	PackageKindWording Wording { get; }

	/// <summary>What is wrong with the files of <paramref name="manifest"/>, which have been read; empty when nothing is.</summary>
	IReadOnlyList<string> FileProblems(PackageManifest manifest) => [];

	/// <summary>
	/// <paramref name="changeset"/> with what installing <paramref name="manifest"/> would change in this kind's content.
	/// Writes nothing. The files may not have been read.
	/// </summary>
	Task<PackageChangeset> PlanAsync(PackageChangeset changeset, PackageManifest manifest, InstalledPackageRecord? installed);

	/// <summary>
	/// Writes the content of <paramref name="manifest"/> in place of what the package's installed version added. An error is
	/// the whole message an administrator sees, and leaves the content as it was.
	/// </summary>
	Task<Result<PackageKindChange>> ApplyAsync(PackageManifest manifest, CancellationToken cancellationToken);

	/// <summary>
	/// Removes what <paramref name="packageId"/> added. An error is the reason alone, and leaves the content as it was.
	/// <paramref name="force"/> removes content the game uses as its default.
	/// </summary>
	Task<Result<PackageKindChange>> RemoveAsync(string packageId, bool force);

	/// <summary><paramref name="record"/>, the install record of <paramref name="manifest"/>, with what this kind keeps on it.</summary>
	InstalledPackageRecord Record(InstalledPackageRecord record, PackageManifest manifest) => record;
}

/// <summary>A write of one kind's content that has been made, and how to finish it or take it back.</summary>
/// <param name="Notes">What the write did, one line each, for the administrator.</param>
/// <param name="PutBackAsync">Restores the content from before the write. Throws when it cannot.</param>
public sealed record PackageKindChange(IReadOnlyList<string> Notes, Func<Task> PutBackAsync)
{
	/// <summary>Deletes what the content no longer uses. Runs once the package's record is written, after which nothing is put back.</summary>
	public Func<Task> FinishAsync { get; init; } = () => Task.CompletedTask;
}

/// <summary>How a kind of package is named in what the installer reports.</summary>
/// <param name="Block">The manifest key that holds the kind's content, which a problem with it is reported under.</param>
/// <param name="Package">The kind in a sentence, as in "theme package".</param>
/// <param name="FilesNotRead">The sentence for a package whose files have not been read.</param>
/// <param name="NotKept">Why a revision cannot be rolled back to, as a clause.</param>
/// <param name="Files">The package's files, at the start of a sentence.</param>
public sealed record PackageKindWording(string Block, string Package, string FilesNotRead, string NotKept, string Files = "Package files");
