using System.Runtime.InteropServices;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library.DiscriminatedUnions;
using SkiaSharp;

namespace SharpMUSH.Server.Services;

/// <summary>Reads a tile set's pictures and writes the map's as WebP, with Skia.</summary>
public sealed class TilePictureCodec : ITilePictureCodec
{
	/// <summary>The widest and tallest a tile picture may be.</summary>
	private const int MaxSide = 2048;

	public Result<TilePicture> Read(byte[] file)
	{
		using var data = SKData.CreateCopy(file);
		using var codec = SKCodec.Create(data);
		if (codec is null) return new Error<string>("It is not a picture.");
		var size = codec.Info.Size;
		if (size.Width is 0 or > MaxSide || size.Height is 0 or > MaxSide) return new Error<string>($"It is larger than {MaxSide} by {MaxSide}.");
		using var bitmap = new SKBitmap(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
		if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return new Error<string>("It is not whole.");
		return new TilePicture(size.Width, size.Height, bitmap.GetPixelSpan().ToArray());
	}

	public byte[] Write(TilePicture picture, bool painted = false)
	{
		var pixels = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
		try
		{
			using var map = new SKPixmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul),
				pixels.AddrOfPinnedObject());
			// The quality of a lossless picture is how long to look for a smaller file; past this little is saved.
			using var written = map.Encode(painted ? new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, 88) : new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 25));
			return written?.ToArray() ?? throw new InvalidOperationException($"A picture of {picture.Width} by {picture.Height} could not be written as WebP.");
		}
		finally
		{
			pixels.Free();
		}
	}
}
