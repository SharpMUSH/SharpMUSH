using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpMUSH.Library.Attributes;
using SharpMUSH.CodeAnalysis;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Plugins;
using ModelContextProtocol;
using SharpMUSH.Server.Mcp;

namespace SharpMUSH.Plugins.Mcp;

/// <summary>Optional boot-time transport; the host owns identity, authorization and analysis.</summary>
[SharpPlugin]
public sealed class McpPlugin : PluginBase, IServiceRegistrar, IEndpointContributor
{
	public override string Id => "mcp";

	// Replies keep their null members: an output schema lists every member of a record as required, nullable ones
	// included, and the SDK's own options leave nulls out.
	private static readonly JsonSerializerOptions ToolJson = new(McpJsonUtilities.DefaultOptions)
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.Never
	};

	public void RegisterServices(IServiceCollection services)
	{
		services.AddOptions<McpOptions>().BindConfiguration(McpOptions.Section);
		services.AddHttpContextAccessor();
		services.TryAddSingleton(TimeProvider.System);
		services.AddSingleton<McpDocumentStore>();
		services.AddSingleton<McpHttpAdmission>();
		services.AddSingleton(provider => new McpAnalysisExecutor(provider.GetRequiredService<AnalysisExecutor>()));
		services.AddMcpServer().WithHttpTransport(options => options.Stateless = true).WithTools<MushTools>(ToolJson);
	}

	public void MapEndpoints(IEndpointRouteBuilder endpoints)
	{
		_ = endpoints.ServiceProvider.GetRequiredService<IAnalysisSessionFactory>();
		var options = endpoints.ServiceProvider.GetRequiredService<IOptions<McpOptions>>().Value;
		var logger = endpoints.ServiceProvider.GetRequiredService<ILogger<McpPlugin>>();
		if (!options.Enabled)
		{
			logger.LogInformation("[MCP] Transport disabled by configuration.");
			return;
		}
		endpoints.MapMcp(options.Path).WithMcpAdmission()
			.RequireRateLimiting(AnalysisTransportSecurity.RateLimitPolicy)
			.RequireAuthorization(AnalysisTransportSecurity.Policy);
		// Stateless transport has no server-initiated SSE stream. An explicit endpoint avoids
		// the host's reserved-path fallback hiding method-not-allowed as 404.
		endpoints.MapGet(options.Path, () => Results.StatusCode(StatusCodes.Status405MethodNotAllowed))
			.RequireRateLimiting(AnalysisTransportSecurity.RateLimitPolicy)
			.RequireAuthorization(AnalysisTransportSecurity.Policy);
		logger.LogInformation("[MCP] Transport mapped at {Path} with host analysis policy.", options.Path);
	}
}
