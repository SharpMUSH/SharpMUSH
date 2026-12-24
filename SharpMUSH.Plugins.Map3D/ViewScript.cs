using System.Text;
using System.Text.RegularExpressions;

namespace SharpMUSH.Plugins.Map3D;

/// <summary>
/// The view's script, from inside this assembly: the plugin serves no files of its own. A module names those it uses by file
/// (<c>from './geometry.js'</c>), which an address made of text has no place for, so each name is replaced by that module's own
/// address.
/// </summary>
internal static partial class ViewScript
{
	public static string Url { get; } = Address("map3d.js", []);

	private static string Address(string file, Dictionary<string, string> known)
	{
		if (known.TryGetValue(file, out var address)) return address;
		using var stream = typeof(ViewScript).Assembly.GetManifestResourceStream(file)!;
		using var reader = new StreamReader(stream);
		var text = Import().Replace(reader.ReadToEnd(), import => $"from '{Address(import.Groups[1].Value, known)}'");
		return known[file] = "data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
	}

	[GeneratedRegex(@"from '\./([\w-]+\.js)'")]
	private static partial Regex Import();
}
