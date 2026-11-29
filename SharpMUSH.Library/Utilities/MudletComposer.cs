using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Utilities;

/// <summary>
/// Mudlet's editor (<c>IRE.Composer</c>), from the engine's side. Code opens it with <c>oob(..., IRE.Composer.Edit,
/// {"title":...,"text":...})</c>; Mudlet answers Save with <c>IRE.Composer.SetBuffer "&lt;text&gt;"</c> over GMCP, which
/// reaches softcode as SOCKET`GMCP, and then types the line <c>*s</c>. Cancel types <c>*q</c> and then <c>no</c>, the
/// answer IRE games expect to "save your changes?". Those lines are the editor's, not commands, so a connection the
/// editor was opened on swallows them instead of answering "Huh?".
/// </summary>
public static class MudletComposer
{
	/// <summary>The GMCP package that opens the editor.</summary>
	public const string EditPackage = "IRE.Composer.Edit";

	/// <summary>Connection metadata: <c>open</c> while the editor is up, <c>quit</c> after <c>*q</c>.</summary>
	public const string MetadataKey = "MUDLET_COMPOSER";

	/// <summary>Marks the editor open on a connection that was just sent <paramref name="package"/>, when it opens it.</summary>
	public static void Sent(IConnectionService.ConnectionData connection, string package)
	{
		if (string.Equals(package.Trim(), EditPackage, StringComparison.OrdinalIgnoreCase))
			connection.Metadata[MetadataKey] = "open";
	}

	/// <summary>
	/// Whether <paramref name="line"/>, typed on <paramref name="connection"/>, is the editor's own and goes no further:
	/// <c>*s</c> or <c>*q</c> while it is open, or the <c>no</c> (or <c>yes</c>) after <c>*q</c>. Any other line closes
	/// nothing and is a command as usual, except that the one after <c>*q</c> ends the wait for its answer.
	/// </summary>
	public static bool Swallows(IConnectionService.ConnectionData? connection, string? line)
	{
		if (connection is null || !connection.Metadata.TryGetValue(MetadataKey, out var state)) return false;
		var typed = (line ?? string.Empty).Trim();
		switch (state)
		{
			case "open" when typed == "*s":
				connection.Metadata.TryRemove(MetadataKey, out _);
				return true;
			case "open" when typed == "*q":
				connection.Metadata[MetadataKey] = "quit";
				return true;
			case "quit":
				connection.Metadata.TryRemove(MetadataKey, out _);
				return typed.Equals("no", StringComparison.OrdinalIgnoreCase) || typed.Equals("yes", StringComparison.OrdinalIgnoreCase);
			default:
				return false;
		}
	}
}
