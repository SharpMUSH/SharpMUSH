using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Forms;

namespace SharpMUSH.Library;

/// <summary>
/// The forms the game has shown, by id (<c>form()</c>, <c>formtrigger()</c>). Kept for good: the id is made from a
/// form's contents and author, so the table grows only with distinct forms.
/// </summary>
public interface IFormStore
{
	/// <summary>The form <paramref name="id"/>, or <see cref="NotFound"/>.</summary>
	ValueTask<Found<SharpForm>> GetFormAsync(string id, CancellationToken cancellationToken = default);

	/// <summary>Keeps <paramref name="form"/>, unless a form with its id is already kept.</summary>
	ValueTask SaveFormAsync(SharpForm form, CancellationToken cancellationToken = default);
}
