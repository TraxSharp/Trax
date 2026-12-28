using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace ShopfrontRecordings;

// One of the shop's programs, the hub or the worker, as a process of its own: started from its
// build output the way `dotnet run` leaves it, in Development, on the recorder's database. A server
// listens on its own port; a step (--trax-migrate, --trax-drain, --trax-resume) does its one thing
// and exits. Stop sends SIGTERM, as Kubernetes does to a pod it replaces, and the host shuts down
// the way it does there.
internal sealed class ShopProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _output = new();
    private readonly Action<string>? _line;

    private ShopProcess(Process process, string? url, Action<string>? line)
    {
        _process = process;
        Url = url;
        _line = line;
        _process.OutputDataReceived += (_, e) => Keep(e.Data);
        _process.ErrorDataReceived += (_, e) => Keep(e.Data);
    }

    public string? Url { get; }

    public int Id => _process.Id;

    public bool HasExited => _process.HasExited;

    // The program is "Shopfront.Hub" or "Shopfront.Worker". A server gets a url; a step gets
    // its arguments. Every line the process writes goes to `line` as it comes.
    public static ShopProcess Start(
        string program,
        IReadOnlyList<string> args,
        string? url,
        IReadOnlyDictionary<string, string> environment,
        Action<string>? line = null
    )
    {
        var folder = Locate(program);
        var start = new ProcessStartInfo("dotnet")
        {
            // Its build output holds its appsettings, and the hub's machines/ and documents.
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(folder, $"{program}.dll"));
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        // A step serves nothing, but its host still asks for an address: a free one.
        start.Environment["ASPNETCORE_URLS"] = url ?? "http://127.0.0.1:0";
        start.Environment["ConnectionStrings__Shopfront"] = Shop.ConnectionString;
        // One line for each entry, so a step's own report reads as it does in a deploy's log.
        start.Environment["Logging__Console__FormatterName"] = "simple";
        start.Environment["Logging__Console__FormatterOptions__SingleLine"] = "true";
        foreach (var (name, value) in environment)
            start.Environment[name] = value;
        var process =
            Process.Start(start)
            ?? throw new InvalidOperationException($"{program} did not start.");
        var shop = new ShopProcess(process, url, line);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return shop;
    }

    // Waits until the server answers its liveness check, the check Kubernetes reads before it
    // sends the hub requests (the health endpoint the hub reports for its deployment).
    public async Task WaitUntilLive(TimeProvider clock, TimeSpan within)
    {
        using var http = new HttpClient
        {
            BaseAddress = new Uri(Url ?? throw new InvalidOperationException("Not a server.")),
            Timeout = TimeSpan.FromSeconds(2),
        };
        var deadline = clock.GetUtcNow() + within;
        while (clock.GetUtcNow() < deadline && !_process.HasExited)
        {
            try
            {
                using var answer = await http.GetAsync(new Uri("/health/live", UriKind.Relative))
                    .ConfigureAwait(false);
                if (answer.IsSuccessStatusCode)
                    return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Not listening yet.
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock).ConfigureAwait(false);
        }
        throw new InvalidOperationException(
            $"{Url} did not come up. Its output: {string.Join(" | ", _output)}"
        );
    }

    // Waits for a step to exit, and returns its exit code.
    public async Task<int> Exited(TimeSpan within)
    {
        using var timeout = new CancellationTokenSource(within);
        try
        {
            await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException(
                $"The process did not exit within {within.ToString("c", CultureInfo.InvariantCulture)}. Its output: {string.Join(" | ", _output)}",
                ex
            );
        }
        return _process.ExitCode;
    }

    // SIGTERM, through the shell's own kill: the host stops as it does when a pod is replaced.
    public async Task Stop()
    {
        if (_process.HasExited)
            return;
        var kill = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        kill.ArgumentList.Add("-c");
        kill.ArgumentList.Add(
            string.Create(CultureInfo.InvariantCulture, $"kill -TERM {_process.Id}")
        );
        using var sent =
            Process.Start(kill) ?? throw new InvalidOperationException("No shell to send SIGTERM.");
        await sent.WaitForExitAsync().ConfigureAwait(false);
        if (sent.ExitCode != 0)
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"kill -TERM {_process.Id} failed.")
            );
    }

    public string Output => string.Join('\n', _output);

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().ConfigureAwait(false);
        }
        _process.Dispose();
    }

    private void Keep(string? line)
    {
        if (line is null)
            return;
        _line?.Invoke(line);
        _output.Enqueue(line);
        while (_output.Count > 400)
            _output.TryDequeue(out _);
    }

    // The program's own build output, under its project folder in the shop: the referenced
    // project builds there with its appsettings, and the hub with machines/ and its documents.
    private static string Locate(string program)
    {
        var book = new DirectoryInfo(AppContext.BaseDirectory);
        while (book is not null && !string.Equals(book.Name, "book", StringComparison.Ordinal))
            book = book.Parent;
        if (book is null)
            throw new InvalidOperationException($"{AppContext.BaseDirectory} is not under book/.");
        var project = Path.Combine(book.FullName, "Shopfront", program);
        var bin = Path.Combine(project, "bin");
        var found = Directory.Exists(bin)
            ? Directory
                .EnumerateFiles(bin, $"{program}.dll", SearchOption.AllDirectories)
                .Select(f => Path.GetDirectoryName(f) ?? "")
                .Where(d =>
                    File.Exists(Path.Combine(d, $"{program}.runtimeconfig.json"))
                    && File.Exists(Path.Combine(d, "appsettings.json"))
                )
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, $"{program}.dll")))
                .FirstOrDefault()
            : null;
        return found
            ?? throw new InvalidOperationException($"No runnable build of {program} under {bin}.");
    }
}
