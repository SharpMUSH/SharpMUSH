namespace SharpMUSH.Database.Lightning.Records;

/// <summary>The stored form of <c>SharpMUSH.Library.Models.Packages.InstalledPackageRecord</c>.</summary>
public sealed record InstalledPackageRecord
{
	public string PackageId { get; init; } = "";
	public string Version { get; init; } = "";
	public string SourceRepo { get; init; } = "";
	public string? SourcePath { get; init; }
	public string InstalledCommit { get; init; } = "";
	public string? PinnedBranch { get; init; }
	public string InstalledAt { get; init; } = "";
	public int CurrentRevision { get; init; }
	public string[]? DeployedFiles { get; init; }
	public string? Owned { get; init; }
	public string? Settings { get; init; }
	public string? Kind { get; init; }
	public string? PastMaximumServer { get; init; }
	public string? PastMaximum { get; init; }
	public string? PastMaximumAt { get; init; }
	public string[]? Plugins { get; init; }
	public string? WikiCollectionName { get; init; }
	public string? WikiCollection { get; init; }
	public SharpMUSH.Library.Models.Packages.PackageWikiLandingPageBinding? WikiLandingPage { get; init; }
	public string? Preferences { get; init; }
	public SharpMUSH.Library.Models.Packages.PackageCommandRecord[]? Commands { get; init; }
	public string? Slots { get; init; }
	public string? Contributions { get; init; }
	public string? Styles { get; init; }
	public string? GlobalStyles { get; init; }
	public string? MapEffects { get; init; }
	public string[]? Authors { get; init; }
	public string? License { get; init; }
	public string? Homepage { get; init; }
}

/// <summary>The stored form of <c>SharpMUSH.Library.Models.Packages.PackageObjectRecord</c>.</summary>
public sealed record PackageObjectRecord
{
	public string PackageId { get; init; } = "";
	public string RefName { get; init; } = "";
	public string Objid { get; init; } = "";
	public string ObjectType { get; init; } = "";
}

/// <summary>The stored form of <c>SharpMUSH.Library.Models.Packages.ManagedAttributeRecord</c>.</summary>
public sealed record ManagedAttributeRecord
{
	public string PackageId { get; init; } = "";
	public string Objid { get; init; } = "";
	public string Attribute { get; init; } = "";
	public string BaselineValue { get; init; } = "";
	public string BaselineHash { get; init; } = "";
	public string BaselineVersion { get; init; } = "";
}

/// <summary>The stored form of <c>SharpMUSH.Library.Models.Packages.ManagedStructureRecord</c>.</summary>
public sealed record ManagedStructureRecord
{
	public string PackageId { get; init; } = "";
	public string Objid { get; init; } = "";
	public string StructureJson { get; init; } = "";
	public string BaselineVersion { get; init; } = "";
}

/// <summary>
/// The stored form of <c>SharpMUSH.Library.Models.Packages.PackageWikiPageRecord</c>: a page a package owns, with
/// every field as the package last wrote it. The requirement lists are lowercase and sorted.
/// </summary>
public sealed record PackageWikiPageRecord
{
	public string PackageId { get; init; } = "";
	public string PageId { get; init; } = "";
	public string Namespace { get; init; } = "";
	public string Slug { get; init; } = "";
	public string Title { get; init; } = "";
	public string Markdown { get; init; } = "";
	public string[]? Categories { get; init; }
	public bool Published { get; init; } = true;
	public string[]? RequiresView { get; init; }
	public string[]? RequiresEdit { get; init; }
	public string[]? RequiresDelete { get; init; }
	public bool Pinned { get; init; }
	public string BaselineVersion { get; init; } = "";
	/// <summary>The members of a private page, <c>&lt;principal&gt;/&lt;level&gt;</c>; null for a public page.</summary>
	public string[]? Members { get; init; }
	/// <summary>True when the package wrote the private page listed; null for not.</summary>
	public bool? Listed { get; init; }
}

/// <summary>The stored form of <c>SharpMUSH.Library.Models.Packages.PackageDependencyRecord</c>.</summary>
public sealed record PackageDependencyRecord
{
	public string PackageId { get; init; } = "";
	public string DependsOnId { get; init; } = "";
	public string Constraint { get; init; } = "";
}

/// <summary>
/// The stored form of <c>SharpMUSH.Library.Models.Packages.PackageRemoteRecord</c>. <c>Trust</c> is
/// <c>PackageRemoteTrust.ToString()</c>.
/// </summary>
public sealed record PackageRemoteRecord
{
	public string Name { get; init; } = "";
	public string Url { get; init; } = "";
	public string Trust { get; init; } = "";
	public string? Branch { get; init; }
}

/// <summary>
/// The stored form of <c>SharpMUSH.Library.Models.Packages.PackageRevisionRecord</c>.
/// <c>Kind</c> is <c>PackageRevisionKind.ToString()</c>.
/// </summary>
public sealed record PackageRevisionRecord
{
	public string PackageId { get; init; } = "";
	public int Revision { get; init; }
	public string Kind { get; init; } = "";
	public string Version { get; init; } = "";
	public string Commit { get; init; } = "";
	public string ManifestSnapshotJson { get; init; } = "";
	public string ConfigureAnswersJson { get; init; } = "";
	public string PreApplyValuesJson { get; init; } = "";
	public string AppliedAt { get; init; } = "";
}
