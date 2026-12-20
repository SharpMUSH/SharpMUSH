using System.Collections.Immutable;
using System.Globalization;
using SharpMUSH.Library.Markup;
using Mediator;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Commands.ChannelCommand;

/// <summary>
/// <c>@channel/list</c> — PennMUSH <c>do_channel_list</c> (<c>src/extchat.c:2610-2700</c>): one header
/// line and one row per visible channel, carrying its population, message count, privileges, locks, your
/// own standing on it and its buffer size. <c>/quiet</c> collapses all of that to a single line of names.
/// </summary>
public static class ChannelList
{
	/// <summary>PennMUSH's columns (<c>src/extchat.c:2622</c>), the privileges and locks apart; a narrow client loses the counts first.</summary>
	private static readonly ImmutableArray<TableColumn> Columns =
	[
		new(MarkupText.Plain("Name")) { Wrap = false },
		new(MarkupText.Plain("Users")) { Alignment = Alignment.Right, Wrap = false, Priority = 2 },
		new(MarkupText.Plain("Msgs")) { Alignment = Alignment.Right, Wrap = false, Priority = 3 },
		new(MarkupText.Plain("Type")) { Wrap = false, Priority = 2 },
		new(MarkupText.Plain("Locks")) { Wrap = false, Priority = 3 },
		new(MarkupText.Plain("Status")) { Wrap = false },
		new(MarkupText.Plain("Buf")) { Alignment = Alignment.Right, Wrap = false, Priority = 3 },
	];

	public static async ValueTask<CallState> Handle(IMUSHCodeParser parser, ILocateService LocateService,
		IChannelPermissionService PermissionService, IMediator Mediator, INotifyService NotifyService,
		MString arg0, MString arg1, string[] switches)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		var quietSwitch = switches.Contains("QUIET");
		var onSwitch = switches.Contains("ON");
		var offSwitch = switches.Contains("OFF");

		// Switches: On, Off, Or Quiet. On/off are exclusive.
		if (onSwitch && offSwitch)
		{
			return await NotifyService.NotifyAndReturn(
				executor.Object().DBRef,
				errorReturn: ErrorMessages.Returns.TooManySwitches,
				notifyMessage: "You can only use one of /on or /off.",
				shouldNotify: true);
		}

		// sharpchat.md:181 — "If a <prefix> is given, only channels whose names begin with <prefix> are shown."
		var prefix = arg0.ToPlainText().Trim();

		var rows = new List<ImmutableArray<Block>>();
		var names = new List<string>();

		await foreach (var channel in Mediator.CreateStream(new GetChannelListQuery()))
		{
			var channelName = channel.Name.ToPlainText();

			// extchat.c:2634 — Chan_Can_See alone here, not the membership fallback: this is a listing, and
			// Penn does not let a member's own presence pull an otherwise unseeable channel into it.
			if (!await PermissionService.ChannelCanSeeAsync(executor, channel)
					|| (prefix.Length != 0 && !channelName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}

			var status = await ChannelHelper.ChannelMemberStatus(Mediator, executor, channel);

			if ((onSwitch && status is null) || (offSwitch && status is not null))
			{
				continue;
			}

			if (quietSwitch)
			{
				names.Add(channelName);
				continue;
			}

			// The Users column is the population, connected or not: a count of the membership rows, not a read
			// of every member and its connections.
			var users = await Mediator.Send(new GetChannelMemberCountQuery(channel));
			var messageCount = await Mediator.Send(new CountChannelMessagesQuery(channel.Id ?? string.Empty));
			// The owner is read only to decide one character, so an unresolvable one costs the '*' and not
			// the listing — see ChannelHelper.TryResolveOwner.
			var owned = await ChannelHelper.TryResolveOwner(Mediator, channel) is SharpPlayer owner
									&& owner.Object.DBRef.Number == executor.Object().DBRef.Number;

			rows.Add(
			[
				NameMenu(channel, channelName, status),
				MarkupText.Plain(users.ToString(CultureInfo.InvariantCulture)),
				MarkupText.Plain(messageCount.ToString(CultureInfo.InvariantCulture)),
				MarkupText.Plain(ChannelTypeColumn(channel)),
				MarkupText.Plain(LockColumn(channel, owned)),
				MarkupText.Plain(StatusColumn(status)),
				MarkupText.Plain(channel.Buffer.ToString(CultureInfo.InvariantCulture)),
			]);
		}

		if (quietSwitch)
		{
			// extchat.c:2696 — the quiet form is one line, and says so when nothing matched.
			var quiet = string.Format(ErrorMessages.Notifications.ChatChannelList,
				names.Count == 0 ? ErrorMessages.Notifications.ChatNone : string.Join(", ", names));
			await NotifyService.Notify(executor, ChannelHelper.Notice(quiet, NoticeKind.Info), executor);
			return new CallState(quiet);
		}

		Block body = rows.Count == 0
			? new TextBlock(MarkupText.Plain("No channels."))
			: ServerLayout.Listing(Columns, rows);
		var result = ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Channels"), body), 78, parser.HouseLook());
		await NotifyService.Notify(executor, result, executor);
		return new CallState(result);
	}

	/// <summary>
	/// A channel's name as a menu of what the reader can do with it. On the channel, a click recalls what was said and the
	/// menu offers who is on it, gagging it (ungagging when gagged) and leaving; off it, a click joins. The name is escaped, because <c>@channel</c> evaluates
	/// its argument and a channel may be called <c>Tea[1]</c>.
	/// </summary>
	private static MString NameMenu(SharpChannel channel, string channelName, SharpChannel.MemberAndStatus? status)
	{
		// @channel splits its argument at the first =, so an = in the name is escaped too.
		var name = SoftcodeDecomposer.SoftcodeSpecial().Replace(channelName, @"\$0").Replace("=", @"\=");
		return status is null
			? ServerLayout.CommandMenu(channel.Name,
				new CommandChoice("Join", $"@channel/on {name}"),
				new CommandChoice("Who", $"@channel/who {name}"),
				new CommandChoice("About", $"@channel/what {name}"))
			: ServerLayout.CommandMenu(channel.Name,
				new CommandChoice("Recall", $"@channel/recall {name}"),
				new CommandChoice("Who", $"@channel/who {name}"),
				new CommandChoice("About", $"@channel/what {name}"),
				(status.Status.Gagged ?? false)
					? new CommandChoice("Ungag", $"@channel/gag {name}=no")
					: new CommandChoice("Gag", $"@channel/gag {name}=yes"),
				new CommandChoice("Leave", $"@channel/off {name}"));
	}

	/// <summary>
	/// The seven privilege characters of the "Chan Type" column (<c>src/extchat.c:2673-2679</c>). Admin
	/// and Wizard share a slot, with Admin winning.
	/// </summary>
	private static string ChannelTypeColumn(SharpChannel channel)
	{
		bool Has(string priv) => channel.Privs.Contains(priv, StringComparer.OrdinalIgnoreCase);
		char On(string priv, char letter) => Has(priv) ? letter : '-';

		return string.Concat(
			On("Disabled", 'D'),
			On("Player", 'P'),
			On("Object", 'T'),
			Has("Admin") ? 'A' : Has("Wizard") ? 'W' : '-',
			On("Quiet", 'Q'),
			On("Hide_Ok", 'H'),
			On("Open", 'o'));
	}

	/// <summary>
	/// The five lock characters plus the ownership marker (<c>src/extchat.c:2681-2688</c>). Note Penn's
	/// letter for the SEE lock is 'v', not 's' — 's' is taken by SPEAK.
	/// </summary>
	private static string LockColumn(SharpChannel channel, bool owned)
		=> string.Concat(
			string.IsNullOrEmpty(channel.JoinLock) ? '-' : 'j',
			string.IsNullOrEmpty(channel.SpeakLock) ? '-' : 's',
			string.IsNullOrEmpty(channel.ModLock) ? '-' : 'm',
			string.IsNullOrEmpty(channel.SeeLock) ? '-' : 'v',
			string.IsNullOrEmpty(channel.HideLock) ? '-' : 'h',
			owned ? '*' : '-');

	/// <summary>
	/// The viewer's own standing on the channel (<c>src/extchat.c:2690-2693</c>): Off, Gag or On, then a
	/// character each for their Quiet, Hide and Combine flags.
	/// </summary>
	private static string StatusColumn(SharpChannel.MemberAndStatus? membership)
	{
		if (membership is null)
		{
			return "Off";
		}

		var status = membership.Status;
		var state = (status.Gagged ?? false) ? "Gag" : "On";

		return $"{state} {((status.Mute ?? false) ? "Q" : "")}{((status.Hide ?? false) ? "H" : "")}{((status.Combine ?? false) ? "C" : "")}".TrimEnd();
	}
}
