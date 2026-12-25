namespace SharpMUSH.Tests.BUnit;

/// <summary>
/// Where the client's CSS and Razor sources land in the test output — see the
/// CopyToOutputDirectory items in SharpMUSH.Tests.BUnit.csproj.
/// </summary>
internal static class ClientSource
{
	public static string RazorRoot => Path.Join(AppContext.BaseDirectory, "client", "razor");
	public static string ResourcesRoot => Path.Join(AppContext.BaseDirectory, "client", "resources");
	public static string CssRoot => Path.Join(AppContext.BaseDirectory, "client", "css");
	public static string ThemePartsRoot => Path.Join(CssRoot, "themes");
	public static string DrawingsRoot => Path.Join(AppContext.BaseDirectory, "client", "drawings");
}
