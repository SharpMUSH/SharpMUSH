using System.Reflection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>The configured handler object a bundled attach-mode package needs.</summary>
public enum BundledPackageHandler
{
	/// <summary>Create mode — installs regardless of handler configuration.</summary>
	None,

	/// <summary>Attaches to the configured <c>http_handler</c> object.</summary>
	Http,

	/// <summary>Attaches to the configured <c>event_handler</c> object.</summary>
	Event
}

/// <summary>
/// The packages the server ships inside its own assembly, and the loader for their embedded
/// manifests. The package manager is the delivery mechanism for all default softcode — each
/// entry here is a bundled <c>examples/packages/&lt;id&gt;/package.yaml</c> embedded as a
/// resource.
///
/// Shipping a package is not the same decision as installing it. Every entry in
/// <see cref="All"/> is installable offline through the reserved <c>bundled</c> package source
/// (see <c>PackagesController</c>); only the entries flagged
/// <see cref="Descriptor.InstallAtFirstBoot"/> are installed into a new game by
/// <see cref="DefaultPackagesBootstrapService"/>. An application that puts objects in front of
/// players — wiki-reader's <c>+wiki</c> object in the master room — ships available and unenabled
/// so the admin chooses it; the handlers and function libraries the portal itself depends on
/// install at boot. A package's <c>bundle.yaml</c> says which, and <see cref="All"/> is written from
/// those files by <c>.github/scripts/bundled_packages.py</c>.
/// </summary>
public static partial class BundledPackages
{
	/// <summary>
	/// A bundled package, the configured handler object it attaches to (if any), and whether a
	/// new game gets it. An attach-mode package is skipped when its handler is not configured
	/// (there would be no target to resolve <c>{{$http_handler}}</c> / <c>{{$event_handler}}</c>
	/// against); create-mode packages need no such target.
	/// </summary>
	/// <param name="PackageId">Package id, matching the embedded manifest's <c>package:</c>.</param>
	/// <param name="Requires">The configured handler object the package attaches to, if any.</param>
	/// <param name="InstallAtFirstBoot">
	/// Whether bootstrap installs this into a game that does not have it. False ships the package
	/// in the image without installing it — the admin installs it from the bundled source when they
	/// want it. Once installed, bootstrap maintains it either way.
	/// </param>
	/// <param name="Bridge">
	/// Whether this only joins the packages it depends on (a <c>&lt;pkg&gt;-help</c> or <c>&lt;pkg&gt;-config</c>
	/// registration), or belongs with the one it depends on (the World map's tile sets): it is installed wherever all of
	/// them are, as soon as they are, unless the administrator removed it.
	/// </param>
	/// <param name="SuggestAtSetup">
	/// Whether the setup wizard offers it ticked although bootstrap does not install it: a game gets it when its
	/// administrator finishes the wizard, and a game already running is not changed by an upgrade.
	/// </param>
	public readonly record struct Descriptor(
		string PackageId,
		BundledPackageHandler Requires,
		bool InstallAtFirstBoot,
		bool Bridge = false,
		bool SuggestAtSetup = false);

	/// <summary>
	/// Packages that left this catalogue for the official remote library, by id, each with its folder in that library.
	/// An id goes here in the same change that removes it from <see cref="All"/>: bootstrap then re-points every game's
	/// install of it at the library (<see cref="BundledPackageHandOver"/>), so the package manager keeps offering its
	/// updates instead of reporting a package nothing ships any more.
	/// </summary>
	public static readonly IReadOnlyDictionary<string, string> Moved =
		new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["duties"] = "duties",
			["duties-help"] = "duties-help",
			["duties-config"] = "duties-config",
			["duties-app"] = "duties-app",
			["duties-scene"] = "duties-scene",
			// A setting with radios, not every game's.
			["radio"] = "radio",
			["radio-help"] = "radio-help",
			["radio-config"] = "radio-config",
			["radio-scene"] = "radio-scene",
			// Verse and canon are multi-fandom conventions; the content warning stayed, in scene-safety.
			["scene-verse"] = "scene-verse",
		};

	/// <summary>
	/// Reserved remote name for the catalogue. Never stored in <c>sys_remotes</c> — the packages
	/// API synthesizes it into the remote list and resolves it from embedded resources. Defined in
	/// <see cref="BundledPackageSource"/> because the portal has to recognise it too.
	/// </summary>
	public const string RemoteName = BundledPackageSource.RemoteName;

	/// <inheritdoc cref="BundledPackageSource.SourceRepo"/>
	public const string SourceRepo = BundledPackageSource.SourceRepo;

	/// <inheritdoc cref="BundledPackageSource.SourceCommit"/>
	public const string SourceCommit = BundledPackageSource.SourceCommit;

	/// <summary>True when <paramref name="packageId"/> ships in this build's catalogue.</summary>
	public static bool Contains(string packageId) =>
		All.Any(d => string.Equals(d.PackageId, packageId, StringComparison.OrdinalIgnoreCase));

	/// <inheritdoc cref="BundledPackageSource.IsCatalogueRemote"/>
	public static bool IsCatalogueRemote(string? name) => BundledPackageSource.IsCatalogueRemote(name);

	/// <inheritdoc cref="BundledPackageSource.IsCatalogueSource"/>
	public static bool IsCatalogueSource(string? sourceRepo) => BundledPackageSource.IsCatalogueSource(sourceRepo);

	/// <summary>
	/// The plugins a bundled package names in <c>plugins:</c>: without each of them running, its commands call into
	/// nothing, so it is neither installed nor offered.
	/// </summary>
	public static IReadOnlyList<string> RequiredPlugins(string packageId, IPackageManifestService manifests)
		=> manifests.ParseManifest(ManifestYaml(packageId)) switch
		{
			ParsedPackageManifest parsed => parsed.Manifest.RequiredPlugins,
			_ => []
		};

	/// <summary>The packages a bundled package names in <c>depends:</c>.</summary>
	public static IReadOnlyList<string> Dependencies(string packageId, IPackageManifestService manifests)
		=> manifests.ParseManifest(ManifestYaml(packageId)) switch
		{
			ParsedPackageManifest parsed => [.. parsed.Manifest.Dependencies.Select(d => d.PackageId)],
			_ => []
		};

	/// <summary>
	/// The README a bundled package ships, in Markdown: its <c>examples/packages/&lt;id&gt;/README.md</c> when this
	/// build embeds one, else one written from <paramref name="manifest"/> — what it is, whether a new game gets it,
	/// what it needs and what it creates.
	/// </summary>
	public static string Readme(Descriptor descriptor, PackageManifest manifest) =>
		EmbeddedReadme(descriptor.PackageId) switch
		{
			string readme => readme,
			NotFound => DescribedReadme(descriptor, manifest)
		};

	/// <summary>The README of <paramref name="copy"/>, whose manifest is <paramref name="manifest"/>: its own, or one written from the manifest.</summary>
	public static string Readme(Descriptor descriptor, PackageManifest manifest, BundledPackageCopy copy) =>
		copy.Readme ?? DescribedReadme(descriptor, manifest);

	/// <summary>The <c>README.md</c> embedded beside a bundled package's manifest, or <see cref="NotFound"/>.</summary>
	public static Found<string> EmbeddedReadme(string packageId)
	{
		using var stream = Assembly.GetExecutingAssembly()
			.GetManifestResourceStream($"SharpMUSH.Server.BundledPackages.{packageId}.README.md");
		if (stream is null)
		{
			return new NotFound();
		}

		using var buffer = new MemoryStream();
		stream.CopyTo(buffer);
		return PackageReadme.Decode(buffer.ToArray());
	}

	private static string DescribedReadme(Descriptor descriptor, PackageManifest manifest)
	{
		var lines = new List<string>
		{
			$"# {manifest.Name} {manifest.Version}",
			"",
			manifest.Description,
			"",
			descriptor.InstallAtFirstBoot
				? "Installed at a new game's first boot unless declined."
				: "Shipped with this server and not installed automatically."
		};

		if (manifest.Dependencies.Count > 0)
		{
			lines.Add("");
			lines.Add("## Requires");
			lines.AddRange(manifest.Dependencies.Select(d => $"- `{d.PackageId}` {d.Constraint}"));
		}

		if (manifest.RequiredPlugins.Count > 0)
		{
			lines.Add("");
			lines.Add("## Plugins");
			lines.AddRange(manifest.RequiredPlugins.Select(p => $"- `{p}`"));
		}

		// An attach entry adds attributes to an object the package does not create.
		var created = manifest.Objects.Where(o => !o.IsAttach).ToList();
		if (created.Count > 0)
		{
			lines.Add("");
			lines.Add("## Creates");
			lines.AddRange(created.Select(o => $"- {(string.IsNullOrEmpty(o.Name) ? o.Ref : o.Name)} (`{o.Type}`)"));
		}

		return string.Join('\n', lines);
	}

	/// <summary>The descriptor of the bundled package <paramref name="packageId"/>, or <see cref="NotFound"/>.</summary>
	public static Found<Descriptor> Find(string packageId) =>
		All.FirstOrDefault(d => string.Equals(d.PackageId, packageId, StringComparison.OrdinalIgnoreCase)) switch
		{
			{ PackageId: not null } descriptor => descriptor,
			_ => new NotFound()
		};

	/// <summary>
	/// The files a bundled package carries beside its manifest, such as a UI package's HTML and scripts, read from the
	/// resources this build embeds as <c>SharpMUSH.Server.BundledPackages.&lt;id&gt;.files.&lt;path&gt;</c>, with each <c>/</c> of the
	/// path written as a dot: a README's <c>shots/sheet.webp</c> is <c>&lt;id&gt;.files.shots.sheet.webp</c>.
	/// </summary>
	public static IPackageFileSource Files(string packageId) => new EmbeddedFiles(packageId);

	private sealed class EmbeddedFiles(string packageId) : IPackageFileSource
	{
		public async Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
		{
			if (PackageFilePath.Normalize(path) is not { } normalized)
			{
				return null;
			}

			await using var stream = Assembly.GetExecutingAssembly()
				.GetManifestResourceStream($"SharpMUSH.Server.BundledPackages.{packageId}.files.{normalized.Replace('/', '.')}");
			if (stream is null)
			{
				return null;
			}

			using var buffer = new MemoryStream();
			await stream.CopyToAsync(buffer, cancellationToken);
			return buffer.ToArray();
		}
	}

	/// <summary>The raw YAML of one bundled package manifest (embedded resource).</summary>
	public static string ManifestYaml(string packageId)
	{
		var resource = $"SharpMUSH.Server.BundledPackages.{packageId}.package.yaml";
		using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
			?? throw new InvalidOperationException($"Bundled resource '{resource}' not found.");
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}
}
