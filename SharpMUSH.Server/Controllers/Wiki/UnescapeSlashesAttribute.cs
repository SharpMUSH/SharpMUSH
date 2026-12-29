using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Turns <c>%2F</c> back into <c>/</c> in an action's <c>slug</c> and <c>category</c>. A subpage's name holds a slash
/// (<c>house/rules</c>), which a caller escapes to keep it in one part of the address, and ASP.NET Core leaves an escaped
/// slash in a route value as it was sent. A name that itself holds the text <c>%2F</c> arrives as the same route value, so
/// the address as it was sent tells the two apart.
/// </summary>
public sealed class UnescapeSlashesAttribute : ActionFilterAttribute
{
	private const string EscapedSlash = "%2F";
	private static readonly string[] Names = ["slug", "category"];

	public override void OnActionExecuting(ActionExecutingContext context)
	{
		foreach (var name in Names)
		{
			if (context.RouteData.Values.ContainsKey(name) && context.ActionArguments.TryGetValue(name, out var held)
				&& held is string value && value.Contains(EscapedSlash, StringComparison.OrdinalIgnoreCase))
				context.ActionArguments[name] = Unescape(value, context.HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget);
		}
	}

	/// <summary><paramref name="value"/> as the part of <paramref name="rawTarget"/> it was read from spells it.</summary>
	private static string Unescape(string value, string? rawTarget)
	{
		var sent = (rawTarget ?? string.Empty).Split('?')[0].Split('/')
			.FirstOrDefault(part => string.Equals(AsRouteValue(part), value, StringComparison.OrdinalIgnoreCase));
		return sent is null ? value.Replace(EscapedSlash, "/", StringComparison.OrdinalIgnoreCase) : Uri.UnescapeDataString(sent);
	}

	// ASP.NET Core decodes every escape of a part of the path but the slash's.
	private static string AsRouteValue(string part) =>
		Uri.UnescapeDataString(part.Replace(EscapedSlash, "%252F", StringComparison.OrdinalIgnoreCase));
}
