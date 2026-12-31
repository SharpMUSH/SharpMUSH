namespace SharpMUSH.Server.Services;

/// <summary>
/// The token this server shares with the update agent: <c>SHARPMUSH_UPDATE_AGENT_TOKEN</c>, or else the
/// contents of the file <c>SHARPMUSH_UPDATE_AGENT_TOKEN_FILE</c> names. The agent writes that file when it
/// first starts, which is after this server does, so the file is read whenever the token is needed.
/// </summary>
/// <param name="value">The token from the environment, or null.</param>
/// <param name="file">The file the agent writes its token to, or null.</param>
public sealed class UpdateAgentToken(string? value, string? file)
{
	/// <summary>A shorter token is ignored.</summary>
	public const int MinLength = 32;

	/// <summary>The token, or null when there is none of at least <see cref="MinLength"/> characters.</summary>
	public string? Read() => Usable(value) ?? Usable(ReadFile());

	private static string? Usable(string? token) => token is { Length: >= MinLength } ? token : null;

	private string? ReadFile()
	{
		if (string.IsNullOrEmpty(file)) return null;
		try
		{
			return File.ReadAllText(file).Trim();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// Without the agent, nothing writes the file.
			return null;
		}
	}
}
