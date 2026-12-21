using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.Models.InputSessions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Sends a form back (<c>form()</c>, <c>formtrigger()</c>): checks its answers on the server, whatever the client
/// checked, then runs its command as the player typing it, or queues its attribute as <c>@trigger</c> does. It also
/// asks for the answers one prompt at a time, for a client that cannot draw the form (<c>@fillform</c>).
/// </summary>
public sealed class FormService(
	IMediator mediator,
	INotifyService notify,
	Lazy<ITaskScheduler> scheduler,
	IPermissionService permissions,
	IAttributeService attributes,
	IConnectionService connections,
	Lazy<IFormInputSessions> sessions,
	Lazy<IInputSessionService> inputSessions) : IFormPromptHandler
{
	/// <summary>How long a form's prompt waits for an answer.</summary>
	public static readonly TimeSpan PromptTimeout = TimeSpan.FromMinutes(15);

	/// <summary>The line that goes back a field while a form is asked for one prompt at a time.</summary>
	public const string BackLine = ".back";

	/// <summary>
	/// Sends <paramref name="form"/> back with <paramref name="values"/>, one per field (null for a field the client
	/// left out, as a browser leaves out an unticked box), for the player on <paramref name="handle"/>.
	/// </summary>
	public async ValueTask SubmitAsync(long handle, string? transport, AnySharpObject player, SharpForm form, IReadOnlyList<string?> values)
	{
		switch (Check(form, values))
		{
			case Error<string> problem:
				await Tell(handle, transport, problem.Value);
				return;
			case ImmutableArray<string> answers:
				await RunAsync(handle, transport, player, form, answers);
				return;
		}
	}

	/// <summary>Starts asking for <paramref name="form"/>'s answers one prompt at a time; the error to show, or null.</summary>
	public async ValueTask<string?> BeginAsync(long handle, string? transport, AnySharpObject player, SharpForm form)
	{
		if (inputSessions.Value.GetCapturing(handle) is not null) return "Finish what you are typing first, or type @input/cancel.";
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
				await SubmitAsync(handle, transport, player, fill.Form, fill.Values);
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
				? $"Send it as: {Fill(command.Command, [.. fill.Values.Select(value => value ?? "")])}  Type yes to send it."
				: $"{fill.Form.Button}? Type yes to send it.";

		var field = fill.Form.Fields[fill.Index];
		var place = $"{fill.Index + 1} of {fill.Form.Fields.Length}";
		var now = fill.Values[fill.Index] is { Length: > 0 } value ? $" Now: {Shown(field, value)}." : "";
		return field.Kind switch
		{
			FormFieldKind.Choice => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Choose {string.Join(", ", field.Choices.Select((choice, index) => $"{index + 1} {choice}"))}.{now}",
			FormFieldKind.Check => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Yes or no?{now}",
			FormFieldKind.Long => $"{field.Label} ({place}{(field.Required ? ", required" : "")}). Type %r for a new line.{now}",
			_ => $"{field.Label} ({place}{(field.Required ? ", required" : "")}){Rule(field) switch { { } rule => $", {rule}", _ => "" }}.{now}",
		};
	}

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
				case string answer: answers.Add(answer); break;
			}
		}
		return answers.ToImmutable();
	}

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

	private async ValueTask RunAsync(long handle, string? transport, AnySharpObject player, SharpForm form, ImmutableArray<string> answers)
	{
		switch (form.Action)
		{
			case FormCommand command:
				// The player typing the filled-in command: their own queue, limits and input session, if they open one.
				await scheduler.Value.AdmitUserCommand(handle, MarkupText.Plain(Fill(command.Command, answers)),
					ParserState.Empty with { Handle = handle, ConnectionSessionId = transport });
				return;
			case FormTrigger trigger:
				await TriggerAsync(handle, transport, player, form, trigger, answers);
				return;
		}
	}

	/// <summary>
	/// Queues the attribute on its object as <c>@trigger</c> does, %0-%9 the answers as given and %# the player, while
	/// the form's author still controls the object and the object can read the attribute.
	/// </summary>
	private async ValueTask TriggerAsync(long handle, string? transport, AnySharpObject player, SharpForm form, FormTrigger trigger,
		ImmutableArray<string> answers)
	{
		if (await mediator.Send(new GetObjectNodeQuery(form.Author), ExecutionBudget.CurrentToken) is not AnySharpObject author
			|| await mediator.Send(new GetObjectNodeQuery(trigger.Target), ExecutionBudget.CurrentToken) is not AnySharpObject target
			|| !await permissions.Controls(author, target))
		{
			await Tell(handle, transport, "That form can no longer be sent.");
			return;
		}
		if (await attributes.GetAttributeAsync(target, target, trigger.Attribute, IAttributeService.AttributeMode.Read, parent: true)
			is not SharpAttribute[] chain || chain.Length == 0)
		{
			await Tell(handle, transport, "That form can no longer be sent.");
			return;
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
			CurrentEvaluation = DBAttribute.Of(self, chain[^1]),
		};
		await scheduler.Value.AdmitCommandList(chain[^1].Value, state);
	}

	private async ValueTask Tell(long handle, string? transport, string text)
	{
		if (transport is { Length: > 0 }) await notify.NotifyToSession(handle, transport, MarkupText.Plain(text));
		else await notify.Notify(handle, MarkupText.Plain(text));
	}

	/// <summary>
	/// <c>PUEBLOFORM ?id=&lt;id&gt;&amp;f1=...</c>, the line a Pueblo client or the portal sends for a filled-in form: its
	/// answers, URL-encoded, one per field by name (<c>f1</c> to <c>f10</c>).
	/// </summary>
	public async ValueTask SendLineAsync(long handle, string? transport, string query)
	{
		var pairs = ReadQuery(query);
		if (!pairs.TryGetValue(FormMarkup.IdName, out var id) || id.Length == 0)
		{
			await Tell(handle, transport, "That form did not say which form it is.");
			return;
		}
		if (await FormFor(handle, transport, id) is not ({ } player, { } form)) return;
		var values = Enumerable.Range(0, form.Fields.Length)
			.Select(index => pairs.GetValueOrDefault(FormMarkup.FieldName(index)))
			.ToList();
		await SubmitAsync(handle, transport, player, form, values);
	}

	/// <summary><c>@fillform &lt;id&gt;</c>: asks for the form's answers one prompt at a time.</summary>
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

	/// <summary>The pairs of a URL query (<c>?a=1&amp;b=2</c>), <c>+</c> a space as a form sends it; the first of a name wins.</summary>
	public static Dictionary<string, string> ReadQuery(string query)
	{
		var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var part in query.Trim().TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var equals = part.IndexOf('=');
			var name = Decode(equals < 0 ? part : part[..equals]);
			var value = equals < 0 ? string.Empty : Decode(part[(equals + 1)..]);
			pairs.TryAdd(name, value);
		}
		return pairs;

		static string Decode(string text)
		{
			try { return Uri.UnescapeDataString(text.Replace('+', ' ')); }
			catch (UriFormatException) { return text; }
		}
	}

	/// <summary>Whether <paramref name="handle"/> is a connected character, and which.</summary>
	public async ValueTask<AnySharpObject?> PlayerOn(long handle) =>
		connections.Get(handle) is { State: IConnectionService.ConnectionState.LoggedIn, Ref: { } character }
			&& await mediator.Send(new GetObjectNodeQuery(character), ExecutionBudget.CurrentToken) is AnySharpObject player
				? player
				: null;
}
