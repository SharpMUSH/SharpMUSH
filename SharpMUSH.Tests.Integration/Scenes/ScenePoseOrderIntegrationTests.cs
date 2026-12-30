using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.Scenes;

/// <summary>
/// The pose order (<c>+pot</c> and its switches), everyone's last pose (<c>+scene/last</c>), the scenes two players
/// share (<c>+scene/with</c>), and a <c>+summary</c> that the order shows and the log never holds. Not in parallel: the Scene Logger
/// is moved to the master room.
/// </summary>
[NotInParallel]
public partial class ScenePoseOrderIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IPackageRegistryService Registry => WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;

	private sealed record Actor(string Name, DBRef DbRef, long Handle)
	{
		public string Ref => $"#{DbRef.Number}";
	}

	private async Task<string> Eval(string expression) =>
		(await WebAppFactoryArg.FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message.ToPlainText().Trim();

	/// <summary>What <paramref name="actor"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(Actor actor, string command)
	{
		await WebAppFactoryArg.QueueBarrierAsync();
		var before = Notifications.CountFor(actor.DbRef);
		await Parser.CommandParse(actor.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		var said = string.Join("\n", Notifications.For(actor.DbRef).Skip(before));
		TestDiagnostics.WriteLine($"{actor.Name}> {command}\n{said}\n");
		return said;
	}

	private async Task<string> RoomAsync() => await God($"@dig {TestIsolationHelpers.GenerateUniqueName("PotRoom")}");

	private async Task<Actor> PlayerAsync(string prefix, string room)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), ConnectionService, prefix, DBRef.Parse(room));
		await God($"@role/assign #{player.DbRef.Number}=approved");
		return new Actor(player.Name, player.DbRef, player.Handle);
	}

	private async Task PutLoggerInMasterRoomAsync() =>
		await God($"@teleport {(await Registry.GetPackageObjectsAsync("scene")).Single(o => o.Ref == "logger").Objid}=#2");

	/// <summary>A running scene <paramref name="owner"/> made, which <paramref name="others"/> joined.</summary>
	private async Task<string> SceneAsync(Actor owner, params Actor[] others)
	{
		await PutLoggerInMasterRoomAsync();
		await As(owner, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("PotScene")}");
		var scene = await Eval($"scenefocus({owner.Ref})");
		foreach (var other in others)
			await As(other, $"+scene/join {scene}");
		return scene;
	}

	private static string RowOf(string table, string name) => table.Split('\n').Single(line => line.Contains(name));

	private static int PlaceOf(string text, string part) =>
		text.IndexOf(part, StringComparison.Ordinal) is var at and >= 0
			? at
			: throw new InvalidOperationException($"'{part}' is not in:\n{text}");

	[Test]
	public async Task TheOldestPoseIsUpNextAndOthersInTheRoomComeLast()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("PotAnn", room);
		var bo = await PlayerAsync("PotBo", room);
		var cy = await PlayerAsync("PotCy", room);
		var dee = await PlayerAsync("PotDee", room);
		await SceneAsync(ann, bo, cy);
		await As(bo, ":waits.");
		await As(cy, ":nods.");
		await As(ann, ":sits.");

		var pot = await As(ann, "+pot");
		await Assert.That(RowOf(pot, bo.Name)).Contains("[next]").And.Contains("just now");
		await Assert.That(PlaceOf(pot, bo.Name)).IsLessThan(PlaceOf(pot, cy.Name));
		await Assert.That(PlaceOf(pot, cy.Name)).IsLessThan(PlaceOf(pot, ann.Name));
		await Assert.That(PlaceOf(pot, ann.Name)).IsLessThan(PlaceOf(pot, dee.Name));
		await Assert.That(RowOf(pot, dee.Name)).Contains("[not in scene]");
		await Assert.That(pot).Contains("3 in scene").And.DoesNotContain("#-1").And.DoesNotContain("Summary");

		// Someone who is not in the scene reads the order of the one running in the room.
		await Assert.That(await As(dee, "+pot/list")).Contains("Pose Tracker").And.Contains("[next]");

		// Out-of-character lines and deleted poses are not a turn.
		await As(bo, "+scene/ooc " + await Eval($"scenefocus({bo.Ref})") + "=back soon");
		await Assert.That(RowOf(await As(ann, "+pot"), bo.Name)).Contains("[next]");
		await As(cy, ":bows.");
		var bowed = await Eval($"last(sceneposes(scenefocus({cy.Ref}),{cy.Ref}))");
		await Assert.That(PlaceOf(await As(ann, "+pot"), cy.Name)).IsGreaterThan(PlaceOf(pot, bo.Name));
		await As(bo, ":looks up.");
		await As(cy, $"+scene/delete {bowed}");
		await Assert.That(RowOf(await As(ann, "+pot"), cy.Name)).Contains("[next]")
			.Because("with the bow deleted, the nod is their last pose and the oldest");

		// Leaving keeps them on the cast, out of the order.
		await As(cy, "+scene/leave");
		await Assert.That(RowOf(await As(ann, "+pot"), cy.Name)).Contains("[inactive]");
	}

	[Test]
	public async Task AnObserverIsOutOfTheOrderUntilTheyPose()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("ObsAnn", room);
		var bo = await PlayerAsync("ObsBo", room);
		var dee = await PlayerAsync("ObsDee", room);
		var scene = await SceneAsync(ann, bo);
		await As(ann, ":sits.");

		await Assert.That(await As(bo, "+pot/observe")).Contains($"You are observing scene {scene}.");
		var pot = await As(ann, "+pot");
		await Assert.That(RowOf(pot, bo.Name)).Contains("[observing]").And.Contains("not yet");
		await Assert.That(RowOf(pot, ann.Name)).Contains("[next]");

		await As(bo, ":speaks after all.");
		await Assert.That(RowOf(await As(ann, "+pot"), bo.Name)).DoesNotContain("observing");

		// Typing it again takes it back.
		await As(bo, "+pot/obs");
		await Assert.That(RowOf(await As(ann, "+pot"), bo.Name)).Contains("observing");
		await Assert.That(await As(bo, "+pot/observe")).Contains($"You are back in the pose order for scene {scene}.");
		await Assert.That(RowOf(await As(ann, "+pot"), bo.Name)).DoesNotContain("observing");

		await Assert.That(await As(dee, "+pot/observe")).Contains($"You are not in scene {scene}. +scene/join {scene} joins it.");
	}

	[Test]
	public async Task AGmPoseShowsWhoHasPosedSince()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("GmAnn", room);
		var bo = await PlayerAsync("GmBo", room);
		var dee = await PlayerAsync("GmDee", room);
		var scene = await SceneAsync(ann, bo);
		await As(ann, ":sits.");
		await As(bo, ":waits.");

		var heardBefore = Notifications.CountFor(bo.DbRef);
		await Assert.That(await As(ann, "+pot/gm")).Contains($"{ann.Name} marked a GM pose in scene {scene}.");
		await Assert.That(string.Join("\n", Notifications.For(bo.DbRef).Skip(heardBefore))).Contains("marked a GM pose");

		var pot = await As(ann, "+pot");
		await Assert.That(PlaceOf(pot, bo.Name)).IsLessThan(PlaceOf(pot, "GM pose"));
		await As(ann, ":answers.");
		pot = await As(ann, "+pot");
		await Assert.That(PlaceOf(pot, bo.Name)).IsLessThan(PlaceOf(pot, "GM pose"));
		await Assert.That(PlaceOf(pot, "GM pose")).IsLessThan(PlaceOf(pot, ann.Name));
		await Assert.That(pot).Contains("those above GM pose have not posed since");

		await Assert.That(await As(dee, "+pot/gm")).Contains($"You are not in scene {scene}.");
		await As(ann, "+scene/pause");
		await Assert.That(await As(ann, "+pot/gm")).Contains("not running");

		// The mark goes with the scene: the next mark anywhere clears those of scenes that have ended.
		await As(ann, "+scene/finish");
		var next = await SceneAsync(ann);
		await As(ann, "+pot/gm");
		var logger = (await Registry.GetPackageObjectsAsync("scene")).Single(o => o.Ref == "logger").Objid;
		await Assert.That(await Eval($"hasattr({logger}/DATA`GM`{next})")).IsEqualTo("1");
		await Assert.That(await Eval($"hasattr({logger}/DATA`GM`{scene})")).IsEqualTo("0");
	}

	[Test]
	public async Task ASwitchThatIsNotOneSaysWhichThereAre()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("SwAnn", room);
		await PutLoggerInMasterRoomAsync();
		await Assert.That(await As(ann, "+pot")).Contains("You are not in a scene, and none is running here.");
		await Assert.That(await As(ann, "+scene/last")).Contains("You are not in a scene, and none is running here.");
		await Assert.That(await As(ann, "+pot/bogus")).Contains("+pot has no /bogus switch. It has /brief, /gm, /list, and /observe.");
		await Assert.That(await As(ann, "+pot/*")).Contains("+pot has no /* switch.");
		await Assert.That(await As(ann, "+scene/last/x")).DoesNotContain("Huh?");
	}

	[Test]
	public async Task LastShowsEachPlayersLastPose()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("LaAnn", room);
		var bo = await PlayerAsync("LaBo", room);
		var cy = await PlayerAsync("LaCy", room);
		var dee = await PlayerAsync("LaDee", room);
		var scene = await SceneAsync(ann, bo, cy);
		await Assert.That(await As(ann, "+scene/last")).Contains($"Scene {scene} has no poses yet.");

		await As(bo, "+scene/as The Stranger, Hooded");
		await As(bo, "+scene/as The Stranger");
		await As(bo, ":enters early.");
		await As(ann, ":first line.");
		await As(bo, ":waits by the door.");
		await As(ann, ":second line.");

		var last = await As(dee, "+scene/last");
		await Assert.That(last).Contains("waits by the door.").And.Contains("second line.")
			.And.DoesNotContain("enters early").And.DoesNotContain("first line");
		await Assert.That(last.Split($"Scene {scene}")).Count().IsEqualTo(2).Because("the list names its scene once");
		await Assert.That(PlaceOf(last, "waits by the door.")).IsLessThan(PlaceOf(last, "second line."));
		await Assert.That(last.Split('\n').Single(line => line.Contains($"{bo.Name} (as The Stranger) · pose "))).Contains("just now")
			.Because("the rule over a pose names its player, the role they posed in and when");
		await Assert.That(last).DoesNotContain($"{ann.Name} (as");

		await Assert.That(await As(ann, "+scene/last the str")).Contains("waits by the door.").And.DoesNotContain("second line.");
		await Assert.That(await As(ann, "+scene/last stranger")).Contains("waits by the door.");
		await Assert.That(await As(ann, "+scene/la me")).Contains("second line.").And.DoesNotContain("waits by the door.");
		await Assert.That(await As(ann, $"+scene/last {cy.Name}")).Contains($"{cy.Name} has not posed in scene {scene} yet.");
		await Assert.That(await As(ann, $"+scene/last {dee.Name}")).Contains($"Nobody in scene {scene} is called {dee.Name}.");
		await Assert.That(await As(ann, "+scene/last La")).Contains("La could be ").And.Contains(ann.Name).And.Contains(cy.Name);
	}

	[Test]
	public async Task WithListsTheScenesTwoPlayersShare()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("WiAnn", room);
		var bo = await PlayerAsync("WiBo", room);
		var cy = await PlayerAsync("WiCy", room);
		var shared = await SceneAsync(ann, bo);
		await As(ann, "+scene/finish");
		var alone = await SceneAsync(ann);

		var list = await As(ann, $"+scene/with {bo.Name}");
		await Assert.That(list).Contains($"Scenes: you and {bo.Name}").And.Contains("1 scene");
		await Assert.That(IdCell().Matches(list).Select(m => m.Groups[1].Value)).Contains(shared).And.DoesNotContain(alone);
		await Assert.That(await As(cy, $"+scene/w {ann.Name} = {bo.Name}")).Contains($"Scenes: {ann.Name} and {bo.Name}").And.Contains("1 scene");
		await Assert.That(await As(cy, $"+scene/with {ann.Name}")).Contains("No scenes.");

		await Assert.That(await As(ann, "+scene/with")).Contains("+scene/with[/<page>] <name>[=<name>]");
		await Assert.That(await As(ann, "+scene/with NobodyAtAll")).Contains("No such player: NobodyAtAll");
		await Assert.That(await As(ann, $"+scene/with {bo.Name}=NobodyAtAll")).Contains("No such player: NobodyAtAll");
		await Assert.That(await As(ann, "+scene/with me")).Contains("Name someone else");
		await Assert.That(await As(ann, $"+scene/with/9 {bo.Name}")).Contains("There is one page - you asked for page 9.");
		await Assert.That(await As(ann, $"+scene/with/0 {bo.Name}")).Contains("+scene/with[/<page>]");

		// A second page repeats the names.
		for (var i = 0; i < 20; i++)
			await God($"think iter({ann.Ref} {bo.Ref},sceneaddmember(if(eq(inum(0),1),setr(made,scenecreate({room},{ann.Ref},Page {i})),%q<made>),%i0,participant))");
		await Assert.That(await As(ann, $"+scene/with {bo.Name}")).Contains($"+scene/with/2 {bo.Name}");
		await Assert.That(await As(ann, $"+scene/with/2 {bo.Name}")).Contains("page 2 of");

		await God($"@permission/deny {cy.Ref}=scene.view");
		await Assert.That(await As(cy, $"+scene/with {ann.Name}")).Contains("You need the scene.view permission.");
	}

	[Test]
	public async Task AListShowsWhatLimitsJoiningWhileASceneCanBeJoined()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("JoAnn", room);
		var bo = await PlayerAsync("JoBo", room);
		var scene = await SceneAsync(ann, bo);
		var list = $"+scene/with {bo.Name}";
		await Assert.That(await As(ann, list)).DoesNotContain("[open]").And.DoesNotContain("[invite]").And.DoesNotContain("[cap");
		await Assert.That(await As(ann, $"+scene {scene}")).Contains("[open]").Because("the scene's card names the policy");

		await As(ann, "+scene/limit 5");
		await As(ann, "+scene/policy invite-only");
		await Assert.That(await As(ann, list)).Contains("[invite]").And.Contains("[cap 5]");
		await Assert.That(await As(ann, $"+scene {scene}")).Contains("[invite] [cap 5]");

		await As(ann, "+scene/finish");
		await Assert.That(await As(ann, list)).DoesNotContain("[invite]").And.DoesNotContain("[cap")
			.Because("nobody can join a scene that has ended");
	}

	[Test]
	public async Task TheOrderShowsASummaryAndTheLogNeverHoldsIt()
	{
		var room = await RoomAsync();
		var ann = await PlayerAsync("SuAnn", room);
		var bo = await PlayerAsync("SuBo", room);
		var scene = await SceneAsync(ann, bo);
		await Assert.That(await As(ann, "+summary Too soon")).Contains($"You have not posed in scene {scene} yet, so +pot does not show your summary.");

		await As(ann, ":bars the door.");
		await As(bo, ":sighs.");
		const string text = "Won't let anyone leave, 100% sure; [not code] a=b, c";
		await As(ann, $"+summary Won't let anyone leave, 100\\% sure\\; \\[not code\\] a=b, c");
		await Assert.That(await Eval($"rest(get({ann.Ref}/SCENE`SUMMARY`{scene}))")).IsEqualTo(text);

		var pot = await As(bo, "+pot");
		await Assert.That(pot).Contains("Summary").And.Contains("Won't let");
		await Assert.That(await As(bo, "+pot/brief")).DoesNotContain("Summary").And.DoesNotContain("Won't let");

		// Nothing that reads the scene's poses has it.
		await Assert.That(await Eval($"scenepose({scene},last(sceneposes({scene},{ann.Ref})),summary)")).StartsWith("#-1");
		foreach (var read in new[] { "+scene/last", "+scene/recall", $"+scene/log {scene}" })
			await Assert.That(await As(bo, read)).Contains("bars the door.").And.DoesNotContain("Won't let").And.DoesNotContain("Summary");

		// A new one replaces it, and the next pose has none.
		await As(ann, "+summary Relents.");
		await Assert.That(await As(bo, "+pot")).Contains("Relents.").And.DoesNotContain("Won't let");
		await As(ann, ":steps aside.");
		await Assert.That(await As(bo, "+pot")).DoesNotContain("Relents.").And.DoesNotContain("Summary");

		// Finishing the scene removes what is left, by either form of the command.
		await As(ann, "+summary Waits.");
		await As(bo, "+summary Sits down.");
		await As(ann, "+scene/finish");
		await Assert.That(await Eval($"strlen(get({ann.Ref}/SCENE`SUMMARY`{scene})[get({bo.Ref}/SCENE`SUMMARY`{scene})])")).IsEqualTo("0");
		var second = await SceneAsync(ann, bo);
		await As(ann, ":returns.");
		await As(ann, "+summary Is back.");
		await Assert.That(await As(bo, "+pot")).Contains("Is back.");
		await As(ann, $"+scene/finish {second}");
		await Assert.That(await Eval($"strlen(get({ann.Ref}/SCENE`SUMMARY`{second}))")).IsEqualTo("0");
	}

	[GeneratedRegex(@"^\s*(\d+)\s", RegexOptions.Multiline)]
	private static partial Regex IdCell();
}
