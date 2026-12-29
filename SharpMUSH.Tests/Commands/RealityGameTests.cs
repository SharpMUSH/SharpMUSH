using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>A host on the production notification pipeline, on a world of its own.</summary>
public class RealityGameServerFactory : ServerWebAppFactory
{
	/// <summary>
	/// The tests on this host switch reality on, or rewrite its configuration, for the host's whole world.
	/// They take turns with each other under this key; no other test sees that world.
	/// </summary>
	public const string WorldKey = nameof(RealityGameServerFactory);

	protected override bool UseRealNotifications => true;
	protected override bool UsesOwnWorld => true;
}

// The tests switch reality on, or rewrite its configuration, for their host's whole world, so they
// take turns under RealityGameServerFactory.WorldKey.
public class RealityGameTests
{
	[ClassDataSource<RealityGameServerFactory>(Shared = SharedType.PerTestSession)]
	public required RealityGameServerFactory Factory { get; init; }
	private T Get<T>() where T : notnull => Factory.Services.GetRequiredService<T>();

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(true, true)]
	public async Task NestedMovementNoticesRespectContainerAndLocationPerception(bool containerVisible, bool destinationVisible)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var actor = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var origin = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("vehicle origin", actor)))).Expect<SharpRoom>();
		var destination = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("vehicle destination", actor)))).Expect<SharpRoom>();
		var vehicle = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("reality vehicle", origin, actor, origin)))).Expect<SharpThing>();
		var occupant = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("vehicle occupant", vehicle, actor, origin)))).Expect<SharpThing>();
		try
		{
			await policy.SaveObjectAsync(vehicle.Object.Id!, ObjectReality.Default(vehicle.Object.DBRef) with
			{ Receive = ["normal", "ghost"], Transmit = [containerVisible ? "normal" : "ghost"] }, default);
			await policy.SaveObjectAsync(destination.Object.Id!, ObjectReality.Default(destination.Object.DBRef) with
			{ Transmit = [destinationVisible ? "normal" : "ghost"] }, default);
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(occupant.Object.Key, output))
			{
				var moved = await Get<IMoveService>().EnterRoom(Factory.CommandParser.FromState(ParserState.RootFor(actor.Object.DBRef)),
					vehicle, destination, noMoveMsgs: false, actor.Object.DBRef, "move");
				await Assert.That(moved.Value).IsTypeOf<Success>();
			}
			await Assert.That(output.Body.ToString().Contains("You sense that you have moved")).IsEqualTo(containerVisible);
			await Assert.That(output.Body.ToString().Contains(destination.Object.Name)).IsEqualTo(containerVisible && destinationVisible);
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false)]
	[Arguments(true)]
	public async Task SpoofedRoomEmitUsesTheEffectiveSendersReality(bool sourceVisible)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var executor = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await executor.Location.WithCancellation(default);
		var sender = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("spoof reality source", home, executor, home)))).Expect<SharpThing>();
		var recipient = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("spoof reality receiver", home, executor, home)))).Expect<SharpThing>();
		try
		{
			await policy.SaveObjectAsync(recipient.Object.Id!, ObjectReality.Default(recipient.Object.DBRef) with { Receive = ["ghost"] }, default);
			await policy.SaveObjectAsync(sender.Object.Id!, ObjectReality.Default(sender.Object.DBRef) with { Transmit = [sourceVisible ? "ghost" : "normal"] }, default);
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(recipient.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(executor.Object.DBRef) with { Enactor = sender.Object.DBRef })
					.CommandListParse(MarkupText.Plain("@emit/spoof reality-spoof-message"));
			await Assert.That(output.Body.ToString().Contains("reality-spoof-message")).IsEqualTo(sourceVisible);
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false)]
	[Arguments(true)]
	public async Task MovementAnnouncementsDoNotRevealAnUnperceivedMover(bool arriving)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var actor = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var origin = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("reality origin", actor)))).Expect<SharpRoom>();
		var destination = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("reality destination", actor)))).Expect<SharpRoom>();
		var mover = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("hidden mover", origin, actor, origin)))).Expect<SharpThing>();
		var observer = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("reality observer", arriving ? destination : origin, actor, origin)))).Expect<SharpThing>();
		try
		{
			await policy.SaveObjectAsync(observer.Object.Id!, ObjectReality.Default(observer.Object.DBRef) with { Receive = ["ghost"] }, default);
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(observer.Object.Key, output))
			{
				var moved = await Get<IMoveService>().EnterRoom(Factory.CommandParser.FromState(ParserState.RootFor(actor.Object.DBRef)),
					mover, destination, noMoveMsgs: false, actor.Object.DBRef, "move");
				await Assert.That(moved.Value).IsTypeOf<Success>();
			}
			await Assert.That(output.Body.ToString()).IsEmpty();
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false)]
	[Arguments(true)]
	public async Task FollowingNotificationsDoNotRevealAnUnperceivedActor(bool dismiss)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var actor = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await actor.Location.WithCancellation(default);
		var target = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("reality follower", home, actor, home)))).Expect<SharpThing>();
		try
		{
			await policy.SaveConfigurationAsync(new(1, false, ["normal", "ghost"]), default);
			if (dismiss)
				await Factory.CommandParser.FromState(ParserState.RootFor(target.Object.DBRef)).CommandListParse(MarkupText.Plain($"follow {actor.Object.DBRef}"));
			await policy.SaveObjectAsync(target.Object.Id!, ObjectReality.Default(target.Object.DBRef) with { Receive = ["ghost"] }, default);
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(target.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(actor.Object.DBRef)).CommandListParse(
					MarkupText.Plain($"{(dismiss ? "dismiss" : "follow")} {target.Object.DBRef}"));
			await Assert.That(output.Body.ToString()).IsEmpty();
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task TelCannotMoveAnObjectIntoAnUnperceivedDestination()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var originalProfile = (await policy.ReadObjectAsync(player.Object.DBRef))!;
		var home = await player.Location.WithCancellation(default);
		var destination = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("tel ghost room", player)))).Expect<SharpRoom>();
		var item = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("tel normal item", home, player, home)))).Expect<SharpThing>();
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			await policy.SaveObjectAsync(player.Object.Id!, originalProfile with { Receive = ["normal", "ghost"] }, default);
			await policy.SaveObjectAsync(destination.Object.Id!, ObjectReality.Default(destination.Object.DBRef) with { Transmit = ["ghost"] }, default);
			await Factory.FunctionParser.FromState(ParserState.RootFor(player.Object.DBRef)).FunctionParse(
				MarkupText.Plain($"tel({item.Object.DBRef},{destination.Object.DBRef})"));
			var current = (await objects.GetObjectNodeAsync(item.Object.DBRef)).Expect<SharpThing>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(home.Object().DBRef);
		}
		finally
		{
			await policy.SaveObjectAsync(player.Object.Id!, originalProfile, default);
			await policy.SaveConfigurationAsync(original, default);
		}
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	[Arguments(true, true)]
	public async Task PageTargetResolutionUsesTheRecipientsReceivingDirection(bool byName, bool overrideLock)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await player.Location.WithCancellation(default);
		var name = "RealityPager" + Guid.NewGuid().ToString("N")[..12];
		var target = (await objects.GetObjectNodeAsync(await mediator.Send(new CreatePlayerCommand(name, "TestPassword123!", home.Object().DBRef, home.Object().DBRef, 10)))).Expect<SharpPlayer>();
		// PennMUSH do_page (src/speech.c:927) refuses a recipient who holds no connection at all, so
		// the reality direction under test only gets a say once the target is logged in.
		var connections = Get<IConnectionService>();
		var handle = await TestIsolationHelpers.ConnectTestHandleAsync(connections, target.Object.DBRef);
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			await policy.SaveObjectAsync(target.Object.Id!, ObjectReality.Default(target.Object.DBRef) with { Transmit = ["ghost"] }, default);
			if (overrideLock) await mediator.Send(new SetLockCommand(target.Object, "Interact", "#FALSE", player));
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(target.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(
					MarkupText.Plain($"page{(overrideLock ? "/override" : "")} {(byName ? "*" + name : target.Object.DBRef.ToString())}=directional-page-message"));
			await Assert.That(output.Body.ToString()).Contains("directional-page-message");
		}
		finally
		{
			await connections.Disconnect(handle);
			await policy.SaveConfigurationAsync(original, default);
		}
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false)]
	[Arguments(true)]
	public async Task GiveLocatesRecipientsInTheGiversReceivingDirection(bool byName)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await player.Location.WithCancellation(default);
		var name = "RealityReceiver" + Guid.NewGuid().ToString("N")[..12];
		var target = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(name, home, player, home)))).Expect<SharpThing>();
		var item = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("reality gift", player, player, home)))).Expect<SharpThing>();
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			await policy.SaveObjectAsync(target.Object.Id!, ObjectReality.Default(target.Object.DBRef) with { Receive = ["ghost"] }, default);
			await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(
				MarkupText.Plain($"give {(byName ? name : target.Object.DBRef.ToString())}={item.Object.DBRef}"));
			var current = (await objects.GetObjectNodeAsync(item.Object.DBRef)).Expect<SharpThing>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(target.Object.DBRef);
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task HiddenCandidatesDoNotMatchOrMakeVisibleNamesAmbiguous()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var originalConfiguration = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var originalLocation = await player.Location.WithCancellation(default);
		var roomRef = await mediator.Send(new CreateRoomCommand("reality room", player));
		var room = (await objects.GetObjectNodeAsync(roomRef)).Expect<SharpRoom>();
		var name = "reality-twin-" + Guid.NewGuid().ToString("N");
		var visible = await mediator.Send(new CreateThingCommand(name, room, player, room));
		var hidden = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(name, room, player, room)))).Expect<AnySharpObject>();
		await policy.SaveObjectAsync(hidden.Object().Id!, ObjectReality.Default(hidden.Object().DBRef) with { Transmit = ["ghost"] }, default);
		await mediator.Send(new MoveObjectCommand(player, room, originalLocation.Object().DBRef));
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var parser = Factory.FunctionParserFor(player.Object.DBRef);
			var matched = await parser.EvaluateAsync(MarkupText.Plain($"locate(%#,{name},n)"));
			await Assert.That(matched.ToPlainText()).IsEqualTo($"#{visible.Number}");
			var direct = await parser.EvaluateAsync(MarkupText.Plain($"locate(%#,{hidden.Object().DBRef},a)"));
			await Assert.That(direct.ToPlainText()).StartsWith("#-");
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(player.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain($"look {room.Object.DBRef}"));
			await Assert.That(output.Body.ToString().Split(name).Length - 1).IsEqualTo(1);
			await policy.SaveObjectAsync(room.Object.Id!, ObjectReality.Default(room.Object.DBRef) with { Transmit = ["ghost"] }, default);
			// enter_room now owns the reality gate: an unperceivable destination refuses the move
			// rather than being reported by a separate predicate.
			var blocked = await Get<IMoveService>().EnterRoom(
				Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)),
				player, room, noMoveMsgs: true, player.Object.DBRef, "move");
			await Assert.That(blocked.Value).IsTypeOf<Error<string>>();
		}
		finally
		{
			await policy.SaveConfigurationAsync(originalConfiguration, default);
			await mediator.Send(new MoveObjectCommand(player, originalLocation, room.Object.DBRef));
		}
	}
	/// <summary>A command object that perceives only the ordinary world still answers a ghost, and finds no other ghost.</summary>
	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task AnObjectFindsWhoeverSetItsCodeOffInAnyReality()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var god = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var room = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("ghost room", god)))).Expect<SharpRoom>();
		async Task<SharpThing> Thing(string name, params string[] layers)
		{
			var thing = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(name, room, god, room)))).Expect<SharpThing>();
			await policy.SaveObjectAsync(thing.Object.Id!, ObjectReality.Default(thing.Object.DBRef) with { Receive = ["normal", "ghost"], Transmit = layers }, default);
			return thing;
		}

		var commands = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("commands", room, god, room)))).Expect<SharpThing>();
		var ghost = await Thing("ghost", "ghost");
		var another = await Thing("another ghost", "ghost");
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var parser = Factory.FunctionParser.FromState(ParserState.RootFor(commands.Object.DBRef) with { Enactor = ghost.Object.DBRef });

			var said = await parser.EvaluateAsync(MarkupText.Plain($"[name(%#)]/[locate(%!,{another.Object.DBRef},a)]/[locate(%!,ghost,n)]"));

			await Assert.That(said.ToPlainText()).IsEqualTo("ghost/#-1 NO MATCH/#-1 NO MATCH").Because("only by its reference, which its code already has as %#");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	/// <summary>The message <c>@reality</c> shows <paramref name="player"/>.</summary>
	private async Task<string> RealityMessage(SharpPlayer player, string operation, string target)
	{
		var actor = await Get<IAdministrativeCapabilityService>().GetGameActorAsync(player.Object.DBRef);
		return (await Get<RealityAdministration>().ExecuteAsync(actor!, operation, target, "")).Expect<string>();
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task GameAdministrationUsesLinkedPlayerCapability()
	{
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await Get<IObjectStore>().GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var parser = Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef));
		var name = "layer_" + Guid.NewGuid().ToString("N")[..12];
		try
		{
			var added = await parser.CommandListParse(MarkupText.Plain($"@reality/add {name}"));
			await Assert.That(added!.Message.ToPlainText()).IsEqualTo("");
			var listed = await parser.CommandListParse(MarkupText.Plain("@reality/list"));
			await Assert.That(listed!.Message.ToPlainText()).Contains(name);
			var inspected = await parser.CommandListParse(MarkupText.Plain($"@reality/inspect {player.Object.DBRef}"));
			await Assert.That(inspected!.Message.ToPlainText()).IsEqualTo(player.Object.DBRef.ToString());
			await Assert.That(await RealityMessage(player, "inspect", player.Object.DBRef.ToString())).Contains("RX: normal");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task RxDescNamesEachLayersDescriptionAttribute()
	{
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var god = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await god.Location.WithCancellation(default);
		var thing = (await mediator.Send(new CreateThingCommand("rxdesc thing", home, god, home))).ToString();
		var mortal = await mediator.Send(new CreatePlayerCommand($"Rx{Guid.NewGuid():N}"[..20], "password", new DBRef(0), new DBRef(0), 100));
		var asGod = Factory.CommandParser.FromState(ParserState.RootFor(god.Object.DBRef));
		var asMortal = Factory.CommandParser.FromState(ParserState.RootFor(mortal));
		async Task<string> Eval(IMUSHCodeParser parser, string code) => (await parser.EvaluateAsync(MarkupText.Plain(code))).ToPlainText();
		try
		{
			await policy.SaveConfigurationAsync(new(1, false, ["normal", "ghost", "dream"], new() { ["special"] = "ghost" })
			{ Descriptions = new() { ["ghost"] = "SPECIAL" } }, default);
			await asGod.CommandListParse(MarkupText.Plain($"@rxlevel {thing}=ghost dream"));

			await Assert.That(await Eval(asGod, $"rxdesc({thing})")).IsEqualTo("DESCRIBE SPECIAL DESCRIBE");
			await Assert.That(await Eval(asGod, "rxdesc(desc,spec)")).IsEqualTo("SPECIAL");
			await Assert.That(await Eval(asGod, "rxdesc(adesc,ghost)")).IsEqualTo("SPECIAL_ADESC");
			await Assert.That(await Eval(asGod, "rxdesc(adesc,normal)")).IsEqualTo("ADESCRIBE");
			await Assert.That(await Eval(asGod, "rxdesc(value,dream)")).IsEqualTo("4");
			await Assert.That(await Eval(asGod, "rxdesc(hex,gh)")).IsEqualTo("0x00000002");
			await Assert.That(await Eval(asGod, "rxdesc(desc,nowhere)")).IsEqualTo("#-1");
			await Assert.That(await Eval(asGod, "rxdesc(value,)")).IsEqualTo("0");
			await Assert.That(await Eval(asGod, "rxdesc(size,normal)")).IsEqualTo("#-1 UNRECOGNIZED SUBARG 'size' FOR FUNCTION RXDESC");

			// Someone who is not staff asks only about the layers they receive, and only about what they control.
			await Assert.That(await Eval(asMortal, "rxdesc(desc,normal)")).IsEqualTo("DESCRIBE");
			await Assert.That(await Eval(asMortal, "rxdesc(desc,ghost)")).IsEqualTo("#-1");
			await Assert.That(await Eval(asMortal, "rxdesc(hex,ghost)")).IsEqualTo("0x00000000");
			await Assert.That(await Eval(asMortal, $"rxdesc({thing})")).StartsWith("#-1");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task RealityLevelsSetAndReadLayersByNameOrAlias()
	{
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await player.Location.WithCancellation(default);
		var thing = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("reality level thing", home, player, home)))).Expect<SharpThing>();
		var target = thing.Object.DBRef.ToString();
		var parser = Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef));
		async Task<string> Eval(string code) => (await parser.EvaluateAsync(MarkupText.Plain(code))).ToPlainText();
		try
		{
			await policy.SaveConfigurationAsync(new(1, false, ["normal", "ghost"], new() { ["spirit"] = "ghost" }), default);
			await Assert.That((await parser.CommandListParse(MarkupText.Plain("@reality/list")))!.Message.ToPlainText()).IsEqualTo("normal ghost");
			await Assert.That(await RealityMessage(player, "list", "")).EndsWith("Aliases: spirit=ghost");

			await parser.CommandListParse(MarkupText.Plain($"@rxlevel {target}=spirit"));
			await parser.CommandListParse(MarkupText.Plain($"@txlevel {target}=!normal ghost"));
			await Assert.That(await Eval($"rxlevel({target})")).IsEqualTo("normal ghost");
			await Assert.That(await Eval($"txlevel({target})")).IsEqualTo("ghost");
			await Assert.That(await Eval($"hasrxlevel({target},Spirit)")).IsEqualTo("1");
			await Assert.That(await Eval($"hastxlevel({target},normal)")).IsEqualTo("0");
			await Assert.That(await Eval($"hasrxlevel({target},nowhere)")).IsEqualTo("#-1 NO SUCH LEVEL");
			await Assert.That(await Eval("listrlevels()")).IsEqualTo("normal ghost");
			await Assert.That(await Eval($"cansee(%#,{target})")).IsEqualTo("0");
			await Assert.That(await Eval($"cansee({target},%#)")).IsEqualTo("1");

			await Assert.That(await Eval($"rxlevel({target},!ghost)")).IsEqualTo("");
			await Assert.That(await Eval($"rxlevel({target})")).IsEqualTo("normal");
			await parser.CommandListParse(MarkupText.Plain($"@rxlevel/reset {target}=ghost"));
			await Assert.That(await Eval($"rxlevel({target})")).IsEqualTo("ghost");
			await Assert.That(await Eval($"txlevel({target},nowhere)")).StartsWith("#-1");

			// A layer taken out of the configuration no longer lets anything see anything.
			var other = (await mediator.Send(new CreateThingCommand("reality level other", home, player, home))).ToString();
			await parser.CommandListParse(MarkupText.Plain($"@txlevel {other}=ghost"));
			await Assert.That(await Eval($"cansee({target},{other})")).IsEqualTo("1");
			await policy.SaveConfigurationAsync(new(1, false, ["normal"], []), default);
			await Assert.That(await Eval($"cansee({target},{other})")).IsEqualTo("0");
			await policy.SaveConfigurationAsync(new(1, false, ["normal", "ghost"], new() { ["spirit"] = "ghost" }), default);

			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"], new() { ["spirit"] = "ghost" }), default);
			await Assert.That(await Eval($"chkreality(%#,{target})")).IsEqualTo("0");
			await parser.CommandListParse(MarkupText.Plain($"@leveldefault {target}"));
			await Assert.That(await Eval($"txlevel({target})")).IsEqualTo("normal");
			await Assert.That(await Eval($"chkreality(%#,{target})")).IsEqualTo("1");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LayerDescriptionFallsBackUnlessItCanExecute(bool executable)
	{
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var owner = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var roomRef = await mediator.Send(new CreateRoomCommand("layer execution permissions", owner));
		var room = (await objects.GetObjectNodeAsync(roomRef)).Expect<AnySharpObject>();
		await mediator.Send(new SetObjectFlagCommand(room, (await mediator.Send(new GetObjectFlagQuery("WIZARD")))!));
		var viewerRef = await mediator.Send(new CreatePlayerCommand($"LayerViewer{Guid.NewGuid():N}", "testpass", roomRef, roomRef, 20));
		var viewer = (await objects.GetObjectNodeAsync(viewerRef)).Expect<SharpPlayer>();
		await mediator.Send(new SetAttributeCommand(roomRef, ["DESCRIBE"], MarkupText.Plain("ordinary-description"), owner));
		await mediator.Send(new SetAttributeCommand(roomRef, ["LAYERDESC"], MarkupText.Plain("custom-description-[add(1,2)]"), owner));
		var store = Get<IAttributeStore>();
		var attribute = await store.GetAttributeAsync(roomRef, ["LAYERDESC"]).LastAsync();
		await mediator.Send(new SetAttributeFlagCommand(roomRef, attribute, (await store.GetAttributeFlagAsync("VISUAL"))!));
		if (executable)
			await mediator.Send(new SetAttributeFlagCommand(roomRef, attribute, (await store.GetAttributeFlagAsync("PUBLIC"))!));
		await policy.SaveObjectAsync(room.Object().Id!, ObjectReality.Default(roomRef) with
		{ Descriptions = new() { ["normal"] = "LAYERDESC" } }, default);
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal"]), default);
			var attributes = Get<IAttributeService>();
			await Assert.That((await attributes.GetAttributeAsync(viewer, room, "LAYERDESC", IAttributeService.AttributeMode.Read, true)).IsAttribute).IsTrue();
			await Assert.That((await attributes.GetAttributeAsync(viewer, room, "LAYERDESC", IAttributeService.AttributeMode.Execute, true)).IsAttribute).IsEqualTo(executable);
			var response = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(viewer.Object.Key, response))
				await Factory.CommandParser.FromState(ParserState.RootFor(viewerRef)).CommandListParse(MarkupText.Plain("look"));
			await Assert.That(response.Body.ToString()).Contains(executable ? "custom-description-3" : "ordinary-description");
			await Assert.That(response.Body.ToString()).DoesNotContain(executable ? "ordinary-description" : "custom-description");
			// The World map describes the room from the same attribute.
			await Assert.That(await Get<ILookService>().RoomDescriptionAttributeAsync(viewer, room))
				.IsEqualTo(executable ? "LAYERDESC" : "DESCRIBE");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task LayerDescriptionUsesNormalAttributeReadAndEvaluation()
	{
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await Get<IObjectStore>().GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var roomRef = await Get<IMediator>().Send(new CreateRoomCommand("layer description", player));
		var room = (await Get<IObjectStore>().GetObjectNodeAsync(roomRef)).Expect<AnySharpObject>();
		await Get<IMediator>().Send(new SetAttributeCommand(room.Object().DBRef, ["LAYERDESC"], MarkupText.Plain("layer-secret-[add(1,2)]"), player));
		await policy.SaveObjectAsync(room.Object().Id!, ObjectReality.Default(room.Object().DBRef) with
		{ Descriptions = new() { ["normal"] = "LAYERDESC" } }, default);
		async Task<string> Look()
		{
			var response = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(player.Object.Key, response))
				await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain($"look {room.Object().DBRef}"));
			return response.Body.ToString();
		}
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal"]), default);
			await Assert.That(await Look()).Contains("layer-secret-3");
			var attribute = await Get<IAttributeStore>().GetAttributeAsync(room.Object().DBRef, ["LAYERDESC"]).LastAsync();
			var flag = await Get<IAttributeStore>().GetAttributeFlagAsync("INTERNAL");
			await Get<IMediator>().Send(new SetAttributeFlagCommand(room.Object().DBRef, attribute, flag!));
			await Assert.That(await Look()).DoesNotContain("layer-secret");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ExitAdmissionHonorsRealityAndBasicLocks(bool hiddenDestination)
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var originalLocation = await player.Location.WithCancellation(default);
		var start = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("reality start", player)))).Expect<SharpRoom>();
		var destination = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("reality destination", player)))).Expect<SharpRoom>();
		var exit = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateExitCommand("way", [], start, player)))).Expect<SharpExit>();
		await mediator.Send(new LinkExitCommand(exit, destination));
		if (hiddenDestination) await policy.SaveObjectAsync(destination.Object.Id!, ObjectReality.Default(destination.Object.DBRef) with { Transmit = ["ghost"] }, default);
		else await mediator.Send(new SetLockCommand(exit.Object, "Basic", "#FALSE", player));
		await mediator.Send(new MoveObjectCommand(player, start, originalLocation.Object().DBRef));
		try
		{
			await policy.SaveConfigurationAsync(new(1, hiddenDestination, ["normal", "ghost"]), default);
			await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain("goto way"));
			var current = (await objects.GetObjectNodeAsync(player.Object.DBRef)).Expect<SharpPlayer>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(start.Object.DBRef);
		}
		finally
		{
			await policy.SaveConfigurationAsync(original, default);
			await mediator.Send(new MoveObjectCommand(player, originalLocation, start.Object.DBRef));
		}
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task EmptyDoesNotDiscoverOrMoveHiddenContents()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var home = await player.Location.WithCancellation(default);
		var bagName = "reality-bag-" + Guid.NewGuid().ToString("N");
		var bag = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(bagName, player, player, home)))).Expect<SharpThing>();
		var hidden = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("hidden item", bag, player, home)))).Expect<SharpThing>();
		await policy.SaveObjectAsync(hidden.Object.Id!, ObjectReality.Default(hidden.Object.DBRef) with { Transmit = ["ghost"] }, default);
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(player.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain($"empty {bagName}"));
			var current = (await objects.GetObjectNodeAsync(hidden.Object.DBRef)).Expect<SharpThing>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(bag.Object.DBRef);
			// do_empty always prints the tally and has no "already empty" form (move.c:906-911), so a
			// bag whose only item is hidden reports removing none of them.
			await Assert.That(output.Body.ToString()).Contains($"You remove 0 objects from {bagName}");
		}
		finally { await policy.SaveConfigurationAsync(original, default); }
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task DropToDoesNotRevealDestinationOnlyTheObjectCanPerceive()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var originalLocation = await player.Location.WithCancellation(default);
		var start = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("drop start", player)))).Expect<SharpRoom>();
		var destination = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("secret-drop-destination", player)))).Expect<SharpRoom>();
		await mediator.Send(new LinkRoomCommand(start, destination));
		var name = "reality-drop-" + Guid.NewGuid().ToString("N");
		var item = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(name, player, player, start)))).Expect<SharpThing>();
		await policy.SaveObjectAsync(destination.Object.Id!, ObjectReality.Default(destination.Object.DBRef) with { Transmit = ["ghost"] }, default);
		await policy.SaveObjectAsync(item.Object.Id!, ObjectReality.Default(item.Object.DBRef) with { Receive = ["normal", "ghost"] }, default);
		await mediator.Send(new MoveObjectCommand(player, start, originalLocation.Object().DBRef));
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			var output = new HttpResponseContext();
			using (Get<IHttpOutputCapture>().BeginCapture(player.Object.Key, output))
				await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain($"drop {name}"));
			var current = (await objects.GetObjectNodeAsync(item.Object.DBRef)).Expect<SharpThing>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(destination.Object.DBRef);
			await Assert.That(output.Body.ToString()).DoesNotContain(destination.Object.Name);
		}
		finally
		{
			await policy.SaveConfigurationAsync(original, default);
			await mediator.Send(new MoveObjectCommand(player, originalLocation, start.Object.DBRef));
		}
	}

	[Test, NotInParallel(RealityGameServerFactory.WorldKey)]
	public async Task EmptyRejectsBothHopsBeforeRemovingAnItem()
	{
		var objects = Get<IObjectStore>();
		var mediator = Get<IMediator>();
		var policy = Get<RealityPolicy>();
		var original = await policy.ConfigurationAsync();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var originalLocation = await player.Location.WithCancellation(default);
		var room = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateRoomCommand("empty target", player)))).Expect<SharpRoom>();
		var name = "empty-bag-" + Guid.NewGuid().ToString("N");
		var bag = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand(name, room, player, room)))).Expect<SharpThing>();
		var item = (await objects.GetObjectNodeAsync(await mediator.Send(new CreateThingCommand("item", bag, player, room)))).Expect<SharpThing>();
		await policy.SaveObjectAsync(room.Object.Id!, ObjectReality.Default(room.Object.DBRef) with { Transmit = ["ghost"] }, default);
		await mediator.Send(new MoveObjectCommand(player, room, originalLocation.Object().DBRef));
		try
		{
			await policy.SaveConfigurationAsync(new(1, true, ["normal", "ghost"]), default);
			await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef)).CommandListParse(MarkupText.Plain($"empty {name}"));
			var current = (await objects.GetObjectNodeAsync(item.Object.DBRef)).Expect<SharpThing>();
			await Assert.That((await current.Location.WithCancellation(default)).Object().DBRef).IsEqualTo(bag.Object.DBRef);
		}
		finally
		{
			await policy.SaveConfigurationAsync(original, default);
			await mediator.Send(new MoveObjectCommand(player, originalLocation, room.Object.DBRef));
		}
	}

	[Test]
	public async Task CorruptProfileProducesAnAdministrativeError()
	{
		var objects = Get<IObjectStore>();
		var player = (await objects.GetObjectNodeAsync(new DBRef(1))).Expect<SharpPlayer>();
		var location = await player.Location.WithCancellation(default);
		var target = (await objects.GetObjectNodeAsync(await Get<IMediator>().Send(new CreateThingCommand("corrupt reality", player, player, location)))).Expect<SharpThing>();
		try
		{
			await Get<RealityPolicy>().SaveObjectAsync(target.Object.Id!, ObjectReality.Default(target.Object.DBRef) with { Version = 2 }, default);
			var output = await Factory.CommandParser.FromState(ParserState.RootFor(player.Object.DBRef))
				.CommandListParse(MarkupText.Plain($"@reality/inspect {target.Object.DBRef}"));
			await Assert.That(output!.Message.ToPlainText()).IsEqualTo("#-1 Invalid object reality data.");
		}
		finally { await Get<RealityPolicy>().SaveObjectAsync(target.Object.Id!, ObjectReality.Default(target.Object.DBRef), default); }
	}

}
