namespace Trax.Api.Tests.Contracts;

/// <summary>
/// Completes once a request service scope that resolved its <see cref="Watcher"/> is disposed, so
/// a test can wait for a request to be torn down rather than for a fixed time.
/// </summary>
public sealed class RequestScopeEnded
{
    private readonly TaskCompletionSource _ended = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Completes when the first watched scope is disposed.</summary>
    public Task Task => _ended.Task;

    /// <summary>A watcher to register as a scoped service.</summary>
    public Watcher Watch() => new(_ended);

    /// <summary>Completes the signal when its scope disposes it.</summary>
    public sealed class Watcher(TaskCompletionSource ended) : IDisposable
    {
        public void Dispose() => ended.TrySetResult();
    }
}
