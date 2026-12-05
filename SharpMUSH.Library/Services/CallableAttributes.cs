using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// PennMUSH's <c>fetch_ufun_attrib</c> permission gate (<c>src/utils.c:244-253</c>), for everything that runs
/// another object's attribute on a caller's behalf: <c>u()</c> and its family, <c>udefault()</c>,
/// <c>message()</c>/<c>@message</c>, <c>mapsql()</c>.
/// </summary>
public static class CallableAttributes
{
	/// <summary>
	/// The attribute, when <paramref name="executor"/> may READ it (else <c>#-1 NO PERMISSION TO GET ATTRIBUTE</c>)
	/// and then EVALUATE it (else <c>#-1 PERMISSION DENIED</c>). An
	/// <see cref="IAttributeService.AttributeMode.Execute"/> read asks only the second, which is the engine's own
	/// question when an object runs its own code, not a caller's.
	/// </summary>
	public static async ValueTask<OptionalSharpAttributeOrError> GetCallableAttributeAsync(this IAttributeService attributes,
		IPermissionService permissions, AnySharpObject executor, AnySharpObject obj, string attribute, bool parent = true)
	{
		var read = await attributes.GetAttributeAsync(executor, obj, attribute, IAttributeService.AttributeMode.Read, parent);
		return read is SharpAttribute[] chain
			&& !await AttributeService.CheckReadAsync(permissions.CanExecuteAttribute(executor, obj, chain))
				? new Error<string>(ErrorMessages.Returns.PermissionDenied)
				: read;
	}
}
