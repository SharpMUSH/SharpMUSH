using System.Security.Cryptography;
using System.Text.Json;

namespace SharpMUSH.Server.Services;

/// <summary>
/// SHA-256 over a value's JSON, written straight into the hash. The JSON never exists whole in memory, so a package full of
/// pictures costs no more than the picture being written.
/// </summary>
public static class JsonDigest
{
	/// <summary>The digest of <paramref name="value"/>'s JSON, as lowercase hex.</summary>
	public static string Of<T>(T value)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		Append(hash, value);
		return Convert.ToHexStringLower(hash.GetHashAndReset());
	}

	/// <summary>Adds <paramref name="value"/>'s JSON to <paramref name="hash"/>.</summary>
	public static void Append<T>(IncrementalHash hash, T value)
	{
		using var stream = new HashStream(hash);
		JsonSerializer.Serialize(stream, value);
	}

	/// <summary>A write-only stream that hashes what it is given and keeps none of it.</summary>
	private sealed class HashStream(IncrementalHash hash) : Stream
	{
		public override bool CanRead => false;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => hash.AppendData(buffer, offset, count);
		public override void Write(ReadOnlySpan<byte> buffer) => hash.AppendData(buffer);
	}
}
