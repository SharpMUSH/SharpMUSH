using System.Globalization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>What <c>@tabletop</c>, <c>@token</c> and the functions share: finding what someone names.</summary>
public static class TabletopParts
{
	public const string NoTabletop = "#-1 NO SUCH TABLETOP", NoToken = "#-1 NO SUCH TOKEN", BadPlace = "#-1 BAD PLACE",
		DoorStates = "A door is closed, open, locked, secret or none.";

	public static ValueTask<AnySharpObject> ExecutorAsync(IMUSHCodeParser parser) =>
		parser.CurrentState.KnownExecutorObject(parser.ServiceProvider.GetRequiredService<IMediator>());

	/// <summary>What a command answers in a game that has no tabletop.</summary>
	public const string Off = "This game has no tabletop. An administrator installs the tabletop package to have one.";

	/// <summary>
	/// The tabletop <paramref name="id"/> names, when the reader may look at it. Named by nothing, it is the newest one they have a part in.
	/// </summary>
	public static async ValueTask<TabletopGame?> GameAsync(TabletopService service, AnySharpObject reader, string id)
	{
		if (id.Length > 0) return service.Get(id) is { } named && await service.MayLookAsync(reader, named) ? named : null;
		var who = reader.Object().DBRef.ToString();
		return service.List().FirstOrDefault(game => game.Storyteller == who || game.Tokens.Any(token => !token.Hidden && token.Character == who));
	}

	/// <summary>
	/// Reads <c>[&lt;tabletop&gt;/]&lt;token&gt;</c>: the tabletop, and the token by its number, its name, or the beginning of its name. Without a token it is the
	/// reader's own.
	/// </summary>
	public static async ValueTask<(TabletopGame? Game, TabletopToken? Token)> TokenAsync(TabletopService service, TabletopSight sight, AnySharpObject reader, string text)
	{
		var parts = text.Split('/', 2, StringSplitOptions.TrimEntries);
		var (id, name) = parts is [var first, var second] ? (first, second) : ("", parts[0]);
		if (await GameAsync(service, reader, id) is not { } game) return (null, null);
		var seen = await sight.SeenAsync(game, reader.Object().DBRef, await service.RunsAsync(reader, game));
		return (game, Token(game, seen, reader, name));
	}

	public static TabletopToken? Token(TabletopGame game, TabletopSeen seen, AnySharpObject reader, string name)
	{
		if (name.Length == 0 || name.Equals("me", StringComparison.OrdinalIgnoreCase)) return game.Tokens.FirstOrDefault(token => seen.Tokens.Contains(token.Id) && token.Character == reader.Object().DBRef.ToString());
		var shown = game.Tokens.Where(token => seen.Tokens.Contains(token.Id)).ToList();
		return shown.FirstOrDefault(token => token.Id == name)
			?? shown.FirstOrDefault(token => token.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
			?? shown.FirstOrDefault(token => token.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>A square as <c>x,y</c>.</summary>
	public static (int X, int Y)? Place(string text) => text.Split(',', StringSplitOptions.TrimEntries) is [var across, var up]
		&& int.TryParse(across, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
		&& int.TryParse(up, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
		&& Math.Abs((long)x) < 1_000_000 && Math.Abs((long)y) < 1_000_000 ? (x, y) : null;

	/// <summary>The most characters the name of a bar has.</summary>
	public const int MostBarName = 20;

	/// <summary>What a door is to be, and whether the word says so: none is no door but the map's own.</summary>
	public static bool Door(string? word, out TabletopDoorState? state)
	{
		var named = Enum.GetValues<TabletopDoorState>().Where(each => each.ToString().Equals(word?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
		state = named.Count == 1 ? named[0] : null;
		return state is not null || string.Equals(word?.Trim(), "none", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>One of a token's <paramref name="bars"/> set to <c>12/20</c>, or to <c>12</c> of what it could hold before; null when that is no amount.</summary>
	public static TabletopBar? Bar(IEnumerable<TabletopBar> bars, string name, string amount)
	{
		var known = bars.FirstOrDefault(bar => bar.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		var numbers = amount.Split('/', 2, StringSplitOptions.TrimEntries);
		if (!Number(numbers[0], out var now)) return null;
		var most = known?.Max ?? now;
		if (numbers.Length > 1 && !Number(numbers[1], out most)) return null;
		return most > 0 ? new TabletopBar(known?.Name ?? name, now, most, known?.Tone) : null;

		static bool Number(string text, out double number) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
	}
}
