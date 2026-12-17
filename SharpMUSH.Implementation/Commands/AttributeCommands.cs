using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Softcode;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using SharpMUSH.Library.Utilities;
using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>
	/// <c>@gender object[=value]</c>: <c>@sex</c> for whichever attribute <c>gender_attr</c> names, read when the
	/// command runs, so a game that keeps gender in another attribute sets it where pronouns read it. The
	/// arguments are written by the same path as every <c>@&lt;attribute&gt;</c> command (object evaluated, value
	/// as typed), so
	/// permissions, the QUIET gate, attribute flags and clearing are <c>@sex</c>'s. <c>@sex</c> itself still sets
	/// SEX, as in PennMUSH.
	/// </summary>
	[SharpCommand(Name = "@GENDER", Behavior = CB.NoParse, MinArgs = 0, MaxArgs = 1, ParameterNames = ["object", "value"])]
	public ValueTask<Option<CallState>> Gender(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var writer = new StandardAttributeWriter(Mediator, LocateService, AttributeService, NotifyService,
			new Lazy<IPermissionService>(() => PermissionService));
		return parser.CurrentState.ArgumentList.TryGet(0, out var arguments)
			&& !string.IsNullOrWhiteSpace(arguments.Message.ToPlainText())
				? writer.WriteAsync(parser, arguments.Message,
					AttributeHelpers.GenderAttributeName(Configuration.CurrentValue.Attribute.GenderAttribute))
				: writer.UsageAsync(parser, "GENDER");
	}

	// RhostMUSH's /clear removes the source once it is copied, as @mvattr does.
	[SharpCommand(Name = "@CPATTR", Switches = ["CONVERT", "NOFLAGCOPY", "CLEAR"], Behavior = CB.Default | CB.EqSplit | CB.RSArgs,
	MinArgs = 2, MaxArgs = int.MaxValue, ParameterNames = ["source/attribute", "destination/attribute"])]
	public ValueTask<Option<CallState>> CopyAttribute(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> CopyAttributeAsync(parser, "@cpattr", move: parser.CurrentState.Switches.Contains("CLEAR"));

	[SharpCommand(Name = "@MVATTR", Switches = ["CONVERT", "NOFLAGCOPY"], Behavior = CB.Default | CB.EqSplit | CB.RSArgs,
	MinArgs = 2, MaxArgs = int.MaxValue, ParameterNames = ["source/attribute", "destination/attribute"])]
	public ValueTask<Option<CallState>> MoveAttribute(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> CopyAttributeAsync(parser, "@mvattr", move: true);

	/// <summary>
	/// The one body of <c>@cpattr</c> and <c>@mvattr</c>, as PennMUSH's <c>do_cpattr</c> (src/attrib.c) is
	/// for both: copy the source attribute to every destination, then, for <c>@mvattr</c>, remove the
	/// source once at least one copy landed.
	/// </summary>
	private async ValueTask<Option<CallState>> CopyAttributeAsync(IMUSHCodeParser parser, string commandName, bool move)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var copyFlags = !parser.CurrentState.Switches.Contains("NOFLAGCOPY");

		if (!args.TryGetValue("0", out var sourceArg) || !args.TryGetValue("1", out _))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.InvalidArgumentsToCommandFormat), executor, commandName);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var sourceText = sourceArg.Message.ToPlainText();
		if (HelperFunctions.SplitDbRefAndOptionalAttr(sourceText) is not { Object: var sourceDbref, Attribute: { } sourceAttr })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.InvalidSourceFormat), executor);
			return new CallState(ErrorMessages.Returns.InvalidSource);
		}

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, sourceDbref) switch
		{
			AnySharpObject sourceObject => await CopyAttributeFromAsync(parser, executor, sourceObject, args, copyFlags,
				sourceAttr, move),
			Error<CallState> error => error.Value
		};
	}

	private async ValueTask<Option<CallState>> CopyAttributeFromAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject sourceObject, ArgumentList args, bool copyFlags, string sourceAttr, bool move)
	{
		// With CB.RSArgs + CB.EqSplit, each comma-separated destination becomes a separate arg
		// starting at index 1. Collect all destination args in order.
		var destinations = args
			.Where(kvp => int.TryParse(kvp.Key, out var k) && k >= 1)
			.OrderBy(kvp => int.Parse(kvp.Key))
			.Select(kvp => kvp.Value.Message.ToPlainText().Trim())
			.Where(d => !string.IsNullOrEmpty(d))
			.ToList();

		return SharpMUSH.Library.Services.AttributeService.IsLiteralPattern(sourceAttr, IAttributeService.AttributePatternMode.Wildcard)
			? await CopyNamedAttributeAsync(parser, executor, sourceObject, destinations, copyFlags, sourceAttr, move)
			: await CopyMatchingAttributesAsync(parser, executor, sourceObject, destinations, copyFlags, sourceAttr, move);
	}

	private async ValueTask<Option<CallState>> CopyNamedAttributeAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject sourceObject, List<string> destinations, bool copyFlags, string sourceAttr, bool move)
	{
		// do_cpattr copies only the source's own attribute (set.c:723, atr_get_noparent), and one the
		// executor may not read is refused as such (set.c:728), not reported missing.
		var sourceAttribute = await AttributeService.GetAttributeAsync(executor, sourceObject, sourceAttr,
				IAttributeService.AttributeMode.Read, parent: false) switch
		{
			SharpAttribute[] chain => chain,
			Error<string> { Value: ErrorMessages.Returns.AttrPermissions } => null,
			_ => []
		};

		if (sourceAttribute is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PermissionDeniedReadAttribute),
				executor, sourceAttr.ToUpperInvariant(), sourceObject.Object().Name);
			return new CallState(ErrorMessages.Returns.AttrPermissions);
		}

		if (sourceAttribute.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeNotFoundOnSourceFormat), executor, sourceAttr);
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		var copiedCount = await CopyToDestinationsAsync(parser, executor, sourceObject, destinations, copyFlags,
			sourceAttr, sourceAttribute.Last());

		if (copiedCount == 0)
		{
			return await NothingCopiedAsync(executor, move);
		}

		var destWord = copiedCount == 1 ? "destination" : "destinations";
		if (!move)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCopiedToDestinationsFormat), executor, copiedCount, destWord);
			return new CallState(string.Empty);
		}

		var clearResult = await AttributeService.ClearAttributeAsync(executor, sourceObject, sourceAttr,
			IAttributeService.AttributePatternMode.Exact);

		if (clearResult is Error<string> clearError)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeMovedFailedRemoveFormat), executor, copiedCount, destWord, clearError.Value);
		}
		else
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeMovedToFormat), executor, copiedCount, destWord);
		}

		return new CallState(string.Empty);
	}

	/// <summary>
	/// A wildcard source (<c>@cpattr obj/FOO*=dest</c>), which PennMUSH does not have: <c>do_cpattr</c>
	/// reads one attribute by name. Each attribute of the source's own that the pattern matches and the
	/// executor can read is copied under its own name, so a destination names only an object.
	/// </summary>
	private async ValueTask<Option<CallState>> CopyMatchingAttributesAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject sourceObject, List<string> destinations, bool copyFlags, string sourcePattern, bool move)
	{
		if (destinations.FirstOrDefault(d => HelperFunctions.SplitDbRefAndOptionalAttr(d) is { Attribute.Length: > 0 }) is { } named)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PatternCopyDestinationNamesAttributeFormat), executor, named);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var matches = await AttributeService.GetAttributePatternAsync(executor, sourceObject, sourcePattern, false,
			IAttributeService.AttributePatternMode.Wildcard) switch
		{
			SharpAttribute[] found => found,
			Error<string> => []
		};

		if (matches.Length == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeNotFoundOnSourceFormat), executor, sourcePattern);
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		// A move takes leaves before their branches, so a branch is never cleared while it still has children.
		var ordered = move ? matches.AsEnumerable().Reverse() : matches;
		var anyCopied = false;

		foreach (var match in ordered)
		{
			var name = match.LongName!;
			var copiedCount = await CopyToDestinationsAsync(parser, executor, sourceObject, destinations, copyFlags, name, match);
			if (copiedCount == 0)
			{
				continue;
			}

			anyCopied = true;
			var destWord = copiedCount == 1 ? "destination" : "destinations";

			if (!move)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NamedAttributeCopiedToDestinationsFormat), executor, name, copiedCount, destWord);
				continue;
			}

			var clearResult = await AttributeService.ClearAttributeAsync(executor, sourceObject, name,
				IAttributeService.AttributePatternMode.Exact);

			await (clearResult switch
			{
				Error<string> clearError => NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NamedAttributeMovedFailedRemoveFormat), executor, name, copiedCount, destWord, clearError.Value),
				_ => NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NamedAttributeMovedToFormat), executor, name, copiedCount, destWord)
			});
		}

		return anyCopied
			? new CallState(string.Empty)
			: await NothingCopiedAsync(executor, move);
	}

	private async ValueTask<Option<CallState>> NothingCopiedAsync(AnySharpObject executor, bool move)
	{
		await NotifyService.NotifyLocalized(executor, move
			? nameof(ErrorMessages.Notifications.FailedToMoveAttributeAny)
			: nameof(ErrorMessages.Notifications.FailedToCopyAttributeAny), executor);
		return new CallState(move ? ErrorMessages.Returns.MoveFailed : ErrorMessages.Returns.CopyFailed);
	}

	/// <summary>
	/// Copies one source attribute to every destination, returning how many copies landed. A destination
	/// with no attribute name takes <paramref name="sourceName"/>.
	/// </summary>
	private async ValueTask<int> CopyToDestinationsAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject sourceObject, List<string> destinations, bool copyFlags, string sourceName, SharpAttribute sourceLeaf)
	{
		var attrValue = sourceLeaf.Value;
		var attrFlagNames = sourceLeaf.Flags.Select(flag => flag.Name).ToList();
		var copiedCount = 0;

		foreach (var dest in destinations)
		{
			if (HelperFunctions.SplitDbRefAndOptionalAttr(dest) is not { Object: var destDbref, Attribute: var destAttr })
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.InvalidDestinationFormat), executor, dest);
				continue;
			}

			if (await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, destDbref) is not AnySharpObject destObject)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CouldNotFindDestination), executor, destDbref);
				continue;
			}

			// A typed destination is named in the dialect in force; with none, the copy takes the source's name, its
			// stored one when the typed source name was a dialect alias for it. The copy writes the name as given.
			var targetAttrName = string.IsNullOrEmpty(destAttr)
				? SoftcodeDialectScope.Current?.AttributeFor(sourceName) is null ? sourceName : sourceLeaf.LongName ?? sourceName
				: await Library.Services.AttributeService.DialectNameAsync(Mediator, destObject,
					await AttributeTreeSeparators.TypedOnAsync(Mediator, destObject.Object().DBRef, destAttr,
						Configuration.CurrentValue, ExecutionBudget.CurrentToken));

			// PennMUSH do_cpattr (src/set.c:751-753) skips a destination that is the source attribute itself:
			// counting it would let @mvattr clear the only copy.
			if (destObject.Object().DBRef == sourceObject.Object().DBRef
				&& (targetAttrName.Equals(sourceName, StringComparison.OrdinalIgnoreCase)
					|| targetAttrName.Equals(sourceLeaf.LongName, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}

			var canSet = await PermissionService.CanSet(executor, destObject);
			if (!canSet)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.PermissionDeniedSetAttribute), executor, destDbref);
				continue;
			}

			var setResult = sourceLeaf.StoredValue is { } stored
				? await AttributeService.SetStoredAttributeAsync(executor, destObject, targetAttrName, stored)
				: await AttributeService.SetAttributeAsync(executor, destObject, targetAttrName, attrValue);

			if (setResult is Error<string> error)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.FailedToCopyAttributeToFormat), executor, destDbref, error.Value);
				continue;
			}

			if (copyFlags && attrFlagNames.Count > 0)
			{
				// One batch, not one call per flag: applying flags one at a time re-checks permission
				// after each mutation, so a source attribute carrying both SAFE and (say) WIZARD would
				// have WIZARD silently fail to copy once SAFE landed first - Penn's copy_attrib_flags
				// checks once and applies the whole mask.
				await AttributeService.SetAttributeFlagsAsync(executor, destObject, targetAttrName, attrFlagNames);
			}

			copiedCount++;
		}

		return copiedCount;
	}

	[SharpCommand(Name = "@ATRCHOWN", Switches = [], Behavior = CB.Default | CB.EqSplit, MinArgs = 2, MaxArgs = 2, ParameterNames = ["object/attribute", "player"])]
	public async ValueTask<Option<CallState>> ChangeAttributeOwner(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var enactor = await parser.CurrentState.KnownEnactorObject(Mediator);

		if (!args.TryGetValue("0", out var objAttrArg) || !args.TryGetValue("1", out var ownerArg))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NeedObjectAttributePair), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var objAttrText = objAttrArg.Message.ToPlainText();
		if (HelperFunctions.SplitDbRefAndOptionalAttr(objAttrText) is not { Object: var dbref, Attribute: { } attrName })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NeedObjectAttributePair), executor);
			return new CallState(ErrorMessages.Returns.InvalidFormat);
		}

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, dbref) switch
		{
			AnySharpObject targetObject => await ChangeAttributeOwnerAsync(parser, executor, targetObject, ownerArg, attrName),
			Error<CallState> error => error.Value
		};
	}

	private async ValueTask<Option<CallState>> ChangeAttributeOwnerAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject targetObject, CallState ownerArg, string attrName)
	{
		// do_atrchown changes only an attribute the object has itself (attrib.c:2597, atr_get_noparent);
		// an inherited one is "No such attribute.", never copied down. A wildcard pattern, which
		// PennMUSH does not take here, changes every readable attribute of the object's own it matches.
		var attributes = await OwnAttributeChainsAsync(executor, targetObject, attrName);
		if (attributes.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeNotFound), executor);
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		var newOwnerText = ownerArg.Message.ToPlainText();
		var named = !SharpMUSH.Library.Services.AttributeService.IsLiteralPattern(attrName,
			IAttributeService.AttributePatternMode.Wildcard);

		return await NewAttributeOwnerAsync(parser, executor, newOwnerText) switch
		{
			SharpPlayer newOwner => await ChownAttributesToAsync(executor, targetObject, attributes, newOwner, named),
			NotFound => await NewOwnerNotFoundAsync(executor)
		};
	}

	/// <summary>
	/// do_atrchown's new owner (attrib.c:2590-2596): nothing or "me" is the executor, otherwise a player
	/// by name wherever they are (<c>lookup_player</c>). SharpMUSH also lets a thing, room or exit the
	/// executor can see stand for its own owner.
	/// </summary>
	private async ValueTask<Found<SharpPlayer>> NewAttributeOwnerAsync(IMUSHCodeParser parser, AnySharpObject executor,
		string newOwnerText)
	{
		if (string.IsNullOrWhiteSpace(newOwnerText) || newOwnerText.Trim().Equals("me", StringComparison.OrdinalIgnoreCase))
		{
			return executor is SharpPlayer self
				? self
				: await executor.Object().Owner.WithCancellation(CancellationToken.None);
		}

		// lookup_player takes a whole name or alias, never a prefix of a connected player's.
		if (await LocateService.Locate(parser, executor, executor, newOwnerText,
				LocateFlags.PlayersPreference | LocateFlags.OnlyMatchTypePreference | LocateFlags.EnglishStyleMatching
				| LocateFlags.MatchOptionalWildCardForPlayerName | LocateFlags.AbsoluteMatch
				| LocateFlags.NoPartialMatches) is AnySharpObject and SharpPlayer player)
		{
			return player;
		}

		return await LocateService.Locate(parser, executor, executor, newOwnerText, LocateFlags.All) switch
		{
			AnySharpObject and SharpPlayer named => named,
			AnySharpObject other => await other.Object().Owner.WithCancellation(CancellationToken.None),
			_ => new NotFound()
		};
	}

	/// <summary>
	/// The attributes of <paramref name="obj"/>'s own that <paramref name="attributePattern"/> names and
	/// <paramref name="executor"/> can read, each as its root..leaf path: one for a plain name, every
	/// match for a wildcard pattern.
	/// </summary>
	private async ValueTask<List<SharpAttribute[]>> OwnAttributeChainsAsync(AnySharpObject executor, AnySharpObject obj,
		string attributePattern)
	{
		if (SharpMUSH.Library.Services.AttributeService.IsLiteralPattern(attributePattern,
				IAttributeService.AttributePatternMode.Wildcard))
		{
			return await AttributeService.GetAttributeAsync(executor, obj, attributePattern,
				IAttributeService.AttributeMode.Read, parent: false) is SharpAttribute[] chain
				? [chain]
				: [];
		}

		if (await AttributeService.GetAttributePatternAsync(executor, obj, attributePattern, false,
				IAttributeService.AttributePatternMode.Wildcard) is not SharpAttribute[] matches)
		{
			return [];
		}

		var chains = new List<SharpAttribute[]>(matches.Length);
		foreach (var match in matches)
		{
			if (await AttributeService.GetAttributeAsync(executor, obj, match.LongName!,
					IAttributeService.AttributeMode.Read, parent: false) is SharpAttribute[] chain)
			{
				chains.Add(chain);
			}
		}

		return chains;
	}

	private async ValueTask<Option<CallState>> NewOwnerNotFoundAsync(AnySharpObject executor)
	{
		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CantFindThatPlayer), executor);
		return new CallState(ErrorMessages.Returns.NoSuchPlayer);
	}

	/// <summary>
	/// do_atrchown's write (attrib.c:2599-2613): the attribute must be writable, a mortal may only chown
	/// to their own owner, and the attribute's owner becomes the new owner. <paramref name="named"/>
	/// names each attribute in the report, for a pattern that matched several.
	/// </summary>
	private async ValueTask<Option<CallState>> ChownAttributesToAsync(AnySharpObject executor,
		AnySharpObject targetObject, List<SharpAttribute[]> attributes, SharpPlayer newOwnerPlayer, bool named)
	{
		if (!await PermissionService.CanSet(executor, targetObject))
		{
			return await NotifyService.PermissionDeniedNotControlled(executor, targetObject);
		}

		// Mortals can only chown to their own owner; game.chown.any chowns to anyone.
		if (!await executor.CanOver(PortalPermission.ChownAny, new AnySharpObject(newOwnerPlayer)))
		{
			var executorOwner = await executor.Object().Owner.WithCancellation(CancellationToken.None);
			if (executorOwner.Object.DBRef != newOwnerPlayer.Object.DBRef)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.CanOnlyChownToYourself), executor);
				return new CallState(ErrorMessages.Returns.PermissionDenied);
			}
		}

		var changed = 0;
		foreach (var chain in attributes)
		{
			var name = chain.Last().LongName!;
			if (!await PermissionService.CanSet(executor, targetObject, chain))
			{
				await (named
					? NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NoPermissionToChownNamedFormat), executor, name)
					: NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NoPermissionToChown), executor));
				continue;
			}

			if (!await Mediator.Send(new SetAttributeOwnerCommand(targetObject.Object().DBRef,
					chain.Select(item => item.Name).ToArray(), newOwnerPlayer), CancellationToken.None))
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeNotFound), executor);
				continue;
			}

			changed++;
			await (named
				? NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.NamedAttributeOwnerChangedFormat), executor, name)
				: NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeOwnerChanged), executor));
		}

		return changed > 0
			? new CallState(string.Empty)
			: new CallState(ErrorMessages.Returns.PermissionDenied);
	}

	[SharpCommand(Name = "@WIPE", Switches = ["REGEXP"], Behavior = CB.Default, MinArgs = 1, MaxArgs = 1, ParameterNames = ["object"])]
	public async ValueTask<Option<CallState>> Wipe(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var enactor = await parser.CurrentState.KnownEnactorObject(Mediator);

		if (args.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.WipeWhat), executor);
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		var objAttr = args["0"].Message.ToPlainText();
		if (HelperFunctions.SplitDbRefAndOptionalAttr(objAttr) is not { Object: var dbref, Attribute: var maybeAttribute })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DontSeeThatHere), executor);
			return new CallState(ErrorMessages.Returns.InvalidObject);
		}

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, dbref) switch
		{
			AnySharpObject targetObject => await WipeAsync(executor, targetObject, maybeAttribute,
				parser.CurrentState.Switches.Contains("REGEXP")),
			Error<CallState> error => error.Value
		};
	}

	/// <summary>
	/// Whether a SAFE object refuses this wipe: PennMUSH's <c>do_wipe</c> (<c>src/set.c</c>) protects it from every wipe
	/// but an exact attribute name. A name holds no <c>*</c>, <c>?</c> or <c>\</c>, so a pattern with any of them is
	/// refused, as is a regular expression.
	/// </summary>
	internal static bool SafeRefusesWipe(string? pattern, bool regexp)
		=> string.IsNullOrEmpty(pattern) || regexp || pattern.AsSpan().IndexOfAny('*', '?', '\\') >= 0;

	private async ValueTask<Option<CallState>> WipeAsync(AnySharpObject executor, AnySharpObject targetObject,
		string? maybeAttribute, bool regexp)
	{
		if (await PermissionService.Check(executor, Requires.ControlOf(targetObject)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		if (await targetObject.HasFlag("SAFE") && SafeRefusesWipe(maybeAttribute, regexp))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.ObjectIsProtectedSafe), executor);
			return new CallState(ErrorMessages.Returns.Safe);
		}

		// PennMUSH's do_wipe/wipe_helper (set.c:1493-1577) owns its own reporting entirely - a
		// notify per denied/tree-blocked match as they're discovered during iteration, THEN an
		// unconditional final tally ("No/One/N attributes wiped.") regardless of whether anything
		// was blocked. ClearAttributeAsync's wipe branch does exactly that internally, so this
		// command has nothing left to report itself - doing so here too would either duplicate or
		// (worse) silently override one class of outcome with a generic "success" line.
		if (regexp && !await IsValidAttributeRegexAsync(executor, maybeAttribute))
		{
			return new CallState(ErrorMessages.Returns.InvalidRegexp);
		}

		// RhostMUSH's /regexp reads the pattern as a regular expression.
		var (attributePattern, mode) = (string.IsNullOrEmpty(maybeAttribute), regexp) switch
		{
			(true, true) => (".*", IAttributeService.AttributePatternMode.Regex),
			(true, false) => ("**", IAttributeService.AttributePatternMode.Wildcard),
			(false, true) => (maybeAttribute!, IAttributeService.AttributePatternMode.Regex),
			(false, false) => (maybeAttribute!, IAttributeService.AttributePatternMode.Wildcard)
		};
		await AttributeService.ClearAttributeAsync(executor, targetObject, attributePattern, mode);

		return new CallState(string.Empty);
	}

	/// <summary>Whether <paramref name="pattern"/> compiles as a regular expression; says so when it does not.</summary>
	private async ValueTask<bool> IsValidAttributeRegexAsync(AnySharpObject executor, string? pattern)
	{
		try
		{
			SoftcodeRegex.Create(pattern ?? string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
			return true;
		}
		// An invalid pattern: the Regex constructor's RegexParseException is an ArgumentException.
		catch (ArgumentException)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.AttributeCommandInvalidRegexp), executor);
			return false;
		}
	}

	[SharpCommand(Name = "@EDIT", Switches = ["FIRST", "CHECK", "QUIET", "REGEXP", "NOCASE", "ALL"],
		Behavior = CB.Default | CB.EqSplit | CB.RSArgs | CB.RSNoParse | CB.NoGagged, MinArgs = 1, MaxArgs = 0, ParameterNames = ["object/attribute", "from", "to"])]
	public async ValueTask<Option<CallState>> Edit(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var switches = parser.CurrentState.Switches;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var enactor = await parser.CurrentState.KnownEnactorObject(Mediator);

		var objAttrArg = args.ElementAtOrDefault(0).Value;
		if (objAttrArg == null)
		{
			// src/set.c:971
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditInvalidFormat), executor);
			return new CallState(ErrorMessages.Returns.InvalidArguments);
		}

		var objAttrText = objAttrArg.Message.ToPlainText();
		if (HelperFunctions.SplitDbRefAndOptionalAttr(objAttrText) is not { Object: var dbref, Attribute: { } attrPattern })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditInvalidFormat), executor);
			return new CallState(ErrorMessages.Returns.InvalidFormat);
		}

		return await LocateService.LocateAttributeTargetAndNotifyIfInvalidWithCallState(parser, executor, dbref) switch
		{
			AnySharpObject targetObject => await EditAttributesAsync(parser, executor, targetObject, args, switches, attrPattern),
			Error<CallState> error => error.Value
		};
	}

	private async ValueTask<Option<CallState>> EditAttributesAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject targetObject, OrderedArguments args, IEnumerable<string> switches,
		string attrPattern)
	{
		if (await PermissionService.Check(executor, Requires.ControlOf(targetObject)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		// With RSArgs, the arguments after = are split by comma
		var searchArg = args.ElementAtOrDefault(1).Value;
		var replaceArg = args.ElementAtOrDefault(2).Value;

		// src/set.c:985 — an empty search string is nothing to do, as is a missing one.
		if (searchArg?.Message is not { Length: > 0 })
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditMustSpecifySearchAndReplace), executor);
			return new CallState(ErrorMessages.Returns.MissingArguments);
		}

		var search = searchArg.Message.ToPlainText();
		var replace = replaceArg?.Message.ToPlainText() ?? string.Empty;

		// src/set.c do_edit_regexp: the pattern is compiled before any attribute is read, so a bad one is
		// reported once instead of leaving every attribute "Unchanged".
		if (switches.Contains("REGEXP"))
		{
			try
			{
				SoftcodeRegex.Create(search, switches.Contains("NOCASE") ? RegexOptions.IgnoreCase : RegexOptions.None);
			}
			catch (ArgumentException ex)
			{
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditInvalidRegexpFormat), executor, ex.Message);
				return new CallState(ErrorMessages.Returns.InvalidRegexp);
			}
		}

		return await AttributeService.GetAttributePatternAsync(
			executor, targetObject, attrPattern, false, IAttributeService.AttributePatternMode.Wildcard) switch
		{
			SharpAttribute[] attributes => await EditMatchedAttributesAsync(parser, executor, targetObject, switches,
				attributes.ToList(), search, replace),
			Error<string> error => await NotifyService.NotifyAndReturn(executor.Object().DBRef, error.Value, error.Value,
				shouldNotify: true)
		};
	}

	/// <summary>Applies the edit to each attribute the pattern matched.</summary>
	private async ValueTask<Option<CallState>> EditMatchedAttributesAsync(IMUSHCodeParser parser, AnySharpObject executor,
		AnySharpObject targetObject, IEnumerable<string> switches, List<SharpAttribute> attrList, string search,
		string replace)
	{
		if (attrList.Count == 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditNoMatchingAttributesFound), executor);
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		// Preflight the entire wildcard match before evaluating replacements or writing any leaf.
		if (attrList.Any(attribute => attribute.IsUnreadable || attribute.StoredValue is { CanRewrite: false }))
		{
			const string message = "Stored markup cannot be edited safely; replace the attribute explicitly.";
			await NotifyService.Notify(executor, message, executor);
			return new CallState("#-1 " + message);
		}

		var hadErrors = false;
		int modifiedCount = 0;
		int unchangedCount = 0;
		var isRegexp = switches.Contains("REGEXP");
		var isFirst = switches.Contains("FIRST");
		var isCheck = switches.Contains("CHECK");
		var isQuiet = switches.Contains("QUIET");
		var isAll = switches.Contains("ALL");
		var isNoCase = switches.Contains("NOCASE");
		// do_edit's "- Set" line also needs !AreQuiet(player, thing) (src/set.c:936, :1163); the
		// /check preview does not, since nothing was set.
		var areQuiet = await targetObject.Object().AreQuietAsync(executor);

		foreach (var attr in attrList)
		{
			var attrName = attr.LongName!;
			var attrValue = attr.Value;
			var originalText = attrValue.ToPlainText();
			AttributeEdit edit;

			if (isRegexp)
			{
				(edit, var regexHadErrors) = await PerformRegexEdit(parser, originalText, search, replace, isAll, isNoCase);
				hadErrors |= regexHadErrors;
			}
			else
			{
				edit = AttributeEdit.Simple(originalText, search, replace, isFirst);
			}

			// edit_helper (src/set.c:917): an attribute counts as edited when the search matched, even if the
			// replacement leaves it as it was, and one that did not match is reported unless /quiet.
			if (!edit.Matched)
			{
				unchangedCount++;
				if (!isQuiet)
				{
					await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditAttributeUnchangedFormat), executor, attrName);
				}

				continue;
			}

			modifiedCount++;

			if (!isQuiet && !isCheck && !areQuiet)
			{
				await NotifyService.NotifyLocalizedMarkup(executor, nameof(ErrorMessages.Notifications.EditAttributeSetFormat), executor, MarkupText.Plain(attrName), edit.Shown);
			}
			else if (!isQuiet && isCheck)
			{
				// src/set.c:943 — /check shows the same line it would have set, and sets nothing.
				await NotifyService.NotifyLocalizedMarkup(executor, nameof(ErrorMessages.Notifications.EditAttributeSetFormat), executor, MarkupText.Plain(attrName), edit.Shown);
			}

			if (!isCheck)
			{
				await AttributeService.SetAttributeAsync(executor, targetObject, attrName, MarkupText.Plain(edit.Text));
			}
		}

		// src/set.c:1003 — only /quiet ends with a count, and it says the same under /check.
		if (isQuiet)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.EditQuietSummaryFormat), executor,
				modifiedCount, unchangedCount);
		}

		return new CallState(string.Empty) { HadErrors = hadErrors };
	}

	/// <summary>
	/// Perform regex replacement with evaluation: PennMUSH's <c>do_edit_regexp</c> (<c>src/set.c</c>).
	/// Each replacement is evaluated inside a regexp capture context holding its match, and the capture
	/// text is never pasted into the replacement.
	/// </summary>
	private async ValueTask<(AttributeEdit Edit, bool HadErrors)> PerformRegexEdit(IMUSHCodeParser parser, string text,
		string pattern, string replaceTemplate, bool all, bool nocase)
	{
		var hadErrors = false;
		Match[] matches = [];
		var replacements = Array.Empty<string>();
		var firstEvaluated = 0;
		var captures = new RegexpCaptureFrame(parser.CurrentState.CurrentEvaluation);
		parser.CurrentState.RegexRegisters.Push(captures);
		try
		{
			var options = RegexOptions.None;
			if (nocase)
			{
				options |= RegexOptions.IgnoreCase;
			}

			var regex = SoftcodeRegex.Create(pattern, options);

			if (all)
			{
				// Evaluated last match first, as the replacements may have side effects; spliced once.
				matches = regex.Matches(text).ToArray();
				replacements = new string[matches.Length];
				firstEvaluated = matches.Length;
				for (var i = matches.Length - 1; i >= 0; i--)
				{
					var replacement = await EvaluateRegexReplacement(parser, captures, regex, matches[i], replaceTemplate, text);
					hadErrors |= replacement.HadErrors;
					replacements[i] = replacement.Message.ToPlainText();
					firstEvaluated = i;
				}

				return (AttributeEdit.Spliced(text, matches, replacements, firstEvaluated), hadErrors);
			}
			else
			{
				var match = regex.Match(text);
				if (!match.Success)
				{
					return (AttributeEdit.Unmatched(text), hadErrors);
				}

				var replacement = await EvaluateRegexReplacement(parser, captures, regex, match, replaceTemplate, text);
				hadErrors |= replacement.HadErrors;
				return (AttributeEdit.Spliced(text, [match], [replacement.Message.ToPlainText()], 0), hadErrors);
			}
		}
		catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
		{
			// Same answer as an unusable pattern: the text keeps only the replacements evaluated before the failure.
			return (AttributeEdit.Spliced(text, matches, replacements, firstEvaluated), hadErrors);
		}
		catch (ArgumentException)
		{
			return (AttributeEdit.Spliced(text, matches, replacements, firstEvaluated), hadErrors);
		}
		finally
		{
			parser.CurrentState.RegexRegisters.TryPop(out _);
		}
	}

	/// <summary>
	/// The replacement for one match, evaluated with that match as the innermost regexp context.
	/// </summary>
	private static async ValueTask<CallState> EvaluateRegexReplacement(IMUSHCodeParser parser,
		RegexpCaptureFrame captures, Regex regex, Match match, string template, string text)
	{
		captures.Fill(regex, match, MarkupText.Plain(text));

		var evaluatedReplacement = await parser.FunctionParse(MarkupText.Plain(template));
		return new CallState(evaluatedReplacement?.Message.ToPlainText() ?? string.Empty)
		{ HadErrors = evaluatedReplacement?.HadErrors == true };
	}

}
