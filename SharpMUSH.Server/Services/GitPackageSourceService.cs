using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LibGit2Sharp;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// LibGit2Sharp-backed implementation of <see cref="IPackageSourceService"/>
/// (decisions 20.4, 20.14). Each remote has a bare clone in a folder named for
/// its URL, fetched on demand. All content reads come from commit trees; tag
/// fetches use forced refspecs so moved tags are visible to the moved-tag trust
/// check rather than silently ignored.
/// </summary>
/// <remarks>
/// A clone holds the release tags and the branches that were read, not the repository's other branches. It keeps their
/// history, which the update check compares an installed commit with. History costs little: on SharpMUSH.Packages it is
/// 3 MB of 89 MB, and the branches left out are another 113 MB.
///
/// A remote with an access token (<see cref="PackageRemoteTokens"/>) signs in with it, to its own host only; a remote
/// without one is read anonymously, and a sign-in request from it is answered with an error that says a token is
/// needed rather than libgit2's own text.
/// </remarks>
/// <param name="cacheRoot">The folder that holds the clones; a folder in the system's temporary one when not given.</param>
/// <param name="fetchReuse">
/// How long a fetch of a remote answers later reads of it with the same sign-in, so a page that asks several questions
/// of one remote (an update check per package, a browse, its READMEs) fetches it once. Zero fetches on every read.
/// </param>
public class GitPackageSourceService(
	IPackageManifestService manifests,
	string? cacheRoot = null,
	ISecretStore? secrets = null,
	IPackageRegistryService? registry = null,
	IPackageOperationGate? packageGate = null,
	TimeSpan fetchReuse = default,
	TimeProvider? clock = null) : IPackageSourceService, IPackageReadmeSource
{
	/// <summary>The <c>fetchReuse</c> the server runs with.</summary>
	public static readonly TimeSpan ServerFetchReuse = TimeSpan.FromSeconds(30);

	/// <summary>Names the folder of clones; unset, it is the world path plus <c>.package-clones</c>.</summary>
	public const string PathVariable = "SHARPMUSH_PACKAGE_CLONES_PATH";

	/// <summary>How long a clone that nothing reads is kept, such as one of a remote that was removed.</summary>
	public static readonly TimeSpan UnusedCloneAge = TimeSpan.FromDays(30);

	/// <summary>The folder of clones for the world at <paramref name="worldPath"/>, or <paramref name="configured"/>.</summary>
	public static string FolderForWorld(string worldPath, string? configured) => Path.GetFullPath(configured is { Length: > 0 }
		? configured
		: worldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".package-clones");

	private readonly string _cacheRoot = cacheRoot
		?? Path.Combine(Path.GetTempPath(), "sharpmush-packages");

	private readonly TimeProvider _clock = clock ?? TimeProvider.System;

	/// <summary>
	/// When each remote was last fetched, by URL, branch and sign-in: a read with another token, or none, fetches for itself,
	/// so a clone a token filled is never read without that token having been accepted.
	/// </summary>
	private readonly ConcurrentDictionary<string, DateTimeOffset> _fetchedAt = new(StringComparer.Ordinal);

	/// <summary>
	/// What each remote listed since it was last fetched, by URL. Reading it opens every manifest in the repository, and
	/// a review of several packages asks for it once per package. Read and written under the repository's lock.
	/// </summary>
	private readonly ConcurrentDictionary<string, List<(PackageRemoteRecord Remote, PackageRepoSnapshot Snapshot)>> _listed = new(StringComparer.Ordinal);

	/// <summary>The clones, by directory, that turned out to lack a file their commit names. The next read downloads them again.</summary>
	private readonly ConcurrentDictionary<string, bool> _incomplete = new(StringComparer.Ordinal);

	/// <summary>One lock per clone, by its directory.</summary>
	private static readonly ConcurrentDictionary<string, SemaphoreSlim> CloneLocks = new(StringComparer.Ordinal);

	private static SemaphoreSlim LockFor(string directory) => CloneLocks.GetOrAdd(directory, _ => new SemaphoreSlim(1, 1));

	/// <summary>Where the clone keeps the tip of <paramref name="branch"/>, or of the remote's default branch.</summary>
	private static string TipRef(string? branch) => $"refs/remotes/origin/{branch ?? "HEAD"}";

	/// <summary>The one branch a read needs, and every release tag.</summary>
	private static string[] FetchRefSpecs(string? branch) =>
	[
		$"+{(branch is null ? "HEAD" : $"refs/heads/{branch}")}:{TipRef(branch)}",
		"+refs/tags/*:refs/tags/*"
	];

	public async Task<Result<PackageRepoSnapshot>> RefreshAsync(
		PackageRemoteRecord remote, CancellationToken cancellationToken = default)
	{
		return await WithRepoAsync(remote, remote.Branch, repository =>
		{
			var listed = _listed.GetOrAdd(remote.Url, _ => []);
			if (listed.Find(listing => listing.Remote == remote).Snapshot is { } known)
			{
				return known;
			}

			var tip = ResolveTip(repository, remote.Branch);
			if (tip is null)
			{
				return new Result<PackageRepoSnapshot>(
					new Error<string>($"Remote '{remote.Name}': branch '{remote.Branch ?? "default"}' not found."));
			}

			var paths = DiscoverPackagePaths(tip);
			// One pass over the tags for every package: a pass per package walks every tag of the repo each time.
			var tags = ReadTags(repository);
			var entries = new List<PackageRepoEntry>();
			foreach (var path in paths.Order(StringComparer.Ordinal))
			{
				entries.Add(BuildEntry(tags, tip, path));
			}

			var snapshot = new PackageRepoSnapshot(remote.Name, remote.Url, tip.Sha, entries);
			listed.Add((remote, snapshot));
			return snapshot;
		}, cancellationToken);
	}

	public async Task<Result<PackageManifestSource>> GetManifestAsync(
		PackageRemoteRecord remote, string path, string? version = null,
		CancellationToken cancellationToken = default)
	{
		return await WithRepoAsync(remote, remote.Branch, repository =>
		{
			Commit? commit;
			if (version is null)
			{
				commit = ResolveTip(repository, remote.Branch);
				if (commit is null)
				{
					return new Result<PackageManifestSource>(
						new Error<string>($"Remote '{remote.Name}': branch '{remote.Branch ?? "default"}' not found."));
				}
			}
			else
			{
				var tag = ReleaseTag(repository, path, version);
				commit = tag?.PeeledTarget as Commit;
				if (commit is null)
				{
					return new Result<PackageManifestSource>(
						new Error<string>($"No release tag '{TagNameFor(path, version)}' on remote '{remote.Name}'."));
				}
			}

			var yaml = ReadBlob(commit, ManifestPathFor(path));
			if (yaml is null)
			{
				return new Result<PackageManifestSource>(
					new Error<string>($"No package.yaml under '{path}' at {(version is null ? "branch tip" : version)}."));
			}

			return new PackageManifestSource(yaml, commit.Sha, version);
		}, cancellationToken);
	}

	public async Task<Result<PackageUpdateInfo>> CheckForUpdateAsync(
		PackageRemoteRecord remote, InstalledPackageRecord installed,
		CancellationToken cancellationToken = default)
	{
		var branch = installed.PinnedBranch ?? remote.Branch;
		return await WithRepoAsync(remote, branch, repository =>
		{
			var path = (installed.SourcePath ?? "").TrimEnd('/');
			var tip = ResolveTip(repository, branch);
			if (tip is null)
			{
				return new Result<PackageUpdateInfo>(
					new Error<string>($"Remote '{remote.Name}': branch not found."));
			}

			var versions = CollectVersionTags(ReadTags(repository), path);
			var latest = versions.FirstOrDefault();

			var updateAvailable = false;
			if (latest is not null
				&& PackageVersion.TryParse(latest.Version, out var latestVersion)
				&& PackageVersion.TryParse(installed.Version, out var installedVersion))
			{
				updateAvailable = latestVersion.CompareTo(installedVersion) > 0;
			}

			// A package handed over from the bundled catalogue was installed from the server image, not from a commit
			// of this repo: it has no tag to have moved, and nothing here says how far its copy is from the tip.
			var fromCatalogue = installed.InstalledCommit == BundledPackageSource.SourceCommit;

			var installedCommit = fromCatalogue ? null : repository.Lookup<Commit>(installed.InstalledCommit);

			// Moved-tag trust check: the tag for the installed version must still hold the files we installed. A package
			// installed from the branch has another commit than its tag, with the same files under its path.
			var installedTag = ReleaseTag(repository, path, installed.Version);
			var tagMoved = !fromCatalogue && installedTag?.PeeledTarget is Commit tagged
				&& tagged.Sha != installed.InstalledCommit
				&& (installedCommit is null || FilesUnder(tagged) != FilesUnder(installedCommit));

			// Dev-channel signal: anything under the path changed since install?
			var pathChanged = false;
			if (installedCommit is null)
			{
				// History rewritten, commit unreachable, or handed over from the catalogue — surface as changed.
				pathChanged = true;
			}
			else if (installedCommit.Sha != tip.Sha)
			{
				var prefix = path.Length == 0 ? "" : path + "/";
				pathChanged = repository.Diff
					.Compare<TreeChanges>(installedCommit.Tree, tip.Tree)
					.Any(change => change.Path.StartsWith(prefix, StringComparison.Ordinal)
						|| change.OldPath.StartsWith(prefix, StringComparison.Ordinal));
			}

			return new PackageUpdateInfo(
				installed.Version, latest?.Version, latest?.Commit, updateAvailable, pathChanged, tagMoved);

			// Git's hash of everything under the package's path, or null when the commit has no such folder.
			ObjectId? FilesUnder(Commit commit) => path.Length == 0 ? commit.Tree.Id : commit[path]?.Target.Id;
		}, cancellationToken);
	}

	public async Task<Result<CommunityRepoDirectory>> GetCommunityListingsAsync(
		PackageRemoteRecord remote, CancellationToken cancellationToken = default)
	{
		return await WithRepoAsync(remote, remote.Branch, repository =>
		{
			var tip = ResolveTip(repository, remote.Branch);
			if (tip is null)
			{
				return new Result<CommunityRepoDirectory>(
					new Error<string>($"Remote '{remote.Name}': branch '{remote.Branch ?? "default"}' not found."));
			}

			var listings = new List<CommunityRepoListing>();
			var errors = new List<string>();

			if (tip["community"]?.Target is Tree communityTree)
			{
				foreach (var entry in communityTree)
				{
					if (entry.TargetType != TreeEntryTargetType.Blob
						|| entry.Name.StartsWith('_') || entry.Name.StartsWith('.')
						|| !(entry.Name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
							|| entry.Name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)))
					{
						continue;
					}

					switch (manifests.ParseCommunityListing(((Blob)entry.Target).GetContentText()))
					{
						case CommunityRepoListing listing:
							listings.Add(listing);
							break;
						case PackageManifestFailure failure:
							errors.Add(
								$"community/{entry.Name}: {string.Join("; ", failure.Errors.Select(e => e.ToString()))}");
							break;
					}
				}
			}

			return new CommunityRepoDirectory(
				listings.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList(),
				errors);
		}, cancellationToken);
	}

	public async Task<Result<string>> GetReadmeAsync(
		PackageRemoteRecord remote, string path, string? version = null,
		CancellationToken cancellationToken = default)
	{
		return await WithRepoAsync(remote, remote.Branch, repository =>
		{
			Commit? commit;
			if (version is null)
			{
				commit = ResolveTip(repository, remote.Branch);
			}
			else
			{
				commit = ReleaseTag(repository, path, version)?.PeeledTarget as Commit;
			}

			if (commit is null)
			{
				return new Result<string>(new Error<string>(
					$"Remote '{remote.Name}': {(version is null ? "branch tip" : $"release tag for {version}")} not found."));
			}

			var directory = path.TrimEnd('/');
			foreach (var candidate in PackageReadme.FileNames)
			{
				var readmePath = directory.Length == 0 ? candidate : $"{directory}/{candidate}";
				switch (ReadBlobBytes(repository, commit, readmePath, PackageReadme.MaxBytes, cancellationToken))
				{
					case byte[] bytes:
						return PackageReadme.Decode(bytes) is string content
							? content
							: new Result<string>(new Error<string>($"{readmePath} is not UTF-8 text."));
					case PackageFileTooLarge:
						return new Result<string>(new Error<string>(
							$"{readmePath} is larger than {PackageReadme.MaxBytes / 1024} KB."));
				}
			}

			return new Result<string>(new Error<string>(
				$"No README.md under '{(directory.Length == 0 ? "repo root" : directory)}' on remote '{remote.Name}'."));
		}, cancellationToken);
	}

	/// <inheritdoc />
	public async Task<Result<PackageReadmeFiles>> GetReadmeFilesAsync(
		PackageRemoteRecord remote, string path, string? version = null, CancellationToken cancellationToken = default)
	{
		// The README and its pictures come from one commit, so a branch that moves between reads cannot pair them wrongly.
		var commit = await WithRepoAsync(remote, remote.Branch, repository => (version is null
				? ResolveTip(repository, remote.Branch)
				: ReleaseTag(repository, path, version)?.PeeledTarget as Commit) is { } found
			? new Result<string>(found.Sha)
			: new Result<string>(new Error<string>(
				$"Remote '{remote.Name}': {(version is null ? "branch tip" : $"release tag for {version}")} not found.")), cancellationToken);
		if (commit is not string sha)
		{
			return commit is Error<string> error ? error : new Error<string>($"Remote '{remote.Name}' cannot be read.");
		}

		if (await GetFileSourceAsync(remote, path, sha, cancellationToken) is not IPackageFileSource files)
		{
			return new Error<string>($"Remote '{remote.Name}': '{path}' cannot be read.");
		}

		if (await PackageReadme.ReadAsync(files, cancellationToken) is string markdown)
		{
			return new PackageReadmeFiles(markdown, files);
		}

		// The plain read says why there is none: missing, too large, or not UTF-8.
		return await GetReadmeAsync(remote, path, version, cancellationToken) is Error<string> missing
			? missing
			: new Error<string>($"No readable README.md under '{(path.TrimEnd('/') is { Length: > 0 } dir ? dir : "repo root")}' on remote '{remote.Name}'.");
	}

	public async Task<Result<IPackageFileSource>> GetFileSourceAsync(
		PackageRemoteRecord remote, string path, string commit, CancellationToken cancellationToken = default)
	{
		return await WithRepoAsync(remote, remote.Branch, repository =>
		{
			if (repository.Lookup<Commit>(commit) is not { } resolved)
			{
				return new Result<IPackageFileSource>(
					new Error<string>($"Remote '{remote.Name}': commit '{commit}' is not in the cache."));
			}

			// Only the directory's trees are read here, for each file's object id; a file's bytes are read when
			// it is asked for, and only if it fits.
			var directory = path.TrimEnd('/');
			var blobs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
			var visited = 0;
			if ((directory.Length == 0 ? resolved.Tree : resolved[directory]?.Target as Tree) is { } tree
				&& !IndexBlobs(tree, "", blobs, ref visited, cancellationToken))
			{
				return new Result<IPackageFileSource>(new Error<string>(
					$"Remote '{remote.Name}': '{directory}' holds more than {MaxPackageFiles} files."));
			}

			return new Result<IPackageFileSource>(new GitCommitFileSource(this, remote, blobs));
		}, cancellationToken);
	}

	/// <summary>The most files a package directory may hold.</summary>
	public const int MaxPackageFiles = 100_000;

	/// <summary>
	/// Every blob under <paramref name="tree"/> by its path below it with <c>/</c> between folders, without reading
	/// any of them; false when there are more than <see cref="MaxPackageFiles"/> entries, folders included, since
	/// a tree can name the same folder many times over. A symbolic link is left out.
	/// </summary>
	private static bool IndexBlobs(Tree tree, string prefix, Dictionary<string, ObjectId> blobs, ref int visited,
		CancellationToken cancellationToken)
	{
		foreach (var entry in tree)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (++visited > MaxPackageFiles)
			{
				return false;
			}

			switch (entry.TargetType)
			{
				case TreeEntryTargetType.Blob when entry.Mode != Mode.SymbolicLink:
					blobs[prefix + entry.Name] = entry.Target.Id;
					break;
				case TreeEntryTargetType.Tree
					when !IndexBlobs((Tree)entry.Target, $"{prefix}{entry.Name}/", blobs, ref visited, cancellationToken):
					return false;
			}
		}

		return true;
	}

	/// <summary>
	/// The files under one package directory at one commit, read from the cached clone one at a time and never
	/// fetched again, so what is read is what the commit holds. A file is copied only when it fits the reader's
	/// limit; anything the package does not ask for is never read. A pack reads its files one after another, so
	/// the clone stays open between reads and is closed once they stop.
	/// </summary>
	private sealed class GitCommitFileSource(GitPackageSourceService service, PackageRemoteRecord remote,
		IReadOnlyDictionary<string, ObjectId> blobs) : IPackageFileSource
	{
		private static readonly TimeSpan IdleClose = TimeSpan.FromSeconds(2);

		private readonly SemaphoreSlim _gate = LockFor(service.CacheDirectoryFor(remote.Url));

		// Used and replaced only while _gate is held.
		private Repository? _open;
		private Timer? _idle;

		public async Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> await ReadFileAsync(path, Array.MaxLength, cancellationToken) is byte[] bytes ? bytes : null;

		public async Task<PackageFileRead> ReadFileAsync(string path, long maxBytes, CancellationToken cancellationToken = default)
		{
			if (PackageFilePath.Normalize(path) is not { } normalized || !blobs.TryGetValue(normalized, out var id))
			{
				return new NotFound();
			}

			await _gate.WaitAsync(cancellationToken);
			try
			{
				return await Task.Run(() => Read(normalized, id, maxBytes, cancellationToken), cancellationToken);
			}
			finally
			{
				_idle ??= new Timer(_ => Close());
				_idle.Change(IdleClose, Timeout.InfiniteTimeSpan);
				_gate.Release();
			}
		}

		/// <summary>
		/// The file the commit holds at <paramref name="path"/>; an error, not <see cref="NotFound"/>, when the clone
		/// can no longer give it, since the package does have the file.
		/// </summary>
		private PackageFileRead Read(string path, ObjectId id, long maxBytes, CancellationToken cancellationToken)
		{
			try
			{
				return Open() is not { } repository
					? new Error<string>($"Remote '{remote.Name}': the cached clone is gone; refresh the remote.")
					: repository.Lookup<Blob>(id) is { } blob
						? ReadBlobBytes(repository, blob, maxBytes, cancellationToken)
						: Incomplete(path);
			}
			catch (Exception ex) when (ex is LibGit2SharpException or IOException)
			{
				return new Error<string>($"Remote '{remote.Name}': {path} could not be read from the cached clone: {ex.Message}");
			}
		}

		private Error<string> Incomplete(string path)
		{
			_open?.Dispose();
			_open = null;
			service._incomplete[service.CacheDirectoryFor(remote.Url)] = true;
			return new Error<string>($"Remote '{remote.Name}': the cached clone is missing {path}; refresh the remote.");
		}

		/// <summary>The cached clone, without fetching or cloning; null when there is none.</summary>
		private Repository? Open()
		{
			var directory = service.CacheDirectoryFor(remote.Url);
			return _open ??= Repository.IsValid(directory) ? new Repository(directory) : null;
		}

		private void Close()
		{
			// A read in progress keeps it open; that read schedules the next close.
			if (!_gate.Wait(0))
			{
				return;
			}

			try
			{
				_open?.Dispose();
				_open = null;
			}
			finally
			{
				_gate.Release();
			}
		}
	}

	/// <summary>
	/// The blob at <paramref name="path"/> in <paramref name="commit"/>, when it is at most <paramref name="maxBytes"/>
	/// long. A symbolic link is not a file the package carries.
	/// </summary>
	private static PackageFileRead ReadBlobBytes(Repository repository, Commit commit, string path, long maxBytes,
		CancellationToken cancellationToken)
		=> commit[path] is { TargetType: TreeEntryTargetType.Blob, Target: Blob blob } entry && entry.Mode != Mode.SymbolicLink
			? ReadBlobBytes(repository, blob, maxBytes, cancellationToken)
			: new NotFound();

	/// <summary>
	/// <paramref name="blob"/>'s bytes when it is at most <paramref name="maxBytes"/> long. Its length comes from the
	/// object header, so a larger blob is refused before it is copied.
	/// </summary>
	private static PackageFileRead ReadBlobBytes(Repository repository, Blob blob, long maxBytes, CancellationToken cancellationToken)
	{
		var length = repository.ObjectDatabase.RetrieveObjectMetadata(blob.Id).Size;
		if (length > maxBytes || length > Array.MaxLength)
		{
			return new PackageFileTooLarge(length);
		}

		var bytes = new byte[length];
		using var stream = blob.GetContentStream();
		var offset = 0;
		while (offset < bytes.Length)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var read = stream.Read(bytes, offset, Math.Min(81920, bytes.Length - offset));
			if (read == 0)
			{
				break;
			}

			offset += read;
		}

		if (offset != bytes.Length || stream.ReadByte() != -1)
		{
			throw new IOException($"Blob {blob.Sha} did not have the length its header gave.");
		}

		return bytes;
	}

	/// <summary>
	/// Whether <paramref name="remote"/> is a configured remote, by name and URL. A token belongs to the remote it was
	/// given for: a record made up for one read (a community listing, the default official remote, an installed
	/// package's source) may share a configured remote's name while pointing somewhere else, and signs in with nothing.
	/// </summary>
	private async ValueTask<bool> IsConfiguredAsync(PackageRemoteRecord remote)
		=> registry is null
			|| (await registry.GetPackageRemotesAsync()).Any(configured =>
				configured.Name == remote.Name && string.Equals(configured.Url, remote.Url, StringComparison.Ordinal));

	private async ValueTask<FoundResult<PackageRemoteToken>> TokenForAsync(ISecretStore secrets, PackageRemoteRecord remote,
		CancellationToken cancellationToken)
		=> await IsConfiguredAsync(remote)
			? await PackageRemoteTokens.ForAsync(secrets, remote, cancellationToken)
			: new NotFound();

	private async Task<Result<T>> WithRepoAsync<T>(
		PackageRemoteRecord remote,
		string? branch,
		Func<Repository, Result<T>> action,
		CancellationToken cancellationToken)
	{
		PackageRemoteToken? token = null;
		if (secrets is not null)
		{
			// Under the package gate, which every remote move and token write holds: the URL and the token read here
			// are one snapshot, so a token is never paired with a URL it was not given for.
			var read = packageGate is null
				? await TokenForAsync(secrets, remote, cancellationToken)
				: await packageGate.RunAsync(() => TokenForAsync(secrets, remote, cancellationToken).AsTask(), cancellationToken);
			switch (read)
			{
				case PackageRemoteToken found:
					token = found;
					break;
				case Error<string> error:
					return new Result<T>(error);
			}
		}

		var directory = CacheDirectoryFor(remote.Url);
		var gate = LockFor(directory);
		await gate.WaitAsync(cancellationToken);
		try
		{
			return await Task.Run(() =>
			{
				var signIn = new RemoteSignIn(token);
				try
				{
					var fetchKey = FetchKey(remote.Url, branch, token);
					if (_incomplete.TryRemove(directory, out _))
					{
						DeleteClone(directory);
					}

					if (!Repository.IsValid(directory) || !FetchedRecently(fetchKey))
					{
						_listed.TryRemove(remote.Url, out _);
						Fetch(directory, remote.Url, branch, signIn);
						if (IsDamaged(directory, branch))
						{
							DeleteClone(directory);
							signIn = new RemoteSignIn(token);
							Fetch(directory, remote.Url, branch, signIn);
						}

						_fetchedAt[fetchKey] = _clock.GetUtcNow();
						Directory.SetLastWriteTimeUtc(directory, _clock.GetUtcNow().UtcDateTime);
						DeleteUnusedClones();
					}

					using var repository = new Repository(directory);
					return action(repository);
				}
				catch (LibGit2SharpException ex)
				{
					return new Result<T>(
						new Error<string>($"Remote '{remote.Name}' ({remote.Url}): {signIn.Explain(ex)}"));
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					return new Result<T>(
						new Error<string>($"Remote '{remote.Name}' ({remote.Url}): its copy on this server could not be used: {ex.Message}"));
				}
			}, cancellationToken);
		}
		finally
		{
			gate.Release();
		}
	}

	/// <summary>Brings <paramref name="branch"/> and the release tags up to date, in a new clone when there is none.</summary>
	private void Fetch(string directory, string url, string? branch, RemoteSignIn signIn)
	{
		if (!Repository.IsValid(directory))
		{
			DeleteClone(directory);
			Repository.Init(directory, isBare: true);
		}

		using var repository = new Repository(directory);
		if (repository.Network.Remotes["origin"] is null)
		{
			// The clone outlives the server, so a commit must be on the disk before a branch or tag names it.
			repository.Config.Set("core.fsyncObjectFiles", true);
			repository.Network.Remotes.Add("origin", url);
		}

		// TagFetchMode.None disables libgit2's opportunistic tag following (which refuses to move existing tags) so the
		// explicit forced tag refspec wins: moved tags MUST become visible for the trust check. Prune drops a release
		// or branch that the remote no longer has.
		Commands.Fetch(repository, "origin", FetchRefSpecs(branch),
			new FetchOptions { TagFetchMode = TagFetchMode.None, Prune = true, CredentialsProvider = signIn.Provide }, null);
	}

	/// <summary>
	/// Whether the clone names a commit for the branch but cannot read it, as when its pack file was cut short. A fetch
	/// does not repair that, since the remote is told the commit is already here.
	/// </summary>
	private static bool IsDamaged(string directory, string? branch)
	{
		using var repository = new Repository(directory);
		return repository.Refs[TipRef(branch)] is not null && ResolveTip(repository, branch) is null;
	}

	/// <summary>Deletes the clones nothing has fetched for <see cref="UnusedCloneAge"/>. One in use is left for the next time.</summary>
	private void DeleteUnusedClones()
	{
		foreach (var directory in Directory.EnumerateDirectories(_cacheRoot))
		{
			if (!IsCloneName(Path.GetFileName(directory))
				|| _clock.GetUtcNow().UtcDateTime - Directory.GetLastWriteTimeUtc(directory) < UnusedCloneAge)
			{
				continue;
			}

			var gate = LockFor(directory);
			if (!gate.Wait(0))
			{
				continue;
			}

			try
			{
				DeleteClone(directory);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// It only takes up space; the next fetch tries again.
			}
			finally
			{
				gate.Release();
			}
		}
	}

	/// <summary>Deletes a clone. What was fetched into it counts as fetched no longer, for any branch.</summary>
	private void DeleteClone(string directory)
	{
		_fetchedAt.Clear();
		if (!Directory.Exists(directory))
		{
			return;
		}

		// Git marks its pack files read-only, and Windows does not delete a read-only file.
		foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
		{
			File.SetAttributes(file, FileAttributes.Normal);
		}

		Directory.Delete(directory, recursive: true);
	}

	/// <summary>
	/// Answers one fetch's requests for credentials: the remote's token, once, and only to the remote's own host. A
	/// second request means the host refused the token, so it is not sent again; libgit2 would otherwise replay it
	/// until its own limit. Each refusal is thrown, which libgit2 turns into the fetch's error, and remembered, so
	/// <see cref="Explain"/> can say what happened in words an admin can act on.
	/// </summary>
	private sealed class RemoteSignIn(PackageRemoteToken? token)
	{
		private SignInOutcome _outcome = SignInOutcome.NotAsked;

		public Credentials Provide(string url, string usernameFromUrl, SupportedCredentialTypes types)
		{
			_outcome = Next(url, types);
			return _outcome == SignInOutcome.Sent
				? new UsernamePasswordCredentials { Username = token!.UserName, Password = token.Token }
				: throw new SignInStopped();
		}

		private SignInOutcome Next(string url, SupportedCredentialTypes types)
		{
			if (token is null)
			{
				return SignInOutcome.NeedsToken;
			}

			if (_outcome is SignInOutcome.Sent or SignInOutcome.Refused)
			{
				return SignInOutcome.Refused;
			}

			if (!SameHost(url, token.Host))
			{
				return SignInOutcome.OtherHost;
			}

			return types.HasFlag(SupportedCredentialTypes.UsernamePassword) ? SignInOutcome.Sent : SignInOutcome.Unsupported;
		}

		private const string Refused = "the access token was refused. It is wrong, expired or revoked: give this remote a new one.";

		/// <summary>What went wrong, for an admin: the sign-in's part when it had one, else libgit2's message.</summary>
		public string Explain(LibGit2SharpException ex) => _outcome switch
		{
			SignInOutcome.NeedsToken =>
				"the repository asks to sign in. If it is private, give this remote an access token that can read it.",
			SignInOutcome.Refused =>
				Refused,
			SignInOutcome.Sent when IsRefused(ex) =>
				Refused,
			SignInOutcome.OtherHost =>
				"a different host asked for the access token, so it was not sent. Use the repository's own address as the URL.",
			SignInOutcome.Unsupported =>
				"the repository asks for a kind of sign-in other than a user name and token.",
			SignInOutcome.Sent when IsNotFound(ex) =>
				"not found with this access token. Check the URL, and that the token may read this repository's contents.",
			SignInOutcome.NotAsked when IsNotFound(ex) =>
				"not found. Check the URL; if the repository is private, give this remote an access token that can read it.",
			_ => ex.Message
		};

		private static bool SameHost(string url, string host)
			=> Uri.TryCreate(url, UriKind.Absolute, out var asked)
				&& string.Equals(asked.Host, host, StringComparison.OrdinalIgnoreCase);

		/// <summary>
		/// libgit2's message for an HTTP 401 that asked for nothing again: Gitea answers a revoked token so, with no
		/// <c>WWW-Authenticate</c>, and libgit2 then reports authentication it does not support.
		/// </summary>
		private static bool IsRefused(LibGit2SharpException ex)
			=> ex.Message.Contains("authentication", StringComparison.OrdinalIgnoreCase)
				|| ex.Message.Contains("401", StringComparison.Ordinal);

		/// <summary>libgit2's message for an HTTP 404, which GitHub answers for a repository the token cannot see.</summary>
		private static bool IsNotFound(LibGit2SharpException ex)
			=> ex.Message.Contains("404", StringComparison.Ordinal);
	}

	private enum SignInOutcome
	{
		NotAsked,
		Sent,
		NeedsToken,
		Refused,
		OtherHost,
		Unsupported
	}

	/// <summary>Thrown to libgit2 from a credentials request that gets no credentials; libgit2 stops the fetch with it.</summary>
	private sealed class SignInStopped() : Exception("Sign-in stopped.");

	private bool FetchedRecently(string key)
		=> fetchReuse > TimeSpan.Zero
			&& _fetchedAt.TryGetValue(key, out var at)
			&& _clock.GetUtcNow() - at < fetchReuse;

	/// <summary>The URL, the branch and a hash of the token it was read with; the token itself is never kept.</summary>
	private static string FetchKey(string url, string? branch, PackageRemoteToken? token)
		=> token is null
			? $"{url}\n{branch}"
			: $"{url}\n{branch}\n{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{token.UserName}\n{token.Token}")))}";

	private const int CloneNameLength = 16;

	private string CacheDirectoryFor(string url) => Path.Combine(
		_cacheRoot,
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..CloneNameLength]);

	/// <summary>Whether <paramref name="name"/> could be one <see cref="CacheDirectoryFor"/> gave.</summary>
	private static bool IsCloneName(string name) => name.Length == CloneNameLength && name.All(char.IsAsciiHexDigitLower);

	private static Commit? ResolveTip(Repository repository, string? branch)
		=> repository.Refs[TipRef(branch)]?.ResolveToDirectReference()?.Target as Commit;

	private List<string> DiscoverPackagePaths(Commit tip)
	{
		// index.yaml is the fast path; a broken index falls back to a tree scan.
		var indexYaml = ReadBlob(tip, "index.yaml");
		if (indexYaml is not null)
		{
			if (manifests.ParseIndex(indexYaml) is PackageIndex index)
			{
				return index.Packages.Select(p => p.Path.TrimEnd('/')).ToList();
			}
		}

		var found = new List<string>();
		ScanTree(tip.Tree, "", found);
		return found;
	}

	private static void ScanTree(Tree tree, string prefix, List<string> found)
	{
		foreach (var entry in tree)
		{
			switch (entry.TargetType)
			{
				case TreeEntryTargetType.Tree:
					ScanTree((Tree)entry.Target, $"{prefix}{entry.Name}/", found);
					break;
				case TreeEntryTargetType.Blob when entry.Name == "package.yaml":
					found.Add(prefix.TrimEnd('/'));
					break;
			}
		}
	}

	private PackageRepoEntry BuildEntry(IReadOnlyList<(string Name, Commit? Commit)> tags, Commit tip, string path)
	{
		var versions = CollectVersionTags(tags, path);
		return ReadBlob(tip, ManifestPathFor(path)) is { } yaml
			&& manifests.ParseManifest(yaml) is ParsedPackageManifest { Manifest: var manifest }
			? PackageRepoEntry.From(path, manifest, versions)
			: new PackageRepoEntry(path, null, null, null, versions);
	}

	/// <summary>Every tag of the repo, with the commit it points at (none for a tag on anything else).</summary>
	private static List<(string Name, Commit? Commit)> ReadTags(Repository repository)
		=> repository.Tags.Select(tag => (tag.FriendlyName, tag.PeeledTarget as Commit)).ToList();

	/// <summary>Release tags for a package path, newest version first.</summary>
	private static List<PackageVersionTag> CollectVersionTags(IEnumerable<(string Name, Commit? Commit)> repoTags, string path)
	{
		var prefix = path.Length == 0 ? "v" : $"{path}/v";
		var tags = new List<(PackageVersion Version, PackageVersionTag Tag)>();
		foreach (var (name, target) in repoTags.Where(tag => tag.Name.StartsWith(prefix, StringComparison.Ordinal)))
		{
			var versionText = name[prefix.Length..];
			// Reject deeper paths that share the prefix (e.g. "bbs/v1" vs "bbs/extras/v1").
			if (versionText.Contains('/') || !PackageVersion.TryParse(versionText, out var version))
			{
				continue;
			}

			if (target is { } commit)
			{
				tags.Add((version, new PackageVersionTag(version.ToString(), name, commit.Sha)));
			}
		}

		return tags
			.OrderByDescending(t => t.Version)
			.Select(t => t.Tag)
			.ToList();
	}

	private static string ManifestPathFor(string path) =>
		path.Length == 0 ? "package.yaml" : $"{path.TrimEnd('/')}/package.yaml";

	/// <summary>The tag of a release; one written short, as <c>v1.2</c> for 1.2.0, is found by the version it means.</summary>
	private static Tag? ReleaseTag(Repository repository, string path, string version)
		=> repository.Tags[TagNameFor(path, version)]
			?? (CollectVersionTags(ReadTags(repository), path.TrimEnd('/')).Find(tag => tag.Version == version) is { } release
				? repository.Tags[release.TagName] : null);

	private static string TagNameFor(string path, string version)
	{
		var trimmed = path.TrimEnd('/');
		return trimmed.Length == 0 ? $"v{version}" : $"{trimmed}/v{version}";
	}

	private static string? ReadBlob(Commit commit, string path) =>
		commit[path]?.Target is Blob blob ? blob.GetContentText() : null;
}
