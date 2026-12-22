using System.Collections.Immutable;

namespace SharpMUSH.Library.Models.Forms;

/// <summary>
/// A form the game has shown someone, kept so it can be sent back by its <see cref="Id"/>: what it asks for and
/// what sending it does. The id is made from all of that and the author, so showing one form twice keeps one row.
/// </summary>
/// <param name="Id">The id a client sends it back by.</param>
/// <param name="Button">What its button says.</param>
/// <param name="Fields">What it asks for, in order.</param>
/// <param name="Action">What sending it does.</param>
/// <param name="Author">Who wrote it: the object whose code called <c>form()</c> or <c>formtrigger()</c>.</param>
public sealed record SharpForm(string Id, string Button, ImmutableArray<FormField> Fields, FormAction Action, DBRef Author)
{
	/// <summary>
	/// What the game checks for each field beyond what a client can check, in the order of <see cref="Fields"/>; a field
	/// past its end has none.
	/// </summary>
	public ImmutableArray<FieldRule> Rules { get; init; } = [];

	/// <summary>The lock key the player who sends it must pass, bound to objids; anyone may send it when null.</summary>
	public string? Lock { get; init; }

	/// <summary>What the game checks for field <paramref name="index"/>.</summary>
	public FieldRule RuleFor(int index) => index < Rules.Length ? Rules[index] : FieldRule.None;

	/// <summary>Value equality, the fields and rules compared item by item.</summary>
	public bool Equals(SharpForm? other) =>
		other is not null && Id == other.Id && Button == other.Button && Action.Equals(other.Action) && Author == other.Author
		&& Lock == other.Lock && Fields.AsSpan().SequenceEqual(other.Fields.AsSpan()) && Rules.AsSpan().SequenceEqual(other.Rules.AsSpan());

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Id, Button, Author, Fields.Length);
}

/// <summary>
/// What the game checks for one field of a form, on top of its kind and limits: what each choice sends, and an attribute
/// whose result refuses the answer.
/// </summary>
public sealed record FieldRule
{
	/// <summary>A field with nothing more to check.</summary>
	public static FieldRule None { get; } = new();

	/// <summary>What each of a choice field's choices sends, in their order; empty when a choice sends its own words.</summary>
	public ImmutableArray<string> Values { get; init; } = [];

	/// <summary>The attribute that checks the answer: empty, the answer stands; anything else is the refusal shown.</summary>
	public FormCheck? Check { get; init; }

	/// <summary>Whether there is anything to check.</summary>
	public bool IsNone => Values.IsDefaultOrEmpty && Check is null;

	/// <summary>Value equality, the values compared item by item.</summary>
	public bool Equals(FieldRule? other) =>
		other is not null && Check == other.Check
		&& (Values.IsDefault ? [] : Values).AsSpan().SequenceEqual((other.Values.IsDefault ? [] : other.Values).AsSpan());

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Check, Values.IsDefault ? 0 : Values.Length);
}

/// <summary>An attribute run as <c>u()</c> runs it to check a form's answer: <c>%0</c> the answer, <c>%1</c> the player sending it.</summary>
public sealed record FormCheck(DBRef Object, string Attribute);

/// <summary>A form that runs <paramref name="Command"/> as the player who sends it, with <c>%0</c>-<c>%9</c> its values.</summary>
public sealed record FormCommand(string Command);

/// <summary>
/// A form that queues <paramref name="Attribute"/> on <paramref name="Target"/>, as <c>@trigger</c> does, with
/// <c>%0</c>-<c>%9</c> its values and <c>%#</c> the player who sends it.
/// </summary>
public sealed record FormTrigger(DBRef Target, string Attribute);

/// <summary>What sending a form does.</summary>
public union FormAction(FormCommand, FormTrigger);
