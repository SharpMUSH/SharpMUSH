using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Tests.BUnit.Pages;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>What the World map page knows and decides, with nothing drawn: <see cref="Screen"/> stands in for the page.</summary>
public class WorldMapStateTests
{
	private const int Harbour = 50, Works = 55, Wilds = 59, Moor = 66;

	private readonly WorldMapApiHandler _game = new();
	private readonly Screen _screen = new();
	private readonly IAccountAuthState _account = Substitute.For<IAccountAuthState>();

	[Test]
	public async Task AnOpenedMapShowsTheRoomTheCharacterStandsIn()
	{
		var map = await OpenedAsync(Harbour);

		await Assert.That(map.Layout!.Map.Map.Name).IsEqualTo("Harbour");
		await Assert.That(map.Selected).IsEqualTo("#10");
		await Assert.That(map.Centre).IsEqualTo("#10");
		await Assert.That(map.Level).IsEqualTo(0);
		await Assert.That(map.Fit).IsTrue();
		await Assert.That(map.Details).IsFalse();
	}

	[Test]
	public async Task AMapThatIsNotThereIsMissing()
	{
		var map = await OpenedAsync(999);

		await Assert.That(map.Missing).IsTrue();
		await Assert.That(map.Layout).IsNull();
		await Assert.That(map.Loading).IsFalse();
	}

	[Test]
	public async Task WithNoMapAskedForTheOneTheCharacterIsOnOpens()
	{
		_game.Here = new("#10", "Quay", WorldMapApiHandler.Harbour);
		var map = State();

		await map.LoadHereAsync();

		await Assert.That(_screen.Opened).IsEquivalentTo(new[] { ("#50", true) });
	}

	[Test]
	public async Task LevelsStopAtTheHighestAndTheLowest()
	{
		var map = await OpenedAsync(Harbour);

		await map.StepLevel(-1);
		await Assert.That(map.Level).IsEqualTo(0);
		await map.StepLevel(1);
		await Assert.That(map.Level).IsEqualTo(1);
		await map.StepLevel(1);
		await Assert.That(map.Level).IsEqualTo(1);
		await Assert.That(map.LevelName(1)).IsEqualTo("Lantern deck");
	}

	[Test]
	public async Task ZoomStaysWithinItsLimits()
	{
		var map = await OpenedAsync(Harbour);

		map.ZoomBy(1000);
		await Assert.That(map.Zoom).IsEqualTo(WorldMapState.MaxZoom);
		map.ZoomBy(0.000001);
		await Assert.That(map.Zoom).IsEqualTo(WorldMapState.MinZoom);
	}

	[Test]
	public async Task EscapeClosesTheDetailsOfAChosenRoom()
	{
		var map = await OpenedAsync(Harbour);
		await map.ChooseRoomAsync("#11");
		await Assert.That(map.Details).IsTrue();

		await map.Editing.KeyAsync(Key("Escape"));

		await Assert.That(map.Details).IsFalse();
		await Assert.That(map.Selected).IsNull();
		await Assert.That(_screen.Focused).IsEqualTo(1);
	}

	[Test]
	public async Task AViewAlreadyReadIsNotReadAgain()
	{
		var map = await OpenedAsync(Wilds);
		var read = _game.CellsAsked.Count;
		await Assert.That(map.Cells).IsNotNull();

		await map.ViewAsync((-2, -2, 2, 2));

		await Assert.That(_game.CellsAsked.Count).IsEqualTo(read);
	}

	[Test]
	public async Task ALevelThatAnswersAfterTheReaderLeftItIsNotShown()
	{
		var map = await OpenedAsync(Wilds);
		_game.LevelOneHeld = new();
		var up = map.ShowLevelAsync(1);
		await map.ShowLevelAsync(0);

		_game.LevelOneHeld.SetResult();
		await up;

		await Assert.That(map.Level).IsEqualTo(0);
		await Assert.That(map.Cells!.Level).IsEqualTo(0);
	}

	[Test]
	public async Task TheRealityChosenLastIsShown()
	{
		var map = await OpenedAsync(Moor);
		var held = new TaskCompletionSource();
		_game.MoorWaits = held.Task;
		var first = map.ChooseRealityAsync("umbra");
		_game.MoorWaits = null;
		await map.ChooseRealityAsync("dream");

		held.SetResult();
		await first;

		await Assert.That(map.Reality).IsEqualTo("dream");
		await Assert.That(_screen.Failures).IsEmpty();
	}

	[Test]
	public async Task ARealityThatCannotBeReadLeavesTheMapAsItIs()
	{
		var map = await OpenedAsync(Moor);
		_game.MoorFails = "66?reality=umbra";

		await map.ChooseRealityAsync("umbra");

		await Assert.That(map.Reality).IsEqualTo("normal");
		await Assert.That(_screen.Failures).IsEquivalentTo(new[] { "WidUnavailable" });
	}

	[Test]
	public async Task EditingChangesEveryRealityAndThenGoesBackToTheOneOnShow()
	{
		var map = await OpenedAsync(Moor);

		await map.Editing.StartAsync();
		await Assert.That(map.Editing.Active).IsTrue();
		await Assert.That(map.Reality).IsEqualTo(MapRealities.Every);

		await map.Editing.LeaveAsync();
		await Assert.That(map.Editing.Active).IsFalse();
		await Assert.That(map.Reality).IsEqualTo("normal");
	}

	[Test]
	public async Task ARoomDugIsShownUntilItIsUndoneAndAgainWhenRedone()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		var before = map.Shown.Rooms.Count;

		await map.Editing.DrawAsync(new(MapDrawShape.Path, [(3, 3)], [], null, Add: false, Mouse: true));

		await Assert.That(map.Shown.Rooms.Count).IsEqualTo(before + 1);
		await Assert.That(map.Layout!.Rooms.Count).IsEqualTo(before);
		await Assert.That(map.Editing.Unapplied).IsTrue();
		await Assert.That(_screen.Panel.Named).IsEqualTo(1);
		var dug = map.Selected;
		await Assert.That(map.Layout.Rooms.ContainsKey(dug!)).IsFalse();

		await map.Editing.KeyAsync(Key("z", ctrl: true));
		await Assert.That(map.Shown.Rooms.Count).IsEqualTo(before);
		await Assert.That(map.Selected).IsNull();
		await Assert.That(map.Editing.Unapplied).IsFalse();

		await map.Editing.KeyAsync(Key("y", ctrl: true));
		await Assert.That(map.Shown.Rooms.Count).IsEqualTo(before + 1);
		await Assert.That(_game.Commands).IsEmpty();
	}

	[Test]
	public async Task DeleteTakesTheRoomsChosenTogetherOffTheMap()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		map.Editing.Choose(["#10", "#11"]);
		await Assert.That(map.Selected).IsNull();
		await Assert.That(map.Editing.Group).IsEquivalentTo(new[] { "#10", "#11" });

		await map.Editing.KeyAsync(Key("Delete"));

		await Assert.That(map.Shown.Rooms.Keys).IsEquivalentTo(new[] { "#12", "#13" });
	}

	[Test]
	public async Task KeysDoNothingWhileThePlanIsReviewed()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		map.Editing.Choose(["#10"]);
		_screen.Panel.Reviewing = true;

		await map.Editing.KeyAsync(Key("Delete"));

		await Assert.That(map.Shown.Rooms["#10"].Placed).IsTrue();
		await Assert.That(map.Editing.Unapplied).IsFalse();
	}

	[Test]
	public async Task ACopiedRoomIsPastedWhereAsked()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		map.Editing.Choose(["#10"]);
		await map.Editing.CopyAsync();
		var before = map.Shown.Rooms.Count;

		await map.Editing.PasteAsync((4, 4));

		await Assert.That(map.Shown.Rooms.Count).IsEqualTo(before + 1);
		await Assert.That(map.Shown.Rooms[map.Selected!].Room.Name).IsEqualTo("Quay");
		await Assert.That(_screen.Said).IsEquivalentTo(new[] { "NavMapCopiedRooms(1)", "NavMapPastedRooms(1)" });
	}

	[Test]
	public async Task LeavingEditingDropsThePlan()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		await map.Editing.DrawAsync(new(MapDrawShape.Path, [(3, 3)], [], null, Add: false, Mouse: false));

		await map.Editing.LeaveAsync();

		await Assert.That(map.Editing.Plan).IsNull();
		await Assert.That(map.Editing.Unapplied).IsFalse();
		await Assert.That(ReferenceEquals(map.Shown, map.Layout)).IsTrue();
	}

	[Test]
	public async Task APlanThatRanIsKeptWhileTheMapCannotBeReadAgain()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		await map.Editing.DrawAsync(new(MapDrawShape.Path, [(3, 3)], [], null, Add: false, Mouse: false));
		var left = map.Editing.Plan!.Changes.Select(change => change.Key).ToHashSet();
		_game.WorksFail = true;

		await map.Editing.AppliedAsync(new([], new Dictionary<string, string>(), left));
		await Assert.That(map.Layout).IsNull();
		await Assert.That(map.Editing.Unapplied).IsTrue();

		_game.WorksFail = false;
		await map.Editing.CarryOnAsync(map.Editing.Unread!);
		await Assert.That(map.Editing.Active).IsTrue();
		await Assert.That(map.Editing.Plan!.Changes.Count).IsEqualTo(left.Count);
	}

	[Test]
	public async Task TheMapFollowsTheCharacterToAnotherMapButNotWhileItIsEdited()
	{
		var map = await OpenedAsync(Works);
		_game.Here = new("#20", "Square", WorldMapApiHandler.City);
		await map.Editing.StartAsync();

		await map.FollowAsync("#20");
		await Assert.That(_screen.Opened).IsEmpty();

		await map.Editing.LeaveAsync();
		await map.FollowAsync("#20");
		await Assert.That(_screen.Opened).IsEquivalentTo(new[] { ("#51", false) });
	}

	[Test]
	public async Task AnotherMapDropsTheChoiceAndThePlan()
	{
		var map = await OpenedAsync(Works);
		await map.Editing.StartAsync();
		await map.Editing.DrawAsync(new(MapDrawShape.Path, [(3, 3)], [], null, Add: false, Mouse: false));

		await map.OpenAsync(Harbour);

		await Assert.That(map.Layout!.Map.Map.Id).IsEqualTo("#50");
		await Assert.That(map.Editing.Active).IsFalse();
		await Assert.That(map.Selected).IsEqualTo("#10");
	}

	[Test]
	public async Task AWalkThatIsRefusedSaysSoAndKeepsTheRoomChosen()
	{
		var map = await OpenedAsync(Harbour);
		await map.ChooseRoomAsync("#11");

		await map.Way.WalkAsync("walk North", "#999");

		await Assert.That(_game.Commands).IsEquivalentTo(new[] { "walk North" });
		await Assert.That(map.Way.Error).IsEqualTo("NavMapWalkStopped");
		await Assert.That(map.Way.Walking).IsFalse();
		await Assert.That(map.Selected).IsEqualTo("#11");
	}

	private WorldMapState State()
	{
		_account.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 100, "Sailor", ""));
		var clients = Substitute.For<IHttpClientFactory>();
		clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_game, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") });
		var game = new WorldMapService(clients, new StubServerInfoService(false, features: [GameFeatures.WorldMap]));
		return new(game, new GameCommandService(clients), new PreferencesService(clients), _account, new EchoLocalizer<SharedResource>(), _screen);
	}

	private async Task<WorldMapState> OpenedAsync(int id)
	{
		var map = State();
		await map.OpenAsync(id);
		return map;
	}

	private static KeyboardEventArgs Key(string key, bool ctrl = false) => new() { Key = key, CtrlKey = ctrl };

	/// <summary>Notes what the page is asked to do.</summary>
	private sealed class Screen : IMapScreen
	{
		public Panel Panel { get; } = new();
		public List<(string Map, bool Replace)> Opened { get; } = [];
		public List<string> Said { get; } = [];
		public List<string> Failures { get; } = [];
		public int Focused { get; private set; }

		public IMapBuilder? Builder => Panel;

		public void Redraw() { }

		public Task AnnounceAsync(string text)
		{
			Said.Add(text);
			return Task.CompletedTask;
		}

		public void Fail(string text) => Failures.Add(text);

		public Task<T> LoadingAsync<T>(Task<T> read) => read;

		public Task<double> DensityAsync() => Task.FromResult(1.0);

		public void OpenMap(string id, bool replace = false) => Opened.Add((id, replace));

		public Task CentreAsync(string room) => Task.CompletedTask;

		public Task FocusMapAsync()
		{
			Focused++;
			return Task.CompletedTask;
		}

		public Task ScrollToPlacingAsync() => Task.CompletedTask;

		public ValueTask<string?> KeptViewAsync() => new((string?)null);

		public ValueTask KeepViewAsync(string key) => ValueTask.CompletedTask;
	}

	/// <summary>The builder's panel, which places nothing and counts how often it is to name what was made.</summary>
	private sealed class Panel : IMapBuilder
	{
		public bool Reviewing { get; set; }
		public bool Placing => false;
		public bool DrawsArea => false;
		public int Named { get; private set; }

		public void StopPlacing() { }

		public Task PlaceAsync(int x, int y) => Task.CompletedTask;

		public Task AreaDrawnAsync(IReadOnlyList<(int X, int Y)> cells) => Task.CompletedTask;

		public Task PaintAsync(IReadOnlyList<(int X, int Y)> places) => Task.CompletedTask;

		public void NameNext() => Named++;
	}
}
