using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Trax.Docs.Snippets.Tests.Infrastructure;

/// <summary>
/// A page's <c>Program.cs</c>, compiled by <see cref="SnippetCompiler.EmitAsync"/>, run in this
/// process as <c>dotnet run</c> runs it: its entry point on a thread of its own, with the
/// arguments a reader passes. The host it builds is caught as it is built (the hosting
/// diagnostic event the test host factory listens to as well), so the test can wait for it to
/// start and stop it.
/// </summary>
internal sealed class SnippetHost
    : IAsyncDisposable,
        IObserver<DiagnosticListener>,
        IObserver<KeyValuePair<string, object?>>
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(1);

    private readonly TaskCompletionSource<IHost> _built = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly TaskCompletionSource _exited = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Lock _gate = new();
    private int _threadId;

    private SnippetHost() { }

    /// <summary>Runs the assembly at <paramref name="assemblyPath"/> with <paramref name="args"/> and waits until it serves.</summary>
    public static async Task<SnippetHost> StartAsync(string assemblyPath, params string[] args)
    {
        var entry =
            Assembly.LoadFrom(assemblyPath).EntryPoint
            ?? throw new InvalidOperationException($"'{assemblyPath}' has no entry point.");
        var running = new SnippetHost();
        lock (running._gate)
            running._subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(running));
        var thread = new Thread(() => running.Run(entry, args)) { IsBackground = true };
        thread.Start();

        await WaitForAsync(running._built.Task, running._exited.Task).ConfigureAwait(false);
        var host = await running._built.Task.ConfigureAwait(false);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await WaitForAsync(started.Task, running._exited.Task).ConfigureAwait(false);
        return running;
    }

    private static async Task WaitForAsync(Task wanted, Task exited)
    {
        // determinism: a ceiling on the wait for the host's own signals, not a wait of its own.
        var ceiling = Task.Delay(StartTimeout, TimeProvider.System);
        var first = await Task.WhenAny(wanted, exited, ceiling).ConfigureAwait(false);
        if (first == wanted)
        {
            await wanted.ConfigureAwait(false);
            return;
        }
        if (first == exited)
        {
            await exited.ConfigureAwait(false);
            throw new InvalidOperationException(
                "The host's entry point returned before it served."
            );
        }
        throw new TimeoutException($"The host did not start within {StartTimeout}.");
    }

    private void Run(MethodInfo entry, string[] args)
    {
        _threadId = Environment.CurrentManagedThreadId;
        try
        {
            entry.Invoke(null, entry.GetParameters().Length == 0 ? null : [args]);
            _exited.TrySetResult();
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            _built.TrySetException(e.InnerException);
            _exited.TrySetException(e.InnerException);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_built.Task.IsCompletedSuccessfully)
            await (await _built.Task.ConfigureAwait(false)).StopAsync().ConfigureAwait(false);
        // determinism: a ceiling on the wait for the entry point to return after the stop.
        await Task.WhenAny(_exited.Task, Task.Delay(StartTimeout, TimeProvider.System))
            .ConfigureAwait(false);
        lock (_gate)
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
    }

    void IObserver<DiagnosticListener>.OnNext(DiagnosticListener value)
    {
        if (string.Equals(value.Name, "Microsoft.Extensions.Hosting", StringComparison.Ordinal))
            lock (_gate)
                _subscriptions.Add(value.Subscribe(this));
    }

    void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> value)
    {
        if (
            string.Equals(value.Key, "HostBuilt", StringComparison.Ordinal)
            && value.Value is IHost host
            && Environment.CurrentManagedThreadId == _threadId
        )
            _built.TrySetResult(host);
    }

    void IObserver<DiagnosticListener>.OnCompleted() { }

    void IObserver<DiagnosticListener>.OnError(Exception error) { }

    void IObserver<KeyValuePair<string, object?>>.OnCompleted() { }

    void IObserver<KeyValuePair<string, object?>>.OnError(Exception error) { }
}
