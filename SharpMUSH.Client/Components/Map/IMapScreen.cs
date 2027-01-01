namespace SharpMUSH.Client.Components.Map;

/// <summary>What <see cref="WorldMapState"/> asks of the page it is shown on. <c>WorldMap.razor</c> is one; a test may stand in for it.</summary>
public interface IMapScreen
{
	/// <summary>The builder's panel beside the map; null until it is first drawn.</summary>
	IMapBuilder? Builder { get; }

	/// <summary>Draws the page again: something changed that no event of the page's own will draw.</summary>
	void Redraw();

	/// <summary>Has a screen reader say <paramref name="text"/>.</summary>
	Task AnnounceAsync(string text);

	/// <summary>Tells the reader something failed.</summary>
	void Fail(string text);

	/// <summary>Shows that the map is loading until <paramref name="read"/> is done.</summary>
	Task<T> LoadingAsync<T>(Task<T> read);

	/// <summary>The pixels of the screen to each of the page's, from 1 to 2.</summary>
	Task<double> DensityAsync();

	/// <summary>Opens map <paramref name="id"/>, a dbref; with <paramref name="replace"/>, in place of this page in the browser's history.</summary>
	void OpenMap(string id, bool replace = false);

	/// <summary>Brings a room to the middle of the view and moves focus to it.</summary>
	Task CentreAsync(string room);

	Task FocusMapAsync();

	/// <summary>Scrolls to the bar over the map that says what to place.</summary>
	Task ScrollToPlacingAsync();

	/// <summary>The view of the map this browser last chose.</summary>
	ValueTask<string?> KeptViewAsync();

	ValueTask KeepViewAsync(string key);
}

/// <summary>What the map asks of the builder's panel, <see cref="MapBuilder"/>.</summary>
public interface IMapBuilder
{
	/// <summary>The plan is being read through before it runs, so the map stays as it is.</summary>
	bool Reviewing { get; }

	/// <summary>A press on the map places an item or a corner.</summary>
	bool Placing { get; }

	/// <summary>A drag on the map draws the area for a new town or building.</summary>
	bool DrawsArea { get; }

	void StopPlacing();

	Task PlaceAsync(int x, int y);

	Task AreaDrawnAsync(IReadOnlyList<(int X, int Y)> cells);

	Task PaintAsync(IReadOnlyList<(int X, int Y)> places);

	/// <summary>Puts the cursor in the name of what is chosen next, once it is drawn.</summary>
	void NameNext();
}
