using BenchmarkDotNet.Configs;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using SharpMUSH.Database.Lightning;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using YamlDotNet.RepresentationModel;

namespace SharpMUSH.Benchmarks;

/// <summary>
/// An attribute value between the store's bytes and a <see cref="MString"/>: decompressed with the bundled
/// dictionary and read, and written and compressed. <c>Strings</c> is how the store did it through a string (decode
/// the UTF-8, parse it to check its shape, parse it again to read it; serialise to a string and encode it), and
/// <c>Bytes</c> how it does now (one parse of the UTF-8; JSON written as UTF-8). The values are drawn from
/// the bundled packages' attributes, as <c>tools/BundledDictionaries</c> collects them, plain and with colour on every
/// fourth word.
/// </summary>
[BenchmarkCategory("Database Read", "Lightning")]
[Config(typeof(AdaptiveBenchmarkConfig))]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class AttributeValueStorageBenchmarks
{
	/// <summary>How many values are drawn. Fixed, so a package that gains or loses attributes does not change the amount of work.</summary>
	private const int Values = 6714;

	[Params("plain", "coloured")] public string Kind { get; set; } = "plain";

	private MString[] _values = [];
	private byte[][] _stored = [];
	private DictionaryCodec? _codec;

	[GlobalSetup]
	public void Setup()
	{
		if (!MarkupRegistry.IsConfigured) MarkupRegistry.Default = MarkupRegistry.Empty.WithAnsi().WithHtml();
		var strings = PackageAttributes();
		if (strings.Count < Values) throw new InvalidOperationException($"Found {strings.Count} package attributes, fewer than {Values}.");
		new Random(20261104).Shuffle(CollectionsMarshal.AsSpan(strings));
		_values = [.. strings.Take(Values).Select(value => Kind == "plain" ? MString.Plain(value) : Coloured(value))];
		_codec = new DictionaryCodec(LightningDatabase.AttributeValues.Bundled);
		_stored = [.. _values.Select(value => Store(LightningDatabase.AttributeValueJson(value)))];
	}

	[Benchmark(Baseline = true, OperationsPerInvoke = Values)]
	[BenchmarkCategory("Read")]
	public int ReadStrings()
	{
		var length = 0;
		foreach (var stored in _stored) length += StoredMarkup.Read(Keys.ReadStr(Plain(stored))).Value.Length;
		return length;
	}

	[Benchmark(OperationsPerInvoke = Values)]
	[BenchmarkCategory("Read")]
	public int ReadBytes()
	{
		var length = 0;
		foreach (var stored in _stored) length += StoredMarkup.ReadUtf8(Plain(stored)).Value.Length;
		return length;
	}

	[Benchmark(Baseline = true, OperationsPerInvoke = Values)]
	[BenchmarkCategory("Write")]
	public int WriteStrings()
	{
		var length = 0;
		foreach (var value in _values) length += Store(Keys.Str(MarkupTextSerializer.Serialize(value))).Length;
		return length;
	}

	[Benchmark(OperationsPerInvoke = Values)]
	[BenchmarkCategory("Write")]
	public int WriteBytes()
	{
		var length = 0;
		foreach (var value in _values) length += Store(LightningDatabase.AttributeValueJson(value)).Length;
		return length;
	}

	/// <summary>What the store keeps for a value's JSON: itself when short, else compressed with the bundled dictionary.</summary>
	private byte[] Store(byte[] json) => json.Length < LightningDatabase.AttributeValues.MinBytes ? json : _codec!.Compress(json, 0);

	private byte[] Plain(byte[] stored) => stored[0] == 0x01 ? _codec!.Decompress(stored.AsSpan(3))! : stored;

	private static MString Coloured(string value)
	{
		var words = value.Split(' ');
		var parts = new List<MString>();
		for (var i = 0; i < words.Length; i++)
		{
			if (i > 0) parts.Add(MString.Plain(" "));
			parts.Add(i % 4 == 1
				? MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Xterm((byte)(16 + i % 200)), bold: i % 8 == 1), words[i])
				: MString.Plain(words[i]));
		}
		return MarkupText.Concat(parts);
	}

	private static List<string> PackageAttributes()
	{
		var directory = new DirectoryInfo(AppContext.BaseDirectory);
		while (directory is not null && !Directory.Exists(Path.Join(directory.FullName, "examples", "packages"))) directory = directory.Parent;
		if (directory is null) throw new InvalidOperationException("No examples/packages above the benchmark's directory.");

		var random = new Random(20261104);
		var found = new List<string>();
		foreach (var file in Directory.GetFiles(Path.Join(directory.FullName, "examples", "packages"), "package.yaml", SearchOption.AllDirectories)
			.Order(StringComparer.Ordinal))
		{
			var yaml = new YamlStream();
			using var reader = new StringReader(File.ReadAllText(file));
			yaml.Load(reader);
			foreach (var document in yaml.Documents) Collect(document.RootNode, found);
		}

		return [.. found.Select(value => Regex.Replace(value, @"\{\{[^}]+\}\}", _ => $"#{random.Next(10, 5000)}"))];
	}

	private static void Collect(YamlNode node, List<string> found)
	{
		switch (node)
		{
			case YamlMappingNode mapping:
				foreach (var (key, value) in mapping.Children)
				{
					if (key is YamlScalarNode { Value: "attributes" } && value is YamlMappingNode attributes)
						found.AddRange(attributes.Children.Values.Select(Value).OfType<string>());
					else Collect(value, found);
				}
				break;
			case YamlSequenceNode sequence:
				foreach (var child in sequence.Children) Collect(child, found);
				break;
		}
	}

	private static string? Value(YamlNode node) => node switch
	{
		YamlScalarNode scalar => scalar.Value,
		YamlMappingNode mapping when mapping.Children.TryGetValue(new YamlScalarNode("value"), out var value) => (value as YamlScalarNode)?.Value,
		_ => null
	};
}
