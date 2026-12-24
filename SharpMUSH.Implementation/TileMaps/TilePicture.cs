using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Pixels, four bytes each (red, green, blue, alpha), a row at a time from the top left.</summary>
public sealed record TilePicture(int Width, int Height, byte[] Pixels);

/// <summary>Reads and writes the pictures a tile set is drawn from and with. The server supplies one; drawing itself needs none.</summary>
public interface ITilePictureCodec
{
	/// <summary>The picture <paramref name="file"/> holds, PNG or WebP, or why it cannot be read.</summary>
	Result<TilePicture> Read(byte[] file);

	/// <summary>
	/// <paramref name="picture"/> as a WebP file. It keeps every pixel exactly, or when <paramref name="painted"/> every
	/// alpha exactly and the colours as near as the eye needs, which takes a fraction of the room.
	/// </summary>
	byte[] Write(TilePicture picture, bool painted = false);
}
