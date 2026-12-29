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
/// The bundled groups-profile bridge: with the page setting on, the portal's Characters page can be shown by group, with the
/// groups and members a reader could see with <c>+group</c>. Not in parallel: <c>+group</c> is global.
/// </summary>
[NotInParallel]
public class GroupsProfileIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<string> God(string command)
	{
		var result = await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return result.Message.ToPlainText()?.Trim() ?? string.Empty;
	}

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

	/// <summary>The cards a reader gets, by key: what the slot's contribution answers them.</summary>
	private async Task<Dictionary<string, JsonElement>> CardsFor(string objid)
	{
		using var cards = JsonDocument.Parse(await God($"think u([config(http_handler)]/CHARACTERS`GROUPS`ENTRIES,group,{objid})"));
		return ByKey(cards.RootElement);
	}

	private static Dictionary<string, JsonElement> ByKey(JsonElement cards) =>
		cards.EnumerateArray().ToDictionary(card => card.GetProperty("key").GetString()!, card => card.Clone());

	private static string Members(JsonElement card) => string.Join(" ", card.GetProperty("members").EnumerateArray()
		.Select(member => $"{member[0].GetString()}={member[1].GetString()}"));

	[Test]
	public async Task GroupsArrangeTheCharactersPageOnceStaffTurnThemOn()
	{
		var fleet = $"f{Guid.NewGuid().ToString("N")[..10]}";
		var crew = $"c{Guid.NewGuid().ToString("N")[..10]}";
		try
		{
			await ApplyAsync("groups");
			await ApplyAsync("groups-profile");
			var leader = await Player("GpfLead");
			var member = await Player("GpfMember");
			var outsider = await Player("GpfOut");
			async Task<string> Objid(TestIsolationHelpers.TestPlayer player) => await God($"think objid(#{player.DbRef.Number})");
			var (leaderId, memberId, outsiderId) = (await Objid(leader), await Objid(member), await Objid(outsider));

			await God($"+group/create {fleet}={leader.Name}");
			await God($"+group/add {fleet}/{member.Name}");
			await God("&DATA`CONFIG`DESCRIPTIONS [first(squish(iter(lsearch(all,name,Groups),if(and(not(hasflag(%i0,GOING)),hasattr(%i0,FUN`GROUP`ALL)),%i0))))]=group");
			await God($"+group/set {fleet}/description=Ships, \"sails\" and sea.");
			await God($"+group/set {fleet}/category=Military");
			await God($"+group/subgroup {fleet}={crew}");

			var views = await GetJsonAsync("http/characters/views");
			await Assert.That(views.GetRawText()).DoesNotContain("\"group\"");
			var off = await WebAppFactoryArg.CreateHttpClient().GetAsync("http/characters/view?key=group");
			await Assert.That((int)off.StatusCode).IsEqualTo(404);

			await God("&DATA`CONFIG`PAGE [first(squish(iter(lsearch(all,name,Groups),if(and(not(hasflag(%i0,GOING)),hasattr(%i0,FUN`GROUP`ALL)),%i0))))]=1");
			views = await GetJsonAsync("http/characters/views");
			await Assert.That(views.GetRawText()).Contains("\"key\":\"group\"").And.Contains("\"note\":\"Rank\"");

			var cards = ByKey(await GetJsonAsync("http/characters/view?key=group"));
			var card = cards[fleet];
			await Assert.That(Members(card)).IsEqualTo($"{leaderId}=Leader {memberId}=Member");
			await Assert.That(card.GetProperty("label").GetString()).IsEqualTo(fleet);
			await Assert.That(card.GetProperty("heading").GetString()).IsEqualTo("Military");
			await Assert.That(card.GetProperty("text").GetString()).IsEqualTo("Ships, \"sails\" and sea.");
			await Assert.That(cards[crew].GetProperty("parent").GetString()).IsEqualTo(fleet);

			// The card names the group's wiki page; the portal asks the wiki what this reader may see of it.
			await God($"@wiki/create {fleet} Page=Ships and sails.");
			await God($"+group/set {fleet}/wiki={fleet} Page");
			await Assert.That(ByKey(await GetJsonAsync("http/characters/view?key=group"))[fleet].GetProperty("page").GetString())
				.IsEqualTo($"{fleet} Page");
			// While descriptions are kept on the wiki, the page is the description.
			await God("&DATA`CONFIG`DESCRIPTIONS [first(squish(iter(lsearch(all,name,Groups),if(and(not(hasflag(%i0,GOING)),hasattr(%i0,FUN`GROUP`ALL)),%i0))))]=wiki");
			await Assert.That(ByKey(await GetJsonAsync("http/characters/view?key=group"))[fleet].GetProperty("text").GetString()).IsEmpty();
			// Not even its name reaches a reader who can't read it.
			await God($"@wiki/member {fleet} Page=#{leader.DbRef.Number}/lead");
			await Assert.That(ByKey(await GetJsonAsync("http/characters/view?key=group"))[fleet].GetProperty("page").GetString()).IsEmpty();

			// A private group's members show only to its members and group staff.
			await God($"+group/set {fleet}/private=yes");
			cards = ByKey(await GetJsonAsync("http/characters/view?key=group"));
			await Assert.That(cards[fleet].GetProperty("members").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That((await CardsFor(outsiderId))[fleet].GetProperty("members").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(Members((await CardsFor(memberId))[fleet])).Contains(leaderId);

			// A hidden group, and the groups in it, have a card only for those who see them with +group.
			await God($"+group/set {fleet}/hidden=yes");
			await Assert.That(ByKey(await GetJsonAsync("http/characters/view?key=group")).Keys).DoesNotContain(fleet).And.DoesNotContain(crew);
			await Assert.That((await CardsFor(outsiderId)).Keys).DoesNotContain(fleet);
			await Assert.That((await CardsFor(memberId)).Keys).Contains(fleet);
			await Assert.That((await CardsFor("#1")).Keys).Contains(fleet).And.Contains(crew);
		}
		finally
		{
			await God($"+group/delete {crew}=yes");
			await God($"+group/delete {fleet}=yes");
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("groups-profile");
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("groups");
		}
	}
}
