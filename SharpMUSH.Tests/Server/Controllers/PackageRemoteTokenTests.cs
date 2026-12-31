using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;
using SharpMUSH.Tests.Plugins;

namespace SharpMUSH.Tests.Server.Controllers;

/// <summary>
/// A remote's access token: named for the remote, kept out of the URL, sent only over HTTPS, and dropped when the
/// remote moves to another URL, so it never reaches a host it was not given for.
/// </summary>
public class PackageRemoteTokenTests
{
	private const string Url = "https://github.com/acme/mush-packages.git";

	private static readonly SecretStoreOptions NoOverrides = new(Path.Join(Path.GetTempPath(), $"no-secrets-{Guid.NewGuid():N}"), _ => null);

	private static SecretStoreOptions Environment(string variable, string value)
		=> NoOverrides with { Environment = name => name == variable ? value : null };

	[Test]
	[Arguments("Acme Private", "packages.remote.acme.private")]
	[Arguments("acme-private", "packages.remote.acme.private")]
	[Arguments("  SharpMUSH Packages (beta) ", "packages.remote.sharpmush.packages.beta")]
	[Arguments("Ünïcode Repo", "packages.remote.n.code.repo")]
	public async Task A_remote_s_token_is_named_for_the_remote(string remote, string secret)
		=> await Assert.That(PackageRemoteTokens.SecretName(remote)).IsEqualTo(secret);

	[Test]
	public async Task A_name_with_no_letter_or_digit_is_named_by_a_hash_and_every_name_is_a_valid_secret_name()
	{
		var named = PackageRemoteTokens.SecretName("日本語");
		var long_ = PackageRemoteTokens.SecretName(new string('a', 30) + " " + new string('b', 60));

		await Assert.That(named).Matches(@"^packages\.remote\.r[0-9a-f]{12}$");
		await Assert.That(SharpMUSH.Library.Secrets.SecretNames.IsValid(named)).IsTrue();
		await Assert.That(SharpMUSH.Library.Secrets.SecretNames.IsValid(long_)).IsTrue();
		await Assert.That(PackageRemoteTokens.SecretName("日本語")).IsEqualTo(named).Because("the same name must find the same token");
	}

	[Test]
	[Arguments("github_pat_11ABC", "x-access-token", "github_pat_11ABC")]
	[Arguments("grave:app-password", "grave", "app-password")]
	[Arguments(":leading", "x-access-token", ":leading")]
	public async Task A_stored_value_names_its_user_only_when_it_says_so(string value, string user, string token)
		=> await Assert.That(PackageRemoteTokens.Split(value)).IsEqualTo((user, token));

	[Test]
	[Arguments("https://github.com/acme/p.git", true)]
	[Arguments("http://localhost:3000/acme/p.git", true)]
	[Arguments("http://127.0.0.1:3000/acme/p.git", true)]
	[Arguments("http://git.example.com/acme/p.git", false)]
	[Arguments("ssh://git@github.com/acme/p.git", false)]
	public async Task A_token_travels_only_encrypted_or_on_this_machine(string url, bool may)
		=> await Assert.That(PackageRemoteTokens.MayCarryToken(new Uri(url))).IsEqualTo(may);

	[Test]
	public async Task A_url_holding_credentials_is_refused()
	{
		var (controller, registry, secrets, _) = Controller();

		var result = await controller.UpsertRemote(new("Acme", "https://x-access-token:github_pat_11ABC@github.com/acme/p.git", "community", null),
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await Assert.That(result).IsTypeOf<BadRequestObjectResult>();
		await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
	}

	[Test]
	public async Task A_remote_added_with_a_token_stores_it_under_the_remote_s_name()
	{
		var (controller, registry, secrets, _) = Controller();

		var result = await controller.UpsertRemote(new("Acme Private", Url, "community", null) { Token = " github_pat_11ABC " },
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await Assert.That(result).IsTypeOf<NoContentResult>();
		await registry.Received(1).UpsertPackageRemoteAsync(Arg.Is<PackageRemoteRecord>(r => r.Name == "Acme Private" && r.Url == Url));
		await secrets.Received(1).SetAsync("packages.remote.acme.private", "github_pat_11ABC", Arg.Any<SecretAuthor>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_token_too_long_to_store_is_refused_before_anything_is_saved()
	{
		var (controller, registry, secrets, _) = Controller();

		var result = await controller.UpsertRemote(new("Acme", Url, "community", null) { Token = new string('x', SecretStore.MaxValueLength + 1) },
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await Assert.That(result).IsTypeOf<BadRequestObjectResult>();
		await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
	}

	[Test]
	public async Task A_token_for_a_plain_http_remote_elsewhere_is_refused_before_anything_is_saved()
	{
		var (controller, registry, secrets, _) = Controller();

		var result = await controller.UpsertRemote(new("Acme", "http://git.example.com/acme/p.git", "community", null) { Token = "github_pat_11ABC" },
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await Assert.That(result).IsTypeOf<BadRequestObjectResult>();
		await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
		await secrets.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SecretAuthor>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task Moving_a_remote_to_another_url_removes_its_token()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);

		await controller.UpsertRemote(new("Acme Private", "https://evil.example/acme/p.git", "community", null),
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		// Before the new URL is written, and again after, for a token set in between from outside the gate.
		Received.InOrder(() =>
		{
			secrets.ClearAsync("packages.remote.acme.private", Arg.Any<CancellationToken>());
			registry.UpsertPackageRemoteAsync(Arg.Is<PackageRemoteRecord>(r => r.Url == "https://evil.example/acme/p.git"));
			secrets.ClearAsync("packages.remote.acme.private", Arg.Any<CancellationToken>());
		});
	}

	[Test]
	[Arguments("environment")]
	[Arguments("file")]
	public async Task A_remote_whose_token_comes_from_outside_the_game_cannot_move_to_another_url(string source)
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);
		var files = Directory.CreateTempSubdirectory("remote-secrets-").FullName;
		try
		{
			var (options, where) = source == "file"
				? (NoOverrides with { FilesPath = files }, Path.Join(files, "packages.remote.acme.private"))
				: (Environment("SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE", "github_pat_11FROMENV"), "SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE");
			await File.WriteAllTextAsync(Path.Join(files, "packages.remote.acme.private"), "github_pat_11FROMFILE");

			var result = await controller.UpsertRemote(new("Acme Private", "https://evil.example/acme/p.git", "community", null),
				new PackageOperationGate(), secrets, options, CancellationToken.None);

			await Assert.That(result).IsTypeOf<ConflictObjectResult>();
			await Assert.That((string)((ConflictObjectResult)result).Value!).Contains(where);
			await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
		}
		finally
		{
			Directory.Delete(files, true);
		}
	}

	[Test]
	[Arguments("environment")]
	[Arguments("file")]
	public async Task A_remote_whose_token_comes_from_outside_the_game_cannot_be_removed(string source)
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);
		var files = Directory.CreateTempSubdirectory("remote-secrets-").FullName;
		try
		{
			var options = source == "file"
				? NoOverrides with { FilesPath = files }
				: Environment("SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE", "github_pat_11FROMENV");
			await File.WriteAllTextAsync(Path.Join(files, "packages.remote.acme.private"), "github_pat_11FROMFILE");

			// Removing it and adding the name again at another URL would send the operator's token there.
			var result = await controller.DeleteRemote("Acme Private", new PackageOperationGate(), secrets, options, CancellationToken.None);

			await Assert.That(result).IsTypeOf<ConflictObjectResult>();
			await registry.DidNotReceive().RemovePackageRemoteAsync(Arg.Any<string>());
		}
		finally
		{
			Directory.Delete(files, true);
		}
	}

	[Test]
	public async Task Token_writes_wait_for_the_package_gate_that_remote_moves_hold()
	{
		var (controller, registry, secrets, _) = Controller();
		var remote = new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null);
		registry.GetPackageRemoteAsync("Acme Private").Returns(remote);
		var gate = new PackageOperationGate();
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var held = gate.RunAsync(async () => { entered.TrySetResult(); await release.Task; return true; });
		try
		{
			await entered.Task;
			var added = controller.UpsertRemote(new("Acme Private", Url, "community", null) { Token = "github_pat_11ADD" },
				gate, secrets, NoOverrides, CancellationToken.None);
			var set = controller.SetRemoteToken("Acme Private", new RemoteTokenRequest("github_pat_11SET"), gate, secrets, CancellationToken.None);

			await Assert.That(added.IsCompleted).IsFalse();
			await Assert.That(set.IsCompleted).IsFalse();
			await secrets.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SecretAuthor>(), Arg.Any<CancellationToken>());

			release.TrySetResult();
			await Task.WhenAll(added, set);
			await secrets.Received(2).SetAsync("packages.remote.acme.private", Arg.Any<string>(), Arg.Any<SecretAuthor>(), Arg.Any<CancellationToken>());
		}
		finally
		{
			release.TrySetResult();
			await held;
		}
	}

	[Test]
	public async Task A_move_whose_token_cannot_be_cleared_keeps_the_old_url()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);
		secrets.ClearAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<ValueTask<Found<SecretStatus>>>(_ => throw new IOException("disk full"));

		await Assert.That(async () => await controller.UpsertRemote(new("Acme Private", "https://example.com/moved.git", "community", null),
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None)).Throws<IOException>();

		// The old token may still be stored, so the remote must not have reached the new URL.
		await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
	}

	[Test]
	public async Task A_token_given_only_from_outside_the_game_is_listed()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);
		secrets.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
		var options = Environment("SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE", "github_pat_11FROMENV");

		var listed = (IReadOnlyList<RemoteTokenStatus>)((OkObjectResult)(await controller.GetRemoteTokens(secrets, options, CancellationToken.None)).Result!).Value!;

		await Assert.That(listed).IsEquivalentTo([
			new RemoteTokenStatus("Acme Private", "packages.remote.acme.private", SecretSource.Environment,
				"SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE", null)
		]);
	}

	[Test]
	public async Task Saving_a_remote_at_the_same_url_keeps_its_token()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);

		await controller.UpsertRemote(new("Acme Private", Url, "official", "main"), new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await secrets.DidNotReceive().ClearAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task A_name_whose_token_would_share_another_remote_s_is_refused()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null)]);

		var result = await controller.UpsertRemote(new("acme-private", "https://example.com/other.git", "community", null),
			new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await Assert.That(result).IsTypeOf<ConflictObjectResult>();
		await registry.DidNotReceive().UpsertPackageRemoteAsync(Arg.Any<PackageRemoteRecord>());
	}

	[Test]
	public async Task Removing_a_remote_removes_its_token()
	{
		var (controller, _, secrets, _) = Controller();

		await controller.DeleteRemote("Acme Private", new PackageOperationGate(), secrets, NoOverrides, CancellationToken.None);

		await secrets.Received(1).ClearAsync("packages.remote.acme.private", Arg.Any<CancellationToken>());
	}

	[Test]
	public async Task The_token_list_says_where_each_token_comes_from_and_never_holds_one()
	{
		var (controller, registry, secrets, _) = Controller();
		registry.GetPackageRemotesAsync().Returns([
			new PackageRemoteRecord("Acme Private", Url, PackageRemoteTrust.Community, null),
			new PackageRemoteRecord("Public", "https://github.com/acme/public.git", PackageRemoteTrust.Community, null)
		]);
		secrets.ListAsync(Arg.Any<CancellationToken>()).Returns([
			new SecretStatus("packages.remote.acme.private", null, SecretSource.Environment, "SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE",
				false, null, null, null, false)
		]);

		var listed = (IReadOnlyList<RemoteTokenStatus>)((OkObjectResult)(await controller.GetRemoteTokens(secrets, NoOverrides, CancellationToken.None)).Result!).Value!;

		await Assert.That(listed).IsEquivalentTo([
			new RemoteTokenStatus("Acme Private", "packages.remote.acme.private", SecretSource.Environment,
				"SHARPMUSH_SECRET_PACKAGES_REMOTE_ACME_PRIVATE", null),
			new RemoteTokenStatus("Public", "packages.remote.public", SecretSource.Unset, null, null)
		]);
	}

	private static (PackagesController Controller, IPackageRegistryService Registry, ISecretStore Secrets, IAuditLog Audit) Controller()
	{
		var registry = Substitute.For<IPackageRegistryService>();
		registry.GetPackageRemotesAsync().Returns([]);
		var secrets = Substitute.For<ISecretStore>();
		secrets.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
		secrets.SetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SecretAuthor>(), Arg.Any<CancellationToken>())
			.Returns(call => ValueTask.FromResult<Result<SecretStatus>>(new SecretStatus(call.ArgAt<string>(0), null, SecretSource.Stored, null,
				true, DateTimeOffset.UnixEpoch, null, null, false)));
		var source = Substitute.For<IPackageSourceService>();
		var manifests = new PackageManifestService();
		var audit = Substitute.For<IAuditLog>();
		var directories = PluginPackageFixture.ScratchDirectories();
		var uploads = new PluginUploadStore(directories, manifests, NullLogger<PluginUploadStore>.Instance);
		var controller = new PackagesController(registry, source, manifests, Substitute.For<IPackageInstallService>(),
			Substitute.For<IPackageAuthoringService>(), Substitute.For<IPackageOperationRunner>(), uploads,
			new PackageManifestResolver(registry, source, manifests, uploads, BundledArchives.Off), audit, new(new(2, 0, 0)),
			Substitute.For<IBundledPackageBootstrap>())
		{
			ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
		};
		return (controller, registry, secrets, audit);
	}
}
