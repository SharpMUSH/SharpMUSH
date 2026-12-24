using System.Globalization;
using SharpMUSH.Library.API;

namespace SharpMUSH.Implementation.Common;

/// <summary>A type of room or place on a drawing: its name in the legend, the character it is drawn as, what the map calls it and its tone, if any.</summary>
public sealed record DrawnType(string Type, string Char, string Label, string? Tone)
{
	/// <summary>
	/// The type as <paramref name="entry"/> has it, drawn as its <c>CHAR</c>, else its icon when that is a character or two,
	/// else the first letter of its label or of its name: the first of them that is one column wide.
	/// </summary>
	public static DrawnType Of(MapLegendDto entry) => new(entry.Type,
		First(entry.Char, entry.Icon is { } icon && new StringInfo(icon).LengthInTextElements <= 2 ? icon : null,
			entry.Label.ToUpperInvariant(), entry.Type.ToUpperInvariant()), entry.Label, entry.Tone);

	/// <summary>A type the legend does not have.</summary>
	public static DrawnType Unlisted(string type) => new(type, First(type.ToUpperInvariant()), type, null);

	private static string First(params ReadOnlySpan<string?> texts)
	{
		foreach (var text in texts)
		{
			if (MapDrawings.Character(text) is { Length: > 0 } character) return character;
		}
		return " ";
	}
}

/// <summary>A room of a drawing, or a place of a world map.</summary>
/// <param name="Id">The room's dbref, or the place's id: <c>#120:1761800000000/3,1,0</c>.</param>
/// <param name="Char">The character it is drawn as: the mark for the centre, when there is one, else its type's.</param>
/// <param name="X">Where the map has it, with <paramref name="Y"/>: a picture map's points, any other's cells.</param>
/// <param name="Width">How many characters wide it is drawn, and <paramref name="Lines"/> how many lines tall.</param>
public sealed record DrawnRoom(string Id, DrawnType? Type, string Char, double X, double Y, int Width, int Lines)
{
	/// <summary>What it is called: the room's name; a place's own, that of the room standing on it, or its type's label.</summary>
	public required string Name { get; init; }

	/// <summary>The room that stands on a place, when one does.</summary>
	public string? Standing { get; init; }
}

/// <summary>An exit of a drawing, the exit the same way back when there is one, and a character its line is made of.</summary>
public sealed record DrawnExit(string Id, string? Back, char Char);

/// <summary>The markup of a room that no attribute draws: on its character, and on all of it.</summary>
public sealed record RoomLook(IMarkup? Character, IMarkup Room);

/// <summary>What a drawing is drawn around: a room of the map by its dbref, or a position on it.</summary>
public sealed record MapCentre
{
	public string? Room { get; private init; }
	public (double X, double Y, double Z) At { get; private init; }

	public static MapCentre OfRoom(string dbref) => new() { Room = dbref };
	public static MapCentre OfPosition(double x, double y, double z) => new() { At = (x, y, z) };
}

/// <summary>A map drawn as text.</summary>
public interface IMapDrawing
{
	/// <summary>How the map is drawn: one of <see cref="MapKinds"/> for its rooms, or <see cref="PlaceDrawing.Places"/> for its places.</summary>
	string Kind { get; }

	/// <summary>The level drawn: the one the centre is on.</summary>
	int Level { get; }

	/// <summary>The rooms or places drawn.</summary>
	IReadOnlyList<DrawnRoom> Rooms { get; }

	/// <summary>The rooms in view that are not drawn, because another is stored on their cell.</summary>
	IReadOnlyList<string> Hidden { get; }

	/// <summary>The rooms at each end of an exit that could not be drawn, both of them being in view.</summary>
	IReadOnlyList<(string From, string To)> Missed { get; }

	/// <summary>The types of what is drawn, by label.</summary>
	IReadOnlyList<DrawnType> Types { get; }

	/// <summary>The exits with a character in view, once for each character their line is made of.</summary>
	IReadOnlyList<DrawnExit> Strokes { get; }

	/// <summary>
	/// The drawing, lines joined by a new line, no wider or taller than asked for. <paramref name="rooms"/> draws a room its
	/// own way, fitted to its width and lines, and <paramref name="strokes"/> a character of an exit. A room with none has
	/// the markup <paramref name="looks"/> has for it.
	/// </summary>
	MString Text(IReadOnlyDictionary<string, MString>? rooms = null, IReadOnlyDictionary<DrawnExit, MString>? strokes = null,
		IReadOnlyDictionary<DrawnRoom, RoomLook>? looks = null);
}

/// <summary>What the drawings share.</summary>
internal static class MapDrawings
{
	/// <summary>The first character of <paramref name="text"/>; empty when there is none, or it is not one column wide.</summary>
	public static string Character(string? text) =>
		text is { Length: > 0 } && StringInfo.GetNextTextElement(text) is var first && MarkupText.Plain(first).DisplayWidth == 1 ? first : "";

	/// <summary>A room's character, with the markup <paramref name="looks"/> has for the room.</summary>
	public static MString Dressed(DrawnRoom room, IReadOnlyDictionary<DrawnRoom, RoomLook>? looks) =>
		looks?.GetValueOrDefault(room) is { } look ? MarkupText.Wrap(look.Room, Toned(room, look)) : MarkupText.Plain(room.Char);

	/// <summary>A room's character in the markup <paramref name="look"/> has for that alone.</summary>
	public static MString Toned(DrawnRoom room, RoomLook? look) =>
		look?.Character is { } tone ? MarkupText.Wrap(tone, MarkupText.Plain(room.Char)) : MarkupText.Plain(room.Char);

	/// <summary>The first cell shown on an axis: the lowest one when they all fit, else one that keeps the centre in the middle.</summary>
	public static int Edge(int centre, int cells, int lowest, int highest) =>
		highest - lowest < cells ? lowest : Math.Clamp(centre - cells / 2, lowest, highest - cells + 1);

	/// <summary>The lines of a drawing without the empty lines and columns around it; null is a character nothing is drawn at.</summary>
	public static MString Trimmed(MString?[][] lines)
	{
		var filled = lines.Select(line => (First: Array.FindIndex(line, Drawn), Last: Array.FindLastIndex(line, Drawn))).ToList();
		var (top, bottom) = (filled.FindIndex(line => line.First >= 0), filled.FindLastIndex(line => line.First >= 0));
		if (top < 0) return MarkupText.Empty;
		var indent = filled.Where(line => line.First >= 0).Min(line => line.First);
		return MarkupText.Join(MarkupText.Plain("\n"), Enumerable.Range(top, bottom - top + 1).Select(line => MarkupText.Join(MarkupText.Empty,
			lines[line].Take(filled[line].Last + 1).Skip(indent).Select(piece => piece ?? MarkupText.Space))));

		static bool Drawn(MString? piece) => piece is not null && !(piece.Text == " " && piece.Runs.Length == 0);
	}
}
