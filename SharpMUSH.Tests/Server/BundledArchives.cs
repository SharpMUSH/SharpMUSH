using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Server;

/// <summary>Archives of newer bundled packages, and a <see cref="BundledPackageUpdates"/> that is answered with one.</summary>
internal static class BundledArchives
{
	/// <summary>The server version the archives here are made for.</summary>
	public static readonly EngineVersion Engine = new(new(1, 5, 0));

	/// <summary>A <see cref="BundledPackageUpdates"/> that never looks anywhere.</summary>
	public static BundledPackageUpdates Off => new(new Site(), new PackageManifestService(), Engine, BundledPackageUpdateOptions.Off,
		TimeProvider.System, NullLogger<BundledPackageUpdates>.Instance);

	/// <summary>One that downloads from <paramref name="site"/>.</summary>
	public static BundledPackageUpdates From(Site site, TimeProvider? clock = null) => new(site, new PackageManifestService(), Engine,
		BundledPackageUpdateOptions.Parse(null, Engine), clock ?? TimeProvider.System, NullLogger<BundledPackageUpdates>.Instance);

	/// <summary>The bundled manifest of <paramref name="id"/> with its version replaced.</summary>
	public static string Manifest(string id, string version) => string.Join('\n', BundledPackages.ManifestYaml(id).Split('\n')
		.Select(line => line.StartsWith("version:", StringComparison.Ordinal) ? $"version: \"{version}\"" : line));

	/// <summary>An archive with <paramref name="files"/> and a <c>catalogue.json</c> for <paramref name="server"/>.</summary>
	public static byte[] Zip(string server, params (string Path, string Text)[] files)
	{
		using var bytes = new MemoryStream();
		using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create))
		{
			foreach (var (path, text) in files.Prepend(("catalogue.json", $$"""{"server":"{{server}}","commit":"abc123"}""")))
			{
				using var entry = zip.CreateEntry(path).Open();
				entry.Write(Encoding.UTF8.GetBytes(text));
			}
		}

		return bytes.ToArray();
	}

	/// <summary>The download site: what it answers, and what it was asked for.</summary>
	internal sealed class Site : HttpMessageHandler, IHttpClientFactory
	{
		public Func<HttpResponseMessage> Answer { get; set; } = () => new(HttpStatusCode.NotFound);
		public List<Uri?> Requests { get; } = [];

		public static Site With(byte[] archive) => new()
		{
			Answer = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) }
		};

		public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			lock (Requests) Requests.Add(request.RequestUri);
			return Task.FromResult(Answer());
		}
	}
}
