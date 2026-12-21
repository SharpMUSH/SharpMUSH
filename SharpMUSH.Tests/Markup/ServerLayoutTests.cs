using System.Collections.Immutable;
using MarkupString.Layout;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Tests.Markup;

public class ServerLayoutTests
{
	private static readonly ImmutableArray<TableColumn> MailColumns =
	[
		new(MarkupText.Plain("#")) { Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("From")) { Min = 8, Max = 20 },
		new(MarkupText.Plain("Subject")) { Min = 10 },
		new(MarkupText.Plain("Sent")) { Wrap = false },
	];

	private static string[] Lines(Block block) =>
		ServerLayout.Build(block, 78, ServerLayout.DefaultLook).ToPlainText().Split('\n');

	[Test]
	public async Task AListingsRoomGoesToTheColumnThatWraps_NotToTheDateAfterIt()
	{
		var lines = Lines(ServerLayout.Section(MarkupText.Plain("Mail"),
			ServerLayout.Listing(MailColumns, [new[] { "1", "Seidre-Zwei", "Re: Testing", "Tue Dec 01 05:04" }])));

		// The date keeps its 16 cells at the right edge; Subject has the room between.
		await Assert.That(lines[1]).IsEqualTo("#  From         Subject" + new string(' ', 39) + "Sent");
		await Assert.That(lines[3]).EndsWith("Re: Testing" + new string(' ', 35) + "Tue Dec 01 05:04");
		await Assert.That(lines[3].Length).IsEqualTo(78);
	}

	[Test]
	public async Task AListingWhoseLastColumnWraps_GrowsThatColumn()
	{
		ImmutableArray<TableColumn> columns = [new(MarkupText.Plain("Name")) { Wrap = false }, new(MarkupText.Plain("Description"))];
		var lines = Lines(ServerLayout.Panel(MarkupText.Plain("List"),
			ServerLayout.Listing(columns, [new[] { "alpha", "a short one" }])));

		await Assert.That(lines[1]).Contains("Name   Description");
	}

	[Test]
	public async Task AListingThatAlreadyGrows_IsLeftAsItIs()
	{
		ImmutableArray<TableColumn> columns =
			[new(MarkupText.Plain("Name")) { Grow = 1 }, new(MarkupText.Plain("Description")), new(MarkupText.Plain("When")) { Wrap = false }];
		var lines = Lines(ServerLayout.Section(MarkupText.Plain("List"),
			ServerLayout.Listing(columns, [new[] { "alpha", "a short one", "today" }])));

		await Assert.That(lines[1]).EndsWith("Description  When");
	}
}
