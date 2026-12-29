using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Server;

namespace SharpMUSH.Tests.Server;

/// <summary>
/// How the server hands out the bundled portal (<see cref="PortalStaticFiles"/>), on a real host
/// running the same two calls Program.ConfigureApp makes, over a web root laid out the way the
/// Dockerfile lays it out: the client's wwwroot, plus its endpoints manifest in the content root.
/// <para>
/// The manifest here is written by the test in the shape <c>dotnet publish</c> emits, with the
/// headers the SDK gives each kind of file — so what is under test is the wiring (is the manifest
/// found, is it what serves the files, what does the fallback send), not the SDK's choice of headers.
/// </para>
/// </summary>
public class PortalStaticFilesTests
{
	private const string Immutable = "max-age=31536000, immutable";
	private const string FingerprintedRoute = "_framework/dotnet.native.abc123.wasm";
	private const string UnlistedRoute = "images/sharpie/sharpie-minimal.webp";
	private const string StylesheetRoute = "css/app.css";
	private const string BuildId = "0123456789abcdef";

	private static readonly byte[] IndexHtml = "<!DOCTYPE html><html><head><link href=\"css/app.css\" rel=\"stylesheet\" /></head><body>portal</body></html>"u8.ToArray();
	private static readonly byte[] Wasm = [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00];
	private static readonly byte[] WasmBrotli = [0x0b, 0x03, 0x80, 0x00, 0x61, 0x73, 0x6d, 0x01, 0x03];
	private static readonly byte[] Webp = "RIFF\0\0\0\0WEBP"u8.ToArray();
	private static readonly byte[] Css = "body { color: red; }"u8.ToArray();

	private static async Task<(WebApplication App, HttpClient Client, string Root)> StartAsync(bool withManifest)
	{
		var root = Directory.CreateTempSubdirectory("portal-static-files-").FullName;
		var webRoot = Path.Join(root, "wwwroot");
		Directory.CreateDirectory(Path.Join(webRoot, "_framework"));
		await File.WriteAllBytesAsync(Path.Join(webRoot, "index.html"), IndexHtml);
		await File.WriteAllBytesAsync(Path.Join(webRoot, FingerprintedRoute), Wasm);
		await File.WriteAllBytesAsync(Path.Join(webRoot, FingerprintedRoute + ".br"), WasmBrotli);
		Directory.CreateDirectory(Path.Join(webRoot, "images", "sharpie"));
		await File.WriteAllBytesAsync(Path.Join(webRoot, UnlistedRoute), Webp);
		Directory.CreateDirectory(Path.Join(webRoot, "css"));
		await File.WriteAllBytesAsync(Path.Join(webRoot, StylesheetRoute), Css);

		if (withManifest)
		{
			await File.WriteAllTextAsync(Path.Join(root, PortalStaticFiles.ManifestFileName), Manifest());
		}

		var builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			ContentRootPath = root,
			WebRootPath = webRoot,
			EnvironmentName = Environments.Production,
		});
		builder.WebHost.UseTestServer();
		builder.Logging.ClearProviders();
		builder.Services.AddAuthorization();
		builder.Services.AddRateLimiter(_ => { });
		builder.Services.AddSingleton(new PortalBuild(BuildId));

		var app = builder.Build();
		var manifest = PortalStaticFiles.FindManifest(app.Environment);
		app.UsePortalBuildPaths();
		app.UseRouting();
		app.UsePortalStaticFiles(manifest);
		app.UseAuthorization();
		app.UseRateLimiter();
		app.MapPortal(manifest);

		await app.StartAsync();
		return (app, app.GetTestClient(), root);
	}

	private static string Manifest()
	{
		static object Header(string name, string value) => new { Name = name, Value = value };
		static string ETag(byte[] bytes) => $"\"{Convert.ToBase64String(SHA256.HashData(bytes))}\"";

		object Endpoint(string route, string assetFile, byte[] bytes, string contentType, string cacheControl, string? encoding) => new
		{
			Route = route,
			AssetFile = assetFile,
			Selectors = encoding is null
				? Array.Empty<object>()
				: [new { Name = "Content-Encoding", Value = encoding, Quality = "0.5" }],
			ResponseHeaders = new[]
				{
					Header("Cache-Control", cacheControl),
					Header("Content-Length", bytes.Length.ToString()),
					Header("Content-Type", contentType),
					Header("ETag", ETag(bytes)),
					Header("Last-Modified", "Wed, 30 Sep 2026 05:03:25 GMT"),
					Header("Vary", "Accept-Encoding"),
				}
				.Concat(encoding is null ? [] : [Header("Content-Encoding", encoding)])
				.ToArray(),
			EndpointProperties = Array.Empty<object>(),
		};

		return JsonSerializer.Serialize(new
		{
			Version = 1,
			ManifestType = "Publish",
			Endpoints = new[]
			{
				Endpoint("index.html", "index.html", IndexHtml, "text/html", "no-cache", null),
				Endpoint(StylesheetRoute, StylesheetRoute, Css, "text/css", "no-cache", null),
				Endpoint(FingerprintedRoute, FingerprintedRoute, Wasm, "application/wasm", Immutable, null),
				Endpoint(FingerprintedRoute, FingerprintedRoute + ".br", WasmBrotli, "application/wasm", Immutable, "br"),
			},
		});
	}

	private static async Task StopAsync(WebApplication app, string root)
	{
		await app.StopAsync();
		await app.DisposeAsync();
		Directory.Delete(root, recursive: true);
	}

	private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? acceptEncoding = null)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, path);
		if (acceptEncoding is not null)
		{
			request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue(acceptEncoding));
		}

		return await client.SendAsync(request);
	}

	private static string? CacheControl(HttpResponseMessage response) => response.Headers.CacheControl?.ToString();

	[Test]
	public async Task WithManifest_AFingerprintedAsset_IsCachedAsImmutable()
	{
		var (app, client, root) = await StartAsync(withManifest: true);
		try
		{
			using var response = await GetAsync(client, "/" + FingerprintedRoute);

			await Assert.That(response.IsSuccessStatusCode).IsTrue();
			await Assert.That(CacheControl(response)).IsEqualTo(Immutable);
			await Assert.That(await response.Content.ReadAsByteArrayAsync()).IsEquivalentTo(Wasm);
		}
		finally
		{
			await StopAsync(app, root);
		}
	}

	/// <summary>
	/// The precompressed file published beside the asset is what goes out to a client that accepts
	/// it — outside <c>_framework</c> as much as in it, which UseBlazorFrameworkFiles never did.
	/// </summary>
	[Test]
	public async Task WithManifest_ThePrecompressedVariant_IsNegotiated()
	{
		var (app, client, root) = await StartAsync(withManifest: true);
		try
		{
			using var response = await GetAsync(client, "/" + FingerprintedRoute, acceptEncoding: "br");

			await Assert.That(response.Content.Headers.ContentEncoding).Contains("br");
			await Assert.That(await response.Content.ReadAsByteArrayAsync()).IsEquivalentTo(WasmBrotli);
		}
		finally
		{
			await StopAsync(app, root);
		}
	}

	/// <summary>
	/// A file the client keeps out of the manifest (the Sharpie artwork) has no endpoint, so the
	/// route table does not hold it; it is still served, by its plain name, with the header the SDK
	/// would have given it.
	/// </summary>
	[Test]
	public async Task WithManifest_AFileLeftOutOfIt_IsStillServed()
	{
		var (app, client, root) = await StartAsync(withManifest: true);
		try
		{
			using var response = await GetAsync(client, "/" + UnlistedRoute);

			await Assert.That(response.IsSuccessStatusCode).IsTrue();
			await Assert.That(response.Headers.NonValidated["Cache-Control"].ToString()).IsEqualTo(PortalStaticFiles.UnlistedCacheControl);
			await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("image/webp");
			await Assert.That(await response.Content.ReadAsByteArrayAsync()).IsEquivalentTo(Webp);
		}
		finally
		{
			await StopAsync(app, root);
		}
	}

	[Test]
	[Arguments(true, "/some/deep/route")]
	[Arguments(false, "/some/deep/route")]
	[Arguments(true, "/wiki/help/jobs.request")]
	public async Task TheSpaFallback_ServesIndexHtml_AsNoCache_WithItsEarlyHints(bool withManifest, string path)
	{
		var (app, client, root) = await StartAsync(withManifest);
		try
		{
			using var response = await GetAsync(client, path);

			await Assert.That(response.IsSuccessStatusCode).IsTrue();
			await Assert.That(CacheControl(response)).IsEqualTo(PortalStaticFiles.IndexCacheControl);
			await Assert.That(response.Headers.GetValues("Link")).IsEquivalentTo([$"</_build/{BuildId}/css/app.css>; rel=preload; as=style"]);
			await Assert.That(await response.Content.ReadAsStringAsync())
				.IsEqualTo(PortalShell.Versioned(System.Text.Encoding.UTF8.GetString(IndexHtml), BuildId));
		}
		finally
		{
			await StopAsync(app, root);
		}
	}

	/// <summary>
	/// Only a stylesheet the web root holds is served from under the build's path. Anything else there keeps the path it
	/// was asked by, so a check made on that path before routing (the metrics scrape is refused off its own port) cannot
	/// be stepped around through the prefix, a route named like a stylesheet included.
	/// </summary>
	[Test]
	[Arguments("/_build/0123456789abcdef/metrics")]
	[Arguments("/_build/0123456789abcdef/api/scenes")]
	[Arguments("/_build/0123456789abcdef/api/x.css")]
	[Arguments("/_build/0123456789abcdef/metrics.css")]
	[Arguments("/_build/0123456789abcdef/css/missing.css")]
	[Arguments("/_build/0123456789abcdef/" + "images/sharpie/sharpie-minimal.webp")]
	public async Task OnlyAStylesheetOfThePortal_IsServedFromUnderTheBuildPath(string path)
	{
		var root = Directory.CreateTempSubdirectory("portal-build-paths-").FullName;
		Directory.CreateDirectory(Path.Join(root, "wwwroot", "css"));
		await File.WriteAllTextAsync(Path.Join(root, "wwwroot", "css", "app.css"), "body { color: red; }");
		var builder = WebApplication.CreateBuilder(new WebApplicationOptions
		{
			ContentRootPath = root,
			WebRootPath = Path.Join(root, "wwwroot"),
			EnvironmentName = Environments.Production,
		});
		builder.WebHost.UseTestServer();
		builder.Logging.ClearProviders();
		try
		{
			await using var app = builder.Build();
			app.UsePortalBuildPaths();
			app.Run(context => context.Response.WriteAsync(context.Request.Path.Value ?? ""));
			await app.StartAsync();

			var seen = await app.GetTestClient().GetStringAsync(path);
			var sheet = await app.GetTestClient().GetStringAsync("/_build/0123456789abcdef/css/app.css");

			await Assert.That(seen).IsEqualTo(path);
			await Assert.That(sheet).IsEqualTo("/css/app.css");
			await app.StopAsync();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	/// <summary>
	/// A stylesheet the shell links under the build's path is the same file, sent with the same headers as by its
	/// plain name: the manifest's endpoint serves it when there is one.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AStylesheetUnderTheBuildPath_IsServedAsByItsPlainName(bool withManifest)
	{
		var (app, client, root) = await StartAsync(withManifest);
		try
		{
			using var plain = await GetAsync(client, "/" + StylesheetRoute);
			using var versioned = await GetAsync(client, $"/_build/{BuildId}/{StylesheetRoute}");

			await Assert.That(versioned.IsSuccessStatusCode).IsTrue();
			await Assert.That(versioned.Content.Headers.ContentType?.MediaType).IsEqualTo("text/css");
			await Assert.That(await versioned.Content.ReadAsByteArrayAsync()).IsEquivalentTo(Css);
			await Assert.That(CacheControl(versioned)).IsEqualTo(CacheControl(plain));
			if (withManifest)
			{
				await Assert.That(CacheControl(versioned)).IsEqualTo("no-cache");
			}
		}
		finally
		{
			await StopAsync(app, root);
		}
	}

	/// <summary>
	/// Without a manifest the old middleware still serves the files, so a dev run or a test host
	/// that has a web root and no manifest keeps working. It is also the proof that the manifest is
	/// what changes the headers: the same file, served this way, is not immutable.
	/// </summary>
	[Test]
	public async Task WithoutManifest_FilesAreStillServed_ButNotAsImmutable()
	{
		var (app, client, root) = await StartAsync(withManifest: false);
		try
		{
			using var response = await GetAsync(client, "/" + FingerprintedRoute);

			await Assert.That(response.IsSuccessStatusCode).IsTrue();
			await Assert.That(CacheControl(response)).IsNotEqualTo(Immutable);
		}
		finally
		{
			await StopAsync(app, root);
		}
	}
}
