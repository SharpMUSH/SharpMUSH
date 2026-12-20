using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// The links that common listings carry for a client that shows them: each runs a whole command, the one a player would
/// type next.
/// </summary>
public class CommandLinkTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;

	private async ValueTask<string> RenderedAfterAsync(string command)
	{
		var executor = WebAppFactoryArg.ExecutorDBRef;
		var before = WebAppFactoryArg.Notifications.RawCountFor(executor);
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command));
		return string.Join("\n", WebAppFactoryArg.Notifications.RawFor(executor).Skip(before)
			.Select(message => message switch { MString markup => markup.Render(MarkupFormat.Mxp), string text => text }));
	}

	/// <summary>A carried thing offers Look and Drop; once dropped, the room's contents offer Look and Get.</summary>
	[Test]
	public async ValueTask ContentsOfferLookAndGetOrDrop()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("LinkLamp");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@create {name}"));

		var carried = await RenderedAfterAsync("inventory");
		await Assert.That(carried).Contains($"HREF=\"look {name}|drop {name}\"");

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"drop {name}"));
		var room = await RenderedAfterAsync("look");
		await Assert.That(room).Contains($"HREF=\"look {name}|get {name}\"");

		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"get {name}"));
		var self = await RenderedAfterAsync("look me");
		await Assert.That(self).Contains($"HREF=\"look {name}|drop {name}\"");
	}

	/// <summary>A page conversation's names recall that conversation.</summary>
	[Test]
	public async ValueTask PageConversationRecallsIt()
	{
		var other = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services,
			WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>(), ConnectionService, "LinkPaged");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"page {other.Name}=Hello there."));

		var listed = await RenderedAfterAsync("page/conversations");

		await Assert.That(listed).Contains($"HREF=\"page/recall {other.Name}\"");
	}

	[Test]
	public async ValueTask ThemeListSetsATheme()
	{
		var listed = await RenderedAfterAsync("@theme/list");
		await Assert.That(listed).Contains("HREF=\"@theme me=");
	}

	[Test]
	public async ValueTask RoleListOpensARole()
	{
		var listed = await RenderedAfterAsync("@role/list");
		await Assert.That(listed).Contains("HREF=\"@role/info wizard\"");
	}

	[Test]
	public async ValueTask PackageListOpensAPackage()
	{
		var id = $"links-{Guid.NewGuid():N}"[..20];
		await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().UpsertInstalledPackageAsync(
			new InstalledPackageRecord(id, "1.0.0", "https://example.com/packages.git", "themes/" + id, "abc123", null,
				new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), 1));

		var listed = await RenderedAfterAsync("@package/list");
		await Assert.That(listed).Contains($"HREF=\"@package/info {id}\"");
	}

	[Test]
	public async ValueTask SearchResultExaminesIt()
	{
		var name = TestIsolationHelpers.GenerateUniqueName("LinkFound");
		await Parser.CommandParse(1, ConnectionService, MarkupText.Plain($"@create {name}"));

		var found = await RenderedAfterAsync($"@search name={name}");

		await Assert.That(found).Contains("HREF=\"examine #");
		await Assert.That(found).Contains(name);
	}
}
