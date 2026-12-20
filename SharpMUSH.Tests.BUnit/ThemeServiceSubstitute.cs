using NSubstitute;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.BUnit;

/// <summary>
/// A substitute <see cref="IThemeService"/> on a game with no theme style packages. A substitute answers a default
/// interface member with null rather than running it, so <see cref="IThemeService.StyleCatalog"/> is set here.
/// </summary>
public static class ThemeServiceSubstitute
{
	public static IThemeService Create()
	{
		var themes = Substitute.For<IThemeService>();
		themes.StyleCatalog.Returns(ThemeStyleCatalog.BuiltIn);
		return themes;
	}
}
