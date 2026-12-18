using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A package that names its attribute trees with an extra separator (<c>FN.ROLL</c> for <c>FN`ROLL</c>) is read the
/// way the game reads a typed name: once <c>.</c> separates trees, an update finds the attributes the change renamed,
/// and an install writes trees, not names with dots in them.
/// </summary>
public class PackageTreeSeparatorTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private ISharpDatabase Database => WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
	private IPackageInstallService Installer => WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>();
	private AttributeTreeSeparatorConversion Conversion
		=> (AttributeTreeSeparatorConversion)WebAppFactoryArg.Services.GetRequiredService<IAttributeTreeSeparatorConversion>();
	private PackageManifestService Manifests { get; } = new();

	private static IDisposable Separators(string? extra)
		=> TestOptionsOverride.Scope(o => o with { Attribute = o.Attribute with { TreeSeparators = extra } });

	private static PackageApplyRequest Request(string commit) =>
		new(new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", "tree-separators/", commit, "main"),
			new Dictionary<string, string>(), []);

	private PackageManifest Manifest(string package, string version, string two) => Manifests.ParseManifest($$"""
		package: {{package}}
		version: "{{version}}"
		objects:
		  - ref: kit
		    type: thing
		    name: {{package}} kit
		    attributes:
		      FN.ONE: |-
		        one
		      FN.TWO: |-
		        {{two}}
		""") switch
	{
		ParsedPackageManifest parsed => parsed.Manifest,
		PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
	};

	private PackageManifest OneAttribute(string package, string version, string name, string value) => Manifests.ParseManifest($$"""
		package: {{package}}
		version: "{{version}}"
		objects:
		  - ref: kit
		    type: thing
		    name: {{package}} kit
		    attributes:
		      {{name}}: |-
		        {{value}}
		""") switch
	{
		ParsedPackageManifest parsed => parsed.Manifest,
		PackageManifestFailure failure => throw new InvalidOperationException(string.Join("; ", failure.Issues))
	};

	private async Task<string?> StoredAsync(DBRef dbref, params string[] path)
		=> await Database.GetAttributeAsync(dbref, path).LastOrDefaultAsync() is { } found
			&& found.LongName.Equals(string.Join('`', path), StringComparison.OrdinalIgnoreCase)
				? found.Value.ToPlainText()
				: null;

	[Test, NotInParallel]
	public async Task AnUpdateFindsTheTreesTheGameRenamedItsDottedNamesTo()
	{
		var package = $"tree-sep-update-{Guid.NewGuid():N}"[..28];
		DBRef kit;
		using (Separators(null))
		{
			var installed = (await Installer.ApplyAsync(Manifest(package, "1.0", "two"), Request("one"))).Expect<PackageApplyResult>();
			kit = DBRef.Parse(installed.CreatedObjects["kit"]);
			await Assert.That(await StoredAsync(kit, "FN.TWO")).IsEqualTo("two");
		}

		var obj = (await Database.GetObjectNodeAsync(kit)).Expect<AnySharpObject>().Object();
		var (renamed, _) = await Conversion.RenameObjectAsync(obj, ".");
		await Assert.That(renamed).IsGreaterThanOrEqualTo(2);

		using (Separators("."))
		{
			var update = Manifest(package, "1.1", "deux");
			var plan = await Installer.PlanAsync(update);
			var actions = plan.Attributes.Where(change => change.Attribute.StartsWith("FN.", StringComparison.Ordinal))
				.ToDictionary(change => change.Attribute, change => change.Action);
			await Assert.That(actions["FN.ONE"]).IsEqualTo(PackageAttributeAction.NoChange);
			await Assert.That(actions["FN.TWO"]).IsEqualTo(PackageAttributeAction.AutoUpgrade);

			(await Installer.ApplyAsync(update, Request("two"))).Expect<PackageApplyResult>();
		}

		await Assert.That(await StoredAsync(kit, "FN", "TWO")).IsEqualTo("deux");
		await Assert.That(await StoredAsync(kit, "FN.TWO")).IsNull().Because("the update writes the tree, not a dotted name beside it");
	}

	[Test, NotInParallel]
	public async Task AnInstallWithADotSetWritesTrees()
	{
		var package = $"tree-sep-fresh-{Guid.NewGuid():N}"[..27];
		using (Separators("."))
		{
			var installed = (await Installer.ApplyAsync(Manifest(package, "1.0", "two"), Request("one"))).Expect<PackageApplyResult>();
			var kit = DBRef.Parse(installed.CreatedObjects["kit"]);

			await Assert.That(await StoredAsync(kit, "FN", "TWO")).IsEqualTo("two");
			await Assert.That(await StoredAsync(kit, "FN.TWO")).IsNull();
		}
	}

	[Test, NotInParallel]
	public async Task ARollbackClearsALiteralNameKeptBesideTheTreeItRestores()
	{
		var package = $"tree-sep-clash-{Guid.NewGuid():N}"[..27];
		DBRef kit;
		using (Separators("-"))
		{
			var installed = (await Installer.ApplyAsync(OneAttribute(package, "1.0", "FN-TWO", "tree"), Request("one")))
				.Expect<PackageApplyResult>();
			kit = DBRef.Parse(installed.CreatedObjects["kit"]);
		}

		using (Separators(null))
		{
			(await Installer.ApplyAsync(OneAttribute(package, "1.1", "FN.TWO", "literal"), Request("two"))).Expect<PackageApplyResult>();
			await Assert.That(await StoredAsync(kit, "FN.TWO")).IsEqualTo("literal");
		}

		using (Separators(".-"))
		{
			(await Installer.RollbackAsync(package, 1)).Expect<PackageRollbackResult>();
		}

		await Assert.That(await StoredAsync(kit, "FN", "TWO")).IsEqualTo("tree");
		await Assert.That(await StoredAsync(kit, "FN.TWO")).IsNull()
			.Because("the literal FN.TWO is a different attribute from the FN`TWO tree the rollback restored");
	}

	[Test]
	[Arguments("u(FN.ROLL,1)", ".", ".", "FN.ROLL")]
	[Arguments("u(fn.roll,1)", ".", ".", "fn.roll")]
	[Arguments("@include me/INC.NEED.STAFF", ".", ".", "INC.NEED.STAFF")]
	[Arguments("u(FN`TABLE.ROLL)", ".", ".", "FN`TABLE.ROLL")]
	[Arguments("u(FN-TABLE.ROLL)", ".", ".-", "FN-TABLE.ROLL")]
	[Arguments("u(FN`ROLL)", ".", ".", null)]
	[Arguments("u(FN.OTHER,1)", ".", ".", null)]
	[Arguments("Done. Then more.", ".", ".", null)]
	[Arguments("u(FN_ROLL)", "_", "_", "FN_ROLL")]
	[Arguments("u(FN_ROLL)", ".", ".", null)]
	public async Task CodeCountsWhenItNamesAStoredTreeWithTheSeparatorGoingAway(string code, string removing, string separating,
		string? expected)
		=> await Assert.That(AttributeTreeSeparatorConversion.FirstTypedTree(code, removing, separating,
			new HashSet<string>(["FN`ROLL", "INC`NEED`STAFF", "FN`TABLE`ROLL"], StringComparer.OrdinalIgnoreCase))).IsEqualTo(expected);
}
