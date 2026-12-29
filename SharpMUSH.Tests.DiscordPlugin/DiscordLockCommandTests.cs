using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord;
using SharpMUSH.Plugins.Discord.Commands;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Tests.DiscordPlugin;

/// <summary>
/// <c>@discord/refresh</c>, <c>discordlink()</c>, and the locks <c>/link</c> and <c>/restrict</c> take, typed by staff with a Discord held in memory behind the plugin.
/// </summary>
public class DiscordLockCommandTests
{
	private const ulong Channel = 1234567890123456789;
	private const string Lock = "role^group-navy";

	private readonly FakeDiscordServer _discord = new();
	private DiscordPluginHarness _harness = null!;

	private AnySharpObject God => _harness.God;

	private IDiscordLinkStore Links => _harness.Get<IDiscordLinkStore>();

	[Before(Test)]
	public async Task Start()
	{
		var webhooks = Substitute.For<IDiscordWebhooks>();
		webhooks.CreateWebhookAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>())
			.Returns(Task.FromResult<WebhookCreation>(new CreatedWebhook(8, "token", 9, "Guild", "navy")));
		var locks = Substitute.For<ILockService>();
		locks.Validate(Arg.Any<string>(), Arg.Any<AnySharpObject>()).Returns(call => !call.Arg<string>().StartsWith("bad", StringComparison.Ordinal));
		var attributes = Substitute.For<IAttributeService>();
		attributes.GetAttributeAsync(default!, default!, default!, default).ReturnsForAnyArgs(new None());
		var scheduler = Substitute.For<ITaskScheduler>();
		var posting = Substitute.For<IDiscordPermissionChannel>();
		posting.EveryoneRoleId.Returns(1UL);
		posting.LinkedRoleId.Returns(2UL);
		posting.ReadAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(global::Discord.OverwritePermissions.InheritAll);
		var permissions = Substitute.For<IDiscordPermissionChannels>();
		permissions.OpenAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(posting));
		_harness = await DiscordPluginHarness.StartAsync(replace: services =>
		{
			services.AddSingleton<IDiscordChannels>(_discord);
			services.AddSingleton(webhooks);
			services.AddSingleton(permissions);
			services.AddSingleton(locks);
			services.AddSingleton(attributes);
			services.AddSingleton(scheduler);
		});
		_harness.Feeds.GetKindAsync(default!).ReturnsForAnyArgs(new Error<string>("none"));
	}

	[After(Test)]
	public async Task Stop() => await _harness.DisposeAsync();

	[Test]
	public async Task Link_WithALock_HidesTheChannel()
	{
		await _harness.RunAsync(God, "link", Channel.ToString(), Lock);

		await _harness.WaitForAsync(God, "Linked #navy in Guild.");
		var link = Links.Get(Channel);
		await Assert.That(link!.Key!.Lock).IsEqualTo(Lock);
		await Assert.That(link.Key.Holder).IsEqualTo(God.Object().DBRef.ToString());
		await Assert.That(_discord.Sees(101)).IsFalse();
	}

	[Test]
	public async Task LinkAndRestrict_RefuseABadLock_AndRefreshNeedsOne()
	{
		await Assert.That(await _harness.RunAsync(God, "link", Channel.ToString(), "bad lock")).IsEqualTo("#-1 INVALID LOCK");
		await Assert.That(await _harness.RunAsync(God, "restrict", Channel.ToString(), "bad lock")).IsEqualTo("#-1 INVALID LOCK");
		await Assert.That(await _harness.RunAsync(God, "refresh", Channel.ToString())).IsEqualTo("#-1 NO SUCH LINK");

		await SaveAsync(new DiscordChannelKey(Lock, "#1:1001"));
		await Assert.That(await _harness.RunAsync(God, "refresh", Channel.ToString())).IsEqualTo(Channel.ToString());
	}

	private Task SaveAsync(DiscordChannelKey? key, bool unrestricted = false) => Links.SaveAsync(new DiscordChannelLink(Channel, 9, 8, "navy", "Guild",
		DiscordPluginHarness.Now, "#1:1001", Unrestricted: unrestricted, Key: key)).AsTask();

	private async Task<string> FunctionAsync(params string[] arguments)
	{
		var parser = _harness.Parser(God, [], arguments[0], arguments.ElementAtOrDefault(1));
		return (await DiscordFunctions.DiscordLink(parser, new SharpFunctionAttribute { Name = "discordlink", Flags = default })).Message!.ToPlainText();
	}

	[Test]
	public async Task DiscordLinkFunction_AnswersEachFact()
	{
		var id = Channel.ToString();
		await Assert.That(await FunctionAsync(id)).IsEqualTo("#-1 NO SUCH LINK");
		await SaveAsync(null);
		await Assert.That(await FunctionAsync(id)).IsEqualTo("restricted");
		await SaveAsync(null, unrestricted: true);
		await Assert.That(await FunctionAsync(id)).IsEqualTo("unrestricted");
		await SaveAsync(new DiscordChannelKey(Lock, "#1:1001", Members: [101, 102], Problem: "Missing Permissions"));
		await Assert.That(await FunctionAsync(id)).IsEqualTo("locked");
		await Assert.That(await FunctionAsync(id, "name")).IsEqualTo("navy");
		await Assert.That(await FunctionAsync(id, "server")).IsEqualTo("Guild");
		await Assert.That(await FunctionAsync(id, "lock")).IsEqualTo(Lock);
		await Assert.That(await FunctionAsync(id, "holder")).IsEqualTo("#1:1001");
		await Assert.That(await FunctionAsync(id, "members")).IsEqualTo("2");
		await Assert.That(await FunctionAsync(id, "hidden")).IsEqualTo("0");
		await Assert.That(await FunctionAsync(id, "problem")).IsEqualTo("Missing Permissions");
		await Assert.That(await FunctionAsync(id, "colour")).IsEqualTo("#-1 INVALID FACT");
	}
}
