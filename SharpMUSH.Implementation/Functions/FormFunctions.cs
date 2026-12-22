using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Functions;

/// <summary>
/// Forms: <c>form()</c>, <c>formtrigger()</c> and <c>field()</c>. A form is kept in the world under an id made from
/// what it holds, and every client sends it back by that id: the portal draws it, everyone else fills it in with
/// <c>@fill &lt;id&gt;</c> or the form's own fill command. Sending it runs its command as the player typing it (<c>form()</c>) or queues an
/// attribute as <c>@trigger</c> does (<c>formtrigger()</c>); the game checks every answer itself.
/// </summary>
public partial class Functions
{
	/// <summary>A form holds at most ten fields: they are <c>%0</c> to <c>%9</c>.</summary>
	private const int MaxFormFields = 10;

	private static readonly string[] FieldKindNames = ["text", "number", "choice", "check", "long"];

	/// <summary>form()'s and formtrigger()'s options; a background is sent to a reader without a theme in <paramref name="fallback"/>'s colour.</summary>
	private static OptionSchema<Laid<Block>> FormOptions(Func<ThemeRole, ThemeColor?> fallback) => Named(OptionSchema<Laid<Block>>.Empty)
		.Flag("card", (laid, card) => card || laid.Block is not Card { Body: var body } ? laid : laid with { Block = body })
		.Text("title", (laid, title) => laid.Block is Card card ? laid with { Block = card with { Title = title.Length == 0 ? null : title } } : laid)
		.Custom("background", (laid, value) => !ToneMarkup.TryParse(value.ToPlainText(), out var tone)
			? new Error<string>("#-1 UNKNOWN TONE")
			: laid.Block is Card card ? laid with { Block = card with { Background = ToneMarkup.Tint(tone, fallback(tone.Role)) } } : laid)
		.Custom("button", (laid, value) => !ToneMarkup.TryParse(value.ToPlainText(), out var tone)
			? new Error<string>("#-1 UNKNOWN TONE")
			: WithFillable(laid, fillable => fillable with { Accent = ToneMarkup.Colour(tone, fallback(tone.Role)) }))
		.Choice("labels", LabelPlaces, (laid, beside) => WithFillable(laid, fillable => fillable with { Form = fillable.Form with { LabelsBeside = beside } }))
		// Read before the form is kept (FormLock): who may send it is the game's to check, not the layout's.
		.Text("lock", (laid, _) => laid)
		// Read before the form is laid out: the command a client without forms is pointed at.
		.Text("fill", (laid, _) => laid)
		.Width((laid, width) => laid with { Width = width })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });

	private static readonly IReadOnlyDictionary<string, bool> LabelPlaces = new Dictionary<string, bool> { ["above"] = false, ["beside"] = true };

	/// <summary><paramref name="laid"/> with its form changed by <paramref name="change"/>, on a card or not.</summary>
	private static Laid<Block> WithFillable(Laid<Block> laid, Func<Fillable, Fillable> change) => laid.Block switch
	{
		Card { Body: Fillable fillable } card => laid with { Block = card with { Body = change(fillable) } },
		Fillable fillable => laid with { Block = change(fillable) },
		_ => laid,
	};

	/// <summary>A field as field() gives it, with what only the game checks: what its choices send, and its check.</summary>
	private sealed record FieldDraft(FormField Field)
	{
		public ImmutableArray<string> Values { get; init; } = [];

		/// <summary>The check's <c>&lt;object&gt;/&lt;attribute&gt;</c>, as written; found when the form is made.</summary>
		public string? Check { get; init; }
	}

	private static OptionSchema<Laid<Block>> FormSchema { get; } = FormOptions(_ => null);

	/// <summary>The widest a field's box may be drawn, in characters.</summary>
	private const int MaxFieldWidth = 200;

	private static OptionSchema<FieldDraft> FieldSchema { get; } = OptionSchema<FieldDraft>.Empty
		.Flag("required", (draft, required) => draft with { Field = draft.Field with { Required = required } })
		.Int("min", -1_000_000_000, 1_000_000_000, (draft, min) => draft with { Field = draft.Field with { Min = min } })
		.Int("max", -1_000_000_000, 1_000_000_000, (draft, max) => draft with { Field = draft.Field with { Max = max } })
		.Text("placeholder", (draft, placeholder) => draft with { Field = draft.Field with { Placeholder = placeholder.ToPlainText() } })
		.Text("value", (draft, value) => draft with { Field = draft.Field with { Value = value.ToPlainText() } })
		.Custom("hint", (draft, hint) => hint.ToPlainText().Trim() is var text && text.Any(char.IsControl)
			? new Error<string>(ErrorMessages.Returns.InvalidArgument)
			: draft with { Field = draft.Field with { Hint = text.Length == 0 ? null : text } })
		.Int("width", 1, MaxFieldWidth, (draft, width) => draft with { Field = draft.Field with { Width = width } })
		.Custom("values", (draft, values) => ReadValues(values.ToPlainText()) is { } read
			? draft with { Values = read }
			: new Error<string>(ErrorMessages.Returns.InvalidArgument))
		.Custom("check", (draft, check) => HelperFunctions.SplitObjectAndAttr(check.ToPlainText().Trim()) is { Object.Length: > 0, Attribute.Length: > 0 }
			? draft with { Check = check.ToPlainText().Trim() }
			: new Error<string>("#-1 A CHECK IS AN OBJECT/ATTRIBUTE"));

	/// <summary>Values split by <c>|</c>, as a choice field's choices are; null when one holds a control character.</summary>
	private static ImmutableArray<string>? ReadValues(string text)
	{
		ImmutableArray<string> values = [.. text.Split('|').Select(value => value.Trim())];
		return values.Any(value => value.Any(char.IsControl)) ? null : values;
	}

	/// <summary>
	/// <c>field(&lt;kind&gt;, &lt;label&gt;[, &lt;choices&gt;][, &lt;options&gt;])</c> — one field of a form, for
	/// <c>form()</c> and <c>formtrigger()</c>: <c>text</c>, <c>number</c>, <c>choice</c> (its choices next, split by
	/// <c>|</c>), <c>check</c> or <c>long</c>. Returns the field as a JSON object.
	/// </summary>
	[SharpFunction(Name = "field", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["kind", "label", "choices|options", "options"])]
	public ValueTask<CallState> Field(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var kindName = Arg(args, 0).ToPlainText().Trim().ToLowerInvariant();
		var kind = Array.IndexOf(FieldKindNames, kindName);
		if (kind < 0) return ValueTask.FromResult(new CallState("#-1 UNKNOWN FIELD KIND"));
		var label = Arg(args, 1).ToPlainText().Trim();
		if (label.Length == 0 || label.Any(char.IsControl)) return ValueTask.FromResult(new CallState("#-1 A FIELD NEEDS A LABEL"));

		var field = new FormField((FormFieldKind)kind, label);
		var options = Arg(args, 2);
		if (field.Kind == FormFieldKind.Choice)
		{
			ImmutableArray<string> choices = [.. options.ToPlainText().Split('|').Select(choice => choice.Trim()).Where(choice => choice.Length > 0)];
			if (choices.IsEmpty || choices.Any(choice => choice.Any(char.IsControl)))
				return ValueTask.FromResult(new CallState("#-1 A CHOICE FIELD NEEDS CHOICES"));
			// A typed answer is matched to its choice ignoring case, so two choices that differ only by case could not be told apart.
			if (!ChoicesDiffer(choices)) return ValueTask.FromResult(new CallState("#-1 CHOICES MUST DIFFER"));
			field = field with { Choices = choices };
			options = Arg(args, 3);
		}
		else if (args.ContainsKey("3"))
		{
			return ValueTask.FromResult(new CallState("#-1 ONLY A CHOICE FIELD TAKES CHOICES"));
		}

		return ValueTask.FromResult(FieldSchema.Apply(options, new FieldDraft(field), applied => applied switch
		{
			{ Values.IsEmpty: false, Field.Kind: not FormFieldKind.Choice } => new CallState("#-1 ONLY A CHOICE FIELD TAKES VALUES"),
			{ Values.IsEmpty: false } when applied.Values.Length != applied.Field.Choices.Length => new CallState("#-1 VALUES MUST MATCH CHOICES"),
			_ => new CallState(FieldJson(applied)),
		}, error => new CallState(error.Value)));
	}

	/// <summary>Whether no two of <paramref name="choices"/> are the same once case is ignored.</summary>
	private static bool ChoicesDiffer(ImmutableArray<string> choices) =>
		choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() == choices.Length;

	/// <summary>
	/// <c>form(&lt;options&gt;, &lt;command&gt;, &lt;button&gt;, &lt;field1&gt;[, ... &lt;fieldN&gt;])</c>
	/// — a form that, sent, runs &lt;command&gt; as the player typing it, <c>%0</c>-<c>%9</c> in it replaced by the
	/// answers. The command is not evaluated here: it is kept as written. The options' <c>fill</c> is what a client that
	/// draws no forms is pointed at, with the form's id after it; unset, it is <c>@fill</c>.
	/// </summary>
	[SharpFunction(Name = "form", MinArgs = 4, MaxArgs = 3 + MaxFormFields, Flags = FunctionFlags.NoParse,
		ParameterNames = ["options", "command", "button", "field..."])]
	public async ValueTask<CallState> Form(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var raw = parser.CurrentState.ArgumentList;
		var command = Unbraced(raw[1].Message?.ToPlainText().Trim() ?? "");
		if (command.Length == 0 || command.Any(char.IsControl)) return new CallState("#-1 A FORM NEEDS A COMMAND");
		var evaluated = new List<MString>();
		for (var index = 0; index < raw.Count; index++)
		{
			if (index == 1) continue;
			var result = await raw[index].GetParsedResultAsync();
			evaluated.Add(result.Message ?? MarkupText.Empty);
		}
		return await FormOf(parser, new FormCommand(command), evaluated[0], evaluated[1], evaluated.Skip(2).ToList());
	}

	/// <summary>
	/// <c>formtrigger(&lt;options&gt;, &lt;object&gt;/&lt;attribute&gt;, &lt;button&gt;, &lt;field1&gt;[, ... &lt;fieldN&gt;])</c>
	/// — a form that, sent, queues the attribute on its object as <c>@trigger</c> does: <c>%0</c>-<c>%9</c> the answers
	/// as given, <c>%#</c> the player who sent it. Whoever calls it must control the object. Its options are
	/// <c>form()</c>'s.
	/// </summary>
	[SharpFunction(Name = "formtrigger", MinArgs = 4, MaxArgs = 3 + MaxFormFields, Flags = FunctionFlags.Regular,
		ParameterNames = ["options", "object/attribute", "button", "field..."])]
	public async ValueTask<CallState> FormTrigger(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (HelperFunctions.SplitObjectAndAttr(Arg(args, 1).ToPlainText().Trim()) is not { Object: var name, Attribute: { Length: > 0 } attribute })
			return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "FORMTRIGGER"));
		switch (await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor, name, LocateFlags.All))
		{
			case Error<CallState> error:
				return error.Value;
			case AnySharpObject target:
				if (!await PermissionService.Controls(executor, target)) return new CallState(ErrorMessages.Returns.PermissionDenied);
				if (await AttributeService.GetAttributeAsync(executor, target, attribute, IAttributeService.AttributeMode.Read, parent: true) is not SharpAttribute[])
					return new CallState(ErrorMessages.Returns.NoSuchAttribute);
				return await FormOf(parser, new Library.Models.Forms.FormTrigger(target.Object().DBRef, attribute.ToUpperInvariant()),
					Arg(args, 0), Arg(args, 2), [.. Rest(args, 3)]);
			default:
				return new CallState(ErrorMessages.Returns.NotFound);
		}
	}

	/// <summary>The form kept and laid out: on a card unless its options say otherwise.</summary>
	private async ValueTask<CallState> FormOf(IMUSHCodeParser parser, FormAction action, MString options, MString buttonText, IReadOnlyList<MString> fieldArgs)
	{
		var button = buttonText.ToPlainText().Trim();
		if (button.Length == 0 || button.Any(char.IsControl)) return new CallState("#-1 A FORM NEEDS A BUTTON");
		var fill = OptionText(options, "fill") is { Length: > 0 } written ? written : "@fill";
		if (fill.Any(char.IsControl)) return new CallState("#-1 INVALID FILL COMMAND");
		if (fieldArgs.Count is 0 or > MaxFormFields) return new CallState("#-1 A FORM TAKES 1 TO 10 FIELDS");
		var drafts = new List<FieldDraft>(fieldArgs.Count);
		foreach (var argument in fieldArgs)
		{
			if (ReadField(argument.ToPlainText()) is not { } draft) return new CallState("#-1 FORM FIELDS COME FROM FIELD()");
			drafts.Add(draft);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var rules = ImmutableArray.CreateBuilder<FieldRule>(drafts.Count);
		foreach (var draft in drafts)
		{
			switch (await FieldRuleOf(parser, executor, draft))
			{
				case Error<string> error: return new CallState(error.Value);
				case FieldRule rule: rules.Add(rule); break;
			}
		}
		switch (await FormLock(executor, options))
		{
			case Error<string> error:
				return new CallState(error.Value);
			case var found:
				var form = await KeepForm(new SharpForm("", button, [.. drafts.Select(draft => draft.Field)], action, executor.Object().DBRef)
				{
					Rules = rules.All(rule => rule.IsNone) ? [] : rules.ToImmutable(),
					Lock = found is string key ? key : null,
				});
				return LaidOutForm(parser, form, action, options, fill);
		}
	}

	/// <summary>The form laid out: on a card unless its options say otherwise.</summary>
	private CallState LaidOutForm(IMUSHCodeParser parser, SharpForm form, FormAction action, MString options, string fill)
	{
		var hint = action is FormCommand command ? command.Command : null;
		var fillable = new Fillable(new FormMarkup(form.Id, form.Button, form.Fields) { Hint = hint }) { Otherwise = FormOtherwise(form, fill) };
		var palette = HousePalette();
		return Laidout(parser, FormOptions(role => palette?[role] ?? ToneMarkup.Standard(role)), options, new Card(fillable));
	}

	/// <summary>
	/// What the game checks for <paramref name="draft"/>: its choices' values, and its check found as
	/// <paramref name="executor"/>, who must control the check's object, as <c>formtrigger()</c> asks.
	/// </summary>
	private async ValueTask<Result<FieldRule>> FieldRuleOf(IMUSHCodeParser parser, AnySharpObject executor, FieldDraft draft)
	{
		if (draft.Check is not { } written) return new FieldRule { Values = draft.Values };
		if (HelperFunctions.SplitObjectAndAttr(written) is not { Object: var name, Attribute: { Length: > 0 } attribute })
			return new Error<string>("#-1 A CHECK IS AN OBJECT/ATTRIBUTE");
		switch (await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor, name, LocateFlags.All))
		{
			case AnySharpObject holder:
				if (!await PermissionService.Controls(executor, holder)) return new Error<string>(ErrorMessages.Returns.PermissionDenied);
				if (await AttributeService.GetAttributeAsync(executor, holder, attribute, IAttributeService.AttributeMode.Read, parent: true) is not SharpAttribute[])
					return new Error<string>(ErrorMessages.Returns.NoSuchAttribute);
				return new FieldRule { Values = draft.Values, Check = new FormCheck(holder.Object().DBRef, attribute.ToUpperInvariant()) };
			case Error<CallState> error:
				return new Error<string>(error.Value.Message?.ToPlainText() ?? ErrorMessages.Returns.NotFound);
			default:
				return new Error<string>(ErrorMessages.Returns.NotFound);
		}
	}

	/// <summary>
	/// The <c>lock</c> written in a form's options, bound as <paramref name="executor"/> so <c>me</c> and names keep
	/// meaning what they meant to the form's author; <see cref="NotFound"/> when there is none.
	/// </summary>
	private async ValueTask<FoundResult<string>> FormLock(AnySharpObject executor, MString options)
	{
		if (OptionText(options, "lock") is not { Length: > 0 } key) return new NotFound();
		return await LockService.BindAsync(key, executor) switch
		{
			string bound => bound,
			_ => new Error<string>(ErrorMessages.Returns.InvalidLock),
		};
	}

	/// <summary>The text of option <paramref name="key"/> in <paramref name="options"/>, trimmed; null when it is not there.</summary>
	private static string? OptionText(MString options, string key) =>
		OptionObject.Read(options) is IReadOnlyList<OptionObject.Member> members && members.FirstOrDefault(member => member.Key == key) is { } member
			? member.Value.ToPlainText().Trim()
			: null;

	/// <summary>
	/// <paramref name="form"/> kept under its id: the first eight hex digits of a hash of what it holds and who wrote it,
	/// moved on past any id a different form already holds.
	/// </summary>
	private async ValueTask<SharpForm> KeepForm(SharpForm form)
	{
		var content = FormContent(form);
		for (var attempt = 0; ; attempt++)
		{
			var hash = SHA256.HashData(Encoding.UTF8.GetBytes(attempt == 0 ? content : $"{content}\0{attempt}"));
			var keyed = form with { Id = Convert.ToHexStringLower(hash, 0, 4) };
			switch (await Mediator.Send(new GetFormQuery(keyed.Id), ExecutionBudget.CurrentToken))
			{
				case SharpForm kept when kept.Equals(keyed):
					return kept;
				case SharpForm:
					continue;
				default:
					// The save keeps whatever another caller stored first, so read the id again before using it.
					await Mediator.Send(new SaveFormCommand(keyed), ExecutionBudget.CurrentToken);
					attempt--;
					continue;
			}
		}
	}

	private static string FormContent(SharpForm form)
	{
		var action = form.Action switch
		{
			FormCommand command => $"command\0{command.Command}",
			Library.Models.Forms.FormTrigger trigger => $"trigger\0#{trigger.Target.Number}\0{trigger.Attribute}",
			_ => "",
		};
		var rules = form.Rules.Select(rule => string.Join('\u0001', [rule.Check is { } check ? $"#{check.Object.Number}/{check.Attribute}" : "", .. rule.Values]));
		return string.Join('\0', [$"#{form.Author.Number}", action, form.Button, .. form.Fields.Select(field => FieldJson(new FieldDraft(field))),
			.. form.Lock is { } key ? [$"lock\0{key}"] : Array.Empty<string>(), .. rules]);
	}

	/// <summary>
	/// What a reader whose client draws no forms sees: each field in words, then a link that runs
	/// <paramref name="fill"/> with the form's id after it, or for a client without links the line that says to type it.
	/// </summary>
	private static Block FormOtherwise(SharpForm form, string fill)
	{
		var type = $"{fill} {form.Id}";
		return new Stack([
			new Bullets([.. form.Fields.Select(field => (Block)new TextBlock(MarkupText.Plain(FieldInWords(field))))]),
			new MarkupString.Layout.Linked(new TextBlock(MarkupText.Wrap(AnsiMarkup.Create(linkUrl: type, linkKind: LinkKind.Command, linkText: type), "Fill in this form")))
			{
				Otherwise = new TextBlock(MarkupText.Plain($"Type {type} to fill it in.")),
			},
		]);
	}

	/// <summary>A field as words: its label, and what it takes when that is not plain text.</summary>
	private static string FieldInWords(FormField field)
	{
		var required = field.Required ? ", required" : "";
		return field.Kind switch
		{
			FormFieldKind.Choice => $"{field.Label}: {FormService.Joined(field.Choices)}{required}",
			FormFieldKind.Check => field.Required ? $"{field.Label} (must be yes)" : $"{field.Label} (yes or no)",
			FormFieldKind.Number => $"{field.Label} (a number{required})",
			FormFieldKind.Long => $"{field.Label} (several lines{required})",
			_ => field.Required ? $"{field.Label} (required)" : field.Label,
		};
	}

	/// <summary><paramref name="text"/> without one pair of braces round the whole of it.</summary>
	private static string Unbraced(string text) =>
		text.Length >= 2 && text[0] == '{' && text[^1] == '}' ? text[1..^1].Trim() : text;

	/// <summary>A field as field() writes it.</summary>
	private static string FieldJson(FieldDraft draft)
	{
		var field = draft.Field;
		var buffer = new ArrayBufferWriter<byte>();
		using (var writer = new Utf8JsonWriter(buffer))
		{
			writer.WriteStartObject();
			writer.WriteString("kind", FieldKindNames[(int)field.Kind]);
			writer.WriteString("label", field.Label);
			if (!field.Choices.IsDefaultOrEmpty)
			{
				writer.WriteStartArray("choices");
				foreach (var choice in field.Choices) writer.WriteStringValue(choice);
				writer.WriteEndArray();
			}
			if (field.Required) writer.WriteBoolean("required", true);
			if (field.Min is { } min) writer.WriteNumber("min", min);
			if (field.Max is { } max) writer.WriteNumber("max", max);
			if (field.Placeholder is not null) writer.WriteString("placeholder", field.Placeholder);
			if (field.Value is not null) writer.WriteString("value", field.Value);
			if (field.Hint is not null) writer.WriteString("hint", field.Hint);
			if (field.Width is { } width) writer.WriteNumber("width", width);
			if (!draft.Values.IsDefaultOrEmpty)
			{
				writer.WriteStartArray("values");
				foreach (var value in draft.Values) writer.WriteStringValue(value);
				writer.WriteEndArray();
			}
			if (draft.Check is not null) writer.WriteString("check", draft.Check);
			writer.WriteEndObject();
		}
		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	/// <summary>A field from what field() writes, or null when it is not one.</summary>
	private static FieldDraft? ReadField(string json)
	{
		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("kind", out var kindElement) || Array.IndexOf(FieldKindNames, kindElement.GetString()) is not (>= 0 and var kind)
				|| !root.TryGetProperty("label", out var labelElement) || labelElement.GetString() is not { Length: > 0 } label) return null;
			var field = new FormField((FormFieldKind)kind, label)
			{
				Choices = root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array
					? [.. choices.EnumerateArray().Select(choice => choice.GetString() ?? "")]
					: [],
				Required = root.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.True,
				Min = root.TryGetProperty("min", out var min) && min.TryGetInt32(out var least) ? least : null,
				Max = root.TryGetProperty("max", out var max) && max.TryGetInt32(out var most) ? most : null,
				Placeholder = root.TryGetProperty("placeholder", out var placeholder) ? placeholder.GetString() : null,
				Value = root.TryGetProperty("value", out var value) ? value.GetString() : null,
				Hint = root.TryGetProperty("hint", out var hint) ? hint.GetString() : null,
				Width = root.TryGetProperty("width", out var width) && width.TryGetInt32(out var cells) && cells is >= 1 and <= MaxFieldWidth ? cells : null,
			};
			ImmutableArray<string> values = root.TryGetProperty("values", out var valueList) && valueList.ValueKind == JsonValueKind.Array
				? [.. valueList.EnumerateArray().Select(item => item.GetString() ?? "")]
				: [];
			if (field.Kind == FormFieldKind.Choice && (field.Choices.IsEmpty || !ChoicesDiffer(field.Choices))) return null;
			if (!values.IsEmpty && values.Length != field.Choices.Length) return null;
			return new FieldDraft(field)
			{
				Values = values,
				Check = root.TryGetProperty("check", out var check) ? check.GetString() : null,
			};
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return null;
		}
	}
}
