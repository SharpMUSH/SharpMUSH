using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

namespace SharpMUSH.Benchmarks;

public class Program
{
	/// <summary>
	/// How long BenchmarkDotNet may take to build the project it generates for a class. That build compiles the engine
	/// again, which on a GitHub runner takes about as long as the library's default limit of two minutes. Set for the
	/// whole run, because not every class has <see cref="AdaptiveBenchmarkConfig"/>.
	/// </summary>
	private static readonly TimeSpan BuildLimit = TimeSpan.FromMinutes(10);

	public static async Task<int> Main(string[] args)
	{
		if (args is ["profile", ..])
		{
			await ProfileHarness.RunAsync(args[1..]);
			return 0;
		}

		var config = ManualConfig.Create(DefaultConfig.Instance).WithBuildTimeout(BuildLimit);
		var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config).ToArray();
		// Only measured CI shards opt in. Discovery, information and interactive invocations
		// deliberately return no summaries, and the profile harness is independent of BenchmarkDotNet.
		if (!string.Equals(Environment.GetEnvironmentVariable("SHARPMUSH_REQUIRE_BENCHMARK_RESULTS"), "true",
					StringComparison.OrdinalIgnoreCase))
		{
			return 0;
		}

		var failed = summaries.Length == 0;
		if (failed)
		{
			Console.Error.WriteLine("BenchmarkDotNet produced no summaries. Check the filter and validation messages above.");
		}

		foreach (var summary in summaries)
		{
			foreach (var error in summary.ValidationErrors.Where(error => error.IsCritical))
			{
				failed = true;
				Console.Error.WriteLine($"Benchmark validation failed: {error.Message}");
			}

			if (summary.Reports.Length == 0)
			{
				failed = true;
				Console.Error.WriteLine($"No benchmark reports were produced for {summary.Title}.");
			}

			foreach (var report in summary.Reports)
			{
				if (!report.Success || report.ResultStatistics is null)
				{
					failed = true;
					Console.Error.WriteLine($"Benchmark failed or produced no measurements: {report.BenchmarkCase.DisplayInfo}");
				}
			}
		}

		return failed ? 1 : 0;
	}
}
