namespace SharpMUSH.Client.Components.Map;

public static class MapNames
{
	/// <summary>The id a name gives a palette or an effect, for softcode to call it by: null while there is no letter or digit in it.</summary>
	public static string? Id(string name)
	{
		var lower = name.ToLowerInvariant();
		var id = string.Join('-', lower.Split([.. lower.Where(letter => !char.IsAsciiLetterOrDigit(letter))], StringSplitOptions.RemoveEmptyEntries));
		return id.Length == 0 ? null : id[..Math.Min(id.Length, 40)].TrimEnd('-');
	}
}
