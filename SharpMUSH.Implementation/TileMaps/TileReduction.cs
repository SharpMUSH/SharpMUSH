namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Finds few colours for a picture of many: its colours are split into boxes, the widest of the fullest first, and each box's mean stands for it.</summary>
internal static class TileReduction
{
	/// <summary>At most <paramref name="most"/> colours, as <c>0xrrggbb</c>, for the pixels given; always the same ones for the same pixels.</summary>
	public static int[] Reduce(IEnumerable<int> pixels, int most)
	{
		var counted = pixels.CountBy(colour => colour).Select(entry => (Colour: entry.Key, Count: (long)entry.Value)).OrderBy(entry => entry.Colour).ToArray();
		if (counted.Length <= most) return [.. counted.Select(entry => entry.Colour)];
		var boxes = new List<(int From, int To, int Shift, double Weight)> { Box(0, counted.Length) };
		while (boxes.Count < most)
		{
			var at = 0;
			for (var i = 1; i < boxes.Count; i++) if (boxes[i].Weight > boxes[at].Weight) at = i;
			var (from, to, shift, weight) = boxes[at];
			if (weight <= 0) break;
			Array.Sort(counted, from, to - from, Comparer<(int Colour, long Count)>.Create((a, b) =>
				(a.Colour >> shift & 255, a.Colour).CompareTo((b.Colour >> shift & 255, b.Colour))));
			var half = Total(from, to) / 2;
			var middle = from + 1;
			for (var sum = counted[from].Count; middle < to - 1 && sum < half; middle++) sum += counted[middle].Count;
			boxes[at] = Box(from, middle);
			boxes.Add(Box(middle, to));
		}

		return [.. boxes.Select(box => Mean(box.From, box.To)).Distinct()];

		long Total(int from, int to) => counted.AsSpan(from, to - from).ToArray().Sum(entry => entry.Count);

		(int, int, int, double) Box(int from, int to)
		{
			var (widest, spread) = (0, 0);
			foreach (var shift in (ReadOnlySpan<int>)[8, 16, 0])
			{
				var (least, largest) = (255, 0);
				for (var i = from; i < to; i++) (least, largest) = (Math.Min(least, counted[i].Colour >> shift & 255), Math.Max(largest, counted[i].Colour >> shift & 255));
				if (largest - least > spread) (widest, spread) = (shift, largest - least);
			}

			return (from, to, widest, spread * Math.Sqrt(Total(from, to)));
		}

		int Mean(int from, int to)
		{
			var (red, green, blue, count) = (0L, 0L, 0L, 0L);
			for (var i = from; i < to; i++)
			{
				var (colour, times) = counted[i];
				(red, green, blue, count) = (red + (colour >> 16) * times, green + (colour >> 8 & 255) * times, blue + (colour & 255) * times, count + times);
			}

			return (int)(red / count) << 16 | (int)(green / count) << 8 | (int)(blue / count);
		}
	}
}
