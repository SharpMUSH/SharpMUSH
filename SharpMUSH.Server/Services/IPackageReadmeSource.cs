using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>A README read from a remote together with the files beside it, from one commit.</summary>
/// <param name="Markdown">The README as written.</param>
/// <param name="Files">The files of the folder it was read from, for the pictures it shows.</param>
public sealed record PackageReadmeFiles(string Markdown, IPackageFileSource Files);

/// <summary>
/// A package source that can read a README's pictures as well as its text. The Packages page asks for it on the
/// configured <see cref="IPackageSourceService"/>; a source without it shows READMEs with each picture's description.
/// </summary>
public interface IPackageReadmeSource
{
	/// <summary>
	/// The README of the repo root (<paramref name="path"/> empty) or a package folder, at the release tag for
	/// <paramref name="version"/> or the branch tip, with the files of that folder at the same commit.
	/// </summary>
	Task<Result<PackageReadmeFiles>> GetReadmeFilesAsync(PackageRemoteRecord remote, string path, string? version = null,
		CancellationToken cancellationToken = default);
}
