namespace SharpMUSH.Library.Models;

/// <summary>
/// Where copies of the world go, how many are kept and how often one is taken on a schedule. None of
/// this is provider-specific: it is a
/// deployment concern — the size of the disk the copies land on — rather than game configuration.
/// </summary>
public sealed record WorldBackupOptions
{
	/// <summary>Directory the timestamped copies are written into. Created on first use.</summary>
	public required string Root { get; init; }

	/// <summary>
	/// How many copies survive a run. Kept small on purpose: each is a full world, and the point of
	/// the directory is to give a snapshot tool something consistent to read, not to be the archive.
	/// Values below one are treated as one — a run never deletes the copy it just made.
	/// </summary>
	public int Keep { get; init; } = 2;

	/// <summary>
	/// How often the scheduled backup runs. Zero (the default) leaves scheduling off; the command
	/// still works. Set it to comfortably less than the snapshot tool's own period so the snapshot
	/// always finds a recent copy.
	/// </summary>
	public TimeSpan Interval { get; init; } = TimeSpan.Zero;

	/// <summary>
	/// How many of the copies taken automatically before a portal package operation survive. They
	/// live in <see cref="PackageOperationRoot"/>, with their own count, so however many package
	/// operations run they never push a scheduled or manual copy out of <see cref="Root"/>. Zero turns
	/// the automatic copy off.
	/// </summary>
	public int PackageOperationKeep { get; init; } = 2;

	/// <summary>
	/// Where the pre-package-operation copies go: a <c>pre-package</c> directory inside
	/// <see cref="Root"/>. Its name is not a timestamp, so the retention of <see cref="Root"/> never
	/// counts or deletes it.
	/// </summary>
	public string PackageOperationRoot => Path.Join(Root, PackageOperationDirectory);

	/// <summary>The name of <see cref="PackageOperationRoot"/> inside <see cref="Root"/>.</summary>
	public const string PackageOperationDirectory = "pre-package";

	/// <summary>
	/// How many of the copies taken before an update of the game server survive. They live in
	/// <see cref="UpdateRoot"/>, counted apart from the others. Zero turns them off.
	/// </summary>
	public int UpdateKeep { get; init; } = 2;

	/// <summary>Where the copies taken before an update go: a <c>pre-update</c> directory inside <see cref="Root"/>.</summary>
	public string UpdateRoot => Path.Join(Root, UpdateDirectory);

	/// <summary>The name of <see cref="UpdateRoot"/> inside <see cref="Root"/>.</summary>
	public const string UpdateDirectory = "pre-update";

	/// <summary>
	/// The backup root for a world at <paramref name="worldPath"/>: <c>&lt;worldPath&gt;.backups</c>,
	/// following the same convention as a Lightning staging promotion's <c>.previous</c>. Beside the
	/// world, so a deployment mounting one volume for its data gets both under that mount without
	/// configuring anything, and named after it, so two worlds on one box never share a root.
	/// </summary>
	public static string DefaultRootFor(string worldPath)
		=> worldPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".backups";

	/// <summary>
	/// Longest interval that counts as a setting rather than a typo. Past this it is rejected: a
	/// backup schedule measured in years is nobody's intent, and the arithmetic that produces such a
	/// number overflows into a negative <see cref="TimeSpan"/> that <see cref="PeriodicTimer"/>
	/// refuses — which would take the host down at startup rather than the setting.
	/// </summary>
	private const long MaxIntervalSeconds = 365L * 86400;

	/// <summary>
	/// Parses a PennMUSH-style interval — <c>6h</c>, <c>30m</c>, <c>1h30m</c>, <c>2d</c>, <c>45s</c> —
	/// or a bare count of seconds. Empty, absent and <c>0</c> all mean "no scheduled backup" and parse
	/// successfully; anything else it cannot read, and anything past
	/// <see cref="MaxIntervalSeconds"/>, is rejected — leaving <paramref name="interval"/> zero, so a
	/// typo turns scheduling off loudly rather than picking a duration nobody asked for.
	/// </summary>
	public static bool TryParseInterval(string? setting, out TimeSpan interval)
		=> DurationSetting.TryParse(setting, MaxIntervalSeconds, out interval);
}
