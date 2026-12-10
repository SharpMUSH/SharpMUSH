using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// Bundled bridges that add an entry to another package's registry by filling its slot: the package manager lists the
/// bridge's attribute in the host's slot attribute, and the host finds the entry by its key. Not in parallel: each test
/// installs packages other tests install and remove.
/// </summary>
[NotInParallel]
public class PackageSlotRegistryIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IPackageRegistryService Registry => WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();

	private async Task<string> Eval(string expression) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"think {expression}"))).Message.ToPlainText()?.Trim() ?? string.Empty;

	private async Task<string> ObjectAsync(string package, string reference) =>
		$"#{DBRef.Parse((await Registry.GetPackageObjectsAsync(package)).First(o => o.Ref == reference).Objid).Number}";

	/// <summary>Installs each package in turn that is not installed yet: a bridge comes along with its hosts.</summary>
	private async Task InstallAsync(params string[] packages)
	{
		foreach (var package in packages)
			if (await Registry.GetInstalledPackageAsync(package) is not InstalledPackageRecord)
			{
				await ApplyAsync(package);
				installed.Add(package);
			}
	}

	private readonly List<string> installed = [];

	/// <summary>Removes what this test installed, last first, with the bridges that came along.</summary>
	private async Task UninstallAsync()
	{
		foreach (var package in Enumerable.Reverse(installed))
			if (await Registry.GetInstalledPackageAsync(package) is InstalledPackageRecord)
				await WebAppFactoryArg.Services.UninstallWithBridgesAsync(package);
	}

	private async Task ApplyAsync(string package)
	{
		var controller = new PackagesController(
			Registry,
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<IBundledPackageBootstrap>());
		var applied = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue: {(applied.Result as ObjectResult)?.Value}");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	[Test]
	public async Task AFingerFieldComesThroughTheFieldsSlot()
	{
		try
		{
			await InstallAsync("finger", "achievements", "achievements-finger");
			var finger = await ObjectAsync("finger", "finger");
			await Assert.That(await Eval($"get({finger}/SLOT`PROFILE-FIELDS)")).Contains("/FIELD`ACHIEVEMENTS");
			await Assert.That(await Eval($"get({finger}/SLOT`FIELDS)")).DoesNotContain("FIELD`ACHIEVEMENTS").Because("finger/fields is the card-top pipeline");
			await Assert.That(await Eval($"u({finger}/FUN`FIELD`LABEL,achievements)")).IsEqualTo("Plaques");
			await Assert.That(await Eval($"u({finger}/FUN`FIELD`WORKEDOUT,achievements)")).IsEqualTo("1");
			await Assert.That(await Eval($"u({finger}/FUN`FIELD`WORKEDOUT,alias)")).IsEqualTo("1");
			await Assert.That(await Eval($"iter(u({finger}/FUN`FIELD`IN,OOC),last(%i0,`))")).Contains("ACHIEVEMENTS");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ACensusKindComesThroughTheKindsSlot()
	{
		try
		{
			await InstallAsync("finger", "census", "census-finger");
			var census = await ObjectAsync("census", "census");
			await Assert.That(await Eval($"get({census}/SLOT`KINDS)")).Contains("/KIND`FINGER");
			await Assert.That(await Eval($"u({census}/FUN`KIND`KNOWN,finger)")).IsEqualTo("1");
			await Assert.That(await Eval($"u({census}/FUN`KIND`ALL)")).Contains("finger").And.Contains("attribute");
			await Assert.That(await Eval($"u({census}/FUN`KIND`HAS,attribute,FIND)")).IsEqualTo("1");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ARelationshipLineComesThroughTheLinesSlot()
	{
		try
		{
			await InstallAsync("finger", "relationships", "relationships-scene");
			var relationships = await ObjectAsync("relationships", "relationships");
			var lines = await Eval($"iter(u({relationships}/FUN`CARD`LINES),after(%i0,/))");
			await Assert.That(lines).IsEqualTo("LINE`010`WITH LINE`020`NOTE LINE`030`SCENE");
			await Assert.That(await Eval($"after(u({relationships}/FUN`CARD`LINE`BY,first(get({relationships}/SLOT`LINES)),LINK),/)"))
				.IsEqualTo("LINE`030`SCENE`LINK");
			await Assert.That(await Eval($"after(u({relationships}/FUN`CARD`LINE`BY,{relationships}/LINE`010`WITH,SHOW),/)"))
				.IsEqualTo("SHOW`WITH");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task OnboardingStepsAndNotesComeThroughTheirSlots()
	{
		var guide = await ObjectAsync("onboarding", "guide");
		await Assert.That(await Eval($"u({guide}/FUN`STEP`KEYS,#1)")).Contains("PLUSHELP");
		await Assert.That(await Eval($"u({guide}/FUN`STEP`LABEL,plushelp)")).IsNotEmpty();
		try
		{
			await InstallAsync("chargen", "onboarding-chargen");
			await Assert.That(await Eval($"after(u({guide}/FUN`STEP`NOTE,approval),/)")).IsEqualTo("NOTE`APPROVAL");
		}
		finally
		{
			await UninstallAsync();
		}
	}
}
