using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Remembers, per section, whether its page sidebar is collapsed to the 62px strip (README §3, Q3:
/// per section, in localStorage like the theme preset). Collapsing the wiki's sidebar leaves the
/// configuration's alone. Storage failures are silent: a browser that refuses storage keeps the
/// choice for the tab's lifetime.
/// </summary>
public sealed class SidebarCollapseService(IJSRuntime js)
{
	private const string KeyPrefix = "sharpmush.sidebar.";

	private readonly Dictionary<string, bool?> _known = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Whether a section the player has not folded or opened starts folded: the layout style's section menu.</summary>
	private bool _default;

	/// <summary>
	/// Sets whether a section the player has not folded or opened starts folded (the layout style's <c>section_menu</c>);
	/// every section that follows it is told.
	/// </summary>
	public void SetDefault(bool folded)
	{
		if (_default == folded) return;
		_default = folded;
		foreach (var section in _known.Where(known => known.Value is null).Select(known => known.Key).ToList())
		{
			Changed?.Invoke(section);
		}
	}

	/// <summary>Raised with the section key after its state changes.</summary>
	public event Action<string>? Changed;

	/// <summary>Whether <paramref name="section"/> is collapsed; false until remembered otherwise.</summary>
	public async Task<bool> IsCollapsedAsync(string section)
	{
		if (_known.TryGetValue(section, out var known))
		{
			return known ?? _default;
		}

		var stored = await js.GetItemAsync(BrowserStore.Local, KeyPrefix + section);
		bool? collapsed = stored switch { "1" => true, "0" => false, _ => null };
		_known[section] = collapsed;
		return collapsed ?? _default;
	}

	/// <summary>Sets and remembers <paramref name="section"/>'s state.</summary>
	public async Task SetCollapsedAsync(string section, bool collapsed)
	{
		_known[section] = collapsed;
		await js.SetItemAsync(BrowserStore.Local, KeyPrefix + section, collapsed ? "1" : "0");
		Changed?.Invoke(section);
	}
}
