using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>Refuses dependencies that would make packages need each other, for every installer that records them.</summary>
public static class PackageDependencyLoop
{
	/// <summary>
	/// The refusal for recording <paramref name="proposed"/> as <paramref name="packageId"/>'s dependencies when, with every
	/// other installed package's, they make a loop; null when they do not.
	/// </summary>
	public static async Task<Error<string>?> RefuseAsync(IPackageRegistryService registry, string packageId,
		IReadOnlyList<PackageDependencyRecord> proposed)
	{
		var edges = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
		{
			[packageId] = proposed.Select(d => d.DependsOnId).ToList()
		};
		foreach (var other in (await registry.GetInstalledPackagesAsync()).Where(p => p.Id != packageId))
		{
			edges[other.Id] = (await registry.GetPackageDependenciesAsync(other.Id)).Select(d => d.DependsOnId).ToList();
		}

		// Breadth first from the package: the first path that comes back to it is the loop to name.
		var cameFrom = new Dictionary<string, string>(StringComparer.Ordinal);
		var queue = new Queue<string>([packageId]);
		while (queue.TryDequeue(out var at))
		{
			foreach (var next in edges.GetValueOrDefault(at) ?? [])
			{
				if (next == packageId)
				{
					var loop = new List<string> { packageId };
					for (var step = at; step != packageId; step = cameFrom[step])
					{
						loop.Insert(1, step);
					}

					loop.Add(packageId);
					return new Error<string>($"Plan is blocked: its dependencies make a loop: {PackageSlotCheck.LoopText(loop, "needs", "needs")}.");
				}

				if (cameFrom.TryAdd(next, at))
				{
					queue.Enqueue(next);
				}
			}
		}

		return null;
	}
}
