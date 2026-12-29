using System.Text.Json;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The bundled census-profile bridge: a census dimension staff turn on is a view of the portal's Characters page, served by
/// profile-handler's routes with a card for each value, and only to readers who may see the dimension. Not in parallel:
/// the dimensions table is the census's.
/// </summary>
[NotInParallel]
public class CensusProfileIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message.ToPlainText()?.Trim() ?? string.Empty;

	/// <summary>A connected player in a room of its own.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		return await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
	}

	private async Task ApplyAsync(string packageId)
	{
		var controller = new PackagesController(
			WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageSourceService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageManifestService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageInstallService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageAuthoringService>(),
			WebAppFactoryArg.Services.GetRequiredService<IPackageOperationRunner>(),
			WebAppFactoryArg.Services.GetRequiredService<PluginUploadStore>(),
			WebAppFactoryArg.Services.GetRequiredService<PackageManifestResolver>(),
			WebAppFactoryArg.Services.GetRequiredService<IAuditLog>(),
			WebAppFactoryArg.Services.GetRequiredService<SharpMUSH.Library.Models.Packages.EngineVersion>(),
			WebAppFactoryArg.Services.GetRequiredService<IBundledPackageBootstrap>());
		var applied = await controller.Apply(
			new ApplyRequest(BundledPackages.RemoteName, packageId, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{packageId} must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task<JsonElement> GetJsonAsync(string path)
	{
		var response = await WebAppFactoryArg.CreateHttpClient().GetAsync(path);
		var body = await response.Content.ReadAsStringAsync();
		await Assert.That((int)response.StatusCode).IsEqualTo(200).Because(body);
		using var document = JsonDocument.Parse(body);
		return document.RootElement.Clone();
	}

	/// <summary>The cards of a view as JSON gives them, by title: the objids on each.</summary>
	private static Dictionary<string, List<string>> Cards(JsonElement view) => view.EnumerateArray().ToDictionary(
		card => card.GetProperty("label").GetString()!,
		card => card.GetProperty("members").EnumerateArray().Select(member => member[0].GetString()!).ToList());

	private static List<string> Keys(JsonElement views) => views.EnumerateArray().Select(view => view.GetProperty("key").GetString()!).ToList();

	/// <summary>The views offered to a reader, as the slot's contribution answers them.</summary>
	private async Task<List<string>> ViewsFor(string objid)
	{
		using var views = JsonDocument.Parse(await God($"think u([config(http_handler)]/CHARACTERS`CENSUS,{objid})"));
		return Keys(views.RootElement);
	}

	[Test]
	public async Task ADimensionStaffTurnOnArrangesTheCharactersPage()
	{
		var key = TestIsolationHelpers.GenerateUniqueName("cpv").ToLowerInvariant();
		key = key[..Math.Min(key.Length, 20)].Replace('-', '_');
		var attribute = $"CPV_{key}".ToUpperInvariant();
		try
		{
			await ApplyAsync("census");
			await ApplyAsync("census-profile");
			// Another test's store may still be waiting to be purged.
			var store = await God("think first(squish(iter(lsearch(all,name,Census Store),if(not(hasflag(%i0,GOING)),%i0))))");
			var players = new List<(string Ref, string Objid)>();
			foreach (var value in new[] { "Oz, \"the\" city", "oz, \"the\" city", "Camelot", "" })
			{
				var player = await Player("CpvP");
				if (value.Length > 0) await God($"&{attribute} #{player.DbRef.Number}={value}");
				players.Add(($"#{player.DbRef.Number}", await God($"think objid(#{player.DbRef.Number})")));
			}

			await God($"&DIM`{key} {store}=Test theme");
			await God($"&DIM`{key}`PATH {store}={attribute}");
			await God($"&DIM`{key}`ACCESS {store}=everyone");
			await Assert.That(Keys(await GetJsonAsync("http/characters/views"))).DoesNotContain(key);
			var refused = await WebAppFactoryArg.CreateHttpClient().GetAsync($"http/characters/view?key={key}");
			await Assert.That((int)refused.StatusCode).IsEqualTo(404);

			await God($"&DIM`{key}`PAGE {store}=1");
			await Assert.That(Keys(await GetJsonAsync("http/characters/views"))).Contains(key);

			// Values that differ only in case share a card, titled as one of them is written. A character with no value is on
			// the last card, whose key is empty.
			var cards = Cards(await GetJsonAsync($"http/characters/view?key={key}"));
			var oz = cards.Single(card => card.Key.Equals("Oz, \"the\" city", StringComparison.OrdinalIgnoreCase)).Value;
			await Assert.That(oz).IsEquivalentTo([players[0].Objid, players[1].Objid]);
			await Assert.That(cards["Camelot"]).IsEquivalentTo([players[2].Objid]);
			await Assert.That(cards["(not set)"]).Contains(players[3].Objid);

			// An attribute kept from mortals leaves the character among those with no value.
			await God($"@set {players[2].Ref}/{attribute}=mortal_dark");
			cards = Cards(await GetJsonAsync($"http/characters/view?key={key}"));
			await Assert.That(cards.ContainsKey("Camelot")).IsFalse();
			await Assert.That(cards["(not set)"]).Contains(players[2].Objid);
			await God($"@set {players[2].Ref}/{attribute}=!mortal_dark");

			// A value staff unlist has no card until they list it again.
			await God($"+census/unlist {key}=Camelot");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(Cards(await GetJsonAsync($"http/characters/view?key={key}")).ContainsKey("Camelot")).IsFalse();
			await God($"+census/list {key}=Camelot");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(Cards(await GetJsonAsync($"http/characters/view?key={key}"))["Camelot"]).IsEquivalentTo([players[2].Objid]);

			// A character the census's scope leaves out is on no card.
			var counted = await God($"think loc({store})");
			await God($"&DATA`CONFIG`SCOPE {counted}={key}!=camelot");
			cards = Cards(await GetJsonAsync($"http/characters/view?key={key}"));
			await Assert.That(cards.ContainsKey("Camelot")).IsFalse();
			await Assert.That(cards["(not set)"]).Contains(players[3].Objid).And.DoesNotContain(players[2].Objid);
			await God($"&DATA`CONFIG`SCOPE {counted}");

			// Values are tidied as +census tidies them.
			await God($"@fo me={{&{attribute} {players[2].Ref}=[space(2)]Star%tWars[space(3)]Two}}");
			await WebAppFactoryArg.QueueBarrierAsync();
			await Assert.That(Cards(await GetJsonAsync($"http/characters/view?key={key}")).ContainsKey("Star Wars Two")).IsTrue();

			// Staff-only dimensions are for staff.
			await God($"&DIM`{key}`ACCESS {store}=staff");
			await Assert.That(Keys(await GetJsonAsync("http/characters/views"))).DoesNotContain(key);
			await Assert.That(await ViewsFor(players[0].Objid)).DoesNotContain(key);
			await Assert.That(await ViewsFor("#1")).Contains(key);

			// Kinds that read as whoever runs them, and values that are not words, are never views.
			await God($"&DIM`{key}`ACCESS {store}=everyone");
			await God($"&DIM`{key}`KIND {store}=created");
			await Assert.That(await ViewsFor("#1")).DoesNotContain(key);
			await God($"&DIM`{key}`KIND {store}=attribute");
			await God($"&DIM`{key}`COMPARE {store}=number");
			await Assert.That(await ViewsFor("#1")).DoesNotContain(key);

			// Without the bridge the page has no views.
			(await WebAppFactoryArg.Services.UninstallWithBridgesAsync("census-profile")).Expect<Success>();
			await Assert.That(Keys(await GetJsonAsync("http/characters/views"))).IsEmpty();
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("census-profile");
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("census");
		}
	}
}
