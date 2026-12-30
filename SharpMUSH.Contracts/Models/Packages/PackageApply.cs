using System.Text.Json.Serialization;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>How the admin resolved one attribute conflict on the review screen.</summary>
public enum PackageConflictResolution
{
	/// <summary>Keep the live (locally modified) value; the baseline still advances to the package's value (dpkg semantics).</summary>
	KeepMine,

	/// <summary>Write the package's new value.</summary>
	TakeTheirs,

	/// <summary>Write an admin-edited merged value.</summary>
	UseCustom
}

/// <summary>One conflict resolution from the review screen.</summary>
/// <param name="TargetRef">The changeset's target ref (manifest ref, or objid for external targets).</param>
/// <param name="Attribute">Attribute name.</param>
/// <param name="Resolution">The choice.</param>
/// <param name="CustomValue">The merged value when <see cref="PackageConflictResolution.UseCustom"/>.</param>
public sealed record PackageConflictDecision(
	string TargetRef,
	string Attribute,
	PackageConflictResolution Resolution,
	string? CustomValue = null);

/// <summary>Where an apply came from — recorded in sys_packages for update/moved-tag detection (decision 20.14).</summary>
/// <param name="Repo">Git repo URL.</param>
/// <param name="Path">Package directory within the repo, or null for the root.</param>
/// <param name="Commit">Commit hash being applied.</param>
/// <param name="Branch">Pinned branch, or null.</param>
public sealed record PackageApplySource(string Repo, string? Path, string Commit, string? Branch);

/// <summary>Everything the admin supplies to turn a reviewed changeset into an apply.</summary>
/// <param name="Source">Provenance of the manifest being applied.</param>
/// <param name="ConfigureAnswers">Configure key → value (objid for dbref-typed params).</param>
/// <param name="ConflictDecisions">One decision per conflict in the changeset.</param>
/// <param name="KeepRevisions">Revision retention after this apply (decision 20.13; default 10). The current revision is always kept: slot lists and rollback read it.</param>
/// <param name="AllowPluginCode">
/// The Phase-4 trust gate for <see cref="PackageKind.Plugin"/> packages: the
/// operator's explicit, per-apply opt-in to deposit and load arbitrary compiled
/// C# (which runs in <b>full server trust</b>, exactly like a manually-dropped
/// plugin — see docs/design/custom-widgets.md's trust model). A managed apply is
/// refused unless this is true <i>and</i> the server's managed-package allow-list
/// permits the package id. Ignored for softcode/application packages.
/// </param>
/// <param name="AllowPastMaximum">
/// The administrator's confirmation to apply a package on a server newer than its <c>maximum_server</c>. Such an
/// apply is refused without it, and recorded on <see cref="InstalledPackageRecord.PastMaximum"/> with it.
/// </param>
/// <param name="Readme">
/// The README the package carries beside its manifest (<c>README.md</c>), read from the same source
/// as the manifest; the revision keeps it so the Packages page shows the README of what is installed. Null when
/// it has none.
/// </param>
public sealed record PackageApplyRequest(
	PackageApplySource Source,
	IReadOnlyDictionary<string, string> ConfigureAnswers,
	IReadOnlyList<PackageConflictDecision> ConflictDecisions,
	int KeepRevisions = 10,
	bool AllowPluginCode = false,
	bool AllowPastMaximum = false,
	string? Readme = null)
{
	/// <summary>
	/// The pictures <see cref="Readme"/> shows from the package's own files, read from the same source; the revision
	/// keeps them with the README. Null when it shows none.
	/// </summary>
	public IReadOnlyList<PackageReadmePicture>? ReadmePictures { get; init; }
}

/// <summary>A picture a package's README shows from the package's own files (<c>![Board](shots/board.png)</c>).</summary>
/// <param name="Path">Its path in the package, with <c>/</c> between folders.</param>
/// <param name="ContentType">The type it is served as, from its name.</param>
/// <param name="Content">Its bytes.</param>
public sealed record PackageReadmePicture(string Path, string ContentType, byte[] Content);

/// <summary>Result of a successful apply.</summary>
/// <param name="Revision">The revision number this apply recorded.</param>
/// <param name="CreatedObjects">Manifest ref → objid for objects created by this apply.</param>
/// <param name="Notes">Reviewer-facing notes accumulated during apply (skipped flags, GC reminders).</param>
public sealed record PackageApplyResult(
	int Revision,
	IReadOnlyDictionary<string, string> CreatedObjects,
	IReadOnlyList<string> Notes);

/// <summary>Result of a rollback (decision 20.13: rollback applies an old snapshot as a NEW revision).</summary>
/// <param name="Revision">The new revision number recorded by the rollback.</param>
/// <param name="RestoredFromRevision">The snapshot that was restored.</param>
/// <param name="Notes">Anything that could not be restored exactly (e.g. destroyed objects).</param>
public sealed record PackageRollbackResult(int Revision, int RestoredFromRevision, IReadOnlyList<string> Notes);

/// <summary>
/// The JSON payload stored in <see cref="PackageRevisionRecord.ManifestSnapshotJson"/>:
/// the fully resolved state this apply left behind, sufficient to render
/// history and to roll back without the original repo.
/// </summary>
/// <param name="Version">Package version applied.</param>
/// <param name="Objects">Package objects after this apply (ref, objid, type).</param>
/// <param name="Attributes">Final effective value of every managed attribute after this apply.</param>
/// <param name="Structure">Final package-managed object structure (flags/powers/locks/attribute flags) per object after this apply.</param>
/// <param name="PastMaximum">The confirmed install past <c>maximum_server</c> this apply recorded, restored by a rollback to it.</param>
/// <param name="Readme">The package's README as applied, in Markdown, or null when it carried none.</param>
/// <param name="Plugins">The plugins this revision named in <c>plugins:</c>, restored by a rollback to it; null for none.</param>
public sealed record PackageRevisionSnapshot(
	string Version,
	IReadOnlyList<PackageRevisionSnapshotObject> Objects,
	IReadOnlyList<PackageRevisionSnapshotAttribute> Attributes,
	IReadOnlyList<PackageRevisionSnapshotStructure>? Structure = null,
	PackageMaximumOverride? PastMaximum = null,
	string? Readme = null,
	IReadOnlyList<string>? Plugins = null)
{
	/// <summary>The collection label applied at this revision; rollback restores it, including null for legacy revisions.</summary>
	public string? WikiCollectionName { get; init; }

	/// <summary>The package whose wiki collection listed the pages at this revision; rollback restores it. Null for a collection of its own.</summary>
	public string? WikiCollection { get; init; }

	/// <summary>The captured exact wiki entrance; absent in legacy snapshots and never reconstructed by slug.</summary>
	public PackageWikiLandingPageBinding? WikiLandingPage { get; init; }

	/// <summary>The preference groups applied at this revision; rollback restores them. Null for none, and in legacy snapshots.</summary>
	public IReadOnlyList<PackagePreferenceGroupSpec>? Preferences { get; init; }

	/// <summary>
	/// The commands added at this revision; rollback restores them. Empty for none; null in a snapshot recorded before
	/// packages listed their commands.
	/// </summary>
	public IReadOnlyList<PackageCommandRecord>? Commands { get; init; }

	/// <summary>The slots declared at this revision; rollback restores them. Null for none, and in legacy snapshots.</summary>
	public IReadOnlyList<PackageSlotSpec>? Slots { get; init; }

	/// <summary>What the package put in slots at this revision; rollback restores it. Null for none, and in legacy snapshots.</summary>
	public IReadOnlyList<PackageContributionSpec>? Contributions { get; init; }

	/// <summary>The package's stylesheets at this revision, as one checked sheet; rollback restores them. Null for none.</summary>
	public string? Styles { get; init; }

	/// <summary>The package's global stylesheets at this revision, as one checked sheet; rollback restores them. Null for none.</summary>
	public string? GlobalStyles { get; init; }

	/// <summary>The kinds of map effect the package brought at this revision, with their pictures; rollback restores them. Null for none.</summary>
	public IReadOnlyList<MapEffectKind>? MapEffects { get; init; }

	/// <summary>
	/// The dependencies recorded at this revision, declared and implied by its contributions; rollback restores them with
	/// the contributions. Null in a snapshot recorded before they were kept, where rollback leaves the edges as they are.
	/// </summary>
	public IReadOnlyList<PackageDependencyRecord>? Dependencies { get; init; }

	/// <summary>The pictures <see cref="Readme"/> shows from the package's own files. Null for none, and in legacy snapshots.</summary>
	public IReadOnlyList<PackageReadmePicture>? ReadmePictures { get; init; }
}

/// <summary>One object in a revision snapshot.</summary>
/// <param name="Ref">The manifest ref that produced or targets the object.</param>
/// <param name="Objid">Stable object id (<c>#dbref:created-secs</c>).</param>
/// <param name="Type">Game object type name (a placeholder for an attached object).</param>
/// <param name="Relation">
/// Whether the package owned the object or only attached to it at this revision. Rollback registers
/// what was owned and never registers what was attached. A snapshot written before this was recorded
/// deserializes as <see cref="PackageObjectRelation.Unrecorded"/>.
/// </param>
public sealed record PackageRevisionSnapshotObject(string Ref, string Objid, string Type, PackageObjectRelation Relation);

/// <summary>How a package related to an object at one revision.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PackageObjectRelation>))]
public enum PackageObjectRelation
{
	/// <summary>The snapshot predates recording the relation: the object may have been either kind.</summary>
	Unrecorded,

	/// <summary>The package created the object: it is registered to the package and destroyed on uninstall.</summary>
	Owned,

	/// <summary>The package manages attributes on an object it does not own (decision 20.3): never registered, never destroyed.</summary>
	Attached
}

/// <summary>One managed attribute's final effective value in a revision snapshot.</summary>
public sealed record PackageRevisionSnapshotAttribute(string Objid, string Attribute, string Value);

/// <summary>One object's final package-managed structure in a revision snapshot.</summary>
/// <param name="Objid">Object the structure lives on.</param>
/// <param name="Flags">Object flag names the package set.</param>
/// <param name="Powers">Object power names the package set.</param>
/// <param name="Locks">Lock-type name → resolved lock string the package set.</param>
/// <param name="AttributeFlags">Attribute name → flag names the package set on it.</param>
public sealed record PackageRevisionSnapshotStructure(
	string Objid,
	IReadOnlyList<string> Flags,
	IReadOnlyList<string> Powers,
	IReadOnlyDictionary<string, string> Locks,
	IReadOnlyDictionary<string, IReadOnlyList<string>> AttributeFlags)
{
	/// <summary>Role slugs the package gave the object (<see cref="PackageStructureBaseline.Roles"/>).</summary>
	public IReadOnlyList<string> Roles { get; init; } = [];

	/// <summary>The <c>privilege:</c> the object was installed with, or null.</summary>
	public PackagePrivilege? Privilege { get; init; }

	/// <summary>The name the package gave the object (<see cref="PackageStructureBaseline.Name"/>).</summary>
	public string? Name { get; init; }
}
