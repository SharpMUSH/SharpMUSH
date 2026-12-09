namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// A stylesheet a package ships (format 1.28). One listed under <c>styles:</c> is CSS for what the package puts in the
/// portal: the portal applies it only inside that package's own content (<c>[data-package="&lt;id&gt;"]</c>), stopping
/// at any other package's content nested in it. One listed under <c>global_styles:</c> applies to the whole portal.
/// </summary>
/// <param name="File">The file's path in the package.</param>
public sealed record PackageStyleFile(string File)
{
	/// <summary>The file's text once it is read and checked; null until then.</summary>
	public string? Css { get; init; }

	/// <summary>True for a stylesheet listed under <c>global_styles:</c>, which applies to the whole portal.</summary>
	public bool Global { get; init; }
}
