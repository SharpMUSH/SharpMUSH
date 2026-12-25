using System.Globalization;
using System.Text;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

public sealed partial class MapPictureService
{
	/// <summary>The marker <paramref name="viewer"/> has chosen for their own room on maps.</summary>
	public async Task<MapMarkerDto> MarkerAsync(AnySharpObject viewer)
	{
		return await MarkerAsync(await ChosenAsync(MapPreferences.MarkerAttribute),
			double.TryParse(await ChosenAsync(MapPreferences.MarkerSizeAttribute), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ? size : 1);

		async ValueTask<string> ChosenAsync(string attribute) =>
			await attributes.GetAttributeAsync(viewer, viewer, attribute, IAttributeService.AttributeMode.Read, parent: false) is SharpAttribute[] { Length: > 0 } chain
				? chain[^1].Value.ToPlainText()
				: "";
	}

	/// <summary>The marker that <paramref name="picture"/>, as <see cref="MapPreferences.Marker"/> has it, makes at <paramref name="size"/>.</summary>
	public async Task<MapMarkerDto> MarkerAsync(string picture, double size)
	{
		picture = picture.Trim();
		if (picture.Length > MapPreferences.MarkerLength) picture = "";
		var marker = new MapMarkerDto(picture, double.IsFinite(size) ? Math.Clamp(size, MapPreferences.LeastMarkerSize, MapPreferences.MostMarkerSize) : 1);
		if (picture.StartsWith('/') || picture.Contains("://", StringComparison.Ordinal)) return marker with { Address = picture, Smooth = true };
		if (TilePictureName.Read(picture) is not { } name || await tiles.FindAsync(name.Set) is not TileSet set) return marker;
		if (set.Covers.FirstOrDefault(cover => TileSet.PictureOf(cover) == name.Picture) is not { } cover || name.Variant > cover.Spec.Variants) return marker;

		var variant = Math.Max(0, name.Variant - 1);
		var frames = Math.Max(1, cover.Spec.Frames);
		var still = Drawn(1);
		Forget();
		return marker with
		{
			Address = frames > 1 ? Drawn(frames) : still,
			Still = still,
			Width = (double)cover.Width / set.Side,
			Height = (double)cover.Height / set.Side,
			Smooth = set.Smooth,
		};

		string Drawn(int count) => List(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{DrawingVersion}|marker|{set.Version}|{name.Picture}|{variant}|{count}")),
			() => count == 1
				? tiles.Write(Frame(set, cover, variant, 0), set.Smooth)
				: tiles.Write([.. Enumerable.Range(0, count).Select(frame => Frame(set, cover, variant, frame))], set.Smooth ? SmoothFrame : PixelFrame, set.Smooth));
	}

	/// <summary>One frame of a variant of <paramref name="cover"/>, in its set's own colours.</summary>
	private static TilePicture Frame(TileSet set, TileSet.Cover cover, int variant, int frame)
	{
		var picture = new TilePicture(cover.Width, cover.Height, new byte[cover.Width * cover.Height * 4]);
		for (var at = 0; at < cover.Width * cover.Height; at++)
		{
			if (cover.Picture.At(variant * cover.Width + at % cover.Width, frame * cover.Height + at / cover.Width) is not (not 0 and var pixel)) continue;
			var colour = set.Smooth ? pixel : 0xff << 24 | set.Palettes[0].Colours[pixel];
			var bytes = picture.Pixels.AsSpan(at * 4, 4);
			(bytes[0], bytes[1], bytes[2], bytes[3]) = ((byte)(colour >> 16), (byte)(colour >> 8), (byte)colour, (byte)(colour >>> 24));
		}

		return picture;
	}
}
