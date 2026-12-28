// Keeps, of the breaks that package validation found, those in public types and members the baseline marks [Experimental].
//
// Usage: dotnet run --file experimental-breaks.cs -- <baseline.nupkg> <all-breaks.xml> <experimental-breaks.xml>
//   all-breaks.xml is the suppression file that package validation writes; the output has the same form. Prints how many it kept.
#:property PublishAot=false
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

var (package, input, output) = (args[0], args[1], args[2]);
var types = new HashSet<string>();
var marked = new HashSet<string>();
var settled = new HashSet<string>();

using (var archive = ZipFile.OpenRead(package))
{
	foreach (var entry in archive.Entries.Where(entry => entry.FullName.StartsWith("lib/") && entry.Name.EndsWith(".dll")))
	{
		using var stream = entry.Open();
		var bytes = new MemoryStream();
		stream.CopyTo(bytes);
		bytes.Position = 0;
		using var assembly = new PEReader(bytes);
		Read(assembly.GetMetadataReader());
	}
}

// Overloads share a name here, so a member counts as experimental only when none of its overloads is settled.
marked.ExceptWith(settled);

var breaks = XDocument.Load(input);
var kept = breaks.Root!.Elements("Suppression").Where(found => IsExperimental(found.Element("Target")?.Value ?? "")).ToList();
breaks.Root.ReplaceNodes(kept);
breaks.Save(output);
Console.WriteLine(kept.Count);

void Read(MetadataReader reader)
{
	foreach (var type in reader.TypeDefinitions.Select(reader.GetTypeDefinition))
	{
		var name = NameOf(reader, type);
		if (IsMarked(reader, type.GetCustomAttributes())) types.Add(name);

		// A mark on a property is on its accessors too.
		var accessors = type.GetProperties().Select(reader.GetPropertyDefinition)
			.Where(property => IsMarked(reader, property.GetCustomAttributes()))
			.SelectMany(property => new[] { property.GetAccessors().Getter, property.GetAccessors().Setter })
			.ToHashSet();

		foreach (var method in type.GetMethods()) Sort(reader.GetMethodDefinition(method).Name, reader.GetMethodDefinition(method).GetCustomAttributes(), accessors.Contains(method));
		foreach (var field in type.GetFields().Select(reader.GetFieldDefinition)) Sort(field.Name, field.GetCustomAttributes());
		foreach (var property in type.GetProperties().Select(reader.GetPropertyDefinition)) Sort(property.Name, property.GetCustomAttributes());

		string Member(StringHandle handle) => $"{name}.{reader.GetString(handle).Replace('.', '#')}";
		void Sort(StringHandle handle, CustomAttributeHandleCollection attributes, bool alsoMarked = false) =>
			(alsoMarked || IsMarked(reader, attributes) ? marked : settled).Add(Member(handle));
	}
}

static string NameOf(MetadataReader reader, TypeDefinition type)
{
	var name = reader.GetString(type.Name);
	if (!type.GetDeclaringType().IsNil) return $"{NameOf(reader, reader.GetTypeDefinition(type.GetDeclaringType()))}.{name}";
	return type.Namespace.IsNil ? name : $"{reader.GetString(type.Namespace)}.{name}";
}

static bool IsMarked(MetadataReader reader, CustomAttributeHandleCollection attributes) =>
	attributes.Select(reader.GetCustomAttribute).Any(attribute =>
		attribute.Constructor.Kind is HandleKind.MemberReference
		&& reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
		&& reader.GetTypeReference((TypeReferenceHandle)parent) is var type
		&& reader.StringComparer.Equals(type.Name, "ExperimentalAttribute")
		&& reader.StringComparer.Equals(type.Namespace, "System.Diagnostics.CodeAnalysis"));

// A target is a documentation id: "T:Namespace.Type", or "M:Namespace.Type.Member(System.Int32)".
bool IsExperimental(string target)
{
	if (target.Length < 3 || target[1] != ':') return false;
	var name = target[2..].Split('(', '~')[0];
	if (target[0] != 'T')
	{
		if (marked.Contains(name.Split("``")[0])) return true;
		name = name[..Math.Max(name.LastIndexOf('.'), 0)];
	}

	// A type nested in an experimental one is experimental too.
	for (; name.Length > 0; name = name[..Math.Max(name.LastIndexOf('.'), 0)])
		if (types.Contains(name)) return true;
	return false;
}
