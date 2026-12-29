using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Server.Services;

/// <summary>Why a reviewed package cannot be installed, one sentence for each thing in its way.</summary>
public static class PackageBlockReasons
{
	/// <summary>
	/// The reasons behind <see cref="PackageChangeset.IsBlocked"/>, never empty for a blocked changeset. The package's
	/// name is left out, since the review shows it in front of each.
	/// </summary>
	public static IReadOnlyList<string> For(PackageChangeset changeset)
	{
		if (!changeset.IsBlocked) return [];
		string[] reasons =
		[
			.. ServerVersion(changeset.Compatibility),
			.. changeset.DependencyIssues.Select(Dependency),
			.. changeset.ManifestIssues.Where(i => i.Severity == PackageManifestIssueSeverity.Error)
				.Select(i => i.Path.Length == 0 ? i.Message : $"{i.Path}: {i.Message}"),
			.. (changeset.Declarations ?? []).Where(d => d.Action == PackageDeclarationAction.Blocked)
				.Select(d => Item(d.Kind.Noun(), d.Name, d.Detail)),
			.. (changeset.Settings ?? []).Where(s => s.Action == PackageSettingAction.Blocked)
				.Select(s => Item("setting", s.Option, s.Detail)),
			.. (changeset.Wiki ?? []).Where(w => w.Action == PackageWikiAction.Blocked)
				.Select(w => Item("wiki page", w.Page, w.Detail)),
			.. (changeset.Themes ?? []).Where(t => t.Action == PackageThemeAction.Blocked)
				.Select(t => Item("theme", t.Name, t.Detail)),
			.. (changeset.Layouts ?? []).Where(l => l.Action == PackageThemeAction.Blocked)
				.Select(l => Item("layout", l.Name, l.Detail)),
			.. (changeset.SoundPacks ?? []).Where(p => p.Action == PackageThemeAction.Blocked)
				.Select(p => Item("sound pack", p.Name, p.Detail)),
			.. (changeset.StyleChoices ?? []).Where(c => c.Action == PackageThemeAction.Blocked)
				.Select(c => Item("theme style", c.Label, c.Detail)),
			.. (changeset.TileMaps ?? []).Where(t => t.Action == PackageThemeAction.Blocked)
				.Select(t => Item("tile set", t.Name, t.Detail)),
			.. (changeset.Commands ?? []).Where(c => c.Action == PackageCommandAction.Blocked)
				.Select(c => Item("command", c.Name, c.Detail)),
			.. (changeset.Slots ?? []).Where(s => s.Action == PackageSlotAction.Blocked)
				.Select(s => Item("slot", s.Slot, s.Detail))
		];
		return reasons.Length > 0 ? reasons : ["Something in the package cannot be installed on this game. Open its review to see what."];
	}

	private static IEnumerable<string> ServerVersion(PackageServerCompatibility? compatibility)
		=> compatibility is { Fit: PackageServerFit.BelowMinimum }
			? [$"Needs SharpMUSH {compatibility.Minimum}. This server is {compatibility.Server}."]
			: [];

	private static string Dependency(PackageDependencyIssue issue) => issue switch
	{
		{ IsPlugin: true } => $"Needs the {issue.PackageId} plugin, which is not running.",
		{ IsConflict: true } => $"Cannot be installed together with {issue.PackageId} {issue.InstalledVersion}.",
		{ InstalledVersion: null } => $"Needs {issue.PackageId} {issue.Constraint}, which is neither installed nor queued.",
		_ => $"Needs {issue.PackageId} {issue.Constraint}. The installed or queued version is {issue.InstalledVersion}."
	};

	private static string Item(string noun, string name, string? detail)
		=> $"The {noun} {name} cannot be installed{(string.IsNullOrEmpty(detail) ? "." : $": {detail}")}";
}
