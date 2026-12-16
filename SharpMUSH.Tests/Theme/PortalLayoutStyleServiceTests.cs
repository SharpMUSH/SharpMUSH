using System.Text.Json;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Theme;

/// <summary>
/// Layout styles: the built-in ones, staff's own, the game default, which ones players may choose, and each account's
/// choice. Each test builds its own service over an in-memory record, so the shared world's layout styles never change.
/// </summary>
public class PortalLayoutStyleServiceTests
{
	private static PortalLayoutStyleService NewService() => new(new InMemoryData());

	private static PortalLayoutStyleRequest Request(string name, string shell = LayoutShells.Masthead, PortalLayoutSettings? settings = null,
		string? stylesheet = null)
		=> new(name, shell, settings ?? new PortalLayoutSettings(), stylesheet);

	[Test]
	public async Task AFreshGameOffersTheBuiltInLayoutStylesWithRailAsTheDefault()
	{
		var state = await NewService().GetLayoutsAsync();

		await Assert.That(state.Layouts.Select(l => l.Id)).IsEquivalentTo(["rail", "masthead", "broadsheet", "codex", "console"]);
		await Assert.That(state.Layouts.All(l => l.BuiltIn)).IsTrue();
		await Assert.That(state.DefaultLayoutId).IsEqualTo(BuiltInLayoutStyles.RailId);
		await Assert.That(state.Choosable).IsEmpty();
	}

	[Test]
	public async Task BroadsheetHasItsOwnShellWithAPictureFrontPageAndAFooter()
	{
		var broadsheet = BuiltInLayoutStyles.All.Single(l => l.Id == "broadsheet");

		await Assert.That(broadsheet.Shell).IsEqualTo(LayoutShells.Broadsheet);
		await Assert.That(broadsheet.Settings.FrontPage).IsEqualTo(LayoutStyleChoices.Picture);
		await Assert.That(broadsheet.Settings.Footer).IsTrue();
	}

	[Test]
	public async Task StaffMakeALayoutStyleWithASlugIdAndItCanBecomeTheDefault()
	{
		var service = NewService();

		var made = (await service.CreateAsync(Request("The Gazette", settings: new PortalLayoutSettings(Width: LayoutStyleChoices.Reading))))
			.Expect<PortalLayoutStyle>();
		var state = (await service.SetDefaultAsync(made.Id)).Expect<PortalLayoutStylesResponse>();

		await Assert.That(made.Id).IsEqualTo("the-gazette");
		await Assert.That(made.Settings.Width).IsEqualTo(LayoutStyleChoices.Reading);
		await Assert.That(state.DefaultLayoutId).IsEqualTo("the-gazette");
	}

	[Test]
	[Arguments("Default", "layout")]
	[Arguments("Mine", "layout")]
	[Arguments("Masthead copy", "masthead-copy")]
	public async Task AnIdNeverTakesARouteName(string name, string id)
		=> await Assert.That((await NewService().CreateAsync(Request(name))).Expect<PortalLayoutStyle>().Id).IsEqualTo(id);

	[Test]
	public async Task ANameAnotherLayoutStyleHasIsRefused()
	{
		var refused = (await NewService().CreateAsync(Request("masthead"))).Expect<Error<string>>();

		await Assert.That(refused.Value).IsEqualTo("There is already a layout style named 'masthead'.");
	}

	[Test]
	public async Task AShellOrSettingTheServerDoesNotHaveIsRefused()
	{
		var service = NewService();

		var shell = (await service.CreateAsync(Request("Odd", shell: "grid"))).Expect<Error<string>>();
		var width = (await service.CreateAsync(Request("Odd", settings: new PortalLayoutSettings(Width: "huge")))).Expect<Error<string>>();

		await Assert.That(shell.Value).IsEqualTo("A layout style's shell is one of rail, masthead, broadsheet, codex, console, not 'grid'.");
		await Assert.That(width.Value).Contains("huge");
	}

	[Test]
	public async Task AStylesheetThatLoadsFromElsewhereIsRefused()
		=> await Assert.That((await NewService().CreateAsync(Request("Leaky", stylesheet: ".x { background: url(https://example.com/a.png); }")))
			.Expect<Error<string>>().Value).Contains("loads from elsewhere");

	[Test]
	public async Task ABuiltInLayoutStyleCannotBeEditedOrDeleted()
	{
		var service = NewService();

		var edit = (await service.UpdateAsync("codex", Request("Codex"))).Expect<Error<string>>();
		var delete = (await service.DeleteAsync("codex")).Expect<Error<string>>();

		await Assert.That(edit.Value).IsEqualTo("A built-in layout style cannot be changed. Duplicate it instead.");
		await Assert.That(delete.Value).IsEqualTo("A built-in layout style cannot be deleted.");
	}

	[Test]
	public async Task TheDefaultCannotBeDeleted()
	{
		var service = NewService();
		var made = (await service.CreateAsync(Request("Gazette"))).Expect<PortalLayoutStyle>();
		await service.SetDefaultAsync(made.Id);

		var refused = (await service.DeleteAsync(made.Id)).Expect<Error<string>>();

		await Assert.That(refused.Value).IsEqualTo("Gazette is the game default. Choose another layout style first.");
	}

	[Test]
	public async Task APlayerChoosesOnlyFromTheTickedLayoutStyles()
	{
		var service = NewService();
		await service.SetChoosableAsync(["codex", "masthead"]);

		var chosen = (await service.SetAccountChoiceAsync("acct-1", "codex")).Expect<AccountLayoutStyle>();
		var refused = (await service.SetAccountChoiceAsync("acct-1", "console")).Expect<Error<string>>();
		var state = await service.GetLayoutsAsync();

		await Assert.That(chosen.LayoutId).IsEqualTo("codex");
		await Assert.That(refused.Value).IsEqualTo("'console' is not a layout style players may choose.");
		await Assert.That(state.Choosable).IsEquivalentTo(["masthead", "codex"]).Because("kept in the game's order");
		await Assert.That((await service.GetAccountChoiceAsync("acct-1")).LayoutId).IsEqualTo("codex");
	}

	[Test]
	public async Task UntickingALayoutStyleKeepsThePlayersChoiceForWhenItReturns()
	{
		var service = NewService();
		await service.SetChoosableAsync(["codex"]);
		await service.SetAccountChoiceAsync("acct-1", "codex");

		var unticked = (await service.SetChoosableAsync([])).Expect<PortalLayoutStylesResponse>();

		await Assert.That(unticked.Choosable).IsEmpty();
		await Assert.That((await service.GetAccountChoiceAsync("acct-1")).LayoutId).IsEqualTo("codex")
			.Because("the portal says the style was withdrawn, and ticking it again brings the player back");
	}

	[Test]
	public async Task DeletingALayoutStyleForgetsItEverywhere()
	{
		var service = NewService();
		var made = (await service.CreateAsync(Request("Gazette"))).Expect<PortalLayoutStyle>();
		await service.SetChoosableAsync([made.Id]);
		await service.SetAccountChoiceAsync("acct-1", made.Id);

		var state = (await service.DeleteAsync(made.Id)).Expect<PortalLayoutStylesResponse>();

		await Assert.That(state.Choosable).IsEmpty();
		await Assert.That((await service.GetStoredAsync()).AccountChoices).IsEmpty();
	}

	[Test]
	public async Task ChoosingNoneGoesBackToTheDefault()
	{
		var service = NewService();
		await service.SetChoosableAsync(["codex"]);
		await service.SetAccountChoiceAsync("acct-1", "codex");

		var cleared = (await service.SetAccountChoiceAsync("acct-1", null)).Expect<AccountLayoutStyle>();

		await Assert.That(cleared.LayoutId).IsNull();
		await Assert.That((await service.GetAccountChoiceAsync("acct-1")).LayoutId).IsNull();
	}

	private sealed class InMemoryData : IExpandedObjectDataService
	{
		private readonly Dictionary<string, string> _server = [];

		public ValueTask<T?> GetExpandedDataAsync<T>(SharpObject obj) where T : class => throw new NotSupportedException();

		public ValueTask SetExpandedDataAsync<T>(T data, SharpObject obj, bool ignoreNull = false) where T : class
			=> throw new NotSupportedException();

		public ValueTask<T?> GetExpandedServerDataAsync<T>() where T : class
			=> ValueTask.FromResult(_server.TryGetValue(typeof(T).Name, out var json) ? JsonSerializer.Deserialize<T>(json) : null);

		public ValueTask SetExpandedServerDataAsync<T>(T data, bool ignoreNull = false) where T : class
		{
			_server[typeof(T).Name] = JsonSerializer.Serialize(data);
			return ValueTask.CompletedTask;
		}
	}
}
