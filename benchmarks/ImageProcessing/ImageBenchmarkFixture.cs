using System.Collections.Frozen;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetVips;
using Spectara.Revela.Features.Generate.Infrastructure;
using Spectara.Revela.Features.Generate.Models;
using Spectara.Revela.Features.Generate.Services;
using Spectara.Revela.Sdk.Configuration;
using Image = NetVips.Image;

namespace Spectara.Revela.Benchmarks.ImageProcessing;

/// <summary>
/// Shared setup that exercises the production image processor and worker plan.
/// </summary>
internal static class ImageBenchmarkFixture
{
    private const int JpegQuality = 95;

    /// <summary>
    /// Responsive sizes configured by the bundled Lumina theme.
    /// </summary>
    public static IReadOnlyList<int> LuminaSizes { get; } =
        [160, 320, 480, 640, 720, 960, 1280, 1440, 1920, 2560];

    private static readonly FrozenDictionary<string, int> DefaultQualities =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["jpg"] = 90,
            ["webp"] = 85,
            ["avif"] = 75
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static NetVipsImageProcessor CreateProcessor() => new(
        NullLogger<NetVipsImageProcessor>.Instance,
        new CameraModelMapper(new FixedOptionsMonitor<GenerateConfig>(new GenerateConfig())));

    public static IReadOnlyDictionary<string, int> ParseFormats(string formats) => formats
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToDictionary(format => format, format => DefaultQualities[format], StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, int> DefaultEfforts(
        IReadOnlyDictionary<string, int> formats) =>
        formats.ContainsKey("avif")
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["avif"] = ImageConfig.DefaultAvifEffort
            }
            : [with(StringComparer.OrdinalIgnoreCase)];

    public static ImageProcessingOptions CreateOptions(
        IReadOnlyDictionary<string, int> formats,
        string outputDirectory,
        string imageSlug,
        int width,
        int height) => new()
        {
            Formats = formats,
            Efforts = DefaultEfforts(formats),
            Sizes = [.. LuminaSizes, Math.Max(width, height)],
            OutputDirectory = outputDirectory,
            ImageSlug = imageSlug,
            ResizeMode = "longest",
            Width = width,
            Height = height,
            MaxSize = 0
        };

    public static int ApplyWorkerPlan(
        int imageCount,
        IReadOnlyDictionary<string, int> formats)
    {
        var plan = ImageWorkerPlan.Create(
            Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            configuredWorkers: null,
            imageCount,
            encodesAvif: formats.ContainsKey("avif"));
        NetVipsImageProcessor.SetThreadsPerImage(plan.ThreadsPerImage);
        return plan.Workers;
    }

    /// <summary>
    /// Returns a cached deterministic, photo-like JPEG with camera dimensions.
    /// </summary>
    public static string GetTestImage(int width, int height)
    {
        var directory = Path.Combine(Path.GetTempPath(), "revela-benchmarks");
        Directory.CreateDirectory(directory);
        var fileName = string.Create(
            CultureInfo.InvariantCulture,
            $"source-{width}x{height}-q{JpegQuality}.jpg");
        var path = Path.Combine(directory, fileName);
        if (File.Exists(path))
        {
            return path;
        }

        using var noise = Image.Gaussnoise(width, height, mean: 128, sigma: 40, seed: 42);
        using var smooth = noise.Gaussblur(1.5);
        using var rotated = smooth.Rot180();
        using var flipped = smooth.Flip(Enums.Direction.Horizontal);
        using var rgb = smooth.Bandjoin(rotated, flipped);
        using var srgb = rgb.Cast(Enums.BandFormat.Uchar).Copy(
            interpretation: Enums.Interpretation.Srgb);
        var temporaryPath = path + $".{Guid.NewGuid():N}.tmp.jpg";

        try
        {
            srgb.Jpegsave(temporaryPath, q: JpegQuality);
            File.Move(temporaryPath, path);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

        return path;
    }

    public static string CreateOutputDirectory(string name)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "revela-benchmarks",
            $"{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static void ClearDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            File.Delete(file);
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            Directory.Delete(child, recursive: true);
        }
    }

    public static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FixedOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
