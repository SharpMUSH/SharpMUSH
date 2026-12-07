using System.Text;
using System.Text.Json;

namespace SharpMUSH.Library.Models;

/// <summary>Persisted markup and its original serialization; inspection is deferred until a save decision.</summary>
public sealed record StoredMarkup
{
	private readonly Lazy<MarkupReadResult> _inspection;
	// A string read keeps its string; a UTF-8 read keeps a Lazy<string> that decodes its bytes only when something
	// asks. One field holds either, so an instance is the size it was before the UTF-8 read existed.
	private readonly object _serialized;
	public string Serialized => _serialized as string ?? ((Lazy<string>)_serialized).Value;
	public MarkupReadStatus Status => _inspection.Value.Status;
	public bool CanRewrite => _inspection.Value.CanRewrite;
	public IReadOnlyList<string> Diagnostics => _inspection.Value.Diagnostics;
	public MString Value { get; }

	private StoredMarkup(string serialized, MString value, Lazy<MarkupReadResult> inspection)
	{
		_serialized = serialized;
		Value = value;
		_inspection = inspection;
	}

	private StoredMarkup(Lazy<string> serialized, MString value, Lazy<MarkupReadResult> inspection)
	{
		_serialized = serialized;
		Value = value;
		_inspection = inspection;
	}

	/// <summary>Ordinary display read. Does not invoke codecs' write methods to assess rewrite safety.</summary>
	public static StoredMarkup Read(string serialized, MarkupRegistry? registry = null)
	{
		ValidateObject(serialized);
		var reader = registry ?? MarkupRegistry.Default;
		return new(serialized, MarkupTextSerializer.Deserialize(serialized, reader),
			new(() => MarkupTextSerializer.Inspect(serialized, reader)));
	}

	/// <summary>
	/// <see cref="Read(string, MarkupRegistry?)"/> for the UTF-8 a store holds, parsed once and without a string of it:
	/// <see cref="Serialized"/> is decoded only when something asks for it. A value that is not valid UTF-8, or does
	/// not begin as an object does, is read through <see cref="Read(string, MarkupRegistry?)"/>, so it reads (or
	/// fails) exactly as it does there.
	/// </summary>
	internal static StoredMarkup ReadUtf8(byte[] utf8, MarkupRegistry? registry = null)
	{
		ArgumentNullException.ThrowIfNull(utf8);
		if (!BeginsAsObject(utf8) || !System.Text.Unicode.Utf8.IsValid(utf8)) return Read(Encoding.UTF8.GetString(utf8), registry);

		// Valid UTF-8 that opens with '{' is an object once it parses at all; a malformed one throws JsonException
		// here as the string path's own parse does.
		var reader = registry ?? MarkupRegistry.Default;
		// Inspecting the string encodes it back to these same bytes, so the bytes are inspected directly.
		return new(new Lazy<string>(() => Encoding.UTF8.GetString(utf8)), MarkupTextSerializer.Deserialize(utf8, reader),
			new(() => MarkupTextSerializer.Inspect(utf8, reader)));
	}

	/// <summary>Whether the first byte past JSON whitespace opens an object.</summary>
	private static bool BeginsAsObject(ReadOnlySpan<byte> utf8)
	{
		var start = utf8.IndexOfAnyExcept(" \t\r\n"u8);
		return start >= 0 && utf8[start] == (byte)'{';
	}

	public static StoredMarkup Inspect(string serialized, MarkupRegistry? registry = null)
	{
		ValidateObject(serialized);
		var inspected = MarkupTextSerializer.Inspect(serialized, registry ?? MarkupRegistry.Default);
		if (inspected.Value is not { } value)
			throw new JsonException("Stored markup has no displayable value.");
		return new(serialized, value, new(() => inspected));
	}

	private static void ValidateObject(string serialized)
	{
		// A malformed row has no recoverable aggregate. Its display fallback must not become a copy.
		using var document = JsonDocument.Parse(serialized);
		if (document.RootElement.ValueKind != JsonValueKind.Object)
			throw new JsonException("Stored markup must be a JSON object.");
	}
}
