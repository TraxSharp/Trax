using System.Collections.Concurrent;
using System.Diagnostics;

namespace ShopfrontRecordings;

// The shop's worker as a process of its own, started from its build output the way `dotnet run`
// leaves it, in Development, on the recorder's database. Kill ends it as `kill -9` would: no
// shutdown, no chance to say what it was doing.
internal sealed class WorkerProcess : IAsyncDisposable
{
    private const string Url = "http://127.0.0.1:5181";

    private readonly Process _process;
    private readonly ConcurrentQueue<string> _output = new();

    private WorkerProcess(Process process)
    {
        _process = process;
        _process.OutputDataReceived += (_, line) => Keep(line.Data);
        _process.ErrorDataReceived += (_, line) => Keep(line.Data);
    }

    public static async Task<WorkerProcess> Start(TimeProvider clock)
    {
        var (dll, project) = Locate();
        var start = new ProcessStartInfo("dotnet", [dll])
        {
            // The content root, as dotnet run sets it: the worker reads its own appsettings.
            WorkingDirectory = project,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["ASPNETCORE_URLS"] = Url;
        start.Environment["ConnectionStrings__Shopfront"] = Shop.ConnectionString;
        start.Environment["Logging__LogLevel__Default"] = "Warning";
        var process = Process.Start(start) ?? throw new InvalidOperationException("No worker.");
        var worker = new WorkerProcess(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await worker.WaitUntilLive(clock).ConfigureAwait(false);
        return worker;
    }

    public async Task Kill()
    {
        _process.Kill(entireProcessTree: true);
        await _process.WaitForExitAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().ConfigureAwait(false);
        }
        _process.Dispose();
    }

    private async Task WaitUntilLive(TimeProvider clock)
    {
        using var http = new HttpClient { BaseAddress = new Uri(Url) };
        for (var tries = 0; tries < 300; tries++)
        {
            if (_process.HasExited)
                break;
            try
            {
                using var answer = await http.GetAsync(new Uri("/health/live", UriKind.Relative))
                    .ConfigureAwait(false);
                if (answer.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock).ConfigureAwait(false);
        }
        throw new InvalidOperationException(
            $"The worker did not come up. Its output: {string.Join(" | ", _output)}"
        );
    }

    private void Keep(string? line)
    {
        if (line is null)
            return;
        _output.Enqueue(line);
        while (_output.Count > 200)
            _output.TryDequeue(out _);
    }

    // The worker's build: beside this project's output, where the build copies a referenced
    // program, or else anywhere under the worker's own folder. And that folder.
    private static (string Dll, string Project) Locate()
    {
        var book = new DirectoryInfo(AppContext.BaseDirectory);
        while (book is not null && !string.Equals(book.Name, "book", StringComparison.Ordinal))
            book = book.Parent;
        if (book is null)
            throw new InvalidOperationException($"{AppContext.BaseDirectory} is not under book/.");
        var project = Path.Combine(book.FullName, "Shopfront", "Shopfront.Worker");
        var candidates = new[] { AppContext.BaseDirectory }
            .Concat(
                Directory
                    .EnumerateFiles(project, "Shopfront.Worker.dll", SearchOption.AllDirectories)
                    .Select(f => Path.GetDirectoryName(f) ?? "")
            )
            .Where(d =>
                File.Exists(Path.Combine(d, "Shopfront.Worker.dll"))
                && File.Exists(Path.Combine(d, "Shopfront.Worker.runtimeconfig.json"))
                && !d.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
            .ToList();
        return candidates.Count > 0
            ? (Path.Combine(candidates[0], "Shopfront.Worker.dll"), project)
            : throw new InvalidOperationException(
                $"No runnable worker build beside {AppContext.BaseDirectory} or under {project}: "
                    + string.Join(
                        ", ",
                        Directory.EnumerateFiles(
                            project,
                            "Shopfront.Worker*",
                            SearchOption.AllDirectories
                        )
                    )
            );
    }
}
