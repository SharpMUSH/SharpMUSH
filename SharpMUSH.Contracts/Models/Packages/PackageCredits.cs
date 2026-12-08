namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// Who made a package and on what terms, as its manifest says (<c>authors:</c>, <c>license:</c>, <c>homepage:</c>): what
/// the package lists, the install review, the theme choosers and <c>@package/info</c> show beside it.
/// </summary>
/// <param name="Authors">The author names, in manifest order.</param>
/// <param name="License">The license, an SPDX expression as written, or null for none.</param>
/// <param name="Homepage">The package's homepage, or null for none.</param>
public sealed record PackageCredits(IReadOnlyList<string> Authors, string? License, string? Homepage)
{
	/// <summary>The SPDX prefix of a license that has no SPDX id of its own, such as <c>LicenseRef-ORC</c>.</summary>
	private const string LicenseRefPrefix = "LicenseRef-";

	/// <summary>The credits <paramref name="manifest"/> declares, or null when it names no author, license or homepage.</summary>
	public static PackageCredits? Of(PackageManifest manifest)
	{
		var authors = manifest.Authors.Where(author => !string.IsNullOrWhiteSpace(author)).Select(author => author.Trim()).ToArray();
		var license = Blank(manifest.License);
		var homepage = Blank(manifest.Homepage);
		return authors.Length == 0 && license is null && homepage is null
			? null
			: new PackageCredits(authors, license, homepage);
	}

	/// <summary>The authors as one line, such as <c>Ada, Grace</c>; empty when there are none.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public string AuthorList => string.Join(", ", Authors);

	/// <summary>
	/// The license as a reader reads it: the SPDX expression without the <c>LicenseRef-</c> prefix, which marks a license
	/// SPDX does not list, so <c>LicenseRef-ORC</c> reads <c>ORC</c>. Null when there is none.
	/// </summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public string? LicenseName => License?.Replace(LicenseRefPrefix, string.Empty, StringComparison.OrdinalIgnoreCase);

	private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
