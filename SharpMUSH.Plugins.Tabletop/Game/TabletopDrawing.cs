using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Plugins.World;

namespace SharpMUSH.Plugins.Tabletop.Game;

/// <summary>
/// Draws a tabletop with letters, for a client without pictures. A square map's walls and doors are lines between its squares: <c>|</c> and
/// <c>---</c> a wall, <c>+</c> a shut door, <c>'</c> an open one. A token is its number, the commonest land is <c>.</c>, and a square nobody sees is blank. A line below says
/// what the letters are.
/// </summary>
public static class TabletopDrawing
{
	/// <summary>The furthest a drawing reaches from its centre.</summary>
	public const int MostRadius = 12;

	/// <summary>How long the line that explains the letters may be.</summary>
	private const int MostLetters = 78;

	/// <summary>A drawing without the empty lines above and below it and the empty columns at its left.</summary>
	private static string Trimmed(string drawing)
	{
		var lines = drawing.Split('\n').SkipWhile(string.IsNullOrWhiteSpace).Reverse().SkipWhile(string.IsNullOrWhiteSpace).Reverse().ToList();
		var indent = lines.Where(line => line.Length > 0).Select(line => line.TakeWhile(letter => letter == ' ').Count()).DefaultIfEmpty(0).Min();
		return string.Join('\n', lines.Select(line => line.Length > indent ? line[indent..] : ""));
	}

	/// <param name="board">The ground round the centre.</param>
	/// <param name="tokens">The tokens the reader sees, as large as they are.</param>
	/// <param name="seen">The squares they see; null when nothing is kept from them.</param>
	/// <param name="secrets">Whether they are shown secret doors.</param>
	public static string Text(TabletopBoard board, IEnumerable<TabletopToken> tokens, IReadOnlySet<(int X, int Y)>? seen, int x, int y, int radius, bool secrets)
	{
		var standing = new Dictionary<(int X, int Y), string>();
		foreach (var token in tokens) foreach (var square in token.Squares()) standing[square] = token.Id;
		var hex = MapSpaces.IsHex(board.Ground.Space);
		var land = new Dictionary<(int X, int Y), WorldGroundPlace>();
		foreach (var (dx, dy) in from dx in Enumerable.Range(-radius, 2 * radius + 1)
														 from dy in Enumerable.Range(-radius, 2 * radius + 1)
														 where !hex || Library.Maps.MapSight.Distance(board.Ground.Space, dx, dy) <= radius
														 select (dx, dy))
		{
			if (board.Ground.Place(x + dx, y + dy) is { Hidden: false } place && (seen?.Contains((x + dx, y + dy)) ?? true)) land[(x + dx, y + dy)] = place;
		}
		var commonest = land.Values.GroupBy(place => place.Glyph).OrderByDescending(kind => kind.Count()).ThenBy(kind => kind.Key).FirstOrDefault()?.Key;
		return string.Join("\n\n", new[] { Trimmed(hex ? Hex() : Square()), Letters() }.Where(part => part.Length > 0));

		string Letter(WorldGroundPlace place) => place.Glyph == commonest ? "." : place.Glyph;

		string Place(int atX, int atY) => standing.GetValueOrDefault((atX, atY)) ?? (land.TryGetValue((atX, atY), out var place) ? Letter(place) : "");

		// What each letter means, the commonest first, as many as fit a line.
		string Letters()
		{
			var line = "";
			foreach (var kind in land.Values.GroupBy(Letter).OrderByDescending(kind => kind.Count()))
			{
				var meaning = $"{kind.Key} {kind.First().Label}";
				if (line.Length + meaning.Length + 3 > MostLetters) break;
				line += line.Length == 0 ? meaning : "   " + meaning;
			}
			return line;
		}

		string Square()
		{
			var text = new StringBuilder();
			for (var row = y + radius; row >= y - radius; row--)
			{
				if (row < y + radius) Line(row);
				for (var column = x - radius; column <= x + radius; column++)
				{
					text.Append(Place(column, row).PadLeft(2));
					if (column < x + radius) text.Append(Mark(column, row, 1, 0) ?? ' ');
				}
				Break();
			}
			return text.ToString().TrimEnd('\n');

			// What stands between a row and the one north of it. A row of nothing but open sides is left out, so open land takes no more room than it needs.
			void Line(int row)
			{
				var marks = Enumerable.Range(x - radius, 2 * radius + 1).Select(column => Mark(column, row, 0, 1)).ToList();
				if (marks.TrueForAll(mark => mark is null)) return;
				text.AppendJoin(' ', marks.Select(mark => mark switch
				{
					null => "  ",
					'|' => "--",
					var door => $"{door}{door}",
				}));
				Break();
			}

			void Break()
			{
				while (text.Length > 0 && text[^1] == ' ') text.Length--;
				text.Append('\n');
			}
		}

		// A side's mark, when somebody who sees one of its places is told of it.
		char? Mark(int atX, int atY, int dx, int dy)
		{
			if (seen is not null && !seen.Contains((atX, atY)) && !seen.Contains((atX + dx, atY + dy))) return null;
			var side = board.Ground.Side(atX, atY, dx, dy);
			return board.Door(atX, atY, dx, dy) switch
			{
				TabletopDoorState.Open => '\'',
				TabletopDoorState.Closed or TabletopDoorState.Locked => '+',
				TabletopDoorState.Secret when secrets => 'S',
				TabletopDoorState.Secret => '|',
				_ => side.Kind == WorldGroundSideKind.Wall ? '|' : null,
			};
		}

		// Half a row up or down for each column (or half a column for each row on a pointy-topped map), as the hexagons lie.
		string Hex()
		{
			var flat = board.Ground.Space == MapSpaces.Hex;
			var rows = new SortedDictionary<int, SortedDictionary<int, string>>(Comparer<int>.Create((one, other) => other.CompareTo(one)));
			foreach (var (dx, dy) in from dx in Enumerable.Range(-radius, 2 * radius + 1)
															 from dy in Enumerable.Range(-radius, 2 * radius + 1)
															 where Library.Maps.MapSight.Distance(board.Ground.Space, dx, dy) <= radius
															 select (dx, dy))
			{
				var (row, column) = flat ? (2 * dy + dx, 3 * (dx + radius)) : (dy, 2 * (2 * dx + dy) + 4 * radius);
				if (!rows.TryGetValue(row, out var line)) rows[row] = line = [];
				line[column] = Place(x + dx, y + dy);
			}
			return string.Join('\n', rows.Values.Select(line =>
			{
				var text = new StringBuilder();
				foreach (var (column, place) in line) text.Append(' ', Math.Max(0, column + 2 - place.Length - text.Length)).Append(place);
				return text.ToString().TrimEnd();
			}));
		}
	}
}
