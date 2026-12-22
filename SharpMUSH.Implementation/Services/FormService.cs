using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.SchedulerModels;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.Models.InputSessions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Sends a form back (<c>form()</c>, <c>formtrigger()</c>): checks its answers on the server, whatever the client
/// checked, then runs its command as the player typing it, or queues its attribute as <c>@trigger</c> does. It also
/// asks for the answers one prompt at a time, for a client that cannot draw the form (<c>@fill</c>).
/// </summary>
public sealed class FormService(
	IMediator mediator,
	INotifyService notify,
	Lazy<ITaskScheduler> scheduler,
	IPermissionService permissions,
	IAttributeService attributes,
	IConnectionService connections,
	Lazy<IFormInputSessions> sessions,
	Lazy<IInputSessionService> inputSessions,
	ILockService locks,
	Lazy<IMUSHCodeParser> parser,
	IOptionsWrapper<SharpMUSHOptions> options,
	IMessageBus bus,
	ILogger<FormService> logger) : IFormPromptHandler
{
	/// <summary>What a player who does not pass a form's lock is told.</summary>
	public const string LockedOut = "Permission denied. You may not send this form.";

	/// <summary>How long a form's prompt waits for an answer.</summary>
	public static readonly TimeSpan PromptTimeout = TimeSpan.FromMinutes(15);

	/// <summary>The line that goes back a field while a form is asked for one prompt at a time.</summary>
	public const string BackLine = ".back";

	/// <summary>
	/// Sends <paramref name="form"/> back with <paramref name="values"/>, one per field (null for a field the client
	/// left out, as a browser leaves out an unticked box), for the player on <paramref name="handle"/>.
	/// </summary>
	public async ValueTask SubmitAsync(long handle, string? transport, IConnectionService.BindingLifetime binding, AnySharpObject player,
		SharpForm form, IReadOnlyList<string?> values)
	{
		// Like an @input answer, a form belongs to the character binding it was sent under. The tab that sent it is
		// told it was refused, so it does not wait on "sending"; nothing is said, as the tab now plays someone else.
		if (!Holds(handle, binding, player))
		{
			await MarkAsync(handle, form.Id, RefusedStatus);
			return;
		}
		if (await Refusal(player, form) is { } refused)
		{
			await Refuse(handle, transport, form.Id, refused);
			return;
		}
		switch (Check(form, values))
		{
			case Error<string> problem:
				await Refuse(handle, transport, form.Id, problem.Value);
				return;
			case ImmutableArray<string> answers:
				if (await Checked(player, form, answers) is { } refusal)
				{
					await Refuse(handle, transport, form.Id, refusal);
					return;
				}
				if (await RunAsync(handle, transport, binding, player, form, answers))
					await MarkAsync(handle, form.Id, SentStatus);
				return;
		}
	}

	/// <summary>Why <paramref name="player"/> may not send <paramref name="form"/> at all, or null when they may.</summary>
	private async ValueTask<string?> Refusal(AnySharpObject player, SharpForm form)
	{
		if (form.Lock is not { } key) return null;
		return await mediator.Send(new GetObjectNodeQuery(form.Author), ExecutionBudget.CurrentToken) is AnySharpObject author
			&& await locks.Evaluate(key, author, player)
				? null
				: LockedOut;
	}

	/// <summary>
	/// Each field's check run on its answer, as the form's author calling <c>u()</c>: the first refusal one gives, or
	/// null when every answer stands.
	/// </summary>
	private async ValueTask<string?> Checked(AnySharpObject player, SharpForm form, ImmutableArray<string> answers)
	{
		if (form.Rules.All(rule => rule.Check is null)) return null;
		if (await mediator.Send(new GetObjectNodeQuery(form.Author), ExecutionBudget.CurrentToken) is not AnySharpObject author)
			return "That form can no longer be sent.";
		for (var index = 0; index < answers.Length; index++)
		{
			if (form.RuleFor(index).Check is not { } check) continue;
			if (await mediator.Send(new GetObjectNodeQuery(check.Object), ExecutionBudget.CurrentToken) is not AnySharpObject holder
				|| !await permissions.Controls(author, holder))
				return "That form can no longer be sent.";
			if (await RunCheck(author, holder, check.Attribute, player, answers[index]) is { Length: > 0 } refusal) return refusal;
		}
		return null;
	}

	/// <summary>
	/// <paramref name="attribute"/> on <paramref name="holder"/> run as <paramref name="author"/>'s <c>u()</c> would run it,
	/// <c>%0</c> the answer and <c>%1</c> the sender, under a <c>queue_entry_cpu_time</c> limit of its own: a form is
	/// sent outside any queue entry. Its result, trimmed; one that fails or runs out of time refuses the answer.
	/// </summary>
	private async ValueTask<string> RunCheck(AnySharpObject author, AnySharpObject holder, string attribute, AnySharpObject player, string answer)
	{
		var authorRef = author.Object().DBRef;
		using var budget = ExecutionBudget.FromMilliseconds(options.CurrentValue.Limit.QueueEntryCpuTime,
			ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None);
		using var scope = budget.Enter();
		try
		{
			var context = parser.Value.FromState(ParserState.RootFor(authorRef) with
			{
				Enactor = player.Object().DBRef,
				Caller = authorRef,
				ExecutionBudget = budget,
			});
			var result = await attributes.EvaluateAttributeFunctionAsync(context, author, holder, attribute, new Dictionary<string, CallState>
			{
				["0"] = new(MarkupText.Plain(answer)),
				["1"] = new(player.Object().DBRef.ToString()),
			});
			budget.ThrowIfExceeded();
			return result.ToPlainText().Trim();
		}
		catch (OperationCanceledException) when (budget.IsExpired)
		{
			logger.LogWarning("The form check {Attribute} on {Holder} ran out of time", attribute, holder.Object().DBRef);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "The form check {Attribute} on {Holder} failed", attribute, holder.Object().DBRef);
		}
		return "That answer could not be checked.";
	}

	/// <summary>Starts asking for <paramref name="form"/>'s answers one prompt at a time; the error to show, or null.</summary>
	public async ValueTask<string?> BeginAsync(long handle, string? transport, AnySharpObject player, SharpForm form)
	{
		if (inputSessions.Value.GetCapturing(handle) is not null) return "Finish what you are typing first, or type @input/cancel.";
		if (await Refusal(player, form) is { } refused) return refused;
		await Tell(handle, transport, $"Filling in a form. Type {BackLine} to go back a question, or @input/cancel to leave.");
		return await Ask(handle, transport, player.Object().DBRef, FormFill.Start(form));
	}

	/// <inheritdoc/>
	public async ValueTask<CallState?> StepAsync(IMUSHCodeParser parser, InputSession session, FormFill fill, MString input, bool timeout)
	{
		var handle = session.Connection.Handle;
		var transport = session.TransportSessionId;
		if (timeout)
		{
			inputSessions.Value.Discard(session);
			await Tell(handle, transport, "The form was not sent: it waited too long for an answer.");
			return null;
		}

		var line = input.ToPlainText().Trim();
		if (line.Equals(BackLine, StringComparison.OrdinalIgnoreCase))
			return await Reask(session, fill with { Index = Math.Max(0, fill.Index - 1) });

		if (fill.Confirming)
		{
			if (!line.Equals("yes", StringComparison.OrdinalIgnoreCase) && !line.Equals("y", StringComparison.OrdinalIgnoreCase))
			{
				await Tell(handle, transport, $"Type yes to send it, {BackLine} to change the last answer, or @input/cancel to leave.");
				return await Reask(session, fill);
			}
			inputSessions.Value.Discard(session);
			if (await mediator.Send(new GetObjectNodeQuery(session.Character), ExecutionBudget.CurrentToken) is AnySharpObject player)
				await SubmitAsync(handle, transport, session.Connection.Binding, player, fill.Form, fill.Values);
			return null;
		}

		var field = fill.Form.Fields[fill.Index];
		// An empty line keeps what the field holds; a several-line answer is typed on one line, %r between its lines.
		var given = line.Length == 0 ? fill.Values[fill.Index] : field.Kind == FormFieldKind.Long ? line.Replace("%r", "\n", StringComparison.OrdinalIgnoreCase) : line;
		switch (Answer(field, given, numbered: true))
		{
			case Error<string> problem:
				await Tell(handle, transport, problem.Value);
				return await Reask(session, fill);
			case string answer:
				return await Reask(session, fill with { Index = fill.Index + 1, Values = fill.Values.SetItem(fill.Index, answer) });
			default:
				return null;
		}
	}

	private async ValueTask<CallState?> Reask(InputSession session, FormFill fill)
	{
		if (await Ask(session.Connection.Handle, session.TransportSessionId, session.Character, fill) is { } problem)
			await Tell(session.Connection.Handle, session.TransportSessionId, problem);
		return null;
	}

	/// <summary>Shows the answers before the last prompt, then asks for <paramref name="fill"/>'s next answer.</summary>
	private async ValueTask<string?> Ask(long handle, string? transport, DBRef character, FormFill fill)
	{
		if (fill.Confirming)
		{
			var summary = new StringBuilder();
			for (var index = 0; index < fill.Form.Fields.Length; index++)
				summary.Append(index == 0 ? "" : "\n").Append(fill.Form.Fields[index].Label).Append(": ").Append(Shown(fill.Form.Fields[index], fill.Values[index]));
			await Tell(handle, transport, summary.ToString());
		}
		return await sessions.Value.StartFormAsync(handle, transport, character, MarkupText.Plain(Prompt(fill)), fill, PromptTimeout);
	}

	/// <summary>What <paramref name="fill"/> asks: its next field and how to answer it, or whether to send the form.</summary>
	public static string Prompt(FormFill fill)
	{
		if (fill.Confirming)
			return fill.Form.Action is FormCommand command
				? $"Send it as: {Fill(command.Command, [.. fill.Values.Select((value, index) => Sent(fill.Form, index, value ?? ""))])}  Type yes to send it."
				: $"{fill.Form.Button}? Type yes to send it.";

		var field = fill.Form.Fields[fill.Index];
		var place = $"{fill.Index + 1} of {fill.Form.Fields.Length}";
		var now = (field.Hint is { Length: > 0 } hint ? $" {hint}" : "")
			+ (fill.Values[fill.Index] is { Length: > 0 } value ? $" Now: {Sentence(Shown(field, value))}" : "");
		return field.Kind switch
		{
			FormFieldKind.Choice => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Choose {string.Join(", ", field.Choices.Select((choice, index) => $"{index + 1} {choice}"))}.{now}",
			FormFieldKind.Check => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Yes or no?{now}",
			FormFieldKind.Long => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Type %r for a new line.{now}",
			_ => $"{field.Label} ({place}{(field.Required ? ", required" : "")}){Rule(field) switch { { } rule => $", {rule}", _ => "" }}.{now}",
		};
	}

	/// <summary><paramref name="text"/> ending a sentence: with a full stop, unless it ends in one of its own.</summary>
	private static string Sentence(string text) => text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : $"{text}.";

	/// <summary>How an answer reads back: a tick box as yes or no, an empty answer as (none).</summary>
	private static string Shown(FormField field, string? value) => field.Kind == FormFieldKind.Check
		? value == "1" ? "yes" : "no"
		: string.IsNullOrEmpty(value) ? "(none)" : value.Replace("\n", " / ", StringComparison.Ordinal);

	/// <summary>
	/// Every field's answer checked against its field, one per field, the way the game passes it on: or what is wrong
	/// with the first one that fails.
	/// </summary>
	public static Result<ImmutableArray<string>> Check(SharpForm form, IReadOnlyList<string?> values)
	{
		var answers = ImmutableArray.CreateBuilder<string>(form.Fields.Length);
		for (var index = 0; index < form.Fields.Length; index++)
		{
			switch (Answer(form.Fields[index], index < values.Count ? values[index] : null, numbered: false))
			{
				case Error<string> problem: return problem;
				case string answer: answers.Add(Sent(form, index, answer)); break;
			}
		}
		return answers.ToImmutable();
	}

	/// <summary>
	/// What field <paramref name="index"/>'s <paramref name="answer"/> sends: for a choice whose choices have values,
	/// the chosen one's value; otherwise the answer.
	/// </summary>
	public static string Sent(SharpForm form, int index, string answer) =>
		form.RuleFor(index).Values is { IsDefaultOrEmpty: false } values
			&& form.Fields[index].Choices.IndexOf(answer) is var chosen and >= 0 && chosen < values.Length
				? values[chosen]
				: answer;

	/// <summary>
	/// <paramref name="value"/> as <paramref name="field"/>'s answer: a tick box as <c>1</c> or <c>0</c>, a choice as the
	/// choice's own spelling (or, when <paramref name="numbered"/>, its number), or what is wrong with it.
	/// </summary>
	public static Result<string> Answer(FormField field, string? value, bool numbered)
	{
		var text = value?.Trim() ?? "";
		if (field.Kind == FormFieldKind.Check)
		{
			return text.ToLowerInvariant() switch
			{
				"" or "0" or "no" or "n" or "off" or "false" => field.Required ? new Error<string>($"That form needs a yes to {field.Label}.") : "0",
				"1" or "yes" or "y" or "on" or "true" => "1",
				_ => Must(field, "yes or no"),
			};
		}
		if (text.Length == 0) return field.Required ? Needs(field) : "";

		switch (field.Kind)
		{
			case FormFieldKind.Choice:
				if (numbered && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
					&& number >= 1 && number <= field.Choices.Length) return field.Choices[number - 1];
				return field.Choices.FirstOrDefault(choice => choice.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } chosen
					? chosen
					: Must(field, $"one of {Joined(field.Choices)}");
			case FormFieldKind.Number:
				return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)
					&& (field.Min is not { } min || amount >= min) && (field.Max is not { } max || amount <= max)
						? amount.ToString(CultureInfo.InvariantCulture)
						: Must(field, Rule(field) ?? "a whole number");
			default:
				// Line breaks belong to a several-line answer only; anything else that is not text goes.
				var kept = new string([.. (value ?? "").Where(c => !char.IsControl(c) || (c == '\n' && field.Kind == FormFieldKind.Long))]).Trim();
				if (kept.Length == 0) return field.Required ? Needs(field) : "";
				if (field.Min is { } fewest && kept.Length < fewest) return Must(field, $"at least {fewest} characters");
				if (field.Max is { } most && kept.Length > most) return Must(field, $"at most {most} characters");
				return kept;
		}
	}

	/// <summary>What a number's or a text's limits say, or null for a field with none.</summary>
	private static string? Rule(FormField field) => field.Kind switch
	{
		FormFieldKind.Number => (field.Min, field.Max) switch
		{
			({ } min, { } max) => $"a whole number from {min} to {max}",
			({ } min, null) => $"a whole number of at least {min}",
			(null, { } max) => $"a whole number of at most {max}",
			_ => null,
		},
		FormFieldKind.Text or FormFieldKind.Long => (field.Min, field.Max) switch
		{
			({ } min, { } max) => $"{min} to {max} characters",
			({ } min, null) => $"at least {min} characters",
			(null, { } max) => $"at most {max} characters",
			_ => null,
		},
		_ => null,
	};

	private static Error<string> Needs(FormField field) => new($"That form needs {field.Label}.");

	private static Error<string> Must(FormField field, string rule) => new($"{field.Label} must be {rule}.");

	/// <summary>"a, b or c".</summary>
	public static string Joined(IReadOnlyList<string> words) => words.Count switch
	{
		0 => "",
		1 => words[0],
		_ => $"{string.Join(", ", words.Take(words.Count - 1))} or {words[^1]}",
	};

	/// <summary>
	/// <paramref name="command"/> with each <c>%0</c>-<c>%9</c> replaced by that field's answer as the player gave it, a
	/// line break in it written as <c>%r</c>, so the command reads as if they had typed it.
	/// </summary>
	public static string Fill(string command, IReadOnlyList<string> answers)
	{
		var filled = new StringBuilder(command.Length);
		for (var index = 0; index < command.Length; index++)
		{
			if (command[index] == '%' && index + 1 < command.Length && char.IsAsciiDigit(command[index + 1]))
			{
				var field = command[index + 1] - '0';
				filled.Append(field < answers.Count ? answers[field].Replace("\r\n", "%r", StringComparison.Ordinal).Replace("\n", "%r", StringComparison.Ordinal) : "");
				index++;
				continue;
			}
			filled.Append(command[index]);
		}
		return filled.ToString();
	}

	/// <summary>Runs the form's command or queues its attribute; false when it could not.</summary>
	private async ValueTask<bool> RunAsync(long handle, string? transport, IConnectionService.BindingLifetime binding, AnySharpObject player,
		SharpForm form, ImmutableArray<string> answers)
	{
		switch (form.Action)
		{
			case FormCommand command:
				// The player typing the filled-in command: their own queue, limits and input session, if they open one.
				return await Admitted(handle, form, await scheduler.Value.AdmitUserCommand(handle, MarkupText.Plain(Fill(command.Command, answers)),
					ParserState.Empty with { Handle = handle, ConnectionSessionId = transport, ConnectionBinding = binding }));
			case FormTrigger trigger:
				return await TriggerAsync(handle, transport, binding, player, form, trigger, answers);
			default:
				return false;
		}
	}

	/// <summary>
	/// Queues the attribute on its object as <c>@trigger</c> does, %0-%9 the answers as given and %# the player, while
	/// the form's author still controls the object and the object can read the attribute.
	/// </summary>
	private async ValueTask<bool> TriggerAsync(long handle, string? transport, IConnectionService.BindingLifetime binding,
		AnySharpObject player, SharpForm form, FormTrigger trigger, ImmutableArray<string> answers)
	{
		if (await mediator.Send(new GetObjectNodeQuery(form.Author), ExecutionBudget.CurrentToken) is not AnySharpObject author
			|| await mediator.Send(new GetObjectNodeQuery(trigger.Target), ExecutionBudget.CurrentToken) is not AnySharpObject target
			|| !await permissions.Controls(author, target))
		{
			await Refuse(handle, transport, form.Id, "That form can no longer be sent.");
			return false;
		}
		if (await attributes.GetAttributeAsync(target, target, trigger.Attribute, IAttributeService.AttributeMode.Read, parent: true)
			is not SharpAttribute[] chain || chain.Length == 0)
		{
			await Refuse(handle, transport, form.Id, "That form can no longer be sent.");
			return false;
		}

		var arguments = new Dictionary<string, CallState>();
		for (var index = 0; index < answers.Length; index++)
			arguments[index.ToString(CultureInfo.InvariantCulture)] = new CallState(MarkupText.Plain(answers[index]));
		var self = target.Object().DBRef;
		var state = ParserState.RootFor(self).ForAttributeArguments(ArgumentList.From(arguments)) with
		{
			Executor = self,
			Caller = self,
			Enactor = player.Object().DBRef,
			Handle = handle,
			ConnectionSessionId = transport,
			ConnectionBinding = binding,
			CurrentEvaluation = DBAttribute.Of(self, chain[^1]),
		};
		// Checked after the lookups, and again by the scheduler when the queued attribute starts.
		if (!Holds(handle, binding, player))
		{
			await MarkAsync(handle, form.Id, RefusedStatus);
			return false;
		}
		return await Admitted(handle, form, await scheduler.Value.AdmitCommandList(chain[^1].Value, state));
	}

	/// <summary>Whether the queue took the form's action; a portal is told the form was refused when it did not.</summary>
	private async ValueTask<bool> Admitted(long handle, SharpForm form, QueueAdmissionResult admission)
	{
		if (admission.Accepted) return true;
		await MarkAsync(handle, form.Id, RefusedStatus);
		return false;
	}

	/// <summary>The status a portal marks a form with once the game has taken it.</summary>
	public const string SentStatus = "sent";

	/// <summary>The status a portal marks a form with when the game turns it down.</summary>
	public const string RefusedStatus = "refused";

	private async ValueTask Refuse(long handle, string? transport, string id, string text)
	{
		await Tell(handle, transport, text);
		await MarkAsync(handle, id, RefusedStatus);
	}

	/// <summary>Tells a portal on <paramref name="handle"/> to mark the forms it drew with <paramref name="id"/> as <paramref name="status"/>.</summary>
	public async ValueTask MarkAsync(long handle, string id, string status)
	{
		if (connections.Get(handle) is not { ConnectionType: "websocket" }) return;
		var data = new System.Text.Json.Nodes.JsonObject { ["id"] = id, ["status"] = status }.ToJsonString();
		await bus.Publish(new WebSocketOutputMessage(handle, WebSocketOobEnvelope.Build(WebSocketOobEnvelope.FormPackage, data)));
	}

	private async ValueTask Tell(long handle, string? transport, string text)
	{
		if (transport is { Length: > 0 }) await notify.NotifyToSession(handle, transport, MarkupText.Plain(text));
		else await notify.Notify(handle, MarkupText.Plain(text));
	}

	/// <summary>
	/// A form the web portal drew and the player filled in: its id and one answer per field in order, missing or
	/// <see langword="null"/> for one left out.
	/// </summary>
	public async ValueTask SendAsync(long handle, string? transport, string id, IReadOnlyList<string?> answers)
	{
		// A frame from a closed connection must not run as whoever holds its handle now.
		if (connections.Get(handle) is not { } connection
			|| transport is { Length: > 0 } && connection.Metadata.GetValueOrDefault("SessionId") != transport) return;
		if (await FormFor(handle, transport, id.Trim()) is not ({ } player, { } form))
		{
			await MarkAsync(handle, id.Trim(), RefusedStatus);
			return;
		}
		var values = Enumerable.Range(0, form.Fields.Length)
			.Select(index => index < answers.Count ? answers[index] : null)
			.ToList();
		await SubmitAsync(handle, transport, connection.Binding, player, form, values);
	}

	/// <summary><c>@fill &lt;id&gt;</c>: asks for the form's answers one prompt at a time.</summary>
	public async ValueTask FillAsync(long handle, string? transport, string id)
	{
		if (await FormFor(handle, transport, id.Trim()) is not ({ } player, { } form)) return;
		if (await BeginAsync(handle, transport, player, form) is { } problem) await Tell(handle, transport, problem);
	}

	private async ValueTask<(AnySharpObject Player, SharpForm Form)?> FormFor(long handle, string? transport, string id)
	{
		if (await PlayerOn(handle) is not { } player)
		{
			await Tell(handle, transport, "Connect a character to send a form.");
			return null;
		}
		if (id.Length == 0 || await mediator.Send(new GetFormQuery(id.ToLowerInvariant()), ExecutionBudget.CurrentToken) is not SharpForm form)
		{
			await Tell(handle, transport, $"There is no form {id}.");
			return null;
		}
		return (player, form);
	}

	/// <summary>Whether <paramref name="handle"/> still holds <paramref name="player"/> under <paramref name="binding"/>.</summary>
	private bool Holds(long handle, IConnectionService.BindingLifetime binding, AnySharpObject player)
		=> connections.Get(handle) is { State: IConnectionService.ConnectionState.LoggedIn } current
			&& ReferenceEquals(current.Binding, binding) && current.Ref == player.Object().DBRef;

	/// <summary>Whether <paramref name="handle"/> is a connected character, and which.</summary>
	public async ValueTask<AnySharpObject?> PlayerOn(long handle) =>
		connections.Get(handle) is { State: IConnectionService.ConnectionState.LoggedIn, Ref: { } character }
			&& await mediator.Send(new GetObjectNodeQuery(character), ExecutionBudget.CurrentToken) is AnySharpObject player
				? player
				: null;
}
