using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Validators;

namespace SharpMUSH.Benchmarks;

/// <summary>
/// CI-aware BenchmarkDotNet configuration.
/// Uses <see cref="Job.ShortRun"/> when the CI environment variable is set (GitHub Actions / SHARPMUSH_CI_BENCHMARK),
/// and <see cref="Job.Default"/> for nightly / local runs.
/// </summary>
public class AdaptiveBenchmarkConfig : ManualConfig
{
	/// <summary>Returns true when running inside a CI environment.</summary>
	public static bool IsCi() =>
		string.Equals(Environment.GetEnvironmentVariable("SHARPMUSH_CI_BENCHMARK"), "true", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// How long BenchmarkDotNet may take to build the project it generates for a class. That build compiles the engine
	/// again, which on a GitHub runner takes about as long as the library's default limit of two minutes.
	/// </summary>
	private static readonly TimeSpan BuildLimit = TimeSpan.FromMinutes(10);

	public AdaptiveBenchmarkConfig() : this(job => job)
	{
	}

	/// <param name="adjust">Changes the chosen job for a benchmark class the defaults do not fit.</param>
	protected AdaptiveBenchmarkConfig(Func<Job, Job> adjust)
	{
		AddJob(adjust(IsCi()
			? Job.ShortRun.WithId("CI")
			: Job.Default.WithId("Nightly")));

		WithBuildTimeout(BuildLimit);

		AddDiagnoser(MemoryDiagnoser.Default);
		AddDiagnoser(ThreadingDiagnoser.Default);
		AddDiagnoser(ExceptionDiagnoser.Default);

		AddLogger(ConsoleLogger.Default);
		AddColumnProvider(DefaultColumnProviders.Instance);

		AddValidator(JitOptimizationsValidator.FailOnError);
		AddValidator(RunModeValidator.FailOnError);
		AddValidator(GenericBenchmarksValidator.DontFailOnError);
	}
}
