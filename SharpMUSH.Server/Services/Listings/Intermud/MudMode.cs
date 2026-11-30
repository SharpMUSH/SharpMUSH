using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace SharpMUSH.Server.Services.Listings.Intermud;

/// <summary>
/// Intermud-3's wire format: a 4-byte big-endian length, then one LPC value written as text and ended
/// with a NUL. Values are strings, integers, arrays <c>({ a, b, })</c> and mappings <c>([ k: v, ])</c>;
/// <c>0</c> stands for an absent string, array or mapping.
/// </summary>
/// <remarks>
/// Read as .NET values: <see cref="string"/>, <see cref="long"/>, <see cref="double"/>,
/// <see cref="List{T}"/> of object, and <see cref="Dictionary{TKey,TValue}"/> of object to object.
/// Written from the same (a mapping may be keyed by string or object), plus <see cref="int"/> and
/// <see cref="bool"/> (as 1 or 0).
/// </remarks>
public static class MudMode
{
	/// <summary>The largest packet read; the router's mud list runs to about 64 KiB.</summary>
	public const int MaxPacketBytes = 4 * 1024 * 1024;

	/// <summary>The deepest nesting read; Intermud-3 packets nest three or four levels.</summary>
	public const int MaxDepth = 32;

	/// <summary>One value as the bytes written on the socket, length prefix included.</summary>
	public static byte[] Frame(object? value)
	{
		var text = Write(value);
		var body = Encoding.UTF8.GetByteCount(text) + 1;
		var bytes = new byte[4 + body];
		BinaryPrimitives.WriteInt32BigEndian(bytes, body);
		Encoding.UTF8.GetBytes(text, bytes.AsSpan(4));
		return bytes;
	}

	/// <summary>One value as LPC text.</summary>
	public static string Write(object? value)
	{
		var builder = new StringBuilder();
		Write(builder, value);
		return builder.ToString();
	}

	private static void Write(StringBuilder builder, object? value)
	{
		switch (value)
		{
			case null:
				builder.Append('0');
				break;
			case string text:
				builder.Append('"');
				foreach (var c in text)
				{
					builder.Append(c switch
					{
						'"' => "\\\"",
						'\\' => "\\\\",
						'\n' => "\\n",
						'\r' => "\\r",
						'\t' => "\\t",
						_ => c.ToString()
					});
				}

				builder.Append('"');
				break;
			case bool flag:
				builder.Append(flag ? '1' : '0');
				break;
			case int or long:
				builder.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
				break;
			case double number:
				builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
				break;
			case System.Collections.IDictionary map:
				builder.Append("([");
				foreach (System.Collections.DictionaryEntry entry in map)
				{
					Write(builder, entry.Key);
					builder.Append(':');
					Write(builder, entry.Value);
					builder.Append(',');
				}

				builder.Append("])");
				break;
			case IEnumerable<object?> items:
				builder.Append("({");
				foreach (var item in items)
				{
					Write(builder, item);
					builder.Append(',');
				}

				builder.Append("})");
				break;
			default:
				throw new ArgumentException($"MudMode cannot write a {value.GetType().Name}.", nameof(value));
		}
	}

	/// <summary>Reads one LPC value from a packet body, its trailing NUL optional.</summary>
	/// <returns>The value, or null when the text is not one LPC value.</returns>
	public static object? Read(string text)
	{
		var reader = new Reader(text.TrimEnd('\0'));
		try
		{
			var value = reader.Value();
			reader.SkipSpace();
			return reader.AtEnd ? value : null;
		}
		catch (FormatException)
		{
			return null;
		}
	}

	/// <summary>Reads one framed packet from <paramref name="stream"/>.</summary>
	/// <returns>The packet's value, or null at the end of the stream.</returns>
	/// <exception cref="InvalidDataException">The length is out of bounds, or the body is not one LPC value.</exception>
	public static async ValueTask<object?> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
	{
		var header = new byte[4];
		if (!await FillAsync(stream, header, cancellationToken))
		{
			return null;
		}

		var length = BinaryPrimitives.ReadInt32BigEndian(header);
		if (length is <= 0 or > MaxPacketBytes)
		{
			throw new InvalidDataException($"An Intermud-3 packet claimed {length} bytes.");
		}

		var body = new byte[length];
		if (!await FillAsync(stream, body, cancellationToken))
		{
			return null;
		}

		// Routers relay what muds send, which is mostly Latin-1; UTF-8 reads that as replacement
		// characters in names rather than failing the whole packet.
		return Read(Encoding.UTF8.GetString(body)) ?? throw new InvalidDataException("An Intermud-3 packet was not one LPC value.");
	}

	private static async ValueTask<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
	{
		var read = 0;
		while (read < buffer.Length)
		{
			var count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
			if (count == 0)
			{
				return false;
			}

			read += count;
		}

		return true;
	}

	private sealed class Reader(string text)
	{
		private int _at;
		private int _depth;

		public bool AtEnd => _at >= text.Length;

		public void SkipSpace()
		{
			while (!AtEnd && char.IsWhiteSpace(text[_at]))
			{
				_at++;
			}
		}

		public object? Value()
		{
			SkipSpace();
			if (AtEnd)
			{
				throw new FormatException("Expected a value.");
			}

			return text[_at] switch
			{
				'"' => String(),
				'(' when Peek(1) == '{' => Array(),
				'(' when Peek(1) == '[' => Mapping(),
				_ => Number()
			};
		}

		private char Peek(int offset) => _at + offset < text.Length ? text[_at + offset] : '\0';

		private string String()
		{
			_at++;
			var builder = new StringBuilder();
			while (!AtEnd && text[_at] != '"')
			{
				if (text[_at] == '\\' && _at + 1 < text.Length)
				{
					_at++;
					builder.Append(text[_at] switch
					{
						'n' => '\n',
						'r' => '\r',
						't' => '\t',
						var other => other
					});
				}
				else
				{
					builder.Append(text[_at]);
				}

				_at++;
			}

			if (AtEnd)
			{
				throw new FormatException("An unterminated string.");
			}

			_at++;
			return builder.ToString();
		}

		private void Enter()
		{
			if (++_depth > MaxDepth)
			{
				throw new FormatException("Nested too deeply.");
			}
		}

		private List<object?> Array()
		{
			Enter();
			_at += 2;
			var items = new List<object?>();
			while (true)
			{
				SkipSpace();
				if (Peek(0) == '}' && Peek(1) == ')')
				{
					_at += 2;
					_depth--;
					return items;
				}

				items.Add(Value());
				SkipSpace();
				if (Peek(0) == ',')
				{
					_at++;
				}
				else if (!(Peek(0) == '}' && Peek(1) == ')'))
				{
					throw new FormatException("Expected , or }) in an array.");
				}
			}
		}

		private Dictionary<object, object?> Mapping()
		{
			Enter();
			_at += 2;
			var map = new Dictionary<object, object?>();
			while (true)
			{
				SkipSpace();
				if (Peek(0) == ']' && Peek(1) == ')')
				{
					_at += 2;
					_depth--;
					return map;
				}

				var key = Value() ?? throw new FormatException("A mapping key was 0.");
				SkipSpace();
				if (Peek(0) != ':')
				{
					throw new FormatException("Expected : in a mapping.");
				}

				_at++;
				map[key] = Value();
				SkipSpace();
				if (Peek(0) == ',')
				{
					_at++;
				}
				else if (!(Peek(0) == ']' && Peek(1) == ')'))
				{
					throw new FormatException("Expected , or ]) in a mapping.");
				}
			}
		}

		private object Number()
		{
			var start = _at;
			if (Peek(0) == '-')
			{
				_at++;
			}

			while (!AtEnd && (char.IsAsciiDigit(text[_at]) || text[_at] is '.' or 'e' or 'E' or '+' or '-'))
			{
				_at++;
			}

			var token = text[start.._at];
			if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
			{
				return whole;
			}

			return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
				? number
				: throw new FormatException($"Not a number: '{token}'.");
		}
	}
}
