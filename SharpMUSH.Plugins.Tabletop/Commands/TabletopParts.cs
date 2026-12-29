using System.Globalization;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// An address in numbers: <c>5</c> is a tabletop, <c>5/2</c> a stage of it, and <c>5/2/7</c> a token on that stage. What follows the numbers is
/// kept apart: <c>5/2/7/bar/HP</c> is the token 5/2/7, and <c>bar/HP</c>.
/// </summary>
/// <param name="Game">The number of the tabletop.</param>
/// <param name="Stage">The number of the stage; null for the address of a tabletop.</param>
/// <param name="Token">The number of the token; null for the address of a tabletop or a stage.</param>
/// <param name="Rest">What follows the address; empty when nothing does.</param>
public sealed record TabletopAddress(string Game, string? Stage, string? Token, string Rest)
{
	/// <summary>Reads an address, and what follows it; null when the text doesn't begin with a number.</summary>
	public static TabletopAddress? Parse(string text)
	{
		var parts = text.Split('/', StringSplitOptions.TrimEntries);
		var numbers = parts.Take(3).TakeWhile(part => part.Length is > 0 and < 10 && part.All(char.IsAsciiDigit)).ToList();
		return numbers.Count == 0 ? null : new TabletopAddress(numbers[0], numbers.ElementAtOrDefault(1), numbers.ElementAtOrDefault(2), string.Join('/', parts.Skip(numbers.Count)));
	}
}

/// <summary>What an address named: as much of it as there is, or why there isn't.</summary>
/// <param name="Game">The tabletop.</param>
/// <param name="Stage">The stage, for the address of a stage or a token.</param>
/// <param name="Token">The token, for the address of one.</param>
/// <param name="Rest">What followed the address.</param>
/// <param name="Why">What softcode is given when part of it is missing; null when all of it is there.</param>
public sealed record TabletopNamed(TabletopGame? Game, TabletopStage? Stage = null, TabletopToken? Token = null, string Rest = "", string? Why = null);

/// <summary>How the commands and the functions read what they are given.</summary>
public static class TabletopParts
{
	public const string NoTabletop = "#-1 NO SUCH TABLETOP", NoStage = "#-1 NO SUCH STAGE", NoToken = "#-1 NO SUCH TOKEN", NoPerson = "#-1 NO MATCH", BadPlace = "#-1 BAD PLACE";

	/// <summary>What a command answers in a game that has no tabletop.</summary>
	public const string Off = "This game has no tabletop. An administrator installs the tabletop package to have one.";

	/// <summary>The most characters the name of a bar has.</summary>
	public const int MostBarName = 20;

	/// <summary>The most characters the name of a condition has.</summary>
	public const int MostConditionName = 30;

	/// <summary>What an address names.</summary>
	public static TabletopNamed Find(TabletopService service, string text)
	{
		if (TabletopAddress.Parse(text) is not { } address || service.Get(address.Game) is not { } game) return new TabletopNamed(null, Why: NoTabletop);
		if (address.Stage is null) return new TabletopNamed(game, Rest: address.Rest);
		if (game.Stage(Plain(address.Stage)) is not { } stage) return new TabletopNamed(game, Why: NoStage);
		if (address.Token is null) return new TabletopNamed(game, stage, Rest: address.Rest);
		return stage.Token(Plain(address.Token)) is { } token ? new TabletopNamed(game, stage, token, address.Rest) : new TabletopNamed(game, stage, Why: NoToken);
	}

	/// <summary>A number without zeros before it, as ids are kept.</summary>
	private static string Plain(string number) => number.TrimStart('0') is { Length: > 0 } digits ? digits : "0";

	/// <summary>Reads <c>&lt;level&gt;[/&lt;reality&gt;]</c>; null when the level is no number. An empty text is level 0.</summary>
	public static (int Level, string? Reality)? Level(string text)
	{
		var parts = text.Split('/', 2, StringSplitOptions.TrimEntries);
		if (parts[0].Length == 0) return (0, null);
		return int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level) ? (level, parts is [_, { Length: > 0 } reality] ? reality : null) : null;
	}

	/// <summary>A square given as its column and its row.</summary>
	public static (int X, int Y)? Place(string across, string up) =>
		int.TryParse(across, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
		&& int.TryParse(up, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
		&& Math.Abs((long)x) < 1_000_000 && Math.Abs((long)y) < 1_000_000 ? (x, y) : null;

	/// <summary>What a door is to be, and whether the word says so: none is no door but the map's own.</summary>
	public static bool Door(string word, out TabletopDoorState? state)
	{
		var named = Enum.GetValues<TabletopDoorState>().Where(each => each.ToString().Equals(word, StringComparison.OrdinalIgnoreCase)).ToList();
		state = named.Count == 1 ? named[0] : null;
		return state is not null || word.Equals("none", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>A part in a tabletop by its word; null for any other word.</summary>
	public static TabletopPart? Part(string word) =>
		Enum.GetValues<TabletopPart>().Cast<TabletopPart?>().FirstOrDefault(each => TabletopService.Word(each).Equals(word, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// One of a token's <paramref name="bars"/> set to <c>12/20</c>, to <c>12</c> of what it could hold before, or by <c>+3</c> or <c>-3</c> to more or
	/// less than it was, down to 0 and up to its most; null when that is no amount.
	/// </summary>
	public static TabletopBar? Bar(IEnumerable<TabletopBar> bars, string name, string amount)
	{
		var known = bars.FirstOrDefault(bar => bar.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		var numbers = amount.Split('/', 2, StringSplitOptions.TrimEntries);
		if (!Number(numbers[0], out var now)) return null;
		if (numbers.Length == 1 && known is not null && numbers[0][0] is '+' or '-') now = Math.Clamp(known.Value + now, Math.Min(0, known.Value), Math.Max(known.Max, known.Value));
		var most = known?.Max ?? now;
		if (numbers.Length > 1 && !Number(numbers[1], out most)) return null;
		return most > 0 ? new TabletopBar(known?.Name ?? name, now, most, known?.Tone) : null;

		static bool Number(string text, out double number) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
	}
}
