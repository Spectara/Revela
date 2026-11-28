using BenchmarkDotNet.Attributes;
using Spectara.Revela.Features.Generate.Services;

namespace Spectara.Revela.Benchmarks.ImageProcessing;

/// <summary>
/// Encodes one 24 MP photo in the current Lumina responsive sizes and configured formats.
/// </summary>
[MemoryDiagnoser]
public sealed class ProcessImageBenchmark
{
    private const int Width = 6000;
    private const int Height = 4000;

    private NetVipsImageProcessor processor = null!;
    private string sourcePath = null!;
    private string outputDirectory = null!;
    private IReadOnlyDictionary<string, int> formats = null!;

    [Params("jpg", "webp", "avif", "jpg,webp")]
    public string Formats { get; set; } = "jpg";

    [GlobalSetup]
    public void Setup()
    {
        processor = ImageBenchmarkFixture.CreateProcessor();
        sourcePath = ImageBenchmarkFixture.GetTestImage(Width, Height);
        outputDirectory = ImageBenchmarkFixture.CreateOutputDirectory("process");
        formats = ImageBenchmarkFixture.ParseFormats(Formats);
        ImageBenchmarkFixture.ApplyWorkerPlan(imageCount: 1, formats);
    }

    [IterationSetup]
    public void IterationSetup() => ImageBenchmarkFixture.ClearDirectory(outputDirectory);

    [GlobalCleanup]
    public void Cleanup() => ImageBenchmarkFixture.DeleteDirectory(outputDirectory);

    [Benchmark]
    public async Task<int> ProcessImage()
    {
        var options = ImageBenchmarkFixture.CreateOptions(
            formats,
            outputDirectory,
            "photo",
            Width,
            Height);
        var image = await processor.ProcessImageAsync(sourcePath, options);
        return image.Variants.Count;
    }
}
