using BenchmarkDotNet.Running;

namespace Spectara.Revela.Benchmarks.ImageProcessing;

public sealed class Program
{
    public static void Main(string[] args) =>
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(WithDefaults(args));

    private static string[] WithDefaults(string[] args)
    {
        List<string> result = [.. args];

        // The executable deliberately uses the "revela" assembly name to reuse the
        // Generate assembly's existing friend boundary for internal image APIs.
        // Keep BenchmarkDotNet in-process so it does not require matching project names.
        if (!HasOption(args, "--inProcess", "-i"))
        {
            result.Add("--inProcess");
        }

        // Full-resolution AVIF encodes are intentionally expensive; retain useful
        // repeatability without making routine comparisons impractically long.
        if (!HasOption(args, "--job", "-j"))
        {
            result.AddRange(["--warmupCount", "1", "--iterationCount", "3"]);
        }

        return [.. result];
    }

    private static bool HasOption(
        string[] args,
        string longName,
        string shortName) =>
        args.Any(arg => arg.Equals(longName, StringComparison.OrdinalIgnoreCase)
            || arg.Equals(shortName, StringComparison.Ordinal));
}
