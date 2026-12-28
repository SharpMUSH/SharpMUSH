using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Plugins;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop;

/// <summary>
/// Games with tokens on the World plugin's stored maps. It keeps the tokens, turns and doors, moves tokens round walls, works out what each player
/// sees, and draws it over the World map; <c>@tabletop</c> and the functions do the same without a browser. It knows no game system:
/// softcode packages, a map's own attributes and C# plugins bring the rules (<see cref="TabletopRuleBook"/>). It registers services, so
/// it is not unloadable.
/// </summary>
[SharpPlugin]
public sealed class TabletopPlugin : PluginBase, IServiceRegistrar, IMapOverlaySource
{
	public override string Id => "tabletop";
	public override string Version => "1.0.0";

	public IEnumerable<MapOverlay> GetMapOverlays() =>
	[
		new("tokens", "Tabletop", "SharpMUSH.Plugins.Tabletop.View.dll", "SharpMUSH.Plugins.Tabletop.View.TabletopOverlay")
		{
			Packages = [TabletopLive.ChangedPackage, TabletopLive.PlacePackage, TabletopLive.PingPackage],
			Requires = TabletopService.PackageId,
		},
	];

	public void RegisterServices(IServiceCollection services)
	{
		services.AddSingleton<TabletopStore>();
		services.AddSingleton<IFreedObjectCleanup>(provider => provider.GetRequiredService<TabletopStore>());
		services.AddSingleton<TabletopRuleBook>();
		services.AddSingleton<TabletopGrounds>();
		services.AddSingleton<TabletopSight>();
		services.AddSingleton<TabletopLive>();
		services.AddSingleton<TabletopUndo>();
		services.AddSingleton<TabletopService>();
		services.AddSingleton<ITabletops>(provider => provider.GetRequiredService<TabletopService>());
		services.AddSingleton<TabletopViews>();
		services.AddControllers().AddApplicationPart(typeof(TabletopPlugin).Assembly);
	}
}
