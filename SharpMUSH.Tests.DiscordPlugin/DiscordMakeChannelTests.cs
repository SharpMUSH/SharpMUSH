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
/// <c>@discord/category</c>, <c>/create</c> and <c>/delete</c>, typed by staff with a Discord held in memory behind the plugin.
/// </summary>
public class DiscordMakeChannelTests
{
	private const ulong Channel = 1234567890123456789;
	private const string Lock = "role^group-navy";

	private readonly FakeDiscordServer _discord = new() { MadeId = Channel };
	private readonly TaskCompletionSource<(string Code, ParserState State)> _ran = new();
	private readonly IDiscordPermissionChannels _permissions = Substitute.For<IDiscordPermissionChannels>();
	private SharpAttribute? _created;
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
		attributes.GetAttributeAsync(default!, default!, default!, default).ReturnsForAnyArgs(_ => _created is null
			? new None()
			: new[] { _created });
		var scheduler = Substitute.For<ITaskScheduler>();
		scheduler.WhenForAnyArgs(queue => queue.AdmitCommandList(default!, default!))
			.Do(call => _ran.TrySetResult((call.Arg<MString>().ToPlainText(), call.Arg<ParserState>())));
		var posting = Substitute.For<IDiscordPermissionChannel>();
		posting.EveryoneRoleId.Returns(1UL);
		posting.LinkedRoleId.Returns(2UL);
		posting.ReadAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(global::Discord.OverwritePermissions.InheritAll);
		_permissions.OpenAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(posting));
		_harness = await DiscordPluginHarness.StartAsync(replace: services =>
		{
			services.AddSingleton<IDiscordChannels>(_discord);
			services.AddSingleton(webhooks);
			services.AddSingleton(_permissions);
			services.AddSingleton(locks);
			services.AddSingleton(attributes);
			services.AddSingleton(scheduler);
		});
		_harness.Feeds.GetKindAsync(default!).ReturnsForAnyArgs(new Error<string>("none"));
	}

	[After(Test)]
	public async Task Stop() => await _harness.DisposeAsync();

	private Task ChooseAsync() => _harness.RunAsync(God, "category", "500");

	[Test]
	public async Task Category_ListsChoosesAndTurnsOff()
	{
		await _harness.RunAsync(God, "category");
		await Assert.That(_harness.ToldTo(God).Last()).Contains("Roleplay").And.Contains("The bot creates no channels yet.");

		await Assert.That(await _harness.RunAsync(God, "category", "500")).IsEqualTo("500");
		await Assert.That(_harness.ToldTo(God).Last()).IsEqualTo("[DISCORD] Done: New channels go in Roleplay on Guild.");
		await Assert.That(_harness.Get<IDiscordSettingsStore>().Get().Category).IsEqualTo(500UL);

		await Assert.That(await _harness.RunAsync(God, "category", "501")).IsEqualTo("#-1 NO SUCH CATEGORY");
		await Assert.That(await _harness.RunAsync(God, "category", "Roleplay")).IsEqualTo("#-1 INVALID CATEGORY ID");
		await Assert.That(_harness.Get<IDiscordSettingsStore>().Get().Category).IsEqualTo(500UL).Because("a refused category changes nothing");

		await _harness.RunAsync(God, "category", "off");
		await Assert.That(_harness.Get<IDiscordSettingsStore>().Get().Category).IsNull();
	}

	[Test]
	public async Task Create_NeedsACategory_AName_AndAValidLock()
	{
		await Assert.That(await _harness.RunAsync(God, "create", "navy")).IsEqualTo("#-1 NO CATEGORY");
		await ChooseAsync();
		await Assert.That(await _harness.RunAsync(God, "create", "")).IsEqualTo("#-1 INVALID NAME");
		await Assert.That(await _harness.RunAsync(God, "create", new string('n', 101))).IsEqualTo("#-1 INVALID NAME");
		await Assert.That(await _harness.RunAsync(God, "create", "navy", "bad lock")).IsEqualTo("#-1 INVALID LOCK");
		await Assert.That(Links.List()).IsEmpty();
	}

	[Test]
	public async Task Create_MakesALinkedChannelHiddenByItsLock()
	{
		await ChooseAsync();

		await _harness.RunAsync(God, "create", "navy", Lock);

		await _harness.WaitForAsync(God, "Created and linked #navy in Guild.");
		var link = Links.Get(Channel);
		await Assert.That(link).IsNotNull();
		await Assert.That(link!.Made).IsTrue();
		await Assert.That(link.Key!.Lock).IsEqualTo(Lock);
		await Assert.That(link.Key.Holder).IsEqualTo(God.Object().DBRef.ToString());
		await Assert.That(_discord.MadeHidden).IsTrue();
	}

	private async Task<ParserState> CreatedRunsAsync(string name = "Navy Radio", string lockText = Lock)
	{
		_created = new SharpAttribute("", "", "CREATED", [], null, "DISCORD`CREATED", null!, null!, null!)
		{
			Value = MarkupString.MarkupText.Plain("think %0 %1"),
		};
		await _harness.RunAsync(God, "create", name, lockText);
		var (code, state) = await _ran.Task.WaitAsync(TimeSpan.FromSeconds(30));
		await Assert.That(code).IsEqualTo("think %0 %1");
		await Assert.That(state.ArgumentList["1"].Message!.ToPlainText()).IsEqualTo(name);
		return state;
	}

	[Test]
	[Arguments(false, "navy", Lock, "#-1 Choose the category")]
	[Arguments(true, "", Lock, "#-1 @discord/create takes a name")]
	[Arguments(true, "navy", "bad lock", "#-1 'bad lock' is not a valid lock.")]
	public async Task Create_RunsTheAttribute_WhenItIsRefusedAtOnce(bool category, string name, string lockText, string reason)
	{
		if (category) await ChooseAsync();
		var state = await CreatedRunsAsync(name, lockText);
		await Assert.That(state.ArgumentList["0"].Message!.ToPlainText()).StartsWith(reason);
	}

	[Test]
	public async Task Create_RunsTheAttributeWithTheNewId()
	{
		await ChooseAsync();
		var state = await CreatedRunsAsync();
		await Assert.That(state.ArgumentList["0"].Message!.ToPlainText()).IsEqualTo(Channel.ToString());
	}

	[Test]
	public async Task Create_StillGivesTheId_WhenThePermissionsFail()
	{
		await ChooseAsync();
		_permissions.OpenAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>()).Returns<Task<IDiscordPermissionChannel>>(_ => throw new NotSupportedException());
		var state = await CreatedRunsAsync();
		await Assert.That(state.ArgumentList["0"].Message!.ToPlainText()).IsEqualTo(Channel.ToString());
	}

	[Test]
	public async Task Create_SaysWhy_WhenTheCategoryIsFull()
	{
		await ChooseAsync();
		_discord.CreateProblem = "Roleplay is full.";
		var state = await CreatedRunsAsync();
		await Assert.That(state.ArgumentList["0"].Message!.ToPlainText()).IsEqualTo("#-1 Roleplay is full.");
		await _harness.WaitForAsync(God, "Roleplay is full.");
		await Assert.That(Links.List()).IsEmpty();
	}

	[Test]
	public async Task Create_TakesTheChannelAwayAgain_WhenItCannotBeLinked()
	{
		await ChooseAsync();
		_harness.Get<IDiscordWebhooks>().CreateWebhookAsync(Arg.Any<ulong>(), Arg.Any<CancellationToken>())
			.Returns(Task.FromResult<WebhookCreation>(new Error<string>("No webhook.")));
		await _harness.RunAsync(God, "create", "navy");
		await _harness.WaitForAsync(God, "No webhook.");
		await Assert.That(_discord.Removed).IsEquivalentTo(new[] { Channel });
		await Assert.That(Links.List()).IsEmpty();
	}

	[Test]
	public async Task Delete_LeavesAChannelTheBotDidNotCreate()
	{
		await _harness.RunAsync(God, "link", Channel.ToString());
		await _harness.WaitForAsync(God, "Linked #navy in Guild.");
		await _harness.RunAsync(God, "delete", Channel.ToString(), "navy");
		await _harness.WaitForAsync(God, "Delete #navy on Discord instead.");
		await Assert.That(_discord.Removed).IsEmpty();
		await Assert.That(Links.List()).HasSingleItem();
	}

	[Test]
	public async Task Delete_NeedsTheChannelsName()
	{
		await ChooseAsync();
		await _harness.RunAsync(God, "create", "navy", Lock);
		await _harness.WaitForAsync(God, "Created and linked #navy in Guild.");

		await _harness.RunAsync(God, "delete", Channel.ToString());
		await _harness.WaitForAsync(God, "[DISCORD] Warning:");
		await Assert.That(_discord.Removed).IsEmpty();

		await _harness.RunAsync(God, "delete", Channel.ToString(), "navy");
		await _harness.WaitForAsync(God, "Deleted #navy on Discord.");
		await Assert.That(_discord.Removed).IsEquivalentTo(new[] { Channel });
		await Assert.That(Links.List()).IsEmpty();
	}
}
