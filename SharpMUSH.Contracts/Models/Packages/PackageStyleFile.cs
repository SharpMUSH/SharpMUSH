namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// A stylesheet a package ships (<c>styles:</c>, format 1.28): CSS for what the package puts in the portal. The portal
/// applies it only inside that package's own content (<c>[data-package="&lt;id&gt;"]</c>), stopping at any other
/// package's content nested in it.
/// </summary>
/// <param name="File">The file's path in the package.</param>
public sealed record PackageStyleFile(string File)
{
	/// <summary>The file's text once it is read and checked; null until then.</summary>
	public string? Css { get; init; }
}
