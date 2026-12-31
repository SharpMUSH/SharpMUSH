using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>Where newer versions of the bundled packages are downloaded from.</summary>
/// <param name="Address">The archive for this server's version, or null when looking for newer versions is off.</param>
public sealed record BundledPackageUpdateOptions(Uri? Address)
{
	/// <summary>The environment variable naming another address, with <c>{version}</c> for the server's version, or <c>false</c>.</summary>
	public const string Variable = "SHARPMUSH_BUNDLED_UPDATES_URL";

	/// <summary>The archive attached to the server's own release.</summary>
	public const string DefaultAddress =
		"https://github.com/SharpMUSH/SharpMUSH/releases/download/v{version}/bundled-packages.zip";

	/// <summary>No looking for newer versions.</summary>
	public static readonly BundledPackageUpdateOptions Off = new((Uri?)null);

	/// <summary>Reads <see cref="Variable"/> for <paramref name="engine"/>; a value that is not a web address turns the look off.</summary>
	public static BundledPackageUpdateOptions Parse(string? value, EngineVersion engine) =>
		Uri.TryCreate((string.IsNullOrWhiteSpace(value) ? DefaultAddress : value.Trim())
			.Replace("{version}", engine.Current.ToString(), StringComparison.Ordinal), UriKind.Absolute, out var address)
		&& (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
			? new(address)
			: Off;
}

/// <summary>One bundled package as it can be installed now: the copy inside this server, or a newer one made for it.</summary>
/// <param name="ManifestYaml">The text of its <c>package.yaml</c>.</param>
/// <param name="Commit">The commit it was made from; <see cref="BundledPackages.SourceCommit"/> for the copy inside this server.</param>
/// <param name="Files">The files beside the manifest.</param>
/// <param name="Readme">The README it carries, or null.</param>
public sealed record BundledPackageCopy(string ManifestYaml, string Commit, IPackageFileSource Files, string? Readme)
{
	/// <summary>The copy embedded in this server.</summary>
	public static BundledPackageCopy Embedded(string packageId) => new(BundledPackages.ManifestYaml(packageId),
		BundledPackages.SourceCommit, BundledPackages.Files(packageId),
		BundledPackages.EmbeddedReadme(packageId) is string readme ? readme : null);
}

/// <summary>
/// The newer versions of bundled packages published for this server's release after it came out, so that a fix can
/// reach a game without a new server. They come as one archive beside the release, <c>bundled-packages.zip</c>, with
/// a folder for each package and a <c>catalogue.json</c> naming the server version and commit it was made for.
/// Nothing here installs anything: an administrator updates a package from the Packages page.
/// </summary>
public sealed class BundledPackageUpdates(IHttpClientFactory clients, IPackageManifestService manifests,
	EngineVersion engine, BundledPackageUpdateOptions options, TimeProvider clock, ILogger<BundledPackageUpdates> logger)
{
	/// <summary>The named client the archive is downloaded with.</summary>
	public const string HttpClientName = "bundled-package-updates";

	/// <summary>How old an answer an administrator's own "Check for updates" accepts; one check asks once per package.</summary>
	public static readonly TimeSpan CheckAge = TimeSpan.FromMinutes(1);

	/// <summary>How old an answer everything else accepts.</summary>
	public static readonly TimeSpan BrowseAge = TimeSpan.FromMinutes(30);

	internal const int MaxArchiveBytes = 32 * 1024 * 1024;
	internal const long MaxExpandedBytes = 128L * 1024 * 1024;
	internal const int MaxEntries = 5_000;

	/// <summary>What the last look found.</summary>
	/// <param name="Packages">The newer copies, by package id.</param>
	/// <param name="Problem">Why the look failed, or null when it did not.</param>
	/// <param name="At">When it was made, or null before the first.</param>
	private sealed record Look(IReadOnlyDictionary<string, BundledPackageCopy> Packages, string? Problem, DateTimeOffset? At);

	/// <summary>An archive's <c>catalogue.json</c>.</summary>
	private sealed record Catalogue(string? Server, string? Commit);

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
	private static readonly IReadOnlyDictionary<string, BundledPackageCopy> None =
		new Dictionary<string, BundledPackageCopy>(StringComparer.OrdinalIgnoreCase);

	private readonly SemaphoreSlim _looking = new(1, 1);
	private volatile Look _last = new(None, null, null);

	/// <summary>Why newer versions could not be looked up last time, or null.</summary>
	public string? Problem => _last.Problem;

	/// <summary>
	/// The newest copy of the bundled package <paramref name="packageId"/> that runs on this server, from a look no older
	/// than <paramref name="maxAge"/>. When the look fails it is the copy inside this server.
	/// </summary>
	public async Task<BundledPackageCopy> NewestAsync(string packageId, TimeSpan maxAge, CancellationToken cancellationToken) =>
		(await LookAsync(maxAge, cancellationToken)).Packages.TryGetValue(packageId, out var newer)
			? newer
			: BundledPackageCopy.Embedded(packageId);

	private async Task<Look> LookAsync(TimeSpan maxAge, CancellationToken cancellationToken)
	{
		if (options.Address is not { } address || Recent(_last)) return _last;

		await _looking.WaitAsync(cancellationToken);
		try
		{
			// Whoever waited here for another caller's look uses that one.
			if (Recent(_last)) return _last;
			return _last = await DownloadAsync(address, cancellationToken) switch
			{
				Dictionary<string, BundledPackageCopy> packages => new Look(packages, null, clock.GetUtcNow()),
				// The versions found earlier still run on this server.
				Error<string> error => Failed(error.Value)
			};
		}
		finally
		{
			_looking.Release();
		}

		bool Recent(Look look) => look.At is { } at && clock.GetUtcNow() - at < maxAge;

		Look Failed(string problem)
		{
			logger.LogInformation("Newer versions of the bundled packages could not be looked up at {Address}: {Problem}", address, problem);
			return new Look(_last.Packages, problem, clock.GetUtcNow());
		}
	}

	private async Task<Result<Dictionary<string, BundledPackageCopy>>> DownloadAsync(Uri address, CancellationToken cancellationToken)
	{
		try
		{
			using var client = clients.CreateClient(HttpClientName);
			client.MaxResponseContentBufferSize = MaxArchiveBytes;
			using var response = await client.GetAsync(address, cancellationToken);
			// A release has no archive until a package is published for it.
			if (response.StatusCode is System.Net.HttpStatusCode.NotFound) return new Dictionary<string, BundledPackageCopy>();
			if (!response.IsSuccessStatusCode) return new Error<string>($"The site {address.Host} answered {(int)response.StatusCode}.");
			return await ReadAsync(await response.Content.ReadAsByteArrayAsync(cancellationToken), cancellationToken);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return new Error<string>($"The site {address.Host} did not answer in time.");
		}
		catch (HttpRequestException exception) when (exception.HttpRequestError is HttpRequestError.ConfigurationLimitExceeded)
		{
			return new Error<string>($"The file at {address.Host} is too large.");
		}
		catch (HttpRequestException)
		{
			return new Error<string>($"The site {address.Host} could not be reached.");
		}
		catch (Exception exception) when (exception is InvalidDataException or JsonException)
		{
			return new Error<string>($"The file at {address.Host} is damaged.");
		}
	}

	/// <summary>The packages of an archive that this server can run and that are newer than its own.</summary>
	private async Task<Result<Dictionary<string, BundledPackageCopy>>> ReadAsync(byte[] archive, CancellationToken cancellationToken)
	{
		using (var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read))
		{
			if (zip.Entries.Count > MaxEntries || zip.Entries.Sum(entry => entry.Length) > MaxExpandedBytes)
				return new Error<string>("The file of newer versions is too large.");
		}

		var root = new ArchiveFiles(archive, "");
		if (await root.ReadFileAsync("catalogue.json", cancellationToken) is not { } described
			|| JsonSerializer.Deserialize<Catalogue>(described, Json) is not { Commit: { Length: > 0 } commit } catalogue)
			return new Error<string>("The file of newer versions does not say what it was made for.");
		if (catalogue.Server != engine.Current.ToString())
			return new Error<string>($"The file of newer versions was made for SharpMUSH {catalogue.Server}, not {engine.Current}.");

		var packages = new Dictionary<string, BundledPackageCopy>(StringComparer.OrdinalIgnoreCase);
		foreach (var id in BundledPackages.All.Select(descriptor => descriptor.PackageId))
		{
			var files = new ArchiveFiles(archive, id + "/");
			if (await files.ReadFileAsync("package.yaml", cancellationToken) is not { } bytes) continue;
			var yaml = Encoding.UTF8.GetString(bytes);
			if (manifests.ParseManifest(yaml) is not ParsedPackageManifest { Manifest: var manifest }
				|| !string.Equals(manifest.Name, id, StringComparison.OrdinalIgnoreCase)
				|| manifest.Kind is PackageKind.Plugin
				|| PackageServerCompatibility.Check(manifest, engine.Current).Fit
					is PackageServerFit.BelowMinimum or PackageServerFit.AboveMaximum
				|| manifests.ParseManifest(BundledPackages.ManifestYaml(id)) is not ParsedPackageManifest { Manifest: var embedded }
				|| manifest.Version.CompareTo(embedded.Version) <= 0)
			{
				logger.LogInformation("The published copy of {Package} is not a newer version for this server and is left out", id);
				continue;
			}

			packages[id] = new BundledPackageCopy(yaml, commit, files,
				await PackageReadme.ReadAsync(files, cancellationToken) is string readme ? readme : null);
		}

		return packages;
	}

	/// <summary>The files under one folder of the downloaded archive. Each read opens the archive anew, so reads may overlap.</summary>
	private sealed class ArchiveFiles(byte[] archive, string folder) : IPackageFileSource
	{
		public async Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
		{
			if (PackageFilePath.Normalize(path) is not { } normalized) return null;
			using var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
			if (zip.GetEntry(folder + normalized) is not { } entry) return null;
			// No more is read than the length the entry states, which was counted when the archive was accepted.
			var buffer = new byte[entry.Length];
			await using var content = await entry.OpenAsync(cancellationToken);
			var read = await content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
			return buffer[..read];
		}
	}
}
