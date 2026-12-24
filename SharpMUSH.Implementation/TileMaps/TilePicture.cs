using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Pixels, four bytes each (red, green, blue, alpha), a row at a time from the top left.</summary>
public sealed record TilePicture(int Width, int Height, byte[] Pixels);

/// <summary>Reads and writes the pictures a tile set is drawn from and with. The server supplies one; drawing itself needs none.</summary>
public interface ITilePictureCodec
{
	/// <summary>The PNG picture <paramref name="png"/>, or why it cannot be read.</summary>
	Result<TilePicture> Read(byte[] png);

	/// <summary><paramref name="picture"/> as a WebP file that keeps every pixel exactly.</summary>
	byte[] Write(TilePicture picture);
}
