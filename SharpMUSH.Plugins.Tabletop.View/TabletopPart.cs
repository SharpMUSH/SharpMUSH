using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using SharpMUSH.Library.Models.Portal.Maps;

namespace SharpMUSH.Plugins.Tabletop.View;

/// <summary>A part of the tabletop's page: the map's layer, the bar over it, the panel beside it, a menu. It is drawn again whenever the tabletop changes.</summary>
public abstract class TabletopPart : ComponentBase, IDisposable
{
	[Parameter, EditorRequired] public IMapOverlayHost Host { get; set; } = default!;
	[Parameter, EditorRequired] public TabletopTable Table { get; set; } = default!;

	/// <summary>The words of the reader's language, by name.</summary>
	[Parameter, EditorRequired] public JsonElement Words { get; set; }

	/// <summary>Whether something is being done, and the buttons wait for it.</summary>
	protected bool Busy { get; private set; }

	protected override void OnInitialized()
	{
		Table.Changed += OnChanged;
		Host.Changed += OnChanged;
	}

	private void OnChanged() => _ = InvokeAsync(StateHasChanged);

	public void Dispose()
	{
		Table.Changed -= OnChanged;
		Host.Changed -= OnChanged;
		GC.SuppressFinalize(this);
	}

	protected string Text(string name, params object[] given) => TabletopWords.Text(Words, name, given);

	protected static string N(double number) => TabletopShapes.Text(number);

	/// <summary>A custom property with a <c>tone()</c> colour's name as its value; null for a name that is none.</summary>
	protected string? Tone(string? tone, string property = "--tone") => Host.ToneToken(tone) is { } token ? $"{property}: var({token});" : null;

	/// <summary>Does something with the tabletop, and draws every part of the page as it is afterwards.</summary>
	protected virtual async Task DoAsync(Func<Task> act)
	{
		Busy = true;
		try
		{
			await act();
		}
		finally
		{
			Busy = false;
		}
		Table.Tell();
	}

	/// <summary>Runs a <c>+tabletop</c> command, and has <paramref name="read"/> read again what it changes: the stage alone without it.</summary>
	protected Task TellAsync(string act, Func<Task>? read = null) => DoAsync(() => Table.DoAsync(act, read));

	protected void Take(TabletopTool tool)
	{
		Table.Take(tool);
		Table.Tell();
	}

	/// <summary>A number of squares: <c>1 square</c>, <c>4.5 squares</c>.</summary>
	protected string Squares(double count) => Text(count == 1 ? "square" : "squares", N(count));
}
