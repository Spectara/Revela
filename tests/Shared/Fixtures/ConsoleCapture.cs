using System.CommandLine;
using System.Globalization;

using Spectre.Console;
using Spectre.Console.Rendering;

namespace Spectara.Revela.Tests.Shared.Fixtures;

/// <summary>
/// Runs code against a colorless Spectre console and captures its output.
/// </summary>
/// <remarks>
/// Swaps the global <see cref="AnsiConsole.Console"/>, so test classes using it must be marked
/// <c>[DoNotParallelize]</c>. On the <see cref="RunAsync"/> console any Spectre prompt throws, which
/// makes an unexpected prompt fail the test instead of hanging it.
/// </remarks>
public static class ConsoleCapture
{
    /// <summary>
    /// Runs <paramref name="action"/> and returns its exit code and console output.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(Func<Task<int>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var originalConsole = AnsiConsole.Console;
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            // CI environments (GitHub Actions, Azure Pipelines, …) would switch ANSI back on.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 240;
        AnsiConsole.Console = console;

        try
        {
            var exitCode = await action();
            return (exitCode, writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = originalConsole;
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> against an interactive console: prompts read
    /// <paramref name="input"/> key by key (<c>\r</c> is Enter) and then press Enter,
    /// accepting each prompt's default or satisfying a direct key wait, once the input is used up.
    /// Fails if too many defaults are requested, so a prompt that repeatedly rejects its default
    /// cannot hang the test.
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunInteractiveAsync(Func<Task<int>> action, string input = "")
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(input);

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var inner = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
            // Selection prompts need ANSI cursor control; no colors keeps the text assertable.
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.Yes,
            Out = new AnsiConsoleOutput(writer),
        });
        inner.Profile.Width = 240;
        var keys = input.Select(c => c == '\r'
            ? new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false)
            : new ConsoleKeyInfo(c, ConsoleKey.NoName, false, false, false));
        var originalConsole = AnsiConsole.Console;
        AnsiConsole.Console = new ScriptedConsole(inner, keys);

        try
        {
            var exitCode = await action();
            return (exitCode, writer.ToString());
        }
        finally
        {
            AnsiConsole.Console = originalConsole;
        }
    }

    /// <summary>
    /// Parses and invokes <paramref name="command"/> with <paramref name="args"/>.
    /// </summary>
    public static Task<(int ExitCode, string Output)> InvokeAsync(Command command, params string[] args)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync(() =>
        {
            var parseResult = command.Parse(args);
            Assert.IsEmpty(parseResult.Errors, string.Join("; ", parseResult.Errors.Select(e => e.Message)));
            return parseResult.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
        });
    }

    private sealed class ScriptedConsole(IAnsiConsole inner, IEnumerable<ConsoleKeyInfo> keys) : IAnsiConsole, IAnsiConsoleInput
    {
        private readonly Queue<ConsoleKeyInfo> pending = new(keys);
        private int defaultEnters;

        public Profile Profile => inner.Profile;

        public IAnsiConsoleCursor Cursor => inner.Cursor;

        public IAnsiConsoleInput Input => this;

        public IExclusivityMode ExclusivityMode => inner.ExclusivityMode;

        public RenderPipeline Pipeline => inner.Pipeline;

        public void Clear(bool home) => inner.Clear(home);

        public void Write(IRenderable renderable) => inner.Write(renderable);

        public void WriteAnsi(Action<AnsiWriter> action) => inner.WriteAnsi(action);

        public bool IsKeyAvailable() => true;

        public ConsoleKeyInfo? ReadKey(bool intercept)
        {
            if (pending.TryDequeue(out var key))
            {
                return key;
            }

            if (++defaultEnters > 32)
            {
                throw new InvalidOperationException("Interactive test exceeded the limit of default prompt responses.");
            }

            return new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
        }

        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) =>
            Task.FromResult(ReadKey(intercept));
    }
}
