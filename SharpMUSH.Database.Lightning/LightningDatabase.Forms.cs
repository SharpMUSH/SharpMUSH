using MarkupString;
using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Database.Lightning.Store;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning;

/// <summary>
/// <see cref="Library.IFormStore"/>: one row per form, keyed by its id. A form is written once; showing it again finds
/// the row already there and leaves it.
/// </summary>
public partial class LightningDatabase
{
	/// <summary>
	/// Changes no row: the <c>form</c> table is new. The new world format makes an older server, which has no forms,
	/// refuse the world rather than answer every kept form with "There is no form".
	/// </summary>
	internal const string FormMigrationId = "0015_forms";

	private static readonly string[] FormFieldKinds = ["text", "number", "choice", "check", "long"];

	public ValueTask<Found<SharpForm>> GetFormAsync(string id, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return ReadValueTask(tx => tx.FindRecord(Tables.Form, Keys.Str(id)).Select(record => ToForm(id, record)));
	}

	public async ValueTask SaveFormAsync(SharpForm form, CancellationToken cancellationToken = default)
	{
		var record = ToRecord(form);
		await Store.WriteAsync(tx =>
		{
			if (!tx.TryGetRecord(Tables.Form, Keys.Str(form.Id), out _)) tx.PutRecord(Tables.Form, Keys.Str(form.Id), record);
		}, cancellationToken);
	}

	private static FormRecord ToRecord(SharpForm form) => new()
	{
		Button = form.Button,
		Fields = [.. form.Fields.Select((field, index) => new FormFieldRecord
		{
			Kind = FormFieldKinds[(int)field.Kind],
			Label = field.Label,
			Choices = field.Choices.IsDefaultOrEmpty ? null : [.. field.Choices],
			Required = field.Required ? true : null,
			Min = field.Min,
			Max = field.Max,
			Placeholder = field.Placeholder,
			Value = field.Value,
			Hint = field.Hint,
			Width = field.Width,
			Values = form.RuleFor(index).Values is { IsDefaultOrEmpty: false } values ? [.. values] : null,
			CheckObject = form.RuleFor(index).Check?.Object.ToString(),
			CheckAttribute = form.RuleFor(index).Check?.Attribute,
		})],
		Command = form.Action is FormCommand command ? command.Command : null,
		Target = form.Action is FormTrigger trigger ? trigger.Target.ToString() : null,
		Attribute = form.Action is FormTrigger named ? named.Attribute : null,
		Author = form.Author.ToString(),
		Lock = form.Lock,
	};

	private static SharpForm ToForm(string id, FormRecord record)
	{
		FormAction action = record.Target is { } target && DBRef.TryParse(target, out var objid) && objid is { } dbref
			? new FormTrigger(dbref, record.Attribute ?? "")
			: new FormCommand(record.Command ?? "");
		return new SharpForm(id, record.Button,
			[.. record.Fields.Select(field => new FormField(
				Array.IndexOf(FormFieldKinds, field.Kind) is var kind and >= 0 ? (FormFieldKind)kind : FormFieldKind.Text, field.Label)
			{
				Choices = field.Choices is { } choices ? [.. choices] : [],
				Required = field.Required == true,
				Min = field.Min,
				Max = field.Max,
				Placeholder = field.Placeholder,
				Value = field.Value,
				Hint = field.Hint,
				Width = field.Width,
			})],
			action,
			DBRef.TryParse(record.Author, out var author) && author is { } by ? by : default)
		{
			Rules = record.Fields.Any(field => field.Values is not null || field.CheckObject is not null)
				? [.. record.Fields.Select(ToRule)]
				: [],
			Lock = record.Lock,
		};
	}

	private static FieldRule ToRule(FormFieldRecord field) => new()
	{
		Values = field.Values is { } values ? [.. values] : [],
		Check = field.CheckObject is { } checkObject && DBRef.TryParse(checkObject, out var parsed) && parsed is { } holder
			? new FormCheck(holder, field.CheckAttribute ?? "")
			: null,
	};
}
