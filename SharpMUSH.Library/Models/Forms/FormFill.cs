using System.Collections.Immutable;

namespace SharpMUSH.Library.Models.Forms;

/// <summary>
/// A form being filled in one prompt at a time (<c>@fillform</c>): the field it asks for next, or the confirmation once
/// <paramref name="Index"/> reaches the field count, and the answers so far.
/// </summary>
/// <param name="Form">The form.</param>
/// <param name="Index">The field asked for now, from 0; the field count while it asks to send.</param>
/// <param name="Values">An answer for each field, null where none is given yet.</param>
public sealed record FormFill(SharpForm Form, int Index, ImmutableArray<string?> Values)
{
	/// <summary>A form's first prompt, every answer its field's starting value.</summary>
	public static FormFill Start(SharpForm form) => new(form, 0, [.. form.Fields.Select(field => field.Value)]);

	/// <summary>Whether every field has been asked for and the prompt asks to send.</summary>
	public bool Confirming => Index >= Form.Fields.Length;
}
