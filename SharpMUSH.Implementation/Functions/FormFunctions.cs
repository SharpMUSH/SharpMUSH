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
	private static OptionSchema<Laid<Block>> FormOptions(Func<ThemeRole, ThemeColor?> fallback) => OptionSchema<Laid<Block>>.Empty
		.Flag("card", (laid, card) => card || laid.Block is not Card { Body: var body } ? laid : laid with { Block = body })
		.Text("title", (laid, title) => laid.Block is Card card ? laid with { Block = card with { Title = title.Length == 0 ? null : title } } : laid)
		.Custom("background", (laid, value) => !ToneMarkup.TryParse(value.ToPlainText(), out var tone)
			? new Error<string>("#-1 UNKNOWN TONE")
			: laid.Block is Card card ? laid with { Block = card with { Background = ToneMarkup.Tint(tone, fallback(tone.Role)) } } : laid)
		.Width((laid, width) => laid with { Width = width })
		.Theme(laid => laid.ReadTheme, (laid, theme) => laid with { Theme = theme });

	private static OptionSchema<Laid<Block>> FormSchema { get; } = FormOptions(_ => null);

	private static OptionSchema<FormField> FieldSchema { get; } = OptionSchema<FormField>.Empty
		.Flag("required", (field, required) => field with { Required = required })
		.Int("min", -1_000_000_000, 1_000_000_000, (field, min) => field with { Min = min })
		.Int("max", -1_000_000_000, 1_000_000_000, (field, max) => field with { Max = max })
		.Text("placeholder", (field, placeholder) => field with { Placeholder = placeholder.ToPlainText() })
		.Text("value", (field, value) => field with { Value = value.ToPlainText() });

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
			field = field with { Choices = choices };
			options = Arg(args, 3);
		}
		else if (args.ContainsKey("3"))
		{
			return ValueTask.FromResult(new CallState("#-1 ONLY A CHOICE FIELD TAKES CHOICES"));
		}

		return ValueTask.FromResult(FieldSchema.Apply(options, field, applied => new CallState(FieldJson(applied)), error => new CallState(error.Value)));
	}

	/// <summary>
	/// <c>form(&lt;command&gt;, &lt;button&gt;, &lt;options&gt;, &lt;fill command&gt;, &lt;field1&gt;[, ... &lt;fieldN&gt;])</c>
	/// — a form that, sent, runs &lt;command&gt; as the player typing it, <c>%0</c>-<c>%9</c> in it replaced by the
	/// answers. The command is not evaluated here: it is kept as written. &lt;fill command&gt; is what a client that draws
	/// no forms is pointed at, with the form's id after it; empty, it is <c>@fill</c>.
	/// </summary>
	[SharpFunction(Name = "form", MinArgs = 5, MaxArgs = 4 + MaxFormFields, Flags = FunctionFlags.NoParse,
		ParameterNames = ["command", "button", "options", "fill command", "field..."])]
	public async ValueTask<CallState> Form(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var raw = parser.CurrentState.ArgumentList;
		var command = Unbraced(raw[0].Message?.ToPlainText().Trim() ?? "");
		if (command.Length == 0 || command.Any(char.IsControl)) return new CallState("#-1 A FORM NEEDS A COMMAND");
		var evaluated = new List<MString>();
		for (var index = 1; index < raw.Count; index++)
		{
			var result = await raw[index].GetParsedResultAsync();
			evaluated.Add(result.Message ?? MarkupText.Empty);
		}
		return await FormOf(parser, new FormCommand(command), evaluated[0], evaluated[1], evaluated[2], evaluated.Skip(3).ToList());
	}

	/// <summary>
	/// <c>formtrigger(&lt;object&gt;/&lt;attribute&gt;, &lt;button&gt;, &lt;options&gt;, &lt;fill command&gt;, &lt;field1&gt;[, ... &lt;fieldN&gt;])</c>
	/// — a form that, sent, queues the attribute on its object as <c>@trigger</c> does: <c>%0</c>-<c>%9</c> the answers
	/// as given, <c>%#</c> the player who sent it. Whoever calls it must control the object. Its fill command is as
	/// <c>form()</c>'s.
	/// </summary>
	[SharpFunction(Name = "formtrigger", MinArgs = 5, MaxArgs = 4 + MaxFormFields, Flags = FunctionFlags.Regular,
		ParameterNames = ["object/attribute", "button", "options", "fill command", "field..."])]
	public async ValueTask<CallState> FormTrigger(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (HelperFunctions.SplitObjectAndAttr(Arg(args, 0).ToPlainText().Trim()) is not { Object: var name, Attribute: { Length: > 0 } attribute })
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
					Arg(args, 1), Arg(args, 2), Arg(args, 3), [.. Rest(args, 4)]);
			default:
				return new CallState(ErrorMessages.Returns.NotFound);
		}
	}

	/// <summary>The form kept and laid out: on a card unless its options say otherwise.</summary>
	private async ValueTask<CallState> FormOf(IMUSHCodeParser parser, FormAction action, MString buttonText, MString options, MString fillText, IReadOnlyList<MString> fieldArgs)
	{
		var button = buttonText.ToPlainText().Trim();
		if (button.Length == 0 || button.Any(char.IsControl)) return new CallState("#-1 A FORM NEEDS A BUTTON");
		var fill = fillText.ToPlainText().Trim() is { Length: > 0 } written ? written : "@fill";
		if (fill.Any(char.IsControl)) return new CallState("#-1 INVALID FILL COMMAND");
		if (fieldArgs.Count is 0 or > MaxFormFields) return new CallState("#-1 A FORM TAKES 1 TO 10 FIELDS");
		var fields = ImmutableArray.CreateBuilder<FormField>(fieldArgs.Count);
		foreach (var argument in fieldArgs)
		{
			if (ReadField(argument.ToPlainText()) is not { } field) return new CallState("#-1 FORM FIELDS COME FROM FIELD()");
			fields.Add(field);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var form = await KeepForm(new SharpForm("", button, fields.ToImmutable(), action, executor.Object().DBRef));
		var hint = action is FormCommand command ? command.Command : null;
		var fillable = new Fillable(new FormMarkup(form.Id, form.Button, form.Fields) { Hint = hint }) { Otherwise = FormOtherwise(form, fill) };
		var palette = HousePalette();
		return Laidout(parser, FormOptions(role => palette?[role] ?? ToneMarkup.Standard(role)), options, new Card(fillable));
	}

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
		return string.Join('\0', [$"#{form.Author.Number}", action, form.Button, .. form.Fields.Select(FieldJson)]);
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
	private static string FieldJson(FormField field)
	{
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
			writer.WriteEndObject();
		}
		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	/// <summary>A field from what field() writes, or null when it is not one.</summary>
	private static FormField? ReadField(string json)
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
			};
			return field.Kind == FormFieldKind.Choice && field.Choices.IsEmpty ? null : field;
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return null;
		}
	}
}
