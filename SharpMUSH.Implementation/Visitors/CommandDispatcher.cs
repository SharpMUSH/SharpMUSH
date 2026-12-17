using SharpMUSH.Library.Authorization;
using Antlr4.Runtime.Misc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Commands.ChannelCommand;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Softcode;
using System.Text.RegularExpressions;
using static SharpMUSHParser;

namespace SharpMUSH.Implementation.Visitors;

/// <summary>
/// Decides what a command is — PennMUSH's <c>process_command</c> and <c>command_parse</c> ladder:
/// the halted-executor gate, <c>SOCKET</c> commands, speech tokens, chat aliases, single-token
/// commands, exits, built-ins by prefix, standard attributes, <c>$</c>-commands scope by scope, and
/// finally <c>HUH_COMMAND</c> — and hands it to <see cref="CommandInvocationPipeline"/> to run.
/// </summary>
/// <remarks>Stateless: one instance serves every evaluation of a parser.</remarks>
internal sealed partial class CommandDispatcher(EvaluationServices services)
{
	/// <summary>
	/// Evaluates the command, with the parser info given.
	/// </summary>
	/// <remarks>
	/// Call State is expected to be empty on return.
	/// But if one wanted to implement a @pipe command that can pass a result from say, a @dig command, 
	/// there would be a need for some way of passing on secondary data.
	/// </remarks>
	/// <param name="visitor">The visitor walking the command: its parser, options and logger.</param>
	/// <param name="src">Original string</param>
	/// <param name="context">Command Context</param>
	/// <returns>An empty Call State</returns>
	public async ValueTask<Option<CallState>> DispatchAsync(SharpMUSHParserVisitor visitor, MString src,
		ICommandContext context)
	{
		// Every command leaves a %>. A built-in records its own as its CommandOutput declares; anything that
		// recorded nothing — a command with no output, a $-command, a refusal before the command ran —
		// leaves the #-1 error it failed with, or nothing.
		var commandText = visitor.Parser.CurrentState.CommandText;
		var outputVersion = commandText?.OutputVersion;
		// The attribute names the command reads and writes are the dialect's (SoftcodeDialectScope).
		Option<CallState> result;
		using (SoftcodeDialectScope.Enter(SoftcodeDialects.InForce(visitor.Parser.CurrentState.CurrentEvaluation,
			visitor.Configuration.CurrentValue.Compatibility.Dialect)))
		{
			result = await DispatchCommandAsync(visitor, src, context);
		}

		if (commandText is not null && commandText.OutputVersion == outputVersion)
		{
			commandText.SetOutput(result is CallState { Message: { } message } && message.ToPlainText().StartsWith("#-1", StringComparison.Ordinal)
				? message
				: MarkupText.Empty);
		}

		return result;
	}

	/// <summary>
	/// PennMUSH's ladder, one rung per stage: the login screen, speech tokens, chat aliases,
	/// single-token commands, exits, built-ins and standard attributes, and then whatever the
	/// evaluated line matches — a <c>$</c>-command, a lock's failure message, or <c>HUH_COMMAND</c>.
	/// </summary>
	private async ValueTask<Option<CallState>> DispatchCommandAsync(SharpMUSHParserVisitor visitor, MString src,
		ICommandContext context)
	{
		var parser = visitor.Parser;

		// Hoisted out of the try so the catch can name the command that failed.
		string? command = null;

		try
		{
			var firstCommandMatch = context.evaluationString();
			command = CommandName(firstCommandMatch);
			if (command is null)
				return new None();

			var commandText = CommandSlice(src, firstCommandMatch);
			// A rewrite (`"hi` run as SAY) was counted when the typed line began.
			if (parser.CurrentState.CommandText?.Begin(commandText) is not true)
				RecordConnectionActivity(parser, command);

			if (await RefuseHaltedExecutor(parser)) return new None();

			if (TryFindSocketCommand(parser, command, out var socketCommand))
				return await services.Commands.SocketAsync(visitor, parser, src, context, command, socketCommand);

			// RhostMUSH's }: the command after it keeps its runs of spaces. It is logged as that command, so a
			// password in it is starred out.
			if (WithoutLeadingSpaces(commandText) is var keptText
				&& keptText.ToPlainText().StartsWith('}')
				&& SoftcodeDialects.InForce(parser.CurrentState.CurrentEvaluation, visitor.Configuration.CurrentValue.Compatibility.Dialect)
					== SoftcodeDialects.Rhost)
				return await parser.With(state => state with { Flags = state.Flags | ParserStateFlags.KeepSpaces },
					keeping => RedispatchAsync(keeping, keptText.Substring(1, keptText.Length - 1)));

			await LogCommandAsync(visitor, commandText, command);

			if (parser.CurrentState.Executor is null && parser.CurrentState.Handle is long handle)
			{
				if (!await RepeatAccountMenu(handle))
				{
					await RepeatConnectScreen(handle);
				}

				return new None();
			}

			var tokenText = WithoutLeadingSpaces(commandText);

			// command.c:1168: a line that starts with a function runs WARN_ON_MISSING instead, unless
			// that command is disabled (the default, as PennMUSH's restrict.cnf has it).
			if (tokenText.ToPlainText().StartsWith('[') && parser.CommandLibrary.ContainsKey("WARN_ON_MISSING"))
				return await RedispatchAsync(parser, MarkupText.Concat(MarkupText.Plain("WARN_ON_MISSING "), tokenText));

			if (SpeechTokenCommand(tokenText, visitor.Configuration.CurrentValue.Command.SmartQuoteSay) is { } speechReplacer)
				return await RedispatchSpeechAsync(parser, speechReplacer, tokenText);

			if (await ForcePrefixCommand(parser, command, tokenText) is { } forced)
				return await RedispatchAsync(parser, forced);

			// command.c:1186: + always talks on a channel, and chat_token_alias as well as it.
			if (command.Length > 0 && (command[0] == '+' || command[0] == visitor.Configuration.CurrentValue.Chat.ChatTokenAlias))
			{
				switch (await MatchChatAliasAsync(parser, command[1..]))
				{
					case SharpChannel channel when !context.evaluationString().IsEmpty:
						return await services.Commands.ChannelAsync(parser, channel, context, src);
					case AmbiguousChatAlias:
						return new None();
				}
			}

			// PennMUSH command.c:1247 reads comsys aliases only while use_muxcomm is on.
			if (visitor.Configuration.CurrentValue.Chat.UseMuxComm
					&& await MatchComsysAliasAsync(parser, tokenText.ToPlainText()) is ComsysAlias comsysAlias)
			{
				return await ComsysAliasAsync(parser, comsysAlias, context, src);
			}

			// A one-character command added with @command/add is a token: `.wild hello` runs `. wild hello`.
			if (AddedTokenCommand(parser, command) is { } addedToken)
				return await RedispatchAsync(parser, MarkupText.Concat(MarkupText.Plain(addedToken + " "), tokenText.Substring(1)));

			if (TryFindSingleTokenCommand(parser, command, out var singleTokenCommand))
				return await services.Commands.SingleTokenAsync(visitor, parser, src, context, command, tokenText,
					singleTokenCommand);

			var executorObject = await parser.CurrentState.KnownExecutorObject(services.Mediator);
			// PennMUSH command_parse (command.c:1276) matches exits against the whole line, not its first word,
			// so an exit named `In Character` is taken by typing its name rather than read as `in`.
			var exitName = tokenText.ToPlainText().Trim();
			if (executorObject.IsContent && exitName.Length > 0)
			{
				var locate = await services.LocateService.Locate(
					parser,
					executorObject,
					executorObject,
					exitName,
					LocateFlags.ExitsInTheRoomOfLooker
					| LocateFlags.EnglishStyleMatching
					| LocateFlags.ExitsPreference
					| LocateFlags.OnlyMatchTypePreference);

				if (locate is AnySharpObject and SharpExit exit)
				{
					return await CommandInvocationPipeline.GoAsync(parser, exit, exitName);
				}
			}

			// Step 4: Check if we are setting an attribute: &... -- we're just treating this as a Single Token Command for now.
			// Who would rely on a room alias being & anyway?
			// Step 5: an @-command the dialect in force names an attribute by sets it (TinyMUX's @kill sets DEATH),
			// before the name is read as an abbreviation; a command spelled that way still comes first.
			if (context.evaluationString() != null && IsDialectAttributeCommand(parser, command)
					&& await services.StandardAttributes.TryRunAsync(parser, src, context, command) is { } dialectAttribute
					&& dialectAttribute.IsSome())
			{
				return dialectAttribute;
			}

			// Step 5: Check @COMMAND in command library
			var builtIn = FindBuiltIn(parser, command, visitor.Configuration.CurrentValue.Compatibility.Dialect);
			if (builtIn.Definition is CommandDefinition definition)
			{
				return await services.Commands.InternalAsync(visitor, parser, src, context, builtIn.RootCommand,
					DialectSwitches(definition, builtIn.RootCommand, builtIn.Switches), definition, evaluated => DispatchUnmatchedAsync(visitor, src, commandText, executorObject, evaluated));
			}

			// Step 6: Check @attribute setting
			// Standard attributes (e.g., DESCRIBE) can be set using @attrname object=value syntax
			// This supports prefix matching when the attribute has the "prefixmatch" flag
			if (builtIn.SetsAttribute && builtIn.RootCommand.StartsWith('@') && context.evaluationString() != null)
			{
				var attrCommandResult = await services.StandardAttributes.TryRunAsync(parser, src, context, builtIn.RootCommand);
				if (attrCommandResult.IsSome())
				{
					return attrCommandResult;
				}
			}

			return await DispatchUnmatchedAsync(visitor, src, commandText, executorObject);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			// A command that throws used to be logged server-side and then swallowed to
			// CallState.Empty, which is indistinguishable to the player from a command that simply
			// had nothing to say. Surface it instead, following FunctionInvocationPipeline's precedent.
			var correlationId = ExceptionReport.NewCorrelationId();
			visitor.Logger.LogError(ex, "{Method} threw for command {Command} (correlation {CorrelationId})",
				"EvaluateCommands", command ?? "(unknown)", correlationId);

			return await ReportCommandException(parser, visitor.Logger, ex, command, correlationId);
		}
	}

	/// <summary>
	/// The command's first word, or <see langword="null"/> when there is none: no evaluation string, or
	/// a command body that began with only whitespace.
	/// </summary>
	private static string? CommandName(IEvaluationStringContext? firstCommandMatch)
	{
		if (firstCommandMatch is not { SourceInterval.Length: > 0 })
			return null;

		// The source text over the command's span, the slice CommandSlice takes. GetText() rebuilt it from
		// the parse tree, a new string at every level, so a long nested line paid for its whole text
		// several times over to name its first word.
		var command = firstCommandMatch.Start.InputStream
			.GetText(Interval.Of(firstCommandMatch.Start.StartIndex, firstCommandMatch.Stop.StopIndex))
			.TrimStart();

		var spaceIndex = command.AsSpan().IndexOf(' ');
		if (spaceIndex != -1)
		{
			command = command[..spaceIndex];
		}

		return command.Length == 0 ? null : command;
	}

	/// <summary>
	/// Per-command, markup-preserving slice of this command out of the (possibly whole-list) src.
	/// In a ';' command-list, src is the entire list (e.g. "alpha;beta"); each command is addressed
	/// by its evaluationString span. Built-in commands already re-slice src this exact way in
	/// CommandArgumentSplitter.SplitAsync; $command matching must use the same slice (commandText) rather than the whole
	/// src, otherwise a $command in a list is matched against the entire list and its ^...$ pattern
	/// never matches. This is the same arithmetic as SplitAsync's realSubtext.
	/// </summary>
	private static MString CommandSlice(MString src, IEvaluationStringContext firstCommandMatch)
		=> src.Substring(firstCommandMatch.Start.StartIndex, firstCommandMatch.Stop.StopIndex - firstCommandMatch.Start.StartIndex + 1);

	/// <summary>
	/// An unknown command at the account menu shows that menu again. The menu lives with the account's socket
	/// commands on the <see cref="Commands.Commands"/> singleton, which is what the command library resolves to.
	/// </summary>
	private async ValueTask<bool> RepeatAccountMenu(long handle)
		=> services.Provider.GetService<ILibraryProvider<CommandDefinition>>() is Commands.Commands commands
			&& await commands.RepeatAccountMenuAsync(handle);

	/// <summary>
	/// An unknown command at the login prompt shows the connect screen again, which lists the ones that work.
	/// PennMUSH check_connect ends the same way (<c>src/bsd.c</c>, "invalid command, just repeat login screen").
	/// </summary>
	private async ValueTask RepeatConnectScreen(long handle)
	{
		if (services.GameMessages is { } messages && await messages.RenderAsync(GameMessage.Connect, handle) is MString screen)
		{
			await services.NotifyService.Notify(handle, screen);
			return;
		}

		await services.NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.NoSuchCommandAtLogin));
	}

	/// <summary>
	/// PennMUSH's <c>LT_CMD</c> line (<c>src/game.c:1232</c>, <c>src/log.c:547</c>): every command when
	/// <c>log_commands</c> is on, and always a SUSPECT executor's, unless the executor is NO_LOG.
	/// Socket commands are not logged, as in Penn. Passwords are starred out first.
	/// </summary>
	private async ValueTask LogCommandAsync(SharpMUSHParserVisitor visitor, MString commandText, string command)
	{
		var parser = visitor.Parser;
		if (await parser.CurrentState.ExecutorObject(services.Mediator) is not AnySharpObject executor)
			return;

		var suspect = await executor.HasFlag("SUSPECT");
		if (!(visitor.Configuration.CurrentValue.Log.LogCommands || suspect) || await executor.HasFlag("NO_LOG"))
			return;

		// Resolve the built-in name using dispatch's lookup rules, including abbreviations and aliases.
		var dialect = visitor.Configuration.CurrentValue.Compatibility.Dialect;
		var resolvedCommand = FindBuiltIn(parser, command, dialect).Definition?.Attribute?.Name;
		if (resolvedCommand is null)
		{
			// Dispatch splits on literal spaces. For logging only, also recognize a password command
			// followed by a tab or newline so a malformed attempt cannot expose its arguments.
			var tokenEnd = 0;
			while (tokenEnd < command.Length && !char.IsWhiteSpace(command[tokenEnd])) tokenEnd++;
			if (tokenEnd < command.Length)
				resolvedCommand = FindBuiltIn(parser, command[..tokenEnd], dialect).Definition?.Attribute?.Name;
		}
		var location = (await executor.Where()).Object();
		using (visitor.Logger.BeginScope(new Dictionary<string, string> { ["Category"] = "Command" }))
		{
			visitor.Logger.LogInformation("CMD: {Suspect} {Executor} in {Location}: {Command}",
				suspect ? "SUSPECT" : "", Unparse(executor.Object()), Unparse(location),
				RedactCommandForLogging(commandText.ToPlainText(), resolvedCommand));
		}
	}

	private static string Unparse(SharpObject obj) => $"{obj.Name}(#{obj.DBRef.Number})";

	/// <summary>
	/// PennMUSH's <c>passwd_filter</c> (<c>src/game.c:1053</c>): <c>@password old=new</c> keeps the
	/// command and stars out both passwords; <c>@newpassword</c> and <c>@pcreate</c> star out what
	/// follows the <c>=</c>. The resolved name covers every accepted abbreviation and alias without
	/// changing the typed name or leading whitespace. Without an equals sign, all argument text is
	/// masked because a malformed command can still contain a password. The regex fallback retains
	/// redaction for unrecognized or disabled password-command spellings that were already filtered.
	/// </summary>
	internal static string RedactCommandForLogging(string command, string? resolvedCommand = null)
	{
		var changesOwnPassword = string.Equals(resolvedCommand, "@PASSWORD", StringComparison.OrdinalIgnoreCase);
		if (changesOwnPassword
			|| string.Equals(resolvedCommand, "@NEWPASSWORD", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(resolvedCommand, "@PCREATE", StringComparison.OrdinalIgnoreCase))
		{
			var equals = command.IndexOf('=');
			var leftEnd = equals < 0 ? command.Length : equals;
			var right = equals < 0 ? "" : new string('*', command.Length - equals - 1);
			if (equals >= 0 && !changesOwnPassword) return $"{command[..(equals + 1)]}{right}";

			var argumentStart = 0;
			while (argumentStart < leftEnd && char.IsWhiteSpace(command[argumentStart])) argumentStart++;
			while (argumentStart < leftEnd && !char.IsWhiteSpace(command[argumentStart])) argumentStart++;
			// Keep the first separator; all remaining argument text is secret, including extra spaces.
			// No-space forms such as @pas=new have an empty left side and start at the '=' itself.
			if (argumentStart < leftEnd) argumentStart++;
			var left = $"{command[..argumentStart]}{new string('*', leftEnd - argumentStart)}";
			return equals < 0 ? left : $"{left}={right}";
		}

		var password = PasswordCommand().Match(command);
		if (password.Success)
			return $"{password.Groups[1].Value} {new string('*', password.Groups[2].Length)}={new string('*', password.Groups[3].Length)}";

		var newPassword = NewPasswordCommand().Match(command);
		if (newPassword.Success)
			return $"{newPassword.Groups[1].Value}={new string('*', newPassword.Groups[2].Length)}";

		var unfinished = UnfinishedPasswordCommand().Match(command);
		return unfinished.Success
			? $"{unfinished.Groups[1].Value}{new string('*', unfinished.Groups[2].Length)}"
			: command;
	}

	[GeneratedRegex(@"^(\s*@(?:pass|newp|pcreate)\S*\s)(.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex UnfinishedPasswordCommand();

	[GeneratedRegex(@"^(\s*@pass.*?)\s([^=]*)=(.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex PasswordCommand();

	[GeneratedRegex(@"^(\s*@(?:newp|pcreate)[^=]*)=(.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
	private static partial Regex NewPasswordCommand();

	/// <summary>
	/// Stamps the connection's last signal and command count for a line typed at it, as PennMUSH counts
	/// <c>cmds</c>; the commands that line runs (a <c>$</c>-command's body) are not typed, and <c>IDLE</c>
	/// counts as neither. Each stamp is a write to the shared connection state.
	/// </summary>
	private void RecordConnectionActivity(IMUSHCodeParser parser, string command)
	{
		if (parser.CurrentState.Handle is null || command == "IDLE"
			|| !parser.CurrentState.Flags.HasFlag(ParserStateFlags.DirectInput))
			return;

		services.ConnectionService.Update(parser.CurrentState.Handle.Value, "LastConnectionSignal",
			DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString());
		services.ConnectionService.IncrementMetadata(parser.CurrentState.Handle.Value, "CommandCount");
	}

	/// <summary>
	/// The <c>SOCKET</c> command a connection's line names: an exact name at any time, and while the
	/// connection has not logged in, an unambiguous prefix or the connect screen's <c>DOING</c> and
	/// <c>SESSION</c>.
	/// </summary>
	private static bool TryFindSocketCommand(IMUSHCodeParser parser, string command, out CommandDefinition definition)
	{
		definition = default;
		if (parser.CurrentState.Handle is null)
			return false;

		// The library is keyed case-insensitively, so an exact-name match is one lookup. Scanning
		// every registered command for it - twice, here and for the single-token check below - was
		// a sixth of all bytes a plain `think` allocated.
		if (parser.CommandLibrary.TryGetValue(command, out var socketCandidate)
				&& socketCandidate.IsSystem
				&& socketCandidate.LibraryInformation.Attribute.Behavior.HasFlag(CommandBehavior.SOCKET))
		{
			definition = socketCandidate.LibraryInformation;
			return true;
		}

		return parser.CurrentState.Executor is null
			&& (TryFindLoginPrefix(parser, command, out definition) || TryFindLoginListing(parser, command, out definition));
	}

	/// <summary>
	/// PennMUSH-style unambiguous prefix abbreviation for pre-login SOCKET commands
	/// (e.g. "con"/"co"/"conn" -> CONNECT). Only kicks in when there was no exact match
	/// above, and only while the connection has not logged in yet. If the typed token is
	/// a prefix of more than one system SOCKET command name, it's ambiguous and we fall
	/// through to the same "no such command" handling as an unknown command.
	/// </summary>
	private static bool TryFindLoginPrefix(IMUSHCodeParser parser, string command, out CommandDefinition definition)
	{
		var socketPrefixMatches = parser.CommandLibrary.Where(x
			=> x.Value.IsSystem
				 && x.Value.LibraryInformation.Attribute.Behavior.HasFlag(CommandBehavior.SOCKET)
				 && x.Key.StartsWith(command, StringComparison.CurrentCultureIgnoreCase)).ToList();

		definition = socketPrefixMatches.Count == 1 ? socketPrefixMatches[0].Value.LibraryInformation : default;
		return socketPrefixMatches.Count == 1;
	}

	/// <summary>
	/// PennMUSH src/bsd.c do_command(): at the connect screen WHO, DOING and SESSION are the same
	/// command — all three fall into dump_users(). They diverge only once a player is connected,
	/// where DOING and SESSION are ordinary in-game commands with their own output. WHO already
	/// carries CommandBehavior.SOCKET and answers anonymously, so the login-screen forms of the
	/// other two are routed to it rather than duplicated. DOING and SESSION deliberately keep
	/// CB.Default: giving them the SOCKET flag would drop them out of the in-game abbreviation
	/// trie, so "doin" would stop working for a logged-in player.
	/// PennMUSH matches these with strncmp, not equality, so "DOINGfoo" is DOING with a listing
	/// filter of "foo" rather than an unknown command.
	/// </summary>
	private static bool TryFindLoginListing(IMUSHCodeParser parser, string command, out CommandDefinition definition)
	{
		definition = default;
		if ((command.StartsWith("DOING", StringComparison.OrdinalIgnoreCase)
					|| command.StartsWith("SESSION", StringComparison.OrdinalIgnoreCase))
				&& parser.CommandLibrary.TryGetValue("WHO", out var who)
				&& who.IsSystem)
		{
			definition = who.LibraryInformation;
			return true;
		}

		return false;
	}

	/// <summary>
	/// command_parse runs `while (*p == ' ') p++` before its speech-token switch, so the token still
	/// counts when the player typed spaces in front of it: `  "hello` is a SAY. commandText is the raw
	/// slice and still carries those spaces (the command name was TrimStart()ed, commandText was
	/// not), so the token test and the re-dispatched remainder both work off this one value, and the
	/// slice can never be taken from a different offset than the test.
	/// </summary>
	private static MString WithoutLeadingSpaces(MString commandText)
	{
		var tokenStart = CommandArgumentSplitter.SkipSpaces(commandText, 0);
		return tokenStart > 0
			? commandText.Substring(tokenStart, commandText.Length - tokenStart)
			: commandText;
	}

	/// <summary>
	/// PennMUSH src/command.c command_parse(): before any command-table lookup, a leading
	/// SAY_TOKEN ("), POSE_TOKEN (:), SEMI_POSE_TOKEN (;) or EMIT_TOKEN (\) is replaced by the
	/// corresponding command name and the token character is skipped. Two details of that
	/// branch matter and are reproduced here:
	///   * ';' followed by a space means POSE, not SEMIPOSE (`; waves` -> `One waves`).
	///   * `parse_switches = 0` for every replacer, so `"/noeval x` says "/noeval x" rather
	///     than invoking SAY with a NOEVAL switch.
	/// Re-dispatching the rewritten line (rather than calling the command directly) keeps the
	/// token forms on exactly the same path as the spelled-out commands, including @hook.
	/// </summary>
	private static ValueTask<Option<CallState>> RedispatchSpeechAsync(IMUSHCodeParser parser,
		string speechReplacer, MString tokenText)
		=> RedispatchAsync(parser, MarkupText.Concat(MarkupText.Plain(speechReplacer + " "), tokenText.Substring(1)));

	/// <summary>
	/// PennMUSH's <c>NUMBER_TOKEN</c> (<c>command.c</c>, <c>parse_force</c> in <c>wiz.c</c>): a line run by a player or
	/// thing whose first word is <c>#</c> and digits, with a command after it, is <c>@force</c> of that object, the
	/// command evaluated once, by the object forced. The line to run instead, or <see langword="null"/>.
	/// </summary>
	private async ValueTask<MString?> ForcePrefixCommand(IMUSHCodeParser parser, string command, MString tokenText)
	{
		if (command.Length < 2 || command[0] != '#' || command.AsSpan(1).IndexOfAnyExceptInRange('0', '9') >= 0)
			return null;

		var start = CommandArgumentSplitter.SkipSpaces(tokenText, command.Length);
		return start < tokenText.Length
			&& await parser.CurrentState.KnownExecutorObject(services.Mediator) is { IsPlayer: true } or { IsThing: true }
				? MarkupText.Concat(MarkupText.Plain($"@force/noeval {command}="), tokenText.Substring(start, tokenText.Length - start))
				: null;
	}

	/// <summary>
	/// Runs <paramref name="line"/> in place of the typed one. PennMUSH swaps the command name without
	/// touching cmd_raw: %c stays what was typed (`"hi`, or the `[...]` WARN_ON_MISSING was run for).
	/// </summary>
	private static async ValueTask<Option<CallState>> RedispatchAsync(IMUSHCodeParser parser, MString line)
	{
		var typed = parser.CurrentState.CommandText;
		typed?.KeepRawThroughRedispatch();
		try
		{
			var result = await parser.CommandParse(line);
			return result.HadErrors ? result : CallState.Empty;
		}
		finally
		{
			typed?.EndRedispatch();
		}
	}

	/// <summary>A chat alias that named more than one channel; the player has been told which.</summary>
	private readonly record struct AmbiguousChatAlias;

	/// <summary>What a chat alias (<c>+pub</c>) names: one channel, nothing, or several.</summary>
	private union ChatAliasMatch(SharpChannel, NotFound, AmbiguousChatAlias);

	/// <summary>
	/// The channel <paramref name="check"/> names: the one exact match, else the one prefix match. More
	/// than one of either is ambiguous, and the connection is told so.
	/// </summary>
	private async ValueTask<ChatAliasMatch> MatchChatAliasAsync(IMUSHCodeParser parser, string check)
	{
		var channels = services.Mediator.CreateStream(new GetChannelListQuery());

		var exactMatches = new List<SharpChannel>();
		var partialMatches = new List<SharpChannel>();

		await foreach (var ch in channels)
		{
			var channelName = ch.Name.ToPlainText();
			if (channelName.Equals(check, StringComparison.CurrentCultureIgnoreCase))
			{
				exactMatches.Add(ch);
			}
			else if (channelName.StartsWith(check, StringComparison.CurrentCultureIgnoreCase))
			{
				partialMatches.Add(ch);
			}
		}

		switch (exactMatches.Count, partialMatches.Count)
		{
			case (1, _):
				return exactMatches[0];
			case (0, 1):
				return partialMatches[0];
			case ( > 1, _):
				await NotifyHandle(parser, nameof(ErrorMessages.Notifications.AmbiguousChannelNameFormat), check);
				return new AmbiguousChatAlias();
			case (_, > 1):
				await NotifyHandle(parser, nameof(ErrorMessages.Notifications.AmbiguousChannelNameMatchesFormat), check,
					string.Join(", ", partialMatches.Select(c => c.Name.ToPlainText())));
				return new AmbiguousChatAlias();
			default:
				return new NotFound();
		}
	}

	/// <summary>A comsys alias the executor holds (<c>pub</c> in <c>pub Hello</c>), and what follows it.</summary>
	private readonly record struct ComsysAlias(SharpChannel Channel, string Message);

	private union ComsysAliasMatch(ComsysAlias, NotFound);

	/// <summary>
	/// PennMUSH's <c>parse_chat_alias</c> (extchat.c): the first word names a <c>CHANALIAS`&lt;word&gt;</c>
	/// attribute on the executor itself, something follows it, and the attribute names a channel the executor
	/// is on, by its full name. Anything else is not an alias, and the line carries on down the ladder.
	/// </summary>
	private async ValueTask<ComsysAliasMatch> MatchComsysAliasAsync(IMUSHCodeParser parser, string line)
	{
		var space = line.IndexOf(' ');
		var message = space < 0 ? string.Empty : line[(space + 1)..].TrimStart(' ');
		if (space <= 0 || message.Length == 0)
			return new NotFound();

		var executor = await parser.CurrentState.KnownExecutorObject(services.Mediator);
		if (await services.AttributeService.GetAttributeAsync(executor, executor, $"CHANALIAS`{line[..space].ToUpperInvariant()}",
					IAttributeService.AttributeMode.Read, parent: false) is not SharpAttribute[] { Length: > 0 } attribute)
			return new NotFound();

		var channelName = attribute[^1].Value.ToPlainText();
		return await services.Mediator.Send(new GetChannelQuery(channelName)) is { } channel
					 && channel.Name.ToPlainText().Equals(channelName, StringComparison.OrdinalIgnoreCase)
					 && await ChannelHelper.IsMemberOfChannel(services.Mediator, executor, channel)
			? new ComsysAlias(channel, message)
			: new NotFound();
	}

	/// <summary>
	/// Runs a comsys alias: <c>on</c>, <c>off</c> and <c>who</c> are <c>@channel/ungag</c>, <c>/gag</c> and
	/// <c>/who</c> on its channel, as in PennMUSH, and anything else is said on it.
	/// </summary>
	private ValueTask<Option<CallState>> ComsysAliasAsync(IMUSHCodeParser parser, ComsysAlias alias,
		ICommandContext context, MString src)
	{
		var channelName = alias.Channel.Name.ToPlainText();
		return alias.Message.TrimEnd().ToLowerInvariant() switch
		{
			"on" => RedispatchAsync(parser, MarkupText.Plain($"@channel/ungag {channelName}")),
			"off" => RedispatchAsync(parser, MarkupText.Plain($"@channel/gag {channelName}")),
			"who" => RedispatchAsync(parser, MarkupText.Plain($"@channel/who {channelName}")),
			_ => new ValueTask<Option<CallState>>(services.Commands.ChannelAsync(parser, alias.Channel, context, src))
		};
	}

	private async ValueTask NotifyHandle(IMUSHCodeParser parser, string key, params object[] args)
	{
		if (parser.CurrentState.Handle is not null)
		{
			await services.NotifyService.NotifyLocalized(parser.CurrentState.Handle.Value, key, args);
		}
	}

	/// <summary>
	/// The one-character command added with <c>@command/add</c> that the line's first character names, when something
	/// is glued to it; <see langword="null"/> otherwise. A one-character alias of a longer command (<c>l</c> for
	/// <c>LOOK</c>) is not a token, and built-in tokens are single-token commands, not rewritten.
	/// </summary>
	private static string? AddedTokenCommand(IMUSHCodeParser parser, string command)
	{
		if (command.Length < 2) return null;
		return parser.CommandLibrary.TryGetAlternateValue(command.AsSpan(0, 1), out var candidate)
			&& candidate.LibraryInformation.Attribute is { Name.Length: 1 } attribute
			&& !attribute.Behavior.HasFlag(CommandBehavior.SingleToken)
				? command[..1]
				: null;
	}

	/// <summary>A single-token command (<c>&amp;</c>, <c>]</c>, ...) the line's first character names.</summary>
	private static bool TryFindSingleTokenCommand(IMUSHCodeParser parser, string command, out CommandDefinition definition)
	{
		var found = parser.CommandLibrary.TryGetAlternateValue(command.AsSpan(0, 1), out var singleTokenCandidate)
			&& singleTokenCandidate.IsSystem
			&& singleTokenCandidate.LibraryInformation.Attribute.Behavior.HasFlag(CommandBehavior.SingleToken);
		definition = found ? singleTokenCandidate.LibraryInformation : default;
		return found;
	}

	/// <summary>
	/// The command name split into its root and switches, and the built-in the root abbreviates, when
	/// there is one. <paramref name="SetsAttribute"/> is false for a name that may not fall back to setting
	/// an attribute of that name.
	/// </summary>
	private readonly record struct BuiltInLookup(string RootCommand, string[] Switches, CommandDefinition? Definition,
		bool SetsAttribute = true);

	/// <summary>
	/// The full name of the built-in <paramref name="name"/> reaches when typed, a speech token (<c>"</c>, <c>:</c>,
	/// <c>;</c>, <c>\</c>) included; <see langword="null"/> when it reaches none.
	/// </summary>
	internal static string? BuiltInNameFor(IMUSHCodeParser parser, string name, string? gameDialect)
		=> name.Length == 1 && SpeechTokenCommand(MarkupText.Plain(name), smartQuoteSay: false) is { } token
			? token
			: FindBuiltIn(parser, name, gameDialect).Definition?.Attribute?.Name;

	/// <summary>
	/// The built-in <paramref name="command"/> names: one spelled that way, else the one the dialect in force
	/// means by it (<see cref="SoftcodeDialects"/>), else the one it abbreviates. A command the dialect has and
	/// SharpMUSH lacks names none, and sets no attribute.
	/// </summary>
	private static BuiltInLookup FindBuiltIn(IMUSHCodeParser parser, string command, string? gameDialect)
	{
		// Use CommandTrie for efficient prefix matching instead of LINQ
		var slashIndex = command.AsSpan().IndexOf('/');
		var rootCommand =
			command[..(slashIndex > -1 ? slashIndex : command.Length)];
		var switches = slashIndex > -1
			? command[slashIndex..].Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			: [];

		var trie = CommandTrie.For(parser.CommandLibrary);
		if (trie.FindExact(rootCommand) is null
				&& DialectCommand(parser, trie, gameDialect, rootCommand, switches) is { } dialectCommand)
			return dialectCommand;

		var matchResult = rootCommand.Equals("HUH_COMMAND", StringComparison.CurrentCultureIgnoreCase)
			? null
			: trie.FindAbbreviation(rootCommand);

		// If no match found and rootCommand contains '=', try matching just the part before '='
		// This handles cases like "addcom=Public" where the command name and args have no space separator.
		if (matchResult == null)
		{
			var equalsIndex = rootCommand.IndexOf('=');
			if (equalsIndex > 0)
			{
				var commandPart = rootCommand[..equalsIndex];
				if (trie.FindExact(commandPart) is null
						&& DialectCommand(parser, trie, gameDialect, commandPart, switches) is { } dialectPart)
					return dialectPart;

				matchResult = trie.FindAbbreviation(commandPart);
				if (matchResult != null)
				{
					rootCommand = commandPart;
				}
			}
		}

		return matchResult?.Definition is { } definition
			? new BuiltInLookup(rootCommand, [.. definition.ImpliedSwitches, .. switches], definition)
			: new BuiltInLookup(rootCommand, switches, null);
	}

	/// <summary>
	/// <paramref name="switches"/> with each one the command lacks replaced by what it means in the dialect in force
	/// (<see cref="SoftcodeDialect.SwitchMeaning"/>): an alias's switches, which may be none, or the one switch a
	/// shortened name begins.
	/// </summary>
	private static string[] DialectSwitches(CommandDefinition definition, string typedCommand, string[] switches)
	{
		if (switches.Length == 0 || SoftcodeDialectScope.Current is not { } dialect)
			return switches;

		var known = definition.Attribute.Switches ?? [];
		return switches
			.SelectMany(typed => !known.Contains(typed, StringComparer.OrdinalIgnoreCase)
				&& dialect.SwitchMeaning(definition.Attribute.Name, known, typed, typedCommand) is { } meant
					? meant
					: [typed])
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray();
	}

	/// <summary>
	/// Whether <paramref name="command"/> is <c>@</c> and an attribute alias of the dialect in force
	/// (<see cref="SoftcodeDialectScope"/>), with no switches and no command of that exact name.
	/// </summary>
	private static bool IsDialectAttributeCommand(IMUSHCodeParser parser, string command)
		=> command.Length > 1 && command[0] == '@' && !command.Contains('/')
			&& SoftcodeDialectScope.Current?.AttributeFor(command[1..]) is not null
			&& CommandTrie.For(parser.CommandLibrary).FindExact(command) is null;

	/// <summary>
	/// The command the dialect in force means by <paramref name="rootCommand"/>, with the switches the alias
	/// carries ahead of the typed <paramref name="switches"/>; the <c>@attribute</c> command it means, which
	/// names no built-in; a lookup naming nothing for a command the dialect has and SharpMUSH lacks; or null
	/// when the dialect gives the name no meaning.
	/// </summary>
	private static BuiltInLookup? DialectCommand(IMUSHCodeParser parser, CommandTrie trie, string? gameDialect,
		string rootCommand, string[] switches)
	{
		var dialect = SoftcodeDialects.InForce(parser.CurrentState.CurrentEvaluation, gameDialect);
		if (dialect?.Lacks(rootCommand) is true)
			return new BuiltInLookup(rootCommand, switches, null, SetsAttribute: false);

		if (dialect?.CommandFor(rootCommand) is not { } target)
			return null;

		var parts = target.Split('/');
		return trie.FindExact(parts[0]) is { } definition
			? new BuiltInLookup(rootCommand, [.. definition.ImpliedSwitches, .. parts[1..], .. switches], definition)
			: new BuiltInLookup(parts[0], [.. parts[1..], .. switches], null);
	}

	/// <summary>
	/// A line no built-in claimed: its <c>$</c>-command, else the failure messages of the locks that
	/// refused one, else <c>HUH_COMMAND</c>. An error in evaluating the line is kept on whichever
	/// answers.
	/// </summary>
	/// <param name="evaluated">The line already evaluated, when a built-in's hook handed it back; it is not evaluated again.</param>
	private async ValueTask<Option<CallState>> DispatchUnmatchedAsync(SharpMUSHParserVisitor visitor, MString src,
		MString commandText, AnySharpObject executorObject, MString? evaluated = null)
	{
		var parser = visitor.Parser;

		// Step 9: User Defined Commands nearby
		// -- This is going to be a very important place to Cache the commands.
		// A caching strategy is going to be reliant on the Attribute Service.
		// Optimistic that the command still exists, until we try and it no longer does?
		// What's the best way to retrieve the Regex or Wildcard pattern and transform it?
		// It needs to take an area to search in. So this is definitely its own service.
		// PennMUSH matches $-commands against the command line AFTER evaluation (game.c tests the
		// evaluated cptr), so substitutions and functions in the typed line are applied before the
		// pattern is checked and before its wildcards capture %0... This mirrors what the hook
		// OVERRIDE/EXTEND path already does. It is only reached once no built-in command matched
		// (Steps 1-8 above), so a built-in never pays for this evaluation.
		var evaluatedCommandResult = evaluated is null ? await parser.FunctionParse(commandText) : null;
		var evaluatedCommandText = evaluated ?? evaluatedCommandResult?.Message ?? commandText;
		// game.c records this line as %u before looking for a $-command, so the caller keeps it
		// whether a $-command, HUH_COMMAND or its hook ends up handling the command.
		parser.CurrentState.CommandText?.Evaluated = evaluatedCommandText;

		if (await MoveAliasCommandAsync(parser, evaluatedCommandText.ToPlainText().Trim(), executorObject) is { } moveCommand)
		{
			var moved = await parser.CommandParse(MarkupText.Plain(moveCommand));
			return moved.HadErrors ? moved : CallState.Empty;
		}

		// Objects whose @lock/command or @lock/use refused a match are process_command's errdblist.
		var lockFailures = new List<AnySharpObject>();
		var result = await RunUserDefinedCommandAsync(visitor, evaluatedCommandText, executorObject, lockFailures) switch
		{
			Option<CallState> ran => ran,
			NotFound when await ReportLockFailuresAsync(parser, executorObject, lockFailures) => CallState.Empty,
			NotFound => await RunHuhCommandAsync(parser, src)
		};

		if (evaluatedCommandResult?.HadErrors != true) return result;
		return (result is CallState value ? value : CallState.Empty) with { HadErrors = true };
	}

	/// <summary>
	/// Steps 7 and 8, game.c process_command: before any <c>$</c>-command, a player or thing whose line
	/// matches the EALIAS of something beside it enters that thing, and one whose line matches its
	/// location's LALIAS leaves it. Neither alias is inherited, and a disabled ENTER or LEAVE skips its
	/// alias. Returns the command to run instead, or <see langword="null"/>.
	/// </summary>
	private async ValueTask<string?> MoveAliasCommandAsync(IMUSHCodeParser parser, string line,
		AnySharpObject executor)
	{
		if (!(executor.IsPlayer || executor.IsThing) || executor.AsOptionalContent is not AnySharpContent mobile)
			return null;

		var location = await mobile.Location();
		if (parser.CommandLibrary.ContainsKey("ENTER"))
		{
			await foreach (var item in location.Content(services.Mediator).WithCancellation(ExecutionBudget.CurrentToken))
			{
				if (await MatchesAliasAttributeAsync(executor, item.WithRoomOption(), "EALIAS", line))
					return $"ENTER #{item.Object().DBRef.Number}";
			}
		}

		return !location.IsRoom
			&& parser.CommandLibrary.ContainsKey("LEAVE")
			&& await MatchesAliasAttributeAsync(executor, location.WithExitOption(), "LALIAS", line)
				? "LEAVE"
				: null;
	}

	/// <summary>Whether <paramref name="line"/> is one of the ';'-separated aliases in the object's own attribute.</summary>
	private async ValueTask<bool> MatchesAliasAttributeAsync(AnySharpObject executor, AnySharpObject target,
		string attributeName, string line)
		=> await services.AttributeService.GetAttributeAsync(executor, target, attributeName,
				IAttributeService.AttributeMode.SystemSet, false) is SharpAttribute[] { Length: > 0 } chain
			&& MatchesAlias(line, chain[^1].Value.ToPlainText());

	/// <summary>
	/// game.c check_alias: the line, case-insensitively, is one word of the ';'-separated list. Spaces
	/// before a word after the first, and after any word, are ignored.
	/// </summary>
	private static bool MatchesAlias(string line, string aliases)
		=> !line.Contains(';')
			&& aliases.Split(';')
				.Select((word, index) => index == 0 ? word : word.TrimStart())
				.Any(word => word.TrimEnd().Equals(line, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Steps 9 and 11-15: $-commands nearby, then on the location's zone master room, the location
	/// itself, the executor's personal zone master room, and the master room and its contents.
	/// The first scope with a match runs it; a scope is only looked up once those before it failed.
	/// </summary>
	private async ValueTask<Found<Option<CallState>>> RunUserDefinedCommandAsync(SharpMUSHParserVisitor visitor,
		MString evaluatedCommandText, AnySharpObject executorObject, List<AnySharpObject> lockFailures)
	{
		var parser = visitor.Parser;

		// Only a command typed at a connection runs its $-command in place (QUEUE_INPLACE).
		var inPlace = parser.CurrentState.Flags.HasFlag(ParserStateFlags.DirectInput)
			&& !parser.CurrentState.Flags.HasFlag(ParserStateFlags.QueueMatches);

		// Live discovery uses the invoking executor's perception before handlers can match.
		// Explicit configured hooks keep their separate administrative dispatch path.
		var reality = services.Reality;
		Func<DBRef, CancellationToken, ValueTask<bool>> perceive = reality is IRealityObservationProvider observations
			? await observations.ObserveAsync(executorObject.Object().DBRef, ExecutionBudget.CurrentToken)
			: (target, ct) => reality.CanPerceiveAsync(executorObject.Object().DBRef, target, ct);
		IAsyncEnumerable<AnySharpObject> PerceivedCandidates(IAsyncEnumerable<AnySharpObject> candidates)
			=> candidates.Where((candidate, _) => perceive(candidate.Object().DBRef, ExecutionBudget.CurrentToken));

		// player.commands: denied, exits still work and $-commands are never matched.
		var runsCommands = await executorObject.Can(PortalPermission.PlayerCommands);

		// attribute_eval_flags: a noparse $-command matches the line as it was typed (%c), not as evaluated.
		var typed = visitor.Configuration.CurrentValue.Compatibility.AttributeEvalFlags
			&& parser.CurrentState.CommandText?.Raw is { Length: > 0 } raw
				? raw
				: null;

		for (var scope = CommandScope.Nearby; scope <= CommandScope.MasterRoom; scope++)
		{
			if (await RemoteExitAsync(visitor, executorObject, scope, evaluatedCommandText.ToPlainText().Trim()) is SharpExit exit)
			{
				return await CommandInvocationPipeline.GoAsync(parser, exit, evaluatedCommandText.ToPlainText().Trim());
			}

			if (!runsCommands
					|| await CommandScopes.CandidatesIn(services.Mediator, scope, executorObject, visitor.Configuration)
					is not IAsyncEnumerable<AnySharpObject> candidates)
			{
				continue;
			}

			var userDefinedCommandMatches = typed is not null && services.CommandDiscoveryService is CommandDiscoveryService discovery
				? await discovery.MatchTypedCommand(parser, PerceivedCandidates(candidates), evaluatedCommandText, typed, executorObject,
					lockFailures)
				: await services.CommandDiscoveryService.MatchUserDefinedCommand(
					parser,
					PerceivedCandidates(candidates),
					evaluatedCommandText,
					executorObject,
					lockFailures);

			if (userDefinedCommandMatches.TryGetValue(out var matches))
			{
				// A line the player typed puts the system it used on their context stack, before it runs, so
				// anything the command pushes itself lands above it.
				if (inPlace && services.ContextUse is { } contextUse)
				{
					await contextUse.RecordAsync(executorObject,
						matches.Select(match => match.SObject.Object().DBRef), ExecutionBudget.CurrentToken);
				}

				return await services.Commands.UserDefinedAsync(parser, matches, inPlace);
			}
		}

		return new NotFound();
	}

	/// <summary>
	/// process_command's remote_exit and global_exit (src/game.c:1309, 1347): once nothing nearby matched, the
	/// exits of the zone master room the executor's location is zoned to, ahead of its contents' <c>$</c>-commands;
	/// once no zone matched, the master room's global exits, ahead of its <c>$</c>-commands, unless the executor
	/// stands in the master room.
	/// </summary>
	private async ValueTask<Found<SharpExit>> RemoteExitAsync(SharpMUSHParserVisitor visitor, AnySharpObject executor,
		CommandScope scope, string line)
	{
		if (line.Length == 0 || executor.AsOptionalContent is not AnySharpContent mover) return new NotFound();

		LocateFlags? remote = scope switch
		{
			CommandScope.LocationZone => LocateFlags.MatchRemoteContents,
			CommandScope.MasterRoom => LocateFlags.MatchGlobalExits,
			_ => null
		};
		if (remote is not { } flags) return new NotFound();

		var where = await mover.Location();
		if (scope == CommandScope.MasterRoom
				&& where.Object().DBRef.Number == Convert.ToInt32(visitor.Configuration.CurrentValue.Database.MasterRoom))
			return new NotFound();

		return await services.LocateService.Locate(visitor.Parser, executor, executor, line,
				LocateFlags.ExitsInTheRoomOfLooker | LocateFlags.ExitsPreference | flags)
			is AnySharpObject and SharpExit exit
			? exit
			: new NotFound();
	}

	/// <summary>
	/// process_command (src/game.c:1366-1372): a command nothing ran first gives each object whose lock
	/// refused it its COMMAND_LOCK`FAILURE triad (fail_commands, src/game.c:2777-2790), and is a Huh?
	/// only when none of them had one. errdb_grow stops the list at 50 (src/game.c:2794-2797).
	/// </summary>
	/// <returns>Whether any of them had a message.</returns>
	private async ValueTask<bool> ReportLockFailuresAsync(IMUSHCodeParser parser, AnySharpObject executorObject,
		List<AnySharpObject> lockFailures)
	{
		if (lockFailures.Count == 0)
			return false;

		var didIt = services.Provider.GetRequiredService<IDidItService>();
		var anyMessage = false;
		foreach (var refused in lockFailures.Take(50))
		{
			anyMessage |= await didIt.FailLock(parser, executorObject, refused, LockType.Command);
		}

		return anyMessage;
	}

	/// <summary>
	/// Step 16: HUH_COMMAND is run — its OVERRIDE hook when one is set and answers, the built-in otherwise.
	/// </summary>
	private async ValueTask<Option<CallState>> RunHuhCommandAsync(IMUSHCodeParser parser, MString src)
	{
		var huhHook = await services.HookService.GetHookAsync("HUH_COMMAND", "OVERRIDE");
		if (huhHook is CommandHook huhOverride)
		{
			var executor = await parser.CurrentState.ExecutorObject(services.Mediator);
			// Construct the full command input for $-command matching
			Option<MString> huhInput = src;
			var huhResult = await services.Commands.HookAsync(parser, executor, huhOverride, huhInput);
			if (huhResult.IsSome())
			{
				return huhResult;
			}
		}

		// The name is synthetic; %c and %u stay the line that matched nothing.
		var newParser = parser.Push(parser.CurrentState with
		{
			Command = "HUH_COMMAND",
			ArgumentList = ArgumentList.NewEmpty(),
			Function = null
		});

		return await parser.CommandLibrary["HUH_COMMAND"].LibraryInformation.Command.Invoke(newParser);
	}

	/// <summary>
	/// PennMUSH's <c>process_command</c> gate (<c>src/game.c:1181</c>): a halted executor runs no
	/// command, and its owner is told <c>Attempt to execute command by halted object #N</c> every
	/// time one is refused. A <em>player</em> is exempt only for a command it typed at a connection
	/// (<c>QUEUE_SOCKET</c>), which here is <see cref="ParserStateFlags.DirectInput"/> without
	/// <see cref="ParserStateFlags.QueueMatches"/> — the same pair the <c>QUEUE_INPLACE</c> decision
	/// reads, since <c>TEACH</c>'s lesson keeps the former's <c>QUEUE_NOLIST</c> meaning and not the
	/// socket's (<c>do_teach</c> queues it with neither flag, <c>src/speech.c:130-163</c>).
	/// </summary>
	/// <remarks>
	/// This is the far end of the queue's player exemption. <c>insert_que</c> (<c>src/cque.c:530</c>)
	/// and <c>do_entry</c> (<c>:1136</c>) drop a halted <em>object's</em> entry outright but admit a
	/// halted player's, so a halted player's queued work reaches execution and is refused here
	/// instead — noisily, once per command, rather than silently at admission. That is also what
	/// makes the flag safe to set on a runaway player (<c>pay_queue</c>, <c>:303-313</c>): the player
	/// keeps typing, and only what the queue carries for them stops.
	/// <para>Placed before <em>everything</em> the command name is looked up in, as
	/// <c>process_command</c> is — so a halted executor's <c>SOCKET</c> command, speech token, chat
	/// alias and <c>$</c>-command are all refused. The <c>SOCKET</c> branch below tests
	/// <see cref="ParserState.Handle"/>, and a queue entry keeps the handle it was started from, so
	/// letting it run first would answer a queued <c>WHO</c> that Penn refuses. The connection-level
	/// commands <c>do_command</c> (<c>src/bsd.c:4155-4269</c>) answers before <c>process_command</c>
	/// is reached are the typed ones, and those carry the exemption.</para>
	/// </remarks>
	private async ValueTask<bool> RefuseHaltedExecutor(IMUSHCodeParser parser)
	{
		if (parser.CurrentState.Executor is null) return false;
		if (await parser.CurrentState.ExecutorObject(services.Mediator) is not AnySharpObject executor) return false;
		if (executor.IsPlayer
			&& parser.CurrentState.Flags.HasFlag(ParserStateFlags.DirectInput)
			&& !parser.CurrentState.Flags.HasFlag(ParserStateFlags.QueueMatches)) return false;
		if (!await executor.HasFlag("HALT", ExecutionBudget.CurrentToken)) return false;

		var owner = (await executor.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken)).Object.DBRef;
		await services.NotifyService.NotifyLocalized(owner,
			nameof(ErrorMessages.Notifications.HaltedObjectCommandRefusedFormat),
			executor.Object().DBRef.Number);
		return true;
	}

	/// <summary>
	/// Turns an escaped command exception into the player-visible <c>#-1 EXCEPTION: {json}</c>,
	/// notifies whoever ran the command, and returns it so nested evaluations see it too.
	/// </summary>
	/// <remarks>
	/// Notification targets, in order: the executor when there is one; otherwise the raw connection
	/// handle, which is the only recipient available at the connect screen (where a pre-login command
	/// such as <c>WHO</c> has no executor at all — precisely one of the cases this exists for).
	/// The whole body is defensive: this runs because something already failed, so a second failure
	/// here (a downed database behind <c>ExecutorObject</c>, say) must not escape and replace the
	/// original exception.
	/// </remarks>
	private async ValueTask<Option<CallState>> ReportCommandException(IMUSHCodeParser parser, ILogger logger,
		Exception ex, string? command, string correlationId)
	{
		try
		{
			var executor = await parser.CurrentState.ExecutorObject(services.Mediator) is AnySharpObject found ? found : null;
			var privileged = executor is not null && await executor.IsPriv();
			var message = ExceptionReport.Format(ex, command, correlationId, privileged);

			if (executor is not null)
			{
				await services.NotifyService.Notify(executor, message);
			}
			else if (parser.CurrentState.Handle is not null)
			{
				await services.NotifyService.Notify(parser.CurrentState.Handle.Value, message);
			}

			return new CallState(message) { HadErrors = true };
		}
		catch (Exception reportingFailure)
		{
			logger.LogError(reportingFailure,
				"Failed to report command exception (correlation {CorrelationId})", correlationId);

			// Still hand back an unprivileged payload: the player learns the command failed and gets
			// the id that reaches the log, even though the notification could not be delivered.
			return new CallState(ExceptionReport.Format(ex, command, correlationId, privileged: false)) { HadErrors = true };
		}
	}

	/// <summary>
	/// The command a leading speech token stands for, or <see langword="null"/> when the line does not
	/// begin with one. Mirrors the <c>switch (*p)</c> in PennMUSH's <c>command_parse</c>
	/// (src/command.c), including its special case that <c>';'</c> followed by a space is POSE. With
	/// <paramref name="smartQuoteSay"/> (<c>smart_quote_say</c>), the curly double quotes a phone keyboard
	/// types in place of <c>"</c> (U+201C, U+201D) are SAY too.
	/// </summary>
	private static string? SpeechTokenCommand(MString commandText, bool smartQuoteSay)
	{
		var text = commandText.ToPlainText();
		if (text.Length == 0)
		{
			return null;
		}

		return text[0] switch
		{
			'"' => "SAY",
			'\u201C' or '\u201D' when smartQuoteSay => "SAY",
			':' => "POSE",
			';' => text.Length > 1 && text[1] == ' ' ? "POSE" : "SEMIPOSE",
			'\\' => "@EMIT",
			_ => null
		};
	}
}
