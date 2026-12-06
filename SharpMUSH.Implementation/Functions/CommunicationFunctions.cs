using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	private ValueTask<CallState> RunEmitFunction(IMUSHCodeParser parser, EmitScope scope, bool noSpoof)
	{
		var args = parser.CurrentState.ArgumentList;
		var messageIndex = scope is EmitScope.Immediate or EmitScope.Outermost ? 0 : 1;
		return CommunicationService.EmitAsync(parser, EmitHelpers.Create(scope,
			messageIndex == 0 ? "" : args["0"].Message.ToPlainText(), args[messageIndex.ToString()].Message,
			list: scope != EmitScope.Zone, silent: scope is EmitScope.Private or EmitScope.Room, noSpoof, inferPorts: true));
	}


	[SharpFunction(Name = "emit", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> Emit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Immediate, false);

	[SharpFunction(Name = "lemit", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> LocationEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Outermost, false);

	private const int MaxFunctionArguments = 10;

	[SharpFunction(Name = "message", MinArgs = 3, MaxArgs = 14, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["object", "recipient", "message"])]
	public async ValueTask<CallState> Message(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var orderedArgs = parser.CurrentState.ArgumentsOrdered;
		var recipients = orderedArgs["0"];
		var defmsg = orderedArgs["1"];
		var objectAndAttribute = orderedArgs["2"];
		var inBetweenArgs = orderedArgs.Skip(3).Take(MaxFunctionArguments)
			.Select((kvp, idx) => new KeyValuePair<string, CallState>(idx.ToString(), kvp.Value));

		var switchesText = parser.CurrentState.ArgumentList.TryGet(13, out var switchArg)
			? (await switchArg.ParsedMessage())?.ToPlainText() ?? ""
			: "";
		var switchesList = switchesText.Split(' ', StringSplitOptions.RemoveEmptyEntries);

		var isRemit = switchesList.Contains("remit", StringComparer.OrdinalIgnoreCase);
		var isOemit = switchesList.Contains("oemit", StringComparer.OrdinalIgnoreCase);
		var isNospoof = switchesList.Contains("nospoof", StringComparer.OrdinalIgnoreCase);
		var isSpoof = switchesList.Contains("spoof", StringComparer.OrdinalIgnoreCase);

		if (MessageHelpers.SpeechOf(switchesList) is not MessageSpeech speech)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.MessageOneSpeechKind), executor);
			return new CallState(ErrorMessages.Returns.TooManySwitches);
		}

		var result = await MessageHelpers.ProcessMessageAsync(
			parser, Mediator, LocateService, AttributeService, NotifyService,
			PermissionService, CommunicationService, LockService, DidItService, executor,
			recipients.Message, defmsg.Message, objectAndAttribute.Message.ToPlainText(),
			inBetweenArgs, isRemit, isOemit, isNospoof, isSpoof, isSilent: true, speech, tellRefusal: false);

		// A refusal (a format attribute the executor may not read, an object it cannot find) is the answer.
		return result.Message?.ToPlainText().StartsWith("#-") == true
			? result
			: CallState.Empty with { HadErrors = result.HadErrors };
	}

	[SharpFunction(Name = "nsemit", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> NoSpoofEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Immediate, true);

	[SharpFunction(Name = "nslemit", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> NoSpoofLocationEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Outermost, true);

	[SharpFunction(Name = "nsoemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> NoSpoofOmitEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Omit, true);

	[SharpFunction(Name = "nspemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["target", "message"])]
	public async ValueTask<CallState> NoSpoofPrivateEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Private, true);

	[SharpFunction(Name = "nsprompt", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["target", "message"])]
	public async ValueTask<CallState> NoSpoofPrompt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Prompt, true);

	[SharpFunction(Name = "nsremit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["room", "message"])]
	public async ValueTask<CallState> NoSpoofRoomEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Room, true);

	[SharpFunction(Name = "nszemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["zone", "message"])]
	public async ValueTask<CallState> NoSpoofZoneEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Zone, true);

	[SharpFunction(Name = "oemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["message"])]
	public async ValueTask<CallState> OmitEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Omit, false);

	[SharpFunction(Name = "pemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["target", "message"])]
	public async ValueTask<CallState> PrivateEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Private, false);


	[SharpFunction(Name = "prompt", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["target", "message"])]
	public async ValueTask<CallState> Prompt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Prompt, false);

	[SharpFunction(Name = "remit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["room", "message"])]
	public async ValueTask<CallState> RoomEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Room, false);

	[SharpFunction(Name = "zemit", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX | FunctionFlags.NoGagged, ParameterNames = ["zone", "message"])]
	public async ValueTask<CallState> ZoneEmit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await RunEmitFunction(parser, EmitScope.Zone, false);

	/// <summary>
	/// A bell, as markup rather than as a character: each client is then asked for attention in the way
	/// it has — U+0007 down a telnet connection, an <c>ms-bell</c> element in the portal — and the
	/// encodings that drop control characters from text no longer drop this one. It is a point in the
	/// string, so it is not text a listen pattern or a %-substitution sees either.
	/// </summary>
	[SharpFunction(Name = "beep", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.AdminOnly | FunctionFlags.StripAnsi)]
	public ValueTask<CallState> Beep(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// fun_beep (src/funstr.c:1415-1427): a count is_integer refuses is e_int, and one outside 1..5
		// is e_range, rather than either quietly becoming a single bell. beep() is no argument at all
		// (src/parse.c:2974-2978).
		var count = 1;
		if (parser.CurrentState.ArgumentList.TryGet(0, out var arg) && arg.Message.ToPlainText() is { Length: > 0 } text)
		{
			if (!ArgHelpers.TryInteger(parser, text, out count))
			{
				return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integer));
			}

			if (count is < 1 or > 5)
			{
				return ValueTask.FromResult(new CallState(ErrorMessages.Returns.OutOfRange));
			}
		}

		return ValueTask.FromResult(new CallState(MString.Concat(Enumerable.Repeat(MString.Bell(), count))));
	}
}
