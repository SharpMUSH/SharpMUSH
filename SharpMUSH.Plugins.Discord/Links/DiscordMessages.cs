using System.Net;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Discord.Links;

/// <summary>Deletes members' messages, reads the files attached to them and sends members DMs, through the bot's current connection.</summary>
public sealed class DiscordMessages : IDiscordClientHandler, IDiscordMessages, IDiscordMessageReader
{
	private DiscordSocketClient? _client;

	public void Attach(DiscordSocketClient client) => _client = client;

	/// <summary>Nothing happens while the bot is not connected.</summary>
	public async Task DeleteAsync(ulong channelId, ulong messageId, string reason, CancellationToken cancellationToken)
	{
		if (_client is { ConnectionState: ConnectionState.Connected } client && client.GetChannel(channelId) is ITextChannel channel)
		{
			await channel.DeleteMessageAsync(messageId, new RequestOptions { CancelToken = cancellationToken, AuditLogReason = reason });
		}
	}

	public async Task<DiscordMessageLookup> FilesAsync(ulong channelId, ulong messageId, CancellationToken cancellationToken)
	{
		// While connected, a channel the client does not have may still be on its way, so it is not reported as gone.
		if (_client is not { ConnectionState: ConnectionState.Connected } client || client.GetChannel(channelId) is not ITextChannel channel)
		{
			return new DiscordUnreachable();
		}

		try
		{
			return await channel.GetMessageAsync(messageId, options: new RequestOptions { CancelToken = cancellationToken }) is { } message
				? new DiscordMessageFiles(message.Attachments.ToDictionary(attachment => attachment.Id, attachment => attachment.Url))
				: new NotFound();
		}
		catch (HttpException exception) when (exception.HttpCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
		{
			return new NotFound();
		}
	}

	/// <summary>Nothing happens while the bot is not connected.</summary>
	public async Task DirectMessageAsync(ulong userId, string text, CancellationToken cancellationToken)
	{
		if (_client is not { ConnectionState: ConnectionState.Connected } client)
		{
			return;
		}

		var options = new RequestOptions { CancelToken = cancellationToken };
		if (await client.GetUserAsync(userId, options) is { } user)
		{
			var direct = await user.CreateDMChannelAsync(options);
			await direct.SendMessageAsync(text, allowedMentions: AllowedMentions.None, options: options);
		}
	}
}
