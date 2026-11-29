using Microsoft.Extensions.DependencyInjection;

namespace SharpMUSH.Library.Services.DebugCapture;

/// <summary>Registers <see cref="IDebugCaptureService"/>, whose implementation stays inside the library.</summary>
public static class DebugCaptureRegistration
{
	public static IServiceCollection AddDebugCapture(this IServiceCollection services)
		=> services.AddSingleton<IDebugCaptureService, DebugCaptureService>();
}
