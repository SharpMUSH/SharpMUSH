using SharpMUSH.Library.Markup;
using System.Collections.Immutable;
using SharpMUSH.Library.Authorization;
using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using System.Globalization;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>
/// PennMUSH's global mail aliases (<c>src/malias.c</c>): <c>@malias</c>, <c>malias()</c>, and the
/// <c>+alias</c> recipient of <c>@mail</c>. Every message and permission rule is Penn's, cited by function.
/// </summary>
/// <remarks>
/// One divergence: Penn destroys an alias by moving the last one into its slot, so <c>@malias/all</c>
/// numbers shift; here aliases keep their creation order.
/// </remarks>
public static class MailAliases
{
	public sealed record Services(IMediator Mediator, INotifyService Notify, IPermissionService Permissions,
		IConnectionService Connections, IHouseLookService House);

	/// <summary>The players a <c>+alias</c> recipient mails, and whether the send must go silent.</summary>
	/// <param name="Name">The alias as a recipient list names it, <c>+</c> and all.</param>
	public sealed record Recipients(SharpPlayer[] Members, bool Silent, string Name);

	/// <summary><c>MALIAS_TOKEN</c> (<c>hdrs/malias.h:13</c>).</summary>
	public const char Token = '+';

	/// <summary>do_malias_create's cap on one list.</summary>
	private const int MaxMembers = 100;

	/// <summary>do_malias_create — besides letters and digits, what an alias name may contain.</summary>
	private const string LegalPunctuation = "`$_-.'";

	/// <summary><c>malias_priv_table</c>: name, letter and bit, in Penn's order.</summary>
	private static readonly (string Name, char Letter, MailAliasPrivileges Bit)[] PrivilegeTable =
	[
		("Admin", 'A', MailAliasPrivileges.Admin),
		("Members", 'M', MailAliasPrivileges.Members),
		("Owner", 'O', MailAliasPrivileges.Owner)
	];

	private static bool IsMember(SharpMailAlias alias, AnySharpObject who)
		=> alias.Members.Contains(who.Object().DBRef.Number);

	private static bool IsOwner(SharpMailAlias alias, AnySharpObject who)
		=> alias.Owner == who.Object().DBRef.Number;

	/// <summary>
	/// <c>get_malias</c>'s gate, which send_mail_alias also applies before mailing: the owner, anyone for an
	/// alias with no use privileges, any admin, or a member when members may use it.
	/// </summary>
	private static async ValueTask<bool> MayUseAsync(SharpMailAlias alias, AnySharpObject who)
		=> IsOwner(alias, who)
			|| alias.UsePrivileges == MailAliasPrivileges.Everyone
			|| await who.IsPriv()
			|| (alias.UsePrivileges.HasFlag(MailAliasPrivileges.Members) && IsMember(alias, who));

	/// <summary>
	/// do_malias_list and fun_malias's listing gate. Unlike <see cref="MayUseAsync"/>, an admin sees an
	/// alias only when its use privileges include Admin.
	/// </summary>
	private static async ValueTask<bool> IsListedForAsync(SharpMailAlias alias, AnySharpObject who)
		=> IsOwner(alias, who)
			|| alias.UsePrivileges == MailAliasPrivileges.Everyone
			|| (alias.UsePrivileges.HasFlag(MailAliasPrivileges.Admin) && await who.IsPriv())
			|| (alias.UsePrivileges.HasFlag(MailAliasPrivileges.Members) && IsMember(alias, who));

	/// <summary>do_malias_members, fun_malias and send_mail_alias: who may see the member list.</summary>
	private static async ValueTask<bool> MaySeeMembersAsync(SharpMailAlias alias, AnySharpObject who)
		=> IsOwner(alias, who)
			|| alias.SeePrivileges == MailAliasPrivileges.Everyone
			|| await who.IsPriv()
			|| (alias.SeePrivileges.HasFlag(MailAliasPrivileges.Members) && IsMember(alias, who));

	private static IAsyncEnumerable<SharpMailAlias> AllAsync(Services services)
		=> services.Mediator.CreateStream(new GetMailAliasesQuery());

	/// <summary>
	/// <c>get_malias</c>: the alias <paramref name="name"/> (with its <c>+</c>) names, if
	/// <paramref name="who"/> may use it; <paramref name="who"/> null is GOD, who sees every alias.
	/// </summary>
	private static async ValueTask<SharpMailAlias?> FindAsync(Services services, AnySharpObject? who, string name)
	{
		if (name.Length == 0 || name[0] != Token)
		{
			return null;
		}

		var bare = name[1..];
		await foreach (var alias in AllAsync(services).Where(alias => alias.Name.Equals(bare, StringComparison.OrdinalIgnoreCase)))
		{
			if (who is null || await MayUseAsync(alias, who))
			{
				return alias;
			}
		}

		return null;
	}

	/// <summary>
	/// send_mail_alias (<c>extmail.c:3248</c>): the members a <c>+alias</c> recipient mails, or
	/// <see cref="NotFound"/> when <paramref name="name"/> is not an alias <paramref name="sender"/> may use.
	/// A sender who may not see the members is told the alias was mailed, and the send goes silent.
	/// </summary>
	public static async ValueTask<Found<Recipients>> RecipientsAsync(Services services, AnySharpObject sender,
		string name)
	{
		if (await FindAsync(services, sender, name) is not { } alias)
		{
			return new NotFound();
		}

		var silent = false;
		if (!await MaySeeMembersAsync(alias, sender))
		{
			silent = true;
			await services.Notify.Notify(sender, $"You sent your message to the '{alias.Name}' alias", sender);
		}

		var members = new List<SharpPlayer>();
		foreach (var member in alias.Members)
		{
			if (await services.Mediator.Send(new GetObjectNodeQuery(new DBRef(member))) is AnySharpObject and SharpPlayer player)
			{
				members.Add(player);
			}
		}

		return new Recipients([.. members], silent, Token + alias.Name);
	}

	/// <summary>cmd_malias (<c>src/cmds.c:1052</c>): the switch picks the action, the first one Penn tests winning.</summary>
	/// <remarks>
	/// Penn takes any unique switch prefix; SharpMUSH matches switches exactly, so the short forms the help
	/// documents (<c>/desc</c>, <c>/stat</c>, <c>/use</c>, <c>/see</c>) are registered as switches of their own.
	/// </remarks>
	public static async ValueTask<MString> Handle(Services services, AnySharpObject executor, string[] switches,
		string left, string right)
	{
		var action = Actions.FirstOrDefault(entry => entry.Switches.Any(name => switches.Contains(name, StringComparer.OrdinalIgnoreCase))).Run
			?? DefaultAsync;
		await action(services, executor, left, right);

		return MarkupText.Empty;
	}

	/// <summary>The switches cmd_malias tests, in the order it tests them, each with the action it runs.</summary>
	private static readonly (string[] Switches, Func<Services, AnySharpObject, string, string, ValueTask> Run)[] Actions =
	[
		(["LIST"], (services, executor, _, _) => ListAsync(services, executor)),
		(["ALL"], (services, executor, _, _) => AllListAsync(services, executor)),
		(["MEMBERS", "WHO"], (services, executor, left, _) => MembersAsync(services, executor, left)),
		(["CREATE"], CreateAsync),
		(["SET"], SetAsync),
		(["DESTROY"], (services, executor, left, _) => DestroyAsync(services, executor, left)),
		(["ADD"], AddAsync),
		(["REMOVE"], RemoveAsync),
		(["DESCRIBE", "DESC"], DescribeAsync),
		(["RENAME"], RenameAsync),
		(["STATS", "STAT"], (services, executor, _, _) => StatsAsync(services, executor)),
		(["CHOWN"], ChownAsync),
		(["USEFLAG", "USE"], (services, executor, left, right) => PrivilegesAsync(services, executor, left, right, members: false)),
		(["SEEFLAG", "SEE"], (services, executor, left, right) => PrivilegesAsync(services, executor, left, right, members: true)),
		(["NUKE"], (services, executor, _, _) => NukeAsync(services, executor)),
	];

	private static ValueTask Tell(Services services, AnySharpObject executor, MString message)
		=> services.Notify.Notify(executor, message, executor);

	/// <summary>Tells <paramref name="executor"/> <paramref name="message"/> as a <c>[MAIL]</c> notice of <paramref name="kind"/>.</summary>
	private static ValueTask Tell(Services services, AnySharpObject executor, string message, NoticeKind kind)
		=> Tell(services, executor, MailNotice.Of(message, kind));

	private static async ValueTask TellAllAsync(Services services, AnySharpObject executor, IEnumerable<MString> lines)
	{
		foreach (var line in lines)
		{
			await Tell(services, executor, line);
		}
	}

	/// <summary>do_malias: no switch lists, lists one alias's members, or creates.</summary>
	private static async ValueTask DefaultAsync(Services services, AnySharpObject executor, string left, string right)
	{
		if (left.Length == 0)
		{
			if (right.Length > 0)
			{
				await Tell(services, executor, "Invalid malias command.", NoticeKind.Warn);
				return;
			}

			await ListAsync(services, executor);
			return;
		}

		if (right.Length > 0)
		{
			await CreateAsync(services, executor, left, right);
		}
		else
		{
			await MembersAsync(services, executor, left);
		}
	}

	private static async ValueTask<string> OwnerNameAsync(Services services, int owner)
		=> await services.Mediator.Send(new GetObjectNodeQuery(new DBRef(owner))) is AnySharpObject found
			? found.Object().Name
			: "*NOTHING*";

	/// <summary>do_malias_list: the aliases the executor may see, with who may use and see each.</summary>
	private static async ValueTask ListAsync(Services services, AnySharpObject executor)
	{
		var rows = new List<string[]>();
		await foreach (var alias in AllAsync(services).Where((alias, _) => IsListedForAsync(alias, executor)))
		{
			rows.Add([$"{Token}{alias.Name}", alias.Description, PrivilegeColumn(alias.UsePrivileges), PrivilegeColumn(alias.SeePrivileges),
				await OwnerNameAsync(services, alias.Owner)]);
		}

		await TellSectionAsync(services, executor, rows,
			[
				new TableColumn(MarkupText.Plain("Name")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Description")) { Min = 10 },
				new TableColumn(MarkupText.Plain("Use")) { Wrap = false, Priority = 2 },
				new TableColumn(MarkupText.Plain("See")) { Wrap = false, Priority = 2 },
				new TableColumn(MarkupText.Plain("Owner")) { Wrap = false, Priority = 3 },
			]);
	}

	/// <summary>do_malias_all: every alias, numbered, for admin; anyone else gets the ordinary list.</summary>
	private static async ValueTask AllListAsync(Services services, AnySharpObject executor)
	{
		if (!await executor.IsPriv())
		{
			await ListAsync(services, executor);
			return;
		}

		var rows = new List<string[]>();
		var index = 0;
		await foreach (var alias in AllAsync(services))
		{
			rows.Add([$"#{index++}", $"{Token}{alias.Name}", alias.Description, await OwnerNameAsync(services, alias.Owner),
				alias.Members.Length.ToString(CultureInfo.InvariantCulture)]);
		}

		await TellSectionAsync(services, executor, rows,
			[
				new TableColumn(MarkupText.Plain("Num")) { Wrap = false, Priority = 3 },
				new TableColumn(MarkupText.Plain("Name")) { Wrap = false },
				new TableColumn(MarkupText.Plain("Description")) { Min = 10 },
				new TableColumn(MarkupText.Plain("Owner")) { Wrap = false, Priority = 2 },
				new TableColumn(MarkupText.Plain("Members")) { Alignment = Alignment.Right, Wrap = false, Priority = 2 },
			]);
	}

	/// <summary>The alias listing in a section, or a line saying there is nothing to list.</summary>
	private static ValueTask TellSectionAsync(Services services, AnySharpObject executor, List<string[]> rows, ImmutableArray<TableColumn> columns)
	{
		Block body = rows.Count == 0
			? new TextBlock(MarkupText.Plain("No mail aliases."))
			: ServerLayout.Listing(columns, rows);
		return services.Notify.Notify(executor, ServerLayout.Build(ServerLayout.Section(MarkupText.Plain("Mail aliases"), body), 78, services.House.Look), executor);
	}

	/// <summary>do_malias_members.</summary>
	private static async ValueTask MembersAsync(Services services, AnySharpObject executor, string name)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Alias '{name}' not found.", NoticeKind.Warn);
			return;
		}

		if (!await MaySeeMembersAsync(alias, executor))
		{
			await Tell(services, executor, string.Format(ErrorMessages.Notifications.PermissionDeniedAliasMembers, Token + alias.Name), NoticeKind.Error);
			return;
		}

		var names = new List<string>();
		foreach (var member in alias.Members)
		{
			names.Add(await OwnerNameAsync(services, member));
		}

		await Tell(services, executor, $"Alias {Token}{alias.Name}: {string.Join(", ", names)}", NoticeKind.Info);
	}

	/// <summary>do_malias_create.</summary>
	private static async ValueTask CreateAsync(Services services, AnySharpObject executor, string name, string list)
	{
		if (!executor.IsPlayer)
		{
			await Tell(services, executor, "Only players may create mail aliases.", NoticeKind.Error);
			return;
		}

		if (name.Length == 0 || list.Length == 0)
		{
			await Tell(services, executor, "What alias do you want to create?", NoticeKind.Warn);
			return;
		}

		if (name[0] != Token)
		{
			await Tell(services, executor, $"All Mail aliases must begin with '{Token}'.", NoticeKind.Warn);
			return;
		}

		if (name.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c) && !LegalPunctuation.Contains(c)))
		{
			await Tell(services, executor, "Invalid character in mail alias.", NoticeKind.Warn);
			return;
		}

		if (await FindAsync(services, null, name) is not null)
		{
			await Tell(services, executor, $"Mail Alias '{name}' already exists.", NoticeKind.Warn);
			return;
		}

		var (members, lines) = await ResolveListAsync(services, executor, name, list, existing: null);
		if (members.Count == 0)
		{
			await TellAllAsync(services, executor, lines);
			return;
		}

		var bare = name[1..];
		var created = await services.Mediator.Send(new CreateMailAliasCommand(new SharpMailAlias(bare, bare,
			executor.Object().DBRef.Number, [.. members], MailAliasPrivileges.Owner | MailAliasPrivileges.Members,
			MailAliasPrivileges.Owner)));

		if (created is not SharpMailAlias)
		{
			await Tell(services, executor, $"Mail Alias '{name}' already exists.", NoticeKind.Warn);
			return;
		}

		await TellAllAsync(services, executor, lines);
		await Tell(services, executor, $"Alias set '{name}' defined.", NoticeKind.Ok);
	}

	/// <summary>do_malias_set: replaces the member list.</summary>
	private static async ValueTask SetAsync(Services services, AnySharpObject executor, string name, string list)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Not a valid alias. Remember to prefix the alias name with {Token}.", NoticeKind.Warn);
			return;
		}

		if (list.Length == 0)
		{
			await Tell(services, executor, "You must set the alias to a non-empty list.", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		var (members, lines) = await ResolveListAsync(services, executor, name, list, existing: null);
		if (members.Count == 0)
		{
			await TellAllAsync(services, executor, lines);
			return;
		}

		if (!await UpdateAsync(services, executor, alias, alias with { Members = [.. members] }))
		{
			return;
		}

		await TellAllAsync(services, executor, lines);
		await Tell(services, executor, "Alias list set.", NoticeKind.Ok);
	}

	/// <summary>
	/// Writes a changed alias. Another command can destroy or rename the alias between its read and this
	/// write; then this says so and returns false, so the caller reports no success.
	/// </summary>
	private static async ValueTask<bool> UpdateAsync(Services services, AnySharpObject executor, SharpMailAlias alias,
		SharpMailAlias updated)
	{
		if (await services.Mediator.Send(new UpdateMailAliasCommand(alias.Name, updated)) is SharpMailAlias)
		{
			return true;
		}

		await Tell(services, executor, $"Mail Alias '{Token}{alias.Name}' not found.", NoticeKind.Warn);
		return false;
	}

	/// <summary>Why <see cref="MayManageAsync"/> refused: the alias is someone else's, and chat.admin would have done.</summary>
	private static string NotYours(SharpMailAlias alias)
		=> string.Format(ErrorMessages.Notifications.PermissionDeniedNotOwnerNeeds, Token + alias.Name, PortalPermission.ChatAdmin);

	/// <summary>The owner, or a wizard: who may change an alias.</summary>
	private static async ValueTask<bool> MayManageAsync(SharpMailAlias alias, AnySharpObject executor)
		=> IsOwner(alias, executor) || await executor.Can(PortalPermission.ChatAdmin);

	/// <summary>do_malias_destroy.</summary>
	private static async ValueTask DestroyAsync(Services services, AnySharpObject executor, string name)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Not a valid alias. Remember to prefix the alias name with {Token}.", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		await Tell(services, executor, "Alias Destroyed.", NoticeKind.Ok);
		await services.Mediator.Send(new DeleteMailAliasCommand(alias.Name));
	}

	/// <summary>do_malias_add: appends players not already on the alias.</summary>
	private static async ValueTask AddAsync(Services services, AnySharpObject executor, string name, string list)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Mail Alias '{name}' not found.", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		var (added, lines) = await ResolveListAsync(services, executor, name, list, existing: alias);
		if (added.Count == 0)
		{
			await TellAllAsync(services, executor, lines);
			return;
		}

		if (!await UpdateAsync(services, executor, alias,
			alias with { Members = [.. alias.Members, .. added] }))
		{
			return;
		}

		await TellAllAsync(services, executor, lines);
		await Tell(services, executor, $"Alias set '{name}' redefined.", NoticeKind.Ok);
	}

	/// <summary>do_malias_remove: Penn moves the last member into a removed one's place, and so does this.</summary>
	private static async ValueTask RemoveAsync(Services services, AnySharpObject executor, string name, string list)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Mail Alias '{name}' not found.", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		// Penn tells each line as it goes; these wait for the write, so a lost race claims no removal.
		var members = alias.Members.ToList();
		var lines = new List<MString>();
		foreach (var entry in SplitList(list))
		{
			if (await ResolvePlayerAsync(services, executor, entry) is not { } target)
			{
				lines.Add(MailNotice.Of($"No such player '{entry}'.", NoticeKind.Warn));
				continue;
			}

			var index = members.IndexOf(target.Object.DBRef.Number);
			if (index < 0)
			{
				lines.Add(MailNotice.Of($"player '{entry}' is not in alias {name}.", NoticeKind.Warn));
				continue;
			}

			members[index] = members[^1];
			members.RemoveAt(members.Count - 1);
			lines.Add(MailNotice.Of($"{await UnparseAsync(services, executor, target)} removed from alias {name}", NoticeKind.Ok));
		}

		if (!await UpdateAsync(services, executor, alias, alias with { Members = [.. members] }))
		{
			return;
		}

		await TellAllAsync(services, executor, lines);
		await Tell(services, executor, $"Alias set '{name}' redefined.", NoticeKind.Ok);
	}

	/// <summary>do_malias_desc.</summary>
	private static async ValueTask DescribeAsync(Services services, AnySharpObject executor, string name,
		string description)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Alias {name} not found.", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		if (!await UpdateAsync(services, executor, alias, alias with { Description = description }))
		{
			return;
		}

		await Tell(services, executor, "Description changed.", NoticeKind.Ok);
	}

	/// <summary>do_malias_rename. Penn checks only the token of the new name, not its characters.</summary>
	private static async ValueTask RenameAsync(Services services, AnySharpObject executor, string name, string newName)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, "I cannot find that alias!", NoticeKind.Warn);
			return;
		}

		if (newName.Length == 0 || newName[0] != Token)
		{
			await Tell(services, executor, $"Bad alias. Aliases must start with '{Token}'.", NoticeKind.Warn);
			return;
		}

		if (await FindAsync(services, null, newName) is not null)
		{
			await Tell(services, executor, "That name already exists!", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		var renamed = await services.Mediator.Send(new UpdateMailAliasCommand(alias.Name, alias with { Name = newName[1..] }));
		// A failed rename lost a race: either the alias went away or another took the new name first.
		await Tell(services, executor, renamed is SharpMailAlias
			? MailNotice.Of("Mail Alias renamed.", NoticeKind.Ok)
			: await FindAsync(services, null, $"{Token}{alias.Name}") is null
				? MailNotice.Of("I cannot find that alias!", NoticeKind.Warn)
				: MailNotice.Of("That name already exists!", NoticeKind.Warn));
	}

	/// <summary>do_malias_stats. Penn's "allocated slots" is its array's capacity; here it is the count.</summary>
	private static async ValueTask StatsAsync(Services services, AnySharpObject executor)
	{
		if (!await executor.IsPriv())
		{
			await Tell(services, executor, PermissionRefusal.Needs(PortalPermission.GameWizard, PortalPermission.GameRoyalty).Text, NoticeKind.Error);
			return;
		}

		var count = await AllAsync(services).CountAsync();
		await Tell(services, executor, $"Number of mail aliases defined: {count}", NoticeKind.Info);
		await Tell(services, executor, $"Allocated slots {count}", NoticeKind.Info);
	}

	/// <summary>do_malias_chown: wizards only, to a player lookup_player finds.</summary>
	private static async ValueTask ChownAsync(Services services, AnySharpObject executor, string name, string owner)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, $"Alias {name} not found.", NoticeKind.Warn);
			return;
		}

		if (!await executor.Can(PortalPermission.ChatAdmin))
		{
			await Tell(services, executor, "You cannot do that!", NoticeKind.Error);
			return;
		}

		if (await LookupPlayerAsync(services, owner) is not { } newOwner)
		{
			await Tell(services, executor, "I cannot find that player.", NoticeKind.Warn);
			return;
		}

		if (!await UpdateAsync(services, executor, alias,
			alias with { Owner = newOwner.Object.DBRef.Number }))
		{
			return;
		}

		await Tell(services, executor, "Owner changed for alias.", NoticeKind.Ok);
	}

	/// <summary>do_malias_privs: /useflag sets who may use the alias, /seeflag who may see its members.</summary>
	private static async ValueTask PrivilegesAsync(Services services, AnySharpObject executor, string name,
		string privileges, bool members)
	{
		if (await FindAsync(services, executor, name) is not { } alias)
		{
			await Tell(services, executor, "I cannot find that alias!", NoticeKind.Warn);
			return;
		}

		if (!await MayManageAsync(alias, executor))
		{
			await Tell(services, executor, NotYours(alias), NoticeKind.Error);
			return;
		}

		var parsed = ParsePrivileges(privileges);
		if (!await UpdateAsync(services, executor, alias, members
			? alias with { SeePrivileges = parsed }
			: alias with { UsePrivileges = parsed }))
		{
			return;
		}

		await Tell(services, executor,
			$"Permission to see/use alias '{name}' changed to {PrivilegesToString(parsed)}", NoticeKind.Ok);
	}

	/// <summary>do_malias_nuke: God only.</summary>
	private static async ValueTask NukeAsync(Services services, AnySharpObject executor)
	{
		if (!executor.IsGod())
		{
			await Tell(services, executor, "Only god can do that!", NoticeKind.Error);
			return;
		}

		await services.Mediator.Send(new DeleteAllMailAliasesCommand());
		await Tell(services, executor, "All mail aliases destroyed!", NoticeKind.Ok);
	}

	/// <summary>
	/// fun_malias: no argument lists the aliases the executor may see; an alias lists its members' dbrefs
	/// (or <c>#-1 PERMISSION DENIED</c>); a one-character argument that is no alias is the delimiter.
	/// </summary>
	public static async ValueTask<string> FunctionAsync(Services services, AnySharpObject executor, string[] args)
	{
		var separator = " ";
		if (args.Length >= 1)
		{
			if (await FindAsync(services, executor, args[0]) is { } alias)
			{
				if (args.Length >= 2 && args[1].Length > 0)
				{
					if (args[1].Length != 1) return ErrorMessages.Returns.SeparatorMustBeOneChar;
					separator = args[1];
				}

				return await MaySeeMembersAsync(alias, executor)
					? string.Join(separator, alias.Members.Select(member => $"#{member}"))
					: ErrorMessages.Returns.PermissionDenied;
			}

			if (args[0].Length > 1) return ErrorMessages.Returns.NoMatch;
			if (args[0].Length == 1) separator = args[0];
		}

		var names = await AllAsync(services)
			.Where((alias, _) => IsListedForAsync(alias, executor))
			.Select(alias => $"{Token}{alias.Name}")
			.ToListAsync();

		return string.Join(separator, names);
	}

	/// <summary>
	/// RhostMUSH's <c>mailalias()</c>: the members of <paramref name="name"/>, with or without its
	/// <c>+</c>, as space-separated dbrefs, or null when there is no such alias. Only wizards call it, so
	/// every alias is found and every member list shown.
	/// </summary>
	public static async ValueTask<string?> MembersAsync(Services services, string name)
	{
		var alias = await FindAsync(services, null, name.StartsWith(Token) ? name : $"{Token}{name}");
		return alias is null ? null : string.Join(" ", alias.Members.Select(member => $"#{member}"));
	}

	/// <summary>
	/// The list parser do_malias_create, _set, _add and _remove share: space-separated, with a double-quoted
	/// run taken whole.
	/// </summary>
	private static IEnumerable<string> SplitList(string list)
	{
		var position = 0;
		while (position < list.Length)
		{
			while (position < list.Length && list[position] == ' ') position++;
			if (position >= list.Length) yield break;

			if (list[position] == '"')
			{
				var close = list.IndexOf('"', position + 1);
				var end = close < 0 ? list.Length : close;
				yield return list[(position + 1)..end];
				position = close < 0 ? list.Length : close + 1;
				continue;
			}

			var space = list.IndexOf(' ', position);
			var stop = space < 0 ? list.Length : space;
			yield return list[position..stop];
			position = stop;
		}
	}

	/// <summary>
	/// Resolves a member list, with a line about each entry as Penn tells them. With
	/// <paramref name="existing"/>, a player already on it is refused (do_malias_add). The caller tells the
	/// lines once the alias is written, so a lost race claims no member; with no members, it tells them at once.
	/// </summary>
	private static async ValueTask<(List<int> Members, List<MString> Lines)> ResolveListAsync(Services services,
		AnySharpObject executor, string name, string list, SharpMailAlias? existing)
	{
		var members = new List<int>();
		var lines = new List<MString>();
		var entries = SplitList(list).ToList();
		var consumed = 0;

		foreach (var entry in entries)
		{
			consumed++;
			if (await ResolvePlayerAsync(services, executor, entry) is not { } target)
			{
				lines.Add(MailNotice.Of($"No such player '{entry}'.", NoticeKind.Warn));
			}
			else if (existing is not null && existing.Members.Contains(target.Object.DBRef.Number))
			{
				lines.Add(MailNotice.Of($"player '{entry}' exists already in alias {name}.", NoticeKind.Warn));
			}
			else
			{
				lines.Add(MailNotice.Of($"{await UnparseAsync(services, executor, target)} added to alias {name}", NoticeKind.Ok));
				members.Add(target.Object.DBRef.Number);
			}

			if (members.Count == MaxMembers) break;
		}

		if (consumed < entries.Count)
		{
			lines.Add(MailNotice.Of("Alias list is restricted to maximal 100 entries!", NoticeKind.Warn));
		}

		if (members.Count == 0)
		{
			lines.Add(MailNotice.Of("No valid recipients for alias-list!", NoticeKind.Warn));
		}

		return (members, lines);
	}

	/// <summary>An entry of a member list: <c>me</c>, <c>#dbref</c>, or what lookup_player finds; players only.</summary>
	private static async ValueTask<SharpPlayer?> ResolvePlayerAsync(Services services, AnySharpObject executor,
		string entry)
	{
		if (entry.Equals("me", StringComparison.OrdinalIgnoreCase))
		{
			return executor is SharpPlayer self ? self : null;
		}

		if (entry.StartsWith('#'))
		{
			// atoi: the leading digits, or 0.
			var digits = new string(entry.Skip(1).TakeWhile(char.IsAsciiDigit).ToArray());
			var number = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
			return await services.Mediator.Send(new GetObjectNodeQuery(new DBRef(number))) is AnySharpObject and SharpPlayer found
				? found
				: null;
		}

		return await LookupPlayerAsync(services, entry);
	}

	/// <summary>
	/// <c>lookup_player</c> (<c>src/plyrlist.c:163</c>): a <c>#dbref</c> is tested on the name as given,
	/// and only then is one leading <c>*</c> dropped before the exact name or alias lookup. So
	/// <c>*#42</c> asks for a player named <c>#42</c>, and <c>**God</c> for one named <c>*God</c>.
	/// </summary>
	private static async ValueTask<SharpPlayer?> LookupPlayerAsync(Services services, string name)
	{
		if (name.Length == 0)
		{
			return null;
		}

		if (name[0] == '#')
		{
			return DBRef.TryParse(name, out var dbref) && dbref is { } reference
					&& await services.Mediator.Send(new GetObjectNodeQuery(reference)) is AnySharpObject and SharpPlayer byDbref
				? byDbref
				: null;
		}

		var bare = name[0] == '*' ? name[1..] : name;

		return bare.Length == 0
			? null
			: await services.Mediator.CreateStream(new GetPlayerQuery(bare)).FirstOrDefaultAsync();
	}

	/// <summary><c>unparse_object(player, target, AN_SYS)</c>: the name, with dbref and flags when the viewer may see them.</summary>
	private static ValueTask<string> UnparseAsync(Services services, AnySharpObject viewer, SharpPlayer target)
		=> MessageFormatting.UnparseObjectAsync(services.Permissions, viewer, new AnySharpObject(target), services.Connections);

	/// <summary>get_shortprivs: one of the Use and See columns of the list, <c>E</c> for everyone.</summary>
	private static string PrivilegeColumn(MailAliasPrivileges privileges)
	{
		if (privileges == MailAliasPrivileges.Everyone) return "E-";

		var first = privileges.HasFlag(MailAliasPrivileges.Members) ? 'M' : '-';
		var second = privileges.HasFlag(MailAliasPrivileges.Admin) ? 'A' : '-';
		if (first == '-' && second == '-') second = 'O';
		return $"{first}{second}";
	}

	/// <summary>
	/// <c>string_to_privs(malias_priv_table, str, 0)</c>: space-separated words, <c>!</c> negating; a
	/// one-letter word is a letter, a longer one a prefix of a name; a lone word that matched nothing is
	/// read as a run of letters.
	/// </summary>
	private static MailAliasPrivileges ParsePrivileges(string text)
	{
		var yes = MailAliasPrivileges.Everyone;
		var no = MailAliasPrivileges.Everyone;
		var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

		foreach (var raw in words)
		{
			var negate = raw[0] == '!';
			var word = negate ? raw[1..] : raw;
			if (word.Length == 0) continue;

			var bits = word.Length == 1 ? Letters(word) : MailAliasPrivileges.Everyone;
			if (bits == MailAliasPrivileges.Everyone)
			{
				bits = PrivilegeTable
					.Where(entry => entry.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
					.Select(entry => entry.Bit)
					.FirstOrDefault();
			}

			if (negate) no |= bits;
			else yes |= bits;
		}

		if (yes == MailAliasPrivileges.Everyone && no == MailAliasPrivileges.Everyone && words.Length == 1)
		{
			return Letters(text.Trim());
		}

		return yes & ~no;
	}

	/// <summary><c>letter_to_privs</c> from nothing: each letter sets its bit, <c>!</c> before one clears it.</summary>
	private static MailAliasPrivileges Letters(string text)
	{
		var yes = MailAliasPrivileges.Everyone;
		var no = MailAliasPrivileges.Everyone;
		for (var i = 0; i < text.Length; i++)
		{
			var negate = text[i] == '!';
			if (negate && ++i >= text.Length) break;

			var bit = PrivilegeTable.FirstOrDefault(entry => entry.Letter == text[i]).Bit;
			if (negate) no |= bit;
			else yes |= bit;
		}

		return yes & ~no;
	}

	/// <summary><c>privs_to_string</c>: the names of the bits set, in table order.</summary>
	private static string PrivilegesToString(MailAliasPrivileges privileges)
		=> string.Join(" ", PrivilegeTable.Where(entry => privileges.HasFlag(entry.Bit) && entry.Bit != 0)
			.Select(entry => entry.Name));
}
