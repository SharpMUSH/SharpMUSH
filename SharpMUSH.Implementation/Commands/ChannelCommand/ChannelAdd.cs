using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands.ChannelCommand;

public static class ChannelAdd
{
	public static async ValueTask<CallState> Handle(
		IMUSHCodeParser parser,
		ILocateService LocateService,
		IChannelPermissionService PermissionService,
		IMediator Mediator,
		INotifyService NotifyService,
		IOptionsWrapper<SharpMUSHOptions> Configuration, MString channelName, MString privileges)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var executorOwner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
		if (await executor.IsGuest())
		{
			await NotifyService.Notify(executor, ChannelHelper.Notice(ErrorMessages.Notifications.ChatGuestsCantModify, NoticeKind.Error), executor);
			return new CallState(ErrorMessages.Returns.GuestsCannotModifyChannels);
		}

		// RAW lookup on purpose — do not "fix" this to GetVisibleChannelOrError.
		//
		// Channel names are globally unique, so uniqueness has to be tested against every channel, not just
		// the ones this player may see. A visible lookup here would report "no such channel" for a hidden
		// channel created over by someone who cannot see it. PennMUSH resolves it the same way:
		// ok_channel_name (src/extchat.c:1855-1870) walks the whole channel list and returns
		// NAME_NOT_UNIQUE without consulting Chan_Can_See.
		//
		// This check is a fast path for the message, NOT the guarantee: it cannot be atomic with a create
		// that happens several awaits later. CreateChannelAsync decides uniqueness inside its own storage
		// transaction and answers ChannelNameTaken, which is handled below.
		//
		// The residual leak is that "CHAT: Channel already exists." tells a player a name is taken even
		// when they cannot see the channel holding it. That is inherent to a global namespace and PennMUSH
		// leaks it identically. The lookup itself says nothing, and it is exact: an abbreviation of an
		// existing name is a new name, not a collision.
		var maybeChannel = await ChannelHelper.GetChannelOrError(Mediator, channelName);
		if (!maybeChannel.IsError)
		{
			await NotifyService.Notify(executor, ChannelHelper.Notice(ErrorMessages.Notifications.ChatAlreadyExists, NoticeKind.Warn), executor);
			return new CallState(ErrorMessages.Returns.ChannelAlreadyExists);
		}

		if (!ChannelHelper.IsValidChannelName(Configuration, channelName))
		{
			await NotifyService.Notify(executor, "Invalid channel name.", executor);
			return new CallState(ErrorMessages.Returns.InvalidChannelName);
		}

		// PennMUSH do_channel_admin (src/extchat.c:1710, 1727): max_channels bounds the whole game, and
		// max_player_chans the channels one non-staff player may own.
		var allChannels = await Mediator.CreateStream(new GetChannelListQuery()).CountAsync();
		if (allChannels >= Configuration.CurrentValue.Chat.MaxChannels)
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.ChatNoRoomForChannels, executor);
			return new CallState(ErrorMessages.Returns.TooManyChannels);
		}

		var ownedChannels = await Mediator.CreateStream(
			new GetChannelsOwnedByQuery(executorOwner.Object.DBRef)).CountAsync();

		if (!await executor.IsPriv() && ownedChannels >= Configuration.CurrentValue.Chat.MaxPlayerChannels)
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.ChatOwnTooManyChannels, executor);
			return new CallState(ErrorMessages.Returns.TooManyChannels);
		}

		// do_channel_admin (src/extchat.c): a channel added with no privileges takes channel_flags.
		var requested = privileges.ToPlainText().Trim().Length == 0
			? MarkupText.Plain(string.Join(' ', Configuration.CurrentValue.Flag.ChannelFlags ?? []))
			: privileges;

		return ChannelHelper.StringToChannelPrivileges(requested, []) switch
		{
			string[] parsedPrivileges => await CreateAsync(PermissionService, Mediator, NotifyService, executor,
				executorOwner, channelName, parsedPrivileges),
			Error<string[]> invalid => await RefuseInvalidPrivilegesAsync(NotifyService, executor, invalid.Value)
		};
	}

	private static async ValueTask<CallState> RefuseInvalidPrivilegesAsync(INotifyService NotifyService,
		AnySharpObject executor, string[] invalid)
	{
		await NotifyService.Notify(executor, $"Invalid privileges: {string.Join(", ", invalid)}.", executor);
		return new CallState(ErrorMessages.Returns.InvalidPrivileges);
	}

	private static async ValueTask<CallState> CreateAsync(IChannelPermissionService PermissionService, IMediator Mediator,
		INotifyService NotifyService, AnySharpObject executor, SharpPlayer executorOwner, MString channelName,
		string[] parsedPrivileges)
	{
		// extchat.c:1736 — `if (!Chan_Can(player, type))`. You cannot create a channel of a type you could
		// not yourself use, which includes a DISABLED one: Chan_Can is false for that bit for everybody,
		// wizards included. A wizard disables an existing channel through @channel/privs instead, where
		// Chan_Can_Priv's `Wizard(p) ||` escape applies.
		if (!await PermissionService.ChannelStandardCan(executor, parsedPrivileges))
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.ChatCannotCreateThatType, executor);
			return new CallState(ErrorMessages.Returns.ChannelPermissionDenied);
		}

		// The check above raced; this one cannot. CreateChannelAsync tests the name inside the same storage
		// transaction that writes the channel, so the loser is refused rather than duplicating the winner
		var creation = await Mediator.Send(new CreateChannelCommand(channelName, parsedPrivileges, executorOwner));

		if (creation.IsNameTaken)
		{
			await NotifyService.Notify(executor, ChannelHelper.Notice(ErrorMessages.Notifications.ChatAlreadyExists, NoticeKind.Warn), executor);
			return new CallState(ErrorMessages.Returns.ChannelAlreadyExists);
		}

		if (creation.IsError)
		{
			await NotifyService.Notify(executor, ChannelHelper.Notice(ErrorMessages.Notifications.ChatChannelCreationFailed, NoticeKind.Error), executor);
			return new CallState(ErrorMessages.Returns.ChannelCreationFailed);
		}

		// The store puts the owner on the channel it creates, which is a join like any other. Announced
		// here rather than from the write's handler for the reason ChannelRename gives: the new channel is
		// only certain to be in the cached channel list once the write's second invalidation pass has run.
		await Mediator.Publish(new ChannelMembershipChangedNotification(
			new AnySharpObject(executorOwner), channelName.ToPlainText(), "join"));

		await NotifyService.Notify(executor, ErrorMessages.Notifications.ChatChannelCreated, executor);
		return new CallState(ErrorMessages.Notifications.ChatChannelCreated);
	}
}