using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tools.HelpWiki;

/// <summary>What the tool writes for one <c>-help-wiki</c> package, or why it could not.</summary>
/// <param name="Package">The <c>-help-wiki</c> package's id.</param>
/// <param name="Files">Each file it writes, by its path inside the package directory.</param>
/// <param name="KeptBuiltIn">The topics that get no page, each with the reason.</param>
public sealed record HelpWikiOutput(string Package, IReadOnlyDictionary<string, string> Files, IReadOnlyList<string> KeptBuiltIn);

/// <summary>
/// Turns the <c>+help</c> topics of a package (its <c>HELP</c>, <c>SEE</c> and <c>LOCK</c> trees) into the wiki pages of its
/// <c>&lt;package&gt;-help-wiki</c> package. The topics are the original; the pages are never edited by hand.
/// </summary>
/// <remarks>
/// A topic gets no page when a page could not stand in for it: its text or its lock runs softcode. A page carries the lock
/// of its topic, of each topic above it and of the whole object.
/// </remarks>
public static partial class HelpWikiPages
{
	public const string Suffix = "-help-wiki";

	/// <summary>Everything below this line of a <c>-help-wiki</c> manifest is written by the tool.</summary>
	public const string Marker = "  # ---- Below this line, tools/HelpWiki writes one entry for each topic. ----";

	private sealed record Topic(string Source, string Path, string Name, string Slug, string Text, IReadOnlyList<string> Requires, IReadOnlyList<string> See);

	/// <summary>What another topic can point at.</summary>
	/// <param name="Name">The topic's name, without its source.</param>
	/// <param name="Page">Its page; null when it is built in only.</param>
	private sealed record Target(string Source, string Name, Topic? Page);

	/// <summary>The topics of every system with a <c>-help-wiki</c> package, by the directory of packages they were read from.</summary>
	private static readonly ConcurrentDictionary<string, IReadOnlyList<Target>> Targets = new(StringComparer.Ordinal);

	/// <summary>The ids of the <c>-help-wiki</c> packages in <paramref name="packages"/>, a directory of package directories.</summary>
	public static IReadOnlyList<string> PackagesIn(string packages) =>
		[.. Directory.EnumerateDirectories(packages, "*" + Suffix)
			.Where(directory => File.Exists(Path.Join(directory, "package.yaml")))
			.Select(directory => Path.GetFileName(directory))
			.Order(StringComparer.Ordinal)];

	/// <summary>The files of <paramref name="package"/> as its topics say they should be.</summary>
	/// <param name="packages">The directory holding the package directories.</param>
	/// <param name="package">The id of a <c>-help-wiki</c> package.</param>
	public static HelpWikiOutput Build(string packages, string package)
	{
		var system = SystemOf(packages, package);
		var manifest = Manifest(packages, system);
		var (source, topicsRef) = Registration(packages, system, manifest);
		var help = manifest.Objects.Single(entry => entry.Ref == topicsRef).Attributes;
		var kept = new List<string>();
		var topics = Topics(system, source, help, kept);
		var category = $"plus_help_{source.Replace('-', '_')}";
		var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
		var entries = new StringBuilder();

		var path = Path.Join(packages, package, "package.yaml");
		var written = File.ReadAllText(path);
		var cut = written.IndexOf(Marker, StringComparison.Ordinal);
		if (cut < 0)
		{
			throw new InvalidDataException($"{path} has no line saying where the topics' entries go: {Marker.Trim()}");
		}

		// A page above the line is written by hand and stands in for the topic's own.
		var byHand = HandWritten().Matches(written[..cut]).Select(match => match.Groups["page"].Value).ToHashSet(StringComparer.Ordinal);

		entries.Append(Entry($"category:{category}", Title(manifest.Title ?? system), ["plus_help"], $"wiki/{category}.md", []));
		files[$"wiki/{category}.md"] = (Plain(help["HELP"].Value) ?? manifest.Description).Trim() + "\n";
		var targets = Targets.GetOrAdd(packages, directory => [.. PackagesIn(directory).SelectMany(other => TargetsOf(directory, other))]);
		foreach (var topic in topics.Where(topic => !byHand.Contains($"help:{source}.{topic.Slug}")))
		{
			var file = $"wiki/{topic.Slug}.md";
			entries.Append(Entry($"help:{source}.{topic.Slug}", Title(topic.Name), ["plus_help", category], file, topic.Requires));
			files[file] = Body(topic, targets);
		}

		foreach (var line in kept)
		{
			entries.Append("  # Built in only: ").Append(line).Append('\n');
		}

		files["package.yaml"] = written[..cut] + Marker + "\n" + entries;
		return new HelpWikiOutput(package, files, kept);
	}

	private static IEnumerable<Target> TargetsOf(string packages, string package)
	{
		var system = SystemOf(packages, package);
		var manifest = Manifest(packages, system);
		var (source, topicsRef) = Registration(packages, system, manifest);
		var help = manifest.Objects.Single(entry => entry.Ref == topicsRef).Attributes;
		var pages = Topics(system, source, help, []);
		return help.Where(entry => entry.Key.StartsWith("HELP`", StringComparison.Ordinal) && entry.Value.Value.Trim().Length > 0)
			.Select(entry => entry.Key["HELP`".Length..])
			.Select(path => new Target(source, path.Replace('`', ' ').ToLowerInvariant(), pages.FirstOrDefault(page => page.Path == path)));
	}

	/// <summary>The files on disk that differ from <paramref name="output"/>, or that it no longer has.</summary>
	public static IReadOnlyList<string> Differences(string packages, HelpWikiOutput output)
	{
		var root = Path.Join(packages, output.Package);
		var changed = output.Files
			.Where(file => !File.Exists(Path.Join(root, file.Key)) || File.ReadAllText(Path.Join(root, file.Key)) != file.Value)
			.Select(file => file.Key);
		return [.. changed.Concat(Leftovers(root, output)).Order(StringComparer.Ordinal)];
	}

	public static void Write(string packages, HelpWikiOutput output)
	{
		var root = Path.Join(packages, output.Package);
		foreach (var leftover in Leftovers(root, output))
		{
			File.Delete(Path.Join(root, leftover));
		}

		foreach (var (file, text) in output.Files)
		{
			var path = Path.Join(root, file);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, text);
		}
	}

	/// <summary>Pages in <c>wiki/</c> of topics that are gone. Hand-written pages are in <c>pages/</c>.</summary>
	private static IEnumerable<string> Leftovers(string root, HelpWikiOutput output)
	{
		var directory = Path.Join(root, "wiki");
		return Directory.Exists(directory)
			? Directory.EnumerateFiles(directory, "*.md").Select(file => $"wiki/{Path.GetFileName(file)}").Where(file => !output.Files.ContainsKey(file)).ToList()
			: [];
	}

	/// <summary><c>jobs-help-wiki</c> is about <c>jobs</c>; <c>plus-help-wiki</c>, whose id ends the same way, about <c>plus-help</c>.</summary>
	private static string SystemOf(string packages, string package)
	{
		var system = package[..^Suffix.Length];
		return Directory.Exists(Path.Join(packages, system)) ? system : package[..^"-wiki".Length];
	}

	private static PackageManifest Manifest(string packages, string package)
	{
		var path = Path.Join(packages, package, "package.yaml");
		return new PackageManifestService().ParseManifest(File.ReadAllText(path)) switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidDataException($"{path}: {string.Join(' ', failure.Errors.Select(issue => issue.Message))}")
		};
	}

	/// <summary>
	/// The name <c>+help</c> knows the package's topics by and the ref of the object holding them, from the
	/// <c>SRC`&lt;NAME&gt;</c> attribute of the package itself or of its <c>-help</c> package.
	/// </summary>
	private static (string Source, string Ref) Registration(string packages, string system, PackageManifest manifest)
	{
		var help = Path.Join(packages, system + "-help", "package.yaml");
		var from = File.Exists(help) ? Manifest(packages, system + "-help") : manifest;
		var candidates = from.Objects.SelectMany(entry => entry.Attributes)
			.Where(attribute => attribute.Key.StartsWith("SRC`", StringComparison.Ordinal))
			.Select(attribute => (Source: attribute.Key["SRC`".Length..].ToLowerInvariant(), Ref: FirstRef().Match(attribute.Value.Value).Groups["ref"].Value));
		return candidates.First(candidate => candidate.Source == system || File.Exists(help));
	}

	private static IReadOnlyList<Topic> Topics(string system, string source, IReadOnlyDictionary<string, PackageAttributeSpec> help, List<string> kept)
	{
		var topics = new List<Topic>();
		foreach (var (attribute, spec) in help.Where(entry => entry.Key.StartsWith("HELP`", StringComparison.Ordinal) && entry.Value.Value.Trim().Length > 0)
			.OrderBy(entry => entry.Key, StringComparer.Ordinal))
		{
			var path = attribute["HELP`".Length..];
			var name = path.Replace('`', ' ').ToLowerInvariant();
			var slug = path.Replace('`', '_').ToLowerInvariant();
			if (path.Contains('_') || WikiHelpers.Slugify(slug) != slug)
			{
				kept.Add($"{name}. A page's name could not be read back as this topic.");
			}
			else if (Locks(system, help, path) is not { } requires)
			{
				kept.Add($"{name}. Its lock runs softcode.");
			}
			else if (Plain(spec.Value) is not { } text)
			{
				kept.Add($"{name}. Its text runs softcode.");
			}
			else
			{
				var see = help.TryGetValue("SEE`" + path, out var others)
					? others.Value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
					: [];
				topics.Add(new Topic(source, path, name, slug, text, requires, see));
			}
		}

		return topics;
	}

	/// <summary>
	/// What a page requires of the readers of the topic at <paramref name="path"/>: its own lock, that of each topic above it
	/// and that of the whole object. A <c>{{ref}}</c> to one of the system's objects is written as another package names it.
	/// Null when any of these runs softcode.
	/// </summary>
	private static IReadOnlyList<string>? Locks(string system, IReadOnlyDictionary<string, PackageAttributeSpec> help, string path)
	{
		var segments = path.Split('`');
		var locks = Enumerable.Range(0, segments.Length + 1)
			.Select(count => count == 0 ? "LOCK" : "LOCK`" + string.Join('`', segments.Take(count)))
			.Where(name => name != "LOCK" || !IsDescription(help))
			.Select(name => help.TryGetValue(name, out var spec) ? spec.Value.Trim() : "")
			.Where(key => key.Length > 0)
			.ToList();
		return locks.Any(key => key.Contains('[', StringComparison.Ordinal) || key.Contains('%', StringComparison.Ordinal))
			? null
			: WikiRequirementEntry.NormalizeAll(locks.Select(key => OwnRef().Replace(key, $"{{{{{system}/${{ref}}}}}}")));
	}

	/// <summary>Whether the <c>LOCK</c> root only describes the tree: such a root is flagged <c>no_command</c> and is a sentence.</summary>
	private static bool IsDescription(IReadOnlyDictionary<string, PackageAttributeSpec> help) =>
		help.TryGetValue("LOCK", out var root) && root.Value.Trim().EndsWith('.');

	/// <summary>
	/// <paramref name="value"/>, an attribute that <c>+help</c> evaluates, as the reader sees it; null when evaluating it does more
	/// than remove escapes.
	/// </summary>
	public static string? Plain(string value)
	{
		if (value.Contains("{{", StringComparison.Ordinal))
		{
			return null;
		}

		var text = new StringBuilder(value.Length);
		for (var i = 0; i < value.Length; i++)
		{
			var next = i + 1 < value.Length ? value[i + 1] : '\0';
			switch (value[i])
			{
				case '\\' when next != '\0':
					text.Append(next);
					i++;
					break;
				case '%' when next is 'b' or 'B' or 'r' or 'R':
					text.Append(next is 'b' or 'B' ? ' ' : '\n');
					i++;
					break;
				case '%' when "%[](){},;".Contains(next, StringComparison.Ordinal):
					text.Append(next);
					i++;
					break;
				case '%':
				case '[' when FunctionCall().IsMatch(value, i + 1):
					return null;
				default:
					text.Append(value[i]);
					break;
			}
		}

		return text.ToString();
	}

	/// <summary>
	/// The page of <paramref name="topic"/>. A <c>[topic]</c> or a <c>`+help topic`</c> in its text, and each topic its
	/// <c>SEE</c> names, and each topic below it, is a link to that topic's page, in this system or another. One without a page, or that some readers
	/// of this page may not read, is the command that shows it.
	/// </summary>
	private static string Body(Topic topic, IReadOnlyList<Target> targets)
	{
		var body = CodeOrLink().Replace(topic.Text, match =>
		{
			if (match.Groups["name"] is { Success: true } name)
			{
				return Find(name.Value) is { } named ? Link(name.Value, named) ?? $"`+help {name.Value}`" : match.Value;
			}

			return HelpCommand().Match(match.Value) is { Success: true } command && Find(command.Groups["name"].Value) is { } shown
				? Link(match.Value.Trim('`'), shown) ?? match.Value
				: match.Value;
		}).Trim();
		// A topic that some readers of this page may not read is left out of the lists below it, as +help leaves it out.
		var subtopics = targets
			.Where(target => target.Source == topic.Source && target.Name.StartsWith(topic.Name + ' ', StringComparison.Ordinal))
			.Select(target => (Name: target.Name[(topic.Name.Length + 1)..], Target: target))
			.Where(entry => !entry.Name.Contains(' ', StringComparison.Ordinal) && (entry.Target.Page is null || Shown(entry.Target.Page)))
			.OrderBy(entry => entry.Name, StringComparer.Ordinal)
			.Select(entry => Link(entry.Name, entry.Target) ?? $"`+help {entry.Target.Name}`");
		var see = topic.See.Select(name => (Name: name, Target: Find(name)))
			.Where(entry => entry.Target is { } target && (target.Page is null || Shown(target.Page)))
			.Select(entry => Link(entry.Name, entry.Target!) ?? $"`+help {entry.Name}`");
		return body + List("Subtopics", subtopics) + List("See also", see) + "\n";

		static string List(string label, IEnumerable<string> links) =>
			string.Join(" · ", links) is { Length: > 0 } list ? $"\n\n**{label}:** {list}" : "";

		bool Shown(Topic target) => target.Requires.All(topic.Requires.Contains);

		// As +help finds it: this system's topic first, then the only other one by that name.
		Target? Find(string name)
		{
			var written = name.Trim().ToLowerInvariant();
			var matches = targets.Where(target => (target.Source != topic.Source || target.Name != topic.Name)
				&& (target.Name == written || $"{target.Source}/{target.Name}" == written)).ToList();
			return matches.Find(target => target.Source == topic.Source)
				// +help's own topics name other systems' only as examples, and a game may have none of those.
				?? (matches.Count == 1 && topic.Source != "plus-help" ? matches[0] : null);
		}

		string? Link(string text, Target target) =>
			target.Page is { } page && Shown(page) ? $"[[{text}|help:{page.Source}.{page.Slug}]]" : null;
	}

	private static string Entry(string page, string title, IReadOnlyList<string> categories, string file, IReadOnlyList<string> requires)
	{
		var entry = new StringBuilder()
			.Append("  - page: \"").Append(page).Append("\"\n")
			.Append("    title: \"").Append(title.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\"\n")
			.Append("    categories: [").AppendJoin(", ", categories).Append("]\n");
		if (requires.Count > 0)
		{
			entry.Append("    requires:\n      view: [").AppendJoin(", ", requires.Select(entry => WikiRequirementEntry.IsLock(entry) ? $"\"{entry.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"" : entry)).Append("]\n");
		}

		return entry.Append("    file: ").Append(file).Append('\n').ToString();
	}

	private static string Title(string name) => char.ToUpperInvariant(name[0]) + name[1..];

	[GeneratedRegex(@"\{\{(?:[a-z0-9-]+/)?(?<ref>[A-Za-z0-9_]+)\}\}")]
	private static partial Regex FirstRef();

	[GeneratedRegex(@"\{\{(?<ref>[A-Za-z0-9_]+)\}\}")]
	private static partial Regex OwnRef();

	[GeneratedRegex(@"^  - page: ""(?<page>[^""]+)""", RegexOptions.Multiline)]
	private static partial Regex HandWritten();

	[GeneratedRegex(@"\G\s*[A-Za-z_][A-Za-z0-9_]*\(")]
	private static partial Regex FunctionCall();

	[GeneratedRegex(@"^`\+help (?<name>[^`<>*?|\[\]]+)`$")]
	private static partial Regex HelpCommand();

	// A fenced block or a code span, which stay as they are, or else a [topic name] that is not a [text](link) or a [[wiki link]].
	[GeneratedRegex(@"^```.*?^```|(?<ticks>`+)(?!`).+?(?<!`)\k<ticks>(?!`)|(?<![\[\]])\[(?<name>[^\[\]\r\n]+)\](?![\[(\]])", RegexOptions.Singleline | RegexOptions.Multiline)]
	private static partial Regex CodeOrLink();
}
