using System.Runtime.CompilerServices;

namespace SharpMUSH.Tests.Infrastructure;

/// <summary>Keeps every test host from looking online for newer versions of the bundled packages.</summary>
internal static class OfflineBundledPackages
{
#pragma warning disable CA2255 // The hosts of several test assemblies are built from this one, before any of their own code runs.
	[ModuleInitializer]
	internal static void TurnOff() => Environment.SetEnvironmentVariable("SHARPMUSH_BUNDLED_UPDATES_URL", "false");
#pragma warning restore CA2255
}
