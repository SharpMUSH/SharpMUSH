using SharpMUSH.Library.Authorization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using System.Collections.Immutable;
using SharpMUSH.Library.Markup;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using DotNext.Collections.Generic;
using System.Diagnostics;
using System.Buffers;
using System.Collections.Concurrent;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands : ICommandRestrictionApplier
{
	/// <summary>
	/// PennMUSH's <c>DEF_FUNCTION_ARGS</c> (hdrs/function.h:133) — what <c>@function</c> gives a
	/// definition that names no maximum.
	/// </summary>
	private const int DefaultUserFunctionArguments = 10;

	/// <summary>
	/// PennMUSH's <c>MAX_STACK_ARGS</c> (hdrs/conf.h:29) — the positional arguments an invocation can
	/// carry as <c>%0</c>-<c>%9</c> and <c>v(N)</c>, and so the ceiling on either declared bound.
	/// </summary>
	private const int MaximumStackArguments = 30;

	[SharpCommand(Name = "@COMMAND",
		Switches =
		[
			"ADD", "ALIAS", "ARGS", "CLONE", "DELETE", "EQSPLIT", "LSARGS", "RSARGS", "NOEVAL", "ON", "OFF", "QUIET", "ENABLE",
			"DISABLE", "RESTRICT", "NOPARSE", "RSNOPARSE"
		], Behavior = CB.Default | CB.EqSplit, MinArgs = 1, MaxArgs = 2, ParameterNames = ["object", "command", "code"])]
	public async ValueTask<Option<CallState>> Command(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches.ToArray();

		var commandName = args.Count == 0 ? null : args["0"].Message.ToPlainText()?.ToUpper();
		if (string.IsNullOrEmpty(commandName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandMustSpecifyName), executor);
			return new CallState(ErrorMessages.Returns.NoCommandSpecified);
		}

		var rightSide = args.GetValueOrDefault("1")?.Message.ToPlainText();

		// cmd_command: /add, /alias and /clone are Wizard, /delete is God; each answers for itself.
		return CommandActionSwitches.FirstOrDefault(switches.Contains) switch
		{
			"ADD" => await AddCommandAsync(executor, commandName, switches),
			"ALIAS" => await AliasCommandAsync(executor, commandName, rightSide?.Trim().ToUpperInvariant() ?? "", switches.Contains("QUIET")),
			"CLONE" => await CloneCommandAsync(executor, commandName, rightSide?.Trim().ToUpperInvariant() ?? ""),
			"DELETE" => await DeleteCommandAsync(executor, commandName),
			"ARGS" => await NameCommandArgumentsAsync(executor, commandName, rightSide),
			_ => await ConfigureAndDescribeCommandAsync(executor, commandName, switches, rightSide ?? "")
		};
	}

	/// <summary>The <c>@command</c> switches that act on their own, in the order <c>cmd_command</c> tries them.</summary>
	private static readonly string[] CommandActionSwitches = ["ADD", "ALIAS", "CLONE", "DELETE", "ARGS"];

	/// <summary>
	/// @command/args &lt;command&gt;=&lt;names&gt;: the command's hooks also read its arguments under these
	/// space-separated names, in order. No names clears them.
	/// </summary>
	private async ValueTask<Option<CallState>> NameCommandArgumentsAsync(AnySharpObject executor, string commandName, string? names)
	{
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		if (!CommandLibrary.TryGetValue(commandName, out var command))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandNoSuchCommand), executor);
			return new CallState(ErrorMessages.Returns.CommandNotFound);
		}

		if (ArgHelpers.ArgumentNames(names) is not string[] argumentNames)
		{
			await NotifyService.Notify(executor, ErrorMessages.Returns.BadArgumentName, executor);
			return new CallState(ErrorMessages.Returns.BadArgumentName);
		}

		CommandLibrary.MutateMetadata(() => command.LibraryInformation.Attribute.ArgumentNames = argumentNames);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandArgumentNamesFormat), executor,
			command.LibraryInformation.Attribute.Name, argumentNames.Length == 0 ? "-" : string.Join(" ", argumentNames));
		return CallState.Empty;
	}

	/// <summary>The <c>@command</c> switches that change a command's state, which only a wizard may use.</summary>
	private static bool IsCommandStateSwitch(string sw) => sw is "ON" or "OFF" or "ENABLE" or "DISABLE" or "RESTRICT";

	/// <summary>
	/// <c>@command &lt;name&gt;</c> without /add, /alias, /clone or /delete: a wizard's state switches act,
	/// then the command is described unless /quiet.
	/// </summary>
	private async ValueTask<Option<CallState>> ConfigureAndDescribeCommandAsync(AnySharpObject executor, string commandName,
		string[] switches, string restriction)
	{
		// A disabled command is still found here, as command_find still finds it in Penn.
		if (CommandToDescribe(commandName) is not (var commandInfo, var disabled))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandNoSuchCommand), executor);
			return new CallState(ErrorMessages.Returns.CommandNotFound);
		}

		// cmd_command: for a wizard, the state switches act, then the command is described.
		if (await executor.Can(PortalPermission.ConfigAdmin))
		{
			if (await ApplyCommandStateSwitchesAsync(executor, commandName, commandInfo.LibraryInformation, switches, restriction) is { } refused)
			{
				return refused;
			}

			disabled = !CommandLibrary.ContainsKey(commandName) && DisabledCommandFor(commandName) is not null;
		}
		else if (switches.Any(IsCommandStateSwitch))
		{
			return await NotifyService.PermissionDeniedNeeds(executor, PortalPermission.ConfigAdmin);
		}

		if (switches.Contains("QUIET"))
		{
			return CallState.Empty;
		}

		await DescribeCommandAsync(executor, commandInfo.LibraryInformation.Attribute, disabled);
		return CallState.Empty;
	}

	/// <summary>The command <c>@command</c> describes, live or parked by <c>@command/disable</c>, and whether it is parked.</summary>
	private ((CommandDefinition LibraryInformation, bool IsSystem) Info, bool Disabled)? CommandToDescribe(string commandName)
		=> CommandLibrary.TryGetValue(commandName, out var live) ? (live, false)
			: DisabledCommandFor(commandName) is { } parked ? (parked[0].Value, true)
			: null;

	/// <summary>/on or /enable, else /off or /disable, then /restrict: the refusal of the first that refuses.</summary>
	private async ValueTask<CallState?> ApplyCommandStateSwitchesAsync(AnySharpObject executor, string commandName,
		CommandDefinition definition, string[] switches, string restriction)
	{
		if (switches.Contains("ON") || switches.Contains("ENABLE"))
		{
			EnableCommand(commandName);
		}
		else if ((switches.Contains("OFF") || switches.Contains("DISABLE"))
						 && await DisableCommandAsync(executor, definition) is CallState disableRefused)
		{
			return disableRefused;
		}

		if (switches.Contains("RESTRICT")
				&& await RestrictCommandAsync(executor, definition, restriction) is CallState restrictRefused)
		{
			return restrictRefused;
		}

		return null;
	}

	/// <summary>
	/// cmd_command (src/command.c:2197): name, flags, lock, failure message, switches, then how
	/// each side of the = is parsed, and last do_hook_list's hooks.
	/// </summary>
	private async ValueTask DescribeCommandAsync(AnySharpObject executor, SharpCommandAttribute attr, bool disabled)
	{
		var behavior = attr.Behavior;
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoNameFormat), executor, attr.Name, disabled ? "Disabled" : "Enabled");

		var flags = new List<string>();
		if (behavior.HasFlag(CB.Switches)) flags.Add("Switches");
		if (behavior.HasFlag(CB.EqSplit)) flags.Add("Eqsplit");
		if (behavior.HasFlag(CB.NoApp)) flags.Add("NoApp");
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoFlagsFormat), executor, string.Join(", ", flags));

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoLockFormat), executor,
			string.IsNullOrEmpty(attr.CommandLock) ? "*UNLOCKED*" : attr.CommandLock);

		if (!string.IsNullOrEmpty(attr.RestrictMessage))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoFailureMsgFormat), executor, attr.RestrictMessage);
		}

		if (attr.ArgumentNames.Length > 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoArgumentNamesFormat), executor,
				string.Join(" ", attr.ArgumentNames));
		}

		await DescribeCommandSwitchesAsync(executor, attr);
		await DescribeCommandParsingAsync(executor, behavior);
		await DescribeCommandHooksAsync(executor, attr.Name);
	}

	private async ValueTask DescribeCommandSwitchesAsync(AnySharpObject executor, SharpCommandAttribute attr)
	{
		if (attr.Switches is not { Length: > 0 })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoNoSwitches), executor);
			return;
		}

		// dyn_switch_list is the sorted switch table, and each switch is named in capitals.
		var switchNames = attr.Switches.Select(sw => sw.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoSwitchesFormat), executor, string.Join(", ", switchNames));
	}

	private async ValueTask DescribeCommandParsingAsync(AnySharpObject executor, CommandBehavior behavior)
	{
		var leftside = new List<string>();
		if (behavior.HasFlag(CB.LSArgs) || behavior.HasFlag(CB.Args)) leftside.Add("Args");
		if (behavior.HasFlag(CB.NoParse)) leftside.Add("Noparse");
		if (!behavior.HasFlag(CB.EqSplit))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoArgumentsFormat), executor, string.Join(", ", leftside));
			return;
		}

		var rightside = new List<string>();
		if (behavior.HasFlag(CB.RSArgs)) rightside.Add("Args");
		if (behavior.HasFlag(CB.RSNoParse)) rightside.Add("Noparse");
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoLeftsideFormat), executor, string.Join(", ", leftside));
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoRightsideFormat), executor, string.Join(", ", rightside));
	}

	/// <summary>
	/// do_hook_list(executor, arg_left, 0): a Wizard or HOOK-powered caller sees the hooks, in
	/// before, after, ignore, override, extend order; nothing is said when there are none.
	/// </summary>
	private async ValueTask DescribeCommandHooksAsync(AnySharpObject executor, string commandName)
	{
		if (!await executor.Can(PortalPermission.ConfigAdmin) && !await executor.HasPower("HOOK"))
		{
			return;
		}

		var hooks = await HookService.GetAllHooksAsync(commandName);
		foreach (var hookType in HookTypes.Where(hooks.ContainsKey))
		{
			var hook = hooks[hookType];
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandInfoHookFormat), executor,
				HookDisplayName(hookType, hook), hook.TargetObject.Number, hook.AttributeName);
		}
	}

	private static readonly string[] HookTypes = ["BEFORE", "AFTER", "IGNORE", "OVERRIDE", "EXTEND"];

	/// <summary>The hook's type in lower case, with an inline override or extend's own switches after it.</summary>
	private static string HookDisplayName(string hookType, CommandHook hook)
		=> hookType is "OVERRIDE" or "EXTEND" && hook.Inline
			? hookType.ToLowerInvariant() + "/inline" + (hook.NoBreak ? "/nobreak" : "") + (hook.Localize ? "/localize" : "") + (hook.ClearRegs ? "/clearregs" : "")
			: hookType.ToLowerInvariant();

	/// <summary>
	/// Commands <c>@command/disable</c> has taken out of the table, keyed by the command's name, with
	/// every name (the command and its aliases) it was reachable by. Penn marks a disabled command
	/// CMD_T_DISABLED and then treats it as no command at all (<c>src/command.c:1320</c>), so the line
	/// falls through to $-commands and HUH; taking it out of the table is how that happens here.
	/// </summary>
	private readonly Dictionary<string, List<KeyValuePair<string, (CommandDefinition LibraryInformation, bool IsSystem)>>> _disabledCommands
		= new(StringComparer.OrdinalIgnoreCase);

	private readonly Lock _commandTableLock = new();

	/// <summary>
	/// The commands the engine invokes by name rather than by matching what was typed. They cannot be
	/// taken out of the table: the engine would find nothing to run.
	/// </summary>
	private static readonly HashSet<string> CommandsTheGameRuns = new(["HUH_COMMAND", "@CHAT", "GOTO"], StringComparer.OrdinalIgnoreCase);

	/// <summary>What <c>@command/add</c> installs: Penn's <c>cmd_unimplemented</c>, for a hook to replace.</summary>
	private async ValueTask<Option<CallState>> CommandAddedWithoutHook(IMUSHCodeParser parser)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandNotImplemented), executor);
		return new None();
	}

	/// <summary>Whether <paramref name="definition"/> was made by <c>@command/add</c> (or cloned from one).</summary>
	private bool IsAddedCommand(CommandDefinition definition)
		=> definition.Command.Method == ((Func<IMUSHCodeParser, ValueTask<Option<CallState>>>)CommandAddedWithoutHook).Method;

	private List<KeyValuePair<string, (CommandDefinition LibraryInformation, bool IsSystem)>>? DisabledCommandFor(string name)
	{
		lock (_commandTableLock)
		{
			return _disabledCommands.Values.FirstOrDefault(entries => entries.Any(entry => entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase)));
		}
	}

	private async ValueTask<bool> ValidCommandName(string name)
		=> name.Length > 0 && await ValidateService.Valid(IValidateService.ValidationType.CommandName, MarkupText.Plain(name), new None());

	/// <summary>The <c>@command/add</c> switches that say how the new command's arguments are parsed.</summary>
	private static readonly (string Switch, CommandBehavior Behavior)[] AddedCommandBehaviors =
	[
		("NOPARSE", CommandBehavior.NoParse),
		("RSARGS", CommandBehavior.RSArgs),
		("LSARGS", CommandBehavior.LSArgs),
		("EQSPLIT", CommandBehavior.EqSplit),
		("RSNOPARSE", CommandBehavior.RSNoParse)
	];

	/// <summary>
	/// <c>do_command_add</c> (<c>src/command.c:1923</c>): a new command that does nothing until it is
	/// hooked, parsed as its switches say. Unless it is /noparse and /rsnoparse both, it also takes a
	/// /noeval switch, which leaves its arguments unevaluated for that one use.
	/// </summary>
	private async ValueTask<Option<CallState>> AddCommandAsync(AnySharpObject executor, string name, string[] switches)
	{
		if (switches.Contains("NOEVAL"))
		{
			await NotifyService.NotifyLocalizedNotice(executor, nameof(ErrorMessages.Notifications.CommandNoevalNoLongerNoparse), executor,
				"COMMAND", NoticeKind.Warn);
		}

		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		if (FindCommand(name) is { } taken)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAlreadyExistsFormat), executor,
				taken.LibraryInformation.Attribute.Name);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		if (!await ValidCommandName(name))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandBadName), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		AddUnhookedCommand(name, AddedCommandBehaviors
			.Where(entry => switches.Contains(entry.Switch))
			.Aggregate(CommandBehavior.Default, (combined, entry) => combined | entry.Behavior));

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAddedFormat), executor, name);
		return new CallState(name);
	}

	/// <summary>
	/// Puts a command that does nothing until it is hooked in the table, parsed as <paramref name="behavior"/> says.
	/// With <paramref name="keepExisting"/>, a command already in the table under that name stays as it is, and one
	/// <c>@command/disable</c> or a restriction parked stays parked.
	/// </summary>
	private void AddUnhookedCommand(string name, CommandBehavior behavior, bool keepExisting = false)
	{
		var attribute = new SharpCommandAttribute
		{
			Name = name,
			Behavior = behavior,
			Switches = behavior.HasFlag(CommandBehavior.NoParse) && behavior.HasFlag(CommandBehavior.RSNoParse) ? [] : ["NOEVAL"]
		};

		lock (_commandTableLock)
		{
			if (keepExisting && (CommandLibrary.ContainsKey(name)
				|| _disabledCommands.Values.Any(entries => entries.Any(entry => entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase)))))
			{
				return;
			}

			CommandLibrary[name] = (new CommandDefinition(attribute, CommandAddedWithoutHook), true);
			CommandTrie.Invalidate(CommandLibrary);
		}

		RememberRestriction(attribute);
	}

	/// <summary>
	/// <c>alias_command</c>: a second name for an existing command, which must not already be taken. A
	/// <paramref name="name"/> with switches (<c>@FORCE/INPLACE</c>) gives an alias that runs the command with them.
	/// </summary>
	private async ValueTask<Option<CallState>> AliasCommandAsync(AnySharpObject executor, string name, string alias, bool quiet)
	{
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		if (!await ValidCommandName(alias))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAliasBadName), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		bool aliased;
		lock (_commandTableLock)
		{
			aliased = name.Contains('/')
				? SwitchAliasDefinition(name) is { } carrying && CommandLibrary.TryAdd(alias, (carrying, true))
				: CommandLibrary.TryGetValue(name, out var command) && CommandLibrary.TryAdd(alias, command);
			CommandTrie.Invalidate(CommandLibrary);
		}

		if (!aliased)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAliasFailed), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		if (!quiet)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAliasSet), executor);
		}

		return new CallState(alias);
	}

	/// <summary>
	/// <c>do_command_clone</c> (<c>src/command.c:1960</c>): a separate command that starts as a copy of
	/// the original — its parsing, switches, lock and hooks — and can then be restricted or hooked
	/// on its own.
	/// </summary>
	private async ValueTask<Option<CallState>> CloneCommandAsync(AnySharpObject executor, string original, string clone)
	{
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		if (!CommandLibrary.TryGetValue(original, out var source))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandNoSuchCommand), executor);
			return new CallState(ErrorMessages.Returns.CommandNotFound);
		}

		if (!await ValidCommandName(clone) || CommandLibrary.ContainsKey(clone) || DisabledCommandFor(clone) is not null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandBadName), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		await CloneCommandEntry(source, clone);

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandCloned), executor);
		return new CallState(clone);
	}

	/// <summary>
	/// Puts <paramref name="clone"/> in the table as a copy of <paramref name="source"/>: its parsing, switches, lock
	/// and, unless <paramref name="copyHooks"/> is false, hooks.
	/// </summary>
	private async ValueTask CloneCommandEntry((CommandDefinition LibraryInformation, bool IsSystem) source, string clone,
		bool copyHooks = true)
	{
		var from = source.LibraryInformation.Attribute;
		var attribute = new SharpCommandAttribute
		{
			Name = clone,
			MinArgs = from.MinArgs,
			MaxArgs = from.MaxArgs,
			CommandLock = from.CommandLock,
			RestrictMessage = from.RestrictMessage,
			Behavior = from.Behavior,
			Switches = from.Switches is null ? null : [.. from.Switches],
			SingleArgumentSwitches = [.. from.SingleArgumentSwitches],
			ParameterNames = [.. from.ParameterNames]
		};

		lock (_commandTableLock)
		{
			CommandLibrary[clone] = (source.LibraryInformation with { Attribute = attribute }, source.IsSystem);
			CommandTrie.Invalidate(CommandLibrary);
		}

		RememberRestriction(attribute);
		if (!copyHooks) return;

		foreach (var (type, hook) in await HookService.GetAllHooksAsync(from.Name))
		{
			await HookService.SetHookAsync(clone, type, hook.TargetObject, hook.AttributeName,
				hook.Inline, hook.NoBreak, hook.Localize, hook.ClearRegs);
		}
	}

	/// <summary>
	/// <c>do_command_delete</c> (<c>src/command.c:2067</c>), God only: an alias is simply removed; a
	/// command is removed with all its aliases, and only if <c>@command/add</c> made it.
	/// </summary>
	private async ValueTask<Option<CallState>> DeleteCommandAsync(AnySharpObject executor, string name)
	{
		if (await PermissionService.Check(executor, Requires.God()) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		// command_find_exact still finds a disabled command, so /delete reaches one too.
		if (FindCommand(name) is not { } command)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandNoSuchCommand), executor);
			return new CallState(ErrorMessages.Returns.CommandNotFound);
		}

		var definition = command.LibraryInformation;
		if (!definition.Attribute.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
		{
			await ForgetCommandNamesAsync([name]);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandRemovedFormat), executor, name);
			return new CallState(name);
		}

		if (!IsAddedCommand(definition))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandCannotDeleteBuiltin), executor);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		var removed = await ForgetCommandNamesAsync(NamesOf(definition.Attribute));

		await NotifyService.NotifyLocalized(executor,
			removed > 1 ? nameof(ErrorMessages.Notifications.CommandRemovedWithAliasesFormat) : nameof(ErrorMessages.Notifications.CommandRemovedFormat),
			executor, name);
		return new CallState(name);
	}

	/// <summary>
	/// The command <paramref name="name"/> names, whether it is in the table or <c>@command/disable</c>
	/// has parked it — <c>command_find_exact</c> finds a disabled command too.
	/// </summary>
	private (CommandDefinition LibraryInformation, bool IsSystem)? FindCommand(string name)
	{
		if (CommandLibrary.TryGetValue(name, out var live))
		{
			return live;
		}

		lock (_commandTableLock)
		{
			return _disabledCommands.Values
				.SelectMany(entries => entries)
				.Where(entry => entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
				.Select(entry => ((CommandDefinition, bool)?)entry.Value)
				.FirstOrDefault();
		}
	}

	/// <summary>Every name <paramref name="attribute"/>'s command answers to, parked ones included.</summary>
	private string[] NamesOf(SharpCommandAttribute attribute)
	{
		lock (_commandTableLock)
		{
			return
			[
				.. CommandLibrary.Where(entry => ReferenceEquals(entry.Value.LibraryInformation.Attribute, attribute)).Select(entry => entry.Key),
				.. _disabledCommands.Values.SelectMany(entries => entries)
					.Where(entry => ReferenceEquals(entry.Value.LibraryInformation.Attribute, attribute)).Select(entry => entry.Key)
			];
		}
	}

	/// <summary>
	/// Forgets <paramref name="names"/> entirely: out of the table, out of the disabled parking, and
	/// out of the hook service. Penn frees the COMMAND_INFO and its hooks with it
	/// (<c>src/command.c:2100-2104</c>), so a name added again comes back unhooked — an alias as much
	/// as the command itself.
	/// </summary>
	private async ValueTask<int> ForgetCommandNamesAsync(string[] names)
	{
		lock (_commandTableLock)
		{
			foreach (var name in names)
			{
				CommandLibrary.Remove(name);
			}

			foreach (var (parked, entries) in _disabledCommands.ToArray())
			{
				entries.RemoveAll(entry => names.Contains(entry.Key, StringComparer.OrdinalIgnoreCase));
				if (entries.Count == 0)
				{
					_disabledCommands.Remove(parked);
				}
			}

			CommandTrie.Invalidate(CommandLibrary);
		}

		foreach (var name in names)
		{
			foreach (var (type, _) in await HookService.GetAllHooksAsync(name))
			{
				await HookService.ClearHookAsync(name, type);
			}
		}

		return names.Length;
	}

	/// <summary>
	/// Removes, as <c>@command/delete</c> would, each command among <paramref name="commandNames"/> that
	/// <c>@command/add</c> made (or was cloned from one) and that no name of it has a hook on any more:
	/// such a command only answers "not implemented". A built-in command, and an added one still hooked,
	/// stay.
	/// </summary>
	/// <returns>The names of the commands removed (their aliases went with them).</returns>
	internal async ValueTask<IReadOnlyList<string>> ForgetUnhookedAddedCommandsAsync(IEnumerable<string> commandNames)
	{
		var forgotten = new List<string>();
		foreach (var name in commandNames.Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (FindCommand(name) is not { } command || !IsAddedCommand(command.LibraryInformation))
			{
				continue;
			}

			var names = NamesOf(command.LibraryInformation.Attribute);
			var hooked = false;
			foreach (var commandName in names)
			{
				hooked |= (await HookService.GetAllHooksAsync(commandName)).Count > 0;
			}

			if (hooked)
			{
				continue;
			}

			await ForgetCommandNamesAsync(names);
			forgotten.Add(command.LibraryInformation.Attribute.Name);
		}

		return forgotten;
	}

	/// <summary>
	/// Takes <paramref name="definition"/> out of the table under every name it has, keeping them for
	/// <see cref="EnableCommand"/>. <c>@command</c> itself stays: "@command is ALWAYS enabled."
	/// </summary>
	private async ValueTask<Option<CallState>> DisableCommandAsync(AnySharpObject executor, CommandDefinition definition)
	{
		if (definition.Attribute.Name.Equals("@COMMAND", StringComparison.OrdinalIgnoreCase))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandAlwaysEnabled), executor);
			return new None();
		}

		if (CommandsTheGameRuns.Contains(definition.Attribute.Name))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandCalledByTheGameFormat), executor, definition.Attribute.Name);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		ParkCommand(definition);
		return new None();
	}

	/// <summary>Takes a command out of the table under every name it has, keeping them for <see cref="EnableCommand"/>.</summary>
	private void ParkCommand(CommandDefinition definition)
	{
		lock (_commandTableLock)
		{
			var entries = CommandLibrary.Where(entry => ReferenceEquals(entry.Value.LibraryInformation.Attribute, definition.Attribute)).ToList();
			foreach (var entry in entries)
			{
				CommandLibrary.Remove(entry.Key);
			}

			if (entries.Count > 0)
			{
				_disabledCommands[definition.Attribute.Name] = entries;
			}

			CommandTrie.Invalidate(CommandLibrary);
		}
	}

	/// <summary>Puts a disabled command back under every name it had.</summary>
	private void EnableCommand(string name)
		=> EnableParked(entry => entry.Key.Equals(name, StringComparison.OrdinalIgnoreCase));

	/// <summary>Puts the command <paramref name="attribute"/> belongs to back, if it is disabled.</summary>
	private void EnableCommand(SharpCommandAttribute attribute)
		=> EnableParked(entry => ReferenceEquals(entry.Value.LibraryInformation.Attribute, attribute));

	private void EnableParked(Func<KeyValuePair<string, (CommandDefinition LibraryInformation, bool IsSystem)>, bool> names)
	{
		lock (_commandTableLock)
		{
			var parked = _disabledCommands.FirstOrDefault(disabled => disabled.Value.Any(names));
			if (parked.Value is null)
			{
				return;
			}

			foreach (var (key, value) in parked.Value)
			{
				CommandLibrary.TryAdd(key, value);
			}

			_disabledCommands.Remove(parked.Key);
			CommandTrie.Invalidate(CommandLibrary);
		}
	}

	/// <summary>
	/// <c>restrict_command</c> (<c>src/command.c:1719</c>): who may use the command, given as a lock or
	/// as Penn's restriction words — a flag or power name, <c>admin</c>, <c>player</c>/<c>thing</c>/
	/// <c>room</c>/<c>exit</c>/<c>any</c>, <c>god</c>, <c>noguest</c>, <c>nogagged</c>, <c>nofixed</c>,
	/// SharpMUSH's <c>noapp</c>, each negated with <c>!</c> — and <c>nobody</c>, which disables it.
	/// </summary>
	private async ValueTask<Option<CallState>> RestrictCommandAsync(AnySharpObject executor, CommandDefinition definition, string restriction)
	{
		var quote = restriction.IndexOf('"');
		var message = quote >= 0 ? restriction[(quote + 1)..].Trim() : null;
		var words = (quote >= 0 ? restriction[..quote] : restriction).Trim();
		if (words.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandHowToRestrict), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		// Penn's logging words (CMD_T_LOGNAME, CMD_T_LOGARGS) are restriction words there, not a lock;
		// SharpMUSH does not log commands, so they are refused rather than read as a name lock.
		if (words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(token => token.TrimStart('!'))
				.FirstOrDefault(UnsupportedCommandRestrictionWords.Contains) is { } unsupported)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandRestrictUnsupportedWordFormat), executor,
				unsupported.ToLowerInvariant());
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var attribute = definition.Attribute;
		switch (await RestrictionFromWords(words, attribute.Behavior))
		{
			case CommandRestriction { Disables: true }:
				// "nobody" is CMD_T_DISABLED, so the refusals @command/disable answers with are this
				// command's answers too.
				if (await DisableCommandAsync(executor, definition) is CallState refused)
				{
					return refused;
				}

				break;
			case CommandRestriction translated:
				CommandLibrary.MutateMetadata(() =>
				{
					attribute.CommandLock = translated.Lock;
					attribute.Behavior = translated.Behavior;
				});
				break;
			case NotFound when LockService.Validate(words, executor):
				CommandLibrary.MutateMetadata(() =>
				{
					attribute.CommandLock = words;
				});
				break;
			default:
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CommandRestrictFailed), executor);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		// restrict_command frees the old message whenever the restriction carries a quote at all, and
		// stores what follows only if anything does (command.c:1741-1750), so a bare `"` clears it.
		if (message is not null)
		{
			CommandLibrary.MutateMetadata(() =>
			{
				attribute.RestrictMessage = message;
			});
		}

		await Audit.RecordAsync(executor, AuditActions.RestrictionSet,
			AuditTargets.Of(AuditTargetKinds.Command, attribute.Name), restriction);
		return new None();
	}

	/// <summary>
	/// Each command's restriction as it was made: as <c>[SharpCommand]</c> declared it, or as
	/// <c>@command/add</c> or <c>/clone</c> created it. Keyed by the attribute instance, which the
	/// command table shares between a command and its aliases; <see cref="Attribute"/> compares by
	/// value, so the key compares by reference.
	/// </summary>
	private readonly ConcurrentDictionary<SharpCommandAttribute, CommandRestrictionBaseline> _restrictionBaselines = new(ReferenceEqualityComparer.Instance);

	/// <summary>The commands the configured layer currently restricts, and which of them it disabled.</summary>
	private readonly Dictionary<SharpCommandAttribute, bool> _configuredRestrictions = new(ReferenceEqualityComparer.Instance);

	private readonly SemaphoreSlim _configuredRestrictionsGate = new(1, 1);

	private readonly record struct CommandRestrictionBaseline(string Lock, string Message, CommandBehavior Behavior);

	/// <summary>Remembers every built-in command's restriction before anything can change one.</summary>
	private void RememberBuiltinRestrictions()
	{
		foreach (var definition in Builtins.Values)
		{
			RememberRestriction(definition.Attribute);
		}
	}

	/// <summary>Remembers <paramref name="attribute"/>'s restriction as it is now, unless one is already remembered.</summary>
	private void RememberRestriction(SharpCommandAttribute attribute)
		=> _restrictionBaselines.TryAdd(attribute, new CommandRestrictionBaseline(attribute.CommandLock, attribute.RestrictMessage, attribute.Behavior));

	/// <inheritdoc />
	/// <remarks>
	/// The same translation <c>@command/restrict</c> uses, with the refusals taken out: there is no
	/// executor to answer to at startup, which is also why <c>restrict_command</c> is called with
	/// <c>NOTHING</c> for the player when commands are loaded (<c>src/command.c:1735-1737</c>). An
	/// entry naming no command is skipped, as <c>restrict_command</c> returns 0 for one rather than
	/// failing the configuration; so is one whose text is neither Penn's restriction words nor a
	/// valid lock, which would otherwise leave the command with a lock nothing can pass.
	/// <para>
	/// PennMUSH reads <c>restrict_command</c> only at boot and has no way to undo one (#1250). Here the
	/// set replaces the previous one: every command the previous set restricted goes back to its
	/// restriction it was made with — re-enabled if the set had disabled it — before the new set is
	/// applied. That is what lets a restriction be loosened. A command the new set names starts from
	/// that restriction too, so a live <c>@command/restrict</c> on any command either set names is
	/// discarded (the maintainer's decision on #1250); commands neither set names are left alone.
	/// </para>
	/// </remarks>
	public async ValueTask ApplyConfiguredRestrictionsAsync(IReadOnlyDictionary<string, string[]> restrictions)
	{
		await _configuredRestrictionsGate.WaitAsync();
		try
		{
			// A plugin's commands join the table after the built-ins, and before the first call at boot.
			lock (_commandTableLock)
			{
				foreach (var (definition, _) in CommandLibrary.Values)
				{
					RememberRestriction(definition.Attribute);
				}
			}

			RevertConfiguredRestrictions();
			await ApplyConfiguredLayerAsync(restrictions);
		}
		finally
		{
			_configuredRestrictionsGate.Release();
		}
	}

	/// <summary>Puts every command the configured layer restricted back to its baseline.</summary>
	private void RevertConfiguredRestrictions()
	{
		foreach (var (attribute, disabled) in _configuredRestrictions)
		{
			if (_restrictionBaselines.TryGetValue(attribute, out var baseline))
			{
				RestoreBaseline(attribute, baseline);
			}

			if (disabled)
			{
				EnableCommand(attribute);
			}
		}

		_configuredRestrictions.Clear();
	}

	private void RestoreBaseline(SharpCommandAttribute attribute, CommandRestrictionBaseline baseline)
	{
		CommandLibrary.MutateMetadata(() =>
		{
			attribute.CommandLock = baseline.Lock;
			attribute.RestrictMessage = baseline.Message;
			attribute.Behavior = baseline.Behavior;
		});
	}

	private async ValueTask ApplyConfiguredLayerAsync(IReadOnlyDictionary<string, string[]> restrictions)
	{
		// Only a lock-shaped restriction needs one, and Validate never reads it — but the signature
		// asks, so it is fetched once and only if some entry gets that far.
		AnySharpObject? lockee = null;

		var candidates = restrictions
			.Select(entry => (Name: entry.Key, Words: entry.Value, Found: FindCommand(entry.Key)))
			.ToList();

		// PennMUSH logs "CONFIG: Invalid command or restriction for <name>." for a line it cannot apply
		// (config_set, src/conf.c); an imported restrict.cnf names commands SharpMUSH may not have.
		foreach (var (name, _, _) in candidates.Where(entry => entry.Found is null))
		{
			Logger.LogWarning("CONFIG: Invalid command or restriction for {Command}.", name);
		}

		var named = candidates
			.Where(entry => entry.Found is not null)
			.Select(entry => (entry.Name, entry.Words, Found: entry.Found!.Value))
			.ToList();

		// The configured restriction replaces whatever the command has, a live one included. Once per
		// command, not per entry: entries naming a command and one of its aliases add up, as they do
		// when restrict_command runs for each line of mush.cnf.
		foreach (var attribute in named.Select(entry => entry.Found.LibraryInformation.Attribute).Distinct(ReferenceEqualityComparer.Instance).Cast<SharpCommandAttribute>())
		{
			RememberRestriction(attribute);
			RestoreBaseline(attribute, _restrictionBaselines[attribute]);
		}

		foreach (var (name, words, found) in named)
		{
			var restriction = string.Join(' ', words).Trim();
			var quote = restriction.IndexOf('"');
			var message = quote >= 0 ? restriction[(quote + 1)..].Trim() : null;
			var terms = (quote >= 0 ? restriction[..quote] : restriction).Trim();
			var attribute = found.LibraryInformation.Attribute;
			var disabled = false;

			if (terms.Length > 0)
			{
				lockee ??= await Mediator.Send(new GetObjectNodeQuery(new DBRef(1))) is AnySharpObject god ? god : null;
				switch (await RestrictionFromWords(terms, attribute.Behavior))
				{
					case CommandRestriction { Disables: true }:
						// "nobody" is CMD_T_DISABLED. The commands the game runs by name cannot go: the
						// engine would find nothing to run, which is what @command/restrict refuses over.
						// One @command/disable already took out stays the wizard's to put back.
						if (CanBeDisabled(attribute) && CommandLibrary.ContainsKey(name))
						{
							ParkCommand(found.LibraryInformation);
							disabled = true;
						}

						break;
					case CommandRestriction translated:
						CommandLibrary.MutateMetadata(() =>
						{
							attribute.CommandLock = translated.Lock;
							attribute.Behavior = translated.Behavior;
						});
						break;
					case NotFound when lockee is { } subject && LockService.Validate(terms, subject):
						CommandLibrary.MutateMetadata(() =>
						{
							attribute.CommandLock = terms;
						});
						break;
					default:
						Logger.LogWarning("CONFIG: Invalid command or restriction for {Command}.", name);
						continue;
				}
			}

			if (message is not null)
			{
				CommandLibrary.MutateMetadata(() =>
				{
					attribute.RestrictMessage = message;
				});
			}

			_configuredRestrictions[attribute] = disabled || _configuredRestrictions.GetValueOrDefault(attribute);
		}
	}

	/// <summary>
	/// Whether <paramref name="name"/> finds a command and <paramref name="restriction"/> is one the
	/// configured layer would apply to it, rather than skip: restriction words, a lock, or only a
	/// <c>"</c> message — and not <c>nobody</c> for a command that cannot be disabled.
	/// </summary>
	private async ValueTask<bool> IsValidRestrictionAsync(AnySharpObject executor, string name, string restriction)
	{
		if (name.Length == 0 || FindCommand(name) is not { } found)
		{
			return false;
		}

		var quote = restriction.IndexOf('"');
		var terms = (quote >= 0 ? restriction[..quote] : restriction).Trim();
		var attribute = found.LibraryInformation.Attribute;
		return terms.Length == 0
					 || await RestrictionFromWords(terms, attribute.Behavior) switch
					 {
						 CommandRestriction { Disables: true } => CanBeDisabled(attribute),
						 CommandRestriction => true,
						 _ => LockService.Validate(terms, executor)
					 };
	}

	/// <summary>
	/// Whether <c>nobody</c> may take the command out: not the ones the game runs by name, nor
	/// <c>@command</c>, which is the only way to put a command back.
	/// </summary>
	private static bool CanBeDisabled(SharpCommandAttribute attribute)
		=> !CommandsTheGameRuns.Contains(attribute.Name)
			 && !attribute.Name.Equals("@COMMAND", StringComparison.OrdinalIgnoreCase);

	private readonly record struct CommandRestriction(string Lock, CommandBehavior Behavior, bool Disables);

	/// <summary>Penn's command restriction words that SharpMUSH does not support.</summary>
	private static readonly HashSet<string> UnsupportedCommandRestrictionWords = new(["LOGNAME", "LOGARGS"], StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Penn's old-style restriction words as a lock, the way <c>restrict_command</c> builds one: the
	/// named flags and powers OR'ed, the allowed types OR'ed, and <c>!FLAG^FIXED</c> for
	/// <c>nofixed</c>; <c>god</c>, <c>noguest</c>, <c>nogagged</c> and <c>noapp</c> become the command behaviours
	/// that already enforce them. A dotted word is a permission (built in or custom), checked as
	/// <c>PERM^</c> and OR'ed with the flags and powers, and so are <c>ROLE^</c>, <c>PERM^</c>, <c>FLAG^</c> and
	/// <c>POWER^</c> keys written out (<see cref="GrantTermAsync"/>); one of those under a <c>!</c> is ANDed in as
	/// <c>!KEY</c>. <c>everyone</c> drops every one named before it. NotFound when any word is not one of these, so
	/// the text is a lock.
	/// </summary>
	private async ValueTask<Found<CommandRestriction>> RestrictionFromWords(string words, CommandBehavior behavior)
	{
		string[] allTypes = ["PLAYER", "THING", "ROOM", "EXIT"];
		var types = new HashSet<string>(allTypes);
		// "Commands can also give any flag, power or type, to restrict to objects ... of one of those
		// types" (help restrict2): the first type named is the whole allowed set, and later ones add to
		// it. A negated type subtracts from every type, which is what `noplayer` is for.
		var narrowed = false;
		var flags = new List<string>();
		var excluded = new List<string>();
		var noFixed = false;
		var disables = false;

		foreach (var token in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			var clear = token.StartsWith('!');
			var word = (clear ? token[1..] : token).ToUpperInvariant();
			if (word == "NOPLAYER")
			{
				clear = !clear;
				word = "PLAYER";
			}

			switch (word)
			{
				case "NOBODY":
					disables = !clear;
					break;
				case "ANY":
					if (clear)
					{
						types.Clear();
					}
					else
					{
						types.UnionWith(allTypes);
						narrowed = false;
					}

					break;
				case "PLAYER" or "THING" or "ROOM" or "EXIT":
					if (clear)
					{
						types.Remove(word);
					}
					else
					{
						if (!narrowed)
						{
							types.Clear();
							narrowed = true;
						}

						types.Add(word);
					}

					break;
				case "GOD":
					behavior = clear ? behavior & ~CommandBehavior.God : behavior | CommandBehavior.God;
					break;
				case "NOGUEST":
					behavior = clear ? behavior & ~CommandBehavior.NoGuest : behavior | CommandBehavior.NoGuest;
					break;
				case "NOGAGGED":
					behavior = clear ? behavior & ~CommandBehavior.NoGagged : behavior | CommandBehavior.NoGagged;
					break;
				case "NOAPP":
					behavior = clear ? behavior & ~CommandBehavior.NoApp : behavior | CommandBehavior.NoApp;
					break;
				case "NOFIXED":
					noFixed = !clear;
					break;
				case "ADMIN":
					foreach (var admin in new[] { "FLAG^ROYALTY", "FLAG^WIZARD" })
					{
						if (clear) flags.Remove(admin); else if (!flags.Contains(admin)) flags.Add(admin);
					}

					break;
				case "EVERYONE":
					// The grants named so far are dropped, so none is needed.
					if (!clear)
					{
						flags.Clear();
						excluded.Clear();
					}

					break;
				default:
					var term = await GrantTermAsync(word);
					if (term is null)
					{
						return new NotFound();
					}

					// A lock key written out (ROLE^staff) or a permission keeps the lock's meaning under a !: holders
					// are turned away. A bare flag or power name's ! takes it back off, as Penn's restriction words do.
					if (clear && (word.Contains('^') || word.Contains('.')))
					{
						flags.Remove(term);
						if (!excluded.Contains(term)) excluded.Add(term);
					}
					else if (clear)
					{
						flags.Remove(term);
					}
					else
					{
						excluded.Remove(term);
						if (!flags.Contains(term)) flags.Add(term);
					}

					break;
			}
		}

		List<string> clauses = [];
		if (flags.Count > 0) clauses.Add($"({string.Join('|', flags)})");
		if (types.Count < allTypes.Length) clauses.Add($"({string.Join('|', allTypes.Where(types.Contains).Select(type => $"TYPE^{type}"))})");
		clauses.AddRange(excluded.Select(term => $"!{term}"));
		if (noFixed) clauses.Add("!FLAG^FIXED");
		return new CommandRestriction(string.Join('&', clauses), behavior, disables);
	}

	/// <summary>
	/// A restriction word, upper-cased, as the lock key that lets its holders run the command: <c>ROLE^&lt;role&gt;</c>,
	/// <c>PERM^&lt;permission&gt;</c>, <c>FLAG^&lt;flag&gt;</c> and <c>POWER^&lt;power&gt;</c> as written (a flag or power
	/// only if the game has it), and a bare word as the flag or power of that name or, with a dot in it, the
	/// permission. Null for anything else, which leaves the restriction to be read as a lock.
	/// </summary>
	private async ValueTask<string?> GrantTermAsync(string word)
	{
		if (word.Split('^', 2) is [var kind, var name])
		{
			return name.Length == 0 || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.') ? null
				: kind switch
				{
					"ROLE" => $"ROLE^{name.ToLowerInvariant()}",
					"PERM" => $"PERM^{name.ToLowerInvariant()}",
					"FLAG" => await Mediator.Send(new GetObjectFlagQuery(name)) is not null ? $"FLAG^{name}" : null,
					"POWER" => await Mediator.Send(new GetPowerQuery(name)) is not null ? $"POWER^{name}" : null,
					_ => null
				};
		}

		return await Mediator.Send(new GetObjectFlagQuery(word)) is not null ? $"FLAG^{word}"
			: await Mediator.Send(new GetPowerQuery(word)) is not null ? $"POWER^{word}"
			: word.Contains('.') ? $"PERM^{word.ToLowerInvariant()}"
			: null;
	}

	[SharpCommand(Name = "@FUNCTION",
		Switches = ["ALIAS", "ARGS", "BUILTIN", "CLONE", "DELETE", "ENABLE", "DISABLE", "PRESERVE", "RESTORE", "RESTRICT", "LOCAL",
			"LIST", "PRIVILEGED", "MIN", "MAX"],
		Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged, MinArgs = 0, MaxArgs = 6, ParameterNames = ["name", "object/attribute"])]
	public async ValueTask<Option<CallState>> Function(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches.ToArray();

		if (switches.Contains("LOCAL")) return await LocalFunctionCommand(parser, executor, switches);

		// TinyMUX's /list is the bare form. Its /privileged is stored on the function; it matters only
		// while mux_function_caller is on, when a function defined without it runs as its caller.
		if (args.Count == 0 || switches.Contains("LIST"))
		{
			return await SummarizeFunctionsAsync(parser, executor);
		}

		var functionName = args["0"].Message.ToPlainText();
		if (string.IsNullOrEmpty(functionName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionMustSpecifyName), executor);
			return new CallState(ErrorMessages.Returns.NoFunctionSpecified);
		}

		var userFunctionService = parser.ServiceProvider.GetService<IUserDefinedFunctionService>();
		if (userFunctionService == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionLibraryUnavailable), executor);
			return new CallState(ErrorMessages.Returns.LibraryUnavailable);
		}

		var rightSide = args.GetValueOrDefault("1")?.Message.ToPlainText();
		return FunctionAction(switches, rightSide) switch
		{
			"ALIAS" => await AliasFunctionAsync(executor, userFunctionService, functionName, rightSide),
			"CLONE" => await CloneFunctionAsync(executor, userFunctionService, functionName, rightSide),
			"BUILTIN" => await RestoreBuiltinFunctionAsync(executor, userFunctionService, functionName),
			"PRESERVE" => await PreserveFunctionAsync(executor, userFunctionService, functionName),
			"RESTORE" => await RestoreFunctionAsync(executor, userFunctionService, functionName),
			"DELETE" => await DeleteFunctionAsync(executor, userFunctionService, functionName),
			"DISABLE" => await SetFunctionEnabledAsync(executor, userFunctionService, functionName, false),
			"ENABLE" => await SetFunctionEnabledAsync(executor, userFunctionService, functionName, true),
			"RESTRICT" => await RestrictFunctionAsync(executor, userFunctionService, functionName, rightSide, switches.Contains("BUILTIN")),
			"ARGS" => await NameFunctionArgumentsAsync(executor, userFunctionService, functionName, rightSide),
			"MIN" or "MAX" => await SetFunctionArgumentCountAsync(executor, userFunctionService, functionName, rightSide,
				switches.Contains("MIN")),
			_ => await DefineOrDescribeFunctionAsync(parser, executor, userFunctionService, functionName)
		};
	}

	/// <summary>
	/// The <c>@function</c> switches that act on a named function, in the order they are tried.
	/// RESTRICT comes before BUILTIN: <c>/restrict/builtin</c> restricts the built-in.
	/// </summary>
	private static readonly string[] FunctionActionSwitches =
		["ALIAS", "CLONE", "RESTRICT", "BUILTIN", "PRESERVE", "RESTORE", "DELETE", "DISABLE", "ENABLE", "ARGS", "MIN", "MAX"];

	/// <summary>
	/// The action switch <c>@function</c> runs, or null to define or describe the function. A /preserve
	/// that names an object is TinyMUX's, which defines the function and keeps the caller's registers
	/// (see <see cref="DefinitionRestriction"/>); PennMUSH's /preserve takes a name alone.
	/// </summary>
	private static string? FunctionAction(string[] switches, string? rightSide)
		=> FunctionActionSwitches.FirstOrDefault(switches.Contains) switch
		{
			"PRESERVE" when !string.IsNullOrEmpty(rightSide) => null,
			var action => action
		};

	/// <summary>
	/// The restriction a new function is defined with: the words of the fifth argument, and
	/// <c>localize</c> for TinyMUX's /preserve, which saves and restores the registers around each call.
	/// </summary>
	private static string? DefinitionRestriction(string? words, bool preserve)
		=> string.Join(' ', new[] { words, preserve ? "localize" : null }.Where(word => !string.IsNullOrWhiteSpace(word))) switch
		{
			"" => null,
			var restriction => restriction
		};

	/// <summary>
	/// <c>@function</c> with no arguments: every global user-defined function, with where it lives for whoever
	/// may define them (PennMUSH's <c>do_function</c>), and how many built-ins there are.
	/// </summary>
	private async ValueTask<Option<CallState>> SummarizeFunctionsAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		if (FunctionLibrary == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionLibraryUnavailable), executor);
			return new CallState(ErrorMessages.Returns.LibraryUnavailable);
		}

		// Global user-defined functions live in the in-memory registry (@function), not the
		// FunctionLibrary; the library holds only built-ins (and any compiled-in defs).
		var registry = parser.ServiceProvider.GetRequiredService<IUserDefinedFunctionService>();
		var userFunctions = registry.All();
		var builtinCount = FunctionLibrary.Count(kvp => kvp.Value.IsSystem);
		var output = FunctionListing("Global functions", userFunctions, name => registry.Get(name), await SeesFunctionLocations(executor),
			"No global user-defined functions exist.", $"{Counted(userFunctions.Count, "user-defined function")} · {builtinCount} built-in");

		await NotifyService.Notify(executor, output, executor);
		return new CallState(output);
	}

	/// <summary>
	/// @function/alias &lt;alias&gt;=&lt;existing-user-function&gt;: <paramref name="functionName"/> is the
	/// alias being created; <paramref name="aliasName"/> is the existing target.
	/// </summary>
	private async ValueTask<Option<CallState>> AliasFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName, string? aliasName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (string.IsNullOrEmpty(aliasName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionMustSpecifyAliasName), executor);
			return new CallState(ErrorMessages.Returns.NoAliasSpecified);
		}

		if (!userFunctionService.Alias(functionName, aliasName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, aliasName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionAliasAddedFormat), executor, functionName, aliasName);
		return CallState.Empty;
	}

	/// <summary>
	/// @function/clone &lt;new&gt;=&lt;existing&gt;: create &lt;new&gt; mirroring &lt;existing&gt; (built-in or user)
	/// so the clone can be independently restricted/disabled without touching the original.
	/// </summary>
	private async ValueTask<Option<CallState>> CloneFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName, string? existingName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (string.IsNullOrEmpty(existingName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionMustSpecifyCloneName), executor);
			return new CallState(ErrorMessages.Returns.NoCloneNameSpecified);
		}

		// Prefer a user-defined source; fall back to a built-in in the FunctionLibrary.
		var cloned = userFunctionService.Get(existingName) is not null
			? userFunctionService.Clone(functionName, existingName)
			: CloneBuiltinFunction(functionName, existingName);

		if (!cloned)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, existingName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionClonedFormat), executor, functionName, existingName);
		return CallState.Empty;
	}

	/// <summary>
	/// Registers the clone under <paramref name="functionName"/> pointing at the SAME FunctionDefinition; it
	/// is a system function (IsSystem=true) so it resolves like a built-in, but its name is distinct, so
	/// @function/restrict and @function/builtin can act on it alone. False when there is no such built-in.
	/// </summary>
	private bool CloneBuiltinFunction(string functionName, string existingName)
	{
		if (FunctionLibrary == null || !FunctionLibrary.TryGetValue(existingName.ToUpper(), out var builtinSource) || !builtinSource.IsSystem)
		{
			return false;
		}

		FunctionLibrary[functionName.ToUpper()] = builtinSource;
		return true;
	}

	/// <summary>
	/// @function/builtin &lt;function&gt;: discard a user override/clone so the original built-in
	/// (regenerated by the function-library source generator) resolves again.
	/// </summary>
	private async ValueTask<Option<CallState>> RestoreBuiltinFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		DiscardFunctionOverride(userFunctionService, functionName);

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionBuiltinRestoredFormat), executor, functionName);
		return CallState.Empty;
	}

	/// <summary>
	/// Removes any registry entry, any restriction overlay, and any cloned/overridden library entry for
	/// the name. The generated built-in is re-added lazily on next call (DiscoverBuiltInFunction).
	/// </summary>
	private void DiscardFunctionOverride(IUserDefinedFunctionService userFunctionService, string functionName)
	{
		userFunctionService.Delete(functionName);
		userFunctionService.SetBuiltinRestriction(functionName, null);
		FunctionLibrary?.Remove(functionName.ToUpper());
		RestoreBuiltinFunction(functionName);
	}

	/// <summary>
	/// @function/preserve &lt;function&gt;: mark a user function to survive a bulk
	/// @function/restore reset and to be reported for re-registration.
	/// </summary>
	private async ValueTask<Option<CallState>> PreserveFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (!userFunctionService.SetPreserved(functionName, true))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionPreservedFormat), executor, functionName);
		return CallState.Empty;
	}

	/// <summary>
	/// @function/restore &lt;function&gt;: discard the user override of a single name so its
	/// built-in resolves again (same outcome as /builtin).
	/// @function/restore * : bulk reset — remove every user function NOT marked /preserve,
	/// keeping the preserved set for re-registration.
	/// </summary>
	private async ValueTask<Option<CallState>> RestoreFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (functionName.Equals("*", StringComparison.Ordinal))
		{
			var removed = userFunctionService.ResetUnpreserved();
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionRestoredResetFormat), executor, removed);
			return CallState.Empty;
		}

		DiscardFunctionOverride(userFunctionService, functionName);

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionRestoredOneFormat), executor, functionName);
		return CallState.Empty;
	}

	/// <summary>
	/// /delete removes a user-defined or cloned function, OR "deletes" a built-in from the
	/// library so a user @function can override it (PennMUSH semantics). The "deleted"
	/// built-in is still reachable via fn() and can be brought back with /builtin or /restore.
	/// </summary>
	private async ValueTask<Option<CallState>> DeleteFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		var removedUser = userFunctionService.Delete(functionName);
		var removedBuiltin = FunctionLibrary?.Remove(functionName.ToUpper()) ?? false;

		if (!removedUser && !removedBuiltin)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionDeletedFormat), executor, functionName);
		return CallState.Empty;
	}

	/// <summary>@function/enable and @function/disable.</summary>
	private async ValueTask<Option<CallState>> SetFunctionEnabledAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName, bool enabled)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (!userFunctionService.SetEnabled(functionName, enabled))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		await NotifyService.NotifyLocalized(executor,
			enabled ? nameof(ErrorMessages.Notifications.FunctionEnabledFormat) : nameof(ErrorMessages.Notifications.FunctionDisabledFormat),
			executor, functionName);
		return CallState.Empty;
	}

	/// <summary>
	/// @function/restrict &lt;function&gt;=&lt;restriction&gt;: set the permission restriction on a
	/// function. A user function stores it on its registry entry; a built-in (or "deleted"
	/// built-in / clone) stores it in the registry's built-in restriction overlay, consulted
	/// at call time. An empty restriction clears it. With /builtin it is always the built-in's,
	/// even when a user function overrides it.
	/// </summary>
	private async ValueTask<Option<CallState>> RestrictFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName, string? restriction, bool builtin)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		// A built-in's restriction can loosen what the built-in itself asks for, so the Functions power, which
		// is enough for the game's own @functions, is not enough for it.
		if ((builtin || userFunctionService.Get(functionName) is null) && await RejectUnlessConfigAdmin(executor) is { } notAdmin)
		{
			return notAdmin;
		}

		if (!SetFunctionRestriction(userFunctionService, functionName, restriction, builtin))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		var clearing = string.IsNullOrWhiteSpace(restriction);
		await Audit.RecordAsync(executor, clearing ? AuditActions.RestrictionClear : AuditActions.RestrictionSet,
			AuditTargets.Of(AuditTargetKinds.Function, functionName.ToUpperInvariant()), restriction);
		if (clearing)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionRestrictionClearedFormat), executor, functionName);
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionRestrictedFormat), executor, functionName, restriction!);
		}

		return CallState.Empty;
	}

	/// <summary>
	/// @function/args &lt;name&gt;=&lt;names&gt;: the global function's arguments are also passed under these
	/// space-separated names, in order (%0 as the first name). No names passes them by position only.
	/// </summary>
	private async ValueTask<Option<CallState>> NameFunctionArgumentsAsync(AnySharpObject executor,
		IUserDefinedFunctionService userFunctionService, string functionName, string? names)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (ArgHelpers.ArgumentNames(names) is not string[] argumentNames)
		{
			await NotifyService.Notify(executor, ErrorMessages.Returns.BadArgumentName, executor);
			return new CallState(ErrorMessages.Returns.BadArgumentName);
		}

		if (!userFunctionService.SetArgumentNames(functionName, argumentNames))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		if (argumentNames.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionArgumentNamesClearedFormat), executor, functionName);
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionArgumentNamesFormat), executor, functionName,
				string.Join(" ", argumentNames));
		}

		return CallState.Empty;
	}

	/// <summary>
	/// RhostMUSH's @function/min and /max &lt;function&gt;=&lt;count&gt;: the fewest or most arguments an existing
	/// function takes. A negative count is RhostMUSH's default: none at the least, as many as the engine carries
	/// at the most.
	/// </summary>
	private async ValueTask<Option<CallState>> SetFunctionArgumentCountAsync(AnySharpObject executor,
		IUserDefinedFunctionService userFunctionService, string functionName, string? count, bool minimum)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		if (!int.TryParse(count?.Trim(), out var parsed))
		{
			await NotifyService.Notify(executor, ErrorMessages.Returns.Integer, executor);
			return new CallState(ErrorMessages.Returns.Integer);
		}

		// The entry as stored, disabled or not; an alias is followed to the function it names, which is what changes.
		var function = userFunctionService.Get(functionName) is { AliasOf: { } target }
			? userFunctionService.Get(target)
			: userFunctionService.Get(functionName);
		if (function is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		var bound = parsed < 0 ? (minimum ? 0 : MaximumStackArguments) : Math.Min(parsed, MaximumStackArguments);
		var changed = minimum
			? function with { MinArgs = bound, MaxArgs = Math.Max(bound, function.MaxArgs) }
			: function with { MaxArgs = bound, MinArgs = Math.Min(bound, function.MinArgs) };
		userFunctionService.Define(changed);

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionArgumentCountFormat), executor,
			changed.Name, changed.MinArgs, changed.MaxArgs);
		return CallState.Empty;
	}

	/// <summary>Stores the restriction where <see cref="RestrictFunctionAsync"/> says; false when there is no such function.</summary>
	private bool SetFunctionRestriction(IUserDefinedFunctionService userFunctionService, string functionName, string? restriction,
		bool builtin)
	{
		if (!builtin && userFunctionService.Get(functionName) is not null)
		{
			userFunctionService.SetRestriction(functionName, restriction);
			return true;
		}

		// With /builtin the generated built-in counts even while @function/delete has it out of the library.
		if ((FunctionLibrary != null && FunctionLibrary.ContainsKey(functionName.ToUpper()))
				|| (builtin && Functions.Builtins.ContainsKey(functionName.ToLowerInvariant())))
		{
			userFunctionService.SetBuiltinRestriction(functionName, restriction);
			return true;
		}

		return false;
	}

	/// <summary>
	/// Defining a new function: @function &lt;name&gt;=&lt;obj&gt;,&lt;attrib&gt;[,&lt;min&gt;,&lt;max&gt;[,&lt;restrictions&gt;]]
	/// or @function &lt;name&gt;=&lt;obj&gt;/&lt;attrib&gt;; otherwise the function is described.
	/// CB.RSArgs splits the RHS on commas: args["1"]=obj, ["2"]=attrib, ["3"]=min, ["4"]=max, ["5"]=restrictions.
	/// </summary>
	private async ValueTask<Option<CallState>> DefineOrDescribeFunctionAsync(IMUSHCodeParser parser, AnySharpObject executor,
		IUserDefinedFunctionService userFunctionService, string functionName)
	{
		var args = parser.CurrentState.ArgumentList;
		if (args.Count >= 2 && args.GetValueOrDefault("1")?.Message.ToPlainText() is { Length: > 0 } objSpec)
		{
			return await DefineFunctionAsync(parser, executor, userFunctionService, functionName, objSpec);
		}

		return await DescribeFunctionAsync(executor, userFunctionService, functionName);
	}

	private async ValueTask<Option<CallState>> DefineFunctionAsync(IMUSHCodeParser parser, AnySharpObject executor,
		IUserDefinedFunctionService userFunctionService, string functionName, string objSpec)
	{
		if (await RejectUnlessGlobalFuncs(executor) is { } denied)
		{
			return denied;
		}

		var attribSpec = parser.CurrentState.ArgumentList.GetValueOrDefault(2)?.Message.ToPlainText();
		// cmd_function (src/cmds.c:615-623): with no second argument, the first is <obj>/<attrib>.
		if (string.IsNullOrEmpty(attribSpec))
		{
			if (objSpec.IndexOf('/') is not (>= 0 and var slash))
			{
				await NotifyService.Notify(executor, ErrorMessages.Returns.InvalidSecondArgument, executor);
				return new CallState(ErrorMessages.Returns.InvalidSecondArgument);
			}

			(objSpec, attribSpec) = (objSpec[..slash], objSpec[(slash + 1)..]);
		}

		if (string.IsNullOrEmpty(attribSpec))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionMustSpecifyName), executor);
			return new CallState(ErrorMessages.Returns.NoFunctionSpecified);
		}

		// Built-in functions take precedence and may not be overridden by a user function.
		if (FunctionLibrary != null && FunctionLibrary.TryGetValue(functionName.ToUpper(), out var existing) && existing.IsSystem)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(string.Format(ErrorMessages.Returns.NoSuchFunction, functionName.ToUpperInvariant()));
		}

		var (minArgs, maxArgs) = UserFunctionArgumentBounds(parser.CurrentState.ArgumentList);
		var restriction = DefinitionRestriction(parser.CurrentState.ArgumentList.GetValueOrDefault(5)?.Message.ToPlainText(),
			parser.CurrentState.Switches.Contains("PRESERVE"));

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(
			parser, executor, executor, objSpec, LocateFlags.All, async targetObject =>
			{
				if (await PermissionService.Check(executor, Requires.ControlOf(targetObject)) is PermissionRefusal refused)
				{
					return await NotifyService.PermissionDenied(executor, refused);
				}

				return await DefineUserFunctionOnAsync(executor, userFunctionService, functionName, targetObject, attribSpec, minArgs, maxArgs,
					restriction, parser.CurrentState.Switches.Contains("PRIVILEGED"));
			});
	}

	/// <summary>
	/// Bounds follow PennMUSH's do_function (function.c:1703-1721): an omitted maximum is
	/// DEF_FUNCTION_ARGS, a negative one keeps its magnitude (PennMUSH's "do not split the
	/// last argument" marker, which a user function has no way to honour), and either bound
	/// is clamped to MAX_STACK_ARGS — the engine carries no more positional arguments than
	/// that, so a larger number would be a promise it cannot keep.
	/// </summary>
	private static (int MinArgs, int MaxArgs) UserFunctionArgumentBounds(ArgumentList args)
	{
		var minArgs = args.Count >= 4 && int.TryParse(args.GetValueOrDefault("3")?.Message.ToPlainText(), out var parsedMin)
			? Math.Clamp(parsedMin, 0, MaximumStackArguments)
			: 0;
		var maxArgs = args.Count >= 5 && int.TryParse(args.GetValueOrDefault("4")?.Message.ToPlainText(), out var parsedMax)
			? Math.Min(Math.Abs(parsedMax), MaximumStackArguments)
			: DefaultUserFunctionArguments;
		return (minArgs, maxArgs);
	}

	private async ValueTask<CallState> DefineUserFunctionOnAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName, AnySharpObject targetObject, string attribSpec, int minArgs, int maxArgs, string? restriction,
		bool privileged)
	{
		// do_function does not look for the attribute (function.c:1687-1692): it is read, parents
		// and ancestor included, each time the function is called (parse.c:3048).
		var attributeLongName = attribSpec.ToUpperInvariant();

		userFunctionService.Define(new UserDefinedFunction(
			Name: functionName,
			Object: targetObject.Object().DBRef,
			Attribute: attributeLongName,
			MinArgs: minArgs,
			MaxArgs: maxArgs,
			Enabled: true,
			AliasOf: null,
			Restriction: restriction)
		{ Privileged = privileged });

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionDefinedFormat), executor, functionName, $"#{targetObject.Object().DBRef.Number}/{attributeLongName}");
		return CallState.Empty;
	}

	/// <summary><c>@function &lt;name&gt;</c>: the user-defined function of that name, else the library's.</summary>
	private async ValueTask<Option<CallState>> DescribeFunctionAsync(AnySharpObject executor, IUserDefinedFunctionService userFunctionService,
		string functionName)
	{
		if (userFunctionService.Get(functionName) is { } registeredFunction)
		{
			return await ReportFunctionAsync(executor,
				UserFunctionReport(registeredFunction, name => userFunctionService.Get(name), await SeesFunctionLocations(executor)));
		}

		if (FunctionLibrary == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionLibraryUnavailable), executor);
			return new CallState(ErrorMessages.Returns.LibraryUnavailable);
		}

		if (!FunctionLibrary.TryGetValue(functionName.ToUpper(), out var functionInfo))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FunctionNotFoundFormat), executor, functionName);
			return new CallState(ErrorMessages.Returns.FunctionNotFound);
		}

		return await ReportFunctionAsync(executor, BuiltinFunctionReport(functionInfo.LibraryInformation.Attribute, functionInfo.IsSystem,
			userFunctionService.GetBuiltinRestriction(functionName)));
	}

	private async ValueTask<Option<CallState>> ReportFunctionAsync(AnySharpObject executor, MarkupText report)
	{
		await NotifyService.Notify(executor, report, executor);
		return new CallState(report);
	}

	/// <summary>
	/// Re-registers a built-in function into the shared FunctionLibrary from the source-generated
	/// definition dictionary, undoing a prior <c>@function/delete</c> of a built-in. No-op if the
	/// name is not a generated built-in (e.g. it was a pure user function).
	/// </summary>
	private void RestoreBuiltinFunction(string functionName)
	{
		var key = functionName.ToLowerInvariant();
		if (Functions.Builtins.TryGetValue(key, out var definition))
		{
			FunctionLibrary[key] = (definition, true);
		}
	}

	/// <summary>
	/// The retroactive half of PennMUSH's <c>do_attribute_access</c> (<c>src/atr_tab.c:816-826</c>):
	/// every object's own copy of <paramref name="name"/> gets exactly <paramref name="flags"/> — its
	/// <c>branch</c> flag aside, which is Penn's AF_ROOT and is kept, and <c>wizard_dark</c> unless God runs it — and the
	/// executor as its creator.
	/// </summary>
	/// <remarks>
	/// One pass over the world, streamed an object at a time, each change a cache-invalidating command.
	/// The pass stops when the command's execution budget runs out; what it has changed stays changed,
	/// and the report says how far it got rather than claiming every copy was reached.
	/// </remarks>
	private async ValueTask RetroactiveAttributeAccessAsync(AnySharpObject executor, string name, SharpAttributeFlag[] flags)
	{
		var cancellationToken = ExecutionBudget.CurrentToken;
		var creator = await executor.Object().Owner.WithCancellation(cancellationToken);
		var path = name.Split('`');
		// Only God takes wizard_dark off a copy: anyone else would read what it hides.
		var keepsWizardDark = !executor.IsGod();
		var (scanned, updated, failed) = (0, 0, 0);

		try
		{
			await foreach (var obj in Mediator.CreateStream(new GetAllObjectsQuery()).WithCancellation(cancellationToken))
			{
				scanned++;
				var copy = await Mediator.CreateStream(new GetAttributeQuery(obj.DBRef, path)).LastOrDefaultAsync(cancellationToken);
				if (copy is null || !copy.LongName.Equals(name, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				try
				{
					foreach (var flag in copy.Flags.Where(had => !IsBranchFlag(had) && !flags.Any(wanted => wanted.Name == had.Name)
						&& !(keepsWizardDark && had.Name.Equals("wizard_dark", StringComparison.OrdinalIgnoreCase))))
					{
						await Mediator.Send(new UnsetAttributeFlagCommand(obj.DBRef, copy, flag), cancellationToken);
					}

					foreach (var flag in flags.Where(wanted => !copy.Flags.Any(had => had.Name == wanted.Name)))
					{
						await Mediator.Send(new SetAttributeFlagCommand(obj.DBRef, copy, flag), cancellationToken);
					}

					await Mediator.Send(new SetAttributeOwnerCommand(obj.DBRef, path, creator), cancellationToken);
					updated++;
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					failed++;
					Logger.LogWarning(ex, "@attribute/retroactive could not update {Attribute} on {Object}", name, obj.DBRef);
				}
			}
		}
		catch (OperationCanceledException)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRetroactivePartialFormat),
				executor, scanned, updated, name, failed);
			return;
		}

		if (failed > 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRetroactivePartialFormat),
				executor, scanned, updated, name, failed);
			return;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRetroactiveUpdatedFormat),
			executor, updated, name);
	}

	/// <summary>Penn's AF_ROOT: whether the attribute has branches below it, which is structure, not permission.</summary>
	private static bool IsBranchFlag(SharpAttributeFlag flag)
		=> flag.Name.Equals("branch", StringComparison.OrdinalIgnoreCase);

	[SharpCommand(Name = "@ATTRIBUTE",
		Switches = ["ACCESS", "DELETE", "RENAME", "RETROACTIVE", "LIMIT", "ENUM", "DECOMPILE", "INDEX", "WATCH", "OBJIDS", "LOCK", "READ", "WRITE"],
		Behavior = CB.Default | CB.EqSplit, MinArgs = 0, MaxArgs = 2, ParameterNames = ["attribute", "options..."])]
	public async ValueTask<Option<CallState>> Attribute(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;

		if (switches.Contains("DECOMPILE"))
		{
			return await RejectUnlessConfigAdmin(executor) is { } denied
				? denied
				: await DecompileAttributesAsync(executor, args.GetValueOrDefault("0")?.Message.ToPlainText(), switches.Contains("RETROACTIVE"));
		}

		var action = AttributeActionSwitches.FirstOrDefault(switches.Contains);
		var attrName = args.Count == 0 ? null : await TypedEntryNameAsync(args["0"].Message.ToPlainText(), action == "ENUM");
		if (string.IsNullOrEmpty(attrName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandMustSpecifyAttribute), executor);
			return new CallState(ErrorMessages.Returns.NoAttributeSpecified);
		}

		if (action is null)
		{
			return await DescribeAttributeEntryAsync(executor, attrName);
		}

		if (await RejectUnlessConfigAdmin(executor) is { } refused)
		{
			return refused;
		}

		return action switch
		{
			"ACCESS" => await SetAttributeAccessAsync(parser, executor, attrName, switches.Contains("RETROACTIVE")),
			"DELETE" => await DeleteAttributeEntryAsync(executor, attrName),
			"RENAME" => await RenameAttributeEntryAsync(parser, executor, attrName),
			"INDEX" => await IndexAttributeEntryAsync(executor, attrName, args.GetValueOrDefault("1")?.Message.ToPlainText() ?? string.Empty),
			// No '=' at all takes the default pattern; an empty one turns watching off.
			"WATCH" => await WatchAttributeEntryAsync(executor, attrName, args.GetValueOrDefault("1")?.Message.ToPlainText()),
			"OBJIDS" => await SetAttributeObjidsAsync(executor, attrName, args.GetValueOrDefault("1")?.Message.ToPlainText().Trim() ?? string.Empty),
			"LOCK" => await LockAttributeEntryAsync(executor, attrName, switches.Contains("WRITE") ? AttributeLockKind.Write
				: switches.Contains("READ") ? AttributeLockKind.Read : null, args.GetValueOrDefault("1")?.Message.ToPlainText()),
			// Penn's cmds.c tries /limit before /enum.
			_ => await SetAttributeRestrictionAsync(executor, attrName,
				args.GetValueOrDefault("1")?.Message.ToPlainText() ?? string.Empty, isEnum: action == "ENUM")
		};
	}

	/// <summary>
	/// A typed <c>@attribute</c> name as the table holds it: an entry literally named so (one a separator change
	/// kept) first, else read with the game's tree separators. An <c>/enum</c> delimiter (<c>| NAME</c>) stays as typed.
	/// </summary>
	private async ValueTask<string> TypedEntryNameAsync(string typed, bool isEnum)
	{
		if (isEnum && typed.Length > 2 && typed[1] == ' ')
		{
			return typed[..2] + await TypedEntryNameAsync(typed[2..], false);
		}

		var name = AttributeTreeSeparators.Typed(typed, Configuration.CurrentValue);
		return !ReferenceEquals(name, typed) && await EntryExistsAsync(typed)
			? typed
			: name;
	}

	/// <summary>Whether the attribute table holds <paramref name="typed"/>, read as its handlers read a name.</summary>
	private async ValueTask<bool> EntryExistsAsync(string typed)
		=> await Mediator.Send(new GetAttributeEntryQuery(typed.Trim().TrimStart('@').ToUpperInvariant())) is not null;

	/// <summary>The <c>@attribute</c> switches that change the table, in the order they are tried; each is Wizard.</summary>
	private static readonly string[] AttributeActionSwitches = ["ACCESS", "DELETE", "RENAME", "INDEX", "WATCH", "OBJIDS", "LOCK", "LIMIT", "ENUM"];

	/// <summary>
	/// <c>@attribute/lock/read</c> and <c>/write &lt;attrib&gt;[=&lt;key&gt;]</c>: the key every copy of the attribute carries,
	/// on every object. Without <c>=</c> it is shown; an empty key takes it off. The entry must exist.
	/// </summary>
	private async ValueTask<Option<CallState>> LockAttributeEntryAsync(AnySharpObject executor, string target,
		AttributeLockKind? kind, string? given)
	{
		if (kind is not { } which)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandLockNeedsKind), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var name = target.Trim().TrimStart('@').ToUpperInvariant();
		if (await Mediator.Send(new GetAttributeEntryQuery(name)) is not SharpAttributeEntry entry)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotInTableUseAccess), executor);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		var label = which is AttributeLockKind.Read ? "read" : "write";
		if (given is null)
		{
			// Without '=', the key is shown, never cleared.
			await ((which is AttributeLockKind.Read ? entry.ReadLock : entry.WriteLock) is { } shown
				? NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeKeyShowFormat), executor, entry.Name,
					label, await BooleanExpressionParser.RenderAsync(shown, executor, LockRenderMode.Readback, ExecutionBudget.CurrentToken))
				: NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeKeyNoneFormat), executor, entry.Name, label));
			return CallState.Empty;
		}

		var key = given.Trim();
		if (key.Length > 0)
		{
			if (await LockService.BindAsync(key, executor) is not string bound)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontUnderstandThatKey), executor);
				return new CallState(ErrorMessages.Returns.InvalidValue);
			}

			key = bound;
		}

		return await Mediator.Send(new SetAttributeEntryLockCommand(entry.Name, which, key.Length > 0 ? key : null)) switch
		{
			SharpAttributeEntry locked => await ReportWatchAsync(executor, key.Length > 0
				? nameof(ErrorMessages.Notifications.AttributeKeySetFormat)
				: nameof(ErrorMessages.Notifications.AttributeKeyClearedFormat), locked.Name, label),
			_ => await ReportWatchGoneAsync(executor)
		};
	}

	/// <summary>
	/// @attribute/decompile [&lt;pattern&gt;]: the @attribute commands that would re-create each matching
	/// table entry.
	/// </summary>
	private async ValueTask<Option<CallState>> DecompileAttributesAsync(AnySharpObject executor, string? given, bool retroactive)
	{
		var pattern = given switch
		{
			null or "" => "*",
			// An entry a separator change kept is named as it is.
			_ when given.IndexOfAny(['*', '?']) < 0 && await EntryExistsAsync(given) => given,
			_ => AttributeTreeSeparators.Typed(given, Configuration.CurrentValue)
		};

		// quick_wild over the whole name (src/atr_tab.c:1017): the general MUSH wildcard, caseless.
		var matcher = SoftcodeRegex.Wildcard(pattern);
		var matchingEntries = await Mediator.CreateStream(new GetAllAttributeEntriesQuery())
			.Where(entry => SoftcodeRegex.IsMatch(matcher, entry.Name))
			.ToArrayAsync();

		if (matchingEntries.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNoMatchPatternFormat), executor, pattern);
			return CallState.Empty;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileHeaderFormat), executor, matchingEntries.Length, pattern);

		foreach (var entry in matchingEntries.OrderBy(e => e.Name))
		{
			await DecompileAttributeEntryAsync(executor, entry, retroactive);
		}

		return CallState.Empty;
	}

	private async ValueTask DecompileAttributeEntryAsync(AnySharpObject executor, SharpAttributeEntry entry, bool retroactive)
	{
		var flagList = string.Join(" ", entry.DefaultFlags);
		var retroFlag = retroactive ? "/retroactive" : "";
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileAccessFormat), executor, retroFlag, entry.Name, flagList);

		if (!string.IsNullOrEmpty(entry.Limit))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileLimitFormat), executor, entry.Name, entry.Limit);
		}

		if (entry.Enum is { Length: > 0 } choices)
		{
			// A delimiter other than space is written back, so the line re-creates the same enum.
			var target = entry.EnumDelimiter == ' ' ? entry.Name : $"{entry.EnumDelimiter} {entry.Name}";
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileEnumFormat), executor, target, string.Join(entry.EnumDelimiter, choices));
		}

		if (entry.Index is { } index)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileIndexFormat), executor, entry.Name, index.Options.Words);
		}

		if (entry.Watch is { } watch)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileWatchFormat), executor, entry.Name, watch);
		}

		if (entry.ObjidList)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileObjidsFormat), executor, entry.Name);
		}

		foreach (var (label, key) in new[] { ("read", entry.ReadLock), ("write", entry.WriteLock) })
		{
			if (key is not null)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDecompileLockFormat), executor,
					label, entry.Name, await BooleanExpressionParser.RenderAsync(key, executor, LockRenderMode.Decompile, ExecutionBudget.CurrentToken));
			}
		}
	}

	/// <summary>
	/// PennMUSH's <c>do_attribute_access</c>: the permissions every new copy of the attribute gets, and
	/// with /retroactive every existing copy too.
	/// </summary>
	private async ValueTask<Option<CallState>> SetAttributeAccessAsync(IMUSHCodeParser parser, AnySharpObject executor,
		string attrName, bool retroactive)
	{
		if (await RejectIfTooFewArguments(parser, 2, executor,
				nameof(ErrorMessages.Notifications.AttributeCommandMustSpecifyFlags), ErrorMessages.Returns.NoFlagsSpecified) is { } usage)
		{
			return usage;
		}

		var flagList = parser.CurrentState.ArgumentList[1].Message.ToPlainText();

		// strcasecmp(perms, "none"): no permissions at all, not a flag called NONE.
		var flagNames = flagList.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)
			? []
			: flagList.Split(' ', StringSplitOptions.RemoveEmptyEntries)
				.Select(f => f.ToUpper())
				.ToArray();

		var allFlags = await Mediator.CreateStream(new GetAttributeFlagsQuery()).ToArrayAsync();
		var unknown = flagNames.FirstOrDefault(flagName => !allFlags.Any(f => f.Name.Equals(flagName, StringComparison.OrdinalIgnoreCase)));
		if (unknown is not null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandUnknownFlagFormat), executor, unknown);
			return new CallState(ErrorMessages.Returns.UnknownFlag);
		}

		// wizard_dark hides from all but God, so only God gives it to an attribute, as with @set.
		if (!executor.IsGod() && flagNames.Contains("WIZARD_DARK", StringComparer.OrdinalIgnoreCase))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandUnknownFlagFormat), executor, "WIZARD_DARK");
			return new CallState(ErrorMessages.Returns.UnknownFlag);
		}

		// Permissions only: the entry's limit or enum survives, as in Penn's do_attribute_access.
		var current = await Mediator.Send(new GetAttributeEntryQuery(attrName.ToUpper()));
		if (current?.Index is not null && flagNames.Contains("INTERNAL", StringComparer.OrdinalIgnoreCase))
		{
			// An index never lists an internal copy, so an indexed entry cannot make every new copy internal.
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexedNotInternalFormat), executor, current.Name);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		// Only God takes wizard_dark off the entry's defaults; anyone else's change keeps it there, though a
		// retroactive pass still gives copies only the flags named here.
		string[] entryFlags = !executor.IsGod() && current?.DefaultFlags.Contains("WIZARD_DARK", StringComparer.OrdinalIgnoreCase) == true
			? [.. flagNames, "WIZARD_DARK"]
			: flagNames;
		var entry = await Mediator.Send(new CreateAttributeEntryCommand(attrName.ToUpper(), entryFlags,
			current?.Limit, current?.Enum, current?.EnumDelimiter ?? ' '));
		if (entry == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandFailedToCreate), executor);
			return new CallState(ErrorMessages.Returns.CreateFailed);
		}

		if (flagNames.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandPermissionsNowNoneFormat), executor, attrName.ToUpperInvariant());
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandPermissionsNowFormat), executor, attrName.ToUpperInvariant(), string.Join(" ", flagNames.Select(f => f.ToLowerInvariant())));
		}

		if (retroactive)
		{
			await RetroactiveAttributeAccessAsync(executor, attrName.ToUpperInvariant(),
				[.. allFlags.Where(flag => flagNames.Contains(flag.Name, StringComparer.OrdinalIgnoreCase))]);
		}

		return CallState.Empty;
	}

	/// <summary>@attribute/delete: takes the entry out of the table; copies already on objects remain.</summary>
	private async ValueTask<Option<CallState>> DeleteAttributeEntryAsync(AnySharpObject executor, string attrName)
	{
		if (!await Mediator.Send(new DeleteAttributeEntryCommand(attrName.ToUpper())))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotFoundInTableFormat), executor, attrName);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRemovedFromTableFormat), executor, attrName);
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandExistingCopiesRemain), executor);
		return CallState.Empty;
	}

	/// <summary>
	/// <c>@attribute/index &lt;attr&gt;[=&lt;options&gt;]</c> puts an index on the entry's values and builds it, and
	/// <c>=off</c> takes it off. The build runs in the background a batch at a time; the command waits for it as long
	/// as its evaluation may, then says how far it got, and tells the caller again when it is ready.
	/// </summary>
	private async ValueTask<Option<CallState>> IndexAttributeEntryAsync(AnySharpObject executor, string target, string optionText)
	{
		var name = target.Trim().TrimStart('@').ToUpperInvariant();
		if (await Mediator.Send(new GetAttributeEntryQuery(name)) is not SharpAttributeEntry entry)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotInTableUseAccess), executor);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		if (optionText.Trim().Equals("off", StringComparison.OrdinalIgnoreCase))
		{
			var dropped = await Mediator.Send(new DropAttributeIndexCommand(entry.Name));
			await NotifyService.NotifyLocalized(executor, dropped
					? nameof(ErrorMessages.Notifications.AttributeCommandIndexRemovedFormat)
					: nameof(ErrorMessages.Notifications.AttributeCommandIndexNoneFormat),
				executor, entry.Name);
			return CallState.Empty;
		}

		return AttributeIndexOptions.Parse(optionText) switch
		{
			AttributeIndexOptions options => await SetAttributeIndexAsync(executor, entry, options),
			Error<string> error => await RefuseIndexOptionsAsync(executor, error.Value)
		};
	}

	/// <summary>
	/// <c>@attribute/watch &lt;attr&gt;[=&lt;pattern&gt;]</c>: from now on every set, clear or wipe of a copy of the attribute,
	/// on any object, runs the event handler's attributes matching the pattern (<see cref="AttributeWatch"/>). With no
	/// <c>=</c> the pattern is <see cref="AttributeWatch.DefaultPattern"/>; an empty one turns watching off. As with
	/// <c>/limit</c> and <c>/enum</c>, the attribute must already be in the table.
	/// </summary>
	private async ValueTask<Option<CallState>> WatchAttributeEntryAsync(AnySharpObject executor, string target, string? given)
	{
		var name = target.Trim().TrimStart('@').ToUpperInvariant();
		if (await Mediator.Send(new GetAttributeEntryQuery(name)) is not SharpAttributeEntry entry)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotInTableUseAccess), executor);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		var pattern = given is null ? AttributeWatch.DefaultPattern(entry.Name) : AttributeWatch.Normalize(given);
		if (pattern is null && entry.Watch is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandWatchNoneFormat), executor, entry.Name);
			return CallState.Empty;
		}

		return await Mediator.Send(new SetAttributeWatchCommand(entry.Name, pattern)) switch
		{
			SharpAttributeEntry { Watch: { } watch } watched => await ReportWatchAsync(executor,
				nameof(ErrorMessages.Notifications.AttributeCommandWatchSetFormat), watched.Name, watch),
			SharpAttributeEntry unwatched => await ReportWatchAsync(executor,
				nameof(ErrorMessages.Notifications.AttributeCommandWatchRemovedFormat), unwatched.Name),
			_ => await ReportWatchGoneAsync(executor)
		};
	}

	/// <summary>
	/// <c>@attribute/objids &lt;attr&gt;</c>: every copy of the attribute stores the objids of objects that exist and nothing
	/// else, and destroying an object takes its objid out of them (<see cref="IObjidListStore"/>). <c>=off</c> stops it.
	/// The attribute must already be in the table, and have no enum.
	/// </summary>
	private async ValueTask<Option<CallState>> SetAttributeObjidsAsync(AnySharpObject executor, string target, string option)
	{
		var name = target.Trim().TrimStart('@').ToUpperInvariant();
		if (await Mediator.Send(new GetAttributeEntryQuery(name)) is not SharpAttributeEntry entry)
		{
			return await ReportWatchGoneAsync(executor);
		}

		var off = option.Equals("off", StringComparison.OrdinalIgnoreCase);
		if (option.Length > 0 && !off)
		{
			return await RefuseObjidsAsync(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsUsageFormat), entry.Name);
		}

		if (entry.ObjidList != off)
		{
			return await ReportWatchAsync(executor, off
				? nameof(ErrorMessages.Notifications.AttributeCommandObjidsNoneFormat)
				: nameof(ErrorMessages.Notifications.AttributeCommandObjidsUnchangedFormat), entry.Name);
		}

		if (!off && entry.Enum is { Length: > 0 })
		{
			return await RefuseObjidsAsync(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsHasEnumFormat), entry.Name);
		}

		return await Mediator.Send(new SetAttributeObjidsCommand(entry.Name, !off)) switch
		{
			ObjidListSet when off => await ReportWatchAsync(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsRemovedFormat), entry.Name),
			ObjidListSet set => await ReportWatchAsync(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsSetFormat),
				entry.Name, set.Copies, set.Changed),
			ObjidListConflicts conflicts => await RefuseObjidConflictsAsync(executor, entry.Name, conflicts),
			_ => await ReportWatchGoneAsync(executor)
		};
	}

	private async ValueTask<Option<CallState>> RefuseObjidsAsync(AnySharpObject executor, string key, string name)
	{
		await NotifyService.NotifyLocalized(executor, key, executor, name);
		return new CallState(ErrorMessages.Returns.InvalidArguments);
	}

	/// <summary>Names the copies that hold a word which is not an object ID, each with the word.</summary>
	private async ValueTask<Option<CallState>> RefuseObjidConflictsAsync(AnySharpObject executor, string name, ObjidListConflicts conflicts)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsConflictsFormat), executor, name, conflicts.Total);
		foreach (var copy in conflicts.Copies)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsConflictFormat), executor, $"#{copy.Holder.Number}", copy.Word);
		}

		if (conflicts.Total > conflicts.Copies.Count)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsMoreConflictsFormat), executor, conflicts.Total - conflicts.Copies.Count);
		}

		return new CallState(ErrorMessages.Returns.InvalidArguments);
	}

	private async ValueTask<Option<CallState>> ReportWatchAsync(AnySharpObject executor, string key, params object[] args)
	{
		await NotifyService.NotifyLocalized(executor, key, executor, args);
		return CallState.Empty;
	}

	/// <summary>The entry was deleted between the lookup and the write.</summary>
	private async ValueTask<Option<CallState>> ReportWatchGoneAsync(AnySharpObject executor)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotInTableUseAccess), executor);
		return new CallState(ErrorMessages.Returns.NotFound);
	}

	private async ValueTask<Option<CallState>> RefuseIndexOptionsAsync(AnySharpObject executor, string why)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexOptionsFormat), executor, why);
		return new CallState(ErrorMessages.Returns.InvalidArguments);
	}

	private async ValueTask<Option<CallState>> SetAttributeIndexAsync(AnySharpObject executor, SharpAttributeEntry entry,
		AttributeIndexOptions options)
	{
		if (entry.DefaultFlags.Contains("internal", StringComparer.OrdinalIgnoreCase))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexInternalFormat), executor, entry.Name);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (entry.Index is { Ready: true } current && current.Options == options)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexUnchangedFormat), executor, entry.Name, options.Describe());
			return CallState.Empty;
		}

		return await Mediator.Send(new SetAttributeIndexCommand(entry.Name, options)) switch
		{
			SharpAttributeEntry indexed => await BuildAttributeIndexAsync(executor, indexed.Name, options),
			Error<string> error => await RefuseIndexAsync(executor, error.Value)
		};
	}

	private async ValueTask<Option<CallState>> RefuseIndexAsync(AnySharpObject executor, string why)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexRefusedFormat), executor, why);
		return new CallState(ErrorMessages.Returns.InvalidArguments);
	}

	/// <summary>
	/// Starts (or joins) the build and waits for it as long as the evaluation may, reporting as
	/// <c>@attribute/retroactive</c> does: done, or how far it got and that it goes on.
	/// </summary>
	private async ValueTask<Option<CallState>> BuildAttributeIndexAsync(AnySharpObject executor, string name, AttributeIndexOptions options)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexSettingFormat), executor, name, options.Describe());
		var build = AttributeIndexBuilder.Build(name);
		try
		{
			await ReportIndexBuildAsync(executor, build, await build.Completion.WaitAsync(ExecutionBudget.CurrentToken));
		}
		catch (OperationCanceledException)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexContinuingFormat), executor,
				name, build.Scanned, build.Total, build.Indexed);
			_ = ReportWhenBuiltAsync(executor, build);
		}

		return CallState.Empty;
	}

	private async Task ReportWhenBuiltAsync(AnySharpObject executor, AttributeIndexBuild build)
	{
		try
		{
			await ReportIndexBuildAsync(executor, build, await build.Completion);
		}
		catch (Exception ex)
		{
			// Stopped by shutdown or a failure the builder has logged; the build resumes at the next start.
			Logger.LogDebug(ex, "No ready notice for the index on {Attribute}.", build.Name);
		}
	}

	private ValueTask ReportIndexBuildAsync(AnySharpObject executor, AttributeIndexBuild build, Found<AttributeIndexBuildStep> outcome)
		=> outcome is AttributeIndexBuildStep
			? NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexReadyFormat), executor,
				build.Name, build.Indexed, build.Scanned)
			: NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexGoneFormat), executor, build.Name);

	/// <summary>@attribute/rename: renames the table entry.</summary>
	private async ValueTask<Option<CallState>> RenameAttributeEntryAsync(IMUSHCodeParser parser, AnySharpObject executor, string attrName)
	{
		if (await RejectIfTooFewArguments(parser, 2, executor,
				nameof(ErrorMessages.Notifications.AttributeCommandMustSpecifyNewName), ErrorMessages.Returns.NoNewNameSpecified) is { } usage)
		{
			return usage;
		}

		var newName = await TypedEntryNameAsync(parser.CurrentState.ArgumentList[1].Message.ToPlainText(), false);
		if (string.IsNullOrEmpty(newName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandMustSpecifyNewName), executor);
			return new CallState(ErrorMessages.Returns.NoNewNameSpecified);
		}

		if (await Mediator.Send(new GetAttributeEntryQuery(attrName.ToUpper())) is { ObjidList: true }
			&& await Mediator.Send(new FindObjidListConflictsQuery(newName.ToUpper())) is { Total: > 0 } conflicts)
		{
			return await RefuseObjidConflictsAsync(executor, newName.ToUpperInvariant(), conflicts);
		}

		if (await Mediator.Send(new RenameAttributeEntryCommand(attrName.ToUpper(), newName.ToUpper())) == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotFoundInTableFormat), executor, attrName);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		// Note: Existing attribute instances keep their original names - this only affects new instances
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRenamedFormat), executor, attrName, newName);
		if (await Mediator.Send(new GetAttributeEntryQuery(newName.ToUpper())) is { Index: { Ready: false } })
		{
			// The index moved with the entry and builds again over the copies of the new name.
			AttributeIndexBuilder.Build(newName.ToUpperInvariant());
		}
		return CallState.Empty;
	}

	/// <summary><c>@attribute &lt;attr&gt;</c>: the table entry's default flags, limit or enum, index and watch.</summary>
	private async ValueTask<Option<CallState>> DescribeAttributeEntryAsync(AnySharpObject executor, string attrName)
	{
		var attrEntry = await Mediator.Send(new GetAttributeEntryQuery(attrName.ToUpper()));

		if (attrEntry == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotFoundNotErrorFormat), executor, attrName);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotFoundNotError2), executor);
			return CallState.Empty;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandInfoFormat), executor, attrEntry.Name);

		if (attrEntry.DefaultFlags.Any())
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDefaultFlagsFormat), executor, string.Join(" ", attrEntry.DefaultFlags));
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDefaultFlagsNone), executor);
		}

		if (!string.IsNullOrEmpty(attrEntry.Limit))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandLimitPatternValueFormat), executor, attrEntry.Limit);
		}

		if (attrEntry.Enum != null && attrEntry.Enum.Any())
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandEnumValuesFormat), executor, string.Join(attrEntry.EnumDelimiter, attrEntry.Enum));
		}

		if (attrEntry.Index is { } index)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandIndexDescribeFormat), executor,
				index.Options.Describe(), index.Ready ? "ready" : $"building, at #{index.ResumeAt}");
		}

		if (attrEntry.Watch is { } watch)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandWatchDescribeFormat), executor, watch);
		}

		if (attrEntry.ObjidList)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandObjidsDescribe), executor);
		}

		// A key names roles and objects: only staff who may set it see it.
		var showsKeys = (attrEntry.ReadLock is not null || attrEntry.WriteLock is not null)
			&& await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is not PermissionRefusal;
		foreach (var (label, key) in new[] { ("Read", attrEntry.ReadLock), ("Write", attrEntry.WriteLock) })
		{
			if (showsKeys && key is not null)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandLockDescribeFormat), executor,
					label, await BooleanExpressionParser.RenderAsync(key, executor, LockRenderMode.Readback, ExecutionBudget.CurrentToken));
			}
		}

		return CallState.Empty;
	}

	/// <summary>
	/// The refusal a caller who may not change global functions gets, or null when they may: the
	/// <c>ConfigAdmin</c> permission or the <c>Functions</c> power (PennMUSH's <c>Global_Funcs</c>).
	/// </summary>
	private async ValueTask<CallState?> RejectUnlessGlobalFuncs(AnySharpObject executor)
	{
		return await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin, PortalPermission.GamePower("Functions")))
			is PermissionRefusal refused
			? await NotifyService.PermissionDenied(executor, refused)
			: null;
	}

	/// <summary>The refusal a caller without the <c>ConfigAdmin</c> permission gets, or null when they have it.</summary>
	private async ValueTask<CallState?> RejectUnlessConfigAdmin(AnySharpObject executor)
	{
		return await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused
			? await NotifyService.PermissionDenied(executor, refused)
			: null;
	}

	/// <summary>
	/// PennMUSH's <c>do_attribute_limit</c> (<c>src/atr_tab.c:629-743</c>): <c>@attribute/limit</c> sets a
	/// caseless regexp every value must match, <c>@attribute/enum [&lt;delim&gt;] &lt;attr&gt;=&lt;list&gt;</c> the
	/// choices a value must name, and an empty restriction unsets either. The two replace each other, and
	/// the attribute must already be in the table. <see cref="SharpMUSH.Library.Services.AttributeValueRestriction"/> enforces them.
	/// </summary>
	private async ValueTask<Option<CallState>> SetAttributeRestrictionAsync(AnySharpObject executor, string target,
		string restriction, bool isEnum)
	{
		var name = target;
		var delimiter = ' ';
		string? limit = null;
		string[]? choices = null;

		if (restriction.Length > 0 && !isEnum)
		{
			try
			{
				SoftcodeRegex.Create(restriction, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
			}
			catch (ArgumentException)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandInvalidRegexp), executor);
				return new CallState(ErrorMessages.Returns.InvalidRegexp);
			}

			limit = restriction;
		}
		else if (restriction.Length > 0)
		{
			// "@attribute/enum | NAME=a|b": a delimiter is exactly one character before a space.
			if (target.IndexOf(' ') is var space and >= 0)
			{
				if (space != 1)
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandDelimiterOneCharacter), executor);
					return new CallState(ErrorMessages.Returns.InvalidArguments);
				}

				delimiter = target[0];
				name = target[2..];
			}

			choices = restriction.Split(delimiter, StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } split ? split : null;
		}

		name = name.Trim().TrimStart('@').ToUpperInvariant();
		if (await Mediator.Send(new GetAttributeEntryQuery(name)) is not SharpAttributeEntry entry)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandNotInTableUseAccess), executor);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		if (choices is not null && entry.ObjidList)
		{
			return await RefuseObjidsAsync(executor, nameof(ErrorMessages.Notifications.AttributeCommandEnumOnObjidsFormat), entry.Name);
		}

		var wasRestricted = !string.IsNullOrEmpty(entry.Limit) || entry.Enum is { Length: > 0 };
		await Mediator.Send(new CreateAttributeEntryCommand(entry.Name, entry.DefaultFlags, limit, choices, delimiter));

		if (limit is null && choices is null)
		{
			await NotifyService.NotifyLocalized(executor, wasRestricted
				? nameof(ErrorMessages.Notifications.AttributeCommandRestrictionUnsetFormat)
				: nameof(ErrorMessages.Notifications.AttributeCommandRestrictionAlreadyUnsetFormat), executor, entry.Name);
			return CallState.Empty;
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandRestrictionSetFormat),
			executor, entry.Name, isEnum ? "enum" : "limit", limit ?? string.Join(delimiter, choices!));
		return CallState.Empty;
	}

	/// <summary>
	/// A flag's or power's details as a panel titled with its name; <c>/debug</c> adds the stored id.
	/// </summary>
	private MString DescribeDefinition(DefinitionRegistry registry, RegistryEntry entry, bool debug)
	{
		// The first field is the name, which the title carries.
		var fields = registry.Describe(entry)[1..];
		IEnumerable<(string Label, string Value)> shown = debug ? [("ID", entry.Id ?? "N/A"), .. fields] : fields;
		var title = MarkupText.Plain($"{registry.Kind} {entry.Name}{(debug ? " (debug)" : string.Empty)}");
		return ServerLayout.Build(ServerLayout.Panel(title,
			ServerLayout.KeyValues(shown.Select(field => (field.Label, MarkupText.Plain(field.Value))))), 78, HouseLook.Look);
	}

	private enum DefinitionOperation { Default, List, Add, Delete, Letter, Type, Alias, Restrict, Decompile, Disable, Enable, Debug }

	private static DefinitionOperation SelectDefinitionOperation(IEnumerable<string> switches, bool power)
	{
		ReadOnlySpan<DefinitionOperation> precedence = power
			? [DefinitionOperation.List, DefinitionOperation.Add, DefinitionOperation.Delete, DefinitionOperation.Alias,
				DefinitionOperation.Letter, DefinitionOperation.Type, DefinitionOperation.Restrict, DefinitionOperation.Decompile,
				DefinitionOperation.Disable, DefinitionOperation.Enable]
			: [DefinitionOperation.List, DefinitionOperation.Add, DefinitionOperation.Delete, DefinitionOperation.Letter,
				DefinitionOperation.Type, DefinitionOperation.Alias, DefinitionOperation.Restrict, DefinitionOperation.Decompile,
				DefinitionOperation.Disable, DefinitionOperation.Enable, DefinitionOperation.Debug];
		foreach (var operation in precedence)
			if (switches.Contains(operation.ToString(), StringComparer.OrdinalIgnoreCase)) return operation;
		return DefinitionOperation.Default;
	}

	// PennMUSH src/flags.c:955 letter_to_flagptr: a letter is only taken by a definition whose object
	// types overlap, so two definitions with no type in common may share one
	// (game/txt/hlp/pennv177.hlp:20). The letter comparison is case-sensitive.
	private static ValueTask<string?> FindLetterConflict(
		IAsyncEnumerable<(string Name, string Symbol, string[] TypeRestrictions)> definitions,
		string ownName, string letter, string[] ownTypes)
		=> definitions
			.Where(definition =>
				!definition.Name.Equals(ownName, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(definition.Symbol, letter, StringComparison.Ordinal)
				&& definition.TypeRestrictions.Intersect(ownTypes, StringComparer.OrdinalIgnoreCase).Any())
			.Select(definition => (string?)definition.Name)
			.FirstOrDefaultAsync();

	[SharpCommand(Name = "@FLAG",
		Switches =
		[
			"ADD", "TYPE", "LETTER", "LIST", "RESTRICT", "DELETE", "ALIAS", "DISABLE", "ENABLE", "DEBUG", "DECOMPILE"
		], Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.NoGagged, MinArgs = 0, MaxArgs = 2, ParameterNames = ["object", "flag"])]
	public async ValueTask<Option<CallState>> Flag(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var operation = SelectDefinitionOperation(parser.CurrentState.Switches, power: false);

		// cmd_flag (src/cmds.c:545): with no switch, a name is do_flag_info and nothing is the usage.
		if (operation != DefinitionOperation.Default || parser.CurrentState.ArgumentList.Count > 0)
		{
			return await EditDefinitionAsync(FlagRegistry, parser, executor, operation);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FlagUsage), executor);
		return CallState.Empty;
	}

	[SharpCommand(Name = "@POWER",
		Switches = ["ADD", "TYPE", "LETTER", "LIST", "RESTRICT", "DELETE", "ALIAS", "DISABLE", "ENABLE", "DECOMPILE"],
		Behavior = CB.Default | CB.EqSplit | CB.RSArgs, MinArgs = 0, MaxArgs = 2, ParameterNames = ["object", "power"])]
	public async ValueTask<Option<CallState>> Power(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var operation = SelectDefinitionOperation(switches, power: true);

		if (operation != DefinitionOperation.Default)
		{
			return await EditDefinitionAsync(PowerRegistry, parser, executor, operation);
		}

		// A declared-but-unhandled switch must not fall through into the grant form below.
		if (switches.Any())
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PowerUsage), executor);
			return CallState.Empty;
		}

		var powerArgs = parser.CurrentState.ArgumentList;
		var objectArg = powerArgs.Count > 0 ? powerArgs["0"].Message.ToPlainText().Trim() : string.Empty;
		var powerArg = powerArgs.Count > 1 ? powerArgs["1"].Message.ToPlainText() : string.Empty;

		if (string.IsNullOrWhiteSpace(powerArg))
		{
			// "@power <power>" describes the power itself. It does NOT list an object's powers.
			if (string.IsNullOrWhiteSpace(objectArg))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PowerUsage), executor);
				return CallState.Empty;
			}

			var namedPower = await FlagAndPowerService.FindPower(objectArg);
			if (namedPower is null)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NoSuchPowerInfo), executor);
				return CallState.Empty;
			}

			await NotifyService.Notify(executor, DescribeDefinition(PowerRegistry, FromPower(namedPower), debug: false), executor);
			return new CallState(MarkupText.Plain(namedPower.Name));
		}

		// do_power refuses non-wizards before resolving <object>, so a non-wizard is told they may not
		// grant powers rather than that the object could not be found.
		if (!await executor.Can(PortalPermission.ConfigAdmin))
		{
			await NotifyService.Notify(executor, ErrorMessages.Notifications.OnlyWizardsMayGrantPowers);
			return CallState.Empty;
		}

		if (await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, objectArg, LocateFlags.All)
				is not AnySharpObject target)
		{
			return CallState.Empty;
		}

		await FlagAndPowerService.SetOrUnsetPowers(executor, target, powerArg, true);
		return CallState.Empty;
	}

	/// <summary>One flag or power definition, as the definition-registry editor handles it.</summary>
	private sealed record RegistryEntry(string Name, string[]? Aliases, string Symbol, bool System, bool Disabled,
		string[] TypeRestrictions, string[] SetPermissions, string[] UnsetPermissions, string? Id);

	/// <summary>
	/// What <c>@flag</c> and <c>@power</c> differ in — PennMUSH runs both through one set of
	/// <c>src/flags.c</c> routines, parameterised by flagspace: where the definitions are stored, what
	/// <c>/add</c>'s second argument is (a flag's letter, a power's alias), whether a definition has one
	/// alias or a list, how one is listed and described, and the message keys each speaks with.
	/// </summary>
	private sealed record DefinitionRegistry(
		Func<IMediator, string, ValueTask<RegistryEntry?>> Find,
		Func<IMediator, IAsyncEnumerable<RegistryEntry>> All,
		Func<IMediator, string, string, ValueTask<bool>> Create,
		Func<IMediator, RegistryEntry, ValueTask<bool>> Update,
		Func<IMediator, string, ValueTask<bool>> Delete,
		Func<IMediator, string, bool, ValueTask<bool>> SetDisabled,
		bool AddTakesAlias,
		string ListTitle,
		ImmutableArray<TableColumn> ListColumns,
		Func<RegistryEntry, string[]> ListRow,
		string Kind,
		Func<RegistryEntry, (string Label, string Value)[]> Describe,
		RegistryMessages Messages);

	/// <summary>The message keys (and, for the three unlocalised results, formats) of one registry.</summary>
	private sealed record RegistryMessages(
		string AddRequires, string NameAndSecondEmpty, string AlreadyExists, string Created, string FailedToCreate,
		string DeleteRequires, string NameEmpty, string NotFound, string CannotDeleteSystem, string Deleted, string FailedToDelete,
		string LetterRequires, string CannotModifySystem, string SingleCharacters, string LetterConflict, string FailedToUpdate,
		string LetterSet, string LetterCleared, string TypeRequires, string NameAndTypesEmpty, string TypeUpdated,
		string AliasRequires, string AliasSet, string AliasConflict, string RestrictRequires,
		string NameAndPermissionsEmpty, string PermissionsUpdated,
		string DecompileRequires, string DisableEnableRequires, string CannotDisableSystem,
		string DisabledFormat, string EnabledFormat, string FailedToDisableFormat, string FailedToEnableFormat);

	private static readonly DefinitionRegistry FlagRegistry = new(
		Find: async (mediator, name) => await mediator.Send(new GetObjectFlagQuery(name)) is { } flag ? FromFlag(flag) : null,
		All: mediator => mediator.CreateStream(new GetAllObjectFlagsQuery()).Select(FromFlag),
		Create: async (mediator, name, symbol) => await mediator.Send(new CreateObjectFlagCommand(
			name, null, symbol,
			false, // user-created flags are never system flags
			["FLAG^WIZARD"], ["FLAG^WIZARD"], ["PLAYER", "THING", "ROOM", "EXIT"])) is not null,
		Update: async (mediator, flag) => await mediator.Send(new UpdateObjectFlagCommand(
			flag.Name, flag.Aliases, flag.Symbol, flag.SetPermissions, flag.UnsetPermissions, flag.TypeRestrictions)),
		Delete: async (mediator, name) => await mediator.Send(new DeleteObjectFlagCommand(name)),
		SetDisabled: async (mediator, name, disabled) => await mediator.Send(new SetObjectFlagDisabledCommand(name, disabled)),
		AddTakesAlias: false,
		ListTitle: "Object flags",
		ListColumns:
		[
			new(MarkupText.Plain("Name")) { Wrap = false },
			new(MarkupText.Plain("Symbol")) { Wrap = false, Priority = 2 },
			new(MarkupText.Plain("Type Restrictions")) { Min = 10 },
		],
		ListRow: flag => [flag.Name, flag.Symbol, string.Join(",", flag.TypeRestrictions)],
		Kind: "Flag",
		Describe: flag =>
		[
			("Flag", flag.Name),
			("Symbol", flag.Symbol),
			("System", flag.System ? "Yes" : "No"),
			("Disabled", flag.Disabled ? "Yes" : "No"),
			("Aliases", flag.Aliases is { Length: > 0 } aliases ? string.Join(", ", aliases) : "none"),
			("Type Restrictions", string.Join(", ", flag.TypeRestrictions)),
			("Set Permissions", string.Join(", ", flag.SetPermissions)),
			("Unset Permissions", string.Join(", ", flag.UnsetPermissions))
		],
		Messages: new(
			AddRequires: nameof(ErrorMessages.Notifications.FlagAddRequiresNameAndSymbol),
			NameAndSecondEmpty: nameof(ErrorMessages.Notifications.FlagNameAndSymbolCannotBeEmpty),
			AlreadyExists: nameof(ErrorMessages.Notifications.FlagAlreadyExistsFormat),
			Created: nameof(ErrorMessages.Notifications.FlagCreatedWithSymbolFormat),
			FailedToCreate: nameof(ErrorMessages.Notifications.FailedToCreateFlagFormat),
			DeleteRequires: nameof(ErrorMessages.Notifications.FlagDeleteRequiresName),
			NameEmpty: nameof(ErrorMessages.Notifications.FlagNameCannotBeEmpty),
			NotFound: nameof(ErrorMessages.Notifications.FlagNotFoundFormat),
			CannotDeleteSystem: nameof(ErrorMessages.Notifications.CannotDeleteSystemFlagFormat),
			Deleted: nameof(ErrorMessages.Notifications.FlagDeletedFormat),
			FailedToDelete: nameof(ErrorMessages.Notifications.FailedToDeleteFlagFormat),
			LetterRequires: nameof(ErrorMessages.Notifications.FlagLetterRequiresName),
			CannotModifySystem: nameof(ErrorMessages.Notifications.CannotModifySystemFlagFormat),
			SingleCharacters: nameof(ErrorMessages.Notifications.FlagCharactersMustBeSingleCharacters),
			LetterConflict: nameof(ErrorMessages.Notifications.FlagLetterConflictFormat),
			FailedToUpdate: nameof(ErrorMessages.Notifications.FailedToUpdateFlagFormat),
			LetterSet: nameof(ErrorMessages.Notifications.FlagLetterSetFormat),
			LetterCleared: nameof(ErrorMessages.Notifications.FlagLetterClearedFormat),
			TypeRequires: nameof(ErrorMessages.Notifications.FlagTypeRequiresNameAndTypes),
			NameAndTypesEmpty: nameof(ErrorMessages.Notifications.FlagNameAndTypesCannotBeEmpty),
			TypeUpdated: nameof(ErrorMessages.Notifications.FlagTypeUpdatedFormat),
			AliasRequires: nameof(ErrorMessages.Notifications.FlagAliasRequiresNameAndAliases),
			AliasSet: nameof(ErrorMessages.Notifications.FlagAliasesSetFormat),
			AliasConflict: nameof(ErrorMessages.Notifications.FlagAliasConflictFormat),
			RestrictRequires: nameof(ErrorMessages.Notifications.FlagRestrictRequiresNameAndPermissions),
			NameAndPermissionsEmpty: nameof(ErrorMessages.Notifications.FlagNameAndPermissionsCannotBeEmpty),
			PermissionsUpdated: nameof(ErrorMessages.Notifications.FlagPermissionsUpdatedFormat),
			DecompileRequires: nameof(ErrorMessages.Notifications.FlagDecompileRequiresName),
			DisableEnableRequires: nameof(ErrorMessages.Notifications.FlagDisableEnableRequiresNameFormat),
			CannotDisableSystem: nameof(ErrorMessages.Notifications.CannotDeleteSystemFlagFormat),
			DisabledFormat: ErrorMessages.Notifications.FlagDisabledFormat,
			EnabledFormat: ErrorMessages.Notifications.FlagEnabledFormat,
			FailedToDisableFormat: ErrorMessages.Notifications.FailedToDisableFlagFormat,
			FailedToEnableFormat: ErrorMessages.Notifications.FailedToEnableFlagFormat));

	private static readonly DefinitionRegistry PowerRegistry = new(
		Find: async (mediator, name) => await mediator.Send(new GetPowerQuery(name)) is { } power ? FromPower(power) : null,
		All: mediator => mediator.CreateStream(new GetPowersQuery()).Select(FromPower),
		Create: async (mediator, name, alias) => await mediator.Send(new CreatePowerCommand(
			name, string.IsNullOrEmpty(alias) ? [] : [alias],
			string.Empty, // PennMUSH @power/add defaults <letter> to none
			false, // user-created powers are never system powers
			["FLAG^WIZARD"], ["FLAG^WIZARD"], ["PLAYER"])) is not null,
		Update: async (mediator, power) => await mediator.Send(new UpdatePowerCommand(
			power.Name, power.Aliases ?? [], power.Symbol,
			power.SetPermissions, power.UnsetPermissions, power.TypeRestrictions)),
		Delete: async (mediator, name) => await mediator.Send(new DeletePowerCommand(name)),
		SetDisabled: async (mediator, name, disabled) => await mediator.Send(new SetPowerDisabledCommand(name, disabled)),
		AddTakesAlias: true,
		ListTitle: "Object powers",
		ListColumns:
		[
			new(MarkupText.Plain("Name")) { Wrap = false },
			new(MarkupText.Plain("Symbol")) { Wrap = false, Priority = 3 },
			new(MarkupText.Plain("Aliases")) { Min = 10, Priority = 2 },
			new(MarkupText.Plain("Type Restrictions")) { Min = 10 },
		],
		ListRow: power => [power.Name, power.Symbol, string.Join(",", power.Aliases ?? []), string.Join(",", power.TypeRestrictions)],
		Kind: "Power",
		Describe: power =>
		[
			("Power", power.Name),
			("Symbol", power.Symbol),
			("Aliases", power.Aliases is { Length: > 0 } aliases ? string.Join(", ", aliases) : "none"),
			("System", power.System ? "Yes" : "No"),
			("Disabled", power.Disabled ? "Yes" : "No"),
			("Type Restrictions", string.Join(", ", power.TypeRestrictions)),
			("Set Permissions", string.Join(", ", power.SetPermissions)),
			("Unset Permissions", string.Join(", ", power.UnsetPermissions))
		],
		Messages: new(
			AddRequires: nameof(ErrorMessages.Notifications.PowerAddRequiresNameAndAlias),
			NameAndSecondEmpty: nameof(ErrorMessages.Notifications.PowerNameAndAliasCannotBeEmpty),
			AlreadyExists: nameof(ErrorMessages.Notifications.PowerAlreadyExistsFormat),
			Created: nameof(ErrorMessages.Notifications.PowerCreatedWithAliasFormat),
			FailedToCreate: nameof(ErrorMessages.Notifications.FailedToCreatePowerFormat),
			DeleteRequires: nameof(ErrorMessages.Notifications.PowerDeleteRequiresName),
			NameEmpty: nameof(ErrorMessages.Notifications.PowerNameCannotBeEmpty),
			NotFound: nameof(ErrorMessages.Notifications.PowerNotFoundFormat),
			CannotDeleteSystem: nameof(ErrorMessages.Notifications.CannotDeleteSystemPowerFormat),
			Deleted: nameof(ErrorMessages.Notifications.PowerDeletedFormat),
			FailedToDelete: nameof(ErrorMessages.Notifications.FailedToDeletePowerFormat),
			LetterRequires: nameof(ErrorMessages.Notifications.PowerLetterRequiresName),
			CannotModifySystem: nameof(ErrorMessages.Notifications.CannotModifySystemPowerFormat),
			SingleCharacters: nameof(ErrorMessages.Notifications.PowerCharactersMustBeSingleCharacters),
			LetterConflict: nameof(ErrorMessages.Notifications.PowerLetterConflictFormat),
			FailedToUpdate: nameof(ErrorMessages.Notifications.FailedToUpdatePowerFormat),
			LetterSet: nameof(ErrorMessages.Notifications.PowerLetterSetFormat),
			LetterCleared: nameof(ErrorMessages.Notifications.PowerLetterClearedFormat),
			TypeRequires: nameof(ErrorMessages.Notifications.PowerTypeRequiresNameAndTypes),
			NameAndTypesEmpty: nameof(ErrorMessages.Notifications.PowerNameAndTypesCannotBeEmpty),
			TypeUpdated: nameof(ErrorMessages.Notifications.PowerTypeUpdatedFormat),
			AliasRequires: nameof(ErrorMessages.Notifications.PowerAliasRequiresNameAndAliases),
			AliasSet: nameof(ErrorMessages.Notifications.PowerAliasesSetFormat),
			AliasConflict: nameof(ErrorMessages.Notifications.PowerAliasConflictFormat),
			RestrictRequires: nameof(ErrorMessages.Notifications.PowerRestrictRequiresNameAndPermissions),
			NameAndPermissionsEmpty: nameof(ErrorMessages.Notifications.PowerNameAndPermissionsCannotBeEmpty),
			PermissionsUpdated: nameof(ErrorMessages.Notifications.PowerPermissionsUpdatedFormat),
			DecompileRequires: nameof(ErrorMessages.Notifications.PowerDecompileRequiresName),
			DisableEnableRequires: nameof(ErrorMessages.Notifications.PowerDisableEnableRequiresNameFormat),
			CannotDisableSystem: nameof(ErrorMessages.Notifications.CannotDisableSystemPowerFormat),
			DisabledFormat: ErrorMessages.Notifications.PowerDisabledFormat,
			EnabledFormat: ErrorMessages.Notifications.PowerEnabledFormat,
			FailedToDisableFormat: ErrorMessages.Notifications.FailedToDisablePowerFormat,
			FailedToEnableFormat: ErrorMessages.Notifications.FailedToEnablePowerFormat));

	private static RegistryEntry FromFlag(SharpObjectFlag flag)
		=> new(flag.Name, flag.Aliases, flag.Symbol, flag.System, flag.Disabled,
			flag.TypeRestrictions, flag.SetPermissions, flag.UnsetPermissions, flag.Id);

	private static RegistryEntry FromPower(SharpPower power)
		=> new(power.Name, power.Aliases, power.Symbol, power.System, power.Disabled,
			power.TypeRestrictions, power.SetPermissions, power.UnsetPermissions, power.Id);

	/// <summary>
	/// The switches <c>@flag</c> and <c>@power</c> share — PennMUSH's <c>do_list_flags</c>,
	/// <c>do_flag_info</c>, <c>do_flag_add</c>, <c>do_flag_delete</c>, <c>do_flag_letter</c>,
	/// <c>do_flag_type</c>, <c>do_flag_alias</c>, <c>do_flag_restrict</c> and <c>do_flag_disable</c>
	/// (<c>src/flags.c</c>) — over whichever <paramref name="registry"/> the command edits.
	/// </summary>
	private async ValueTask<Option<CallState>> EditDefinitionAsync(DefinitionRegistry registry, IMUSHCodeParser parser,
		AnySharpObject executor, DefinitionOperation operation)
	{
		var arguments = parser.CurrentState.ArgumentList;
		var keys = registry.Messages;
		string Argument(int index) => arguments.Count > index ? arguments[index.ToString()].Message.ToPlainText() : string.Empty;

		async ValueTask<CallState> Say(string key, params object[] values)
		{
			await NotifyService.NotifyLocalized(executor, key, executor, values);
			return CallState.Empty;
		}

		if (operation == DefinitionOperation.List)
		{
			// list_all_flags: a wildcard over the names, and disabled definitions only for God.
			var pattern = Argument(0).Trim();
			var matcher = pattern.Length == 0 ? null : SoftcodeRegex.Wildcard(pattern);
			var rows = await registry.All(Mediator)
				.Where(entry => (!entry.Disabled || executor.IsGod()) && (matcher is null || SoftcodeRegex.IsMatch(matcher, entry.Name)))
				.Select(entry => registry.ListRow(entry).Select(cell => (Block)MarkupText.Plain(cell)).ToImmutableArray())
				.ToArrayAsync();
			// A narrow client loses the least needed column first.
			var table = ServerLayout.Listing(registry.ListColumns, rows);
			await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain(registry.ListTitle), table), 78, parser.HouseLook()), executor);
			return CallState.Empty;
		}

		// Authorize the selected operation, not an unrelated switch in the same request.
		if (operation is not (DefinitionOperation.Default or DefinitionOperation.Decompile or DefinitionOperation.Debug) && !executor.IsGod())
		{
			return await Say(nameof(ErrorMessages.Notifications.NotEnoughMagic));
		}

		if (operation == DefinitionOperation.Debug && !await executor.Can(PortalPermission.ConfigAdmin))
		{
			return await Say(nameof(ErrorMessages.Notifications.PermissionDeniedNeedsPermission), PortalPermission.ConfigAdmin);
		}

		if (operation == DefinitionOperation.Add)
		{
			if (arguments.Count < 2) return await Say(keys.AddRequires);
			var (name, second) = (Argument(0), Argument(1));
			if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(second)) return await Say(keys.NameAndSecondEmpty);
			if (await registry.Find(Mediator, name.ToUpperInvariant()) is not null) return await Say(keys.AlreadyExists, name);

			// A flag's second argument is its letter, kept as typed; a power's is its alias.
			var (addConflict, created) = await CheckedCreateAsync(registry, name.ToUpperInvariant(),
				registry.AddTakesAlias ? second.ToUpperInvariant() : second);

			if (addConflict is not null) return await Say(keys.AliasConflict, addConflict);
			if (!created) return await Say(keys.FailedToCreate, name);

			await Say(keys.Created, name, second);
			return new CallState(MarkupText.Plain(name));
		}

		var requires = operation switch
		{
			DefinitionOperation.Delete => keys.DeleteRequires,
			DefinitionOperation.Letter => keys.LetterRequires,
			DefinitionOperation.Type => keys.TypeRequires,
			DefinitionOperation.Alias => keys.AliasRequires,
			DefinitionOperation.Restrict => keys.RestrictRequires,
			DefinitionOperation.Default or DefinitionOperation.Decompile => keys.DecompileRequires,
			DefinitionOperation.Debug => nameof(ErrorMessages.Notifications.FlagDebugRequiresName),
			_ => keys.DisableEnableRequires
		};
		var needed = operation is DefinitionOperation.Type or DefinitionOperation.Alias or DefinitionOperation.Restrict ? 2 : 1;
		if (arguments.Count < needed)
		{
			return operation is DefinitionOperation.Disable or DefinitionOperation.Enable
				? await Say(requires, operation == DefinitionOperation.Disable ? "DISABLE" : "ENABLE")
				: await Say(requires);
		}

		var typed = operation == DefinitionOperation.Letter ? Argument(0).Trim() : Argument(0);
		var value = Argument(1);
		var blank = operation switch
		{
			DefinitionOperation.Type when string.IsNullOrWhiteSpace(typed) || string.IsNullOrWhiteSpace(value) => keys.NameAndTypesEmpty,
			DefinitionOperation.Restrict when string.IsNullOrWhiteSpace(typed) || string.IsNullOrWhiteSpace(value) => keys.NameAndPermissionsEmpty,
			DefinitionOperation.Default or DefinitionOperation.Decompile or DefinitionOperation.Debug => null,
			_ when string.IsNullOrWhiteSpace(typed) => keys.NameEmpty,
			_ => null
		};
		if (blank is not null) return await Say(blank);

		if (await registry.Find(Mediator, typed.ToUpperInvariant()) is not { } entry)
		{
			return await Say(keys.NotFound, typed);
		}

		if (operation is DefinitionOperation.Decompile)
		{
			var lines = registry.Describe(entry).Select(field => $"{field.Label}: {field.Value}");
			await NotifyService.Notify(executor, string.Join(Environment.NewLine, lines), executor);
			return CallState.Empty;
		}

		if (operation is DefinitionOperation.Default or DefinitionOperation.Debug)
		{
			await NotifyService.Notify(executor, DescribeDefinition(registry, entry, operation == DefinitionOperation.Debug), executor);
			return CallState.Empty;
		}

		if (entry.System)
		{
			return await Say(operation switch
			{
				DefinitionOperation.Delete => keys.CannotDeleteSystem,
				DefinitionOperation.Disable or DefinitionOperation.Enable => keys.CannotDisableSystem,
				_ => keys.CannotModifySystem
			}, typed);
		}

		return operation switch
		{
			DefinitionOperation.Delete => await DeleteDefinitionAsync(registry, entry, typed, Say),
			DefinitionOperation.Letter => await LetterDefinitionAsync(registry, entry, value.Trim(), typed, Say),
			DefinitionOperation.Disable or DefinitionOperation.Enable
				=> await DisableDefinitionAsync(registry, executor, entry, typed, operation == DefinitionOperation.Disable),
			_ => await UpdateDefinitionAsync(registry, operation, entry, typed, value, Say)
		};
	}

	private async ValueTask<CallState> DeleteDefinitionAsync(DefinitionRegistry registry, RegistryEntry entry, string typed,
		Func<string, object[], ValueTask<CallState>> say)
	{
		if (!await registry.Delete(Mediator, entry.Name)) return await say(registry.Messages.FailedToDelete, [typed]);
		await say(registry.Messages.Deleted, [typed]);
		return new CallState(MarkupText.Plain(typed));
	}

	/// <summary><c>do_flag_letter</c>: an absent and an empty letter alike clear it; a letter is one character.</summary>
	private async ValueTask<CallState> LetterDefinitionAsync(DefinitionRegistry registry, RegistryEntry entry, string letter, string typed,
		Func<string, object[], ValueTask<CallState>> say)
	{
		var keys = registry.Messages;
		if (letter.Length > 1) return await say(keys.SingleCharacters, []);

		// letter_to_flagptr's `n->tab == &ptab_flag` guard makes this unreachable for the POWER
		// flagspace; it is implemented as written, not as reached.
		var (conflict, written) = await CheckedUpdateAsync(registry, entry with { Symbol = letter },
			letter.Length == 1
				? () => FindLetterConflict(registry.All(Mediator).Select(x => (x.Name, x.Symbol, x.TypeRestrictions)),
					entry.Name, letter, entry.TypeRestrictions)
				: null);

		if (conflict is not null) return await say(keys.LetterConflict, [conflict]);
		if (!written) return await say(keys.FailedToUpdate, [typed]);

		await (letter.Length == 1 ? say(keys.LetterSet, [entry.Name, letter]) : say(keys.LetterCleared, [entry.Name]));
		return new CallState(MarkupText.Plain(entry.Name));
	}

	/// <summary><c>do_flag_type</c>, <c>do_flag_alias</c> and <c>do_flag_restrict</c>: one field replaced.</summary>
	private async ValueTask<CallState> UpdateDefinitionAsync(DefinitionRegistry registry, DefinitionOperation operation,
		RegistryEntry entry, string typed, string value, Func<string, object[], ValueTask<CallState>> say)
	{
		var keys = registry.Messages;
		var words = value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
		var (updated, key, shown) = operation switch
		{
			DefinitionOperation.Type => (entry with { TypeRestrictions = [.. words.Select(t => t.ToUpper())] }, keys.TypeUpdated,
				string.Join(", ", words.Select(t => t.ToUpper()))),
			DefinitionOperation.Restrict => (entry with { SetPermissions = words, UnsetPermissions = words }, keys.PermissionsUpdated,
				string.Join(", ", words)),
			_ => (entry with { Aliases = words.Length > 0 ? [.. words.Select(a => a.ToUpper())] : null }, keys.AliasSet,
				words.Length > 0 ? string.Join(", ", words.Select(a => a.ToUpper())) : "none")
		};

		var (conflict, written) = await CheckedUpdateAsync(registry, updated,
			operation == DefinitionOperation.Alias
				? () => FindAliasConflict(registry.All(Mediator), entry.Name, updated.Aliases ?? [])
				: null);

		if (conflict is not null) return await say(keys.AliasConflict, [conflict]);
		if (!written) return await say(keys.FailedToUpdate, [typed]);

		await say(key, [typed, shown]);
		return new CallState(MarkupText.Plain(typed));
	}

	/// <summary>
	/// PennMUSH is single-threaded, so <c>do_flag_alias</c>'s "does anything already answer to this
	/// alias?" and the <c>ptab_insert_one</c> that follows cannot be interleaved; <c>do_flag_letter</c>
	/// is the same shape. Here each is a pair of Mediator round trips, and this gate is what makes the
	/// check binding rather than advisory: without it two God sessions can both pass the check and both
	/// write, leaving exactly the duplicate the check exists to refuse.
	/// <para>Nothing between the check and the write runs softcode, so the gate cannot be re-entered on
	/// one call stack — <see cref="SemaphoreSlim"/> is not reentrant. Speaking the result happens
	/// outside it.</para>
	/// </summary>
	private static readonly SemaphoreSlim DefinitionMutationGate = new(1, 1);

	/// <summary>
	/// <c>@power/add</c>'s second argument is the new power's alias. PennMUSH's is a letter
	/// (<c>do_flag_add</c>, <c>src/flags.c:2505</c>, reads <c>args_right[1]</c> as one character), so
	/// Penn has no alias to validate here — but SharpMUSH's creation enters the very namespace
	/// <c>@power/alias</c> does, and owes it the same uniqueness or the alias check is only a front
	/// door. A flag's second argument really is its letter, and creates no alias.
	/// </summary>
	/// <returns>The conflicting definition's name, or whether the definition was created.</returns>
	private async ValueTask<(string? Conflict, bool Created)> CheckedCreateAsync(DefinitionRegistry registry,
		string name, string second)
	{
		await DefinitionMutationGate.WaitAsync();
		try
		{
			if (registry.AddTakesAlias && await FindAliasConflict(registry.All(Mediator), name, [second]) is { } conflict)
			{
				return (conflict, false);
			}

			return (null, await registry.Create(Mediator, name, second));
		}
		finally
		{
			DefinitionMutationGate.Release();
		}
	}

	/// <summary>
	/// Runs <paramref name="findConflict"/> (when there is one) and the write as one critical section.
	/// </summary>
	/// <returns>The conflicting definition's name, or whether the write landed.</returns>
	private async ValueTask<(string? Conflict, bool Written)> CheckedUpdateAsync(DefinitionRegistry registry,
		RegistryEntry updated, Func<ValueTask<string?>>? findConflict)
	{
		await DefinitionMutationGate.WaitAsync();
		try
		{
			if (findConflict is not null && await findConflict() is { } conflict) return (conflict, false);
			return (null, await registry.Update(Mediator, updated));
		}
		finally
		{
			DefinitionMutationGate.Release();
		}
	}

	/// <summary>
	/// <c>do_flag_alias</c> (<c>src/flags.c</c>) refuses an alias that <c>match_flag_ns</c> already
	/// resolves — "That alias already matches the %s %s." — because <c>ptab_flag</c> holds names and
	/// aliases in one namespace. Here each definition carries its own alias list and the switch replaces
	/// it whole, so the edited definition's current aliases may be restated; its name may not.
	/// </summary>
	/// <returns>The name of the definition an alias already matches, or null.</returns>
	private static async ValueTask<string?> FindAliasConflict(IAsyncEnumerable<RegistryEntry> all, string name,
		IEnumerable<string> aliases)
	{
		var proposed = aliases.ToHashSet(StringComparer.OrdinalIgnoreCase);
		if (proposed.Contains(name)) return name;

		return await all
			.Where(other => !string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase))
			.Where(other => proposed.Contains(other.Name) || (other.Aliases ?? []).Any(proposed.Contains))
			.Select(other => other.Name)
			.FirstOrDefaultAsync();
	}

	private async ValueTask<CallState> DisableDefinitionAsync(DefinitionRegistry registry, AnySharpObject executor,
		RegistryEntry entry, string typed, bool disable)
	{
		var keys = registry.Messages;
		var done = await registry.SetDisabled(Mediator, entry.Name, disable);
		var format = (done, disable) switch
		{
			(true, true) => keys.DisabledFormat,
			(true, false) => keys.EnabledFormat,
			(false, true) => keys.FailedToDisableFormat,
			(false, false) => keys.FailedToEnableFormat
		};

		await NotifyService.Notify(executor, string.Format(format, typed), executor);
		return done ? new CallState(MarkupText.Plain(typed)) : CallState.Empty;
	}

	[SharpCommand(Name = "@HOOK",
		Switches =
		[
			"LIST", "AFTER", "BEFORE", "EXTEND", "IGSWITCH", "IGNORE", "OVERRIDE", "INPLACE", "INLINE", "LOCALIZE",
			"CLEARREGS", "NOBREAK", "PERMIT", "FAIL", "ARGS"
		], Behavior = CB.Default | CB.EqSplit | CB.RSArgs, CommandLock = "PERM^config.admin|POWER^HOOK", MinArgs = 0, ParameterNames = ["type", "object/attribute"])]
	public async ValueTask<Option<CallState>> Hook(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;

		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		// @hook/list with no command lists every hooked command, as TinyMUX's @hook/list does.
		if (switches.Contains("LIST") && (args.Count == 0 || string.IsNullOrWhiteSpace(args["0"].Message.ToPlainText())))
		{
			return await ListAllHooksAsync(parser, executor);
		}

		if (args.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookMustSpecifyCommandName), executor);
			return new CallState(ErrorMessages.Returns.NoCommandSpecified);
		}

		var commandName = args["0"].Message.ToPlainText()?.ToUpper();
		if (string.IsNullOrEmpty(commandName))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookMustSpecifyCommandName), executor);
			return new CallState(ErrorMessages.Returns.NoCommandSpecified);
		}

		// do_hook resolves the name with command_find and then works on cmd->hooks, so naming an alias
		// hooks the command it aliases (command.c:2589) — and reports cmd->name back. A name no command
		// answers to is left as typed, so nothing that hooks an unknown name changes meaning here.
		commandName = FindCommand(commandName)?.LibraryInformation.Attribute.Name ?? commandName;

		if (switches.Contains("LIST"))
		{
			var hooks = await HookService.GetAllHooksAsync(commandName);
			if (hooks.Count == 0)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookNoHooksForCommandFormat), executor, commandName);
				return CallState.Empty;
			}

			await NotifyHooksAsync(parser, executor, MarkupText.Plain($"Hooks on {commandName}"), [(commandName, hooks)], withCommand: false);
			return CallState.Empty;
		}

		var hookTypes = new[] { "IGNORE", "PERMIT", "FAIL", "OVERRIDE", "BEFORE", "AFTER", "ARGS", "EXTEND", "IGSWITCH" };
		var selectedHookType = hookTypes.FirstOrDefault(switches.Contains);

		if (selectedHookType == "IGSWITCH")
		{
			selectedHookType = "EXTEND";
		}

		if (selectedHookType == null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookMustSpecifyType), executor);
			return new CallState(ErrorMessages.Returns.NoHookType);
		}

		if (args.Count < 2 || string.IsNullOrWhiteSpace(args["1"].Message.ToPlainText()))
		{
			var cleared = await HookService.ClearHookAsync(commandName, selectedHookType);
			if (cleared)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookClearedFormat), executor, selectedHookType, commandName);
				return CallState.Empty;
			}

			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookNotSetFormat), executor, selectedHookType, commandName);
			return new CallState(ErrorMessages.Returns.NoHook);
		}

		// PennMUSH form (CMD_T_EQSPLIT | CMD_T_RS_ARGS): @hook/<type> <command> = <object>, <attribute>.
		// CB.RSArgs has already split the RHS on commas, so args["1"] = object and args["2"] = attribute.
		// Read them directly — re-splitting args["1"] dropped the attribute and silently defaulted the
		// hook to cmd.<type>.
		var objectRef = args["1"].Message.ToPlainText().Trim();

		if (string.IsNullOrWhiteSpace(objectRef))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookMustSpecifyObject), executor);
			return new CallState(ErrorMessages.Returns.NoObject);
		}

		// `@hook/extend <command>=*` names no object: an unknown switch hands the whole line to $-commands
		// wherever they are, as TinyMUX's igswitch does.
		if (objectRef == "*" && selectedHookType == "EXTEND")
		{
			await HookService.SetHookAsync(commandName, selectedHookType, new DBRef(-1), string.Empty);
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookSetFormat), executor, selectedHookType, commandName, string.Empty);
			return CallState.Empty;
		}

		var maybeObject = await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor,
			objectRef, LocateFlags.All);

		if (maybeObject is not AnySharpObject targetObject)
		{
			return CallState.Empty;
		}
		var dbref = targetObject.Object().DBRef;

		var attributeArg = args.Count > 2 ? args["2"].Message.ToPlainText() : null;
		// An /override or /extend hook may leave the attribute out, and then tries every $-command on the
		// object (do_hook, src/command.c:2624-2646; run_cmd_hook, src/command.c:2459-2465).
		var wholeObject = string.IsNullOrWhiteSpace(attributeArg) && selectedHookType is "OVERRIDE" or "EXTEND";
		var attributeName = !string.IsNullOrWhiteSpace(attributeArg)
			? attributeArg.Trim()
			: wholeObject ? string.Empty : $"cmd.{selectedHookType.ToLower()}";

		if (!wholeObject)
		{
			var attrResult = await AttributeService.GetAttributeAsync(executor, targetObject,
				attributeName, IAttributeService.AttributeMode.Read);

			if (attrResult.IsError)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookAttributeNotFoundFormat), executor, attributeName, dbref);
				return new CallState(ErrorMessages.Returns.NoAttribute);
			}
		}

		var inline = switches.Contains("INLINE");
		var inplace = switches.Contains("INPLACE");
		var nobreak = switches.Contains("NOBREAK") || inplace;
		var localize = switches.Contains("LOCALIZE") || inplace;
		var clearregs = switches.Contains("CLEARREGS") || inplace;

		await HookService.SetHookAsync(commandName, selectedHookType, dbref, attributeName,
			inline || inplace, nobreak, localize, clearregs);

		var flagDesc = inline || inplace ? " (inline)" : "";
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookSetFormat), executor, selectedHookType, commandName, flagDesc);

		return CallState.Empty;
	}

	/// <summary>Every command that has a hook, each with its hooks, in the command's name order.</summary>
	private async ValueTask<Option<CallState>> ListAllHooksAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		// The hook service names every hooked command, including one no built-in answers to (a softcode
		// +command, or a name hooked for /extend); a service that cannot is asked about the built-ins.
		IEnumerable<string> hooked = HookService is IHookCatalog catalog
			? catalog.HookedCommands()
			: parser.CommandLibrary.Select(command => command.Value.LibraryInformation.Attribute.Name).Append("HUH_COMMAND");
		var commands = new List<(string Command, Dictionary<string, CommandHook> Hooks)>();
		foreach (var name in hooked.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
		{
			var hooks = await HookService.GetAllHooksAsync(name);
			if (hooks.Count > 0)
			{
				commands.Add((name, hooks));
			}
		}

		if (commands.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.HookNoHooks), executor);
			return CallState.Empty;
		}

		await NotifyHooksAsync(parser, executor, MarkupText.Plain($"Hooks ({commands.Sum(command => command.Hooks.Count)})"), commands, withCommand: true);
		return CallState.Empty;
	}

	/// <summary>The order a command's hooks run in, which is the order they are listed in.</summary>
	private static readonly string[] HookListOrder = ["IGNORE", "EXTEND", "PERMIT", "FAIL", "OVERRIDE", "BEFORE", "ARGS", "AFTER"];

	/// <summary>
	/// @hook/list's columns: the command (when more than one is listed), the hook, the object and attribute it runs
	/// (<c>*</c> for an <c>/extend</c> naming none) and how an inline hook runs.
	/// </summary>
	private static ImmutableArray<TableColumn> HookColumns(bool withCommand) =>
	[
		.. withCommand ? [new TableColumn(MarkupText.Plain("Command")) { Min = 12 }] : ImmutableArray<TableColumn>.Empty,
		new(MarkupText.Plain("Hook")) { Wrap = false },
		new(MarkupText.Plain("Object")) { Wrap = false },
		new(MarkupText.Plain("Attribute")) { Min = 10 },
		new(MarkupText.Plain("Options")) { Priority = 2 }
	];

	private async ValueTask NotifyHooksAsync(IMUSHCodeParser parser, AnySharpObject executor, MarkupText title,
		IReadOnlyList<(string Command, Dictionary<string, CommandHook> Hooks)> commands, bool withCommand)
	{
		var rows = commands.SelectMany(command => command.Hooks
			.OrderBy(pair => Array.IndexOf(HookListOrder, pair.Key) is var at and >= 0 ? at : HookListOrder.Length)
			.Select(pair => HookRow(command.Command, pair.Key, pair.Value, withCommand)));
		var table = ServerLayout.Listing(HookColumns(withCommand), rows);
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(title, table), 78, parser.HouseLook()), executor);
	}

	private static IEnumerable<string> HookRow(string command, string hookType, CommandHook hook, bool withCommand)
	{
		string[] options =
		[
			.. hook.Inline ? ["inline"] : Array.Empty<string>(),
			.. hook.NoBreak ? ["nobreak"] : Array.Empty<string>(),
			.. hook.Localize ? ["localize"] : Array.Empty<string>(),
			.. hook.ClearRegs ? ["clearregs"] : Array.Empty<string>()
		];
		var noObject = hook.TargetObject.Number < 0;
		return
		[
			.. withCommand ? [command] : Array.Empty<string>(),
			hookType.ToLowerInvariant(),
			noObject ? "*" : $"#{hook.TargetObject.Number}",
			noObject ? "" : hook.AttributeName,
			string.Join(" ", options)
		];
	}

	/// <summary>
	/// The eight things <c>@list</c> can list. PennMUSH spells each of them both ways — as a switch
	/// (<c>cmd_list</c>) and as an argument (<c>do_list</c>), both in src/cmds.c — so SharpMUSH does too.
	/// </summary>
	private enum ListKind
	{
		Motd,
		Functions,
		Commands,
		Attribs,
		Locks,
		Flags,
		Powers,
		Allocations
	}

	/// <summary>
	/// Resolves <c>@list &lt;type&gt;</c>'s argument the way PennMUSH's <c>do_list</c> (src/cmds.c) does:
	/// in that order, and with that mix of prefix and exact matching. "commands", "functions", "powers",
	/// "locks" and "allocations" accept any non-empty prefix (<c>string_prefixe</c>); "motd", "attribs"
	/// and "flags" must be spelled in full (<c>strcasecmp</c>).
	/// </summary>
	/// <remarks>
	/// The order is load-bearing, not incidental: "f" reaches <c>functions</c> by prefix before it can
	/// reach the exact-match-only <c>flags</c>, exactly as it does in PennMUSH.
	/// </remarks>
	private ListKind? ResolveListKind(string argument)
	{
		var arg = argument.Trim();
		if (arg.Length == 0) return null;

		bool Prefix(string full) => full.StartsWith(arg, StringComparison.OrdinalIgnoreCase);
		bool Exact(string full) => full.Equals(arg, StringComparison.OrdinalIgnoreCase);

		if (Prefix("commands")) return ListKind.Commands;
		if (Prefix("functions")) return ListKind.Functions;
		if (Exact("motd")) return ListKind.Motd;
		if (Exact("attribs")) return ListKind.Attribs;
		if (Exact("flags")) return ListKind.Flags;
		if (Prefix("powers")) return ListKind.Powers;
		if (Prefix("locks")) return ListKind.Locks;
		if (Prefix("allocations")) return ListKind.Allocations;

		return null;
	}

	[SharpCommand(Name = "@LIST",
		Switches =
		[
			"LOWERCASE", "MOTD", "LOCKS", "FLAGS", "FUNCTIONS", "POWERS", "COMMANDS", "ATTRIBS", "ALLOCATIONS", "ALL",
			"BUILTIN", "LOCAL"
		], Behavior = CB.Default, MinArgs = 0, MaxArgs = 1, ParameterNames = ["type"])]
	public async ValueTask<Option<CallState>> List(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var switches = parser.CurrentState.Switches;
		var useLowercase = switches.Contains("LOWERCASE");

		// PennMUSH's cmd_list consults the switches first and only falls through to do_list — which reads
		// the same eight names off the argument — when none of them is set. A switch therefore still wins
		// over a contradicting argument, and `@list/lowercase commands` keeps working.
		var kind =
			switches.Contains("MOTD") ? ListKind.Motd
			: switches.Contains("FUNCTIONS") ? ListKind.Functions
			: switches.Contains("COMMANDS") ? ListKind.Commands
			: switches.Contains("ATTRIBS") ? ListKind.Attribs
			: switches.Contains("LOCKS") ? ListKind.Locks
			: switches.Contains("FLAGS") ? ListKind.Flags
			: switches.Contains("POWERS") ? ListKind.Powers
			: switches.Contains("ALLOCATIONS") ? ListKind.Allocations
			: ResolveListKind(parser.CurrentState.ArgumentList.TryGet(0, out var typeArg)
				? typeArg.Message.ToPlainText()
				: string.Empty);

		var builtinOnly = switches.Contains("BUILTIN") && !switches.Contains("LOCAL");
		var localOnly = switches.Contains("LOCAL") && !switches.Contains("BUILTIN");

		return kind switch
		{
			null => await ListNotUnderstoodAsync(executor),
			ListKind.Motd => await ListMotdAsync(executor),
			ListKind.Flags => await ListFlagsAsync(executor, "Flags", await Mediator.CreateStream(new GetAllObjectFlagsQuery())
				.Select(f => (f.Name, f.Symbol, f.SetPermissions, f.Disabled)).ToArrayAsync(), useLowercase),
			ListKind.Powers => await ListFlagsAsync(executor, "Powers", await Mediator.CreateStream(new GetPowersQuery())
				.Select(p => (p.Name, p.Symbol, p.SetPermissions, p.Disabled)).ToArrayAsync(), useLowercase),
			ListKind.Locks => await ListNamesAsync(executor, useLowercase ? "Lock Types:" : "LOCK TYPES:",
				Enum.GetNames<LockType>().OrderBy(x => x).Select(lockType => useLowercase ? lockType.ToLower() : lockType.ToUpper())),
			ListKind.Attribs => await ListNamesAsync(executor, useLowercase ? "Standard Attributes:" : "STANDARD ATTRIBUTES:",
				await Mediator.CreateStream(new GetAllAttributeEntriesQuery()).OrderBy(x => x.Name)
					.Select(attr => useLowercase ? attr.Name.ToLower() : attr.Name).ToArrayAsync()),
			ListKind.Commands => await ListNamesAsync(executor, useLowercase ? "Commands:" : "COMMANDS:",
				DefinitionNames(CommandLibrary.Select(kvp => (kvp.Value.LibraryInformation.Attribute.Name, kvp.Value.IsSystem)), builtinOnly, localOnly, useLowercase)),
			ListKind.Functions => await ListNamesAsync(executor, useLowercase ? "Functions:" : "FUNCTIONS:",
				DefinitionNames(FunctionLibrary.Select(kvp => (kvp.Value.LibraryInformation.Attribute.Name, kvp.Value.IsSystem)), builtinOnly, localOnly, useLowercase)),
			ListKind.Allocations => await ListAllocationsAsync(executor),
			// Unreachable: every ListKind has an arm above, and a null kind has its own.
			_ => throw new UnreachableException($"@list has no branch for {kind}.")
		};
	}

	private async ValueTask<Option<CallState>> ListNotUnderstoodAsync(AnySharpObject executor)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ListNotUnderstood), executor);
		return CallState.Empty;
	}

	private async ValueTask<Option<CallState>> ListMotdAsync(AnySharpObject executor)
	{
		await NotifyService.Notify(executor, "Current Message of the Day settings:", executor);
		await NotifyService.Notify(executor, $"  Messages come from: {await MessageSourceDescriptionAsync()}", executor);
		return CallState.Empty;
	}

	/// <summary>
	/// PennMUSH's do_list_flags (src/flags.c): one "Flags: NAME (c), NAME, ..." line from
	/// list_all_flags, whose /lowercase folds the list but not its label.
	/// </summary>
	private async ValueTask<Option<CallState>> ListFlagsAsync(AnySharpObject executor, string label,
		(string Name, string Symbol, string[] SetPermissions, bool Disabled)[] entries, bool useLowercase)
	{
		var list = FlagListHelpers.Format(entries, executor.IsGod(), await executor.IsPriv());
		await NotifyService.Notify(executor, $"{label}: {(useLowercase ? list.ToLowerInvariant() : list)}", executor);
		return CallState.Empty;
	}

	/// <summary>A header line, then each name on its own indented line.</summary>
	private async ValueTask<Option<CallState>> ListNamesAsync(AnySharpObject executor, string header, IEnumerable<string> names)
	{
		var output = new System.Text.StringBuilder();
		output.AppendLine(header);
		foreach (var name in names)
		{
			output.AppendLine($"  {name}");
		}

		await NotifyService.Notify(executor, output.ToString().TrimEnd(), executor);
		return CallState.Empty;
	}

	/// <summary>
	/// The distinct names of a command or function table, sorted: only the built-in ones with /builtin,
	/// only the local ones with /local, and all of them with both or neither.
	/// </summary>
	private static IEnumerable<string> DefinitionNames(IEnumerable<(string Name, bool IsSystem)> definitions,
		bool builtinOnly, bool localOnly, bool useLowercase)
		=> definitions
			.Where(definition => !builtinOnly || definition.IsSystem)
			.Where(definition => !localOnly || !definition.IsSystem)
			.Select(definition => definition.Name)
			.Distinct()
			.OrderBy(x => x)
			.Select(name => useLowercase ? name.ToLower() : name);

	private async ValueTask<Option<CallState>> ListAllocationsAsync(AnySharpObject executor)
	{
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.GameWizard)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		var output = new System.Text.StringBuilder();
		output.AppendLine("Memory Allocations:");
		output.AppendLine($"  Total Memory: {GC.GetTotalMemory(false):N0} bytes");
		output.AppendLine($"  GC Gen 0 Collections: {GC.CollectionCount(0)}");
		output.AppendLine($"  GC Gen 1 Collections: {GC.CollectionCount(1)}");
		output.AppendLine($"  GC Gen 2 Collections: {GC.CollectionCount(2)}");

		await NotifyService.Notify(executor, output.ToString().TrimEnd(), executor);
		return CallState.Empty;
	}
}
