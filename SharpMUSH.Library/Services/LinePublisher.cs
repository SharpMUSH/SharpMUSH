using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Library.Services;

/// <summary>Publishes lines of output, and tells the reader when one was too large to reach them.</summary>
internal static class LinePublisher
{
	/// <summary>
	/// Publishes <paramref name="line"/>. When it is larger than the bus takes, a short notice goes out in its place, in
	/// the reader's language when <paramref name="notice"/> is given. The bus logs the line it refused.
	/// </summary>
	public static async Task PublishLineAsync(this IMessageBus bus, MarkupOutputMessage line, CancellationToken cancellationToken, string? notice = null)
	{
		try
		{
			await bus.HandlePublish(line, cancellationToken);
		}
		catch (MessageTooLargeException)
		{
			await bus.HandlePublish(Notice(line.Handle, line.SessionId, notice) with { Comm = line.Comm }, cancellationToken);
		}
	}

	/// <inheritdoc cref="PublishLineAsync(IMessageBus, MarkupOutputMessage, CancellationToken, string?)"/>
	public static async Task PublishLineAsync(this IMessageBus bus, MarkupPromptMessage prompt, CancellationToken cancellationToken, string? notice = null)
	{
		try
		{
			await bus.HandlePublish(prompt, cancellationToken);
		}
		catch (MessageTooLargeException)
		{
			await bus.HandlePublish(Notice(prompt.Handle, prompt.SessionId, notice), cancellationToken);
		}
	}

	/// <summary>The words of the notice, in the language <paramref name="connection"/> uses.</summary>
	public static string TooLargeNotice(this ILocalizationService localization, IConnectionService.ConnectionData? connection) =>
		localization.Get(nameof(ErrorMessages.Notifications.OutputTooLarge), connection?.Metadata.GetValueOrDefault("Locale"));

	private static MarkupOutputMessage Notice(long handle, string? sessionId, string? notice) =>
		new(handle, MarkupTextSerializer.Serialize(GameNotice.Of(notice ?? ErrorMessages.Notifications.OutputTooLarge, NoticeKind.Error)))
		{
			SessionId = sessionId
		};
}
