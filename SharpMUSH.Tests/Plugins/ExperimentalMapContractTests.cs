using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Plugins;

namespace SharpMUSH.Tests.Plugins;

/// <summary>Which map types are a promise to plugin authors, and which are marked experimental (<see cref="PluginContractDiagnostics.Maps"/>).</summary>
public class ExperimentalMapContractTests
{
	/// <summary>What the slot <c>engine/map-effect-kind</c> is written with. Taking a type out of the marking puts it here.</summary>
	private static readonly Type[] Settled =
	[
		typeof(MapDrawing), typeof(MapEffectGround), typeof(MapEffectPart), typeof(MapPartPicture), typeof(MapEffectKind), typeof(MapEffectKindConverter),
		typeof(MapField), typeof(MapFieldType), typeof(MapSetting), typeof(MapSettingConverter),
	];

	private static string? Marked(Type type) => type.GetCustomAttribute<ExperimentalAttribute>()?.DiagnosticId;

	[Test]
	public async Task EveryMapTypeIsSettledOrMarked()
	{
		var types = typeof(MapDrawing).Assembly.GetExportedTypes().Where(type => type.Namespace == typeof(MapDrawing).Namespace && !type.IsNested).ToList();

		await Assert.That(types.Where(type => Marked(type) != PluginContractDiagnostics.Maps).ToArray()).IsEquivalentTo(Settled);
	}

	[Test]
	public async Task WhatThePluginSlotsNeedIsNotMarked()
	{
		Type[] needed = [typeof(IMapViewSource), typeof(MapView), typeof(IMapViewHost), typeof(MapViewState), typeof(MapDto), typeof(MapCellsDto), typeof(MapCellDto), typeof(IMapEffectKindSource), typeof(MapEffect)];

		await Assert.That(needed.Where(type => Marked(type) is not null)).IsEmpty();
	}

	/// <summary>A <c>/</c> in a kind's name puts it in the package named before it, so the server has none with one.</summary>
	[Test]
	public async Task NoKindOfTheServersOwnHasASlash()
	{
		IEnumerable<string> kinds = [.. MapDetail.Kinds, .. LandKinds.All, .. LandShapes.All, .. RoomKinds.All, .. TownShapes.All, .. TownKinds.All.Select(kind => kind.Id),
			.. StandardTypes.All.SelectMany(type => type.Words), .. TileStyles.All, .. TileLayouts.All, .. TileScales.All, .. MapDrawing.All.Select(drawing => drawing.Id)];

		await Assert.That(kinds.Where(kind => kind.Contains('/'))).IsEmpty();
	}
}
