# Image Processing Benchmarks

Executable benchmarks for Revela's production image path. The suite calls
`NetVipsImageProcessor` and `ImageWorkerPlan` from `src/Features/Generate`, so it
measures the current scan, resize, encode and worker-planning implementation
instead of a copied approximation.

The benchmark executable reuses Generate's existing `revela` friend-assembly
boundary to access those internal implementation types. It is intentionally
not packaged or published as part of Revela.

## Run

```bash
cd benchmarks/ImageProcessing

# All cases
dotnet run -c Release -- --filter *

# One workload
dotnet run -c Release -- --filter *ProcessImage*
dotnet run -c Release -- --filter *ProcessBatch*
dotnet run -c Release -- --filter *ReadMetadata*

# One invocation per case, without statistical analysis
dotnet run -c Release -- --filter * --job dry
```

Benchmarks run in-process by default and use one warmup plus three measured
iterations. Override either choice by supplying `--inProcess`/`--job` options
explicitly. The deterministic 6000×4000 source JPEG is created once under the
system temporary directory's `revela-benchmarks` folder.

## Workloads

| Benchmark | Coverage |
|-----------|----------|
| `ProcessImageBenchmark` | One 24 MP photo across current Lumina sizes, with JPG, WebP, AVIF and combined JPG/WebP cases |
| `ProcessBatchBenchmark` | Eight 24 MP photos through the production `ImageWorkerPlan`, for common and all-format batches |
| `ReadMetadataBenchmark` | Dimensions, EXIF/XMP and the shrink-on-load colour/gamut scan for one photo |

Every processing iteration starts from a clean, isolated output directory.
Compare Release builds on the same machine and keep the benchmark process
otherwise idle for useful results.
