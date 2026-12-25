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
		using var frame = new Pinned(picture);
		using var written = frame.Pixels.Encode(Options(painted));
		return written?.ToArray() ?? throw Unwritten(picture);
	}

	public byte[] Write(IReadOnlyList<TilePicture> frames, TimeSpan each, bool painted)
	{
		var pinned = new List<Pinned>(frames.Count);
		try
		{
			pinned.AddRange(frames.Select(frame => new Pinned(frame)));
			using var written = SKWebpEncoder.EncodeAnimated([.. pinned.Select(frame => new SKWebpEncoderFrame(frame.Pixels, each))], Options(painted));
			return written?.ToArray() ?? throw Unwritten(frames[0]);
		}
		finally
		{
			pinned.ForEach(frame => frame.Dispose());
		}
	}

	// For a lossless picture, this number sets how much time the encoder spends on making the file smaller. A higher number saves little more.
	private static SKWebpEncoderOptions Options(bool painted) =>
		painted ? new(SKWebpEncoderCompression.Lossy, 88) : new(SKWebpEncoderCompression.Lossless, 25);

	private static InvalidOperationException Unwritten(TilePicture picture) =>
		new($"A picture of {picture.Width} by {picture.Height} could not be written as WebP.");

	/// <summary>A picture's pixels, pinned in memory while Skia reads them.</summary>
	private sealed class Pinned : IDisposable
	{
		private GCHandle _held;

		public Pinned(TilePicture picture)
		{
			_held = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
			Pixels = new(new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), _held.AddrOfPinnedObject());
		}

		public SKPixmap Pixels { get; }

		public void Dispose()
		{
			Pixels.Dispose();
			_held.Free();
		}
	}
}
