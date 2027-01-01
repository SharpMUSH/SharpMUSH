using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A remote with an access token reads a private repository: over git's smart HTTP protocol, from a server in the
/// test that asks for a user name and token the way GitHub does, and answers a token that may not read the
/// repository with 404 as GitHub does.
/// </summary>
[NotInParallel(nameof(PrivateRemoteSignInTests))]
public class PrivateRemoteSignInTests
{
	private const string GoodToken = "github_pat_11GOODTOKEN";
	private const string BlindToken = "github_pat_11CANNOTSEE";

	/// <summary>Refused with a bare 401, no <c>WWW-Authenticate</c>: how Gitea answers a revoked token.</summary>
	private const string RevokedToken = "github_pat_11REVOKED";

	private static readonly string Root = Path.Join(Path.GetTempPath(), $"sharpmush-private-remote-{Environment.ProcessId}");
	private static GitHttpServer? _server;

	private static GitHttpServer Server => _server!;

	[Before(Class)]
	public static void StartServer()
	{
		if (Directory.Exists(Root))
		{
			Directory.Delete(Root, true);
		}

		var work = Path.Join(Root, "work");
		Directory.CreateDirectory(Path.Join(work, "who-where"));
		Git(work, "init", "-b", "main");
		Git(work, "config", "user.email", "test@example.com");
		Git(work, "config", "user.name", "Fixture");
		File.WriteAllText(Path.Join(work, "who-where", "package.yaml"),
			"""
			package: who-where
			version: "1.0.0"
			description: "+who and +where commands"
			objects:
			  - ref: ww_global
			    type: thing
			    name: Who-Where Global
			""");
		Git(work, "add", "-A");
		Git(work, "commit", "-m", "v1.0.0");
		Git(work, "tag", "who-where/v1.0.0");
		Git(work, "checkout", "-q", "-b", "side");
		File.WriteAllText(Path.Join(work, "draft.md"), "a draft");
		Git(work, "add", "-A");
		Git(work, "commit", "-m", "draft");
		Git(work, "checkout", "-q", "main");
		Git(Root, "clone", "--bare", "-q", work, Path.Join(Root, "served", "private.git"));

		_server = new GitHttpServer(Path.Join(Root, "served"), GoodToken, BlindToken);
	}

	[After(Class)]
	public static void StopServer()
	{
		_server?.Dispose();
		if (Directory.Exists(Root))
		{
			Directory.Delete(Root, true);
		}
	}

	private static PackageRemoteRecord Remote => new("Acme Private", $"{Server.BaseUrl}private.git", PackageRemoteTrust.Community, null);

	/// <summary>A service with its own cache, so no test reads another's clone.</summary>
	private static GitPackageSourceService Service(ISecretStore secrets)
		=> new(new PackageManifestService(), Path.Join(Root, "cache-" + Guid.NewGuid().ToString("N")), secrets);

	private static ISecretStore Token(string value) => FixedSecrets.With(PackageRemoteTokens.SecretName(Remote.Name), value);

	private static ISecretStore NoToken => FixedSecrets.With("unused.name", "unused");

	[Test]
	public async Task A_remote_with_a_token_reads_the_private_repository()
	{
		var snapshot = (await Service(Token(GoodToken)).RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();

		await Assert.That(snapshot.Packages.Select(entry => entry.Path)).IsEquivalentTo(["who-where"]);
		await Assert.That(snapshot.Packages[0].Versions.Select(tag => tag.Version)).IsEquivalentTo(["1.0.0"]);
	}

	/// <summary>A download leaves out what only another branch holds. A repository on this disk is copied whole, so this is over HTTP.</summary>
	[Test]
	public async Task A_branch_nothing_reads_is_not_downloaded()
	{
		var cache = Path.Join(Root, "cache-" + Guid.NewGuid().ToString("N"));
		var service = new GitPackageSourceService(new PackageManifestService(), cache, Token(GoodToken));
		var main = (await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>().HeadCommit;
		using var clone = new LibGit2Sharp.Repository(Directory.GetDirectories(cache).Single());
		using var served = new LibGit2Sharp.Repository(Path.Join(Root, "served", "private.git"));
		var side = served.Branches["side"].Tip.Sha;

		await Assert.That(clone.Lookup(main)).IsNotNull();
		await Assert.That(clone.Lookup(side)).IsNull();

		var draft = (await service.RefreshAsync(Remote with { Branch = "side" })).Expect<PackageRepoSnapshot>();
		await Assert.That(draft.HeadCommit).IsEqualTo(side);
	}

	[Test]
	public async Task The_manifest_and_update_check_sign_in_too()
	{
		var service = Service(Token(GoodToken));

		var manifest = (await service.GetManifestAsync(Remote, "who-where", "1.0.0")).Expect<PackageManifestSource>();
		var update = (await service.CheckForUpdateAsync(Remote, Installed(manifest.Commit))).Expect<PackageUpdateInfo>();

		await Assert.That(manifest.ManifestYaml).Contains("package: who-where");
		await Assert.That(update.LatestVersion).IsEqualTo("1.0.0");
		await Assert.That(update.UpdateAvailable).IsFalse();
	}

	[Test]
	public async Task A_remote_without_a_token_is_told_it_needs_one()
	{
		var error = (await Service(NoToken).RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("asks to sign in");
		await Assert.That(error.Value).Contains("access token");
	}

	[Test]
	public async Task A_wrong_token_is_refused_after_one_try_and_never_shown()
	{
		const string wrong = "github_pat_11WRONGTOKEN";
		var before = Server.Attempts(wrong);

		var error = (await Service(Token(wrong)).RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("was refused");
		await Assert.That(error.Value).DoesNotContain(wrong);
		await Assert.That(Server.Attempts(wrong) - before).IsEqualTo(1);
	}

	[Test]
	public async Task A_token_refused_without_a_new_challenge_is_reported_as_refused()
	{
		var error = (await Service(Token(RevokedToken)).RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("was refused");
		await Assert.That(error.Value).DoesNotContain(RevokedToken);
	}

	[Test]
	public async Task A_token_that_cannot_see_the_repository_is_told_so()
	{
		var error = (await Service(Token(BlindToken)).RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("not found with this access token");
		await Assert.That(error.Value).DoesNotContain(BlindToken);
	}

	[Test]
	public async Task A_token_set_after_the_clone_is_used_from_then_on()
	{
		var cache = Path.Join(Root, "cache-" + Guid.NewGuid().ToString("N"));
		var anonymous = new GitPackageSourceService(new PackageManifestService(), cache, NoToken);
		var signedIn = new GitPackageSourceService(new PackageManifestService(), cache, Token(GoodToken));

		(await anonymous.RefreshAsync(Remote)).Expect<Error<string>>();
		(await signedIn.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
		// Removing the token stops the next read: every read fetches first, so the clone on disk is no way round it.
		var after = (await anonymous.RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(after.Value).Contains("asks to sign in");
	}

	[Test]
	public async Task A_token_is_not_sent_over_plain_http_to_another_machine()
	{
		var remote = Remote with { Url = "http://git.example.com/acme/private.git" };
		var secrets = FixedSecrets.With(PackageRemoteTokens.SecretName(remote.Name), GoodToken);

		var error = (await Service(secrets).RefreshAsync(remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("not HTTPS");
	}

	[Test]
	public async Task Only_the_configured_remote_signs_in_with_its_token()
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetPackageRemotesAsync().Returns([Remote with { Url = "https://git.example.com/acme/private.git" }]);
		var service = new GitPackageSourceService(new PackageManifestService(),
			Path.Join(Root, "cache-" + Guid.NewGuid().ToString("N")), Token(GoodToken), registry);

		// A record made up for one read (a community listing, say) under a configured remote's name, pointing elsewhere.
		var error = (await service.RefreshAsync(Remote)).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("asks to sign in");

		registry.GetPackageRemotesAsync().Returns([Remote]);
		(await service.RefreshAsync(Remote)).Expect<PackageRepoSnapshot>();
	}

	[Test]
	public async Task A_token_is_read_under_the_gate_that_remote_moves_hold()
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetPackageRemotesAsync().Returns([Remote]);
		var gate = new PackageOperationGate();
		var service = new GitPackageSourceService(new PackageManifestService(),
			Path.Join(Root, "cache-" + Guid.NewGuid().ToString("N")), Token(GoodToken), registry, gate);
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		// A move (A to B and back, a token written between) holds the gate throughout; the read waits for all of it.
		var move = gate.RunAsync(async () => { entered.TrySetResult(); await release.Task; return true; });
		await entered.Task;

		var read = service.RefreshAsync(Remote);
		await Task.Delay(100);
		await Assert.That(read.IsCompleted).IsFalse();
		await registry.DidNotReceive().GetPackageRemotesAsync();

		release.TrySetResult();
		await move;
		(await read).Expect<PackageRepoSnapshot>();
	}

	private static InstalledPackageRecord Installed(string commit) => new(
		"who-where", "1.0.0", Remote.Url, "who-where", commit, null, DateTimeOffset.UnixEpoch, 1);

	private static void Git(string directory, params string[] args)
	{
		var psi = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
		foreach (var arg in args)
		{
			psi.ArgumentList.Add(arg);
		}

		using var process = Process.Start(psi)!;
		var stderr = process.StandardError.ReadToEnd();
		process.WaitForExit();
		if (process.ExitCode != 0)
		{
			throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
		}
	}

	/// <summary>
	/// Serves the bare repositories under a folder over git's smart HTTP protocol through <c>git http-backend</c>, to a
	/// client that signs in with Basic authentication: no credentials get 401, an unknown token 401, the revoked token a
	/// 401 with no new challenge, the blind token
	/// 404 as GitHub answers a token that may not see the repository, and the good token the repository.
	/// </summary>
	private sealed class GitHttpServer : IDisposable
	{
		private readonly HttpListener _listener = new();
		private readonly string _projectRoot;
		private readonly string _goodToken;
		private readonly string _blindToken;
		private readonly Dictionary<string, int> _attempts = new(StringComparer.Ordinal);
		private readonly CancellationTokenSource _stop = new();

		public GitHttpServer(string projectRoot, string goodToken, string blindToken)
		{
			_projectRoot = projectRoot;
			_goodToken = goodToken;
			_blindToken = blindToken;
			using var probe = new TcpListener(IPAddress.Loopback, 0);
			probe.Start();
			var port = ((IPEndPoint)probe.LocalEndpoint).Port;
			probe.Stop();
			BaseUrl = $"http://127.0.0.1:{port}/";
			_listener.Prefixes.Add(BaseUrl);
			_listener.Start();
			_ = Task.Run(ServeAsync);
		}

		public string BaseUrl { get; }

		public int Attempts(string token)
		{
			lock (_attempts)
			{
				return _attempts.GetValueOrDefault(token);
			}
		}

		private async Task ServeAsync()
		{
			while (!_stop.IsCancellationRequested)
			{
				HttpListenerContext context;
				try
				{
					context = await _listener.GetContextAsync();
				}
				catch (Exception) when (_stop.IsCancellationRequested)
				{
					return;
				}

				_ = Task.Run(() => HandleAsync(context));
			}
		}

		private async Task HandleAsync(HttpListenerContext context)
		{
			try
			{
				switch (Token(context.Request))
				{
					case null:
						Unauthorized(context.Response);
						return;
					case RevokedToken:
						context.Response.StatusCode = 401;
						context.Response.Close();
						return;
					case var token when token == _blindToken:
						context.Response.StatusCode = 404;
						context.Response.Close();
						return;
					case var token when token != _goodToken:
						Unauthorized(context.Response);
						return;
				}

				await BackendAsync(context);
			}
			catch (Exception)
			{
				context.Response.Abort();
			}
		}

		private string? Token(HttpListenerRequest request)
		{
			var header = request.Headers["Authorization"];
			if (header is null || !header.StartsWith("Basic ", StringComparison.Ordinal))
			{
				return null;
			}

			var pair = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..]));
			var token = pair[(pair.IndexOf(':') + 1)..];
			lock (_attempts)
			{
				_attempts[token] = _attempts.GetValueOrDefault(token) + 1;
			}

			return token;
		}

		private static void Unauthorized(HttpListenerResponse response)
		{
			response.StatusCode = 401;
			response.AddHeader("WWW-Authenticate", "Basic realm=\"git\"");
			response.Close();
		}

		private async Task BackendAsync(HttpListenerContext context)
		{
			var request = context.Request;
			var psi = new ProcessStartInfo("git", "http-backend")
			{
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			psi.Environment["GIT_PROJECT_ROOT"] = _projectRoot;
			psi.Environment["GIT_HTTP_EXPORT_ALL"] = "1";
			psi.Environment["REQUEST_METHOD"] = request.HttpMethod;
			psi.Environment["PATH_INFO"] = request.Url!.AbsolutePath;
			psi.Environment["QUERY_STRING"] = request.Url.Query.TrimStart('?');
			psi.Environment["CONTENT_TYPE"] = request.ContentType ?? "";
			psi.Environment["REMOTE_USER"] = "fixture";
			if (request.Headers["Content-Encoding"] is { } encoding)
			{
				psi.Environment["HTTP_CONTENT_ENCODING"] = encoding;
			}

			using var process = Process.Start(psi)!;
			await request.InputStream.CopyToAsync(process.StandardInput.BaseStream);
			process.StandardInput.Close();
			using var output = new MemoryStream();
			await process.StandardOutput.BaseStream.CopyToAsync(output);
			await process.WaitForExitAsync();

			var bytes = output.ToArray();
			var split = IndexOfHeaderEnd(bytes, out var separator);
			var response = context.Response;
			foreach (var line in Encoding.ASCII.GetString(bytes, 0, split).Split('\n', StringSplitOptions.RemoveEmptyEntries))
			{
				var colon = line.IndexOf(':');
				var (name, value) = (line[..colon].Trim(), line[(colon + 1)..].Trim());
				if (name.Equals("Status", StringComparison.OrdinalIgnoreCase))
				{
					response.StatusCode = int.Parse(value[..3]);
				}
				else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
				{
					response.ContentType = value;
				}
				else if (!name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
				{
					response.AddHeader(name, value);
				}
			}

			var body = bytes.AsMemory(split + separator);
			response.ContentLength64 = body.Length;
			await response.OutputStream.WriteAsync(body);
			response.Close();
		}

		private static int IndexOfHeaderEnd(byte[] bytes, out int separator)
		{
			for (var i = 0; i < bytes.Length - 1; i++)
			{
				if (bytes[i] == '\n' && bytes[i + 1] == '\n')
				{
					separator = 2;
					return i;
				}

				if (i < bytes.Length - 3 && bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
				{
					separator = 4;
					return i;
				}
			}

			separator = 0;
			return bytes.Length;
		}

		public void Dispose()
		{
			_stop.Cancel();
			_listener.Stop();
			_listener.Close();
		}
	}
}
