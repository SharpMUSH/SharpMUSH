using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Parses every manifest under examples/packages/ so the example packages
/// (and the README they document) can never drift from the parser.
/// </summary>
public class ExamplePackageTests
{
	private readonly PackageManifestService _service = new();

	private static string ExamplesRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);
		while (dir is not null)
		{
			var candidate = Path.Combine(dir.FullName, "examples", "packages");
			if (Directory.Exists(candidate))
			{
				return candidate;
			}

			dir = dir.Parent!;
		}

		throw new DirectoryNotFoundException("Could not locate examples/packages above the test directory.");
	}

	private async Task<PackageManifest> ParseAsync(string path)
	{
		var parsed = _service.ParseManifest(await File.ReadAllTextAsync(path)).Expect<ParsedPackageManifest>($"{path} must parse");
		return parsed.Manifest;
	}

	/// <summary>
	/// Permissions no wizard is given because they hold one that covers it: each package tests for either.
	/// </summary>
	private static readonly Dictionary<string, string> CoveredBy = new()
	{
		["softcode.bboards.moderate"] = "softcode.bboards.admin",
		["softcode.jobs.applications"] = "softcode.jobs.admin",
		["softcode.jobs.requests"] = "softcode.jobs.admin",
		["softcode.jobs.building"] = "softcode.jobs.admin",
		["softcode.jobs.bugs"] = "softcode.jobs.admin",
		["softcode.jobs.plots"] = "softcode.jobs.admin",
		["softcode.jobs.feedback"] = "softcode.jobs.admin",
		["softcode.jobs.staff"] = "softcode.jobs.admin",
		["softcode.jobs.roster"] = "softcode.jobs.admin",
		["softcode.lore.share"] = "softcode.lore.admin",
		["scene.close"] = PortalPermission.ControlAll,
		["scene.manage"] = PortalPermission.ControlAll,
	};

	/// <summary>
	/// Wizards run every bundled system from the moment it is installed: a package grants the wizard role each permission
	/// it declares, unless wizards hold one that covers it or everyone holds it.
	/// </summary>
	[Test]
	public async Task WizardsHoldEveryPermissionAPackageDeclares()
	{
		var manifests = new List<PackageManifest>();
		foreach (var path in Directory.GetFiles(ExamplesRoot(), "package.yaml", SearchOption.AllDirectories))
			manifests.Add(await ParseAsync(path));

		var wizard = BuiltInRoles.All.Single(role => role.Slug == BuiltInRoles.WizardSlug).Permissions.Keys
			.Concat(manifests.SelectMany(manifest => manifest.Declared.RoleGrants)
				.Where(grant => grant.Role is BuiltInRoles.WizardSlug or BuiltInRoles.EveryoneSlug)
				.Select(grant => grant.Permission))
			.ToHashSet();
		var missing = manifests.SelectMany(manifest => manifest.Declared.Permissions)
			.Select(permission => permission.Name)
			.Where(name => !wizard.Contains(CoveredBy.GetValueOrDefault(name, name)));

		await Assert.That(missing).IsEmpty();
	}

	[Test]
	public async Task EveryExampleManifest_ParsesWithoutErrorsOrWarnings()
	{
		var root = ExamplesRoot();
		var manifests = Directory.GetFiles(root, "package.yaml", SearchOption.AllDirectories);
		await Assert.That(manifests.Length).IsGreaterThan(0);

		foreach (var path in manifests)
		{
			switch (_service.ParseManifest(await File.ReadAllTextAsync(path)))
			{
				case PackageManifestFailure failure:
					Assert.Fail($"{path} failed to parse:\n{string.Join("\n", failure.Issues)}");
					break;
				case ParsedPackageManifest { Warnings.Count: > 0 } parsed:
					Assert.Fail($"{path} parsed with warnings:\n{string.Join("\n", parsed.Warnings)}");
					break;
			}
		}
	}

	/// <summary>
	/// A <c>REGEXP</c> <c>$</c>-command is matched against the command line after evaluation, so a
	/// <c>%r</c> in it is a real line break by then. Without the <c>s</c> flag <c>.</c> stops at that
	/// break, the pattern does not match, and the command falls through to the built-in — the text
	/// still reaches its audience and is silently never captured. Nothing reports it, so the rule is
	/// enforced here instead.
	///
	/// <para>Scoped to the patterns that use <c>.</c> as a wildcard to take a remainder — <c>.*</c> or
	/// <c>.+</c> — which are the ones whose argument can hold a line break. A pattern that only recognises a bare
	/// verb (plus-help's <c>^\+help\s*$</c>) has no remainder to lose and needs nothing.</para>
	/// </summary>
	[Test]
	public async Task EveryRegexpCommandPattern_ThatTakesARemainder_SpansNewlines()
	{
		var root = ExamplesRoot();

		foreach (var path in Directory.GetFiles(root, "package.yaml", SearchOption.AllDirectories))
		{
			var manifest = await ParseAsync(path);

			foreach (var obj in manifest.Objects)
			{
				foreach (var (name, spec) in obj.Attributes)
				{
					if (!spec.Flags.Any(f => f.Equals("REGEXP", StringComparison.OrdinalIgnoreCase))) continue;
					if (!spec.Value.StartsWith('$')) continue;
					if (!spec.Value.Contains(".*", StringComparison.Ordinal)
							&& !spec.Value.Contains(".+", StringComparison.Ordinal)) continue;

					var flags = InlineRegexFlags(spec.Value);
					await Assert.That(flags).Contains('s')
						.Because($"{Path.GetFileName(Path.GetDirectoryName(path))}/{obj.Ref}/{name} cannot match a multi-line command");
				}
			}
		}
	}

	/// <summary>
	/// The letters a leading <c>(?…)</c> group switches ON, or empty when there is none.
	/// </summary>
	/// <remarks>
	/// Only what precedes a <c>-</c> counts: <c>(?i-s)</c> names <c>s</c> while switching it OFF, and a
	/// scan that took the whole group would read that as declaring the flag. It stops at <c>:</c> too,
	/// for the scoped <c>(?s:…)</c> spelling, so the group's own pattern text is never scanned — a
	/// stray <c>s</c> in it would otherwise read as a flag.
	/// </remarks>
	private static string InlineRegexFlags(string attributeValue)
	{
		var pattern = attributeValue.AsSpan(1);
		if (!pattern.StartsWith("(?")) return string.Empty;

		var flags = pattern[2..];
		var end = flags.IndexOfAny('-', ':', ')');
		return end < 0 ? string.Empty : flags[..end].ToString();
	}

	/// <summary>
	/// The guard above is worth only as much as its reading of the flags, so that reading is pinned
	/// here against what <see cref="System.Text.RegularExpressions.Regex"/> actually does.
	///
	/// <para>Two spellings would otherwise wave through a pattern that cannot cross a newline at all.
	/// Verified directly: <c>(?i-s)^@emit (.*)$</c> and <c>(?-s)^@emit (.*)$</c> both fail to match
	/// <c>"@emit alpha\nbeta"</c>, while <c>(?is)</c> and the scoped <c>(?s:…)</c> match it.</para>
	/// </summary>
	[Test]
	[Arguments("$(?is)^x (.*)$", "is")]
	[Arguments("$(?s)^x (.*)$", "s")]
	[Arguments("$(?i)^x (.*)$", "i")]
	[Arguments("$(?i-s)^x (.*)$", "i")]
	[Arguments("$(?-s)^x (.*)$", "")]
	[Arguments("$(?s:^x (.*))$", "s")]
	[Arguments("$^x (.*)$", "")]
	public async Task InlineRegexFlags_ReadsOnlyTheFlagsThatAreSwitchedOn(string value, string expected)
		=> await Assert.That(InlineRegexFlags(value)).IsEqualTo(expected);
}
