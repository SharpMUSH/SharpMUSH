using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands.ChannelCommand;

public static class ChannelMogrifier
{
	public static async ValueTask<CallState> Handle(IMUSHCodeParser parser, ILocateService LocateService, IPermissionService ObjectPermissions, IChannelPermissionService PermissionService, IMediator Mediator, INotifyService NotifyService, MString channelName, MString? obj = null)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await executor.IsGuest())
		{
			await NotifyService.Notify(executor, ChannelHelper.Notice(ErrorMessages.Notifications.ChatGuestsCantModify, NoticeKind.Error), executor);
			return new CallState(ErrorMessages.Returns.GuestsCannotModifyChannels);
		}

		return await ChannelHelper.GetVisibleChannelOrError(PermissionService, Mediator,
			NotifyService, executor, channelName, true) switch
		{
			SharpChannel channel => await SetMogrifierAsync(parser, LocateService, ObjectPermissions, PermissionService, Mediator,
				NotifyService, executor, channel, obj),
			Error<CallState> error => error.Value
		};
	}

	private static async ValueTask<CallState> SetMogrifierAsync(IMUSHCodeParser parser, ILocateService LocateService,
		IPermissionService ObjectPermissions, IChannelPermissionService PermissionService, IMediator Mediator, INotifyService NotifyService, AnySharpObject executor,
		SharpChannel channel, MString? obj)
	{
		if (!await PermissionService.ChannelCanModifyAsync(executor, channel))
		{
			await NotifyService.Notify(executor, "You cannot modify this channel.", executor);
			return new CallState("You cannot modify this channel.");
		}

		var objText = obj?.ToPlainText();
		if (string.IsNullOrEmpty(objText))
		{
			await Mediator.Send(new UpdateChannelCommand(channel,
				null, null, null, null, null, null, null, null, string.Empty, null));
			return new CallState("Channel Mogrifier has been cleared.");
		}

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, objText,
			LocateFlags.All,
			async locate =>
			{
				// The mogrifier's attributes run as the mogrifier for every speaker and member, so only an object
				// the setter controls may be made one.
				if (!await ObjectPermissions.Controls(executor, locate))
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ChatMustControlMogrifier),
						executor);
					return new CallState(ErrorMessages.Returns.PermissionDenied);
				}

				await Mediator.Send(new UpdateChannelCommand(channel,
					null,
					null,
					null,
					null,
					null,
					null,
					null,
					null,
					locate.Object().DBRef.ToString(),
					null));

				return new CallState("Channel Mogrifier has been updated.");
			});
	}
}