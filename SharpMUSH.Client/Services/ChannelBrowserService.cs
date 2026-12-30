using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Client.Services;

/// <summary>
/// What the Play drawer's channel browser changes: joining, leaving and gagging a channel through the same
/// <c>@channel</c> commands a player types, so a game's join locks, its messages and the <c>comm.channels</c>
/// push that follows all behave as they do in the terminal. Each asks the character's standing on the channel
/// (<c>cstatus()</c>) right after, in the same queue entry, so a refusal is told apart from a change. Given a
/// character (an objid), each runs only as that character. A row that a package lists runs that package's command,
/// and the standing is then read from the server.
/// </summary>
public sealed class ChannelBrowserService(GameCommandService commands, ICommHistory history)
{
	/// <summary>Where the character stands after a change, and what the game said to it.</summary>
	public sealed record Answer(bool Joined, bool Gagged, IReadOnlyList<string> Output);

	/// <summary>The command that joins <paramref name="channel"/> or leaves it, or null when its package names none.</summary>
	public static string? JoinCommand(CommChannel channel, bool join) => channel.Source is { } source
		? Fill(join ? source.Commands.Join : source.Commands.Leave, channel)
		: $"@channel/{(join ? "on" : "off")} {Argument(channel.Name)}";

	/// <summary>The command that gags <paramref name="channel"/> or ungags it, or null when its package names none.</summary>
	public static string? GagCommand(CommChannel channel, bool gag) => channel.Source is { } source
		? Fill(gag ? source.Commands.Gag : source.Commands.Ungag, channel)
		: $"@channel/gag {Argument(channel.Name)}={(gag ? "yes" : "no")}";

	private static string? Fill(string? command, CommChannel channel) =>
		command is null ? null : CommSourceCommands.Fill(command, channel);

	/// <summary>Joins <paramref name="channel"/>, or leaves it.</summary>
	public Task<ApiResult<Answer>> JoinAsync(CommChannel channel, bool join, string? character = null) =>
		RunAsync(channel, JoinCommand(channel, join), character);

	/// <summary>Gags <paramref name="channel"/>, or ungags it.</summary>
	public Task<ApiResult<Answer>> GagAsync(CommChannel channel, bool gag, string? character = null) =>
		RunAsync(channel, GagCommand(channel, gag), character);

	private static Answer Read(PortalCommandResponse response)
	{
		var (joined, gagged) = ReadStanding(response.Result);
		return new Answer(joined, gagged, response.Output);
	}

	private async Task<ApiResult<Answer>> RunAsync(CommChannel channel, string? command, string? character)
	{
		if (command is null) return new Answer(channel.Joined, channel.Gagged, []);
		return await commands.RunAsync(command, channel.Source is null ? Standing(channel.Name) : null, character) switch
		{
			PortalCommandResponse response when channel.Source is null => Read(response),
			PortalCommandResponse response => await StandingAsync(channel, response.Output, character),
			ApiFailure failure => failure,
		};
	}

	/// <summary>
	/// The standing after a package's command ran. When the server can't say, the row stays as it was, with what the
	/// command said; the package's next list corrects it.
	/// </summary>
	private async Task<ApiResult<Answer>> StandingAsync(CommChannel channel, IReadOnlyList<string> output, string? character)
	{
		var server = history is CommHistoryService service && character is not null ? service.For(() => character) : history;
		return await server.StandingAsync(channel.Name) switch
		{
			FeedStanding standing => new Answer(standing.Joined, standing.Gagged, output),
			ApiFailure when output.Count > 0 => new Answer(channel.Joined, channel.Gagged, output),
			ApiFailure failure => failure,
		};
	}

	/// <summary>
	/// The character's standing as <c>cstatus()</c> answers it: <c>OFF</c>, or <c>ON</c> followed by its flags
	/// (<c>GAG</c> among them).
	/// </summary>
	public static (bool Joined, bool Gagged) ReadStanding(string? result)
	{
		var words = (result ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
		return (words.Contains("ON", StringComparer.OrdinalIgnoreCase), words.Contains("GAG", StringComparer.OrdinalIgnoreCase));
	}

	private static string Standing(string channel) => $"cstatus(%#,{Argument(channel)})";

	/// <summary>
	/// A channel name as one literal argument. A name may hold characters the parser would act on (<c>[</c>, <c>%</c>, <c>=</c>, ...); each of those goes in behind a backslash.
	/// </summary>
	public static string Argument(string name) =>
		string.Concat(name.Select(c => SpecialCharacters.Contains(c) ? $"\\{c}" : c.ToString()));

	private const string SpecialCharacters = "\\[]{}()%,;=$#";
}
