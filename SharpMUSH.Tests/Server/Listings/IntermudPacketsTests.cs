using SharpMUSH.Server.Services.Listings.Intermud;

namespace SharpMUSH.Tests.Server.Listings;

public class IntermudPacketsTests
{
	private static readonly IntermudIdentity Identity =
		new("Example MUSH", 0, 0, 4201, "SharpMUSH 1.1.2", "open", "admin@example.org");

	[Test]
	public async Task StartupAdvertisesWhoAndThePlayerPort()
	{
		var packet = IntermudPackets.StartupRequest(Identity, IntermudRouter.Default);

		await Assert.That(packet[0]).IsEqualTo("startup-req-3");
		await Assert.That(packet[2]).IsEqualTo("Example MUSH");
		await Assert.That(packet[4]).IsEqualTo("*i4");
		await Assert.That(packet[9]).IsEqualTo(4201);
		await Assert.That(packet).Count().IsEqualTo(20);
		await Assert.That(((Dictionary<string, object?>)packet[18]!)["who"]).IsEqualTo(1);
		// What the router reads back is one LPC value.
		await Assert.That(MudMode.Read(MudMode.Write(packet))).IsNotNull();
	}

	[Test]
	public async Task ReadsAStartupReply()
	{
		var packet = MudMode.Read("({\"startup-reply\",5,\"*i4\",0,\"Example MUSH\",0,({({\"*i4\",\"204.209.44.3 8080\",}),}),12345,})");

		if (IntermudPackets.Parse(packet) is not IntermudPacket.StartupReply reply)
		{
			Assert.Fail("Not read as a startup-reply.");
			return;
		}

		await Assert.That(reply.Password).IsEqualTo(12345L);
		await Assert.That(reply.Routers.Single()).IsEqualTo(IntermudRouter.Default);
	}

	[Test]
	public async Task ReadsAMudlistWithUpDownAndRemovedMuds()
	{
		var packet = MudMode.Read(
			"({\"mudlist\",5,\"*i4\",0,\"Example MUSH\",0,7,([\"Up\":({-1,\"1.2.3.4\",}),\"Down\":({0,}),\"Gone\":0,]),})");

		if (IntermudPackets.Parse(packet) is not IntermudPacket.Mudlist list)
		{
			Assert.Fail("Not read as a mudlist.");
			return;
		}

		await Assert.That(list.Id).IsEqualTo(7L);
		await Assert.That(list.Muds["up"]).IsTrue();
		await Assert.That(list.Muds["Down"]).IsFalse();
		await Assert.That(list.Muds["Gone"]).IsFalse();
	}

	[Test]
	public async Task ReadsAWhoRequestAndAnswersIt()
	{
		var request = IntermudPackets.Parse(MudMode.Read("({\"who-req\",5,\"Other\",\"wren\",\"Example MUSH\",0,})"))
			as IntermudPacket.WhoRequest;

		await Assert.That(request).IsEqualTo(new IntermudPacket.WhoRequest("Other", "wren"));

		var reply = IntermudPackets.WhoReply("Example MUSH", request!, [("Ash", 30)]);
		await Assert.That(MudMode.Write(reply))
			.IsEqualTo("({\"who-reply\",5,\"Example MUSH\",0,\"Other\",\"wren\",({({\"Ash\",30,\"\",}),}),})");
	}

	[Test]
	public async Task ReadsAnError()
	{
		var error = IntermudPackets.Parse(MudMode.Read(
			"({\"error\",5,\"*i4\",0,\"Example MUSH\",0,\"not-allowed\",\"Bad password\",({\"startup-req-3\",}),})"));

		await Assert.That(error).IsEqualTo(new IntermudPacket.Error("not-allowed", "Bad password", "startup-req-3"));
	}

	[Test]
	[Arguments("*i4 204.209.44.3 8080", true)]
	[Arguments("*dalet 97.107.133.86:8787", true)]
	[Arguments("i4 204.209.44.3 8080", false)]
	[Arguments("*i4 204.209.44.3", false)]
	[Arguments("*i4 204.209.44.3 70000", false)]
	public async Task ParsesARouter(string text, bool valid)
	{
		await Assert.That(IntermudRouter.Parse(text) is not null).IsEqualTo(valid);
	}
}
