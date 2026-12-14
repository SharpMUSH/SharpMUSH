namespace SharpMUSH.Library.Models;

/// <summary>
/// One restore point of an incremental backup chain, written as <c>&lt;Name&gt;.json</c> beside its
/// <c>&lt;Name&gt;.pages</c> file once that file is complete. Its presence is what makes the point exist.
/// </summary>
/// <param name="Format">The layout of the files this point names; 1 is the only one.</param>
/// <param name="Name">The point's UTC timestamp, which sorts chronologically and names its files.</param>
/// <param name="Chain">The chain directory's name: the name of the chain's first point, its full copy.</param>
/// <param name="Sequence">0 for the full copy, then 1, 2, ... for each increment on top of it.</param>
/// <param name="Previous">The point this one is applied on top of; null for the full copy.</param>
/// <param name="CreatedAt">When the copy was taken.</param>
/// <param name="Provenance">Why it was taken, and by whom.</param>
/// <param name="PageSize">Bytes per page of the world image.</param>
/// <param name="ImagePages">How many pages the world image has at this point; a restore cuts the file to this.</param>
/// <param name="ImageSha256">SHA-256 of the whole world image at this point, which a restore must reproduce.</param>
/// <param name="PagesSha256">SHA-256 of this point's <c>.pages</c> file, checked before it is applied.</param>
/// <param name="PagesWritten">How many pages this point's file carries.</param>
public sealed record WorldBackupPoint(
	int Format,
	string Name,
	string Chain,
	int Sequence,
	string? Previous,
	DateTimeOffset CreatedAt,
	BackupProvenance Provenance,
	int PageSize,
	long ImagePages,
	string ImageSha256,
	string PagesSha256,
	long PagesWritten)
{
	/// <summary>The only <see cref="Format"/> this build writes and reads.</summary>
	public const int CurrentFormat = 1;

	/// <summary>Whether this point is the chain's full copy rather than an increment.</summary>
	public bool IsFull => Sequence == 0;
}
