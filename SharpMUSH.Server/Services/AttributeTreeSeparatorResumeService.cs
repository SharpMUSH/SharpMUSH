using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Carries on, in the background, a change of attribute tree separators (<c>@dbconfig/set</c>) a restart left
/// running, from the object it had reached. Startup does not wait for it.
/// </summary>
public class AttributeTreeSeparatorResumeService(IAttributeTreeSeparatorConversion conversion,
	ILogger<AttributeTreeSeparatorResumeService> logger) : IHostedService
{
	public async Task StartAsync(CancellationToken cancellationToken)
	{
		try
		{
			await conversion.ResumeAsync(cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning(ex, "Could not resume the attribute tree separator change; it resumes at the next start.");
		}
	}

	public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
