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
	/// <summary>Value equality, the fields compared item by item.</summary>
	public bool Equals(SharpForm? other) =>
		other is not null && Id == other.Id && Button == other.Button && Action.Equals(other.Action) && Author == other.Author
		&& Fields.AsSpan().SequenceEqual(other.Fields.AsSpan());

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Id, Button, Author, Fields.Length);
}

/// <summary>A form that runs <paramref name="Command"/> as the player who sends it, with <c>%0</c>-<c>%9</c> its values.</summary>
public sealed record FormCommand(string Command);

/// <summary>
/// A form that queues <paramref name="Attribute"/> on <paramref name="Target"/>, as <c>@trigger</c> does, with
/// <c>%0</c>-<c>%9</c> its values and <c>%#</c> the player who sends it.
/// </summary>
public sealed record FormTrigger(DBRef Target, string Attribute);

/// <summary>What sending a form does.</summary>
public union FormAction(FormCommand, FormTrigger);
