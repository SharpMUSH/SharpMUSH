using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>The depth of pictures, and their height above the ground.</summary>
public sealed partial class TileSet
{
	/// <summary>Adds empty rows below a floating object, as many as it is high above the ground, and moves its lamps and smoke up with it.</summary>
	private static Cover Raised(Cover cover, int side)
	{
		if (cover.Spec.Float <= 0) return cover;
		var lowest = Enumerable.Range(0, cover.Picture.Pixels.Length).Where(at => cover.Picture.Pixels[at] != 0)
			.Select(at => at / cover.Picture.Width % cover.Height).DefaultIfEmpty(cover.Height - 1).Max();
		var height = lowest + 1 + (int)Math.Round(cover.Spec.Float * side);
		var up = height - cover.Height;
		var spec = cover.Spec with
		{
			Light = [.. cover.Spec.Light.Select(light => light with { Y = light.Y - up })],
			Smoke = cover.Spec.Smoke is { } smoke ? smoke with { At = [.. smoke.At.Select(at => at is null ? null : at with { Y = at.Y - up })] } : null,
		};
		return new(spec, Over(cover.Picture)) { Back = cover.Back is { } back ? Over(back) : null };

		Art Over(Art art)
		{
			var pixels = new int[art.Width * height * spec.Frames];
			for (var frame = 0; frame < spec.Frames; frame++)
				Array.Copy(art.Pixels, frame * cover.Height * art.Width, pixels, frame * height * art.Width, (lowest + 1) * art.Width);
			return new(art.Width, height * spec.Frames, pixels);
		}
	}

	/// <summary>
	/// The depths of a picture that stands on the ground, counted from its own front. A pixel's height is its row, counted from the bottom, less its depth.
	/// When a depth picture starts too far back, the foot of the object is under the ground, which then hides it. Each variant is moved forward until its
	/// foot is on the ground or its nearest pixel is at the front, so its parts keep their distances. The frames of a variant move together: a boat
	/// still rises and falls.
	/// </summary>
	/// <param name="height">How high each picture in it is.</param>
	private static Art Grounded(Art back, TileCoverSpec cover, int height)
	{
		if (cover.Float > 0) return back;
		var width = back.Width / cover.Variants;
		var pixels = (int[])back.Pixels.Clone();
		for (var variant = 0; variant < cover.Variants; variant++)
		{
			int[] own = [.. Enumerable.Range(0, pixels.Length).Where(at => at % back.Width / width == variant && back.Pixels[at] != 0)];
			if (own.Length == 0) continue;
			var under = own.GroupBy(at => at / back.Width / height).Max(frame => Under([.. frame.Select(Height).Order()]));
			var forward = Math.Min(under, own.Min(at => back.Pixels[at]) - 1);
			foreach (var at in own) pixels[at] -= forward;
		}

		return new(back.Width, back.Height, pixels);

		int Height(int at) => height - at / back.Width % height - back.Pixels[at];

		// A few stray pixels lower than all the rest do not lift the whole object.
		static int Under(int[] heights) => Math.Max(0, -heights[(int)(heights.Length * StrayPixels)]);
	}

	/// <summary>The part of a picture's pixels that may stay under the ground.</summary>
	private const double StrayPixels = 0.004;

	/// <summary>The depth of each pixel of a building that is <paramref name="deep"/> pixels deep: a front wall with a flat roof.</summary>
	/// <param name="width">How wide each picture in it is.</param>
	/// <param name="height">How high each picture in it is.</param>
	private static Art Walls(Art art, int width, int height, int deep)
	{
		var back = new Art(art.Width, art.Height, new int[art.Pixels.Length]);
		for (var top = 0; top < art.Height; top += height)
		{
			for (var left = 0; left < art.Width; left += width)
			{
				var peak = Enumerable.Range(0, height).FirstOrDefault(y => Enumerable.Range(0, width).Any(x => art.At(left + x, top + y) != 0));
				for (var y = peak; y < height; y++)
					for (var x = 0; x < width; x++)
						if (art.At(left + x, top + y) != 0) back.Pixels[(top + y) * art.Width + left + x] = Math.Max(0, Math.Min(deep, height - 1 - peak) - (y - peak)) + 1;
			}
		}

		return back;
	}
}
