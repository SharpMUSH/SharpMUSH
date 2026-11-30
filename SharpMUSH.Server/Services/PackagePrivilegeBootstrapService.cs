using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Puts each installed package object's <c>privilege:</c> on the role it is under the game's staff roles once at boot,
/// for a game whose staff roles changed while the server was down or without the setup wizard (a RhostMUSH import).
/// </summary>
public sealed class PackagePrivilegeBootstrapService(
	IPackagePrivilegeService privileges,
	ILogger<PackagePrivilegeBootstrapService> logger) : IHostedService
{
	public async Task StartAsync(CancellationToken cancellationToken)
	{
		try
		{
			foreach (var note in await privileges.ReconcilePrivilegesAsync(cancellationToken))
			{
				logger.LogInformation("Package privilege: {Note}", note);
			}
		}
		catch (Exception ex)
		{
			// The game still starts; the objects keep the roles they had until the staff roles are chosen again.
			logger.LogError(ex, "Resolving the installed packages' privileges failed.");
		}
	}

	public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
