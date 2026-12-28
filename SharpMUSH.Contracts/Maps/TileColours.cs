using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Maps;

/// <summary>
/// The colours of map pictures as <c>0xrrggbb</c>, and the ways one is made from another. The server and the portal's
/// palette editor both work them out here, so a palette looks the same before and after it is applied.
/// </summary>
[Experimental(PluginContractDiagnostics.Maps)]
public static class TileColours
{
	/// <summary>A colour in shadow.</summary>
	public static int Shaded(int colour) => Mix(colour, 0.68, 0, 0.70, 0, 0.80, 0);

	/// <summary>A colour at night, away from any lamp.</summary>
	/// <param name="even">Keeps it exact, for a smooth set.</param>
	public static int Dark(int colour, bool even = false) => Mix(colour, 0.38, 6, 0.40, 12, 0.38, 28, even);

	/// <summary>A colour at night beside a lamp.</summary>
	/// <param name="even">Keeps it exact, for a smooth set.</param>
	public static int Lamplit(int colour, bool even = false) => Mix(colour, 0.98, 10, 0.86, 4, 0.62, 0, even);

	/// <summary>A colour made from another, rounded to the 32 steps a channel the pictures of the time had unless it is to be exact.</summary>
	private static int Mix(int colour, double r, int addR, double g, int addG, double b, int addB, bool even = false)
	{
		int Step(double value)
		{
			if (even) return (int)Math.Round(Math.Clamp(value, 0, 255));
			var five = (int)Math.Clamp(value, 0, 255) >> 3;
			return five << 3 | five >> 2;
		}

		return Step((colour >> 16) * r + addR) << 16 | Step((colour >> 8 & 255) * g + addG) << 8 | Step((colour & 255) * b + addB);
	}

	/// <summary>A list of colours as a palette carries it: <c>rrggbb</c> for each, one after another.</summary>
	public static string Join(IEnumerable<int> colours) => string.Concat(colours.Select(Hex));

	/// <summary>The colours <see cref="Join"/> wrote.</summary>
	public static int[] Split(string colours) => [.. Enumerable.Range(0, colours.Length / 6).Select(at => Convert.ToInt32(colours.Substring(at * 6, 6), 16))];

	public static string Hex(int colour) => colour.ToString("x6", System.Globalization.CultureInfo.InvariantCulture);

	/// <summary>The colour <paramref name="text"/> writes as <c>#rrggbb</c> or <c>#rgb</c>, the # optional; null when it writes none.</summary>
	public static int? Read(string? text)
	{
		var digits = text.AsSpan().Trim();
		if (digits is ['#', ..]) digits = digits[1..];
		if (digits.Length is not (3 or 6)) return null;
		var colour = 0;
		foreach (var digit in digits)
		{
			if (!char.IsAsciiHexDigit(digit)) return null;
			var value = Convert.ToInt32(digit.ToString(), 16);
			colour = digits.Length == 3 ? colour << 8 | value * 17 : colour << 4 | value;
		}

		return colour;
	}

	/// <summary>A colour in Oklab, where the same step looks as large in every hue: lightness 0 to 1, and two axes of hue.</summary>
	internal readonly record struct Lab(double L, double A, double B)
	{
		public static Lab Of(int colour)
		{
			var (r, g, b) = (Linear(colour >> 16), Linear(colour >> 8 & 255), Linear(colour & 255));
			var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
			var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
			var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
			return new(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
				0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
		}

		public int ToColour()
		{
			var (l, m, s) = (L + 0.3963377774 * A + 0.2158037573 * B, L - 0.1055613458 * A - 0.0638541728 * B, L - 0.0894841775 * A - 1.2914855480 * B);
			(l, m, s) = (l * l * l, m * m * m, s * s * s);
			return Channel(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s) << 16
				| Channel(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s) << 8
				| Channel(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
		}

		public double Distance(Lab other) => (L - other.L) * (L - other.L) + (A - other.A) * (A - other.A) + (B - other.B) * (B - other.B);

		private static double Linear(int part) => part <= 10 ? part / 255.0 / 12.92 : Math.Pow((part / 255.0 + 0.055) / 1.055, 2.4);

		private static int Channel(double linear) =>
			(int)Math.Round(255 * Math.Clamp(linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055, 0, 1));
	}
}
