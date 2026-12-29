using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services;

/// <summary>The longest value an attribute may hold, in UTF-8 bytes of its plain text.</summary>
internal static class AttributeValueLimit
{
	/// <summary>
	/// Whether a value of <paramref name="bytes"/> bytes is too long for <paramref name="obj"/>:
	/// <c>max_attribute_value_length</c>, or <c>max_wizard_attribute_value_length</c> where that is longer and the
	/// object's owner is a wizard.
	/// </summary>
	public static async ValueTask<bool> IsTooLongAsync(LimitOptions limits, SharpObject obj, int bytes,
		CancellationToken cancellationToken = default)
	{
		if (bytes <= limits.MaxAttributeValueLength) return false;
		if (bytes > limits.MaxWizardAttributeValueLength) return true;

		AnySharpObject owner = await obj.Owner.WithCancellation(cancellationToken);
		return !await owner.IsWizard(cancellationToken);
	}
}
