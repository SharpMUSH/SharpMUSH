using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration.Scenes;

/// <summary>
/// Pose types: the <c>TYPE`&lt;KEY&gt;</c> JSON and <c>TYPE`&lt;KEY&gt;`FORMAT</c> softcode on the Scene Logger, what
/// the plugin reads from them, how they draw a line live and in recall, and a reader hiding one.
/// Not in parallel: the types are the game's, one set for every test.
/// </summary>
[NotInParallel]
public class ScenePoseTypeIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;

	private async Task<string> Eval(string expression) =>
		(await FunctionParser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	/// <summary>What God was told while <paramref name="command"/> ran. The recorder keys on the full objid.</summary>
	private async Task<string> God(string command)
	{
		var god = DBRef.Parse(await Eval("objid(#1)"));
		var before = Notifications.CountFor(god);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		return string.Join("\n", Notifications.For(god).Skip(before));
	}

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await Parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		return string.Join("\n", Notifications.For(player.DbRef).Skip(before));
	}

	private async Task<string> LoggerAsync()
	{
		var registry = (IPackageRegistryService)WebAppFactoryArg.Services.GetRequiredService<ISharpDatabase>();
		var logger = DBRef.Parse((await registry.GetPackageObjectsAsync("scene")).Single(o => o.Ref == "logger").Objid);
		await God($"@teleport {logger}=#2");
		return $"#{logger.Number}";
	}

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix, DBRef home)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Mediator, ConnectionService, prefix, home);
		await God($"@role/assign #{player.DbRef.Number}=approved");
		return player;
	}

	private async Task<DBRef> RoomAsync(string prefix)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		return await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName(prefix), god));
	}

	/// <summary>A type key no other test uses: letters and digits, lower case.</summary>
	private static string Key() => $"t{Guid.NewGuid():N}"[..12];

	[Test]
	public async Task The_shipped_types_are_read_by_the_plugin()
	{
		await LoggerAsync();
		var types = (await Eval("scenetype()")).Split(' ');
		await Assert.That(types.Take(3)).IsEquivalentTo(new[] { "ic", "ooc", "narration" });
		await Assert.That(await Eval("scenetype(ooc,presentation)")).IsEqualTo("band");
		await Assert.That(await Eval("scenetype(ooc,tone)")).IsEqualTo("secondary");
		await Assert.That(await Eval("scenetype(ooc,hidden)")).IsEqualTo("reading");
		await Assert.That(await Eval("scenetype(narration)")).IsEqualTo("Narration");
		await Assert.That(await Eval("scenetype(nosuchtype)")).IsEqualTo("#-1 NO SUCH POSE TYPE");
		await Assert.That(await Eval("scenetype(ic,colour)")).IsEqualTo("#-1 UNKNOWN TYPE FIELD");
	}

	[Test]
	public async Task Staff_add_a_type_whose_FORMAT_draws_it_per_reader_and_a_reader_hides_it()
	{
		var logger = await LoggerAsync();
		var room = await RoomAsync("TypeRoom");
		var staff = await PlayerAsync("TypStaff", room);
		var reader = await PlayerAsync("TypRead", room);
		await God($"@permission/allow #{staff.DbRef.Number}=layout.admin");
		var key = Key();
		var said = TestIsolationHelpers.GenerateUniqueName("Thought");
		try
		{
			await Assert.That(await As(reader, $"+scene/type/add {key}=Telepathy")).Contains("needs the layout.admin permission");
			await Assert.That(await As(staff, $"+scene/type/add {key}=Telepathy")).Contains($"Added pose type {key}.");
			await Assert.That(await As(staff, $"+scene/type/set {key}/presentation=bubble"))
				.Contains("presentation must be one of prose, band, message, aside, notice");
			await Assert.That(await Eval($"scenetype({key},presentation)")).IsEqualTo("prose")
				.Because("a refused value is not written");
			await As(staff, $"+scene/type/set {key}/presentation=message");
			await As(staff, $"+scene/type/set {key}/hidden=yes");
			await Assert.That(await Eval($"scenetype({key},presentation)")).IsEqualTo("message");
			await Assert.That(await Eval($"scenetype({key},hidden)")).IsEqualTo("reading playing");

			// The FORMAT is softcode on the WIZARD logger, so only someone who controls it writes one.
			await God($"&TYPE`{key.ToUpperInvariant()}`FORMAT {logger}=MIND to [name(%1)]: %2");

			await As(reader, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("TypeScene")}");
			var scene = await Eval($"scenefocus(#{reader.DbRef.Number})");
			await Eval($"sceneaddpose({scene},#{staff.DbRef.Number},,#{room.Number},{key},emit,,{said})");

			var hidden = await As(reader, "+scene/recall 1");
			await Assert.That(hidden).DoesNotContain(said).Because("the type starts hidden");
			await Assert.That(hidden).Contains($"1 line of {key} hidden.");

			await Assert.That(await As(reader, $"+scene/show {key}")).Contains("Telepathy lines show while reading and playing.");
			await Assert.That(await As(reader, "+scene/recall 1")).Contains($"MIND to {reader.Name}: {said}");
			await Assert.That(await As(staff, "+scene/types")).Contains("Telepathy");
			await Assert.That(await As(staff, $"+scene/type {key}")).Contains("Telepathy");
			foreach (var typed in new[] { "+scene/types", "+events/types", $"+scene/type {key}", $"+event/types {key}" })
			{
				var refused = await As(reader, typed);
				await Assert.That(refused).Contains("needs the layout.admin permission").Because(typed);
				await Assert.That(refused).DoesNotContain("Telepathy").Because(typed);
			}

			await Assert.That(await As(reader, "+scene/hide")).Contains(key).Because("a reader still learns which types there are to hide");
			await Assert.That(await As(reader, "+scene/hide nosuchtype")).Contains(key);

			await As(reader, $"+scene/hide {key}=playing");
			await Assert.That(await Eval($"get(#{reader.DbRef.Number}/SCENE`HIDE`PLAYING)")).IsEqualTo(key);
			await Assert.That(await Eval($"get(#{reader.DbRef.Number}/SCENE`HIDE`READING)")).IsEmpty();
			await Assert.That(await As(reader, "+scene/hide")).Contains($"While playing: {key} hidden.");

			await Assert.That(await As(staff, $"+scene/type/remove {key}")).Contains($"Removed pose type {key}.");
			await Assert.That(await Eval($"hasattr({logger},TYPE`{key})")).IsEqualTo("0")
				.Because("an empty TYPE attribute left behind is listed by @scene/types as one it could not read");
		}
		finally
		{
			await God($"@wipe {logger}/TYPE`{key.ToUpperInvariant()}`**");
			await God($"&TYPE`{key.ToUpperInvariant()} {logger}");
		}
		await Assert.That(await Eval($"scenetype({key})")).IsEqualTo("#-1 NO SUCH POSE TYPE");
		var removed = await As(reader, "+scene/recall 1");
		await Assert.That(removed).Contains(said).Because("a removed type draws as in character, though the reader hid it");
		await Assert.That(removed).DoesNotContain($"<{key.ToUpperInvariant()}>");
	}

	/// <summary>Nothing changes God's attributes but God, so the package's own write fails there and says so.</summary>
	[Test]
	public async Task Hiding_a_type_says_so_when_the_choice_cannot_be_saved()
	{
		await LoggerAsync();
		await Assert.That(await God("+scene/hide ooc")).Contains("Your choice could not be saved on your character.");
		await Assert.That(await Eval("get(#1/SCENE`HIDE`READING)")).DoesNotContain("ooc");
	}

	/// <summary>
	/// Out of character is left out of the log, which is for reading a scene, and kept in the recall, which is for
	/// playing in it. Each place keeps its own choice.
	/// </summary>
	[Test]
	public async Task OOC_starts_hidden_while_reading_and_shown_while_playing_each_its_own_choice()
	{
		await LoggerAsync();
		var room = await RoomAsync("OocRoom");
		var player = await PlayerAsync("OocPlay", room);
		var aside = TestIsolationHelpers.GenerateUniqueName("Brb");
		await As(player, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("OocScene")}");
		var scene = await Eval($"scenefocus(#{player.DbRef.Number})");
		await As(player, $"+scene/ooc {scene}={aside}");

		await Assert.That(await As(player, "+scene/recall 1")).Contains(aside).Because("someone playing sees OOC");
		var log = await As(player, $"+scene/log {scene}");
		await Assert.That(log).DoesNotContain(aside).Because("someone reading does not, until they show it");
		await Assert.That(log).Contains("1 line of ooc hidden. +scene/show <type>=reading shows them.");

		await Assert.That(await As(player, "+scene/show ooc=reading")).Contains("Out of character lines show while reading.");
		await Assert.That(await As(player, $"+scene/log {scene}")).Contains(aside);

		await Assert.That(await As(player, "+scene/hide ooc=playing")).Contains("Out of character lines are hidden while playing.");
		await Assert.That(await As(player, "+scene/recall 1")).DoesNotContain(aside);
		await Assert.That(await As(player, $"+scene/log {scene}")).Contains(aside).Because("reading keeps its own choice");
		await Assert.That(await As(player, "+scene/hide ooc=sideways")).Contains("Say where: =reading or =playing");
	}

	[Test]
	public async Task A_TYPE_attribute_that_does_not_read_is_left_out_and_named_by_scene_types()
	{
		var logger = await LoggerAsync();
		var key = Key();
		try
		{
			await God($"&TYPE`{key.ToUpperInvariant()} {logger}={{\"presentation\":\"nope\"}}");
			await Assert.That(await Eval("scenetype()")).DoesNotContain(key);
			await Assert.That(await Eval($"scenetype({key},check,json(object,presentation,json(string,nope)))"))
				.StartsWith("#-1 presentation must be one of");
			var listed = await God("@scene/types");
			await Assert.That(listed).Contains($"TYPE`{key.ToUpperInvariant()}");
			await Assert.That(listed).Contains("presentation must be one of");
		}
		finally
		{
			await God($"&TYPE`{key.ToUpperInvariant()} {logger}=");
		}
	}

	[Test]
	public async Task Narration_is_heard_live_through_its_type_and_recorded_as_narration()
	{
		await LoggerAsync();
		var room = await RoomAsync("NarRoom");
		var poser = await PlayerAsync("NarPoser", room);
		var witness = await PlayerAsync("NarWit", room);
		await As(poser, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("NarScene")}");
		var scene = await Eval($"scenefocus(#{poser.DbRef.Number})");
		var line = TestIsolationHelpers.GenerateUniqueName("Rain falls");

		var before = Notifications.CountFor(witness.DbRef);
		await As(poser, $"+scene/narrate {scene}={line}");

		var pose = await Eval($"last(sceneposes({scene}))");
		var heard = Notifications.For(witness.DbRef).Skip(before).Single(message => message.Contains(line, StringComparison.Ordinal)).Split('\n');
		await Assert.That(heard).Count().IsEqualTo(3).Because("narration is drawn between the pose's rule and its footer");
		await Assert.That(heard[0]).Contains($"pose {pose}").Because("the rule names the pose");
		await Assert.That(heard[1]).IsEqualTo(line);
		await Assert.That(heard[2]).Contains($"< Scene {scene} >").Because("the footer names the scene");
		await Assert.That(await Eval($"scenepose({scene},{pose},type)")).IsEqualTo("narration");
		await Assert.That(await Eval($"scenepose({scene},{pose},source)")).IsEqualTo("emit");
	}

	/// <summary>
	/// The rule is drawn for each hearer with the line, so a FORMAT that shows one hearer nothing sends them no rule
	/// either; the FORMAT is given the scene as %3.
	/// </summary>
	[Test]
	public async Task A_FORMAT_that_draws_nothing_for_a_hearer_sends_them_no_rule()
	{
		var logger = await LoggerAsync();
		var room = await RoomAsync("HushRoom");
		var poser = await PlayerAsync("HushPoser", room);
		var witness = await PlayerAsync("HushWit", room);
		await As(poser, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("HushScene")}");
		var scene = await Eval($"scenefocus(#{poser.DbRef.Number})");
		var line = TestIsolationHelpers.GenerateUniqueName("Fog");
		try
		{
			await God($"&TYPE`NARRATION`FORMAT {logger}=[if(strmatch(%1,#{witness.DbRef.Number}),,%2 in %3)]");
			var witnessBefore = Notifications.CountFor(witness.DbRef);
			var heard = await As(poser, $"+scene/narrate {scene}={line}");

			// NotifyService sends an empty message to no one; the recorder still sees the call. The scene's start is
			// announced to the room as it is made, and may land after witnessBefore was read.
			await Assert.That(Notifications.For(witness.DbRef).Skip(witnessBefore)
					.Where(message => message.Length > 0 && !message.Contains("started scene", StringComparison.Ordinal))).IsEmpty()
				.Because("the witness's FORMAT draws nothing, so neither the line nor its rule reaches them");
			await Assert.That(heard).Contains($"< Scene {scene} >").And.Contains($"{line} in {scene}");
		}
		finally
		{
			await God($"&TYPE`NARRATION`FORMAT {logger}=tone(secondary,%2)");
		}
		await Assert.That(await Eval($"get({logger}/TYPE`NARRATION`FORMAT)")).IsEqualTo("tone(secondary,%2)");
	}

	[Test]
	public async Task An_out_of_character_line_is_one_line_tagged_with_its_scene()
	{
		await LoggerAsync();
		var room = await RoomAsync("TagRoom");
		var poser = await PlayerAsync("TagPoser", room);
		var witness = await PlayerAsync("TagWit", room);
		await As(poser, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("TagScene")}");
		var scene = await Eval($"scenefocus(#{poser.DbRef.Number})");
		var words = TestIsolationHelpers.GenerateUniqueName("brb");

		var before = Notifications.CountFor(witness.DbRef);
		await As(poser, $"+scene/ooc {scene}={words}");

		await Assert.That(Notifications.For(witness.DbRef).Skip(before)).Contains($"<OOC · {scene}> {poser.Name}: {words}")
			.Because("a band type is drawn without a rule, tagged with the scene");
	}

	[Test]
	public async Task A_speakers_own_FORMAT_still_wins_over_the_type_for_a_captured_pose()
	{
		await LoggerAsync();
		var room = await RoomAsync("OwnRoom");
		var poser = await PlayerAsync("OwnPoser", room);
		var witness = await PlayerAsync("OwnWit", room);
		await As(poser, $"+scene/create {TestIsolationHelpers.GenerateUniqueName("OwnScene")}");
		await God($"&FORMAT`POSE #{poser.DbRef.Number}=OWNFMT %0");
		var words = TestIsolationHelpers.GenerateUniqueName("waves");

		var before = Notifications.CountFor(witness.DbRef);
		await As(poser, $"pose {words}");

		await Assert.That(Notifications.For(witness.DbRef).Skip(before)).Contains($"OWNFMT {words}");
		var scene = await Eval($"scenefocus(#{poser.DbRef.Number})");
		await Assert.That(await Eval($"scenepose({scene},[last(sceneposes({scene}))],content)"))
			.IsEqualTo($"{poser.Name} {words}").Because("the scene records the line, not what one hearer was shown");
	}
}
