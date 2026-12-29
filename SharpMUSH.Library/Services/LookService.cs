using System.Runtime.InteropServices;
using System.Text;
using Mediator;
using SharpMUSH.Configuration;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;

namespace SharpMUSH.Library.Services;

public class LookService(
	IMediator mediator,
	IAttributeService attributeService,
	INotifyService notifyService,
	IPermissionService permissionService,
	IDidItService didItService,
	IConnectionService connectionService,
	IRealityPolicy reality,
	ILocalizationService localizationService,
	IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions> configuration) : ILookService
{
	public async ValueTask<CallState> LookRoom(
		IMUSHCodeParser parser,
		AnySharpObject looker,
		AnyOptionalSharpObject viewing,
		LookKey key,
		bool lookOutside = false)
	{
		// look_room (look.c:461): NOTHING is shown nothing.
		if (viewing is not AnySharpObject realViewing)
		{
			return CallState.Empty;
		}

		// Deviation from PennMUSH: the reality layer has no Penn counterpart. A room the looker
		// cannot perceive answers as no match rather than as a room with nothing in it.
		if (!await reality.CanPerceiveAsync(looker.Object().DBRef, realViewing.Object().DBRef))
		{
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		var look = await BeginLookAsync(parser, looker, realViewing, key, lookOutside);

		var description = await ResolveDescriptionAsync(look);
		var formattedName = await FormatNameAsync(look);
		var formattedDesc = await FormatDescriptionAsync(look, description);

		await ShowNameAndDescriptionAsync(look, formattedName, formattedDesc);
		await RunDescribeTriadAsync(look, description);
		await RunRoomLockTriadAsync(look);
		await ShowContentsAndExitsAsync(look);
		await LookThroughExitAsync(look);

		return new CallState(look.ViewingObject.DBRef.ToString());
	}

	/// <summary>Everything one look decides up front about what it will show.</summary>
	private sealed record Look(
		IMUSHCodeParser Parser,
		AnySharpObject Looker,
		AnySharpObject Viewing,
		SharpObject ViewingObject,
		LookKey Key,
		AnySharpObject God,
		bool LookThroughExit,
		bool Terse,
		bool ShowDescription,
		bool ViewingFromInside,
		bool TryIdesc,
		bool Halted);

	/// <summary>
	/// The description a look shows before any format attribute: its text, the attribute it came from
	/// (none for the "nothing special" fallback), whether that was @idescribe, and whether it was the
	/// reality layer's own attribute.
	/// </summary>
	private readonly record struct Description(MString Base, string? AttributeName, bool UsedIdesc, bool Custom);

	private async ValueTask<Look> BeginLookAsync(
		IMUSHCodeParser parser,
		AnySharpObject looker,
		AnySharpObject viewing,
		LookKey key,
		bool lookOutside)
	{
		var viewingObject = viewing.Object();

		// LOOK_CLOUDYTRANS (externs.h:248) is the mask of both transparent-exit bits, and look.c:458
		// derives "am I looking through an exit" from either of them being set.
		var lookThroughExit = key.HasFlag(LookKey.Trans) || key.HasFlag(LookKey.Cloudy);

		// look.c:492 and look.c:503: an automatic look — the one a mover gets on arrival — shows a
		// Terse() looker no description at all: one whose owner is a TERSE player, or a TERSE thing
		// (dbdefs.h:91).
		var terse = key.HasFlag(LookKey.Auto) && await IsTerseAsync(looker);

		// look.c:492 for a container viewed from inside, look.c:503-504 for a room: LOOK_TRANS puts
		// the description back even when the look is coming through an exit.
		var showDescription = viewing.IsRoom
			? (!lookThroughExit && !terse) || key.HasFlag(LookKey.Trans)
			: !terse;

		var lookerLocation = looker is SharpRoom ? null : await looker.Where();
		var viewingFromInside = lookerLocation != null
			&& lookerLocation.Object().DBRef == viewingObject.DBRef;

		var god = await HelperFunctions.GetGod(mediator);

		// @idescribe is only used for players and things; rooms and exits always use @describe
		// (help @idescribe). Inside formats are discovered independently of @idescribe, however:
		// a present @idescformat formats the fallback @describe too.
		var tryIdesc = viewingFromInside && !lookOutside
			&& (viewing.IsPlayer || viewing.IsThing);

		return new Look(parser, looker, viewing, viewingObject, key, god,
			lookThroughExit, terse, showDescription, viewingFromInside, tryIdesc,
			await viewing.HasFlag("HALT", ExecutionBudget.CurrentToken));
	}

	/// <summary>
	/// Whether the built-in look stands in for <paramref name="formatAttributeName"/>. The formats a type
	/// ancestor carries (the Ancestor Room's <c>NAMEFORMAT</c> and <c>DESCFORMAT</c>) are SharpMUSH's
	/// built-in look written as softcode, and PennMUSH shows its built-in look for a halted room too.
	/// A halted object runs none of its softcode, so such a format would show as its own code; the look
	/// uses the default instead. A format on the object itself or its @parents still shows unevaluated,
	/// as in PennMUSH.
	/// </summary>
	private async ValueTask<bool> SkipsFormatAsync(Look look, string formatAttributeName)
	{
		if (!look.Halted)
		{
			return false;
		}

		var walk = new InheritanceWalk(await look.Viewing.Ancestor(configuration),
			(int)configuration.CurrentValue.Limit.MaxParents);
		var found = await mediator.CreateStream(
				new GetAttributeWithInheritanceQuery(look.ViewingObject.DBRef, formatAttributeName.Split('`'), true, walk),
				ExecutionBudget.CurrentToken)
			.FirstOrDefaultAsync(ExecutionBudget.CurrentToken);

		// The ancestor's formats are the built-in look however they are reached: through the type
		// ancestor, through an @parent set to the ancestor itself, or when looking at the ancestor.
		return found is not null
			&& (found.Source == AttributeSource.Ancestor
				|| look.Viewing.TypeAncestor(configuration) is { } ancestor && found.SourceObject.SameObjectAs(ancestor));
	}

	private async ValueTask<Description> ResolveDescriptionAsync(Look look)
	{
		var layerDescription = await LayerDescriptionAttributeAsync(look);
		var custom = layerDescription is not null;

		if (!look.ShowDescription)
		{
			return new Description(MarkupText.Empty, layerDescription, UsedIdesc: false, custom);
		}

		var description = custom
			? new Description(MarkupText.Empty, layerDescription, UsedIdesc: false, Custom: true)
			: await StoredDescriptionAsync(look);

		if (description.AttributeName is not { } attributeName)
		{
			return description;
		}

		var evaluated = await look.Parser.With(
			state => state with { Enactor = look.Looker.Object().DBRef },
			lookParser => attributeService.EvaluateAttributeFunctionAsync(
				lookParser, look.Looker, look.Viewing, attributeName,
				new Dictionary<string, CallState>(), evalParent: true, ignorePermissions: !custom));

		return description with { Base = evaluated };
	}

	/// <summary>
	/// Deviation from PennMUSH: a reality layer may name its own description attribute, which
	/// takes precedence over @idescribe and @describe alike. Unlike those it is read as the
	/// looker, so the attribute's own permissions still apply.
	/// </summary>
	private ValueTask<string?> LayerDescriptionAttributeAsync(Look look) =>
		LayerDescriptionAttributeAsync(look.Looker, look.Viewing);

	private async ValueTask<string?> LayerDescriptionAttributeAsync(AnySharpObject looker, AnySharpObject viewing)
	{
		var layerDescription = await reality.DescriptionAttributeAsync(looker.Object().DBRef, viewing.Object().DBRef);
		if (layerDescription is null)
		{
			return null;
		}

		var layerAttribute = await attributeService.GetAttributeAsync(looker, viewing, layerDescription,
			IAttributeService.AttributeMode.Read, true);

		return layerAttribute is SharpAttribute[] layerChain
			&& await permissionService.CanExecuteAttribute(looker, viewing, layerChain)
				? layerDescription
				: null;
	}

	public async ValueTask<string> RoomDescriptionAttributeAsync(AnySharpObject looker, AnySharpObject room) =>
		await LayerDescriptionAttributeAsync(looker, room) ?? "DESCRIBE";

	/// <summary>
	/// @idescribe from inside a player or thing when it has one, else @describe, else the fallback text. A room,
	/// or a container looked at from inside, has none (look_room passes no default, src/look.c:494-505).
	/// </summary>
	private async ValueTask<Description> StoredDescriptionAsync(Look look)
	{
		if (look.TryIdesc
				&& await attributeService.GetAttributeAsync(look.God, look.Viewing, "IDESCRIBE",
					IAttributeService.AttributeMode.Read, true) is SharpAttribute[] idescChain)
		{
			// A blank @idescribe is meaningful (help @idescribe suggests it to trigger
			// @aidescribe without text), so an empty value stays empty here.
			return new Description(idescChain.Last().Value, "IDESCRIBE", UsedIdesc: true, Custom: false);
		}

		return await attributeService.GetAttributeAsync(look.God, look.Viewing, "DESCRIBE",
				IAttributeService.AttributeMode.Read, true) is SharpAttribute[] descChain
			? new Description(descChain.Last().Value, "DESCRIBE", UsedIdesc: false, Custom: false)
			: new Description(look.Viewing.IsRoom || look.ViewingFromInside
				? MarkupText.Empty
				: MarkupText.Plain("You see nothing special."), null, UsedIdesc: false, Custom: false);
	}

	private async ValueTask<MString> FormatNameAsync(Look look)
	{
		// look.c:469-489: unparse_room, and so @nameformat with it, is skipped entirely when the look
		// arrives through a transparent exit.
		if (look.LookThroughExit)
		{
			return MarkupText.Empty;
		}

		// unparse_room (src/unparse.c:71) obeys MYOPIC, and shows the dbref only to a looker real_unparse
		// lets see it.
		var defaultFormattedName = await look.Looker.IsMyopic()
			? await Names.UnparseNameAsync(look.Viewing, MonikerPlace.Look)
			: await MessageFormatting.UnparseObjectMStringAsync(permissionService, look.Looker, look.Viewing,
				connectionService, await Names.UnparseNameAsync(look.Viewing, MonikerPlace.Look));

		if (!look.Viewing.IsRoom || !look.ViewingFromInside)
		{
			return defaultFormattedName;
		}

		var nameFormatArgs = CallbackArguments.Of(
			("object", look.ViewingObject.DBRef.ToString()),
			("name", defaultFormattedName));

		if (await SkipsFormatAsync(look, "NAMEFORMAT"))
		{
			return defaultFormattedName;
		}

		return await EvaluateLookFormatAsync(look, "NAMEFORMAT", nameFormatArgs, defaultFormattedName);
	}

	/// <summary>
	/// <c>fetch_ufun_attrib(..., UFUN_IGNORE_PERMS | UFUN_REQUIRE_ATTR)</c> (<c>unparse.c:185</c>,
	/// <c>look.c:99</c>, <c>look.c:241</c>): only a missing format gives the default. A format that is
	/// there is shown as it evaluates, so one that evaluates to nothing shows nothing.
	/// </summary>
	private async ValueTask<MString> EvaluateLookFormatAsync(Look look, string formatAttributeName,
		Dictionary<string, CallState> formatArgs, MString defaultValue)
	{
		// After a tripped limit the format would show its code, as AttributeHelpers.EvaluateFormatAttribute says.
		if (look.Parser.CurrentState.LimitExceeded?.IsExceeded == true
				|| await attributeService.GetAttributeAsync(look.God, look.Viewing, formatAttributeName,
					IAttributeService.AttributeMode.Read, true) is not SharpAttribute[])
		{
			return defaultValue;
		}

		return await AttributeHelpers.EvaluateFormatAttribute(
			attributeService, look.Parser, look.Looker, look.Viewing, formatAttributeName,
			formatArgs, MarkupText.Empty);
	}

	private async ValueTask<MString> FormatDescriptionAsync(Look look, Description description)
	{
		if (!look.ShowDescription)
		{
			return description.Base;
		}

		var formatAttrName = look.TryIdesc ? "IDESCFORMAT" : "DESCFORMAT";
		var formatAttribute = await attributeService.GetAttributeAsync(
			look.God, look.Viewing, formatAttrName, IAttributeService.AttributeMode.Read, true);

		if (look.TryIdesc && !description.UsedIdesc && formatAttribute.IsNone)
		{
			formatAttrName = "DESCFORMAT";
			formatAttribute = await attributeService.GetAttributeAsync(
				look.God, look.Viewing, formatAttrName, IAttributeService.AttributeMode.Read, true);
		}

		// As in AttributeHelpers.EvaluateFormatAttribute: after a tripped limit the format would show its code.
		if (!formatAttribute.IsAttribute || look.Parser.CurrentState.LimitExceeded?.IsExceeded == true
				|| await SkipsFormatAsync(look, formatAttrName))
		{
			return description.Base;
		}

		var descFormatArgs = description.AttributeName is null
			? []
			: CallbackArguments.Of(("description", description.Base));

		return await look.Parser.With(
			state => state with { Enactor = look.Looker.Object().DBRef },
			lookParser => attributeService.EvaluateAttributeFunctionAsync(
				lookParser, look.Looker, look.Viewing, formatAttrName,
				descFormatArgs, evalParent: true, ignorePermissions: true));
	}

	private async ValueTask ShowNameAndDescriptionAsync(Look look, MString formattedName, MString formattedDesc)
	{
		// notify_anything (notify.c:1033) sends nothing for an empty line.
		if (!look.LookThroughExit && formattedName.Length > 0)
		{
			await notifyService.Notify(look.Looker, formattedName, look.Looker);
		}

		if (look.ShowDescription && formattedDesc.Length > 0)
		{
			await notifyService.Notify(look.Looker, formattedDesc, look.Looker);
		}
	}

	private async ValueTask RunDescribeTriadAsync(Look look, Description description)
	{
		// look.c:496 and look.c:507: the describe triad carries an o-message and an action, never a
		// message back to the looker — look_description has already shown that. The @idescformat and
		// @descformat fallbacks of the inside view run no triad at all.
		var oDescribeAttribute = look.TryIdesc ? description.UsedIdesc ? "OIDESCRIBE" : null : "ODESCRIBE";
		var aDescribeAttribute = look.TryIdesc ? description.UsedIdesc ? "AIDESCRIBE" : null : "ADESCRIBE";

		if (look.ShowDescription && oDescribeAttribute is not null)
		{
			await didItService.DidIt(look.Parser, new DidItRequest(
				Player: look.Looker,
				Thing: look.Viewing,
				OWhat: oDescribeAttribute,
				AWhat: aDescribeAttribute));
		}
	}

	private async ValueTask RunRoomLockTriadAsync(Look look)
	{
		if (!look.Viewing.IsRoom || look.LookThroughExit)
		{
			return;
		}

		// look.c:510-526: a terse automatic look gets only the o-message and the action of whichever
		// side of the basic lock it landed on; anyone else gets the whole triad, or fail_lock.
		var passes = await permissionService.PassesLock(look.Looker, look.Viewing, LockType.Basic);

		if (look.Terse)
		{
			await didItService.DidIt(look.Parser, new DidItRequest(
				Player: look.Looker,
				Thing: look.Viewing,
				OWhat: passes ? "OSUCCESS" : "OFAILURE",
				AWhat: passes ? "ASUCCESS" : "AFAILURE"));
		}
		else if (passes)
		{
			await didItService.DidIt(look.Parser, new DidItRequest(
				Player: look.Looker,
				Thing: look.Viewing,
				What: "SUCCESS",
				OWhat: "OSUCCESS",
				AWhat: "ASUCCESS"));
		}
		else
		{
			await didItService.FailLock(look.Parser, look.Looker, look.Viewing, LockType.Basic);
		}
	}

	private async ValueTask ShowContentsAndExitsAsync(Look look)
	{
		// look.c:528-530: LOOK_NOCONTENTS drops the contents, and so does a look through an exit that
		// is both cloudy and transparent.
		var showContents = !look.Key.HasFlag(LookKey.NoContents)
			&& !(look.Key.HasFlag(LookKey.Trans) && look.Key.HasFlag(LookKey.Cloudy));

		AnySharpContainer? container = look.Viewing switch
		{
			SharpPlayer player => player,
			SharpRoom room => room,
			SharpThing thing => thing,
			_ => null
		};

		// An opaque container shows no contents from outside.
		var showInventory = showContents
			&& container is not null
			&& !(await look.Viewing.IsOpaque());

		// look.c:531-533: look_exits is called independently of look_contents, gated only on the look
		// not arriving through an exit. LOOK_NOCONTENTS and an opaque container do not silence it.
		var showExits = look.Viewing.IsRoom && !look.LookThroughExit;

		if (container is null || !(showInventory || showExits))
		{
			return;
		}

		var (visibleContents, visibleExits) = await VisibleContentsAsync(look, container);

		// look.c look_contents/look_exits: a CONFORMAT or EXITFORMAT runs even when the list is empty, so
		// it can say so; only the built-in listing is skipped when there is nothing to list.
		if (showInventory && (visibleContents.Count > 0 || await HasFormatAsync(look, "CONFORMAT")))
		{
			await ShowContentsAsync(look, visibleContents);
		}

		if (showExits && (visibleExits.Count > 0 || await HasFormatAsync(look, "EXITFORMAT")))
		{
			await ShowExitsAsync(look, visibleExits);
		}
	}

	private async ValueTask<bool> HasFormatAsync(Look look, string formatAttributeName)
		=> (await attributeService.GetAttributeAsync(look.God, look.Viewing, formatAttributeName,
			IAttributeService.AttributeMode.Read, true)).IsAttribute
			&& !await SkipsFormatAsync(look, formatAttributeName);

	/// <summary>
	/// What the looker can see in the container, split into exits and everything else. Each content
	/// keeps the flags the visibility check read, which a See_All listing shows.
	/// </summary>
	private async ValueTask<(List<SeenContent> Contents, List<AnySharpContent> Exits)> VisibleContentsAsync(
		Look look, AnySharpContainer container)
	{
		var allContents = mediator.CreateStream(new GetContentsQuery(container), ExecutionBudget.CurrentToken);

		var visibleContents = new List<SeenContent>();
		var visibleExits = new List<AnySharpContent>();

		var canSeeContent = await WorldVisibility.CreateFlagScanAsync(
			look.Looker, look.Viewing, reality, connectionService, ExecutionBudget.CurrentToken);
		var lookerRef = look.Looker.Object().DBRef;
		await foreach (var item in allContents.WithCancellation(ExecutionBudget.CurrentToken))
		{
			// predicat.c:338-344 (can_see): "your own body isn't listed in a 'look'".
			if (item.Object().DBRef == lookerRef
					|| await canSeeContent(item, ExecutionBudget.CurrentToken) is not SharpObjectFlag[] flags)
			{
				continue;
			}

			if (item.IsExit) visibleExits.Add(item);
			else visibleContents.Add(new SeenContent(item, flags));
		}

		return (visibleContents, visibleExits);
	}

	/// <summary>
	/// What the looker can do with a content by name: look at it, and pick up a thing beside them or drop one they carry.
	/// Contents of anything else, seen from outside it, have none. The name is escaped, because <c>get</c> evaluates
	/// its argument.
	/// </summary>
	private static CommandChoice[]? ContentChoices(Look look, AnySharpContent item)
	{
		var name = SoftcodeDecomposer.SoftcodeSpecial().Replace(item.Object().Name, @"\$0");
		var lookAt = new CommandChoice("Look", $"look {name}");
		if (look.ViewingFromInside)
		{
			return item.IsPlayer ? [lookAt] : [lookAt, new CommandChoice("Get", $"get {name}")];
		}

		return look.ViewingObject.DBRef == look.Looker.Object().DBRef
			? [lookAt, new CommandChoice("Drop", $"drop {name}")]
			: null;
	}

	private static MarkupText AsMenu(MarkupText name, CommandChoice[]? choices)
		=> choices is null ? name : ServerLayout.CommandMenu(name, choices);

	/// <summary>A content the looker can see, with its own flags as the visibility check read them.</summary>
	private readonly record struct SeenContent(AnySharpContent Item, SharpObjectFlag[] Flags);

	private async ValueTask ShowContentsAsync(Look look, List<SeenContent> visibleContents)
	{
		var contentDbrefs = new StringBuilder();
		var contentNames = new StringBuilder();
		var contentsLabel = look.Viewing.IsRoom ? "Contents:" : "Carrying:";

		// PennMUSH: wizards/see_all see Name(#dbrefFlags), mortals see plain Name
		// The flag view is needed only for the Name(#dbrefFlags) form.
		// unparse_object_myopic (look.c:261): a MYOPIC looker sees plain names too.
		var flagView = await look.Looker.IsSee_All() && !await look.Looker.IsMyopic()
			? await FlagView.ForAsync(look.Looker, connectionService)
			: null;

		// One item at a time into one text: plain stretches accumulate and only each hilighted name is a
		// part of its own. A MarkupText per line joined at the end held every line twice and built each
		// name's markup again.
		var plain = new StringBuilder(contentsLabel);
		var parts = new List<MarkupText>(flagView is null ? 0 : visibleContents.Count * 2 + 1);
		foreach (var seen in visibleContents)
		{
			var obj = seen.Item.Object();
			if (contentDbrefs.Length > 0)
			{
				contentDbrefs.Append(' ');
				contentNames.Append('|');
			}
			contentDbrefs.Append('#').Append(obj.DBRef.Number);
			contentNames.Append(obj.Name);

			plain.Append('\n');
			var choices = ContentChoices(look, seen.Item);
			if (flagView is null)
			{
				var name = await Names.NameAsync(seen.Item.WithRoomOption(), MonikerPlace.Look);
				if (name.Runs.Length == 0 && choices is null)
				{
					plain.Append(obj.Name);
					continue;
				}

				parts.Add(MarkupText.Plain(plain.ToString()));
				parts.Add(AsMenu(name.Runs.Length == 0 ? MarkupText.Plain(obj.Name) : name, choices));
				plain.Clear();
				continue;
			}

			var flags = new ObjectFlagSet(obj.DBRef, seen.Flags, await obj.Grants.WithCancellation(ExecutionBudget.CurrentToken));
			var symbols = await MessageFormatting.FlagSymbolsAsync(obj, flagView, flags);
			parts.Add(MarkupText.Plain(plain.ToString()));
			parts.Add(AsMenu(await Names.UnparseNameAsync(seen.Item.WithRoomOption(), MonikerPlace.Look), choices));
			plain.Clear().Append("(#").Append(obj.DBRef.Number).Append(symbols).Append(')');
		}
		parts.Add(MarkupText.Plain(plain.ToString()));
		var defaultContents = visibleContents.Count == 0
			? MarkupText.Empty
			: MarkupText.Concat(CollectionsMarshal.AsSpan(parts));

		var formattedContents = await HasFormatAsync(look, "CONFORMAT")
			? await EvaluateLookFormatAsync(look, "CONFORMAT", CallbackArguments.Of(
				("contents", contentDbrefs.ToString()),
				("names", contentNames.ToString()),
				("entries", FormatEntries(defaultContents, contentsLabel))), defaultContents)
			: defaultContents;

		if (formattedContents.Length > 0)
		{
			await notifyService.Notify(look.Looker, formattedContents, look.Looker);
		}
	}

	/// <summary>
	/// The lines of the built-in contents list without its heading, separated by <c>|</c> as the names are: what a
	/// CONFORMAT gets as <c>%&lt;entries&gt;</c>. Neither a name nor a flag letter can hold a <c>|</c>.
	/// </summary>
	private static MString FormatEntries(MString contentsList, string heading)
		=> contentsList.Length <= heading.Length + 1
			? MarkupText.Empty
			: MarkupText.Join(MarkupText.Plain("|"), contentsList.Substring(heading.Length + 1).Split("\n"));

	private async ValueTask ShowExitsAsync(Look look, List<AnySharpContent> visibleExits)
	{
		var exitDbrefs = string.Join(" ", visibleExits.Select(x => $"#{x.Object().DBRef.Number}"));
		var exitFormatArgs = CallbackArguments.Of(("exits", exitDbrefs));

		var isTransparent = await look.Viewing.IsTransparent();
		var defaultExits = visibleExits.Count == 0
			? MarkupText.Empty
			: isTransparent
			? await TransparentExitListAsync(look.Looker, visibleExits)
			: MarkupText.Concat(MarkupText.Plain("Obvious exits:\n"), ExitList(await ExitLinksAsync(visibleExits)));

		var formattedExits = await SkipsFormatAsync(look, "EXITFORMAT")
			? defaultExits
			: await EvaluateLookFormatAsync(look, "EXITFORMAT", exitFormatArgs, defaultExits);

		if (formattedExits.Length == 0)
		{
			return;
		}

		if (formattedExits == defaultExits && isTransparent)
		{
			await NotifyTransparentExitsAsync(look.Looker, visibleExits);
		}
		else
		{
			await notifyService.Notify(look.Looker, formattedExits, look.Looker);
		}
	}

	/// <summary>
	/// An opaque room's exit names: <c>North, East, and West</c> while <c>comma_exit_list</c> is on, else
	/// <c>North  East  West</c>, two spaces apart (PennMUSH <c>look_exits</c>, <c>src/look.c</c>).
	/// </summary>
	private MString ExitList(List<MString> links) => ExitList(links, configuration.CurrentValue.Cosmetic.CommaExitList);

	internal static MString ExitList(List<MString> links, bool commaExitList)
		=> commaExitList
			? MessageFormatting.FormatMStringsWithOxfordComma(links)
			: MarkupText.Join(MarkupText.Plain("  "), links);

	/// <summary>A transparent room's exits, one per line, each with where it leads unless it is opaque.</summary>
	private async ValueTask<MString> TransparentExitListAsync(AnySharpObject looker, List<AnySharpContent> visibleExits)
	{
		string? lookerLocale = null;
		var firstConnection = await connectionService.Get(looker.Object().DBRef).FirstOrDefaultAsync();
		firstConnection?.Metadata.TryGetValue("Locale", out lookerLocale);

		var exitParts = new List<MString>();
		foreach (var exit in visibleExits)
		{
			var destName = await DestinationNameAsync(exit);
			var exitMString = await ExitLinkAsync(exit);

			exitParts.Add(await exit.WithRoomOption().IsOpaque()
				? exitMString
				: FormatExitNameToDestination(exitMString, destName, lookerLocale));
		}

		return MarkupText.Join(MarkupText.NewLine, exitParts);
	}

	/// <summary>Sends a transparent room's exits one line at a time, in the looker's own locale.</summary>
	private async ValueTask NotifyTransparentExitsAsync(AnySharpObject looker, List<AnySharpContent> visibleExits)
	{
		foreach (var exit in visibleExits)
		{
			var destName = await DestinationNameAsync(exit);
			var exitMString = await ExitLinkAsync(exit);

			if (await exit.WithRoomOption().IsOpaque())
			{
				await notifyService.Notify(looker, exitMString, looker);
			}
			else
			{
				await notifyService.NotifyLocalizedMarkup(
					looker,
					nameof(ErrorMessages.Notifications.ExitNameToDestFormat),
					looker,
					exitMString,
					MarkupText.Plain(destName));
			}
		}
	}

	/// <summary>
	/// look_simple (look.c:430-440): an exit set TRANSPARENT or CLOUDY is looked through, after its
	/// own name and description, at the room it leads to. CLOUDY alone under LOOK_NOCONTENTS would
	/// show nothing there, so it is not looked at all.
	/// </summary>
	private async ValueTask LookThroughExitAsync(Look look)
	{
		if (look.Viewing is not SharpExit exit)
		{
			return;
		}

		var throughKey = look.Key;
		if (await look.Viewing.IsTransparent()) throughKey |= LookKey.Trans;
		if (await look.Viewing.IsCloudy()) throughKey |= LookKey.Cloudy;
		var through = throughKey & (LookKey.Trans | LookKey.Cloudy);

		if (through != 0
				&& (!throughKey.HasFlag(LookKey.NoContents) || through != LookKey.Cloudy)
				&& await ExitLookDestinationAsync(look.God, look.Looker, exit) is AnySharpContainer beyond)
		{
			await LookRoom(look.Parser, look.Looker, beyond.WithExitOption().WithNoneOption(), throughKey);
		}
	}

	/// <summary>
	/// Where look_simple looks through an exit (<c>look.c:437-440</c>): the looker's own home for an exit
	/// linked to HOME, the stored destination otherwise, and nowhere for a variable or unlinked exit.
	/// SharpMUSH records HOME and variable links in <c>_LINKTYPE</c> rather than in the destination.
	/// </summary>
	private async ValueTask<AnyOptionalSharpContainer> ExitLookDestinationAsync(
		AnySharpObject god, AnySharpObject looker, AnySharpContent exit)
	{
		var linkType = await attributeService.GetAttributeAsync(god, exit.WithRoomOption(), "_LINKTYPE",
			IAttributeService.AttributeMode.Read, false) is SharpAttribute[] { Length: > 0 } chain
			? chain[0].Value.ToPlainText().Trim().ToLowerInvariant()
			: string.Empty;

		return linkType switch
		{
			"variable" => new None(),
			"home" => looker.AsOptionalContent is AnySharpContent lookerContent ? await lookerContent.Home() : new None(),
			_ => await exit.Home()
		};
	}

	private static async ValueTask<string> DestinationNameAsync(AnySharpContent exit)
		=> exit is SharpExit linked && await linked.Home.WithCancellation(CancellationToken.None) is AnySharpContainer destination
			? destination.Object().Name
			: "*UNLINKED*";

	/// <summary>
	/// An exit name as a command link that walks through it. The renderer writes it in the client's own
	/// dialect — <c>&lt;A XCH_CMD&gt;</c> for Pueblo, <c>&lt;SEND HREF&gt;</c> for MXP, a clickable anchor
	/// in the portal — and as the bare name for everyone else. The first alias (before ';') is the
	/// command; every alias, pipe-delimited, is the hint, which BeipMU offers as a right-click menu.
	/// </summary>
	private async ValueTask<MString> ExitLinkAsync(AnySharpContent exit)
	{
		var aliases = exit.Object().Name.Split(';');
		var command = aliases[0];
		var hint = aliases.Length > 1 ? string.Join("|", aliases) : $"Go {command}";
		return MarkupText.Wrap(
			AnsiMarkup.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: hint),
			await Names.NameAsync(exit.WithRoomOption(), MonikerPlace.Look, command));
	}

	private async ValueTask<List<MString>> ExitLinksAsync(List<AnySharpContent> exits)
	{
		var links = new List<MString>(exits.Count);
		foreach (var exit in exits)
		{
			links.Add(await ExitLinkAsync(exit));
		}
		return links;
	}

	private NameFormatter Names => new(attributeService, configuration);

	private MString FormatExitNameToDestination(MString exitName, string destName, string? locale = null)
	{
		var template = localizationService.Get(nameof(ErrorMessages.Notifications.ExitNameToDestFormat), locale)
			?? ErrorMessages.Notifications.ExitNameToDestFormat;
		return MarkupTemplateFormatter.Format(template, exitName, MarkupText.Plain(destName));
	}

	/// <summary>dbdefs.h <c>Terse(x)</c>: the object's owner is a TERSE player, or it is itself a TERSE thing.</summary>
	private static async ValueTask<bool> IsTerseAsync(AnySharpObject looker)
	{
		if (looker.IsThing && await looker.HasFlag("TERSE"))
		{
			return true;
		}

		AnySharpObject owner = await looker.Object().Owner.WithCancellation(CancellationToken.None);
		return await owner.HasFlag("TERSE");
	}
}
