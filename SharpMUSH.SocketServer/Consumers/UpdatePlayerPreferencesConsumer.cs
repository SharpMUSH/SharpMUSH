using System.Text;
using SharpMUSH.SocketServer.Models;
using TelnetNegotiationCore.Protocols;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.Abstractions;

namespace SharpMUSH.SocketServer.Consumers;

/// <summary>
/// Consumes player preference update messages from MainProcess
/// </summary>
public class UpdatePlayerPreferencesConsumer(
	IConnectionServerService connectionService,
	ILogger<UpdatePlayerPreferencesConsumer> logger)
	: IMessageConsumer<UpdatePlayerPreferencesMessage>,
		IMessageConsumer<ClearPlayerOutputPreferencesMessage>,
		IMessageConsumer<UpdateColorStyleMessage>,
		IMessageConsumer<UpdateThemeMessage>,
		IMessageConsumer<UpdateTimeZoneMessage>,
		IMessageConsumer<UpdateInputLimitMessage>,
		IMessageConsumer<UpdateTerminalFeaturesMessage>,
		IMessageConsumer<UpdatePuebloModeMessage>,
		IMessageConsumer<UpdateTelnetModeMessage>
{
	public Task HandleAsync(UpdatePlayerPreferencesMessage message, CancellationToken cancellationToken = default)
	{
		var connection = connectionService.Get(message.Handle);

		if (connection == null)
		{
			logger.LogWarning("Received preference update for unknown connection handle: {Handle}", message.Handle);
			return Task.CompletedTask;
		}

		try
		{
			var existingPreferences = connection.Preferences;
			var updatedPreferences = new PlayerOutputPreferences(
				AnsiEnabled: message.AnsiEnabled,
				ColorEnabled: message.ColorEnabled,
				Xterm256Enabled: message.Xterm256Enabled,
				TruecolorEnabled: message.TruecolorEnabled,
				Locale: existingPreferences?.Locale ?? "en",
				Theme: existingPreferences?.Theme,
				ShowSeparators: message.ShowSeparators
			);

			var success = connectionService.UpdatePreferences(message.Handle, updatedPreferences);
			// NOACCENTS changes the character set the connection is written in and KEEPALIVE what is written while it is
			// quiet, which are capabilities; this answers false when they were already so.
			connectionService.UpdateCapabilities(message.Handle,
				current => current with { NoAccents = message.NoAccents, KeepAlive = message.KeepAlive });

			if (success)
			{
				logger.LogInformation(
					"Updated preferences for connection {Handle}: ANSI={Ansi}, COLOR={Color}, XTERM256={Xterm}, TRUECOLOR={Truecolor}",
					message.Handle,
					message.AnsiEnabled,
					message.ColorEnabled,
					message.Xterm256Enabled,
					message.TruecolorEnabled);
			}
			else
			{
				logger.LogWarning("Failed to update preferences for connection {Handle}", message.Handle);
			}
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error updating preferences for connection {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(UpdateColorStyleMessage message, CancellationToken cancellationToken = default)
	{
		if (connectionService.UpdateColorStyle(message.Handle, message.Style))
		{
			logger.LogInformation("Colour style for connection {Handle} is now {Style}",
				message.Handle, message.Style ?? "auto");
		}
		else
		{
			logger.LogWarning("Could not set colour style for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(UpdateThemeMessage message, CancellationToken cancellationToken = default)
	{
		if (!connectionService.UpdateTheme(message.Handle, message.Theme))
		{
			logger.LogWarning("Could not set the theme for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(UpdateTimeZoneMessage message, CancellationToken cancellationToken = default)
	{
		if (!connectionService.UpdateTimeZone(message.Handle, message.Zone))
		{
			logger.LogWarning("Could not set the time zone for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(UpdateInputLimitMessage message, CancellationToken cancellationToken = default)
	{
		if (!connectionService.UpdateInputLimit(message.Handle, message.Limit))
		{
			logger.LogDebug("Could not set the input limit for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(UpdateTerminalFeaturesMessage message, CancellationToken cancellationToken = default)
	{
		if (connectionService.Get(message.Handle) is null)
		{
			logger.LogWarning("Could not set terminal features for unknown connection handle: {Handle}", message.Handle);
			return Task.CompletedTask;
		}

		connectionService.UpdateCapabilities(message.Handle, current => current with { Pins = message.Pins });

		return Task.CompletedTask;
	}

	public async Task HandleAsync(UpdatePuebloModeMessage message, CancellationToken cancellationToken = default)
	{
		if (connectionService.Get(message.Handle) is not { } connection)
		{
			logger.LogWarning("Could not set Pueblo mode for unknown connection handle: {Handle}", message.Handle);
			return;
		}

		if (!message.Enabled)
		{
			connectionService.UpdateCapabilities(message.Handle, current => current with
			{
				Format = current.Format == OutputFormat.Pueblo ? OutputFormat.Ansi : current.Format
			});
			return;
		}

		// The start sequence goes out before the format changes, so nothing written as Pueblo reaches a client that
		// has not been told to read it. The sequence is a telnet client's; PennMUSH sends it on the socket.
		if (connection.Capabilities.Format == OutputFormat.Ansi && connection.ConnectionType == "telnet")
		{
			await connection.OutputFunction(Encoding.ASCII.GetBytes(PuebloProtocol.Start.TrimEnd('\n')));
		}

		connectionService.UpdateCapabilities(message.Handle, current => current with
		{
			Format = current.Format.Negotiate(OutputFormat.Pueblo)
		});
	}

	public Task HandleAsync(UpdateTelnetModeMessage message, CancellationToken cancellationToken = default)
	{
		if (!connectionService.UpdateCapabilities(message.Handle, current => current with { Telnet = message.Enabled }))
		{
			logger.LogWarning("Could not set telnet mode for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}

	public Task HandleAsync(ClearPlayerOutputPreferencesMessage message, CancellationToken cancellationToken = default)
	{
		connectionService.UpdateCapabilities(message.Handle, current => current with { NoAccents = false, KeepAlive = false });
		if (connectionService.ClearPreferences(message.Handle))
		{
			logger.LogInformation("Cleared player output preferences for connection {Handle}", message.Handle);
		}
		else
		{
			logger.LogWarning("Could not clear preferences for unknown connection handle: {Handle}", message.Handle);
		}

		return Task.CompletedTask;
	}
}
