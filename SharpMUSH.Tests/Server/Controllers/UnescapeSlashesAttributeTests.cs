using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using SharpMUSH.Server.Controllers;

namespace SharpMUSH.Tests.Server.Controllers;

public class UnescapeSlashesAttributeTests
{
	/// <summary>
	/// ASP.NET Core hands over the same route value for a name with a slash and for a name with the text %2f in it. The test
	/// server sends no raw address, so this gives the filter what Kestrel does.
	/// </summary>
	[Test]
	[Arguments("house%2Frules", "/api/wiki/ns/main/house%2Frules?lang=en", "house/rules")]
	[Arguments("house%2frules", "/api/wiki/ns/main/house%2frules", "house/rules")]
	[Arguments("house%2frules", "/api/wiki/ns/main/house%252frules", "house%2frules")]
	[Arguments("a%2fb%2Fc", "/api/wiki/ns/main/a%252fb%2Fc/revisions", "a%2fb/c")]
	[Arguments("house%2Frules", "", "house/rules")]
	[Arguments("house", "/api/wiki/ns/main/house", "house")]
	public async Task ASlug_IsReadAsItWasSent(string value, string rawTarget, string expected)
	{
		var http = new DefaultHttpContext();
		http.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = rawTarget;
		var route = new RouteData();
		route.Values["slug"] = value;
		var arguments = new Dictionary<string, object?> { ["slug"] = value };
		new UnescapeSlashesAttribute().OnActionExecuting(new ActionExecutingContext(
			new ActionContext(http, route, new ActionDescriptor()), [], arguments, new object()));

		await Assert.That(arguments["slug"] as string).IsEqualTo(expected);
	}
}
