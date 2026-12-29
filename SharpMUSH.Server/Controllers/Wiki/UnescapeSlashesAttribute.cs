using Microsoft.AspNetCore.Mvc.Filters;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Turns <c>%2F</c> back into <c>/</c> in an action's <c>slug</c> and <c>category</c>. A subpage's name holds a slash
/// (<c>house/rules</c>), which a caller escapes to keep it in one part of the address, and ASP.NET Core leaves an escaped
/// slash in a route value as it was sent.
/// </summary>
public sealed class UnescapeSlashesAttribute : ActionFilterAttribute
{
	private static readonly string[] Names = ["slug", "category"];

	public override void OnActionExecuting(ActionExecutingContext context)
	{
		foreach (var name in Names)
		{
			if (context.RouteData.Values.ContainsKey(name) && context.ActionArguments.TryGetValue(name, out var held)
				&& held is string value)
				context.ActionArguments[name] = value.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);
		}
	}
}
