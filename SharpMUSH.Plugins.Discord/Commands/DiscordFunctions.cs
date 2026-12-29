using System.Globalization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Plugins.Discord.Links;

namespace SharpMUSH.Plugins.Discord.Commands;

/// <summary>Softcode's reads of the Discord link, for packages that build on it.</summary>
public static class DiscordFunctions
{
	/// <summary>
	/// <c>discordlink(&lt;channel id&gt;[, &lt;fact&gt;])</c>: one fact about a linked Discord channel, <c>access</c> unless
	/// named: <c>locked</c>, <c>restricted</c> or <c>unrestricted</c>. <c>#-1 NO SUCH LINK</c> for a channel that is not
	/// linked. Needs <c>discord.admin</c>, as <c>@discord</c> does.
	/// </summary>
	[SharpFunction(Name = "discordlink", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["channel id", "fact"])]
	public static async ValueTask<CallState> DiscordLink(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var services = parser.ServiceProvider;
		var executor = await parser.CurrentState.KnownExecutorObject(services.GetRequiredService<IMediator>());
		if (!await executor.Can(DiscordPlugin.AdminPermission))
		{
			return new CallState("#-1 PERMISSION DENIED");
		}

		var argument = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		if (!ulong.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var channelId))
		{
			return new CallState("#-1 INVALID CHANNEL ID");
		}

		if (services.GetRequiredService<IDiscordLinkStore>().Get(channelId) is not { } link)
		{
			return new CallState("#-1 NO SUCH LINK");
		}

		var fact = parser.CurrentState.ArgumentList.GetValueOrDefault(1)?.Message?.ToPlainText().Trim().ToLowerInvariant();
		return new CallState(fact switch
		{
			null or "" or "access" => link switch
			{
				{ Key: not null } => "locked",
				{ Unrestricted: true } => "unrestricted",
				_ => "restricted",
			},
			"name" => link.ChannelName,
			"server" => link.GuildName,
			"lock" => link.Key?.Lock ?? "",
			"holder" => link.Key?.Holder ?? "",
			"members" => link.Key?.Granted.Count.ToString(CultureInfo.InvariantCulture) ?? "",
			"hidden" => link.Key is { } key ? key.Applied ? "1" : "0" : "",
			"created" => link.Made ? "1" : "0",
			"problem" => link.Fault?.Reason ?? link.Key?.Problem ?? link.PermissionProblem ?? "",
			_ => "#-1 INVALID FACT",
		});
	}
}
